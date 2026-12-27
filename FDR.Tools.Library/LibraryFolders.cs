using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FDR.Tools.Library
{
    // A folder added to the library, as it's stored, with its variable. The last full update is the start, in UTC, of the last one
    // that went through all of it.
    public sealed record LibraryFolder(string Path, DateTime? LastFullUpdate);

    // Where a folder is in the library: the one added to the library that has it and the names below that, or else the added ones
    // that are in it, with their names below it
    internal sealed record LibraryPlace(string Path, LibraryRootFolder? Root, string Start, IReadOnlyList<(LibraryRoot Root, string Folder)> Inside);

    // The folders added to the library, on this computer
    public sealed class LibraryFolders
    {
        // Paths are compared as the system compares them
        internal static readonly StringComparison PathComparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        private readonly AppConfig configurations;

        public LibraryFolders(AppConfig configurations)
        {
            ArgumentNullException.ThrowIfNull(configurations);
            this.configurations = configurations;
        }

        internal Func<IReadOnlyList<(string Drive, string Share)>> MappedDrives { get; init; } = FastStoneDatabase.MappedDrives;

        // None if there's no library yet, as nothing is made
        public static IReadOnlyList<LibraryFolder> Read(string libraryPath)
        {
            using var database = LibraryDatabase.OpenToRead(libraryPath);
            return database?.Roots().Select(root => new LibraryFolder(root.Path, root.LastFullUpdate)).ToList() ?? [];
        }

        // The paths of the ones an update of the whole library goes through
        public IReadOnlyList<string> ReachableIn(string libraryPath)
        {
            using var database = LibraryDatabase.OpenToRead(libraryPath);
            return database?.Roots().Select(root => FolderOf(root).Path).OfType<string>().Where(Directory.Exists).ToList() ?? [];
        }

        // For a folder that an update would add to the library, the ones that become part of it. Null for one that's in the library.
        public IReadOnlyList<string>? PartsOfNew(string libraryPath, DirectoryInfo folder)
        {
            using var database = LibraryDatabase.OpenToRead(libraryPath);
            var place = PlaceOf(database?.Roots() ?? [], folder);
            return place.Root == null ? place.Inside.Select(one => one.Root.Path).ToList() : null;
        }

        // Where a folder of the library is on this computer, null if the variable in its path isn't set
        public string? PathOf(PictureFolder folder)
        {
            ArgumentNullException.ThrowIfNull(folder);
            var root = FolderOf(new LibraryRoot(0, folder.Root));
            return root.Path == null ? null : root.PathOf(folder.Path, "");
        }

        internal LibraryRootFolder FolderOf(LibraryRoot root)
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

        internal LibraryPlace PlaceOf(IEnumerable<LibraryRoot> roots, DirectoryInfo folder)
        {
            var drives = MappedDrives();
            var path = AsOnDisk(folder);
            var names = NamesOf(path, drives);
            var inside = new List<(LibraryRoot Root, string Folder)>();
            foreach (var root in roots.Select(FolderOf).Where(root => root.Path != null))
            {
                if (Below(NamesOf(root.Path!, drives), names) is { } start) return new LibraryPlace(path, root, start, []);
                // Only one below is looked up on the disk, as another one may be away
                if (Below(names, NamesOf(root.Path!, drives)) != null) inside.Add((root.Root, Below(names, NamesOf(AsOnDisk(new DirectoryInfo(root.Path!)), drives))!));
            }
            return new LibraryPlace(path, null, "", inside);
        }

        // As the library stores it
        internal string WrittenWithVariable(string path) => FormsOf(path, MappedDrives()).Select(form => configurations.FolderWrittenWithVariable(form, null)).FirstOrDefault(form => form.StartsWith('<')) ?? path;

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
    }
}
