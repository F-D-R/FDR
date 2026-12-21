using System;
using System.IO;
using System.Linq;
using Microsoft.ML.OnnxRuntime;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace FDR.Tools.Library
{
    // The AI model for a run (see docs/analysis.md, the model, M3): DINOv2 on the processor with the learned files, opened at the
    // run's start and disposed at its end, as it holds the model in memory, the program taking up to about 570 MB while looking.
    // One look at a time, each spread over all the processor's cores by ONNX Runtime itself.
    public sealed class AiModelSession : IDisposable
    {
        // The head's square, 48 x 48 patches
        internal const int SquareSize = 672;

        // The model's average colour, which reads as nothing there, beyond the photo's edges
        internal static readonly Rgb24 Grey = new(124, 116, 104);

        // Of the photos DINOv2 was trained on
        private static readonly float[] ColorAverages = [0.485f, 0.456f, 0.406f];
        private static readonly float[] ColorSpreads = [0.229f, 0.224f, 0.225f];

        private static readonly int Places = AiModel.PlacesOf(SquareSize, SquareSize);

        private readonly InferenceSession session;
        private readonly RunOptions runOptions = new();
        private readonly float[] headPlaces;
        private bool disposed;

        private AiModelSession(InferenceSession session, float[] headPlaces)
        {
            this.session = session;
            this.headPlaces = headPlaces;
        }

        // From a folder the check found installed
        public static AiModelSession Open(Platform platform, AiModelState model)
        {
            ArgumentNullException.ThrowIfNull(platform);
            ArgumentNullException.ThrowIfNull(model);
            if (model.Type != AiModelStateType.Installed) throw new ArgumentException($"The AI model can't be opened: {model.Status}", nameof(model));
            var folder = model.Folder!;
            AiModel.LoadRuntime(AiModel.RuntimePathOf(platform, folder));
            var headPlaces = AiModel.ReadNumbers(Path.Combine(folder, "head.bin"), AiModel.Finder, Places * AiModel.NumbersOfAPatch);
            using var options = new SessionOptions { LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR };
            return new AiModelSession(new InferenceSession(Path.Combine(folder, AiModel.ModelFileName), options), headPlaces);
        }

        // The RAW's largest JPEG, the camera's own picture, turned upright as the camera recorded it
        public static Image<Rgb24> UprightPictureOf(FileInfo raw)
        {
            ArgumentNullException.ThrowIfNull(raw);
            using var handle = File.OpenHandle(raw.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
            var file = new FileParts(handle, 256 * 1024);
            var content = RawContent.Read(file, raw.Name, true);
            var picture = Image.Load<Rgb24>(content.ReadLargestJpeg(file, out _, out _, out _));
            var turn = TurnOf(content.Metadata);
            if (turn != RotateMode.None) picture.Mutate(context => context.Rotate(turn));
            return picture;
        }

        // The orientations cameras write; the mirrored ones are left as they are
        internal static RotateMode TurnOf(RawMetadata metadata) => metadata.ImageEntries.FirstOrDefault(entry => entry.Tag == ExifBlock.OrientationTag)?.Numbers() switch
        {
            [3] => RotateMode.Rotate180,
            [6] => RotateMode.Rotate90,
            [8] => RotateMode.Rotate270,
            _ => RotateMode.None,
        };

        // The square's patches, patch after patch and row after row, each DINOv2's 384 numbers for it with the head's place
        // correction taken off, at length 1, as the head finder and the outline read them
        public float[] Look(Image<Rgb24> picture, Rectangle square)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            float[] input;
            using (var pixels = SquareOf(picture, square)) input = InputOf(pixels);
            using var value = OrtValue.CreateTensorValueFromMemory(input, [1, 3, SquareSize, SquareSize]);
            using var outputs = session.Run(runOptions, [session.InputNames[0]], [value], [session.OutputNames[0]]);
            var numbers = outputs[0].GetTensorDataAsSpan<float>();
            if (numbers.Length != (Places + 1) * AiModel.NumbersOfAPatch) throw new InvalidDataException($"{AiModel.ModelFileName} gave {numbers.Length} numbers for a square; it has to give {(Places + 1) * AiModel.NumbersOfAPatch}.");
            // The first patch's numbers are the whole square's summary
            var patches = numbers[AiModel.NumbersOfAPatch..].ToArray();
            for (var place = 0; place < Places; place++)
            {
                var patch = patches.AsSpan(place * AiModel.NumbersOfAPatch, AiModel.NumbersOfAPatch);
                ToLengthOne(patch);
                var average = headPlaces.AsSpan(place * AiModel.NumbersOfAPatch, AiModel.NumbersOfAPatch);
                for (var number = 0; number < patch.Length; number++) patch[number] -= average[number];
                ToLengthOne(patch);
            }
            return patches;
        }

        // The square at SquareSize pixels, bicubic, what lies beyond the picture's edges in the model's average colour
        internal static Image<Rgb24> SquareOf(Image<Rgb24> picture, Rectangle square)
        {
            ArgumentNullException.ThrowIfNull(picture);
            if (square.Width <= 0 || square.Width != square.Height) throw new ArgumentException($"Not a square: {square}", nameof(square));
            var seen = Rectangle.Intersect(square, picture.Bounds);
            var scale = (double)SquareSize / square.Width;
            var result = new Image<Rgb24>(SquareSize, SquareSize, Grey);
            if (seen.Width > 0 && seen.Height > 0)
            {
                using var part = picture.Clone(context => context.Crop(seen).Resize(Math.Max(1, (int)Math.Round(seen.Width * scale)), Math.Max(1, (int)Math.Round(seen.Height * scale)), KnownResamplers.Bicubic));
                result.Mutate(context => context.DrawImage(part, new Point((int)Math.Round((seen.X - square.X) * scale), (int)Math.Round((seen.Y - square.Y) * scale)), 1f));
            }
            return result;
        }

        // Colour after colour, row after row, scaled as DINOv2 was trained
        internal static float[] InputOf(Image<Rgb24> pixels)
        {
            var area = pixels.Width * pixels.Height;
            var input = new float[3 * area];
            pixels.ProcessPixelRows(rows =>
            {
                for (var y = 0; y < rows.Height; y++)
                {
                    var row = rows.GetRowSpan(y);
                    for (var x = 0; x < row.Length; x++)
                    {
                        var at = y * pixels.Width + x;
                        input[at] = (row[x].R / 255f - ColorAverages[0]) / ColorSpreads[0];
                        input[area + at] = (row[x].G / 255f - ColorAverages[1]) / ColorSpreads[1];
                        input[2 * area + at] = (row[x].B / 255f - ColorAverages[2]) / ColorSpreads[2];
                    }
                }
            });
            return input;
        }

        private static void ToLengthOne(Span<float> numbers)
        {
            var sum = 0.0;
            foreach (var number in numbers) sum += (double)number * number;
            var length = (float)Math.Sqrt(sum);
            for (var at = 0; at < numbers.Length; at++) numbers[at] /= length;
        }

        public void Dispose()
        {
            disposed = true;
            session.Dispose();
            runOptions.Dispose();
        }
    }
}
