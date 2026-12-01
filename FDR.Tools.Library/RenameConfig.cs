using System.IO;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel;
using System;

namespace FDR.Tools.Library
{
    [JsonConverter(typeof(StringEnumConverter))]
    public enum CharacterCasing
    {
        [Display(Name = "Upper")]
        upper = 0,
        [Display(Name = "Lower")]
        lower = 1,
        [Display(Name = "Unchanged")]
        unchanged = 2
    }

    // The settings of a rename, which Move and Resize build on. Their help comes from the SettingDescription attributes (see
    // SettingHelp), in the order they're declared here: Move and Resize have texts of their own where a rename's wouldn't fit,
    // and Resize has none for the two settings it doesn't use (AdditionalFiles, Recursive).
    public class RenameConfig : ConfigPartBase
    {
        private const string DEFAULT_FILTER = "*.*";
        private const string FILENAME_PATTERN_ERROR = "Renaming filename pattern cannot be empty!";
        private const string INVALID_FILENAME_CASE = "Invalid filename case!";
        private const string INVALID_EXTENSION_CASE = "Invalid extension case!";

        protected string? filter;
        [DisplayName("File filter")]
        [SettingDescription("Filter condition for the files to process. Wildcards (*?) are supported. Multiple filters can be defined separated with pipes. Example: \"*.CR3|*.CR2\".")]
        public virtual string FileFilter
        {
            get { return !string.IsNullOrWhiteSpace(filter) ? filter : DEFAULT_FILTER; }
            set { filter = value; }
        }

        [DisplayName("Additional files")]
        [SettingDescription("Defines if the additional files with the same name (e.g. the JPG of a RAW) should be renamed too (true) or not (false).", typeof(RenameConfig))]
        [SettingDescription("Defines if the additional files with the same name (e.g. the JPG of a RAW) should be moved too (true) or not (false).", typeof(MoveConfig))]
        public virtual bool AdditionalFiles { get; set; } = true;

        [DisplayName("Filename pattern")]
        [Required(ErrorMessage = FILENAME_PATTERN_ERROR)]
        [SettingDescription("The name pattern to rename the files to. It can contain static text parts and placeholders described below. Example: \"{mdate:yyMMdd}_{counter:3}s\".")]
        [SettingDescription("The name pattern of the moved files, with the folder to move them to in front of the name, relative to theirs (double dots go up). It can contain static text parts and placeholders described below. Example: \"RAW/{name}\".", typeof(MoveConfig))]
        [SettingDescription("The name pattern of the resized files, which are JPGs, with the folder to put them in in front of the name, relative to the photos' folder (double dots go up). It can contain static text parts and placeholders described below. Example: \"small/{name}\".", typeof(ResizeConfig))]
        public string? FilenamePattern { get; set; } = "{name}";

        [DisplayName("Filename case")]
        [Required]
        [Range(0, 2, ErrorMessage = INVALID_FILENAME_CASE)]
        [SettingDescription("The character case of the new filename.")]
        public CharacterCasing FilenameCase { get; set; } = CharacterCasing.unchanged;

        [DisplayName("Extension case")]
        [Required]
        [Range(0, 2, ErrorMessage = INVALID_EXTENSION_CASE)]
        [SettingDescription("The character case of the new file's extension.")]
        public CharacterCasing ExtensionCase { get; set; } = CharacterCasing.lower;

        [SettingDescription("Defines if only the files of the folder should be renamed (false) or the ones in its subfolders as well (true).", typeof(RenameConfig))]
        [SettingDescription("Defines if only the files of the folder should be moved (false) or the ones in its subfolders as well (true).", typeof(MoveConfig))]
        public bool Recursive { get; set; } = false;

        [DisplayName("Stop on errors")]
        [SettingDescription("Defines whether to stop at the first error when renaming several files (true) or to go on with the others (false).")]
        [SettingDescription("Defines whether to stop at the first error when moving several files (true) or to go on with the others (false).", typeof(MoveConfig))]
        [SettingDescription("Defines whether to stop at the first error when resizing several files (true) or to go on with the others (false).", typeof(ResizeConfig))]
        public bool StopOnError { get; set; } = true;

        public bool NeedsOrdering()
        {
            return FilenamePattern?.Contains("{COUNTER", StringComparison.InvariantCultureIgnoreCase) == true;
        }

        public bool HasExifDate()
        {
            return FilenamePattern?.Contains("{EDATE", StringComparison.InvariantCultureIgnoreCase) == true
                || FilenamePattern?.Contains("{SDATE", StringComparison.InvariantCultureIgnoreCase) == true;
        }

        // A full copy: rename, move and resize configurations hold only text and simple values
        public RenameConfig Clone()
        {
            return (RenameConfig)MemberwiseClone();
        }

        public override void Validate()
        {
            base.Validate();

            if (string.IsNullOrWhiteSpace(FilenamePattern)) throw new InvalidDataException(FILENAME_PATTERN_ERROR);

            switch (FilenameCase)
            {
                case CharacterCasing.unchanged:
                case CharacterCasing.lower:
                case CharacterCasing.upper:
                    break;
                default:
                    throw new InvalidDataException(INVALID_FILENAME_CASE);
            }

            switch (ExtensionCase)
            {
                case CharacterCasing.unchanged:
                case CharacterCasing.lower:
                case CharacterCasing.upper:
                    break;
                default:
                    throw new InvalidDataException(INVALID_EXTENSION_CASE);
            }
        }
    }
}
