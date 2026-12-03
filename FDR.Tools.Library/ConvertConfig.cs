using System.ComponentModel;
using System.Linq;

namespace FDR.Tools.Library
{
    // A conversion names its JPGs as a rename does (FilenamePattern, with the folder in it), each RAW on its own and only in the
    // folder itself, so it has no text for AdditionalFiles and Recursive: its help leaves them out (see SettingHelp)
    public class ConvertConfig : RenameConfig
    {
        // The RAWs it can convert
        private static readonly string DEFAULT_FILTER = string.Join("|", RawContent.Extensions.Select(extension => "*" + extension));

        [DisplayName("Copy EXIF")]
        [SettingDescription("Defines if the RAW's EXIF data (the camera, its settings, the date, the orientation, the GPS position) should be written into the JPG (true), as the JPEG image in the RAW has none, or the JPG should be that image byte for byte (false).")]
        public bool CopyExif { get; set; } = true;

        [DisplayName("Hash")]
        [SettingDescription("Defines if each JPG should get its hash file as it's made (true), from the bytes it's written of, as Hash would make it, so a later Hash (e.g. the import's hash action) doesn't read the JPG back, or not (false). A JPG that isn't whole gets none, with a warning, and is left to Hash, which marks it.")]
        public bool Hash { get; set; } = true;

        public override string FileFilter
        {
            get { return string.IsNullOrWhiteSpace(filter) ? DEFAULT_FILTER : filter; }
            set { filter = value; }
        }

        // Each RAW on its own: its other files of the same name never go along
        public override bool AdditionalFiles { get; set; } = false;

        public new ConvertConfig Clone()
        {
            return (ConvertConfig)MemberwiseClone();
        }
    }
}
