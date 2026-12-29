using FDR.Tools.Library;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace FDR.Tuning
{
    // A sample's picture as the pages show it
    internal static class PhotoPicture
    {
        // The longest side of a small one, in pixels, as in the web
        public const int SmallSide = Tools.Library.LibraryPhoto.SmallSide;

        // Upright, and smaller if it's larger than needed, without its EXIF, as that can have the place it was taken at
        public static byte[] SmallOf(byte[] jpeg, int? orientation, int longestSide)
        {
            var size = Image.Identify(jpeg).Size;
            var options = Math.Max(size.Width, size.Height) > longestSide ? new DecoderOptions() { TargetSize = new Size(longestSide, longestSide) } : new DecoderOptions();
            using var picture = Image.Load<Rgb24>(options, jpeg);
            TurnUpright(picture, orientation);
            picture.Metadata.XmpProfile = null;
            picture.Metadata.IptcProfile = null;
            using var small = new MemoryStream();
            picture.SaveAsJpeg(small, new JpegEncoder() { Quality = 85 });
            return small.ToArray();
        }

        // By the orientation given, whatever its own EXIF says, which is taken off
        public static void TurnUpright(Image picture, int? orientation)
        {
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.Orientation, (ushort)(orientation ?? 1));
            picture.Metadata.ExifProfile = exif;
            picture.Mutate(context => context.AutoOrient());
            picture.Metadata.ExifProfile = null;
        }

        // Of a sample, from its copy, upright: small, or in the copy's own size
        public static byte[] Of(SamplePhoto sample, string copyPath, bool isSmall)
        {
            if (!copyPath.EndsWith(SmallCopy.Extension, StringComparison.OrdinalIgnoreCase))
            {
                var picture = File.ReadAllBytes(copyPath);
                var orientation = CopyNames.IsSmallPicture(copyPath) ? 1 : sample.Data?.Orientation;
                return isSmall || orientation is > 1 ? SmallOf(picture, orientation, isSmall ? SmallSide : int.MaxValue) : picture;
            }
            var jpg = Conversion.JpgOf(new FileParts(SmallCopy.Unzip(copyPath)), sample.Name, true, isSmall ? SmallSide : int.MaxValue);
            return isSmall ? SmallOf(jpg, PhotoInfoReader.Read(jpg).Orientation, SmallSide) : jpg;
        }
    }
}
