using FDR.Tools.Library;

namespace FDR.Tuning
{
    // A folder setting on this computer: its path, with the variables filled in, or why it can't be used
    public sealed record FolderOnThisComputer(string? Path, string? Error, string? Note);

    public static class TuningFolders
    {
        // Under the work folder's field; the save compares it with the library's folders too (ErrorOf)
        public static FolderOnThisComputer WorkFolderOf(AppConfig configurations, string folder)
        {
            var (path, error) = PathOf(configurations, folder);
            if (path == null || Directory.Exists(path)) return new FolderOnThisComputer(path, error, null);
            // Where a mistyped name shows, as the folder itself needn't be there yet
            var above = Path.GetDirectoryName(path);
            return above == null || !Directory.Exists(above)
                ? new FolderOnThisComputer(path, $"{above ?? path} can't be found, so the work folder can't be made there.", null)
                : new FolderOnThisComputer(path, null, "It isn't there yet: it's made when it's first needed.");
        }

        // Why a work folder can't be saved, or null. The photo library's folders are given as the library has them.
        public static string? ErrorOf(AppConfig configurations, string workFolder, IEnumerable<string> libraryFolders)
        {
            if (string.IsNullOrWhiteSpace(workFolder)) return "Choose the folder the samples and your answers are kept in.";
            var work = WorkFolderOf(configurations, workFolder);
            if (work.Error != null) return work.Error;
            foreach (var path in libraryFolders.Select(folder => PathOf(configurations, folder).Path).OfType<string>())
            {
                // Else the samples' copies would get into the library as photos
                if (Holds(path, work.Path!)) return $"The work folder can't be in a folder of the photo library, and {work.Path} is in {path}.";
                if (Holds(work.Path!, path)) return $"A folder of the photo library can't be in the work folder, and {path} is in {work.Path}.";
            }
            return null;
        }

        // Whether a folder is the other one or above it
        internal static bool Holds(string folder, string other)
        {
            for (var path = other; path != null; path = Path.GetDirectoryName(path))
                if (ConfigService.PathsAreSame(path, folder)) return true;
            return false;
        }

        private static (string? Path, string? Error) PathOf(AppConfig configurations, string folder)
        {
            string filledIn;
            try
            {
                filledIn = configurations.FillInVariables(folder.Trim());
            }
            catch (InvalidDataException ex)
            {
                // The tool's own Settings page has no variables
                return (null, AppConfig.IsVariableWithoutValue(ex)
                    ? $"\"{folder}\" has a variable without a value on this computer: set it in the web, on the Settings page's Variables tab."
                    : ex.Message);
            }
            // As F: alone is the drive's current folder
            if (!Path.IsPathFullyQualified(filledIn)) return (null, filledIn == "" ? "Choose a folder." : $"{filledIn} isn't a full path.");
            var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(filledIn));
            return File.Exists(path) ? (null, $"{path} is a file, not a folder.") : (path, null);
        }
    }
}
