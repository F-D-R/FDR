using System.Globalization;
using FDR.Tools.Library;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Processing;

namespace FDR.Tuning
{
    // By its middle, in the upright picture's pixels
    public sealed record FoundBox(double X, double Y, double Width, double Height);

    // The size is the square root of its area. One that isn't clear doesn't count for Measure.
    public sealed record FoundHead(int X, int Y, int Size, double Score, bool IsClear);

    public sealed record FoundEye(double X, double Y, double Score);

    // By the version of the model's package. The second eye is another spot that looks like one. Other animals are seen where Measure would look for more
    // heads.
    public sealed record FoundByModel(int ModelVersion, FoundHead Head, IReadOnlyList<FoundEye> Eyes, bool OthersSeen);

    // Where the camera focused in a photo, and what the AI model finds from there, not what Measure kept. Measured is the square at the eye
    // whose sharpness counts, Others are the places taken for other animals. About tells it in words.
    public sealed record PhotoFindings(int Width, int Height, IReadOnlyList<FoundBox> Focus, FoundByModel? Found, FoundBox? Measured, IReadOnlyList<FoundBox> Others, IReadOnlyList<string> About)
    {
        // Of what the model just found, see KeptFindings
        internal double? AnimalSize { get; init; }

        internal static PhotoFindings Of(AiModelSession model, string rawPath)
        {
            // The user may rename or delete it meanwhile
            using var handle = File.OpenHandle(rawPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.RandomAccess);
            return Of(model, new FileParts(handle, 256 * 1024), Path.GetFileName(rawPath));
        }

        internal static PhotoFindings Of(AiModelSession model, FileParts file, string rawName)
        {
            var content = RawContent.Read(file, rawName, true);
            var (place, whyNoPlace, _) = Measuring.ReadPlace(file, content);
            var turn = AiModelSession.TurnOf(content.Metadata);
            using var picture = AiModelSession.UprightPictureOf(file, content);
            if (AnimalOutline.Find(model, picture, place, turn) is not { } outline) return Of(picture.Size, turn, place, whyNoPlace, null, null, []);
            var animal = AnimalHead.Of(model, picture, outline);
            var head = new FoundHead(animal.X, animal.Y, animal.Size, Math.Round(animal.Score, 3), animal.Score >= AnimalHead.ClearScore);
            var eyes = new[] { animal.Eye, animal.SecondEye }.OfType<EyeSpot>().Select(eye => new FoundEye(Math.Round(eye.X, 1), Math.Round(eye.Y, 1), Math.Round(eye.Score, 3))).ToList();
            var square = Measuring.SquareAt(animal.Eye.X, animal.Eye.Y, picture.Size, turn);
            double across = (double)picture.Width / outline.FrameColumns, down = (double)picture.Height / outline.FrameRows;
            var others = outline.Others.Select(piece => new FoundBox(Math.Round((piece.X + piece.Width / 2.0) * across, 1), Math.Round((piece.Y + piece.Height / 2.0) * down, 1), Math.Round(piece.Width * across, 1), Math.Round(piece.Height * down, 1)))
                .Concat(AnimalHead.OtherHeadsOf(model, outline, model.HeadScoresOf(outline.SquarePatches), animal.X, animal.Y, animal.Size).Select(other => new FoundBox(other.X, other.Y, other.Size, other.Size))).ToList();
            return Of(picture.Size, turn, place, whyNoPlace, new FoundByModel(model.Version, head, eyes, animal.OthersSeen), new FoundBox(square.X + square.Width / 2, square.Y + square.Height / 2, square.Width, square.Height), others) with
            {
                AnimalSize = Math.Round(Tools.Library.AnimalSize.Of(animal.Size, animal.BodySize, turn is RotateMode.Rotate90 or RotateMode.Rotate270 ? picture.Width : picture.Height), 1)
            };
        }

        // What was kept of it, without the model, as the file tells the rest
        internal static PhotoFindings Of(KeptFindings kept, FileParts file, string rawName)
        {
            var content = RawContent.Read(file, rawName, true);
            var (place, whyNoPlace, _) = Measuring.ReadPlace(file, content);
            var turn = AiModelSession.TurnOf(content.Metadata);
            content.ReadLargestJpeg(file, out var width, out var height, out _);
            return Of(turn is RotateMode.Rotate90 or RotateMode.Rotate270 ? new Size(height, width) : new Size(width, height), turn, place, whyNoPlace, kept.Found, kept.Measured, kept.Others);
        }

        private static PhotoFindings Of(Size upright, RotateMode turn, AutofocusPlace? place, string? whyNoPlace, FoundByModel? found, FoundBox? measured, IReadOnlyList<FoundBox> others)
        {
            var focus = place == null ? [] : AnimalOutline.SeedsOf(place, turn).Select(seed => new FoundBox(seed.CentreX * upright.Width, seed.CentreY * upright.Height, seed.Width * upright.Width, seed.Height * upright.Height)).ToList();
            return new PhotoFindings(upright.Width, upright.Height, focus, found, measured, others, found == null ? [$"The model has nowhere to start from: {whyNoPlace}"] :
            [
                TextOf(place!),
                $"Head {TextOf(found.Head.Score)}, {(found.Head.IsClear ? "clear" : $"not clear (clear from {TextOf(AnimalHead.ClearScore)})")}",
                $"Eye {string.Join(" and ", found.Eyes.Select(eye => TextOf(eye.Score)))}",
                .. found.OthersSeen ? ["Maybe other animals"] : Array.Empty<string>()
            ]);
        }

        // What the model starts from
        private static string TextOf(AutofocusPlace place) => place.TracksAPart && place.TrackedBox != null
            ? $"The camera tracked {place.Tracked.GetDisplayName()}{(place.Subject is DetectedSubject.NotRecorded or DetectedSubject.Nothing ? "" : $" of {place.Subject.GetDisplayName()}")}"
            : place.PointsInFocus is { Count: > 0 } points ? $"{points.Count} AF point{(points.Count == 1 ? "" : "s")} in focus" : "The AF area";

        private static string TextOf(double score) => score.ToString("0.0", CultureInfo.InvariantCulture);
    }
}
