using FDR.Tools.Library;
using SixLabors.ImageSharp;

namespace FDR.Tuning
{
    // A photo of a page: its place is there at once, the photo when it's read. It's null when no more photos were found for it.
    public sealed class OfferedPhoto
    {
        internal OfferedPhoto(Task<PreparedPhoto?> prepared, CategoryAnswer? answer)
        {
            Prepared = prepared;
            Answer = answer;
        }

        internal Task<PreparedPhoto?> Prepared { get; }

        internal object Sync { get; } = new();

        public CategoryAnswer? Answer { get; internal set; }
    }

    public sealed class CategoryPage
    {
        internal CategoryPage(CategoryChoices choices, IReadOnlyList<OfferedPhoto> photos, IReadOnlyCollection<LibraryCandidate> candidates, IReadOnlyList<string> samples, CancellationTokenSource reading)
        {
            Choices = choices;
            Photos = photos;
            Candidates = candidates;
            Samples = samples;
            Reading = reading;
        }

        public string Id { get; } = Guid.NewGuid().ToString("N");

        public CategoryChoices Choices { get; }

        public IReadOnlyList<OfferedPhoto> Photos { get; }

        // The library's photos taken for it, the ones that didn't do too
        internal IReadOnlyCollection<LibraryCandidate> Candidates { get; }

        // The ids of a page of samples, after which the next one goes on
        internal IReadOnlyList<string> Samples { get; }

        // After the last sample with an answer: the next page is the first one again
        public bool IsEnd { get; internal init; }

        internal CancellationTokenSource Reading { get; }
    }

    // The category wizard: pages of photos the user says of what they show. The next page is read while the user answers the one
    // shown. One for the whole tool, as it has one user.
    public sealed class CategoryWizard
    {
        // As many as fit the window, so one answer for all of them is given to photos seen
        public const int PhotosOnAPage = 6;

        // The NAS and the processor have both enough to do with these
        private const int ReadsAtATime = 6;
        private const int CopiesAtATime = 4;

        // In a folder without a photo that fits, the camera's record of hundreds would be read
        private const int MostReadForAPlace = 40;
        private const int MostUnreadableForAPlace = 4;
        private const int CopyAttempts = 5;

        private static readonly TimeSpan CopyPause = TimeSpan.FromMilliseconds(200);

        private readonly object sync = new();
        private readonly ConfigService configService;
        private readonly TuningSettingsFile settingsFile;
        private readonly WorkFolder workFolder;
        private readonly Random random;
        private readonly SemaphoreSlim reads = new(ReadsAtATime);
        private readonly SemaphoreSlim copies = new(CopiesAtATime);
        private CategoryPage? current;
        private Task<CategoryPage>? next;
        private CancellationTokenSource? nextReading;

        // The one before stays, as an answer can still be on its way
        private CategoryPage? before;

        public CategoryWizard(ConfigService configService, TuningSettingsFile settingsFile, WorkFolder workFolder, Random random)
        {
            this.configService = configService;
            this.settingsFile = settingsFile;
            this.workFolder = workFolder;
            this.random = random;
        }

        // The page shown, so a reload shows it again; another choice makes a new one
        public CategoryPage Open(CategoryChoices choices)
        {
            lock (sync) return current?.Choices == choices ? current : Show(NewPage(choices, null, false, new CancellationTokenSource()));
        }

        public async Task<CategoryPage> GoOn(CategoryChoices choices)
        {
            Task<CategoryPage>? prepared;
            CategoryPage? shown;
            lock (sync) (prepared, shown) = (next, current);
            if (shown?.Choices != choices) return Open(choices);
            // Not prepared yet: made now, without the rest of this page being waited for
            var page = prepared is { IsCompletedSuccessfully: true } ? await prepared : NewPage(choices, shown, true, new CancellationTokenSource());
            // Only photos of this page are left, the ones without an answer
            if (page.Photos.Count == 0) page = NewPage(choices, shown, false, new CancellationTokenSource());
            lock (sync) return current == shown ? Show(page) : current!;
        }

        // Where a page of samples, with photos on it, is among all of them, from 1. One that doesn't fit any more, as its answer was changed, counts
        // while it's shown.
        public (int First, int Last, int All) PlaceOf(CategoryPage page)
        {
            ArgumentNullException.ThrowIfNull(page);
            var samples = OpenStore().Load();
            var all = InOrder(samples).Where(photo => Fits(page.Choices, samples, photo) || page.Samples.Contains(photo.Id)).ToList();
            var first = all.FindIndex(photo => photo.Id == page.Samples[0]) + 1;
            return (first, first + page.Samples.Count - 1, all.Count);
        }

        public OfferedPhoto? Find(string pageId, int place)
        {
            lock (sync) return new[] { current, before }.FirstOrDefault(page => page?.Id == pageId) is { } page && place >= 0 && place < page.Photos.Count ? page.Photos[place] : null;
        }

        // The answer is saved when it returns, with what's kept of the photo. What goes wrong with one photo is an IOException, an
        // UnauthorizedAccessException or an InvalidDataException, and nothing of its answer is saved then.
        public async Task Answer(OfferedPhoto offered, CategoryAnswer answer)
        {
            ArgumentNullException.ThrowIfNull(offered);
            var photo = await offered.Prepared ?? throw new InvalidDataException("There's no photo here to answer.");
            await copies.WaitAsync();
            try
            {
                await Task.Run(() =>
                {
                    lock (offered.Sync)
                    {
                        Save(photo, answer);
                        offered.Answer = answer;
                    }
                });
            }
            finally
            {
                copies.Release();
            }
        }

        private void Save(PreparedPhoto prepared, CategoryAnswer answer)
        {
            var store = OpenStore();
            var samples = store.Load();
            var known = samples.Photos.GetValueOrDefault(prepared.Id);
            var photo = (known ?? new SamplePhoto(prepared.Id, null, prepared.Name, prepared.Folder, prepared.Camera, prepared.Taken, SampleStore.Now, null)) with { Data = prepared.Data };
            byte[]? copy = null;
            if (answer != CategoryAnswer.Skip && !IsEnoughFor(answer, store.CopyPathOf(photo)))
            {
                (var name, copy) = WhenNotBusy(() => prepared.CopyFor(answer));
                photo = photo with { Copy = name };
            }
            if (photo != known) store.Save(photo, copy);
            if (!samples.Categories.TryGetValue(photo.Id, out var given) || given != answer) store.Add(new CategoryGiven(photo.Id, answer, SampleStore.Now));
        }

        // A photo that was a landscape before is kept as an animal only when it's answered so
        private static bool IsEnoughFor(CategoryAnswer answer, string? copyPath) =>
            copyPath != null && File.Exists(copyPath) && !(SampleCategories.IsAnimal(answer) && CopyNames.IsSmallPicture(copyPath));

        // Under the lock
        private CategoryPage Show(CategoryPage page)
        {
            // Nobody waits any more for what isn't read yet of the page left, nor for the next one of another choice
            current?.Reading.Cancel();
            if (nextReading != page.Reading) nextReading?.Cancel();
            before = current;
            current = page;
            var reading = nextReading = new CancellationTokenSource();
            // After its own photos, so they come first
            next = Task.WhenAll(page.Photos.Select(photo => photo.Prepared)).ContinueWith(_ => NewPage(page.Choices, page, true, reading), reading.Token, TaskContinuationOptions.None, TaskScheduler.Default);
            return page;
        }

        // The one after the page shown, with other photos than its
        private CategoryPage NewPage(CategoryChoices choices, CategoryPage? shown, bool onlyOthers, CancellationTokenSource reading)
        {
            var store = OpenStore();
            return choices.Source == PhotoSource.Library ? NewPageOfLibrary(choices, store.Load(), onlyOthers ? shown!.Candidates : [], reading) : NewPageOfSamples(choices, store, shown?.Samples ?? [], onlyOthers, reading);
        }

        private CategoryPage NewPageOfLibrary(CategoryChoices choices, Samples samples, IReadOnlyCollection<LibraryCandidate> shown, CancellationTokenSource reading)
        {
            var configurations = configService.Current;
            var sampleFolders = settingsFile.Load().Settings.SampleFolders.Where(folder => TuningFolders.SampleFolderOf(configurations, folder.Folder).Error == null)
                .Select(folder => (WrittenOf(configurations, TuningFolders.SampleFolderOf(configurations, folder.Folder).Path!), (IReadOnlyCollection<SampleCategory>)folder.Categories)).ToList();
            var folders = choices.FoldersOf(workFolder.OpenLibrary()!.Load(), sampleFolders);
            var picker = new LibraryPicker(folders, choices.Fits, choices.Order, choices.Step, samples, shown, random);
            var candidates = new System.Collections.Concurrent.ConcurrentBag<LibraryCandidate>();
            LibraryCandidate? Take()
            {
                var candidate = picker.Take();
                if (candidate != null) candidates.Add(candidate);
                return candidate;
            }
            // Alike ones beside each other, the random ones too
            var first = LibraryPicker.ByShootingTime(Enumerable.Range(0, PhotosOnAPage).Select(_ => Take()).OfType<LibraryCandidate>(), choices.Order).ToList();
            var photos = first.Select(candidate => new OfferedPhoto(Read(() => PreparedOf(configurations, samples, candidate, Take, choices.IsTracked, reading.Token), reading.Token), null)).ToList();
            return new CategoryPage(choices, photos, candidates, [], reading);
        }

        internal static string WrittenOf(AppConfig configurations, string path) => configurations.FolderWrittenWithVariable(path, null).Replace(Path.DirectorySeparatorChar, '/');

        // Another photo in place of one that can't be read, isn't there any more, doesn't fit, or has an answer already under
        // another name
        private static PreparedPhoto? PreparedOf(AppConfig configurations, Samples samples, LibraryCandidate candidate, Func<LibraryCandidate?> take, bool? isTracked, CancellationToken token)
        {
            var unreadable = 0;
            InvalidDataException? error = null;
            LibraryCandidate? one = candidate;
            for (var tries = 0; one != null && tries < MostReadForAPlace; tries++)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    if (PreparedPhoto.Of(one, PathOf(configurations, one.FolderOfFile, one.FileName), isTracked) is { } prepared && !samples.Photos.ContainsKey(prepared.Id)) return prepared;
                }
                catch (Exception exception) when (IsOfOnePhoto(exception))
                {
                    error = new InvalidDataException($"{one.Folder}/{one.Photo.Name} can't be read: {exception.Message}", exception);
                    if (++unreadable >= MostUnreadableForAPlace) break;
                }
                one = take();
            }
            // Without another one it's told, as with the NAS out of reach there would seem to be no photos
            return error == null ? null : throw error;
        }

        private static bool IsOfOnePhoto(Exception exception) => exception is IOException or UnauthorizedAccessException or InvalidDataException or ImageFormatException or MetadataExtractor.ImageProcessingException;

        private static string PathOf(AppConfig configurations, string folder, string name) => Path.GetFullPath(Path.Combine(configurations.FillInVariables(folder), name));

        // The newest day first, each in the order it was taken
        private static List<SamplePhoto> InOrder(Samples samples) =>
            samples.Photos.Values.OrderByDescending(photo => photo.Day ?? DateOnly.MinValue).ThenBy(photo => photo.Taken).ThenBy(photo => photo.Name, StringComparer.Ordinal).ThenBy(photo => photo.Id, StringComparer.Ordinal).ToList();

        // Samples without a copy can't be shown
        private static bool Fits(CategoryChoices choices, Samples samples, SamplePhoto photo) => choices.Source == PhotoSource.NotChecked
            ? SampleCounts.IsToCheck(samples, photo)
            : photo.Copy != null && samples.Categories.TryGetValue(photo.Id, out var category) && (choices.Answer == null ? category != CategoryAnswer.Skip : category == choices.Answer);

        // The ones not checked yet are of one day on a page, so one answer often does for the whole page
        private CategoryPage NewPageOfSamples(CategoryChoices choices, SampleStore store, IReadOnlyList<string> shown, bool onlyOthers, CancellationTokenSource reading)
        {
            var samples = store.Load();
            var all = InOrder(samples);
            // After the last one shown
            var start = shown.Count == 0 ? 0 : all.FindIndex(photo => photo.Id == shown[^1]) + 1;
            var found = all.Skip(start);
            // Then from the start again, where the ones left without an answer are; with an answer they'd go around without an end
            if (choices.Source == PhotoSource.NotChecked) found = found.Concat(all.Take(start));
            found = found.Where(photo => Fits(choices, samples, photo) && !(onlyOthers && shown.Contains(photo.Id)));
            if (choices.Source == PhotoSource.NotChecked && found.FirstOrDefault() is { } first) found = found.TakeWhile(photo => photo.Day == first.Day);
            var chosen = found.Take(PhotosOnAPage).ToList();

            var configurations = configService.Current;
            PreparedPhoto? PreparedOf(SamplePhoto photo)
            {
                try
                {
                    return PreparedPhoto.Of(photo, store.CopyPathOf(photo)!, photo.Folder == null ? null : PathOf(configurations, photo.Folder, photo.Name));
                }
                catch (Exception exception) when (IsOfOnePhoto(exception))
                {
                    throw new InvalidDataException($"The copy of {photo.Name} can't be read: {exception.Message}", exception);
                }
            }
            var photos = chosen.Select(photo => new OfferedPhoto(Read(() => PreparedOf(photo), reading.Token), samples.Categories.TryGetValue(photo.Id, out var category) ? category : null)).ToList();
            return new CategoryPage(choices, photos, [], chosen.Select(photo => photo.Id).ToList(), reading) { IsEnd = choices.Source == PhotoSource.Checked && shown.Count > 0 && chosen.Count == 0 };
        }

        private async Task<PreparedPhoto?> Read(Func<PreparedPhoto?> read, CancellationToken token)
        {
            await reads.WaitAsync(token);
            try
            {
                return await Task.Run(read, token);
            }
            finally
            {
                reads.Release();
            }
        }

        private SampleStore OpenStore() => workFolder.Open() ?? throw new InvalidDataException("Choose the work folder on the Settings page first.");

        // The NAS refuses an opening now and then, for a moment
        private static T WhenNotBusy<T>(Func<T> read)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return read();
                }
                catch (IOException exception) when (attempt < CopyAttempts && exception is not (FileNotFoundException or DirectoryNotFoundException))
                {
                    Thread.Sleep(CopyPause);
                }
            }
        }
    }
}
