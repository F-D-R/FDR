using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;

namespace FDR.Tools.Library
{
    // A conversion names its JPGs as a rename does (FilenamePattern, with the folder in it), each RAW on its own and only in the
    // folder itself, so it has no text for AdditionalFiles and Recursive: its help leaves them out (see SettingHelp)
    public class ConvertConfig : RenameConfig
    {
        // The RAWs it can convert
        private static readonly string DEFAULT_FILTER = RawContent.FileFilter;

        [DisplayName("Copy EXIF")]
        [SettingDescription("Writes the RAW's EXIF data (the camera, its settings, the date, the orientation, the GPS position) into the JPG, as the JPEG image in the RAW has none. A photo taken in Adobe RGB also gets the Adobe RGB color profile, without which it would look dull. Turned off, the JPG is that image byte for byte.")]
        public bool CopyExif { get; set; } = true;

        [DisplayName("Hash")]
        [SettingDescription("Gives each JPG its hash file as it's made, so Hash doesn't have to read the JPG again. A JPG that comes out damaged gets none, with a warning, and Hash marks it later.")]
        public bool Hash { get; set; } = true;

        [AllowNull]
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
