using FDR.Tools.Library;
using Newtonsoft.Json;

namespace FDR.Tuning
{
    // What a version of the AI model found in a sample's copy, by a version of the measuring. Without a place to start from nothing was found.
    public sealed record KeptFindings(string Sample, int ModelVersion, int MeasuringVersion, FoundByModel? Found, FoundBox? Measured, IReadOnlyList<FoundBox> Others)
    {
        // As it counts in Measure, 0 if it isn't known (see AnimalSize). Null if it wasn't kept yet when this was.
        public double? AnimalSize { get; init; }

        [JsonIgnore]
        public bool HasSize => Found == null || AnimalSize != null;

        // What was found before an eye had to be on its head may not be. It's looked for again then.
        [JsonIgnore]
        public bool HasItsEyesOnTheHead =>
            Found == null || Found.Eyes.All(eye => Math.Max(Math.Abs(eye.X - Found.Head.X), Math.Abs(eye.Y - Found.Head.Y)) <= AnimalHead.EyeReachOf(Found.Head.Size));

        internal static KeptFindings Of(string sample, int modelVersion, PhotoFindings findings) => new(sample, modelVersion, Measuring.Version, findings.Found, findings.Measured, findings.Others) { AnimalSize = findings.AnimalSize };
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

        // By the samples, only of this version of the model, of the measuring now and with the eyes on the head
        public IReadOnlyDictionary<string, KeptFindings> Load(int modelVersion) =>
            All.Where(found => found.ModelVersion == modelVersion && found.MeasuringVersion == Measuring.Version && found.HasItsEyesOnTheHead).ToDictionary(found => found.Sample);
    }
}
