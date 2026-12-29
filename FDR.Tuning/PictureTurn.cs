using FDR.Tools.Library;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace FDR.Tuning
{
    // How a RAW's picture is turned to show it upright, told by its JPG, which the user turned: the Canon 10D's RAWs often say it
    // was held lying when it was standing.
    internal static class PictureTurn
    {
        // The photo's longer side as the pictures are compared
        private const int ComparedSide = 96;

        // How alike the two are at least, of 1, and how much more than turned any other way: nearly all are above 0.95, but the
        // ones the user straightened go down to 0.6
        private const double Alike = 0.6;
        private const double MoreAlike = 0.15;

        private static readonly (int Orientation, RotateMode Turn)[] Turns = [(1, RotateMode.None), (3, RotateMode.Rotate180), (6, RotateMode.Rotate90), (8, RotateMode.Rotate270)];

        // By its JPG, or as the camera recorded it when the JPG is gone or doesn't tell
        public static int? OfCrw(byte[] picture, Size photo, string jpgPath, int? recorded)
        {
            try
            {
                var jpg = File.ReadAllBytes(jpgPath);
                return Of(picture, photo, jpg, PhotoInfoReader.Read(jpg).Orientation) ?? recorded;
            }
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException or InvalidDataException or ImageFormatException or NotSupportedException or MetadataExtractor.ImageProcessingException)
            {
                return recorded;
            }
        }

        // The EXIF orientation, or null when the JPG doesn't tell. One the user cut is looked for in the whole photo, as its pixels
        // are the photo's, but straightening can make it a little longer.
        public static int? Of(byte[] picture, Size photo, byte[] jpg, int? jpgOrientation)
        {
            var scale = (double)ComparedSide / Math.Max(photo.Width, photo.Height);
            Size Compared(Size size) => new(Math.Clamp((int)Math.Round(size.Width * scale), 1, ComparedSide), Math.Clamp((int)Math.Round(size.Height * scale), 1, ComparedSide));

            using var part = SmallOf(jpg, Compared(Image.Identify(jpg).Size));
            PhotoPicture.TurnUpright(part, jpgOrientation);
            var partNumbers = NumbersOf(part);
            var mean = partNumbers.Average();
            for (var n = 0; n < partNumbers.Length; n++) partNumbers[n] -= mean;

            using var whole = SmallOf(picture, Compared(photo));
            var found = Turns.Select(turn =>
            {
                using var turned = whole.Clone(context => context.Rotate(turn.Turn));
                return (turn.Orientation, Alike: MostAlike(NumbersOf(turned), turned.Size, partNumbers, part.Size));
            }).OrderByDescending(turn => turn.Alike).ToList();
            return found[0].Alike >= Alike && found[0].Alike - found[1].Alike >= MoreAlike ? found[0].Orientation : null;
        }

        private static Image<L8> SmallOf(byte[] jpeg, Size size)
        {
            var small = Image.Load<L8>(new DecoderOptions() { TargetSize = size * 2 }, jpeg);
            small.Mutate(context => context.Resize(size));
            return small;
        }

        private static double[] NumbersOf(Image<L8> picture)
        {
            var pixels = new L8[picture.Width * picture.Height];
            picture.CopyPixelDataTo(pixels);
            return Array.ConvertAll(pixels, pixel => (double)pixel.PackedValue);
        }

        // The part's correlation with the whole at the place where it's the highest, which a change of brightness or contrast
        // doesn't touch. The part's numbers have a mean of zero.
        private static double MostAlike(double[] whole, Size wholeSize, double[] part, Size partSize)
        {
            var partLength = Math.Sqrt(part.Sum(number => number * number));
            var most = 0.0;
            for (var top = 0; top <= wholeSize.Height - partSize.Height; top++)
                for (var left = 0; left <= wholeSize.Width - partSize.Width; left++)
                {
                    var (sum, squares, products) = (0.0, 0.0, 0.0);
                    for (var y = 0; y < partSize.Height; y++)
                        for (var x = 0; x < partSize.Width; x++)
                        {
                            var number = whole[(top + y) * wholeSize.Width + left + x];
                            sum += number;
                            squares += number * number;
                            products += number * part[y * partSize.Width + x];
                        }
                    var length = Math.Sqrt(Math.Max(0, squares - sum * sum / part.Length)) * partLength;
                    if (length > 0) most = Math.Max(most, products / length);
                }
            return most;
        }
    }
}
