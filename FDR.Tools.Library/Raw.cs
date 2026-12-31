using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace FDR.Tools.Library
{
    // Cleanup and FolderInfo report through the IReporter they get
    public sealed class Raw
    {
        private readonly IReporter reporter;

        // Cleanup looks at the RAWs Convert takes (RawContent.FileFilter), as it deletes the ones whose JPG, made by Convert, was
        // deleted
        private readonly JpgAndRawFolders folders;

        public Raw(IReporter reporter, AppConfig configurations)
        {
            ArgumentNullException.ThrowIfNull(reporter);
            ArgumentNullException.ThrowIfNull(configurations);
            this.reporter = reporter;
            folders = JpgAndRawFolders.Of(configurations);
        }

        internal bool IsInRawFolder(ExifFile file)
        {
            return folders.PhotoFolderOfRawFolder(file.Directory) != null;
        }

        // Given a RAW or a JPG folder itself, the other folder's files are outside the listing (see JpgAndRawFolders), and a
        // culling leaves hash and error files in either. So Cleanup and FolderInfo's status decide as for the folder of photos,
        // with the RAW folder's RAWs, and take the hash and error files there whose files are gone too.
        private List<ExifFile> FilesOfTheOtherFolder(DirectoryInfo folder, CancellationToken token) => folders.FilesOfTheOtherFolder(folder, token);

        // The RAWs Cleanup checks: the listing's, and for a JPG folder itself those of its RAW folder (see FilesOfTheOtherFolder)
        private List<ExifFile> RawsToCheck(List<ExifFile> files, DirectoryInfo folder, List<ExifFile> filesOfTheOtherFolder)
        {
            return Common.GetFiles(files, folder, RawContent.FileFilter, true).Concat(filesOfTheOtherFolder.Where(file => RawContent.CanRead(file.Name) && IsInRawFolder(file)))
                .Where(file => !Common.IsHiddenByName(file.Name)).ToList();
        }

        // The XMP sidecars Cleanup deletes, decided from the listing: in the RAW folders, the ones whose files are gone, with no
        // file of their name beside them (see XmpSidecar.NamesOfSidecarsOf); and the culled RAWs', each with the first of them
        // in the listing, unless another file of its name stays, which uses it too, e.g. the only DNG among CR3s, kept for its
        // type. Another sidecar, or a hash or error file, is no sidecar's file, so twins in other letter cases, or darktable's
        // sidecar beside its RAW's error file, go once their file is gone.
        internal sealed record SidecarsToDelete(List<ExifFile> InRawFolders, List<ExifFile> Orphans, Dictionary<string, List<ExifFile>> OfCulledRaws, List<KeptSidecar> Kept);

        // A culled RAW's sidecar that stays, as the file named stays
        internal sealed record KeptSidecar(ExifFile Sidecar, ExifFile Raw, string Stays);

        internal SidecarsToDelete SidecarsOf(List<ExifFile> files, List<ExifFile> culledRaws)
        {
            var culled = culledRaws.Select(raw => raw.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var filesBySidecarName = files.Where(file => !file.Name.EndsWith(".xmp", StringComparison.OrdinalIgnoreCase) && !Verify.IsHelperFile(file.Name))
                .SelectMany(file => XmpSidecar.NamesOfSidecarsOf(file.Name).Select(name => (Key: Path.Combine(file.DirectoryName ?? "", name), File: file)))
                .ToLookup(entry => entry.Key, entry => entry.File, StringComparer.OrdinalIgnoreCase);
            var inRawFolders = files.Where(file => XmpSidecar.IsSidecar(file.Name) && IsInRawFolder(file)).ToList();
            var orphans = new List<ExifFile>();
            var ofCulledRaws = new Dictionary<string, List<ExifFile>>(StringComparer.OrdinalIgnoreCase);
            var kept = new List<KeptSidecar>();
            foreach (var sidecar in inRawFolders)
            {
                var owners = filesBySidecarName[sidecar.FullName[..^".xmp".Length]].ToList();
                if (owners.Count == 0)
                {
                    orphans.Add(sidecar);
                    continue;
                }
                if (owners.FirstOrDefault(owner => culled.Contains(owner.FullName)) is not { } raw) continue;
                if (owners.FirstOrDefault(owner => !culled.Contains(owner.FullName)) is { } stays) kept.Add(new KeptSidecar(sidecar, raw, stays.Name));
                else if (ofCulledRaws.TryGetValue(raw.FullName, out var sidecars)) sidecars.Add(sidecar);
                else ofCulledRaws[raw.FullName] = [sidecar];
            }
            return new SidecarsToDelete(inRawFolders, orphans, ofCulledRaws, kept);
        }

        // Whether a file is a JPG, as Cleanup and Convert take one for a RAW's: .jpg or .jpeg, in any letter case. One rule for
        // both, as a JPG Convert takes for a RAW's (and makes none) has to keep that RAW in Cleanup.
        internal static bool IsJpg(string fileName)
        {
            var extension = Path.GetExtension(fileName);
            return extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) || extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase);
        }

        // The names of the JPG files right in each folder of a listing (not in its subfolders), by the folder's path: where
        // Cleanup looks for the JPGs of the RAWs, built once, so a RAW's check doesn't go through the whole listing
        internal static ILookup<string, string> JpgNamesByFolder(IEnumerable<ExifFile> files)
        {
            return files.Where(f => IsJpg(f.Name)).ToLookup(f => f.DirectoryName ?? "", f => f.Name, StringComparer.OrdinalIgnoreCase);
        }

        // A listing's RAWs as Cleanup decides them, from the listing alone: the culled ones it deletes (see IsCulledRaw), and the
        // ones it keeps as their type has no JPG (see IsOfUnconvertedType), which it warns of. FolderInfo's status says the same.
        internal (List<ExifFile> Culled, List<ExifFile> OfUnconvertedTypes) CulledAndUnconvertedRaws(List<ExifFile> raws, List<ExifFile> files)
        {
            var jpgNamesByFolder = JpgNamesByFolder(files);
            var convertedRawTypes = ConvertedRawTypes(raws, jpgNamesByFolder);
            var culled = raws.Where(raw => IsCulledRaw(raw, jpgNamesByFolder, convertedRawTypes)).ToList();
            var ofUnconvertedTypes = raws.Where(raw => IsOfUnconvertedType(raw, convertedRawTypes)).ToList();
            return (culled, ofUnconvertedTypes);
        }

        // Whether Cleanup deletes this RAW file, as one culled: it's in a RAW folder, its type has been converted there (see
        // ConvertedRawTypes), and it has no JPG in its JPG folder (see HasJpg). A RAW marked invalid stays, as its name is what
        // leads to its intact copy on the backup (without its JPG it would look culled, as the JPG keeps the name without the
        // marker).
        private bool IsCulledRaw(ExifFile raw, ILookup<string, string> jpgNamesByFolder, Dictionary<string, HashSet<string>> convertedRawTypes)
        {
            if (!IsInRawFolder(raw) || Verify.IsMarkedInvalid(raw.Name)) return false;
            return IsOfConvertedType(raw, convertedRawTypes) && !HasJpg(raw, jpgNamesByFolder);
        }

        // Whether Cleanup keeps this RAW file as its type has no JPG in its RAW folder (see ConvertedRawTypes): the type may not
        // be converted yet, or all its JPGs may have been deleted, which Cleanup can't tell apart, so it warns of these. A RAW
        // marked invalid stays for its own reason, so it isn't one of them.
        private bool IsOfUnconvertedType(ExifFile raw, Dictionary<string, HashSet<string>> convertedRawTypes)
        {
            return IsInRawFolder(raw) && !Verify.IsMarkedInvalid(raw.Name) && !IsOfConvertedType(raw, convertedRawTypes);
        }

        private static bool IsOfConvertedType(ExifFile raw, Dictionary<string, HashSet<string>> convertedRawTypes)
        {
            return convertedRawTypes.TryGetValue(raw.DirectoryName ?? "", out var types) && types.Contains(Path.GetExtension(raw.Name));
        }

        // The RAW types converted in each RAW folder, by the folder's path: the extensions (in any letter case) of which at least
        // one RAW there has its JPG. Only these types' RAWs can be culled ones: until a type has a JPG, it hasn't been converted,
        // and its missing JPGs aren't culled ones, though the JPG folder has other JPGs, e.g. a drone's or a phone's next to a
        // camera's RAWs. So a RAW folder always keeps a RAW, and is never emptied. It's no proof: a camera that saved
        // JPGs for some of its RAWs tells their type converted (Convert in the import, which makes a JPG for every RAW, leaves no
        // such gap), and a type whose JPGs were all deleted looks unconverted (see IsOfUnconvertedType).
        private Dictionary<string, HashSet<string>> ConvertedRawTypes(List<ExifFile> raws, ILookup<string, string> jpgNamesByFolder)
        {
            return raws.Where(raw => IsInRawFolder(raw) && HasJpg(raw, jpgNamesByFolder))
                .GroupBy(raw => raw.DirectoryName ?? "", StringComparer.OrdinalIgnoreCase)
                .ToDictionary(folder => folder.Key, folder => folder.Select(raw => Path.GetExtension(raw.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
        }

        // Whether one of the JPGs in the JPG folder is the RAW's: one with the same name, or an edit's with a mark after the name
        // (e.g. xxx_10m, xxx_10 crop; a digit after the name means another picture, as xxx_100 isn't xxx_10)
        private bool HasJpg(ExifFile raw, ILookup<string, string> jpgNamesByFolder)
        {
            if (folders.PhotoFolderOfRawFolder(raw.Directory) is not DirectoryInfo photoFolder) return false;
            var rawName = Path.GetFileNameWithoutExtension(raw.Name);
            return jpgNamesByFolder[folders.JpgFolderPathOf(photoFolder)].Any(jpg => jpg.Length >= rawName.Length + 4 && jpg.StartsWith(rawName, StringComparison.OrdinalIgnoreCase) && IsJpgOf(Path.GetFileNameWithoutExtension(jpg), rawName));
        }

        // The JPG name starts with the RAW name (HasJpg ensures that), and either it's the same or no digit follows
        internal static bool IsJpgOf(string jpgName, string rawName)
        {
            return jpgName.Length == rawName.Length || !char.IsDigit(jpgName[rawName.Length]);
        }

        // Whether a JPG of the RAW is a panorama that starts with it, named by the range of its photos' numbers: 250607_010-015p is
        // one, IMG_0001-2 a second version, as its number is shorter
        internal static bool IsPanoramaFrom(string jpgName, string rawName)
        {
            var first = rawName[rawName.TrimEnd(digits).Length..];
            if (jpgName.Length == rawName.Length || jpgName[rawName.Length] != '-') return false;
            var last = new string(jpgName[(rawName.Length + 1)..].TakeWhile(char.IsAsciiDigit).ToArray());
            return last.Length == first.Length && string.CompareOrdinal(last, first) > 0;
        }

        private static readonly char[] digits = [.. "0123456789"];

        // With simulate, it decides as a cleanup but deletes nothing, and says from the first line to the last what it would do,
        // so its log can't be taken for a cleanup's
        public void CleanupFolder(DirectoryInfo folder, bool simulate, CancellationToken token)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();

            reporter.Info(simulate ? $"Simulating the cleanup of folder {folder} (nothing is deleted)" : $"Cleaning up folder {folder}");

            var files = Common.GetFilesWithOutput(reporter, folder, "*.*", true, token);

            var worker = new CleanupWorker(this, folder, files, FilesOfTheOtherFolder(folder, token), simulate, reporter);
            try
            {
                worker.CleanupErrorFiles(token);
                worker.CleanupHashFiles(token);
                worker.CleanupSidecarFiles(token);
                worker.CleanupRawFiles(token);
            }
            catch (OperationCanceledException)
            {
                // The files in progress were finished (each RAW file with its hash, error and sidecar files); none are started after that
                throw new OperationCanceledException(simulate ? $"Cleanup simulation cancelled! {worker.Counts} would have been deleted so far." : $"Cleanup cancelled! {worker.Counts} were deleted so far.");
            }

            reporter.Success(simulate ? $"Cleanup simulation of {folder} finished: {worker.Counts} would be deleted." : $"Cleanup of {folder} folder succeeded: {worker.Counts} were deleted.", stopwatch.Elapsed);
        }

        // Decides from the listing alone (with the other folder's, for a RAW or a JPG folder itself), as FolderInfo's status does,
        // so the only disk calls after the listing are the deletes: whether a hash or error file's photo is there, and whether a
        // deleted RAW has a hash or error file, is looked up in the listing's paths. So a simulation, which leaves out the deletes,
        // decides exactly as a cleanup.
        private sealed class CleanupWorker
        {
            internal CleanupWorker(Raw rules, DirectoryInfo folder, List<ExifFile> files, List<ExifFile> filesOfTheOtherFolder, bool simulate, IReporter reporter)
            {
                Rules = rules;
                Folder = folder;
                Files = files;
                FilesOfTheOtherFolder = filesOfTheOtherFolder;
                WithFilesOfTheOtherFolder = files.Concat(filesOfTheOtherFolder).ToList();
                Listed = new HashSet<string>(WithFilesOfTheOtherFolder.Select(f => f.FullName), StringComparer.OrdinalIgnoreCase);
                Simulate = simulate;
                this.reporter = reporter;
                RawsToCheck = rules.RawsToCheck(files, folder, filesOfTheOtherFolder);
                (Culled, OfUnconvertedTypes) = rules.CulledAndUnconvertedRaws(RawsToCheck, WithFilesOfTheOtherFolder);
                Sidecars = rules.SidecarsOf(WithFilesOfTheOtherFolder, Culled);
            }

            // The RAWs to check, and as Cleanup decides them (see CulledAndUnconvertedRaws), with the sidecars it deletes
            private List<ExifFile> RawsToCheck { get; }

            private List<ExifFile> Culled { get; }

            private List<ExifFile> OfUnconvertedTypes { get; }

            private SidecarsToDelete Sidecars { get; }

            // Deletes nothing, and says in every line what it would do (see Delete and Keep)
            private bool Simulate { get; }

            private readonly IReporter reporter;

            // The JPG and RAW folders of the run
            private Raw Rules { get; }

            private DirectoryInfo Folder { get; }

            private List<ExifFile> Files { get; }

            // For a RAW or a JPG folder itself, the files of the other folder (see FilesOfTheOtherFolder): the JPG folder's JPGs or
            // the RAW folder's RAWs for the decision, and their hash and error files whose files are gone to delete
            private List<ExifFile> FilesOfTheOtherFolder { get; }

            private List<ExifFile> WithFilesOfTheOtherFolder { get; }

            // The paths of the listing (with the other folder's), in any letter case, as the paths are compared everywhere
            private HashSet<string> Listed { get; }

            private int rawCount = 0;
            public int RawCount => rawCount;

            public void IncrementRawCount() { lock (this) rawCount++; }

            private int hashCount = 0;
            public int HashCount => hashCount;

            public void IncrementHashCount() { lock (this) hashCount++; }

            private int errCount = 0;
            public int ErrCount => errCount;

            public void IncrementErrCount() { lock (this) errCount++; }

            private int sidecarCount = 0;
            public int SidecarCount => sidecarCount;

            public void IncrementSidecarCount() { lock (this) sidecarCount++; }

            // The counts for the end line: "3 raw, 2 hash, 1 error and 4 XMP sidecar files"
            public string Counts => $"{RawCount} raw, {HashCount} hash, {ErrCount} error and {SidecarCount} XMP sidecar files";

            // Deletes a file, named in the details; a simulation only says it would
            private void Delete(string fileType, string path)
            {
                reporter.Verbose($"{(Simulate ? "Would delete" : "Deleting")} {fileType}: {path}");
                if (!Simulate) File.Delete(path);
            }

            // Names a RAW file that stays in the details, with why
            private void Keep(string why, ExifFile raw)
            {
                reporter.Verbose($"{(Simulate ? "Would keep" : "Keeping")} raw file {why}: {raw.FullName}");
            }

            // Checks the files of one type, several at a time, as a timed step: the progress is in percent of these files, and the
            // end message says how many were checked and deleted. The deleted count is read when the step ends. When it's cancelled,
            // the files in progress are finished and the step doesn't end with a "Checked" message.
            private void CheckFiles(List<ExifFile> files, string fileType, Func<int> deleted, CancellationToken token, Action<ExifFile> check)
            {
                var step = reporter.Step($"Checking {files.Count} {fileType} files...", () => $"Checked {files.Count} {fileType} files: {deleted()} {(Simulate ? "would be deleted" : "deleted")}.", MessageType.Status);
                var done = 0;
                reporter.Progress(0, files.Count);
                var parallelOptions = new ParallelOptions() { MaxDegreeOfParallelism = 4, CancellationToken = token };
                Parallel.ForEach(files, parallelOptions, file =>
                {
                    try
                    {
                        check(file);
                    }
                    finally
                    {
                        reporter.Progress(Interlocked.Increment(ref done), files.Count);
                    }
                });
                step.Dispose();
            }

            public void CleanupRawFiles(CancellationToken token)
            {
                var culledRaws = Culled.ToHashSet();
                var rawsOfUnconvertedTypes = OfUnconvertedTypes.ToHashSet();
                var keptSidecars = Sidecars.Kept.ToLookup(kept => kept.Raw.FullName, StringComparer.OrdinalIgnoreCase);

                CheckFiles(RawsToCheck, "raw", () => RawCount, token, file =>
                {
                    // A RAW found invalid stays (see IsCulledRaw), said in the details
                    if (Rules.IsInRawFolder(file) && Verify.IsMarkedInvalid(file.Name))
                    {
                        Keep("marked invalid", file);
                        return;
                    }

                    // A RAW whose type has no JPG stays (see IsOfUnconvertedType), said in the details and in the warning below
                    if (rawsOfUnconvertedTypes.Contains(file))
                    {
                        Keep("whose type has no JPG", file);
                        return;
                    }

                    if (!culledRaws.Contains(file)) return;

                    IncrementRawCount();
                    Delete("raw file", file.FullName);

                    var hashFile = Verify.GetMd5FileName(file.FileInfo);
                    if (Listed.Contains(hashFile))
                    {
                        IncrementHashCount();
                        Delete("raw hash file", hashFile);
                    }

                    var errFile = Verify.GetErrorFileName(file.FileInfo);
                    if (Listed.Contains(errFile))
                    {
                        IncrementErrCount();
                        Delete("raw error file", errFile);
                    }

                    foreach (var sidecar in Sidecars.OfCulledRaws.GetValueOrDefault(file.FullName, []))
                    {
                        IncrementSidecarCount();
                        Delete("XMP sidecar", sidecar.FullName);
                    }
                    foreach (var kept in keptSidecars[file.FullName])
                        reporter.Verbose($"{(Simulate ? "Would keep" : "Keeping")} XMP sidecar, as {kept.Stays} stays: {kept.Sidecar.FullName}");
                });

                // One line for the whole tree, however many RAW folders it has; the details name each file
                if (OfUnconvertedTypes.Count > 0) reporter.Warning($"{(Simulate ? "Would keep" : "Kept")} {OfUnconvertedTypes.Count} raw files whose type has no JPG.");
            }

            // The XMP sidecars of the RAW folders whose files are gone (see SidecarsOf), as the hash and error files whose files
            // are gone, before the RAWs, which take theirs with them
            public void CleanupSidecarFiles(CancellationToken token)
            {
                var orphans = Sidecars.Orphans.ToHashSet();

                CheckFiles(Sidecars.InRawFolders, "XMP sidecar", () => SidecarCount, token, file =>
                {
                    if (!orphans.Contains(file)) return;
                    IncrementSidecarCount();
                    Delete("XMP sidecar", file.FullName);
                });
            }


            public void CleanupHashFiles(CancellationToken token)
            {
                // Only Hash and Verify's own hash files (see Verify.IsHashFileName), as FolderInfo's status counts them
                var files = WithFilesOfTheOtherFolder.Where(f => Verify.IsHashFileName(f.Name)).ToList();

                CheckFiles(files, "hash", () => HashCount, token, file =>
                {
                    if (!Listed.Contains(Verify.GetFileNameFromMD5(file.FileInfo)))
                    {
                        IncrementHashCount();
                        Delete("hash file", file.FullName);
                    }
                });
            }

            public void CleanupErrorFiles(CancellationToken token)
            {
                var files = WithFilesOfTheOtherFolder.Where(f => f.Name.EndsWith(".error", StringComparison.OrdinalIgnoreCase)).ToList();

                CheckFiles(files, "error", () => ErrCount, token, file =>
                {
                    if (!Listed.Contains(Verify.GetFileNameFromError(file.FileInfo)))
                    {
                        IncrementErrCount();
                        Delete("error file", file.FullName);
                    }
                });
            }
        }

        // Each folder's files by type, then the whole tree's, then its status (see PrintStatus). It writes nothing, and everything
        // comes from one listing, besides a look for the folder's own import marker and for waiting imports in the folders above
        // (one request each), and for a RAW or a JPG folder itself the listing of the other folder alone, so it costs little more
        // on the NAS than listing the folder.
        public void PrintFolderInfo(DirectoryInfo folder, CancellationToken token)
        {
            reporter.Info($"Printing folder info for {folder}");

            var files = Common.GetFilesWithOutput(reporter, folder, "*.*", true, token);
            reporter.Info("");

            foreach (var folderFiles in files.GroupBy(f => f.DirectoryName).OrderBy(g => g.Key))
            {
                reporter.Info($"    {folderFiles.Key}");
                PrintSums(folderFiles.ToList(), "        ");
            }
            reporter.Info("");

            reporter.Info($"{folder}");
            PrintSums(files, "    ");
            reporter.Info("");

            PrintStatus(folder, files, token);
        }

        // The sum, then each file type: the types ignore the letter case (.JPG and .jpg are one), shown in lowercase, in order
        private void PrintSums(List<ExifFile> files, string indent)
        {
            reporter.Info($"{indent}Sum: {files.Count} files {FormatSize(files.Sum(f => f.FileInfo.Length))}");
            foreach (var type in ByType(files))
                reporter.Info($"{indent}{(type.Key.Length > 0 ? type.Key : "(no extension)")}: {type.Count()} files {FormatSize(type.Sum(f => f.FileInfo.Length))}");
        }

        private static IEnumerable<IGrouping<string, ExifFile>> ByType(IEnumerable<ExifFile> files)
        {
            return files.GroupBy(f => f.FileInfo.Extension.ToLowerInvariant()).OrderBy(g => g.Key, StringComparer.Ordinal);
        }

        // What FDR's commands would find in the tree, from the listing alone: the photos and videos Hash and Verify take, the ones
        // without a hash file and the ones marked invalid, the error files, what Cleanup would delete (by its own rules, so with
        // the other folder's files for a RAW or a JPG folder itself), the XMP sidecars too, and the RAWs it would keep as their
        // type has no JPG, the imports and the renames that didn't finish. With -verbose, each file is named.
        private void PrintStatus(DirectoryInfo folder, List<ExifFile> files, CancellationToken token)
        {
            var filesOfTheOtherFolder = FilesOfTheOtherFolder(folder, token);
            var withFilesOfTheOtherFolder = files.Concat(filesOfTheOtherFolder).ToList();
            var listed = new HashSet<string>(withFilesOfTheOtherFolder.Select(f => f.FullName), StringComparer.OrdinalIgnoreCase);
            var photos = Common.GetFiles(files, folder, Verify.DEFAULT_FILTER, true).Where(f => !Common.IsHiddenByName(f.Name)).ToList();
            // An empty hash file is none (see Verify.ListedHashFile)
            var hashFiles = new HashSet<string>(withFilesOfTheOtherFolder.Where(f => f.FileInfo.Length > 0).Select(f => f.FullName), StringComparer.OrdinalIgnoreCase);
            var withoutHash = photos.Where(f => !hashFiles.Contains(Verify.GetMd5FileName(f.FileInfo))).ToList();
            var markedInvalid = photos.Where(f => Verify.IsMarkedInvalid(f.Name)).ToList();
            var errorFiles = files.Where(f => f.Name.EndsWith(".error", StringComparison.OrdinalIgnoreCase)).ToList();
            var (culledRaws, rawsOfUnconvertedTypes) = CulledAndUnconvertedRaws(RawsToCheck(files, folder, filesOfTheOtherFolder), withFilesOfTheOtherFolder);
            var sidecars = SidecarsOf(withFilesOfTheOtherFolder, culledRaws);
            var sidecarsOfCulledRaws = sidecars.OfCulledRaws.Values.SelectMany(ofRaw => ofRaw).OrderBy(sidecar => sidecar.FullName, StringComparer.Ordinal).ToList();
            var orphans = withFilesOfTheOtherFolder.Where(f => (Verify.IsHashFileName(f.Name) && !listed.Contains(Verify.GetFileNameFromMD5(f.FileInfo)))
                || (f.Name.EndsWith(".error", StringComparison.OrdinalIgnoreCase) && !listed.Contains(Verify.GetFileNameFromError(f.FileInfo)))).ToList();
            // The days whose import didn't finish: the markers of the listing, and the folder's own, next to it (a day folder's)
            var unfinishedDays = files.Where(f => f.Name.StartsWith('.') && f.Name.EndsWith(ImportMarkerEnd, StringComparison.OrdinalIgnoreCase))
                .Select(marker => Path.Combine(marker.DirectoryName ?? "", marker.Name[1..^ImportMarkerEnd.Length])).ToList();
            var folderPath = Path.TrimEndingDirectorySeparator(folder.FullName);
            if (folder.Parent != null && File.Exists(Import.GetImportMarker(folderPath))) unfinishedDays.Insert(0, folderPath);
            var waitingDays = WaitingDays(folder, files);
            var renamePlans = files.Where(f => f.Name.Equals(RenamePlanFile.FileName, StringComparison.OrdinalIgnoreCase)).ToList();

            reporter.Info("Status:");
            var photoTypes = string.Join(", ", ByType(photos).Select(type => $"{type.Count()} {type.Key}"));
            reporter.Info($"    Photos and videos: {photos.Count}" + (photos.Count > 0 ? $" ({photoTypes})" : ""));
            Line("Without a hash file", withoutHash, "Hash or Verify would check and hash them");
            Line($"Marked {Verify.InvalidMarker}", markedInvalid);
            Line("Error files", errorFiles);
            Line("RAW files whose JPG is gone", culledRaws, "Cleanup would delete them"
                + (sidecarsOfCulledRaws.Count > 0 ? $", and {sidecarsOfCulledRaws.Count} XMP {(sidecarsOfCulledRaws.Count == 1 ? "sidecar" : "sidecars")} with them" : ""));
            foreach (var sidecar in sidecarsOfCulledRaws)
                reporter.Verbose($"{sidecar.FullName} - XMP sidecars of the RAW files whose JPG is gone");
            Line("RAW files whose type has no JPG", rawsOfUnconvertedTypes, "Cleanup would keep them");
            Line("Hash and error files whose files are gone", orphans, "Cleanup would delete them");
            Line("XMP sidecars whose files are gone", sidecars.Orphans, "Cleanup would delete them");
            var waiting = unfinishedDays.Count(day => waitingDays.ContainsKey(day));
            reporter.Info($"    Unfinished imports: {unfinishedDays.Count}" + (waiting > 0 ? $" ({waiting} waiting, which Import continues)" : ""));
            foreach (var day in unfinishedDays)
                reporter.Verbose(waitingDays.TryGetValue(day, out var waitingImport) ? $"{day} - The import into it waits ({Import.Describe(waitingImport)}), which Import continues" : $"{day} - The import into it didn't finish");
            reporter.Info($"    Unfinished renames: {renamePlans.Count}" + (renamePlans.Count > 0 ? " (the next rename of the folder finishes it)" : ""));
            foreach (var plan in renamePlans)
                reporter.Verbose($"{plan.DirectoryName} - The rename of it didn't finish");

            void Line(string what, List<ExifFile> found, string? consequence = null)
            {
                reporter.Info($"    {what}: {found.Count}" + (found.Count > 0 && consequence != null ? $" ({consequence})" : ""));
                foreach (var file in found)
                    reporter.Verbose($"{file.FullName} - {what}");
            }
        }

        // The end of an unfinished import's marker (see Import.GetImportMarker)
        private const string ImportMarkerEnd = ".importing";

        // The day folders imports wait for (see WaitingImportFile), with their imports, by the places of their photos: from the
        // waiting files of the listing (a destination root in the tree) and of the folders above (the root the folder is in), each
        // place found as Import finds it. A file that can't be read (broken or locked) is a warning, as FolderInfo only tells.
        private Dictionary<string, WaitingImportFile.WaitingImport> WaitingDays(DirectoryInfo folder, List<ExifFile> files)
        {
            var roots = files.Where(f => f.Name.Equals(WaitingImportFile.FileName, StringComparison.OrdinalIgnoreCase)).Select(f => f.DirectoryName ?? "").ToList();
            for (var above = folder.Parent; above != null; above = above.Parent)
                if (File.Exists(WaitingImportFile.PathIn(above.FullName))) roots.Add(above.FullName);

            var days = new Dictionary<string, WaitingImportFile.WaitingImport>(StringComparer.OrdinalIgnoreCase);
            foreach (var root in roots)
            {
                List<WaitingImportFile.WaitingImport> waitings;
                try
                {
                    waitings = WaitingImportFile.Read(root);
                }
                catch (Exception ex) when (ex is InvalidDataException || ex is IOException || ex is UnauthorizedAccessException)
                {
                    reporter.Warning(ex.Message);
                    continue;
                }
                foreach (var waiting in waitings)
                    foreach (var photo in waiting.Photos ?? [])
                    {
                        var day = Path.GetDirectoryName(Path.GetFullPath(Path.Combine(root, photo.Path)));
                        if (day != null) days.TryAdd(day, waiting);
                    }
            }
            return days;
        }

        private static string FormatSize(long size)
        {
            if (size < 1024L) return $"{size}B";

            var dblsize = size / 1024.0;
            if (dblsize < 1024) return $"{Math.Round(dblsize, 3)}kB";

            dblsize /= 1024.0;
            if (dblsize < 1024) return $"{Math.Round(dblsize, 3)}MB";

            dblsize /= 1024.0;
            if (dblsize < 1024) return $"{Math.Round(dblsize, 3)}GB";

            dblsize /= 1024.0;
            if (dblsize < 1024) return $"{Math.Round(dblsize, 3)}TB";

            return $"{size}B";
        }
    }
}
