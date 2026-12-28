using System;
using System.IO;
using Sdcb.SimdCodecs.Abstractions;
using Sdcb.SimdCodecs.Heif;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace FDR.Tools.Library
{
    // The pictures in a phone's HEIC, which are in HEVC, a format of videos, that ImageSharp can't read. They're upright, with
    // their color profile and nothing else of the file's metadata. ImageSharp can't resize them in place, only a clone.
    internal static class HeicContent
    {
        public static bool CanRead(string fileName)
        {
            ArgumentNullException.ThrowIfNull(fileName);
            return Path.GetExtension(fileName).Equals(".heic", StringComparison.OrdinalIgnoreCase);
        }

        public static Image<Rgb24> PictureOf(byte[] heic) => ImageOf(HeifImageDecoder.Decode(heic, DecodeOptions.Default, default));

        // The one the phone made for its lists, or the picture itself if there's none. That takes far longer.
        public static Image<Rgb24> SmallPictureOf(byte[] heic) => HeifImageDecoder.TryDecodeThumbnail(heic, out var small) ? ImageOf(small) : PictureOf(heic);

        private static Image<Rgb24> ImageOf(IDecodedImage decoded)
        {
            using var _ = decoded as IDisposable;
            var pixels = new byte[decoded.Width * decoded.Height * 3];
            if (!decoded.TryCopyTo(pixels, decoded.Width * 3, PixelFormat.Rgb24)) throw new InvalidDataException("Its colors can't be shown.");
            var image = Image.WrapMemory<Rgb24>(pixels, decoded.Width, decoded.Height);
            if (!decoded.Metadata.Icc.IsEmpty) image.Metadata.IccProfile = new(decoded.Metadata.Icc.ToArray());
            return image;
        }
    }
}
