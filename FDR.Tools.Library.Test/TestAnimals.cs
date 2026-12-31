using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace FDR.Tools.Library.Test
{
    // Pictures of a made-up animal and a model that finds it, the tiny one, whose patches are their own pixels: a red body on green,
    // a blue head and a white eye on it, and a second spot of pale yellow that looks nearly as much like an eye
    internal static class TestAnimals
    {
        public const int Width = 1400;
        public const int Height = 1000;

        // The eye's, a little darker than burnt-out light, beside which no edge of the eye's outline is measured
        public static readonly Rgb24 White = new(240, 240, 240);

        public static readonly Rectangle Body = new(400, 250, 600, 500);
        public static readonly Rectangle Head = new(820, 300, 140, 140);
        public static readonly Rectangle Eye = new(880, 344, 40, 40);
        public static readonly Rectangle SecondSpot = new(880, 460, 40, 40);

        // Another animal, smaller, in the picture's lower right corner, and another head on the body, as of two animals touching. Their
        // heads are the eye alone, as white scores 3.5 as a head too: a larger one of one colour would be found at several places of it.
        public static readonly Rectangle AnotherEye = new(1245, 755, 40, 40);
        public static readonly Rectangle EyeOnTheBody = new(455, 655, 40, 40);
        public static readonly (Rectangle Place, Rgb24 Colour)[] Another = [(new(1120, 700, 240, 240), new Rgb24(255, 0, 0)), (AnotherEye, White)];
        public static readonly (Rectangle Place, Rgb24 Colour)[] AnotherHeadOnTheBody = [(EyeOnTheBody, White)];

        // The parts a model folder's learned files find: red against green for the outline, blue for the head, white for the eye. A
        // patch all blue scores 3.78 as a head by default, one at the eye's corner 3.80, and one of the eye's white 2.93 as an eye.
        public static void WriteModelFolder(Platform platform, string folder, float headWeight = 0.5f, byte[]? model = null, bool forGraphicsCards = false)
        {
            TestModelFolders.Write(platform, folder, null, OnnxRuntimeSetUp.RuntimePath, new Dictionary<string, byte[]>
            {
                [AiModel.ModelFileName] = model ?? TestModelFolders.TinyModel(),
                ["outline.bin"] = Finder(0.1f, -0.1f, 0),
                ["head.bin"] = [.. Finder(0, 0, headWeight), .. new byte[AiModel.LearnedFiles["head.bin"] - AiModel.Finder * sizeof(float)]],
                ["eye.bin"] = [.. Finder(0.15f, 0.15f, 0.15f), .. new byte[AiModel.LearnedFiles["eye.bin"] - AiModel.Finder * sizeof(float)]],
            }, forGraphicsCards);
        }

        // A weight for each colour of every pixel, and no bias
        private static byte[] Finder(float red, float green, float blue) =>
            MemoryMarshal.AsBytes(Enumerable.Range(0, AiModel.Finder).Select(number => number == AiModel.NumbersOfAPatch ? 0f : (number % 3) switch { 0 => red, 1 => green, _ => blue }).ToArray().AsSpan()).ToArray();

        public static Image<Rgb24> Picture(bool withHead = true, bool withSecondSpot = false, params (Rectangle Place, Rgb24 Colour)[] more)
        {
            var parts = new List<(Rectangle Place, Rgb24 Colour)> { (Body, new Rgb24(255, 0, 0)) };
            if (withHead) parts.AddRange([(Head, new Rgb24(0, 0, 255)), (Eye, White)]);
            if (withSecondSpot) parts.Add((SecondSpot, new Rgb24(255, 255, 150)));
            parts.AddRange(more);
            var picture = new Image<Rgb24>(Width, Height, new Rgb24(0, 255, 0));
            picture.ProcessPixelRows(rows =>
            {
                for (var y = 0; y < rows.Height; y++)
                    foreach (var (place, colour) in parts.Where(part => y >= part.Place.Top && y < part.Place.Bottom))
                        rows.GetRowSpan(y).Slice(place.Left, place.Width).Fill(colour);
            });
            return picture;
        }

        // The camera focused at the picture's middle, on the body, whichever way the camera was held
        public static AutofocusPlace FocusedInTheMiddle(int width, int height) =>
            new(width, height, new AutofocusBox(width / 2, height / 2, 100, 100), null, FocusMode.NotRecorded, TrackedPart.NotRecorded, DetectedSubject.NotRecorded, null, [new AutofocusBox(width / 2, height / 2, 100, 100)]);
    }
}
