using FDR.Tools.Library;
using SixLabors.ImageSharp;

namespace FDR.Tuning
{
    // Takes more photos of the library for samples
    public sealed class SampleTaker
    {
        public const int MostAtOnce = 10;

        // The NAS has enough to do with these
        private const int ReadsAtATime = 6;

        // With the NAS out of reach none can be read
        private const int MostUnreadable = 4;

        private const int Attempts = 5;

        private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(200);

        // One for the whole tool, so a second click takes others
        private readonly SemaphoreSlim oneAtATime = new(1);
        private readonly ConfigService configService;
        private readonly WorkFolder workFolder;
        private readonly LibrarySource library;
        private readonly Random random;

        public SampleTaker(ConfigService configService, WorkFolder workFolder, LibrarySource library, Random random)
        {
            this.configService = configService;
            this.workFolder = workFolder;
            this.library = library;
            this.random = random;
        }

        // How many were taken, up to MostAtOnce: by chance, each of another day as long as there are days. An InvalidDataException if photos can't be
        // read, with the ones taken before it kept.
        public Task<int> Take(SampleChoice choice)
        {
            ArgumentNullException.ThrowIfNull(choice);
            return InTurn(() => TakeNow(choice));
        }

        // This photo of the library, by its RAW: its sample's identity. One that's a sample already stays as it is, and one taken out is put back.
        public Task<string> Take(string rawPath)
        {
            ArgumentException.ThrowIfNullOrEmpty(rawPath);
            return InTurn(() => TakeNow(rawPath));
        }

        // More photos to check the model with (see CheckingChoice), up to MostAtOnce: how many were taken. An InvalidDataException if photos can't be read, with
        // the ones taken before it kept.
        public Task<int> TakeForChecking() => InTurn(TakeForCheckingNow);

        private async Task<T> InTurn<T>(Func<T> take)
        {
            await oneAtATime.WaitAsync();
            try
            {
                return await Task.Run(take);
            }
            finally
            {
                oneAtATime.Release();
            }
        }

        private SampleStore OpenStore() => workFolder.Open() ?? throw new InvalidDataException("Choose the work folder on the Settings page first.");

        private string TakeNow(string rawPath)
        {
            var store = OpenStore();
            var configurations = configService.Current;
            var photos = library.Load() ?? PhotoLibrary.None;
            var one = photos.Find(LibraryReader.WrittenOf(configurations, Path.GetDirectoryName(rawPath)!), Path.GetFileName(rawPath)) ?? throw new InvalidDataException($"{Path.GetFileName(rawPath)} isn't in the photo library any more.");
            var samples = store.Load();
            // Its RAW is only read if it needs a copy
            var sample = KnownSampleOf(one, samples, photos) ?? TakeWithCopy(one, store, configurations);
            if (samples.IsSkipped(sample.Id)) store.Add(samples.PutBack(sample.Id));
            return sample.Id;
        }

        private static SamplePhoto? KnownSampleOf(LibraryCandidate one, Samples samples, PhotoLibrary photos) =>
            samples.Photos.Values.FirstOrDefault(sample => sample.Copy != null && ReferenceEquals(photos.Find(sample), one));

        private static SamplePhoto TakeWithCopy(LibraryCandidate one, SampleStore store, AppConfig configurations)
        {
            var prepared = WhenNotBusy(() => PreparedPhoto.Of(one, configurations));
            var known = store.Load().Photos.GetValueOrDefault(prepared.Id);
            if (known?.Copy != null) return known;
            var sample = known == null ? SampleOf(one, prepared) : known with { Copy = prepared.CopyName, Data = prepared.Data };
            store.Save(sample, prepared.Copy);
            return sample;
        }

        private static SamplePhoto SampleOf(LibraryCandidate one, PreparedPhoto prepared) =>
            new(prepared.Id, null, one.FileName, one.FolderOfFile, one.Photo.Camera, one.Photo.Taken, SampleStore.Now, prepared.CopyName, prepared.Data) { Group = one.Photo.Group };

        private int TakeNow(SampleChoice choice)
        {
            var store = OpenStore();
            var configurations = configService.Current;
            if (library.Load() is not { } photos) return 0;
            var samples = store.Load();
            var groups = new SampleGroups(samples, photos);
            var candidates = new Queue<LibraryCandidate>(InTurnOfDays(choice.MoreOf(groups), choice.Of(samples, groups), random));
            var taken = 0;
            var errors = new List<InvalidDataException>();
            while (taken < MostAtOnce && candidates.Count > 0)
            {
                var next = Enumerable.Range(0, Math.Min(MostAtOnce - taken, candidates.Count)).Select(_ => candidates.Dequeue()).ToList();
                taken += TakeAll(next, one => Take(one, store, configurations), errors).Count;
                if (errors.Count >= MostUnreadable) throw errors[^1];
            }
            return taken;
        }

        private int TakeForCheckingNow()
        {
            var store = OpenStore();
            var configurations = configService.Current;
            if (library.Load() is not { } photos) return 0;
            var taken = 0;
            var errors = new List<InvalidDataException>();
            var tried = new HashSet<LibraryCandidate>(ReferenceEqualityComparer.Instance);
            while (true)
            {
                var samples = store.Load();
                var next = new CheckingChoice(samples, photos).Choose(MostAtOnce - taken, random, tried).Select(one => one.Photo).ToList();
                if (next.Count == 0) return taken;
                tried.UnionWith(next);
                foreach (var sample in TakeAll(next, one => KnownSampleOf(one, samples, photos) ?? TakeWithCopy(one, store, configurations), errors))
                {
                    // It may be a photo's that's twice in the library
                    if (!CheckingSet.CanTake(store.Load(), sample.Id)) continue;
                    store.Add(new CheckingPhoto(sample.Id, SampleStore.Now));
                    taken++;
                }
                if (errors.Count >= MostUnreadable) throw errors[^1];
            }
        }

        // Their samples, in the same order, without the ones that weren't taken. The ones that can't be read are added to the errors.
        private static List<SamplePhoto> TakeAll(IReadOnlyList<LibraryCandidate> photos, Func<LibraryCandidate, SamplePhoto?> take, List<InvalidDataException> errors)
        {
            var taken = new SamplePhoto?[photos.Count];
            Parallel.For(0, photos.Count, new ParallelOptions() { MaxDegreeOfParallelism = ReadsAtATime }, number =>
            {
                try
                {
                    taken[number] = take(photos[number]);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ImageFormatException or MetadataExtractor.ImageProcessingException)
                {
                    lock (errors) errors.Add(new InvalidDataException($"{photos[number].FolderOfFile}/{photos[number].FileName} can't be read: {exception.Message}", exception));
                }
            });
            return taken.OfType<SamplePhoto>().ToList();
        }

        // The days with the fewest samples first
        internal static IEnumerable<LibraryCandidate> InTurnOfDays(IEnumerable<LibraryCandidate> photos, IEnumerable<SamplePhoto> samples, Random random)
        {
            T[] Shuffled<T>(IEnumerable<T> all)
            {
                var shuffled = all.ToArray();
                random.Shuffle(shuffled);
                return shuffled;
            }

            var ofDays = samples.ToLookup(photo => photo.Day);
            return Shuffled(photos.GroupBy(photo => photo.Day)).SelectMany(day => Shuffled(day).Select((photo, turn) => (Photo: photo, Turn: ofDays[day.Key].Count() + turn))).OrderBy(one => one.Turn).Select(one => one.Photo);
        }

        // Null if its picture is a sample already, under another name
        private static SamplePhoto? Take(LibraryCandidate one, SampleStore store, AppConfig configurations)
        {
            var prepared = WhenNotBusy(() => PreparedPhoto.Of(one, configurations));
            if (store.Load().Photos.ContainsKey(prepared.Id)) return null;
            var sample = SampleOf(one, prepared);
            store.Save(sample, prepared.Copy);
            return sample;
        }

        // The NAS refuses an opening now and then, for a moment
        private static T WhenNotBusy<T>(Func<T> read)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return read();
                }
                catch (IOException exception) when (attempt < Attempts && exception is not (FileNotFoundException or DirectoryNotFoundException))
                {
                    Thread.Sleep(Pause);
                }
            }
        }
    }
}
