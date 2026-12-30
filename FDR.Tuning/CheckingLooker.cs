using FDR.Tools.Library;
using SixLabors.ImageSharp;

namespace FDR.Tuning
{
    // Has the AI model look at the photos the user answered the questions about, for the results
    public sealed class CheckingLooker
    {
        // So the page can tell how far it is
        public const int MostAtOnce = 5;

        private const int MostUnreadable = 5;

        private readonly WorkFolder workFolder;
        private readonly ModelSource model;

        public CheckingLooker(WorkFolder workFolder, ModelSource model)
        {
            this.workFolder = workFolder;
            this.model = model;
        }

        // The ones this version of the model hasn't been asked about yet. An InvalidDataException if it isn't installed.
        internal static IReadOnlyList<SamplePhoto> MissingOf(SampleStore store, int modelVersion)
        {
            var samples = store.Load();
            var found = store.Found.Load(modelVersion);
            return CheckingResults.AnsweredOf(samples).Where(photo => !found.ContainsKey(photo.Id)).ToList();
        }

        // Up to MostAtOnce of them: how many were looked at, and how many are left. An InvalidDataException if none could be, though some are left.
        public async Task<(int Looked, int Missing)> LookAtMore(CancellationToken token)
        {
            if (workFolder.Open() is not { } store) return (0, 0);
            var missing = MissingOf(store, model.InstalledVersion);
            var looked = 0;
            var errors = new List<InvalidDataException>();
            foreach (var photo in missing)
            {
                if (looked == MostAtOnce || errors.Count == MostUnreadable) break;
                try
                {
                    await Look(store, photo, token);
                    looked++;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ImageFormatException or MetadataExtractor.ImageProcessingException)
                {
                    errors.Add(new InvalidDataException($"The copy of {photo.Name} can't be looked at: {exception.Message}", exception));
                }
            }
            return looked == 0 && errors.Count > 0 ? throw errors[0] : (looked, missing.Count - looked);
        }

        // What this version of the model found, as it was kept, so it's the same wherever it's shown. It only looks if there's nothing of it yet.
        internal async Task<PhotoFindings> Look(SampleStore store, SamplePhoto photo, CancellationToken token)
        {
            var copy = new FileParts(SmallCopy.Unzip(store.CopyPathOf(photo) ?? throw new InvalidDataException("it has no copy")));
            if (store.Found.Load(model.InstalledVersion).GetValueOrDefault(photo.Id) is { } kept) return PhotoFindings.Of(kept, copy, photo.Name);
            var (findings, version) = await model.Look(session => (PhotoFindings.Of(session, copy, photo.Name), session.Version), token);
            store.Found.Add(KeptFindings.Of(photo.Id, version, findings));
            return findings;
        }
    }
}
