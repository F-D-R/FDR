using FDR.Tools.Library;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace FDR.Tuning
{
    // The part of a photo around an eye to judge
    internal static class EyePicture
    {
        // The page shows all of it at 100%, and its middle half at 200%
        public const int Side = 600;

        // Beyond the photo's edge
        internal static readonly Rgb24 Beyond = new(128, 128, 128);

        // A PNG, so each pixel is as in the photo. What's measured at the eye is kept with it, as the photo is open now.
        public static byte[] Of(SampleStore store, EyeToJudge eye)
        {
            ArgumentNullException.ThrowIfNull(store);
            ArgumentNullException.ThrowIfNull(eye);
            var (picture, turn) = Open(store, eye.Photo);
            using var opened = picture;
            if (!IsMeasured(store, eye))
            {
                var (sharpness, light, detail) = Measuring.AtEye(picture, eye.X, eye.Y, turn);
                store.MeasuredEyes.Add(new MeasuredEye(eye.Photo.Id, eye.X, eye.Y, Measuring.Version, sharpness, light, detail));
            }
            if (turn != RotateMode.None) picture.Mutate(context => context.Rotate(turn));
            using var part = PartOf(picture, eye.X, eye.Y);
            using var png = new MemoryStream();
            part.SaveAsPng(png, new PngEncoder() { ColorType = PngColorType.Rgb, CompressionLevel = PngCompressionLevel.BestSpeed });
            return png.ToArray();
        }

        // As the camera wrote it, with the turn that makes it upright
        public static (Image<Rgb24> Picture, RotateMode Turn) Open(SampleStore store, SamplePhoto photo)
        {
            var file = new FileParts(SmallCopy.Unzip(store.CopyPathOf(photo) ?? throw new InvalidDataException("it has no copy")));
            var content = RawContent.Read(file, photo.Name, true);
            return (Image.Load<Rgb24>(content.ReadLargestJpeg(file, out _, out _, out _)), AiModelSession.TurnOf(content.Metadata));
        }

        public static bool IsMeasured(SampleStore store, EyeToJudge eye) => store.MeasuredEyes.Load().ContainsKey((eye.Photo.Id, eye.X, eye.Y));

        // With the place in its middle, also at the photo's edge
        internal static Image<Rgb24> PartOf(Image<Rgb24> upright, int x, int y)
        {
            var part = new Image<Rgb24>(Side, Side, Beyond);
            int left = x - Side / 2, top = y - Side / 2;
            int from = Math.Max(0, left), to = Math.Min(upright.Width, left + Side);
            if (from >= to) return part;
            upright.ProcessPixelRows(part, (source, target) =>
            {
                for (var row = Math.Max(0, top); row < Math.Min(source.Height, top + Side); row++) source.GetRowSpan(row)[from..to].CopyTo(target.GetRowSpan(row - top)[(from - left)..]);
            });
            return part;
        }
    }
}
