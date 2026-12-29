using FDR.Tools.Library;

namespace FDR.Tuning
{
    // The photo library for the tool's pages, read again when it changed
    public sealed class LibrarySource
    {
        private readonly object sync = new();
        private readonly ConfigService configService;
        private readonly WorkFolder workFolder;
        private readonly LibraryKept<PhotoLibrary> library = new();
        private (PhotoLibrary Library, SampleStore Store)? followed;

        public LibrarySource(ConfigService configService, WorkFolder workFolder)
        {
            this.configService = configService;
            this.workFolder = workFolder;
        }

        // The samples whose photos were found under another name or in another folder since the tool was started
        public int SamplesMoved { get; private set; }

        // Null if there's no library yet. The samples get the new names of their photos first.
        public PhotoLibrary? Load()
        {
            var configurations = configService.Current;
            var libraryPath = configService.LibraryPath;
            var settings = string.Join('|', configurations.Variables.Select(variable => $"{variable.Key}={variable.Value}").Append(configurations.RawFolder).Append(configurations.JpgFolder));
            var read = library.Load(libraryPath, settings, () => LibraryReader.Read(libraryPath, configurations));
            if (read == null || workFolder.Open() is not { } store) return read;
            lock (sync)
            {
                if (followed == (read, store)) return read;
                SamplesMoved += SamplePlaces.Follow(store, read, configurations);
                followed = (read, store);
            }
            return read;
        }
    }
}
