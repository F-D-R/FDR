using System.ComponentModel.DataAnnotations;
using FDR.Tools.Library;

namespace FDR.Tuning
{
    // What may play a role in how sharp an eye looks, beside the sharpness measured
    public enum SharpnessFactor
    {
        [Display(Name = "Size of the animal")]
        Size,
        [Display(Name = "Size of the eye")]
        EyeSize
    }

    // In pixels. Counts is how many times it's doubled from the size that changes nothing.
    public sealed record FactorValue(double Value, double Counts);

    // Measured only at the eye the AI model found, in thousandths. Null if it has too few clear edges for that.
    public sealed record SharpnessOnTheEye(double? Sharpness, int Edges);

    // In the area the AI model found the eye in, with as much around it as each of FoundEyeArea.Around. The size is the width of a circle as large as the
    // area, whose radius is in the photo's own pixels. Without rows it found no eye. One elsewhere in the photo isn't the eye the user judged.
    public sealed record EyeFoundThere(IReadOnlyList<SharpnessOnTheEye> Around, bool IsAtTheEye, FactorValue? Size, double Radius, int Left, int Top, IReadOnlyList<string> Rows);

    // An eye the user found trash, soft, sharp or very sharp. The sharpness is in thousandths, as measured, without any factor. The size is the animal's, null
    // if it isn't known.
    public sealed record JudgedEye(string Sample, int X, int Y, SharpnessAnswer Word, double Sharpness, FactorValue? Size, string Name, string? Camera, string? Lens)
    {
        // Null as long as the AI model hasn't looked for the eye
        public EyeFoundThere? Found { get; init; }

        // What the user said in each round, one after the other, by its name
        public IReadOnlyList<string> Words { get; init; } = [];
    }

    // The user's words about the eyes beside what was measured at them, all from what's kept
    internal sealed class SharpnessResults
    {
        // In pixels, about the middle one of the eyes judged, so the limits stay where they are with it
        private const double EyeSizeThatChangesNothing = 85;

        // In pixels, across and down together. The model's area is around the eye or far from it, but the user can click beside it: of the eyes judged by up
        // to 57 pixels, and the first area elsewhere is 110 away.
        private const double AtTheEye = 80;

        public SharpnessResults(Samples samples, IReadOnlyDictionary<(string Sample, int X, int Y), MeasuredEye> measured, IReadOnlyDictionary<string, KeptFindings> found, IReadOnlyDictionary<string, FoundEyeArea> areas)
        {
            var all = EyeToJudge.AllOf(samples);
            NotJudged = all.Count(eye => eye.Sharpness == null);
            CantJudge = all.Count(eye => eye.Sharpness == SharpnessAnswer.CantJudge);
            var twice = all.Where(eye => eye.Words.Count > 1).ToList();
            JudgedTwice = twice.Count;
            SameTwice = twice.Count(eye => eye.Words[0].Sharpness == eye.Words[1].Sharpness);
            NotSettled = twice.Count(eye => !SharpnessRounds.IsSettled(eye.Words));
            var eyes = new List<JudgedEye>();
            foreach (var eye in JudgedOf(samples))
            {
                if (measured.GetValueOrDefault((eye.Photo.Id, eye.X, eye.Y)) is not { } at) NotMeasured++;
                else if (at.Sharpness.Steepness is not { } steepness) TooFewEdges++;
                else eyes.Add(new JudgedEye(eye.Photo.Id, eye.X, eye.Y, eye.Sharpness!.Value, InThousandths(steepness), SizeOf(eye, found.GetValueOrDefault(eye.Photo.Id)), eye.Photo.Name, eye.Photo.Camera, eye.Photo.Data?.Lens) { Found = FoundThereOf(eye, areas.GetValueOrDefault(eye.Photo.Id)), Words = eye.Words.Select(word => word.Sharpness.GetDisplayName()).ToList() });
            }
            Eyes = eyes;
        }

        public IReadOnlyList<JudgedEye> Eyes { get; }

        public int NotJudged { get; }

        public int CantJudge { get; }

        public int JudgedTwice { get; }

        // With the same word the first two times
        public int SameTwice { get; }

        // Judged more than once, but without one word in the middle yet
        public int NotSettled { get; }

        public int NotMeasured { get; }

        public int TooFewEdges { get; }

        // The ones with a word that is a level
        internal static IEnumerable<EyeToJudge> JudgedOf(Samples samples) => EyeToJudge.AllOf(samples).Where(eye => eye.IsJudged);

        private static double InThousandths(double steepness) => Math.Round(steepness * 1000, 1);

        private static SharpnessOnTheEye InThousandths(SharpnessMeasure at) => new(at.Steepness is { } steepness ? InThousandths(steepness) : null, at.StrongEdges);

        private static EyeFoundThere? FoundThereOf(EyeToJudge eye, FoundEyeArea? found)
        {
            if (found == null) return null;
            if (found is not { Area: { } area, Sharpness: { } sharpness }) return new EyeFoundThere([], false, null, 0, 0, 0, []);
            return new EyeFoundThere(sharpness.Select(InThousandths).ToList(), area.DistanceTo(eye.X, eye.Y) <= AtTheEye, EyeSizeOf(area, eye), Math.Round(area.Radius, 1), area.Left, area.Top, area.Rows);
        }

        // In the pixels the sharpness is measured in, as the animal's
        private static FactorValue EyeSizeOf(EyeArea area, EyeToJudge eye)
        {
            var size = Math.Round(2 * area.Radius * Measuring.ScaleOf(eye.Photo.Data?.Height ?? 0), 1);
            return new FactorValue(size, Math.Log2(size / EyeSizeThatChangesNothing));
        }

        // Only if it's the animal of this eye that the model found
        private static FactorValue? SizeOf(EyeToJudge eye, KeptFindings? found) =>
            found is { Found.Head: { } head, AnimalSize: { } size and > 0 } && Math.Abs(eye.X - head.X) <= head.Size && Math.Abs(eye.Y - head.Y) <= head.Size ? new FactorValue(size, AnimalSize.DoublingsOf(size)) : null;
    }
}
