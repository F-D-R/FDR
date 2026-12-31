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
        EyeSize,
        [Display(Name = "ISO")]
        Iso,
        [Display(Name = "Fine detail around the eye")]
        Detail
    }

    // Counts is how many times it's doubled from the value that changes nothing, with the sign it has in the sharpness
    public sealed record FactorValue(double Value, double Counts);

    // Measured only at the eye the user marked, in thousandths. Null if it has too few clear edges for that.
    public sealed record SharpnessOnTheEye(double? Sharpness, int Edges);

    // In the area the AI model found the eye in, in thousandths, null if it has too few clear edges. The size is the number of its blocks. Without rows it
    // found no eye. One elsewhere in the photo isn't the eye the user judged.
    public sealed record EyeFoundThere(double? Sharpness, int Edges, bool IsAtTheEye, FactorValue? Size, int Left, int Top, IReadOnlyList<string> Rows);

    // An eye the user found trash, soft, sharp or very sharp. The sharpness is in thousandths, as measured, without any factor. A factor that isn't known
    // isn't there.
    public sealed record JudgedEye(string Sample, int X, int Y, SharpnessAnswer Word, double Sharpness, IReadOnlyDictionary<SharpnessFactor, FactorValue> Factors, string Name, string? Camera, string? Lens)
    {
        // Null as long as the eye isn't marked or measured there
        public SharpnessOnTheEye? OnTheEye { get; init; }

        // Null as long as the AI model hasn't looked for the eye
        public EyeFoundThere? Found { get; init; }

        // What the user said in each round, one after the other, by its name
        public IReadOnlyList<string> Words { get; init; } = [];
    }

    // The user's words about the eyes beside what was measured at them, all from what's kept
    internal sealed class SharpnessResults
    {
        // About the middle ones of the eyes judged, so the limits stay where they are with these factors. The eye's size is in pixels.
        private const double EyeSizeThatChangesNothing = 60;
        private const double BlocksThatChangeNothing = 49;
        private const double IsoThatChangesNothing = 1000;
        private const double DetailThatChangesNothing = 70;

        // In pixels, across and down together. The model's area is around the eye or far from it, but the user can click a little beside it.
        private const double AtTheEye = 40;

        public SharpnessResults(Samples samples, IReadOnlyDictionary<(string Sample, int X, int Y), MeasuredEye> measured, IReadOnlyDictionary<(string Sample, EyeLine Line), MarkedEye> marked, IReadOnlyDictionary<string, KeptFindings> found, IReadOnlyDictionary<string, FoundEyeArea> areas)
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
                else eyes.Add(new JudgedEye(eye.Photo.Id, eye.X, eye.Y, eye.Sharpness!.Value, InThousandths(steepness), FactorsOf(eye, at, found.GetValueOrDefault(eye.Photo.Id)), eye.Photo.Name, eye.Photo.Camera, eye.Photo.Data?.Lens) { OnTheEye = OnTheEyeOf(eye, marked), Found = FoundThereOf(eye, areas.GetValueOrDefault(eye.Photo.Id)), Words = eye.Words.Select(word => word.Sharpness.GetDisplayName()).ToList() });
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

        private static SharpnessOnTheEye? OnTheEyeOf(EyeToJudge eye, IReadOnlyDictionary<(string Sample, EyeLine Line), MarkedEye> marked) =>
            MarkedEye.LineOf(eye) is { } line && marked.GetValueOrDefault((eye.Photo.Id, line)) is { } at ? new SharpnessOnTheEye(at.Sharpness.Steepness is { } steepness ? InThousandths(steepness) : null, at.Sharpness.StrongEdges) : null;

        private static EyeFoundThere? FoundThereOf(EyeToJudge eye, FoundEyeArea? found)
        {
            if (found == null) return null;
            if (found is not { Area: { } area, Sharpness: { } sharpness }) return new EyeFoundThere(null, 0, false, null, 0, 0, []);
            var (x, y) = MarkedEye.LineOf(eye)?.Middle ?? (eye.X, eye.Y);
            // As a square's side, in the pixels the sharpness is measured in
            var size = new FactorValue(area.Blocks, Math.Log2(Math.Sqrt(area.Blocks / BlocksThatChangeNothing) * Measuring.ScaleOf(eye.Photo.Data?.Height ?? 0)));
            return new EyeFoundThere(sharpness.Steepness is { } steepness ? InThousandths(steepness) : null, sharpness.StrongEdges, area.DistanceTo(x, y) <= AtTheEye, size, area.Left, area.Top, area.Rows);
        }

        private static Dictionary<SharpnessFactor, FactorValue> FactorsOf(EyeToJudge eye, MeasuredEye measured, KeptFindings? found)
        {
            var factors = new Dictionary<SharpnessFactor, FactorValue>();
            if (SizeOf(eye, found) is { } size) factors[SharpnessFactor.Size] = new FactorValue(size, AnimalSize.DoublingsOf(size));
            // In the pixels the sharpness is measured in, as the animal's
            if (eye.Size?.Longest?.Length is { } length and > 0)
            {
                var inMeasured = Math.Round(length * Measuring.ScaleOf(eye.Photo.Data?.Height ?? 0), 1);
                factors[SharpnessFactor.EyeSize] = new FactorValue(inMeasured, Math.Log2(inMeasured / EyeSizeThatChangesNothing));
            }
            if (eye.Photo.Data?.Iso is { } iso and > 0) factors[SharpnessFactor.Iso] = new FactorValue(iso, -Math.Log2(iso / IsoThatChangesNothing));
            if (measured.Detail > 0) factors[SharpnessFactor.Detail] = new FactorValue(measured.Detail, Math.Log2(measured.Detail / DetailThatChangesNothing));
            return factors;
        }

        // Only if it's the animal of this eye that the model found
        private static double? SizeOf(EyeToJudge eye, KeptFindings? found) =>
            found is { Found.Head: { } head, AnimalSize: { } size and > 0 } && Math.Abs(eye.X - head.X) <= head.Size && Math.Abs(eye.Y - head.Y) <= head.Size ? size : null;
    }
}
