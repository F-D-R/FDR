using FDR.Tools.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FDR.Web.Pages
{
    public class FolderModel : PageModel
    {
        private const string DEFAULT_FOLDER = "/";

        private readonly SelectedFolder selectedFolder;

        public FolderModel(SelectedFolder selectedFolder)
        {
            this.selectedFolder = selectedFolder;
        }

        // Where a folder selector starts: at the field's folder, or from an empty field at the folder selected last in the web;
        // where that isn't there any more (renamed, or on a card taken out), at the nearest folder above it that is, at worst its
        // drive; else at the default
        private DirectoryInfo StartFolder(string? folder)
        {
            var start = string.IsNullOrWhiteSpace(folder) ? selectedFolder.Folder : folder;
            return new DirectoryInfo(Common.NearestExistingFolder(start) ?? DEFAULT_FOLDER);
        }

        public void OnGet()
        {
        }

        public JsonResult OnPostValidateFolder(string? folder)
        {
            Console.WriteLine($"FolderModel.OnPostValidateFolder... {folder}");

            if (!string.IsNullOrWhiteSpace(folder))
                return new JsonResult(new DirectoryInfo(folder).Exists);
            return new JsonResult(false);
        }

        public IActionResult OnGetFolder(string? folder)
        {
            Console.WriteLine($"FolderModel.OnGetFolder... {folder}");

            return Content(StartFolder(folder).FullName);
        }

        public IActionResult OnGetDrives(string? folder)
        {
            Console.WriteLine($"FolderModel.OnGetDrives... {folder}");

            return Partial("/Pages/Shared/Folder/_Drives.cshtml", StartFolder(folder));
        }

        // The folder a selector's Select took, kept for the selectors opened from an empty field; only a folder that's there, as the
        // selector shows no other
        public IActionResult OnPostSelected(string? folder)
        {
            Console.WriteLine($"FolderModel.OnPostSelected... {folder}");

            if (!string.IsNullOrWhiteSpace(folder) && Path.IsPathFullyQualified(folder) && Directory.Exists(folder))
                selectedFolder.Folder = new DirectoryInfo(folder).FullName;
            return new NoContentResult();
        }

        // The subfolders of a folder for the folder selector, only the ones that can be a source or a destination. The operating
        // system's own folders, the hidden and system ones (by their attributes, as Explorer leaves out "protected operating system
        // files", e.g. Config.Msi or the Documents and Settings link), are left out, and by their names the ones the library's
        // listings never go into, which Linux marks neither way, e.g. Synology's @eaDir and #recycle on the NAS (see
        // Common.IsSystemFolder). A dot-folder is left out of the folder selector, as the library doesn't go into one for photos
        // either, but not out of the file selector: on Linux and a Mac the configurations file's default place is ~/.config/FDR.
        // So are the ones that can't be listed (e.g.
        // another user's profile, or /root on Linux), but only on a local drive: each is tried, 8 at a time, which costs next to
        // nothing on a local disk, but on the NAS it took up to seconds for a year's folders the first time, and none of 214 folders
        // there was unlistable (measured on 2026-12-02), so a network drive's folders aren't tried. A folder that can't be listed
        // when it's opened gets the reason, and an error status, so the selector keeps the folder it had.
        public IActionResult OnGetSubfolders(string? folder, bool forFileSelector)
        {
            Console.WriteLine($"FolderModel.OnGetSubfolders... {folder}");

            var di = new DirectoryInfo(folder??DEFAULT_FOLDER);
            if (!di.Exists) { di = new DirectoryInfo(DEFAULT_FOLDER); }

            const FileAttributes operatingSystemOwn = FileAttributes.Hidden | FileAttributes.System;
            try
            {
                var subfolders = di.GetDirectories().Where(d => (d.Attributes & operatingSystemOwn) != operatingSystemOwn && !Common.IsSystemFolder(d.Name) && (forFileSelector || !Common.IsHiddenByName(d.Name))).ToList();
                if (!IsOnNetworkDrive(di))
                    subfolders = subfolders.AsParallel().AsOrdered().WithDegreeOfParallelism(8).Where(d => CanBeListed(d)).ToList();
                return Partial("/Pages/Shared/Folder/_Subfolders.cshtml", new SubfolderList(di.Parent?.FullName, subfolders));
            }
            catch (UnauthorizedAccessException)
            {
                return new ContentResult() { Content = $"{di.FullName} can't be opened: access is denied.", ContentType = "text/plain", StatusCode = StatusCodes.Status403Forbidden };
            }
            catch (IOException ex)
            {
                return new ContentResult() { Content = $"{di.FullName} can't be opened: {ex.Message}", ContentType = "text/plain", StatusCode = StatusCodes.Status500InternalServerError };
            }
        }

        // The JSON files of a folder for the file selector, without the operating system's own; .json in any letter case, also on
        // Linux
        public IActionResult OnGetFiles(string? folder)
        {
            Console.WriteLine($"FolderModel.OnGetFiles... {folder}");

            const FileAttributes operatingSystemOwn = FileAttributes.Hidden | FileAttributes.System;
            try
            {
                var files = new DirectoryInfo(folder ?? DEFAULT_FOLDER).GetFiles("*.json", new EnumerationOptions() { MatchCasing = MatchCasing.CaseInsensitive })
                    .Where(f => (f.Attributes & operatingSystemOwn) != operatingSystemOwn).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
                return Partial("/Pages/Shared/Folder/_Files.cshtml", files);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException)
            {
                return Partial("/Pages/Shared/Folder/_Files.cshtml", new List<FileInfo>());
            }
        }

        // Whether a folder can be listed: its first entry can be read
        private static bool CanBeListed(DirectoryInfo folder)
        {
            try
            {
                using var entries = Directory.EnumerateFileSystemEntries(folder.FullName).GetEnumerator();
                entries.MoveNext();
                return true;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException)
            {
                return false;
            }
        }

        // Whether a folder is on a network drive: a share's path (\\server\share\...), or a folder on the drive whose root is the
        // longest start of its path, with the type Network, e.g. a NAS mapped to a letter. On Linux the drives are the mount points,
        // and an NFS or Samba mount is a network one.
        private static bool IsOnNetworkDrive(DirectoryInfo folder)
        {
            if (folder.FullName.StartsWith(@"\\", StringComparison.Ordinal)) return true;
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var path = WithSeparator(folder.FullName);
            try
            {
                var drive = DriveInfo.GetDrives().Where(d => path.StartsWith(WithSeparator(d.RootDirectory.FullName), comparison)).MaxBy(d => d.RootDirectory.FullName.Length);
                return drive?.DriveType == DriveType.Network;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return false;   // tried then, which is right on a local drive, only slower on a network one
            }

            static string WithSeparator(string path) => path.EndsWith(Path.DirectorySeparatorChar) ? path : path + Path.DirectorySeparatorChar;
        }

    }

    // What the folder selector lists: the folder above (null for a drive's root) and the subfolders
    public sealed record SubfolderList(string? Parent, IReadOnlyList<DirectoryInfo> Folders);
}
