using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using FDR.Tools.Library;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class AnimalKindsTest
    {
        private static readonly DateTime Morning = new(2024, 5, 17, 6, 0, 0);

        private static readonly LibraryLanguage[] Languages = [new("en", "English"), new("hu", "magyar")];

        private static KeywordLine Line(string code, string text, string? english = null, string? hungarian = null) =>
            new(code, null, text, new[] { ("en", english), ("hu", hungarian), ("de", text + " auf Deutsch") }.Where(keyword => keyword.Item2 != null).ToDictionary(keyword => keyword.Item1, keyword => keyword.Item2!));

        private static readonly KeywordLine[] List =
        [
            Line("N", "Nature", "nature"), Line("NA", "Animals", "animal", "állat"), Line("NAB", "Birds", "bird"), Line("NABW", "Waterbirds", "waterbird"), Line("NABWD", "Ducks", "duck", "kacsa"),
            Line("NABWS", "Swans", "swan"), Line("NABS", "Songbirds", "songbird"), Line("NAM", "Mammals", "mammal"), Line("NL", "Landscapes", "landscape")
        ];

        private static IReadOnlyList<KeywordLine> Lines => AnimalKinds.LinesFor(List, Languages, "Animal");

        private static LibraryPhoto Photo(DateTime? taken, params string[] kinds) => new("1.CR3", "1.jpg", taken, "Canon EOS R5", null, 1200, 800, null, null, null, null, null, null) { Kinds = kinds };

        private static IReadOnlyList<AnimalKind> CountOf(IEnumerable<LibraryPhoto> photos, params DateOnly[] learnedDays) =>
            AnimalKinds.CountIn(new PhotoLibrary([new LibraryFolder("<library>/a", photos.ToList())]) { AnimalLines = Lines }, photo => photo.Day is { } day && !learnedDays.Contains(day));

        [TestCase("animal")]
        [TestCase("Állat")]
        public void TheKindsAreTheLinesOfTheKeywordForAnimalsAndBelowIt(string keyword)
        {
            AnimalKinds.LinesFor(List, Languages, keyword).Select(line => line.ListText).Should().Equal("Animals", "Birds", "Waterbirds", "Ducks", "Swans", "Songbirds", "Mammals");
        }

        // A deleted language's keyword isn't shown to the user, and none is given by the text in the list
        [TestCase("Animals auf Deutsch")]
        [TestCase("Animals")]
        public void WithoutALineForAnimalsThereAreNoKinds(string keyword)
        {
            AnimalKinds.LinesFor(List, Languages, keyword).Should().BeEmpty();
            AnimalKinds.CountIn(new PhotoLibrary([new LibraryFolder("<library>/a", [Photo(Morning)])]), _ => true).Should().BeEmpty();
        }

        [TestCase("nature, animal, bird, waterbird, duck", "NABWD")]
        [TestCase("animal, bird", "NAB")]
        [TestCase("animal, Duck", "NABWD")]
        [TestCase("animal, kacsa", "NABWD")]
        [TestCase("animal, bird, waterbird, duck, swan, mammal", "NABWD,NABWS,NAM")]
        [TestCase("animal, forest", "NA")]
        [TestCase("animal, ducks", "NA")]
        public void APhotoIsOfTheLowestLinesOfItsKeywords(string keywords, string kinds) => AnimalKinds.KindsOf(Lines, Languages, GroupKeywords.In([keywords])).Should().Equal(kinds.Split(','));

        [Test]
        public void ALineHasThePhotosOfTheLinesBelowItToo()
        {
            var kinds = CountOf([Photo(Morning, "NABWD"), Photo(Morning.AddDays(1), "NABWD", "NABWS"), Photo(Morning.AddDays(1), "NAB"), Photo(Morning.AddDays(2), "NAM"), Photo(Morning.AddDays(2), "NA")]);

            kinds.Select(kind => (kind.Name, kind.Level, kind.Photos, kind.Days, kind.WithoutFinerKind)).Should().Equal(
                ("Animals", 0, 5, 3, 1), ("Birds", 1, 3, 2, 1), ("Waterbirds", 2, 2, 2, 0), ("Ducks", 3, 2, 2, 0), ("Swans", 3, 1, 1, 0), ("Songbirds", 2, 0, 0, 0), ("Mammals", 1, 1, 1, 0));
        }

        [Test]
        public void OnlyThePhotosTheModelCanBeCheckedWithCount()
        {
            var photo = Photo(Morning, "NAM");

            CountOf([photo, photo with { Jpg = null }, photo with { Error = "It's damaged." }, photo with { Camera = "Canon EOS 6D" }, photo with { Camera = null }, photo with { Camera = "Canon EOS R5m2" }, photo with { Kinds = [] }])[^1].Photos.Should().Be(2);
        }

        // As many as can be chosen with 5 minutes between two of them
        [Test]
        public void PhotosTakenCloseToEachOtherCountOnce()
        {
            int ApartOf(params double[] minutes) => CountOf(minutes.Select(minute => Photo(Morning.AddMinutes(minute), "NAM")))[^1].Apart;

            ApartOf(0, 1, 2, 4.9).Should().Be(1);
            ApartOf(5, 0).Should().Be(2);
            ApartOf(6, 0, 3, 9, 12).Should().Be(3);
            CountOf([Photo(null, "NAM"), Photo(Morning, "NAM"), Photo(null, "NAM")])[^1].Apart.Should().Be(1, "one without its time may be close to any");
        }

        [TestCase(20, 5, 0, 0, 0)]
        [TestCase(19, 5, 0, 1, 0)]
        [TestCase(20, 4, 0, 0, 1)]
        [TestCase(8, 2, 0, 12, 3)]
        [TestCase(60, 10, 5, 0, 0)]
        [TestCase(60, 10, 6, 0, 1)]
        [TestCase(20, 10, 5, 0, 0)]
        [TestCase(20, 10, 6, 2, 1)]
        [TestCase(200, 20, 20, 10, 5)]
        [TestCase(200, 20, 0, 0, 0)]
        public void AKindNeedsPhotosForCheckingAndForLearningOfEnoughDays(int photos, int days, int learnedDays, int missingPhotos, int missingDays)
        {
            var kind = CountOf(Enumerable.Range(0, photos).Select(number => Photo(Morning.AddDays(number % days).AddMinutes(10 * (number / days)), "NAM")), Enumerable.Range(0, learnedDays).Select(day => DateOnly.FromDateTime(Morning).AddDays(day)).ToArray())[^1];

            (kind.Apart, kind.MissingPhotos, kind.MissingDays, kind.HasEnough).Should().Be((photos, missingPhotos, missingDays, missingPhotos + missingDays == 0));
        }

        [TestCase(20, 40)]
        [TestCase(59, 1)]
        [TestCase(60, 0)]
        [TestCase(75, 0)]
        [TestCase(19, 0)]
        public void OneWithEnoughTellsHowManyMoreWouldHelp(int photos, int more)
        {
            var kinds = CountOf(PhotosOf("NABWD", photos));

            kinds.Select(kind => (kind.Name, kind.MoreOfUse)).Where(kind => kind.MoreOfUse != 0).Should().Equal(more > 0 ? [("Ducks", more)] : []);
        }

        // As many for learning
        [TestCase(1, 10)]
        [TestCase(21, 10)]
        [TestCase(47, 23)]
        [TestCase(60, 30)]
        [TestCase(200, 30)]
        public void HalfOfThePhotosOfUseAreForChecking(int photos, int forChecking)
        {
            // Two within the 5 minutes
            var twice = PhotosOf("NAM", photos).SelectMany(photo => new[] { photo, photo with { Taken = photo.Taken!.Value.AddMinutes(1) } }).ToList();

            AnimalKinds.ForCheckingOf(new PhotoLibrary([new LibraryFolder("<library>/a", twice)]).Photos).Should().Be(forChecking);
        }

        // An hour after each other, on the days in turn, each kind on days of its own
        private static IEnumerable<LibraryPhoto> PhotosOf(string kind, int count, int days = 20) =>
            Enumerable.Range(0, count).Select(number => Photo(Morning.AddDays(100 * Array.FindIndex(List, line => line.Code == kind) + number % days).AddHours(number / days), kind));

        private static string CountedAs(params IEnumerable<LibraryPhoto>[] photos) =>
            string.Join(" ", AnimalKinds.CountedAs(new PhotoLibrary([new LibraryFolder("<library>/a", photos.SelectMany(some => some).ToList())]) { AnimalLines = Lines }, _ => true).OrderBy(line => line.Key, StringComparer.Ordinal).Select(line => $"{line.Key}:{line.Value}"));

        [Test]
        public void AKindWithTooFewPhotosIsCountedWithTheLineAboveIt()
        {
            CountedAs(PhotosOf("NABWD", 20)).Should().Be("NABWD:NABWD");
            CountedAs(PhotosOf("NABWD", 12), PhotosOf("NABWS", 8)).Should().Be("NABWD:NABW NABWS:NABW");
            CountedAs(PhotosOf("NABWD", 20), PhotosOf("NABWS", 12), PhotosOf("NABS", 8)).Should().Be("NABS:NAB NABWD:NABWD NABWS:NAB");
            CountedAs(PhotosOf("NABWD", 20, 4), PhotosOf("NABS", 20, 5)).Should().Be("NABS:NABS", "the ducks are of too few days, and there's nothing to count them with");
            CountedAs(PhotosOf("NABWD", 15), PhotosOf("NAM", 15)).Should().BeEmpty("birds and mammals together tell nothing");
        }

        // As the ones the tool's old categories were taken over from, which knew only birds and mammals
        [Test]
        public void PhotosWithoutAFinerKeywordCountOnlyIfNoneHasOne()
        {
            CountedAs(PhotosOf("NABW", 60)).Should().Be("NABW:NABW NABWD:NABW NABWS:NABW");
            CountedAs(PhotosOf("NABW", 60), PhotosOf("NABWD", 1)).Should().BeEmpty();
            CountedAs(PhotosOf("NABW", 60), PhotosOf("NABWD", 60)).Should().Be("NABWD:NABWD");
        }

        [Test]
        public void TheTableTellsWhatAKindIsCountedWith()
        {
            CountOf(PhotosOf("NABWD", 12).Concat(PhotosOf("NABS", 12)).Concat(PhotosOf("NAM", 60))).Select(kind => (kind.Name, kind.CountedWith)).Should().Equal(
                ("Animals", null), ("Birds", null), ("Waterbirds", null), ("Ducks", "Birds"), ("Swans", null), ("Songbirds", "Birds"), ("Mammals", null));
        }

        // Else all of them could be ducks
        [Test]
        public void OneWithFinerKindsNeverHasEnough()
        {
            var kinds = CountOf(Enumerable.Range(0, 60).Select(number => Photo(Morning.AddDays(number), "NABW")));

            kinds.Where(kind => kind.HasFinerKinds).Select(kind => (kind.Name, kind.IsMissingSome, kind.HasEnough)).Should().Equal(("Animals", false, false), ("Birds", false, false), ("Waterbirds", false, false));
        }
    }
}
