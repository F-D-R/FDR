using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using SixLabors.ImageSharp.Processing.Processors.Convolution;
using System.Diagnostics.CodeAnalysis;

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

    // The filter that works out the resized image's pixels (see ResizeSampler in ResizeConfig): the resize's own filters, of the
    // same names
    [JsonConverter(typeof(StringEnumConverter))]
    public enum ResizeSampler
    {
        // 0, so a setting left out is this one, as the resize's own default
        [Display(Name = "Bicubic")]
        bicubic = 0,
        [Display(Name = "Box")]
        box,
        [Display(Name = "Catmull-Rom")]
        catmull_rom,
        [Display(Name = "Hermite")]
        hermite,
        [Display(Name = "Lanczos 2")]
        lanczos2,
        [Display(Name = "Lanczos 3")]
        lanczos3,
        [Display(Name = "Lanczos 5")]
        lanczos5,
        [Display(Name = "Lanczos 8")]
        lanczos8,
        [Display(Name = "Mitchell-Netravali")]
        mitchell_netravali,
        [Display(Name = "Nearest neighbor")]
        nearest_neighbor,
        [Display(Name = "Robidoux")]
        robidoux,
        [Display(Name = "Robidoux sharp")]
        robidoux_sharp,
        [Display(Name = "Spline")]
        spline,
        [Display(Name = "Triangle")]
        triangle,
        [Display(Name = "Welch")]
        welch
    }

    // Whether and how the resized image is sharpened (see Sharpening in ResizeConfig)
    [JsonConverter(typeof(StringEnumConverter))]
    public enum Sharpening
    {
        // 0, so a setting left out is this one: no sharpening, as before
        [Display(Name = "None")]
        none = 0,
        [Display(Name = "Gaussian")]
        gaussian
    }

    // The color model of a resized JPG, and for YCbCr how much of the color resolution it keeps (see JpgColorType in
    // ResizeConfig). "default" sets none, so the encoder keeps what the source JPG has.
    [JsonConverter(typeof(StringEnumConverter))]
    public enum JpgColorType
    {
        // 0, so a setting left out is this one; the encoder gets no color type for it (null, see Resize.EncoderColorTypeOf), not
        // its own 0 (4:2:0)
        [Display(Name = "Default (as the source)")]
        @default = 0,
        [Display(Name = "YCbCr 4:4:4 (full color)")]
        ycbcr_444,
        [Display(Name = "YCbCr 4:2:2")]
        ycbcr_422,
        [Display(Name = "YCbCr 4:2:0")]
        ycbcr_420,
        [Display(Name = "YCbCr 4:1:1")]
        ycbcr_411,
        [Display(Name = "YCbCr 4:1:0")]
        ycbcr_410,
        [Display(Name = "Grayscale")]
        luminance,
        [Display(Name = "RGB")]
        rgb,
        [Display(Name = "CMYK")]
        cmyk,
        [Display(Name = "YCCK")]
        ycck
    }

    // What happens to a photo's color (ICC) profile when it's read for a resize (see ColorProfileHandling in ResizeConfig): the
    // decoder's own handlings, of the same names
    [JsonConverter(typeof(StringEnumConverter))]
    public enum ColorProfileHandling
    {
        // 0, so a setting left out is this one, as the decoder's own default
        [Display(Name = "Preserve")]
        preserve = 0,
        [Display(Name = "Compact (remove sRGB profiles)")]
        compact,
        [Display(Name = "Convert to sRGB")]
        convert
    }

    // A resize names its files as a rename does (FilenamePattern, with the folder in it), but each photo on its own and only in the
    // folder itself, so it has no text for AdditionalFiles and Recursive: its help leaves them out (see SettingHelp)
    public class ResizeConfig : RenameConfig
    {
        private const string DEFAULT_FILTER = "*.JPG";
        private const int DEFAULT_QUALITY = 90;
        private const string INVALID_RESIZE_METHOD = "Invalid resize method!";
        private const string JPG_QUALITY_ERROR = "JPG quality must be between 0 and 100!";
        private const string SHARPENING_SIGMA_ERROR = "Sharpening sigma must be more than 0!";

        [DisplayName("Resize method")]
        [Required]
        [Range(0, 3, ErrorMessage = INVALID_RESIZE_METHOD)]
        [SettingDescription("The method of resizing.")]
        public ResizeMethod ResizeMethod { get; set; } = ResizeMethod.fit_in;

        [DisplayName("Resize sampler")]
        [SettingDescription("The filter that works out the resized image's pixels from the photo's: {ResizeSampler.bicubic} is smooth, a little soft; {ResizeSampler.lanczos3} and {ResizeSampler.robidoux_sharp} are sharper, {ResizeSampler.lanczos5} and {ResizeSampler.lanczos8} even more, with a risk of halos at hard edges; {ResizeSampler.mitchell_netravali} and {ResizeSampler.robidoux} are softer; {ResizeSampler.box} averages; {ResizeSampler.nearest_neighbor} doesn't blend at all (for pixel art).")]
        public ResizeSampler ResizeSampler { get; set; } = ResizeSampler.bicubic;

        [DisplayName("Sharpening")]
        [SettingDescription("Sharpens the resized image: {Sharpening.none} doesn't, {Sharpening.gaussian} with a Gaussian sharpening filter of {ResizeConfig.SharpeningSigma}.")]
        public Sharpening Sharpening { get; set; } = Sharpening.none;

        [DisplayName("Sharpening sigma")]
        [Range(0.01, 100, ErrorMessage = SHARPENING_SIGMA_ERROR)]
        [SettingDescription("The strength of {Sharpening.gaussian} sharpening: the sigma of its Gaussian, in pixels of the resized image, more than 0. A larger one sharpens coarser detail, and more of it.")]
        public float SharpeningSigma { get; set; } = GaussianSharpenProcessor.DefaultSigma;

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

        [DisplayName("JPG color type")]
        [SettingDescription("The color model of the resized JPG image and, for YCbCr, how much of the color resolution it keeps: {JpgColorType.ycbcr_444} all of it, which keeps the colors sharp at the edges (e.g. around the subject) in a file about a third larger, {JpgColorType.ycbcr_422} half across, {JpgColorType.ycbcr_420} half across and down, as in camera JPGs; {JpgColorType.luminance} makes a grayscale image. With {JpgColorType.default} the encoder keeps what the source JPG has ({JpgColorType.ycbcr_420} for a source that isn't a JPG).")]
        public JpgColorType JpgColorType { get; set; } = JpgColorType.@default;

        [DisplayName("Clear metadata")]
        [SettingDescription("Erases all the metadata from the resized image (e.g. the EXIF and the color profile).")]
        public bool ClearMetadata { get; set; }

        [DisplayName("Color profile handling")]
        [SettingDescription("What happens to the photo's color (ICC) profile when it's read: {ColorProfileHandling.preserve} keeps the profile and the colors as they are, {ColorProfileHandling.compact} removes a standard sRGB profile (as sRGB is what's assumed without one), {ColorProfileHandling.convert} turns the colors into sRGB and drops the profile. With {ResizeConfig.ClearMetadata} the profile is always converted, as the profile is cleared, and a photo in another color space (e.g. Adobe RGB) would show wrong colors without it.")]
        public ColorProfileHandling ColorProfileHandling { get; set; } = ColorProfileHandling.preserve;

        [AllowNull]
        public override string FileFilter
        {
            get { return string.IsNullOrWhiteSpace(filter) ? DEFAULT_FILTER : filter; }
            set { filter = value; }
        }

        // Each photo on its own: its other files of the same name never go along
        public override bool AdditionalFiles { get; set; } = false;

        public new ResizeConfig Clone()
        {
            return (ResizeConfig)MemberwiseClone();
        }

        // A rename configuration's checks too
        // The resize method and the size, which tell resizes apart more than their filename patterns: only the size the method
        // uses, as max width leaves the height to the photo's proportions, and max height the width
        public override string? Summary() => ResizeMethod switch
        {
            ResizeMethod.max_width => $"{ResizeMethod.GetDisplayName()} {MaxWidth}",
            ResizeMethod.max_height => $"{ResizeMethod.GetDisplayName()} {MaxHeight}",
            _ => $"{ResizeMethod.GetDisplayName()} {MaxWidth} x {MaxHeight}"
        };

        protected override void ValidateOwnSettings()
        {
            base.ValidateOwnSettings();

            if (MaxWidth <= 0) throw new InvalidDataException("Maximum width must be more than zero!");
            if (MaxHeight <= 0) throw new InvalidDataException("Maximum height must be more than zero!");
            if (JpgQuality < 0 || JpgQuality > 100) throw new InvalidDataException(JPG_QUALITY_ERROR);
            if (!Enum.IsDefined(ResizeSampler)) throw new InvalidDataException("Invalid resize sampler!");
            if (!Enum.IsDefined(Sharpening)) throw new InvalidDataException("Invalid sharpening!");
            if (!(SharpeningSigma > 0)) throw new InvalidDataException(SHARPENING_SIGMA_ERROR);
            if (!Enum.IsDefined(JpgColorType)) throw new InvalidDataException("Invalid JPG color type!");
            if (!Enum.IsDefined(ColorProfileHandling)) throw new InvalidDataException("Invalid color profile handling!");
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
