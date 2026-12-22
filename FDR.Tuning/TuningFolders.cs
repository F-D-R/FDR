using FDR.Tools.Library;

namespace FDR.Tuning
{
    // A folder setting on this computer: its path, with the variables filled in, or why it can't be used
    public sealed record FolderOnThisComputer(string? Path, string? Error, string? Note);

    public static class TuningFolders
    {
        // Under the work folder's field, or a sample folder's; the save compares them with each other too (ErrorsOf)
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

        public static FolderOnThisComputer SampleFolderOf(AppConfig configurations, string folder)
        {
            var (path, error) = PathOf(configurations, folder);
            return new FolderOnThisComputer(path, path != null && !Directory.Exists(path) ? $"{path} can't be found." : error, null);
        }

        // The settings' errors: the work folder's, and each sample folder's by its place in the list, one each
        public static (string? WorkFolder, IReadOnlyDictionary<int, string> SampleFolders) ErrorsOf(AppConfig configurations, TuningSettings settings)
        {
            var work = string.IsNullOrWhiteSpace(settings.WorkFolder)
                ? new FolderOnThisComputer(null, "Choose the folder the samples and your answers are kept in.", null)
                : WorkFolderOf(configurations, settings.WorkFolder);
            var errors = new Dictionary<int, string>();
            var before = new List<string>();
            for (var index = 0; index < settings.SampleFolders.Count; index++)
            {
                var sample = SampleFolderOf(configurations, settings.SampleFolders[index].Folder);
                var error = sample.Error;
                if (error == null && before.Any(path => ConfigService.PathsAreSame(path, sample.Path!))) error = $"{sample.Path} is in the list already.";
                // The photos are only ever read, and the samples kept aren't offered as photos again
                if (error == null && work.Path != null && Holds(sample.Path!, work.Path)) error = $"The work folder can't be in a sample folder, and {work.Path} is in {sample.Path}.";
                if (error == null && work.Path != null && Holds(work.Path, sample.Path!)) error = $"A sample folder can't be in the work folder, and {sample.Path} is in {work.Path}.";
                if (error != null) errors.Add(index, error);
                else before.Add(sample.Path!);
            }
            return (work.Error, errors);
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
