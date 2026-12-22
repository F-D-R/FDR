using FDR.Tools.Library;

namespace FDR.Tuning
{
    // The samples and the library's list of the work folder the settings name, one of each for the whole tool until they name
    // another
    public sealed class WorkFolder
    {
        private readonly object sync = new();
        private readonly ConfigService configService;
        private readonly TuningSettingsFile settingsFile;
        private SampleStore? store;
        private LibraryList? library;

        public WorkFolder(ConfigService configService, TuningSettingsFile settingsFile)
        {
            this.configService = configService;
            this.settingsFile = settingsFile;
        }

        // Null when none is chosen; one that can't be used is an InvalidDataException, as the settings' other errors
        public SampleStore? Open()
        {
            if (PathOfIt() is not { } path) return null;
            lock (sync)
            {
                if (store?.WorkFolderPath != path) store = new SampleStore(path);
                return store!;
            }
        }

        // As the samples
        public LibraryList? OpenLibrary()
        {
            if (PathOfIt() is not { } path) return null;
            lock (sync)
            {
                if (library?.WorkFolderPath != path) library = new LibraryList(path);
                return library!;
            }
        }

        private string? PathOfIt()
        {
            var folder = settingsFile.Load().Settings.WorkFolder;
            if (string.IsNullOrWhiteSpace(folder)) return null;
            var found = TuningFolders.WorkFolderOf(configService.Current, folder);
            return found.Error == null ? found.Path : throw new InvalidDataException($"The work folder can't be used: {found.Error}");
        }
    }
}
