namespace FDR.Tuning
{
    // A kind of animals the model is checked with by itself, with its photos chosen so far and how many more can be chosen now. The others are the ones of
    // the lines below it that have too few.
    public sealed record CheckedKind(string Name, bool IsOfTheOthers, SampleCount Chosen, int CanChoose);

    // Chooses the photos to check the model with, about as many of each kind of animals. They come by chance, not by what they show or by what the model
    // finds, but the days of a kind take turns.
    internal sealed class CheckingChoice
    {
        private readonly PhotoLibrary library;
        private readonly CheckingSet set;
        private readonly IReadOnlyDictionary<string, string> countedAs;
        private readonly ILookup<string, SamplePhoto> chosen;
        private readonly ILookup<string, LibraryCandidate> candidates;

        public CheckingChoice(Samples samples, PhotoLibrary library)
        {
            this.library = library;
            set = new CheckingSet(samples);
            var learnedDays = samples.LearnedDays;
            countedAs = AnimalKinds.CountedAs(library, learnedDays);
            // By the keywords the photos have now
            chosen = set.Photos.SelectMany(sample => KindsOf(library.Find(sample)).Select(kind => (Kind: kind, Sample: sample))).ToLookup(one => one.Kind, one => one.Sample);
            // The model knows the days it has learned from too well
            var others = samples.Photos.Values.Where(photo => !CheckingSet.CanTake(samples, photo.Id)).Select(library.Find).OfType<LibraryCandidate>().ToHashSet(ReferenceEqualityComparer.Instance);
            candidates = AnimalKinds.PhotosIn(library).Where(photo => photo.Photo.Taken != null && !learnedDays.Contains(photo.Day!.Value) && !others.Contains(photo))
                .SelectMany(photo => KindsOf(photo).Select(kind => (Kind: kind, Photo: photo))).ToLookup(one => one.Kind, one => one.Photo);
        }

        // In the order of the list
        public IReadOnlyList<CheckedKind> Kinds()
        {
            var more = Choose(int.MaxValue, new Random(1), new HashSet<LibraryCandidate>()).CountBy(one => one.Kind).ToDictionary();
            var kinds = countedAs.Values.ToHashSet();
            return library.AnimalLines.Where(line => kinds.Contains(line.Code)).Select(line =>
                new CheckedKind(line.ListText, kinds.Any(other => other != line.Code && AnimalKinds.IsOf(other, line)), SampleCount.Of(chosen[line.Code].ToList()), more.GetValueOrDefault(line.Code))).ToList();
        }

        // The kinds with the fewest photos first, as a photo can be of two kinds
        public IReadOnlyList<(string Kind, LibraryCandidate Photo)> Choose(int count, Random random, IReadOnlySet<LibraryCandidate> without)
        {
            var times = set.TimesToKeepAwayFrom();
            var more = new List<(string Kind, LibraryCandidate Photo)>();
            foreach (var kind in countedAs.Values.Distinct().OrderBy(kind => candidates[kind].Count()).ThenBy(kind => kind, StringComparer.Ordinal))
            {
                var missing = AnimalKinds.ForChecking - chosen[kind].Count() - more.Count(one => KindsOf(one.Photo).Contains(kind));
                foreach (var photo in SampleTaker.InTurnOfDays(candidates[kind].Where(photo => !without.Contains(photo)), chosen[kind], random))
                {
                    if (missing <= 0) break;
                    if (more.Count >= count) return more;
                    if (CheckingSet.IsCloseToOne(times, photo.Photo.Taken!.Value)) continue;
                    times.Add(photo.Photo.Taken.Value);
                    more.Add((kind, photo));
                    missing--;
                }
            }
            return more;
        }

        private IEnumerable<string> KindsOf(LibraryCandidate? photo) => (photo?.Photo.Kinds ?? []).Select(kind => countedAs.GetValueOrDefault(kind)).OfType<string>().Distinct();
    }
}
