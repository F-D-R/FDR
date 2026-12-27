using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace FDR.Tools.Library
{
    // Brings the photo library up to date with the photos: adds the new ones, reads the changed ones again, and finds the ones
    // renamed, moved or gone. The photos are only read.
    public sealed class LibraryUpdate
    {
        // A NAS read hardly more a second with 24
        private const int ReadsAtATime = 16;

        // So a stopped update loses little of what it read
        private const int PhotosPerSave = 500;

        private readonly IReporter reporter;
        private readonly AppConfig configurations;
        private readonly string libraryPath;

        public LibraryUpdate(IReporter reporter, AppConfig configurations, string libraryPath)
        {
            ArgumentNullException.ThrowIfNull(reporter);
            ArgumentNullException.ThrowIfNull(configurations);
            ArgumentException.ThrowIfNullOrWhiteSpace(libraryPath);
            this.reporter = reporter;
            this.configurations = configurations;
            this.libraryPath = libraryPath;
        }

        internal Func<string, PhotoInfo> ReadPhoto { get; init; } = PhotoInfoReader.Read;

        internal Func<IReadOnlyList<(string Drive, string Share)>> MappedDrives { get; init; } = FastStoneDatabase.MappedDrives;

        internal TimeProvider Clock { get; init; } = TimeProvider.System;

        // Paths are compared as the system compares them
        private static readonly StringComparison PathComparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        // The whole library, or a folder with its subfolders, which is added if it isn't in the library yet
        public void Update(DirectoryInfo? folder, CancellationToken token)
        {
            var stopwatch = Stopwatch.StartNew();
            reporter.Verbose($"Library: {libraryPath}");
            Directory.CreateDirectory(Path.GetDirectoryName(libraryPath)!);
            using var running = OnlyOneAtATime();
            using var database = LibraryDatabase.Open(libraryPath);
            var parts = folder == null ? WholeLibrary(database) : [PartOf(database, folder)];
            new Run(this, database, token).Update(parts);
            reporter.Status("Updated the library", stopwatch.Elapsed);
        }

        private FileStream OnlyOneAtATime()
        {
            try
            {
                return new FileStream(libraryPath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (IOException exception) when (Directory.Exists(Path.GetDirectoryName(libraryPath)))
            {
                throw new IOException("Another update of the library is running. Start this one again when that's done.", exception);
            }
        }

        // A folder of the library, and where the update starts in it: "" for all of it
        private sealed record Part(LibraryRootFolder Root, string Start)
        {
            public bool Has(LibraryFile file) => file.RootID == Root.Root.ID && IsIn(file.Folder, Start);
        }

        private static bool IsIn(string folder, string start) => start.Length == 0 || folder.StartsWith(start, PathComparison) && (folder.Length == start.Length || folder[start.Length] == '/');

        private IReadOnlyList<Part> WholeLibrary(LibraryDatabase database)
        {
            var roots = database.Roots();
            if (roots.Count == 0) throw new InvalidDataException("The library has no folders yet. Update a folder first, which adds it to the library.");
            var parts = new List<Part>();
            foreach (var root in roots.Select(FolderOf))
                if (root.Problem is { } problem) reporter.Warning($"{root.Root.Path} is left out, and none of its photos is marked as missing: {problem}");
                else if (!Directory.Exists(root.Path)) reporter.Warning($"{root.Path} can't be reached, so it's left out, and none of its photos is marked as missing.");
                else parts.Add(new Part(root, ""));
            return parts;
        }

        private LibraryRootFolder FolderOf(LibraryRoot root)
        {
            try
            {
                return new LibraryRootFolder(root, Path.TrimEndingDirectorySeparator(Path.GetFullPath(configurations.FillInVariables(root.Path))), null);
            }
            catch (InvalidDataException exception)
            {
                return new LibraryRootFolder(root, null, exception.Message);
            }
        }

        // The folder in the library, added if it isn't in it yet
        private Part PartOf(LibraryDatabase database, DirectoryInfo folder)
        {
            var drives = MappedDrives();
            var path = AsOnDisk(folder);
            var names = NamesOf(path, drives);
            var inside = new List<(LibraryRoot Root, string Folder)>();
            foreach (var root in database.Roots().Select(FolderOf).Where(root => root.Path != null))
            {
                if (Below(NamesOf(root.Path!, drives), names) is { } start)
                {
                    if (start.Split('/').FirstOrDefault(name => Common.IsHiddenByName(name) || Common.IsSystemFolder(name)) is { } hidden) throw new InvalidDataException($"{path} can't be updated: the library is without the hidden and the system folders, as {hidden} is.");
                    return new Part(root, start);
                }
                // Only one below is looked up on the disk, as another one may be away
                if (Below(names, NamesOf(root.Path!, drives)) != null) inside.Add((root.Root, Below(names, NamesOf(AsOnDisk(new DirectoryInfo(root.Path!)), drives))!));
            }

            LibraryRoot added = null!;
            var written = FormsOf(path, drives).Select(form => configurations.FolderWrittenWithVariable(form, null)).FirstOrDefault(form => form.StartsWith('<')) ?? path;
            database.InTransaction(() =>
            {
                added = database.AddRoot(written);
                foreach (var (root, below) in inside) database.MoveRoot(root, added, below);
            });
            reporter.Info($"Added to the library: {written}" + (inside.Count > 0 ? $", in place of {string.Join(" and ", inside.Select(one => one.Root.Path))} in it" : ""));
            return new Part(new LibraryRootFolder(added, path, null), "");
        }

        // The names below, with "/", "" for the folder itself, or null if it isn't in it
        private static string? Below(IReadOnlyList<string> folder, IReadOnlyList<string> names) =>
            names.Count >= folder.Count && folder.Zip(names).All(pair => string.Equals(pair.First, pair.Second, PathComparison)) ? string.Join("/", names.Skip(folder.Count)) : null;

        // A drive letter and the share it stands for are the same
        private static IReadOnlyList<string> NamesOf(string path, IReadOnlyList<(string Drive, string Share)> drives)
        {
            var onShare = drives.Where(mapped => path.StartsWith(mapped.Drive, StringComparison.OrdinalIgnoreCase)).Select(mapped => mapped.Share.TrimEnd('\\') + path[mapped.Drive.Length..]).FirstOrDefault() ?? path;
            return onShare.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        }

        private static IEnumerable<string> FormsOf(string path, IReadOnlyList<(string Drive, string Share)> drives)
        {
            yield return path;
            foreach (var (drive, share) in drives.Select(mapped => (mapped.Drive, mapped.Share.TrimEnd('\\'))))
            {
                if (path.StartsWith(drive, StringComparison.OrdinalIgnoreCase)) yield return share + path[drive.Length..];
                if (path.StartsWith(share + '\\', StringComparison.OrdinalIgnoreCase) || path.Equals(share, StringComparison.OrdinalIgnoreCase)) yield return Path.GetFullPath(drive + path[share.Length..] + '\\').TrimEnd('\\');
            }
        }

        // The path in the letter case of the disk, as the folders are listed in it, whatever case it was typed in
        private static string AsOnDisk(DirectoryInfo folder)
        {
            var given = Path.TrimEndingDirectorySeparator(folder.FullName);
            if (PathComparison == StringComparison.Ordinal || new DirectoryInfo(given) is not { Parent: { Exists: true } parent } named) return given;
            var options = new EnumerationOptions() { MatchCasing = MatchCasing.CaseInsensitive, MatchType = MatchType.Simple, AttributesToSkip = 0, IgnoreInaccessible = true };
            var found = parent.EnumerateDirectories(named.Name, options).Select(one => one.Name).ToList();
            return Path.Combine(AsOnDisk(parent), found.Contains(named.Name, StringComparer.Ordinal) || found.Count == 0 ? named.Name : found[0]);
        }

        // One update of some parts of the library
        private sealed class Run(LibraryUpdate update, LibraryDatabase database, CancellationToken token)
        {
            private readonly IReporter reporter = update.reporter;
            private readonly LibraryContent content = new(database);
            private readonly DateTime now = update.Clock.GetUtcNow().UtcDateTime;

            // The rows whose files are at their places as they were, and the ones whose place is empty or has another file now
            private readonly HashSet<LibraryFile> there = [];
            private readonly HashSet<LibraryFile> gone = [];
            private readonly HashSet<LibraryFile> changed = [];
            private readonly HashSet<LibraryFile> notListed = [];
            private readonly Dictionary<LibraryFile, bool> goneElsewhere = [];
            private Dictionary<long, LibraryRootFolder> roots = [];

            public void Update(IReadOnlyList<Part> parts)
            {
                roots = database.Roots().Select(update.FolderOf).ToDictionary(root => root.Root.ID);
                var listed = parts.SelectMany(List).ToList();
                var others = Compare(parts, listed);
                var moves = FindMoves(others);
                var movedFrom = moves.Select(move => (From: PathOf(move.Key), To: move.Value.Path)).ToList();
                var back = there.Where(row => row.MissingSince != null).ToList();
                var missing = gone.Where(row => row.MissingSince == null && !moves.ContainsKey(row)).ToList();
                var asBefore = moves.Where(move => IsAsBefore(move.Key, move.Value)).Select(move => move.Value).ToHashSet();
                database.InTransaction(() =>
                {
                    new LibraryMoves(database, content, IsGone).Save(moves, now);
                    foreach (var row in back) Mark(row, null);
                    foreach (var row in missing) Mark(row, now);
                });
                foreach (var (from, to) in movedFrom) reporter.Verbose($"Renamed or moved: {from} -> {to}");
                foreach (var row in back) reporter.Verbose($"Found again: {PathOf(row)}");
                foreach (var row in missing) reporter.Verbose($"Missing: {PathOf(row)}");

                var toRead = others.Where(file => !asBefore.Contains(file) || file.Row!.Error != null).Concat(listed.Where(file => file.Row != null && there.Contains(file.Row) && file.Row.Error != null)).ToHashSet();
                var newOnes = toRead.Count(file => file.Row == null);
                var changedOnes = toRead.Count(file => file.Row != null && changed.Contains(file.Row) && !moves.ContainsKey(file.Row));
                var toHash = listed.Where(file => !toRead.Contains(file) && file.HasHashFile && file.Row!.Hash == null).ToHashSet();
                reporter.Status($"Photos to read: {toRead.Count}" + (toHash.Count > 0 ? $", and the new hash files of {toHash.Count} others" : ""));
                Read(listed.Where(file => toRead.Contains(file) || toHash.Contains(file)).ToList(), toRead);

                List<(int Count, string What)> counts = [(newOnes, "new"), (changedOnes, "changed"), (moves.Count, "renamed or moved"), (back.Count, "found again"), (missing.Count, "missing now")];
                var described = string.Join(", ", counts.Where(count => count.Count > 0).Select(count => $"{count.Count} {count.What}"));
                reporter.Status($"Photo files: {(described.Length > 0 ? described : "nothing changed")}");
                var (missingInAll, unreadable) = (content.Files.Count(row => row.MissingSince != null), content.Files.Count(row => row.MissingSince == null && row.Error != null));
                reporter.Status($"The library has {content.Files.Count} photo files of {content.Pictures.Count} pictures" + (missingInAll > 0 ? $", {missingInAll} of the files missing" : "") + (unreadable > 0 ? $", {unreadable} that can't be read" : ""));
            }

            private void Mark(LibraryFile row, DateTime? missingSince)
            {
                row.MissingSince = missingSince;
                database.Save(row);
            }

            private string PathOf(LibraryFile row) => roots.TryGetValue(row.RootID, out var root) && root.Path != null ? root.PathOf(row.Folder, row.Name) : $"{root?.Root.Path}/{row.Folder}/{row.Name}";

            private IReadOnlyList<ListedFile> List(Part part)
            {
                var path = part.Root.PathOf(part.Start, "");
                var (count, folders) = (0, 0);
                var step = reporter.Step($"Listing the photos in {path}...", () => $"Listed {count} photo files in {folders} folders of {path}");
                var (files, found, problems) = LibraryListing.In(part.Root, part.Start, token);
                (count, folders) = (files.Count, found);
                step.Dispose();
                foreach (var (folder, problem) in problems.OrderBy(one => one.Folder, StringComparer.Ordinal))
                {
                    reporter.Warning($"{part.Root.PathOf(folder, "")} can't be listed, so it's left out, and none of its photos is marked as missing: {problem}");
                    notListed.UnionWith(content.Files.Where(row => row.RootID == part.Root.Root.ID && IsIn(row.Folder, folder)));
                }
                return files;
            }

            private static bool IsAsBefore(LibraryFile row, ListedFile file) => row.Size == file.Size && row.Modified == file.Modified;

            // Ties the listed files to their rows by their places. Returns the ones that are new there or changed.
            private List<ListedFile> Compare(IReadOnlyList<Part> parts, IReadOnlyList<ListedFile> listed)
            {
                var rows = content.Files.Where(row => parts.Any(part => part.Has(row))).ToDictionary(row => (row.RootID, row.Folder, row.Name));
                var others = new List<ListedFile>();
                foreach (var file in listed)
                {
                    if (rows.Remove((file.Root.Root.ID, file.Folder, file.Name), out var row)) file.Row = row;
                    if (row != null && IsAsBefore(row, file)) there.Add(row);
                    else others.Add(file);
                    if (row != null && !there.Contains(row)) changed.Add(row);
                }
                gone.UnionWith(rows.Values.Where(row => !notListed.Contains(row)));
                return others;
            }

            // Whether a row's file isn't at its place anymore, or not with the content it had
            private bool IsGone(LibraryFile row)
            {
                if (gone.Contains(row) || changed.Contains(row)) return true;
                if (there.Contains(row) || notListed.Contains(row)) return false;
                if (goneElsewhere.TryGetValue(row, out var isGone)) return isGone;
                var root = roots[row.RootID];
                isGone = root.Path == null || !Directory.Exists(root.Path) ? row.MissingSince != null : !File.Exists(root.PathOf(row.Folder, row.Name));
                goneElsewhere.Add(row, isGone);
                return isGone;
            }

            private IReadOnlyDictionary<LibraryFile, ListedFile> FindMoves(IReadOnlyList<ListedFile> others)
            {
                if (others.Count == 0 || content.Files.Count == there.Count + notListed.Count) return new Dictionary<LibraryFile, ListedFile>();
                var hashed = others.Where(file => file.HasHashFile).ToList();
                if (hashed.Count > 0)
                {
                    var step = reporter.Step($"Looking for the renamed and moved ones among {others.Count} new or changed photo files...", () => $"Looked for the renamed and moved ones among {others.Count} new or changed photo files");
                    InParallel(hashed, ReadHash, _ => "Stopped while looking for the renamed photos. Nothing was saved yet.");
                    step.Dispose();
                }
                var moves = new LibraryMoves(database, content, IsGone).Find(others, ReadInfo);
                // What's now at the place of one that moved is another photo
                foreach (var file in others.Where(file => file.Row != null && moves.ContainsKey(file.Row))) file.Row = null;
                return moves;
            }

            // In the order of their places, saved in groups, also what was read before a stop
            private void Read(IReadOnlyList<ListedFile> files, IReadOnlySet<ListedFile> toRead)
            {
                var done = 0;
                foreach (var group in files.Chunk(PhotosPerSave))
                {
                    var read = new ConcurrentBag<ListedFile>();
                    try
                    {
                        InParallel(group, file =>
                        {
                            if (toRead.Contains(file)) ReadInfo(file);
                            ReadHash(file);
                            read.Add(file);
                            reporter.Progress(Interlocked.Increment(ref done), files.Count);
                        }, _ => $"Stopped after reading {done} of the {files.Count} photos. They're saved, and the next update goes on from there.");
                    }
                    finally
                    {
                        database.InTransaction(() => Save(read.Where(file => !toRead.Contains(file) || file.Info != null || file.Error != null).ToList()));
                    }
                    foreach (var file in group.Where(file => file.Error != null)) reporter.Warning($"{file.Path} can't be read: {file.Error}");
                }
            }

            private void InParallel(IReadOnlyCollection<ListedFile> files, Action<ListedFile> action, Func<int, string> stopped)
            {
                try
                {
                    Common.ParallelForEach(files, ReadsAtATime, token, stopped, action);
                }
                catch (AggregateException exception) when (exception.InnerExceptions.OfType<FolderAwayException>().FirstOrDefault() is { } away)
                {
                    throw new DirectoryNotFoundException($"{away.Message} What was read is saved, and the next update goes on from there.", away);
                }
            }

            // Whatever is wrong with it is its own error: one photo doesn't end an hours-long update. One deleted meanwhile has
            // neither info nor an error, and the next update finds it gone.
            private void ReadInfo(ListedFile file)
            {
                if (file.Info != null || file.Error != null) return;
                try
                {
                    file.Info = Patiently.Do(file.Root.Path!, () => update.ReadPhoto(file.Path));
                }
                catch (Exception exception) when (exception is not (FolderAwayException or FileNotFoundException or DirectoryNotFoundException))
                {
                    file.Error = exception.Message;
                }
                catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
                {
                }
            }

            // One that can't be read is as none, Verify's matter
            private static void ReadHash(ListedFile file)
            {
                if (!file.HasHashFile) return;
                file.HasHashFile = false;
                try
                {
                    file.Hash = HashFile.Parse(Patiently.Do(file.Root.Path!, () => File.ReadAllText(Verify.GetMd5FileName(new FileInfo(file.Path))))).ContentHash;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException && exception is not FolderAwayException)
                {
                }
            }

            private void Save(IReadOnlyList<ListedFile> files)
            {
                foreach (var ofPicture in files.GroupBy(file => file.PictureID, LibraryContent.IDComparer.Instance))
                {
                    var picture = content.Picture(ofPicture.Key) ?? content.AddPicture(ofPicture.Key);
                    foreach (var file in ofPicture) SaveInto(picture, file);
                    var toSave = ofPicture.Select(file => file.Row!).ToList();
                    var read = ofPicture.Where(file => file.Info != null).Select(file => (file.Row!, file.Info!)).ToList();
                    if (read.Count > 0) toSave = toSave.Union(content.SetInfo(picture, read)).ToList();
                    database.Save(picture);
                    foreach (var row in toSave) database.Save(row);
                }
            }

            private void SaveInto(LibraryPicture picture, ListedFile file)
            {
                if (file.Row is not { } row)
                {
                    row = file.Row = new LibraryFile() { PictureID = picture.ID, RootID = file.Root.Root.ID, Folder = file.Folder, Name = file.Name };
                    content.Add(row);
                }
                row.Hash = file.Hash ?? (IsAsBefore(row, file) ? row.Hash : null);
                (row.Size, row.Modified) = (file.Size, file.Modified);
                if (file.Info == null && file.Error == null) return;
                (row.Width, row.Height, row.Orientation, row.Error, row.MissingSince) = (file.Info?.UprightWidth, file.Info?.UprightHeight, file.Info?.Orientation, file.Error, null);
            }
        }
    }
}
