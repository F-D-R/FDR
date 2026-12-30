using FDR.Tools.Library;

namespace FDR.Tuning
{
    // What a version of the AI model found in a sample's copy, by a version of the measuring. Without a place to start from nothing was found.
    public sealed record KeptFindings(string Sample, int ModelVersion, int MeasuringVersion, FoundByModel? Found, FoundBox? Measured, IReadOnlyList<FoundBox> Others)
    {
        internal static KeptFindings Of(string sample, int modelVersion, PhotoFindings findings) => new(sample, modelVersion, Measuring.Version, findings.Found, findings.Measured, findings.Others);
    }

    // Also for the photos looked at with another version, which are looked at again
    public sealed class FoundStore : ResultStore<(string Sample, int ModelVersion), KeptFindings>
    {
        public const string FileName = "found.jsonl";

        public FoundStore(string workFolderPath) : base(workFolderPath, FileName)
        {
        }

        private protected override (string, int) KeyOf(KeptFindings found) => (found.Sample, found.ModelVersion);

        private protected override bool IsWhole(KeptFindings found) => found is { Sample: not null, Others: not null };

        // By the samples, only of this version of the model and of the measuring now
        public IReadOnlyDictionary<string, KeptFindings> Load(int modelVersion) =>
            All.Where(found => found.ModelVersion == modelVersion && found.MeasuringVersion == Measuring.Version).ToDictionary(found => found.Sample);
    }
}
