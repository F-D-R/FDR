using System.Collections.Generic;
using System.IO;

namespace FDR.Tools.Library
{
    public class MoveConfig : RenameConfig
    {
        private const string DEFAULT_FILTER = "*.*";

        public override string FileFilter
        {
            get { return string.IsNullOrWhiteSpace(filter) ? DEFAULT_FILTER : filter; }
            set { filter = value; }
        }

        [SettingDescription("The folder of the new files, relative to the source folder. It can contain several folder names separated by slashes, and double dots to go up. Example: \"../some/other/folder\".")]
        public string? RelativeFolder { get; set; }

        public override bool AdditionalFiles { get; set; } = false;

        public RenameConfig GetNewRenameConfig()
        {
            var config = new RenameConfig
            {
                FileFilter = FileFilter,
                AdditionalFiles = AdditionalFiles,
                FilenamePattern = string.IsNullOrWhiteSpace(RelativeFolder) ? FilenamePattern : RelativeFolder + "/" + FilenamePattern,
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
        }
    }
}
