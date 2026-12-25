using System;
using System.IO;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;

namespace FDR.Tools.Library.Test
{
    // Gray pictures for the measuring's tests, drawn pixel by pixel
    internal static class TestPictures
    {
        // Each pixel's brightness by its place
        public static Image<Rgb24> Gray(int width, int height, Func<int, int, byte> brightness)
        {
            var picture = new Image<Rgb24>(width, height);
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    var value = brightness(x, y);
                    picture[x, y] = new Rgb24(value, value, value);
                }
            return picture;
        }

        // At quality 100, so a gray picture whose edges lie between the 8×8 blocks comes back the same
        public static byte[] Jpeg(Image<Rgb24> picture)
        {
            using var stream = new MemoryStream();
            picture.SaveAsJpeg(stream, new JpegEncoder() { Quality = 100 });
            return stream.ToArray();
        }

        public static byte[] GrayJpeg(int width, int height, Func<int, int, byte> brightness)
        {
            using var picture = Gray(width, height, brightness);
            return Jpeg(picture);
        }

        // An R5 Mark II's full-size JPEG at an eighth of its size, 1024×683, as the AF place's box is scaled to it, with an edge over
        // 3 pixels at the eye's box, at 4956, 3101 of the camera's pixels, 620, 388 of the picture's: its sharpness of 333 is Sharp
        // by the default limits, not very sharp
        public static readonly byte[] EdgeAtTheEye = GrayJpeg(1024, 683, EdgeOver3Pixels);

        // Dark (50) on the left, bright (200) from column 626 on
        public static byte EdgeOver3Pixels(int x, int y) => (byte)Math.Clamp(50 + 50 * (x - 623), 50, 200);
    }
}
