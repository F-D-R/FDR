using System.Collections.Immutable;
using FDR.Tools.Library;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FDR.Tuning
{
    // What a version of the AI model found in a sample's copy, by a version of the measuring. Without a place to start from nothing was found.
    public sealed record KeptFindings(string Sample, int ModelVersion, int MeasuringVersion, FoundByModel? Found, FoundBox? Measured, IReadOnlyList<FoundBox> Others)
    {
        internal static KeptFindings Of(string sample, int modelVersion, PhotoFindings findings) => new(sample, modelVersion, Measuring.Version, findings.Found, findings.Measured, findings.Others);
    }

    // What was found in the samples, kept in the work folder as each look takes a while. It can be deleted at any time: the photos are looked at again then,
    // as they are for another version. A later line counts over an earlier one of the same.
    public sealed class FoundStore
    {
        public const string FileName = "found.jsonl";

        private readonly object sync = new();
        private readonly JsonLinesFile file;
        private ImmutableDictionary<(string Sample, int ModelVersion), KeptFindings> kept = ImmutableDictionary<(string, int), KeptFindings>.Empty;

        public FoundStore(string workFolderPath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(workFolderPath);
            FilePath = Path.Combine(workFolderPath, FileName);
            file = new JsonLinesFile(FilePath);
        }

        public string FilePath { get; }

        // By the samples, only of this version of the model and of the measuring now
        public IReadOnlyDictionary<string, KeptFindings> Load(int modelVersion)
        {
            lock (sync) return Read().Values.Where(found => found.ModelVersion == modelVersion && found.MeasuringVersion == Measuring.Version).ToDictionary(found => found.Sample);
        }

        public void Add(KeptFindings found)
        {
            ArgumentNullException.ThrowIfNull(found);
            lock (sync)
            {
                Read();
                file.Append(JObject.FromObject(found, JsonLinesFile.Serializer).ToString(Formatting.None));
                kept = With(found);
            }
        }

        // One that can't be read is only looked at again
        private ImmutableDictionary<(string Sample, int ModelVersion), KeptFindings> Read()
        {
            if (file.IsAsRead) return kept;
            kept = kept.Clear();
            file.Read(line => kept = JObject.Parse(line).ToObject<KeptFindings>(JsonLinesFile.Serializer) is { Sample: not null, Others: not null } found ? With(found) : kept);
            return kept;
        }

        private ImmutableDictionary<(string, int), KeptFindings> With(KeptFindings found) => kept.SetItem((found.Sample, found.ModelVersion), found);
    }
}
