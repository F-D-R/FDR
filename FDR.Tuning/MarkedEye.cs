using FDR.Tools.Library;

namespace FDR.Tuning
{
    // How sharp only the eye itself is, in the circle around the line the user marked it with
    internal sealed record MarkedEye(string Sample, EyeLine Line, int MeasuringVersion, SharpnessMeasure Sharpness)
    {
        // Raised when it's measured another way
        public const int Version = 2;

        // Up to about 15 pixels even a sharp eye has fewer than the large square needs, and with these the sharpness of an eye can still be told
        public const int LeastEdges = 3;

        // The circle against the line's length: a little more than the eye, as there's hardly any detail inside it
        private const double Around = 1.3;

        public static MarkedEye Of(SampleStore store, EyeToJudge eye)
        {
            ArgumentNullException.ThrowIfNull(store);
            var line = LineOf(eye) ?? throw new ArgumentException("The eye isn't marked.", nameof(eye));
            var (picture, turn) = EyePicture.Open(store, eye.Photo);
            using (picture) return new MarkedEye(eye.Photo.Id, line, Version, Measuring.InCircle(picture, (line.FromX + line.ToX) / 2, (line.FromY + line.ToY) / 2, line.Length * Around / 2, LeastEdges, turn));
        }

        // Null without a size
        public static EyeLine? LineOf(EyeToJudge eye) => eye?.Size?.Longest is { Length: > 0 } line ? line : null;
    }

    // An eye marked again is measured again
    internal sealed class MarkedEyeStore : ResultStore<(string Sample, EyeLine Line, int MeasuringVersion), MarkedEye>
    {
        public const string FileName = "marked_eyes.jsonl";

        public MarkedEyeStore(string workFolderPath) : base(workFolderPath, FileName)
        {
        }

        private protected override (string, EyeLine, int) KeyOf(MarkedEye eye) => (eye.Sample, eye.Line, eye.MeasuringVersion);

        private protected override bool IsWhole(MarkedEye eye) => eye is { Sample: not null, Line: not null, Sharpness: not null };

        // Only of the measuring now
        public IReadOnlyDictionary<(string Sample, EyeLine Line), MarkedEye> Load() => All.Where(eye => eye.MeasuringVersion == MarkedEye.Version).ToDictionary(eye => (eye.Sample, eye.Line));
    }
}
