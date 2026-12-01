using System.IO;
using Newtonsoft.Json;

namespace FDR.Tools.Library
{
    // A move is a rename whose pattern puts the files in another folder (e.g. "RAW/{name}"), with other defaults: every file,
    // without its additional files
    public class MoveConfig : RenameConfig
    {
        private const string DEFAULT_FILTER = "*.*";

        public override string FileFilter
        {
            get { return string.IsNullOrWhiteSpace(filter) ? DEFAULT_FILTER : filter; }
            set { filter = value; }
        }

        public override bool AdditionalFiles { get; set; } = false;

        // RelativeFolder is gone (2026-12-01): it only put a folder in front of the pattern, which the pattern can hold itself,
        // and it came from nowhere else but the configuration. It's still read from the settings file, so a configuration that
        // has it doesn't run without it, putting its files somewhere else: Validate gives the pattern to write instead. Private, so
        // nothing else sees it (the help, the web).
        [JsonProperty]
        private string? RelativeFolder { get; set; }

        public RenameConfig GetNewRenameConfig()
        {
            var config = new RenameConfig
            {
                FileFilter = FileFilter,
                AdditionalFiles = AdditionalFiles,
                FilenamePattern = FilenamePattern,
                FilenameCase = FilenameCase,
                ExtensionCase = ExtensionCase,
                Recursive = Recursive,
                StopOnError = StopOnError
            };
            return config;
        }

        public new MoveConfig Clone()
        {
            return (MoveConfig)MemberwiseClone();
        }

        public override void Validate()
        {
            base.Validate();

            if (string.IsNullOrWhiteSpace(FileFilter)) throw new InvalidDataException("Filename filter cannot be empty!");
            if (!string.IsNullOrWhiteSpace(RelativeFolder))
                throw new InvalidDataException($"{nameof(RelativeFolder)} is gone: put the folder in front of the name in {nameof(FilenamePattern)}, as \"{RelativeFolder.TrimEnd('/', '\\')}/{FilenamePattern}\".");
        }
    }
}
