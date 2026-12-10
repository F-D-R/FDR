using System.IO;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel;
using System;
using System.Diagnostics.CodeAnalysis;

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

    // The settings of a rename, which Resize and Convert build on. A rename moves files too, with a folder in front of the name in its
    // pattern (e.g. the RAWs into a RAW folder). The help comes from the SettingDescription attributes (see SettingHelp), in the order
    // they're declared here: Resize and Convert have texts of their own where a rename's wouldn't fit, and none for the two settings
    // they don't use (AdditionalFiles, Recursive).
    public class RenameConfig : ConfigPartBase
    {
        private const string DEFAULT_FILTER = "*.*";
        private const string FILENAME_PATTERN_ERROR = "Renaming filename pattern cannot be empty!";
        private const string INVALID_FILENAME_CASE = "Invalid filename case!";
        private const string INVALID_EXTENSION_CASE = "Invalid extension case!";

        protected string? filter;
        [DisplayName("File filter")]
        [SettingDescription("Filter condition for the files to process. Wildcards (*?) are supported. Multiple filters can be defined separated with pipes. Example: \"*.CR3|*.CR2\".")]
        [SettingDescription("Filter condition for the photos to resize. Wildcards (*?) are supported. Multiple filters can be defined separated with pipes. Example: \"*.JPG|*.TIF\". For RAWs, resize their JPGs.", typeof(ResizeConfig))]
        [AllowNull]
        public virtual string FileFilter
        {
            get { return !string.IsNullOrWhiteSpace(filter) ? filter : DEFAULT_FILTER; }
            set { filter = value; }
        }

        [DisplayName("Additional files")]
        [SettingDescription("The files with the same name as the ones renamed (e.g. a RAW's JPG) are renamed with them. Turned off, only the files of the filter are, e.g. to move the RAWs into a RAW folder while their JPGs stay.", typeof(RenameConfig))]
        public virtual bool AdditionalFiles { get; set; } = true;

        [DisplayName("Filename pattern")]
        [Required(ErrorMessage = FILENAME_PATTERN_ERROR)]
        [SettingDescription("The name pattern to rename the files to. With a folder in front of the name, relative to theirs (double dots go up), it moves them there. It can contain static text parts and placeholders described below. Examples: \"{mdate:yyMMdd}_{counter:3}s\", or \"RAW/{name}\" to move the files into a RAW folder.")]
        [SettingDescription("The name pattern of the resized files, which are JPGs, with the folder to put them in in front of the name, relative to the photos' folder (double dots go up). It can contain static text parts and placeholders described below. Example: \"small/{name}\".", typeof(ResizeConfig))]
        [SettingDescription("The name pattern of the JPGs made from the RAWs, with the folder to put them in in front of the name, relative to the RAWs' folder (double dots go up). It can contain static text parts and placeholders described below. A RAW whose JPG already exists (e.g. one the camera saved with it), as .jpg or .jpeg in any letter case, is left alone. Example: \"{name}\", or \"../{name}\" for RAWs in a subfolder.", typeof(ConvertConfig))]
        public string? FilenamePattern { get; set; } = "{name}";

        // Its filename pattern, which says how the files are named and where they go (Convert's too)
        public override string? Summary() => FilenamePattern;

        [DisplayName("Filename case")]
        [Required]
        [Range(0, 2, ErrorMessage = INVALID_FILENAME_CASE)]
        [SettingDescription("The character case of the new filename.")]
        public CharacterCasing FilenameCase { get; set; } = CharacterCasing.unchanged;

        [DisplayName("Extension case")]
        [Required]
        [Range(0, 2, ErrorMessage = INVALID_EXTENSION_CASE)]
        [SettingDescription("The character case of the new file's extension.")]
        [SettingDescription("The character case of the resized JPG's extension, .JPG or .jpg whatever the photo's extension: {CharacterCasing.upper} makes .JPG, {CharacterCasing.lower} .jpg, {CharacterCasing.unchanged} keeps a JPG's case (.JPG and .JPEG make .JPG) and makes .jpg of any other photo (e.g. a .TIF).", typeof(ResizeConfig))]
        [SettingDescription("The character case of the JPG's extension: {CharacterCasing.upper} makes .JPG, {CharacterCasing.lower} and {CharacterCasing.unchanged} .jpg, as the JPG is a new file, whatever the RAW's extension.", typeof(ConvertConfig))]
        public CharacterCasing ExtensionCase { get; set; } = CharacterCasing.lower;

        [SettingDescription("Renames the files in the folder's subfolders too, not only the ones in the folder itself.", typeof(RenameConfig))]
        public bool Recursive { get; set; } = false;

        [DisplayName("Stop on errors")]
        [SettingDescription("Stops at the first error when renaming several files, instead of going on with the others.")]
        [SettingDescription("Stops at the first error when resizing several files, instead of going on with the others.", typeof(ResizeConfig))]
        [SettingDescription("Stops at the first error when converting several files, instead of going on with the others. A RAW whose JPG exists is no error.", typeof(ConvertConfig))]
        public bool StopOnError { get; set; } = true;

        // Gone, as the pattern can hold the folder itself; a move configuration had it, so a rename configuration made of one may too
        [Obsolete("RelativeFolder is gone: put its folder in front of the name in FilenamePattern, e.g. FilenamePattern \"RAW/{name}\" instead of RelativeFolder \"RAW\" with \"{name}\".", true)]
        [JsonProperty]
        private string? RelativeFolder { get; set; }

        public bool NeedsOrdering()
        {
            return FilenamePattern?.Contains("{COUNTER", StringComparison.InvariantCultureIgnoreCase) == true;
        }

        public bool HasExifDate()
        {
            return FilenamePattern?.Contains("{EDATE", StringComparison.InvariantCultureIgnoreCase) == true
                || FilenamePattern?.Contains("{SDATE", StringComparison.InvariantCultureIgnoreCase) == true;
        }

        // A full copy: rename, resize and convert configurations hold only text and simple values
        public RenameConfig Clone()
        {
            return (RenameConfig)MemberwiseClone();
        }

        // A plain rename configuration of the settings a rename takes, for Resize and Convert, which name their files as a rename does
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

        protected override void ValidateOwnSettings()
        {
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
