using System.Buffers.Binary;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace FDR.Tuning
{
    // A photo's picture as the wizards show it, and what's kept of one that isn't measured
    internal static class PhotoPicture
    {
        public const int LongestSide = 1920;

        // Upright, and smaller if it's larger than needed, without its EXIF, as that can have the place it was taken at
        public static byte[] SmallOf(byte[] jpeg, int? orientation)
        {
            var size = Image.Identify(jpeg).Size;
            var options = Math.Max(size.Width, size.Height) > LongestSide ? new DecoderOptions() { TargetSize = new Size(LongestSide, LongestSide) } : new DecoderOptions();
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

        // A JPG's identity, as a RAW's picture's is (SmallCopy.IdOf), but without its metadata: filling in its EXIF later doesn't
        // make it another photo
        public static string IdOfJpg(byte[] jpg)
        {
            if (jpg.Length < 4 || jpg[0] != 0xFF || jpg[1] != 0xD8) throw new InvalidDataException("It isn't a JPG.");
            using var picture = new MemoryStream();
            var position = 2;
            while (position + 4 <= jpg.Length && jpg[position] == 0xFF && jpg[position + 1] != 0xDA)
            {
                var length = 2 + BinaryPrimitives.ReadUInt16BigEndian(jpg.AsSpan(position + 2));
                if (position + length > jpg.Length) throw new InvalidDataException("The JPG is cut off.");
                // The application's segments (EXIF, XMP, the color profile) and the comments
                if (jpg[position + 1] is not (>= 0xE0 and <= 0xEF or 0xFE)) picture.Write(jpg, position, length);
                position += length;
            }
            picture.Write(jpg, position, jpg.Length - position);
            return SmallCopy.IdOf(picture.ToArray());
        }
    }
}
