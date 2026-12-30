using FDR.Tools.Library;

namespace FDR.Tuning
{
    // A line of the user's keyword list for a kind of animals, with the library's photos of it and of the lines below it. The level is 0 for the line of all
    // animals. Apart are how many of the photos can be chosen without two being too close to each other in time. Finer kinds are the lines below it.
    public sealed record AnimalKind(string Name, int Level, int Photos, int Days, int Apart, bool HasFinerKinds, int WithoutFinerKind, int MissingPhotos, int MissingDays)
    {
        public bool IsMissingSome => MissingPhotos > 0 || MissingDays > 0;

        // Never with finer kinds, as all its photos may be of one of them
        public bool HasEnough => !IsMissingSome && !HasFinerKinds;
    }

    // The heads and the eyes of the animals look very different, so the model is to be checked and taught with photos of each kind
    public static class AnimalKinds
    {
        // First guesses for each kind
        public const int ForChecking = 30;
        public const int ForLearning = 30;
        public const int FewestDays = 10;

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

        // By the lines, in their order. For checking the model only photos of days it hasn't learned from are of use.
        internal static IReadOnlyList<AnimalKind> CountIn(PhotoLibrary library, IReadOnlySet<DateOnly> learnedDays)
        {
            var photos = library.Photos.Where(photo => photo.Photo.Kinds.Count > 0 && photo.Photo.Jpg != null && photo.Photo.Error == null && PhotosToLookAt.IsOfItsCameras(photo.Photo.Camera)).ToList();
            return library.AnimalLines.Select(line =>
            {
                var ofLine = photos.Where(photo => photo.Photo.Kinds.Any(kind => IsOf(kind, line))).ToList();
                var apart = ApartIn(ofLine);
                var toCheckWith = ApartIn(ofLine.Where(photo => photo.Day is { } day && !learnedDays.Contains(day)));
                var days = ofLine.Select(photo => photo.Day).OfType<DateOnly>().Distinct().Count();
                var hasFinerKinds = library.AnimalLines.Any(other => other != line && IsOf(other.Code, line));
                return new AnimalKind(line.ListText, line.Code.Length - library.AnimalLines[0].Code.Length, ofLine.Count, days, apart, hasFinerKinds, hasFinerKinds ? ofLine.Count(photo => photo.Photo.Kinds.Contains(line.Code)) : 0,
                    Math.Max(0, Math.Max(ForChecking + ForLearning - apart, ForChecking - toCheckWith)), Math.Max(0, FewestDays - days));
            }).ToList();
        }

        private static IEnumerable<string> KeywordsOf(KeywordLine line, IReadOnlyList<LibraryLanguage> languages) => languages.Select(language => line.Keywords.GetValueOrDefault(language.Code)).OfType<string>();

        private static bool IsOf(string code, KeywordLine line) => code.StartsWith(line.Code, StringComparison.Ordinal);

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
