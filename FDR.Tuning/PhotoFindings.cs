using System.Globalization;
using FDR.Tools.Library;

namespace FDR.Tuning
{
    // By its middle, in the upright picture's pixels
    public sealed record FoundBox(double X, double Y, double Width, double Height);

    // The size is the square root of its area. One that isn't clear doesn't count for Rate.
    public sealed record FoundHead(int X, int Y, int Size, double Score, bool IsClear);

    public sealed record FoundEye(double X, double Y, double Score);

    // Where the camera focused in a photo, and the head and the eye that the AI model finds from there, each time anew, not what Rate kept. About tells
    // it in words.
    public sealed record PhotoFindings(int Width, int Height, IReadOnlyList<FoundBox> Focus, FoundHead? Head, IReadOnlyList<FoundEye> Eyes, IReadOnlyList<string> About)
    {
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
            var focus = place == null ? [] : AnimalOutline.SeedsOf(place, turn).Select(seed => new FoundBox(seed.CentreX * picture.Width, seed.CentreY * picture.Height, seed.Width * picture.Width, seed.Height * picture.Height)).ToList();
            if (AnimalOutline.Find(model, picture, place, turn) is not { } outline) return new PhotoFindings(picture.Width, picture.Height, focus, null, [], [$"The model has nowhere to start from: {whyNoPlace}"]);
            var found = AnimalHead.Of(model, picture, outline);
            var head = new FoundHead(found.X, found.Y, found.Size, found.Score, found.Score >= AnimalHead.ClearScore);
            var eyes = new[] { found.Eye, found.SecondEye }.OfType<EyeSpot>().Select(eye => new FoundEye(eye.X, eye.Y, eye.Score)).ToList();
            return new PhotoFindings(picture.Width, picture.Height, focus, head, eyes,
            [
                TextOf(place!),
                $"Head {TextOf(head.Score)}, {(head.IsClear ? "clear" : $"not clear (clear from {TextOf(AnimalHead.ClearScore)})")}",
                $"Eye {string.Join(" and ", eyes.Select(eye => TextOf(eye.Score)))}",
                .. found.OthersSeen ? ["Other animals seen"] : Array.Empty<string>()
            ]);
        }

        // What the model starts from
        private static string TextOf(AutofocusPlace place) => place.TracksAPart && place.TrackedBox != null
            ? $"The camera tracked {place.Tracked.GetDisplayName()}{(place.Subject is DetectedSubject.NotRecorded or DetectedSubject.Nothing ? "" : $" of {place.Subject.GetDisplayName()}")}"
            : place.PointsInFocus is { Count: > 0 } points ? $"{points.Count} AF point{(points.Count == 1 ? "" : "s")} in focus" : "The AF area";

        private static string TextOf(double score) => score.ToString("0.0", CultureInfo.InvariantCulture);
    }
}
