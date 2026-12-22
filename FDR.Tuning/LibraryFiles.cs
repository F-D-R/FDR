using FDR.Tools.Library;

namespace FDR.Tuning
{
    // A photo as the listing has it, and where its file and, of a RAW, its JPG are
    internal sealed record ListedPhoto(LibraryPhoto Photo, string Path, string? JpgPath);

    // A folder of photos, with the ones in its RAW and its JPG folder
    internal sealed record ListedFolder(string Path, IReadOnlyList<ListedPhoto> Photos);

    // Finds the photos by their files' names, so nothing is read of them yet
    internal static class LibraryFiles
    {
        // The photos and the subfolders right in a folder, without the hidden and the system's ones. A link to another folder
        // isn't gone into, as it can lead back to one above.
        public static (IReadOnlyList<FileInfo> Photos, IReadOnlyList<DirectoryInfo> Subfolders) In(DirectoryInfo folder)
        {
            var photos = new List<FileInfo>();
            var subfolders = new List<DirectoryInfo>();
            // A NAS sends more names at a time into a larger buffer
            var options = new EnumerationOptions() { AttributesToSkip = FileAttributes.System | FileAttributes.Hidden, IgnoreInaccessible = false, BufferSize = 64 * 1024 };
            foreach (var entry in folder.EnumerateFileSystemInfos("*", options))
            {
                if (Common.IsHiddenByName(entry.Name)) continue;
                if (entry is FileInfo file && (RawContent.CanRead(file.Name) || Raw.IsJpg(file.Name))) photos.Add(file);
                if (entry is DirectoryInfo subfolder && !Common.IsSystemFolder(subfolder.Name) && !subfolder.Attributes.HasFlag(FileAttributes.ReparsePoint)) subfolders.Add(subfolder);
            }
            return (photos, subfolders);
        }

        // The files of each folder made into photos, the newest day first, then the folders without a day in their name
        public static IReadOnlyList<ListedFolder> FoldersOf(IEnumerable<(DirectoryInfo Folder, IReadOnlyList<FileInfo> Photos)> listed, JpgAndRawFolders folders)
        {
            return listed.Where(folder => folder.Photos.Count > 0)
                .GroupBy(folder => (folders.PhotoFolderOfJpgOrRawFolderGiven(folder.Folder) ?? folder.Folder).FullName, PhotoLibrary.FolderComparer)
                .Select(group => new ListedFolder(group.Key, PhotosOf(group.Key, group.SelectMany(folder => folder.Photos).ToList())))
                .OrderByDescending(folder => LibraryFolder.DayOf(folder.Path) ?? DateOnly.MinValue)
                .ThenByDescending(folder => folder.Path, StringComparer.Ordinal)
                .ToList();
        }

        private static List<ListedPhoto> PhotosOf(string folderPath, IReadOnlyList<FileInfo> files)
        {
            static string NameOf(FileInfo file) => Path.GetFileNameWithoutExtension(file.Name);
            ListedPhoto ListedOf(FileInfo file, IReadOnlyList<FileInfo> jpgs) => new(
                new LibraryPhoto(Path.GetRelativePath(folderPath, file.FullName).Replace(Path.DirectorySeparatorChar, '/'), file.Length, file.LastWriteTimeUtc, jpgs.Count > 0, null, null, null, null, null, null, null, null, null, null, null),
                file.FullName,
                (jpgs.FirstOrDefault(jpg => string.Equals(NameOf(jpg), NameOf(file), StringComparison.OrdinalIgnoreCase)) ?? jpgs.FirstOrDefault())?.FullName);

            // The same name twice, as a CR2 and a DNG made of it, is one photo
            var raws = files.Where(file => !Raw.IsJpg(file.Name)).OrderBy(file => file.FullName, StringComparer.Ordinal).DistinctBy(NameOf, StringComparer.OrdinalIgnoreCase).ToDictionary(NameOf, StringComparer.OrdinalIgnoreCase);
            var jpgs = files.Where(file => Raw.IsJpg(file.Name)).OrderBy(file => file.FullName, StringComparer.Ordinal).ToList();
            var jpgsOfRaws = new Dictionary<string, List<FileInfo>>(StringComparer.OrdinalIgnoreCase);
            var others = new List<FileInfo>();
            foreach (var jpg in jpgs)
            {
                if (RawNameOf(NameOf(jpg), raws) is not { } rawName) others.Add(jpg);
                else if (jpgsOfRaws.TryGetValue(rawName, out var found)) found.Add(jpg);
                else jpgsOfRaws.Add(rawName, [jpg]);
            }
            var otherNames = others.Select(NameOf).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return raws.Select(raw => ListedOf(raw.Value, jpgsOfRaws.GetValueOrDefault(raw.Key, [])))
                .Concat(others.DistinctBy(NameOf, StringComparer.OrdinalIgnoreCase).Where(jpg => !IsVersionOfAnother(NameOf(jpg), otherNames)).Select(jpg => ListedOf(jpg, [])))
                .OrderBy(photo => photo.Photo.Name, StringComparer.Ordinal)
                .ToList();
        }

        // By Cleanup's rule: the RAW's name, and no digit after it; the longest one if more fit
        private static string? RawNameOf(string jpgName, Dictionary<string, FileInfo> raws)
        {
            for (var length = jpgName.Length; length > 0; length--)
                if (Raw.IsJpgOf(jpgName, jpgName[..length]) && raws.ContainsKey(jpgName[..length])) return jpgName[..length];
            return null;
        }

        // A changed version kept beside the photo, as 240517_001c beside 240517_001: the other's name, which ends with a digit, and
        // a mark without one, as a digit would make it a number of its own
        private static bool IsVersionOfAnother(string jpgName, HashSet<string> names)
        {
            for (var length = jpgName.Length - 1; length > 0 && !char.IsAsciiDigit(jpgName[length]); length--)
                if (char.IsAsciiDigit(jpgName[length - 1]) && names.Contains(jpgName[..length])) return true;
            return false;
        }
    }
}
