using FDR.Tools.Library;

namespace FDR.Tuning
{
    // A photo of the library, and the folder of photos it's in
    internal sealed record LibraryCandidate(string Folder, LibraryPhoto Photo)
    {
        // With the RAW folder in the folder, as the samples are written
        public string FolderOfFile => Photo.Name.LastIndexOf('/') is >= 0 and var end ? $"{Folder}/{Photo.Name[..end]}" : Folder;

        public string FileName => Photo.Name[(Photo.Name.LastIndexOf('/') + 1)..];

        public DateOnly? Day => Photo.Taken is { } taken ? DateOnly.FromDateTime(taken) : LibraryFolder.DayOf(Folder);

        public string PathOnThisComputer(AppConfig configurations) => Path.GetFullPath(Path.Combine(configurations.FillInVariables(FolderOfFile), FileName));
    }

    // Picks photos from the library, at least a step apart in time from each other, and from the samples and the skipped photos
    internal sealed class LibraryPicker
    {
        private readonly object sync = new();
        private readonly Random random;
        private readonly Queue<LibraryCandidate> candidates;
        private readonly long step;
        private readonly SortedSet<long> times = [];
        private readonly HashSet<string> names = new(PhotoLibrary.FolderComparer);

        // Offered are the ones shown just now, which may get their answer yet. In the order of the shooting time it goes on after
        // them, then from the start again, where the ones left without an answer are.
        public LibraryPicker(IEnumerable<LibraryFolder> folders, Func<LibraryPhoto, bool> fits, PhotoOrder order, PhotoStep step, Samples samples, IReadOnlyCollection<LibraryCandidate> offered, Random random)
        {
            this.random = random;
            this.step = (int)step * TimeSpan.TicksPerSecond;
            foreach (var sample in samples.Photos.Values) Use(sample.Folder, sample.Name, sample.Taken);
            foreach (var one in offered) Use(one);
            var found = folders.Select(folder => folder.Photos.Where(photo => photo.Error == null && fits(photo)).Select(photo => new LibraryCandidate(folder.Folder, photo)));
            candidates = new Queue<LibraryCandidate>(order == PhotoOrder.Random
                ? InTurn(found)
                : After(ByShootingTime(offered, order).LastOrDefault(), ByShootingTime(found.SelectMany(folder => folder), order).ToList()));
        }

        // Each day in the order it was taken, and the photos without a day at the end
        public static IEnumerable<LibraryCandidate> ByShootingTime(IEnumerable<LibraryCandidate> candidates, PhotoOrder order) =>
            (order == PhotoOrder.OldestFirst ? candidates.OrderBy(one => one.Day ?? DateOnly.MaxValue) : candidates.OrderByDescending(one => one.Day ?? DateOnly.MinValue))
                .ThenBy(one => one.Photo.Taken).ThenBy(one => one.Folder, StringComparer.Ordinal).ThenBy(one => one.Photo.Name, StringComparer.Ordinal);

        // Null when none is left
        public LibraryCandidate? Take()
        {
            lock (sync)
            {
                while (candidates.TryDequeue(out var one))
                {
                    if (!IsFree(one)) continue;
                    Use(one);
                    return one;
                }
                return null;
            }
        }

        private static IEnumerable<LibraryCandidate> After(LibraryCandidate? last, List<LibraryCandidate> all)
        {
            var start = last == null ? 0 : all.IndexOf(last) + 1;
            return all.Skip(start).Concat(all.Take(start));
        }

        // A random one of each folder, then another of each, so a folder of thousands isn't shown more than the others
        private IEnumerable<LibraryCandidate> InTurn(IEnumerable<IEnumerable<LibraryCandidate>> folders) =>
            Shuffled(folders).SelectMany(folder => Shuffled(folder).Select((one, turn) => (One: one, Turn: turn))).OrderBy(one => one.Turn).Select(one => one.One);

        private T[] Shuffled<T>(IEnumerable<T> all)
        {
            var shuffled = all.ToArray();
            random.Shuffle(shuffled);
            return shuffled;
        }

        // The earlier samples have their time without the fractions of a second, so it's the second that tells two photos of the
        // same name apart. A scan without a time is known by its folder.
        private static string NameOf(string? folder, string fileName, DateTime? taken) => taken is { } time ? $"{time.Ticks / TimeSpan.TicksPerSecond}/{fileName}" : $"{folder}/{fileName}";

        private bool IsFree(LibraryCandidate one) =>
            !names.Contains(NameOf(one.FolderOfFile, one.FileName, one.Photo.Taken))
            && (step == 0 || one.Photo.Taken is not { } taken || times.GetViewBetween(taken.Ticks - step + 1, taken.Ticks + step - 1).Count == 0);

        private void Use(LibraryCandidate one) => Use(one.FolderOfFile, one.FileName, one.Photo.Taken);

        private void Use(string? folder, string fileName, DateTime? taken)
        {
            names.Add(NameOf(folder, fileName, taken));
            if (taken is { } time) times.Add(time.Ticks);
        }
    }
}
