using System.ComponentModel;
using System.Linq;

namespace FDR.Tools.Library
{
    // A conversion names its JPGs as a move does (FilenamePattern, with the folder in it), each RAW on its own and only in the
    // folder itself, so it has no text for AdditionalFiles and Recursive: its help leaves them out (see SettingHelp)
    public class ConvertConfig : MoveConfig
    {
        // The RAWs it can convert
        private static readonly string DEFAULT_FILTER = string.Join("|", RawContent.Extensions.Select(extension => "*" + extension));

        [DisplayName("Copy EXIF")]
        [SettingDescription("Defines if the RAW's EXIF data (the camera, its settings, the date, the orientation, the GPS position) should be written into the JPG (true), as the JPEG image in the RAW has none, or the JPG should be that image byte for byte (false).")]
        public bool CopyExif { get; set; } = true;

        public override string FileFilter
        {
            get { return string.IsNullOrWhiteSpace(filter) ? DEFAULT_FILTER : filter; }
            set { filter = value; }
        }

        public new ConvertConfig Clone()
        {
            return (ConvertConfig)MemberwiseClone();
        }
    }
}
