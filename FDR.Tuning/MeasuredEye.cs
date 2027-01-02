using FDR.Tools.Library;

namespace FDR.Tuning
{
    // What Measure measures at an eye the user judges, by the version of the measuring
    internal sealed record MeasuredEye(string Sample, int X, int Y, int MeasuringVersion, SharpnessMeasure Sharpness, LightMeasure Light, double Detail);

    // Kept when the list shows the eye, so the results needn't open the photos
    internal sealed class MeasuredEyeStore : ResultStore<(string Sample, int X, int Y, int MeasuringVersion), MeasuredEye>
    {
        public const string FileName = "eyes.jsonl";

        public MeasuredEyeStore(string workFolderPath) : base(workFolderPath, FileName)
        {
        }

        private protected override (string, int, int, int) KeyOf(MeasuredEye eye) => (eye.Sample, eye.X, eye.Y, eye.MeasuringVersion);

        private protected override bool IsWhole(MeasuredEye eye) => eye is { Sample: not null, Sharpness: not null, Light: not null };

        // By their places, only of the measuring now
        public IReadOnlyDictionary<(string Sample, int X, int Y), MeasuredEye> Load() => All.Where(eye => eye.MeasuringVersion == Measuring.Version).ToDictionary(eye => (eye.Sample, eye.X, eye.Y));
    }
}
