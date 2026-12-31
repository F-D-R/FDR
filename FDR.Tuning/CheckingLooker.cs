using FDR.Tools.Library;
using SixLabors.ImageSharp;

namespace FDR.Tuning
{
    // Has the AI model look at the photos the user answered the questions about or whose eye the user judged, for the results
    public sealed class CheckingLooker
    {
        // So the page can tell how far it is
        public const int MostAtOnce = 5;

        private const int MostUnreadable = 5;

        private readonly WorkFolder workFolder;
        private readonly ModelSource model;

        internal TimeSpan AwakeUntilTheNext { get; init; } = TimeSpan.FromSeconds(10);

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

        // The ones with an eye judged whose animal's size isn't kept for this version of the model yet
        internal static IReadOnlyList<SamplePhoto> WithoutSizeOf(SampleStore store, int modelVersion)
        {
            var found = store.Found.Load(modelVersion);
            return SharpnessResults.JudgedOf(store.Load()).Select(eye => eye.Photo).Where(photo => found.GetValueOrDefault(photo.Id)?.HasSize != true).ToList();
        }

        // The ones with an eye judged that this version of the model hasn't looked for yet
        internal static IReadOnlyList<SamplePhoto> WithoutEyeOf(SampleStore store, int modelVersion)
        {
            var found = store.FoundEyes.Load(modelVersion);
            return SharpnessResults.JudgedOf(store.Load()).Select(eye => eye.Photo).Where(photo => !found.ContainsKey(photo.Id)).ToList();
        }

        // Up to MostAtOnce of them: how many were looked at, and how many are left. An InvalidDataException if none could be, though some are left.
        public Task<(int Looked, int Missing)> LookAtMore(CancellationToken token) => LookAtMore(MissingOf, Look, token);

        // The same for the ones without the size
        public Task<(int Looked, int Missing)> LookForMoreSizes(CancellationToken token) => LookAtMore(WithoutSizeOf, LookForSize, token);

        // The same for the ones whose eye wasn't looked for yet
        public Task<(int Looked, int Missing)> FindMoreEyes(CancellationToken token) => LookAtMore(WithoutEyeOf, FindEye, token);

        private async Task<(int Looked, int Missing)> LookAtMore(Func<SampleStore, int, IReadOnlyList<SamplePhoto>> missingOf, Func<SampleStore, SamplePhoto, CancellationToken, Task> look, CancellationToken token)
        {
            if (workFolder.Open() is not { } store) return (0, 0);
            var missing = missingOf(store, model.InstalledVersion);
            if (missing.Count == 0) return (0, 0);
            using var awake = StayAwake();
            var looked = 0;
            var errors = new List<InvalidDataException>();
            foreach (var photo in missing)
            {
                if (looked == MostAtOnce || errors.Count == MostUnreadable) break;
                try
                {
                    await look(store, photo, token);
                    looked++;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ImageFormatException or MetadataExtractor.ImageProcessingException)
                {
                    errors.Add(new InvalidDataException($"The copy of {photo.Name} can't be looked at: {exception.Message}", exception));
                }
            }
            if (looked == 0 && errors.Count > 0) throw errors[0];
            if (looked < missing.Count) _ = StayAwakeUntilTheNext();
            return (looked, missing.Count - looked);
        }

        // All of them can take many minutes, in which the user does nothing at the computer
        private static KeepAwake.Request StayAwake() => KeepAwake.While("The AI model is looking at the photos");

        // The page asks for the next ones right after, and the computer mustn't go to sleep in between
        private async Task StayAwakeUntilTheNext()
        {
            using (StayAwake()) await Task.Delay(AwakeUntilTheNext);
        }

        // What this version of the model found, as it was kept, so it's the same wherever it's shown. It only looks if there's nothing of it yet.
        internal async Task<PhotoFindings> Look(SampleStore store, SamplePhoto photo, CancellationToken token)
        {
            var copy = CopyOf(store, photo);
            if (store.Found.Load(model.InstalledVersion).GetValueOrDefault(photo.Id) is { } kept) return PhotoFindings.Of(kept, copy, photo.Name);
            var (findings, version) = await model.Look(session => (PhotoFindings.Of(session, copy, photo.Name), session.Version), token);
            store.Found.Add(KeptFindings.Of(photo.Id, version, findings));
            return findings;
        }

        // What was kept before the size was stays as it is
        private async Task LookForSize(SampleStore store, SamplePhoto photo, CancellationToken token)
        {
            var kept = store.Found.Load(model.InstalledVersion).GetValueOrDefault(photo.Id);
            if (kept == null)
            {
                await Look(store, photo, token);
                return;
            }
            var copy = CopyOf(store, photo);
            var findings = await model.Look(session => PhotoFindings.Of(session, copy, photo.Name), token);
            store.Found.Add(kept with { AnimalSize = findings.AnimalSize ?? 0 });
        }

        // At the head that was found there
        private async Task FindEye(SampleStore store, SamplePhoto photo, CancellationToken token)
        {
            var found = store.Found.Load(model.InstalledVersion).GetValueOrDefault(photo.Id) is { } kept ? kept.Found : (await Look(store, photo, token)).Found;
            store.FoundEyes.Add(found == null ? new FoundEyeArea(photo.Id, model.InstalledVersion, FoundEyeArea.Version, null, null) : await model.Look(session => FoundEyeArea.Of(session, store, photo, found.Head), token));
        }

        private static FileParts CopyOf(SampleStore store, SamplePhoto photo) => new(SmallCopy.Unzip(store.CopyPathOf(photo) ?? throw new InvalidDataException("it has no copy")));
    }
}
