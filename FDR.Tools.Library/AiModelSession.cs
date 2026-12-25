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
    // The AI model for a run (see docs/analysis.md, the model, M3): DINOv2 with the learned files, opened at the run's start and
    // disposed at its end, as it holds the model in memory, the program taking up to about 570 MB while looking. It runs on the
    // computer's separate graphics card, or on the processor if there's none or it fails. One look at a time, on the processor each
    // spread over all its cores by ONNX Runtime itself; the others wait, until the run is stopped.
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

        private readonly string modelPath;
        private readonly IReporter? reporter;
        private InferenceSession session;
        private GraphicsCard? card;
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

        private AiModelSession(Platform platform, AiModelState model, GraphicsCards? graphicsCards, IReporter? reporter, CancellationToken token)
        {
            float[] NumbersOf(string name, int start, int count) => AiModel.ReadNumbers(Path.Combine(model.Folder!, name), start, count);
            Version = model.Version!.Value;
            this.reporter = reporter;
            this.token = token;
            head = NumbersOf("head.bin", 0, AiModel.Finder);
            headPlaces = NumbersOf("head.bin", AiModel.Finder, Places * AiModel.NumbersOfAPatch);
            eye = NumbersOf("eye.bin", 0, AiModel.Finder);
            closePlaces = NumbersOf("eye.bin", AiModel.Finder, ClosePlaces * AiModel.NumbersOfAPatch);
            landscapePlaces = NumbersOf("frame.bin", 0, FramePlaces * AiModel.NumbersOfAPatch);
            portraitPlaces = NumbersOf("frame.bin", FramePlaces * AiModel.NumbersOfAPatch, FramePlaces * AiModel.NumbersOfAPatch);
            outline = NumbersOf("outline.bin", 0, AiModel.Finder);
            modelPath = Path.Combine(model.Folder!, AiModel.ModelFileName);
            session = OpenOnTheGraphicsCard(platform, model, graphicsCards) ?? OpenOnTheProcessor();
        }

        internal static SessionOptions Options() => new() { LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR };

        private InferenceSession OpenOnTheProcessor()
        {
            using var options = Options();
            return new InferenceSession(modelPath, options);
        }

        // Null where the processor is to do it, with why in RunsOn
        private InferenceSession? OpenOnTheGraphicsCard(Platform platform, AiModelState model, GraphicsCards? graphicsCards)
        {
            RunsOn = "the processor, as the graphics card is turned off in the settings";
            if (graphicsCards == null) return null;
            GraphicsCard? found = null;
            try
            {
                found = GraphicsCard.BestOf(graphicsCards.Find());
                RunsOn = found == null ? "the processor, as this computer has no separate graphics card" : $"the processor, as the model folder has no files for {found}";
                if (found == null || !model.ForGraphicsCards) return null;
                var opened = graphicsCards.Open(found, Path.Combine(model.Folder!, AiModel.GraphicsCardFileNamesOn(platform)[0]), modelPath);
                (card, RunsOn) = (found, found.ToString());
                return opened;
            }
            catch (Exception exception) when (exception is OnnxRuntimeException or NotSupportedException)
            {
                RunsOn = "the processor";
                TellItCantBeUsed(found, "can't be used, so the AI model runs on the processor", exception.Message);
                return null;
            }
        }

        // The error itself in the details only, as it's ONNX Runtime's or the driver's, of several lines
        private void TellItCantBeUsed(GraphicsCard? failed, string what, string error)
        {
            var name = failed?.ToString() ?? "the graphics card";
            reporter?.Warning($"{char.ToUpperInvariant(name[0])}{name[1..]} {what}, which takes longer. The error is in the details.");
            reporter?.Verbose($"Error of {name}: {string.Join(' ', error.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))}");
        }

        // The model package's, kept with what it measured
        public int Version { get; }

        // As the run's first lines say it: the graphics card with its name, or the processor and why
        public string RunsOn { get; private set; } = "the processor";

        // On the processor, from a folder the check found installed. Once the token is cancelled, a look throws instead of waiting
        // for its turn.
        public static AiModelSession Open(Platform platform, AiModelState model, CancellationToken token = default) => Open(platform, model, null, null, token);

        // On the computer's separate graphics card where there's one. If it fails, now or at a later look, the reporter is told and
        // the processor goes on.
        internal static AiModelSession Open(Platform platform, AiModelState model, GraphicsCards? graphicsCards, IReporter? reporter, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(platform);
            ArgumentNullException.ThrowIfNull(model);
            if (model.Type != AiModelStateType.Installed) throw new ArgumentException($"The AI model can't be opened: {model.Status}", nameof(model));
            AiModel.LoadRuntime(AiModel.RuntimePathOf(platform, model.Folder!));
            return new AiModelSession(platform, model, graphicsCards, reporter, token);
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
                return (card == null ? null : RunOnTheGraphicsCard(card, value)) ?? RunOnce(value);
            }
        }

        private IDisposableReadOnlyCollection<OrtValue> RunOnce(OrtValue value) => session.Run(runOptions, [session.InputNames[0]], [value], [session.OutputNames[0]]);

        // Null once the card failed, with the model opened on the processor for this look and the later ones. Numbers that aren't
        // any are a failure too, else the photos would be measured without an eye and kept so.
        private IDisposableReadOnlyCollection<OrtValue>? RunOnTheGraphicsCard(GraphicsCard failing, OrtValue value)
        {
            string error;
            try
            {
                var outputs = RunOnce(value);
                if (AllNumbers(outputs[0].GetTensorDataAsSpan<float>())) return outputs;
                outputs.Dispose();
                error = "it gave results that aren't numbers";
            }
            catch (OnnxRuntimeException exception)
            {
                error = exception.Message;
            }
            (card, RunsOn) = (null, "the processor");
            TellItCantBeUsed(failing, "stopped working, so the AI model goes on with the processor", error);
            session.Dispose();
            session = OpenOnTheProcessor();
            return null;
        }

        private static bool AllNumbers(ReadOnlySpan<float> numbers)
        {
            foreach (var number in numbers)
                if (!float.IsFinite(number)) return false;
            return true;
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
