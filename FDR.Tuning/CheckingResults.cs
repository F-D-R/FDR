using FDR.Tools.Library;

namespace FDR.Tuning
{
    // What the results are about
    public enum ResultPart
    {
        Head,
        Eye,
        Others
    }

    // How often each result came about one of the parts. All is how many photos it was compared in, which can be fewer than the counts together, as the other
    // animals of a photo can be both missed and seen without need.
    public sealed record PartResults(int All, IReadOnlyDictionary<FoundResult, int> Counts)
    {
        public int Right => Counts.GetValueOrDefault(FoundResult.Right);

        // How often it's right in percent, and between what it's likely to be for all such photos, 95% sure (Wilson's interval, which also holds for few
        // photos and for none wrong). Null without any.
        public (double Percent, double Low, double High)? Likely
        {
            get
            {
                const double Sureness = 1.96;
                if (All == 0) return null;
                double all = All, share = Right / all, square = Sureness * Sureness;
                var middle = (share + square / (2 * all)) / (1 + square / all);
                var half = Sureness * Math.Sqrt(share * (1 - share) / all + square / (4 * all * all)) / (1 + square / all);
                return (100 * share, 100 * (middle - half), 100 * (middle + half));
            }
        }
    }

    // The results of a kind of animals, or of all the ones below a line of the keyword list. The code is of its line, null for all animals. The others are
    // the ones of the lines below it that have too few photos.
    public sealed record KindResults(string? Code, string Name, bool IsTotal, bool IsOfTheOthers, SampleCount Photos, IReadOnlyDictionary<ResultPart, PartResults> Parts);

    // How often what the AI model finds is right, by the user's answers about the photos to check it with
    internal sealed class CheckingResults
    {
        private readonly PhotoLibrary library;
        private readonly IReadOnlyDictionary<string, string> countedAs;
        private readonly IReadOnlyList<Compared> compared;

        private sealed record Compared(SamplePhoto Photo, FoundComparison Comparison, IReadOnlyList<string> Kinds);

        public CheckingResults(Samples samples, PhotoLibrary library, IReadOnlyDictionary<string, KeptFindings> found)
        {
            this.library = library;
            countedAs = AnimalKinds.CountedAs(library, CheckingSet.CanCheckWith(samples, library));
            var looked = AnsweredOf(samples).Where(photo => found.ContainsKey(photo.Id)).ToList();
            compared = looked.Select(photo => (Photo: photo, Comparison: FoundComparison.Of(samples.Answers[photo.Id], found[photo.Id], samples.Corrections.GetValueOrDefault(photo.Id))))
                .Where(one => one.Comparison != null).Select(one => new Compared(one.Photo, one.Comparison!, library.Find(one.Photo)?.Photo.Kinds ?? [])).ToList();
            NothingFound = looked.Count - compared.Count;
            ChangedLater = compared.Count(one => samples.Answers[one.Photo.Id].ChangedLater);
        }

        // The ones where the model had no place to start from
        public int NothingFound { get; }

        // The ones whose answers the user changed after seeing what the model found
        public int ChangedLater { get; }

        // The photos to check the model with that all the questions are answered about, the newest first
        internal static IEnumerable<SamplePhoto> AnsweredOf(Samples samples) => new CheckingSet(samples).Photos.Where(photo => samples.Answers.GetValueOrDefault(photo.Id)?.AreAllGiven == true);

        // The lines right below the one of all animals, each with the kinds below it the model is checked with by themselves, and all animals last. Only with
        // photos. A photo of two kinds counts for both, but once in a total, where also the ones count whose kind has too few.
        public IReadOnlyList<KindResults> Kinds()
        {
            var kinds = new List<KindResults>();
            foreach (var line in library.AnimalLines.Skip(1).Where(line => line.Code.Length == library.AnimalLines[0].Code.Length + 1))
            {
                var total = OfTotal(line.Code).ToList();
                if (total.Count == 0) continue;
                kinds.Add(Results(line.Code, line.ListText, true, false, total));
                // All of them together are the total already
                kinds.AddRange(library.AnimalLines.Where(kind => AnimalKinds.IsOf(kind.Code, line)).Select(kind => (Line: kind, Photos: OfKind(kind.Code).ToList(), IsOfTheOthers: IsOfTheOthers(kind)))
                    .Where(kind => kind.Photos.Count > 0 && (kind.Line != line || kind.IsOfTheOthers)).Select(kind => Results(kind.Line.Code, kind.Line.ListText, false, kind.IsOfTheOthers, kind.Photos)));
            }
            kinds.Add(Results(null, "All", true, false, compared));
            return kinds;
        }

        // The photos behind one of the numbers
        public IEnumerable<SamplePhoto> PhotosOf(string? code, bool isTotal, ResultPart part, FoundResult result) =>
            (code == null ? compared : isTotal ? OfTotal(code) : OfKind(code)).Where(one => ResultsOf(one.Comparison, part).Contains(result)).Select(one => one.Photo);

        // As the table names it, null if the list has no such line any more
        public string? NameOf(string? code, bool isTotal) =>
            code == null ? "All" : library.AnimalLines.FirstOrDefault(line => line.Code == code) is { } line ? line.ListText + (!isTotal && IsOfTheOthers(line) ? OthersText : "") : null;

        public const string OthersText = ", the others";

        private bool IsOfTheOthers(KeywordLine kind) => countedAs.Values.Any(other => other != kind.Code && AnimalKinds.IsOf(other, kind));

        private IEnumerable<Compared> OfTotal(string code) => compared.Where(one => one.Kinds.Any(kind => kind.StartsWith(code, StringComparison.Ordinal)));

        private IEnumerable<Compared> OfKind(string code) => compared.Where(one => one.Kinds.Any(kind => countedAs.GetValueOrDefault(kind) == code));

        private static KindResults Results(string? code, string name, bool isTotal, bool isOfTheOthers, IReadOnlyList<Compared> photos) => new(code, name, isTotal, isOfTheOthers, SampleCount.Of(photos.Select(one => one.Photo).ToList()),
            Enum.GetValues<ResultPart>().ToDictionary(part => part, part => ResultsOf(photos, part)));

        private static PartResults ResultsOf(IReadOnlyList<Compared> photos, ResultPart part)
        {
            var results = photos.Select(one => ResultsOf(one.Comparison, part)).Where(ofOne => ofOne.Count > 0).ToList();
            return new PartResults(results.Count, results.SelectMany(ofOne => ofOne).CountBy(result => result).ToDictionary());
        }

        // Empty if the part isn't compared
        private static IReadOnlyList<FoundResult> ResultsOf(FoundComparison comparison, ResultPart part) =>
            part switch { ResultPart.Head => ListOf(comparison.Head), ResultPart.Eye => ListOf(comparison.Eye), _ => comparison.OthersInDetail };

        private static IReadOnlyList<FoundResult> ListOf(FoundResult? result) => result is { } one ? [one] : [];
    }
}
