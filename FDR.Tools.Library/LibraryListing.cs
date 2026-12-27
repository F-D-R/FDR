using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace FDR.Tools.Library
{
    // A folder of the library where it is on this computer, and why it can't be used if it can't be
    internal sealed record LibraryRootFolder(LibraryRoot Root, string? Path, string? Problem)
    {
        public string PathOf(string folder, string name) => System.IO.Path.Combine(Path!, folder.Replace('/', System.IO.Path.DirectorySeparatorChar), name);
    }

    // A photo's file as listed. Its hash file counts only if it's of the file as it is now, which its date tells: the hash file
    // has the date the photo had when it was hashed.
    internal sealed class ListedFile(LibraryRootFolder root, string folder, string name, long size, DateTime modified, bool hasHashFile)
    {
        public LibraryRootFolder Root { get; } = root;

        public string Folder { get; } = folder;

        public string Name { get; } = name;

        public long Size { get; } = size;

        public DateTime Modified { get; } = modified;

        public string PictureID { get; } = BaseName.Of(name);

        public string Path => Root.PathOf(Folder, Name);

        // Until it's read
        public bool HasHashFile { get; set; } = hasHashFile;

        public string? Hash { get; set; }

        public PhotoInfo? Info { get; set; }

        public string? Error { get; set; }

        // Its row in the library, or null if it's new
        public LibraryFile? Row { get; set; }
    }

    // Lists the photos below a folder of the library, without reading them
    internal static class LibraryListing
    {
        // A NAS lists no more folders a second with more at a time
        private const int FoldersAtATime = 16;

        // A hash file of version 1 is an MD5 in base64, 24 characters and maybe a line end, and has no hash of the content
        private const int LongestOfVersion1 = 26;

        public static bool IsPhoto(string fileName) => RawContent.CanRead(fileName) || Raw.IsJpg(fileName) || Path.GetExtension(fileName).Equals(".heic", StringComparison.OrdinalIgnoreCase);

        // The photos from the folder given down, and the folders that couldn't be listed, with why
        public static (IReadOnlyList<ListedFile> Files, int Folders, IReadOnlyList<(string Folder, string Problem)> NotListed) In(LibraryRootFolder root, string start, CancellationToken token)
        {
            var files = new ConcurrentBag<ListedFile>();
            var notListed = new ConcurrentBag<(string, string)>();
            var folders = 0;
            for (IReadOnlyCollection<string> level = [start]; level.Count > 0;)
            {
                var subfolders = new ConcurrentBag<string>();
                try
                {
                    Common.ParallelForEach(level, FoldersAtATime, token, _ => $"Stopped while listing the photos in {root.PathOf(start, "")}. Nothing was saved yet.", List);
                }
                catch (AggregateException exception) when (exception.InnerExceptions.OfType<FolderAwayException>().FirstOrDefault() is { } away)
                {
                    throw new DirectoryNotFoundException(away.Message, away);
                }
                level = subfolders;

                void List(string folder)
                {
                    try
                    {
                        var (photos, found) = Patiently.Do(root.Path!, () => In(root, folder));
                        foreach (var photo in photos) files.Add(photo);
                        foreach (var subfolder in found) subfolders.Add(folder.Length == 0 ? subfolder : $"{folder}/{subfolder}");
                        Interlocked.Increment(ref folders);
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException && exception is not FolderAwayException)
                    {
                        notListed.Add((folder, exception.Message));
                    }
                }
            }
            return (files.OrderBy(file => file.Folder, StringComparer.Ordinal).ThenBy(file => file.Name, StringComparer.Ordinal).ToList(), folders, notListed.ToList());
        }

        // The photos and the subfolders right in a folder, without the hidden and the system's ones. A link to another folder isn't
        // gone into, as it can lead back to one above.
        private static (List<ListedFile> Photos, List<string> Subfolders) In(LibraryRootFolder root, string folder)
        {
            var photos = new List<FileInfo>();
            var hashFiles = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            var subfolders = new List<string>();
            // A NAS sends more names at a time into a larger buffer
            var options = new EnumerationOptions() { AttributesToSkip = FileAttributes.System, IgnoreInaccessible = false, BufferSize = 64 * 1024 };
            foreach (var entry in new DirectoryInfo(root.PathOf(folder, "")).EnumerateFileSystemInfos("*", options))
            {
                if (entry is FileInfo hashFile && Verify.IsHashFileName(entry.Name) && hashFile.Length > LongestOfVersion1) hashFiles[entry.Name] = hashFile.LastWriteTimeUtc;
                if (Common.IsHiddenByName(entry.Name) || entry.Attributes.HasFlag(FileAttributes.Hidden)) continue;
                if (entry is FileInfo file && IsPhoto(file.Name) && (!file.Attributes.HasFlag(FileAttributes.ReparsePoint) || file.LinkTarget == null)) photos.Add(file);
                if (entry is DirectoryInfo subfolder && !Common.IsSystemFolder(subfolder.Name) && !subfolder.Attributes.HasFlag(FileAttributes.ReparsePoint)) subfolders.Add(subfolder.Name);
            }
            return (photos.Select(photo => new ListedFile(root, folder, photo.Name, photo.Length, photo.LastWriteTimeUtc, hashFiles.TryGetValue(Path.GetFileName(Verify.GetMd5FileName(photo)), out var hashed) && IsSameTime(hashed, photo.LastWriteTimeUtc))).ToList(), subfolders);
        }

        // Some drives keep the dates to 2 seconds only
        private static bool IsSameTime(DateTime one, DateTime other) => (one - other).Duration() <= TimeSpan.FromSeconds(2);
    }

    // The folder was there when the work started, and can't be reached anymore
    internal sealed class FolderAwayException(string folderPath) : IOException($"{folderPath} can't be reached anymore.");

    // A network drive fails now and then for a moment, so what failed is tried again
    internal static class Patiently
    {
        internal static IReadOnlyList<TimeSpan> Pauses { get; set; } = [TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(2)];

        public static T Do<T>(string folderPath, Func<T> action)
        {
            for (var tries = 0; ; tries++)
                try
                {
                    return action();
                }
                catch (IOException exception)
                {
                    if (!Directory.Exists(folderPath)) throw new FolderAwayException(folderPath);
                    if (tries >= Pauses.Count || exception is FileNotFoundException or DirectoryNotFoundException) throw;
                    Thread.Sleep(Pauses[tries]);
                }
        }
    }
}
