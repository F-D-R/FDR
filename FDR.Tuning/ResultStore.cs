using System.Collections.Immutable;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FDR.Tuning
{
    // What was worked out from the samples' photos, kept in a file of the work folder, as it takes a while. It can be deleted at any time: it's worked out
    // again then. A later line counts over an earlier one of the same.
    public abstract class ResultStore<TKey, TResult> where TKey : notnull where TResult : class
    {
        private readonly object sync = new();
        private readonly JsonLinesFile file;
        private ImmutableDictionary<TKey, TResult> kept = ImmutableDictionary<TKey, TResult>.Empty;

        private protected ResultStore(string workFolderPath, string fileName)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(workFolderPath);
            FilePath = Path.Combine(workFolderPath, fileName);
            file = new JsonLinesFile(FilePath);
        }

        public string FilePath { get; }

        private protected abstract TKey KeyOf(TResult result);

        private protected abstract bool IsWhole(TResult result);

        private protected IEnumerable<TResult> All
        {
            get
            {
                lock (sync) return Read().Values;
            }
        }

        public void Add(TResult result)
        {
            ArgumentNullException.ThrowIfNull(result);
            lock (sync)
            {
                file.Append(JObject.FromObject(result, JsonLinesFile.Serializer).ToString(Formatting.None));
                kept = kept.SetItem(KeyOf(result), result);
            }
        }

        // One that can't be read is only worked out again
        private ImmutableDictionary<TKey, TResult> Read()
        {
            if (file.IsAsRead) return kept;
            kept = kept.Clear();
            file.Read(line => kept = JObject.Parse(line).ToObject<TResult>(JsonLinesFile.Serializer) is { } result && IsWhole(result) ? kept.SetItem(KeyOf(result), result) : kept);
            return kept;
        }
    }
}
