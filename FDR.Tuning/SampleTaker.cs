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
        public async Task<int> Take(SampleChoice choice)
        {
            ArgumentNullException.ThrowIfNull(choice);
            await oneAtATime.WaitAsync();
            try
            {
                return await Task.Run(() => TakeNow(choice));
            }
            finally
            {
                oneAtATime.Release();
            }
        }

        private int TakeNow(SampleChoice choice)
        {
            var store = workFolder.Open() ?? throw new InvalidDataException("Choose the work folder on the Settings page first.");
            var configurations = configService.Current;
            if (library.Load() is not { } photos) return 0;
            var samples = store.Load();
            var groups = new SampleGroups(samples, photos);
            var candidates = new Queue<LibraryCandidate>(InTurnOfDays(choice.MoreOf(groups), choice.Of(samples, groups), random));
            var taken = 0;
            var unreadable = 0;
            while (taken < MostAtOnce && candidates.Count > 0)
            {
                var next = Enumerable.Range(0, Math.Min(MostAtOnce - taken, candidates.Count)).Select(_ => candidates.Dequeue()).ToList();
                Exception? error = null;
                Parallel.ForEach(next, new ParallelOptions() { MaxDegreeOfParallelism = ReadsAtATime }, one =>
                {
                    try
                    {
                        if (Take(one, store, configurations)) Interlocked.Increment(ref taken);
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ImageFormatException or MetadataExtractor.ImageProcessingException)
                    {
                        error = new InvalidDataException($"{one.FolderOfFile}/{one.FileName} can't be read: {exception.Message}", exception);
                        Interlocked.Increment(ref unreadable);
                    }
                });
                if (unreadable >= MostUnreadable) throw error!;
            }
            return taken;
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

        // False if its picture is a sample already, under another name
        private static bool Take(LibraryCandidate one, SampleStore store, AppConfig configurations)
        {
            var prepared = WhenNotBusy(() => PreparedPhoto.Of(one, configurations));
            if (store.Load().Photos.ContainsKey(prepared.Id)) return false;
            store.Save(new SamplePhoto(prepared.Id, null, one.FileName, one.FolderOfFile, one.Photo.Camera, one.Photo.Taken, SampleStore.Now, prepared.CopyName, prepared.Data) { Group = one.Photo.Group }, prepared.Copy);
            return true;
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
