using System;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.ML.OnnxRuntime;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace FDR.Tools.Library
{
    // The AI model for a run (see docs/analysis.md, the model, M3): DINOv2 on the processor with the learned files, opened at the
    // run's start and disposed at its end, as it holds the model in memory, the program taking up to about 570 MB while looking.
    // One look at a time, each spread over all the processor's cores by ONNX Runtime itself; the others wait, until the run is stopped.
    public sealed class AiModelSession : IDisposable
    {
        // The head's square, 48 x 48 patches
        internal const int SquareSize = 672;

        // The whole frame made smaller for the outline's first look, 72 x 48 patches, or 48 x 72 upright
        internal const int FrameLongSide = 1008;
        internal const int FrameShortSide = 672;

        // The pixels around the head looked at closely for the eye, at the photo's full size, 41 x 41 patches
        internal const int CloseSize = 574;

        // The model's average colour, which reads as nothing there, beyond the photo's edges
        internal static readonly Rgb24 Grey = new(124, 116, 104);

        // Of the photos DINOv2 was trained on
        private static readonly float[] ColorAverages = [0.485f, 0.456f, 0.406f];
        private static readonly float[] ColorSpreads = [0.229f, 0.224f, 0.225f];

        private static readonly int Places = AiModel.PlacesOf(SquareSize, SquareSize);
        private static readonly int FramePlaces = AiModel.PlacesOf(FrameLongSide, FrameShortSide);
        private static readonly int ClosePlaces = AiModel.PlacesOf(CloseSize, CloseSize);

        private readonly InferenceSession session;
        private readonly RunOptions runOptions = new();
        private readonly Lock looking = new();
        private readonly CancellationToken token;
        private readonly float[] head;
        private readonly float[] headPlaces;
        private readonly float[] eye;
        private readonly float[] closePlaces;
        private readonly float[] landscapePlaces;
        private readonly float[] portraitPlaces;
        private readonly float[] outline;
        private bool disposed;

        private AiModelSession(AiModelState model, CancellationToken token)
        {
            float[] NumbersOf(string name, int start, int count) => AiModel.ReadNumbers(Path.Combine(model.Folder!, name), start, count);
            Version = model.Version!.Value;
            this.token = token;
            head = NumbersOf("head.bin", 0, AiModel.Finder);
            headPlaces = NumbersOf("head.bin", AiModel.Finder, Places * AiModel.NumbersOfAPatch);
            eye = NumbersOf("eye.bin", 0, AiModel.Finder);
            closePlaces = NumbersOf("eye.bin", AiModel.Finder, ClosePlaces * AiModel.NumbersOfAPatch);
            landscapePlaces = NumbersOf("frame.bin", 0, FramePlaces * AiModel.NumbersOfAPatch);
            portraitPlaces = NumbersOf("frame.bin", FramePlaces * AiModel.NumbersOfAPatch, FramePlaces * AiModel.NumbersOfAPatch);
            outline = NumbersOf("outline.bin", 0, AiModel.Finder);
            using var options = new SessionOptions { LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR };
            session = new InferenceSession(Path.Combine(model.Folder!, AiModel.ModelFileName), options);
        }

        // The model package's, kept with what it measured
        public int Version { get; }

        // From a folder the check found installed. Once the token is cancelled, a look throws instead of waiting for its turn.
        public static AiModelSession Open(Platform platform, AiModelState model, CancellationToken token = default)
        {
            ArgumentNullException.ThrowIfNull(platform);
            ArgumentNullException.ThrowIfNull(model);
            if (model.Type != AiModelStateType.Installed) throw new ArgumentException($"The AI model can't be opened: {model.Status}", nameof(model));
            AiModel.LoadRuntime(AiModel.RuntimePathOf(platform, model.Folder!));
            return new AiModelSession(model, token);
        }

        // The RAW's largest JPEG, the camera's own picture, turned upright as the camera recorded it
        public static Image<Rgb24> UprightPictureOf(FileInfo raw)
        {
            ArgumentNullException.ThrowIfNull(raw);
            using var handle = File.OpenHandle(raw.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
            var file = new FileParts(handle, 256 * 1024);
            return UprightPictureOf(file, RawContent.Read(file, raw.Name, true));
        }

        internal static Image<Rgb24> UprightPictureOf(FileParts file, RawContent content)
        {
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
            using var pixels = SquareOf(picture, square);
            return PatchesOf(pixels, headPlaces);
        }

        // The whole frame's patches as Look gives a square's, with the frame's place correction, for the outline's first look
        public float[] LookAtFrame(Image<Rgb24> upright)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            using var frame = FrameOf(upright);
            return PatchesOf(frame, frame.Height > frame.Width ? portraitPlaces : landscapePlaces);
        }

        // The patches of the pixels around a place, as Look gives a square's, with the close look's place correction
        public float[] LookClosely(Image<Rgb24> upright, int centreX, int centreY)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            using var pixels = SquareOf(upright, new Rectangle(centreX - CloseSize / 2, centreY - CloseSize / 2, CloseSize, CloseSize), CloseSize);
            return PatchesOf(pixels, closePlaces);
        }

        // Halved, then resized, as the outline's first look was learned; a photo of other proportions squeezed to the size
        internal static Image<Rgb24> FrameOf(Image<Rgb24> upright)
        {
            ArgumentNullException.ThrowIfNull(upright);
            var portrait = upright.Height > upright.Width;
            return upright.Clone(context => context
                .Resize(Math.Max(1, upright.Width / 2), Math.Max(1, upright.Height / 2), KnownResamplers.Box)
                .Resize(portrait ? FrameShortSide : FrameLongSide, portrait ? FrameLongSide : FrameShortSide, KnownResamplers.Bicubic));
        }

        // The outline part's score of each patch, animal above 0, background below
        public double[] OutlineScoresOf(float[] patches) => ScoresOf(patches, outline);

        // How much each patch of a square looks like a head's middle
        public double[] HeadScoresOf(float[] patches) => ScoresOf(patches, head);

        // How much each patch of a close look looks like an eye
        public double[] EyeScoresOf(float[] patches) => ScoresOf(patches, eye);

        private static double[] ScoresOf(float[] patches, float[] finder)
        {
            ArgumentNullException.ThrowIfNull(patches);
            var scores = new double[patches.Length / AiModel.NumbersOfAPatch];
            for (var place = 0; place < scores.Length; place++)
            {
                var sum = (double)finder[AiModel.NumbersOfAPatch];
                for (var number = 0; number < AiModel.NumbersOfAPatch; number++) sum += (double)patches[place * AiModel.NumbersOfAPatch + number] * finder[number];
                scores[place] = sum;
            }
            return scores;
        }

        private float[] PatchesOf(Image<Rgb24> pixels, float[] averages)
        {
            var places = AiModel.PlacesOf(pixels.Width, pixels.Height);
            using var value = OrtValue.CreateTensorValueFromMemory(InputOf(pixels), [1, 3, pixels.Height, pixels.Width]);
            using var outputs = Run(value);
            var numbers = outputs[0].GetTensorDataAsSpan<float>();
            if (numbers.Length != (places + 1) * AiModel.NumbersOfAPatch) throw new InvalidDataException($"{AiModel.ModelFileName} gave {numbers.Length} numbers for {pixels.Width} x {pixels.Height} pixels; it has to give {(places + 1) * AiModel.NumbersOfAPatch}.");
            // The first patch's numbers are the whole picture's summary
            var patches = numbers[AiModel.NumbersOfAPatch..].ToArray();
            for (var place = 0; place < places; place++)
            {
                var patch = patches.AsSpan(place * AiModel.NumbersOfAPatch, AiModel.NumbersOfAPatch);
                ToLengthOne(patch);
                var average = averages.AsSpan(place * AiModel.NumbersOfAPatch, AiModel.NumbersOfAPatch);
                for (var number = 0; number < patch.Length; number++) patch[number] -= average[number];
                ToLengthOne(patch);
            }
            return patches;
        }

        private IDisposableReadOnlyCollection<OrtValue> Run(OrtValue value)
        {
            lock (looking)
            {
                token.ThrowIfCancellationRequested();
                return session.Run(runOptions, [session.InputNames[0]], [value], [session.OutputNames[0]]);
            }
        }

        // The square at the size given, bicubic, what lies beyond the picture's edges in the model's average colour
        internal static Image<Rgb24> SquareOf(Image<Rgb24> picture, Rectangle square, int size = SquareSize)
        {
            ArgumentNullException.ThrowIfNull(picture);
            if (square.Width <= 0 || square.Width != square.Height) throw new ArgumentException($"Not a square: {square}", nameof(square));
            var seen = Rectangle.Intersect(square, picture.Bounds);
            var scale = (double)size / square.Width;
            var result = new Image<Rgb24>(size, size, Grey);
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
