using FDR.Tools.Library;

namespace FDR.Tuning
{
    // The samples of the work folder the settings name, one store for the whole tool until they name another
    public sealed class WorkFolder
    {
        private readonly object sync = new();
        private readonly ConfigService configService;
        private readonly TuningSettingsFile settingsFile;
        private SampleStore? store;

        public WorkFolder(ConfigService configService, TuningSettingsFile settingsFile)
        {
            this.configService = configService;
            this.settingsFile = settingsFile;
        }

        // Null when none is chosen; one that can't be used is an InvalidDataException, as the settings' other errors
        public SampleStore? Open()
        {
            var folder = settingsFile.Load().Settings.WorkFolder;
            if (string.IsNullOrWhiteSpace(folder)) return null;
            var found = TuningFolders.WorkFolderOf(configService.Current, folder);
            if (found.Error != null) throw new InvalidDataException($"The work folder can't be used: {found.Error}");
            lock (sync)
            {
                if (store?.WorkFolderPath != found.Path) store = new SampleStore(found.Path!);
                return store!;
            }
        }
    }
}
