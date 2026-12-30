using FDR.Tools.Library;

namespace FDR.Tuning
{
    // A line of the user's keyword list for a kind of animals, with the library's photos of it and of the lines below it. The level is 0 for the line of all
    // animals. Apart are how many of the photos can be chosen without two being too close to each other in time. Finer kinds are the lines below it. One with
    // too few is counted with the line of this name above it, null if that one has too few as well.
    public sealed record AnimalKind(string Name, int Level, int Photos, int Days, int Apart, bool HasFinerKinds, int WithoutFinerKind, int MissingPhotos, int MissingDays, string? CountedWith)
    {
        public bool IsMissingSome => MissingPhotos > 0 || MissingDays > 0;

        // Never with finer kinds, as all its photos may be of one of them
        public bool HasEnough => !IsMissingSome && !HasFinerKinds;

        // Of one that has enough, until as many as possible can be chosen for checking
        public int MoreOfUse => HasEnough ? Math.Max(0, 2 * AnimalKinds.MostForChecking - Apart) : 0;
    }

    // The heads and the eyes of the animals look very different, so the model is to be checked and taught with photos of each kind
    public static class AnimalKinds
    {
        // First guesses for each kind. Few kinds have many photos. With 10 checked and none wrong, the model could still be wrong in every fourth one, with 30 in every tenth.
        public const int FewestForChecking = 10;
        public const int MostForChecking = 30;
        public const int FewestForLearning = 10;
        public const int FewestDays = 5;

        // A burst, and mostly a pose too, is over by then
        public static readonly TimeSpan Between = TimeSpan.FromMinutes(5);

        // The line that gives the keyword for animals and the ones below it, in the order of the list. Empty if there's none.
        internal static IReadOnlyList<KeywordLine> LinesFor(IReadOnlyList<KeywordLine> lines, IReadOnlyList<LibraryLanguage> languages, string animalKeyword) =>
            lines.FirstOrDefault(line => KeywordsOf(line, languages).Contains(animalKeyword, StringComparer.CurrentCultureIgnoreCase)) is { } animals
                ? lines.Where(line => IsOf(line.Code, animals)).ToList() : [];

        // The codes of the lowest lines whose keywords a photo of animals has. The line for all animals is one of them only without a finer one.
        internal static IReadOnlyList<string> KindsOf(IReadOnlyList<KeywordLine> lines, IReadOnlyList<LibraryLanguage> languages, IReadOnlySet<string> keywords)
        {
            var found = lines.Where(line => KeywordsOf(line, languages).Any(keywords.Contains)).ToList();
            return found.Where(line => !found.Any(other => other != line && IsOf(other.Code, line))).Select(line => line.Code).ToList();
        }

        // By the lines, in their order. The model can be checked only with some of the photos.
        internal static IReadOnlyList<AnimalKind> CountIn(PhotoLibrary library, Func<LibraryCandidate, bool> canCheckWith)
        {
            var photos = PhotosIn(library).ToList();
            var countedAs = CountedAs(library, canCheckWith);
            return library.AnimalLines.Select(line =>
            {
                var ofLine = photos.Where(photo => photo.Photo.Kinds.Any(kind => IsOf(kind, line))).ToList();
                var hasFinerKinds = library.AnimalLines.Any(other => other != line && IsOf(other.Code, line));
                return new AnimalKind(line.ListText, line.Code.Length - library.AnimalLines[0].Code.Length, ofLine.Count, DaysOf(ofLine), ApartIn(ofLine), hasFinerKinds, hasFinerKinds ? ofLine.Count(photo => photo.Photo.Kinds.Contains(line.Code)) : 0,
                    MissingPhotosOf(ofLine, canCheckWith), MissingDaysOf(ofLine, canCheckWith),
                    ofLine.Count > 0 && countedAs.TryGetValue(line.Code, out var other) && other != line.Code ? library.AnimalLines.First(one => one.Code == other).ListText : null);
            }).ToList();
        }

        // Half of a kind's photos of use, so there are as many to learn from
        internal static int ForCheckingOf(IEnumerable<LibraryCandidate> photos) => Math.Clamp(ApartIn(photos) / 2, FewestForChecking, MostForChecking);

        // The photos of animals the model can be checked and taught with. A RAW alone is mostly one whose JPG the user deleted while culling.
        internal static IEnumerable<LibraryCandidate> PhotosIn(PhotoLibrary library) =>
            library.Photos.Where(photo => photo.Photo.Kinds.Count > 0 && photo.Photo.Jpg != null && photo.Photo.Error == null && PhotosToLookAt.IsOfItsCameras(photo.Photo.Camera));

        // By the code of a line, the line its own photos are counted with: itself with enough of them, or else the closest one above it that has enough with
        // the ones of all such lines below it. Not the line of all animals, as a bird and a snake together tell nothing. The ones that aren't here have too
        // few, or their photos lack a finer keyword that others have, so it isn't known of what kind they are.
        internal static IReadOnlyDictionary<string, string> CountedAs(PhotoLibrary library, Func<LibraryCandidate, bool> canCheckWith)
        {
            var countedAs = new Dictionary<string, string>();
            var photos = PhotosIn(library).ToList();
            var withTooFew = library.AnimalLines.ToDictionary(line => line.Code, _ => new List<string>());
            foreach (var line in library.AnimalLines.Skip(1).OrderByDescending(line => line.Code.Length))
            {
                var codes = withTooFew[line.Code];
                if (!photos.Any(photo => photo.Photo.Kinds.Any(kind => kind != line.Code && IsOf(kind, line)))) codes.Add(line.Code);
                var together = photos.Where(photo => photo.Photo.Kinds.Any(codes.Contains)).ToList();
                if (MissingPhotosOf(together, canCheckWith) > 0 || MissingDaysOf(together, canCheckWith) > 0) withTooFew[line.Code[..^1]].AddRange(codes);
                else foreach (var code in codes) countedAs.Add(code, line.Code);
            }
            return countedAs;
        }

        private static IEnumerable<string> KeywordsOf(KeywordLine line, IReadOnlyList<LibraryLanguage> languages) => languages.Select(language => line.Keywords.GetValueOrDefault(language.Code)).OfType<string>();

        internal static bool IsOf(string code, KeywordLine line) => code.StartsWith(line.Code, StringComparison.Ordinal);

        private static int MissingPhotosOf(IReadOnlyCollection<LibraryCandidate> photos, Func<LibraryCandidate, bool> canCheckWith) =>
            Math.Max(0, Math.Max(FewestForChecking + FewestForLearning - ApartIn(photos), FewestForChecking - ApartIn(photos.Where(canCheckWith))));

        private static int MissingDaysOf(IEnumerable<LibraryCandidate> photos, Func<LibraryCandidate, bool> canCheckWith) => Math.Max(0, FewestDays - DaysOf(photos.Where(canCheckWith)));

        private static int DaysOf(IEnumerable<LibraryCandidate> photos) => photos.Select(photo => photo.Day).OfType<DateOnly>().Distinct().Count();

        private static int ApartIn(IEnumerable<LibraryCandidate> photos)
        {
            var count = 0;
            var last = DateTime.MinValue;
            foreach (var taken in photos.Select(photo => photo.Photo.Taken).OfType<DateTime>().Order())
            {
                if (count > 0 && taken - last < Between) continue;
                count++;
                last = taken;
            }
            return count;
        }
    }
}
