using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace FDR.Tools.Library
{
    [JsonConverter(typeof(StringEnumConverter))]
    public enum ResizeMethod
    {
        [Display(Name = "Fit in")]
        fit_in = 0,
        [Display(Name = "Max width")]
        max_width = 1,
        [Display(Name = "Max height")]
        max_height = 2,
        [Display(Name = "Stretch")]
        stretch = 3
    }

    // A resize names its files as a move does (FilenamePattern, with the folder in it), but each photo on its own and only in the folder
    // itself, so it has no text for AdditionalFiles and Recursive: its help leaves them out (see SettingHelp)
    public class ResizeConfig : MoveConfig
    {
        private const string DEFAULT_FILTER = "*.JPG";
        private const int DEFAULT_QUALITY = 90;
        private const string INVALID_RESIZE_METHOD = "Invalid resize method!";
        private const string JPG_QUALITY_ERROR = "JPG quality must be between 0 and 100!";

        [DisplayName("Resize method")]
        [Required]
        [Range(0, 3, ErrorMessage = INVALID_RESIZE_METHOD)]
        [SettingDescription("The method of resizing.")]
        public ResizeMethod ResizeMethod { get; set; } = ResizeMethod.fit_in;

        [DisplayName("Max width")]
        [SettingDescription("The maximum width to which the image will be resized.")]
        public int MaxWidth { get; set; }

        [DisplayName("Max height")]
        [SettingDescription("The maximum height to which the image will be resized.")]
        public int MaxHeight { get; set; }

        private int jpgQuality = DEFAULT_QUALITY;

        [DisplayName("JPG quality")]
        [Range(0, 100, ErrorMessage = JPG_QUALITY_ERROR)]
        [SettingDescription("The quality of the resized JPG image, from 0 to 100.")]
        public int JpgQuality
        {
            get { return Math.Max(0, Math.Min(100, jpgQuality)); }
            set { jpgQuality = Math.Max(0, Math.Min(100, value)); }
        }

        [DisplayName("Clear metadata")]
        [SettingDescription("Defines if all the metadata should be erased from the resized image.")]
        public bool ClearMetadata { get; set; }

        public override string FileFilter
        {
            get { return string.IsNullOrWhiteSpace(filter) ? DEFAULT_FILTER : filter; }
            set { filter = value; }
        }

        public new ResizeConfig Clone()
        {
            return (ResizeConfig)MemberwiseClone();
        }

        public override void Validate()
        {
            base.Validate();

            if (MaxWidth <= 0) throw new InvalidDataException("Maximum width must be more than zero!");
            if (MaxHeight <= 0) throw new InvalidDataException("Maximum height must be more than zero!");
            if (JpgQuality < 0 || JpgQuality > 100) throw new InvalidDataException(JPG_QUALITY_ERROR);
            switch (ResizeMethod)
            {
                case ResizeMethod.fit_in:
                case ResizeMethod.max_width:
                case ResizeMethod.max_height:
                case ResizeMethod.stretch:
                    break;
                default:
                    throw new InvalidDataException(INVALID_RESIZE_METHOD);
            }
        }
    }
}
