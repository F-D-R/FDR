using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace FDR.Tools.Library
{
    // Where the JPGs and the RAWs are within each folder of photos (AppConfig.JpgFolder and RawFolder): the name of a folder in
    // it, matched in any letter case, or empty for the folder itself. Cleanup and Measure take them when their run starts, so a save
    // meanwhile doesn't change the run.
    public sealed class JpgAndRawFolders
    {
        public JpgAndRawFolders(string jpgFolder, string rawFolder)
        {
            ArgumentNullException.ThrowIfNull(jpgFolder);
            ArgumentNullException.ThrowIfNull(rawFolder);
            JpgFolder = jpgFolder;
            RawFolder = rawFolder;
        }

        public static JpgAndRawFolders Of(AppConfig configurations)
        {
            ArgumentNullException.ThrowIfNull(configurations);
            return new JpgAndRawFolders(configurations.JpgFolder, configurations.RawFolder);
        }

        public string JpgFolder { get; }

        public string RawFolder { get; }

        public bool AreOneFolder => string.Equals(JpgFolder, RawFolder, StringComparison.OrdinalIgnoreCase);

        // In the library, the folder of photos that a folder is, or is the JPG or the RAW folder of
        public PictureFolder PhotoFolderOf(PictureFolder folder)
        {
            ArgumentNullException.ThrowIfNull(folder);
            var above = folder.Path.LastIndexOf('/');
            var name = folder.Path[(above + 1)..];
            var isPartOfOne = name.Equals(RawFolder, StringComparison.OrdinalIgnoreCase) || name.Equals(JpgFolder, StringComparison.OrdinalIgnoreCase);
            return !isPartOfOne ? folder : folder with { Path = above < 0 ? "" : folder.Path[..above] };
        }

        public static bool IsNamed(DirectoryInfo folder, string name)
        {
            ArgumentNullException.ThrowIfNull(folder);
            return string.Equals(folder.Name, name, StringComparison.OrdinalIgnoreCase);
        }

        // The folder of photos whose RAW folder this is: the one above it, or the folder itself with the RAW folder empty, so
        // then every folder is one; null for any other folder
        public DirectoryInfo? PhotoFolderOfRawFolder(DirectoryInfo? folder) => PhotoFolderOf(folder, RawFolder);

        // As for the RAW folder
        public DirectoryInfo? PhotoFolderOfJpgFolder(DirectoryInfo? folder) => PhotoFolderOf(folder, JpgFolder);

        private static DirectoryInfo? PhotoFolderOf(DirectoryInfo? folder, string name)
        {
            if (folder == null) return null;
            if (name.Length == 0) return folder;
            return IsNamed(folder, name) ? folder.Parent : null;
        }

        // The folder of photos of a RAW or a JPG folder given itself, the one above, so a command decides as given that folder,
        // known by the folder's name only; null for any other folder, and with both folders empty, when every folder is one
        public DirectoryInfo? PhotoFolderOfJpgOrRawFolderGiven(DirectoryInfo folder)
        {
            ArgumentNullException.ThrowIfNull(folder);
            return (RawFolder.Length > 0 && IsNamed(folder, RawFolder)) || (JpgFolder.Length > 0 && IsNamed(folder, JpgFolder)) ? folder.Parent : null;
        }

        // The files right in the other folder of the folder of photos, when the folder is its RAW or its JPG folder itself: a RAW
        // folder's JPGs are in the JPG folder, a JPG folder's RAWs in the RAW folder, outside the listing. One listing of that
        // folder alone, not of its subfolders, after one of the folder above's subfolders when the other folder is one, to find
        // it in any letter case; none for any other folder, nor when both are one folder.
        public List<ExifFile> FilesOfTheOtherFolder(DirectoryInfo folder, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(folder);
            if (folder.Parent is not DirectoryInfo photoFolder || AreOneFolder) return [];
            string otherFolder;
            if (RawFolder.Length > 0 && IsNamed(folder, RawFolder)) otherFolder = JpgFolder;
            else if (JpgFolder.Length > 0 && IsNamed(folder, JpgFolder)) otherFolder = RawFolder;
            else return [];
            if (otherFolder.Length == 0) return Common.GetFiles(photoFolder, "*.*", false, token);
            return photoFolder.EnumerateDirectories().Where(subfolder => IsNamed(subfolder, otherFolder)).SelectMany(subfolder => Common.GetFiles(subfolder, "*.*", false, token)).ToList();
        }

        // The JPG folder's path; the listings' paths are compared in any letter case, so it's found as the folder is named
        public string JpgFolderPathOf(DirectoryInfo photoFolder)
        {
            ArgumentNullException.ThrowIfNull(photoFolder);
            return JpgFolder.Length == 0 ? photoFolder.FullName : Path.Combine(photoFolder.FullName, JpgFolder);
        }

        // E.g. for a message: the folder's name, or "the folder itself"
        public static string Shown(string folderName) => folderName.Length == 0 ? "the folder itself" : folderName;
    }
}
