using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using FDR.Tools.Library;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class CheckingChoiceTest
    {
        private const string Folder = "<library>/a";

        private static readonly DateTime Morning = new(2024, 5, 17, 6, 0, 0);

        private static readonly IReadOnlyList<KeywordLine> Lines =
            new[] { ("A", "Animals"), ("AB", "Birds"), ("ABD", "Ducks"), ("ABO", "Owls"), ("ABS", "Swans"), ("AM", "Mammals") }.Select(line => new KeywordLine(line.Item1, null, line.Item2, new Dictionary<string, string>())).ToList();

        private static LibraryPhoto Photo(string name, DateTime? taken, params string[] kinds) => new(name, "a.jpg", taken, "Canon EOS R5", null, 1200, 800, null, null, null, null, null, null) { Kinds = kinds };

        // An hour after each other, on the days in turn from this one on
        private static IEnumerable<LibraryPhoto> PhotosOf(string kind, int count, int days, int firstDay = 0) =>
            Enumerable.Range(0, count).Select(number => Photo($"{kind} {firstDay}-{number}.CR3", Morning.AddDays(firstDay + number % days).AddHours(number / days), kind));

        private static PhotoLibrary LibraryOf(params IEnumerable<LibraryPhoto>[] photos) => new([new LibraryFolder(Folder, photos.SelectMany(some => some).ToList())]) { AnimalLines = Lines };

        private static SamplePhoto SampleOf(LibraryPhoto photo) => new("id of " + photo.Name, null, photo.Name, Folder, photo.Camera, photo.Taken, default, photo.Name + ".gz");

        private static Samples SamplesOf(IEnumerable<object> lines) => lines.Aggregate(Samples.None, (samples, line) => samples.With(line));

        private static IEnumerable<object> Chosen(IEnumerable<LibraryPhoto> photos) => photos.Select(SampleOf).SelectMany(sample => new object[] { sample, new CheckingPhoto(sample.Id, default) });

        private static readonly HashSet<LibraryCandidate> NoneTried = [];

        private static List<(string Kind, LibraryCandidate Photo)> ChooseFrom(Samples samples, PhotoLibrary library, int count = 1000, int number = 1) => new CheckingChoice(samples, library).Choose(count, new Random(number), NoneTried).ToList();

        [Test]
        public void HalfOfEachKindWithEnoughPhotosAreChosenUpToThirty()
        {
            var library = LibraryOf(PhotosOf("ABD", 100, 20), PhotosOf("ABS", 47, 20, 30), PhotosOf("ABO", 19, 5, 60), PhotosOf("AM", 20, 5, 90));

            var chosen = ChooseFrom(Samples.None, library);

            chosen.CountBy(one => one.Kind).Should().BeEquivalentTo(new Dictionary<string, int>() { ["ABD"] = 30, ["ABS"] = 23, ["AM"] = 10 });
            chosen.Should().OnlyContain(one => one.Photo.Photo.Kinds.Contains(one.Kind));
            new CheckingChoice(Samples.None, library).Kinds().Should().Equal(
                new CheckedKind("Ducks", false, new SampleCount(0, 0), 30), new CheckedKind("Swans", false, new SampleCount(0, 0), 23), new CheckedKind("Mammals", false, new SampleCount(0, 0), 10));
        }

        [Test]
        public void KindsWithTooFewAreChosenTogether()
        {
            var library = LibraryOf(PhotosOf("ABD", 60, 20), PhotosOf("ABO", 12, 20, 30), PhotosOf("ABS", 15, 20, 60));

            ChooseFrom(Samples.None, library).CountBy(one => one.Kind).Should().BeEquivalentTo(new Dictionary<string, int>() { ["ABD"] = 30, ["AB"] = 13 });
            new CheckingChoice(Samples.None, library).Kinds().Select(kind => (kind.Name, kind.IsOfTheOthers)).Should().Equal(("Birds", true), ("Ducks", false));
        }

        // A day with many photos would fill a kind alone
        [Test]
        public void TheDaysOfAKindTakeTurns()
        {
            var library = LibraryOf(PhotosOf("AM", 15, 1), PhotosOf("AM", 66, 11, 1).Select(photo => photo with { Taken = photo.Taken!.Value.AddMinutes(1) }));

            for (var number = 0; number < 20; number++)
                ChooseFrom(Samples.None, library, 1000, number).CountBy(one => one.Photo.Day!.Value).Select(day => day.Value).Should().HaveCount(12).And.OnlyContain(count => count == 2 || count == 3);
        }

        [Test]
        public void TheyComeByChance()
        {
            var library = LibraryOf(PhotosOf("AM", 200, 20));

            Enumerable.Range(0, 100).SelectMany(number => ChooseFrom(Samples.None, library, 1, number)).Select(one => one.Photo.FileName).Distinct().Should().HaveCountGreaterThan(50);
        }

        [Test]
        public void NoneIsCloseToAnotherOfAnyKind()
        {
            // Two kinds a minute from each other
            var ducks = PhotosOf("ABD", 60, 20).ToList();
            var library = LibraryOf(ducks, ducks.Select(duck => Photo("swan of " + duck.Name, duck.Taken!.Value.AddMinutes(1), "ABS")));
            var samples = SamplesOf(Chosen(ducks.Take(5)));

            var times = ChooseFrom(samples, library).Select(one => one.Photo.Photo.Taken!.Value).Concat(ducks.Take(5).Select(duck => duck.Taken!.Value)).Order().ToList();

            times.Should().HaveCount(60, "25 more ducks and 30 swans");
            times.Zip(times.Skip(1), (one, next) => next - one).Should().OnlyContain(between => between >= TimeSpan.FromMinutes(5));
        }

        [Test]
        public void TheOnesChosenBeforeCount()
        {
            var photos = PhotosOf("AM", 80, 20).ToList();
            var library = LibraryOf(photos);

            var chosen = ChooseFrom(SamplesOf(Chosen(photos.Take(20))), library);

            chosen.Should().HaveCount(10);
            chosen.Select(one => one.Photo.FileName).Should().NotIntersectWith(photos.Take(20).Select(photo => photo.Name));
            chosen.Select(one => one.Photo.Day).Should().OnlyHaveUniqueItems("each day has one already");
            new CheckingChoice(SamplesOf(Chosen(photos.Take(20))), library).Kinds().Should().Equal(new CheckedKind("Mammals", false, new SampleCount(20, 20), 10));
            ChooseFrom(SamplesOf(Chosen(photos.Take(33))), library).Should().BeEmpty();
        }

        // As the user takes photos of a rare kind over the years
        [Test]
        public void MoreCanBeChosenWhenThereAreMorePhotos()
        {
            var before = PhotosOf("AM", 24, 12).ToList();
            var chosen = ChooseFrom(Samples.None, LibraryOf(before)).Select(one => one.Photo.Photo).ToList();
            chosen.Should().HaveCount(12);

            CheckedKind Mammals(IEnumerable<LibraryPhoto> more, params IEnumerable<object> learned) => new CheckingChoice(SamplesOf([.. Chosen(chosen), .. learned]), LibraryOf(before, more)).Kinds().Single();

            Mammals([]).CanChoose.Should().Be(0);
            Mammals(PhotosOf("AM", 16, 4, 50)).Should().Be(new CheckedKind("Mammals", false, SampleCount.Of(chosen.Select(SampleOf).ToList()), 8));
            // All the days until then were learned from since
            var learned = before.Select(photo => new LearnedShot("x", DateOnly.FromDateTime(photo.Taken!.Value), null, null)).ToList();
            Mammals([], learned).Should().Be(new CheckedKind("Mammals", false, SampleCount.Of(chosen.Select(SampleOf).ToList()), 0), "the ones chosen before still count");
            Mammals(PhotosOf("AM", 3, 3, 50), learned).CanChoose.Should().Be(1);
            ChooseFrom(SamplesOf([.. Chosen(chosen), .. learned]), LibraryOf(before, PhotosOf("AM", 16, 4, 50))).Select(one => one.Photo.Day).Should().HaveCount(8).And.OnlyContain(day => day > DateOnly.FromDateTime(Morning).AddDays(49));
        }

        [Test]
        public void TheDaysWithoutOneChosenBeforeComeFirst()
        {
            var photos = PhotosOf("AM", 80, 20).ToList();
            // One more of each of these days could be chosen
            var ofFiveDays = photos.Where((_, number) => number % 20 < 5 && number < 60).ToList();

            for (var number = 0; number < 10; number++)
                ChooseFrom(SamplesOf(Chosen(ofFiveDays)), LibraryOf(photos), 1000, number).Select(one => one.Photo.Day!.Value).Should().HaveCount(15).And.OnlyHaveUniqueItems().And.OnlyContain(day => day >= DateOnly.FromDateTime(Morning).AddDays(5));
        }

        [Test]
        public void APhotoOfTwoKindsWithTooFewCountsOnce()
        {
            var both = PhotosOf("ABS", 14, 20).Select(photo => photo with { Kinds = ["ABD", "ABS"] }).ToList();
            var library = LibraryOf(both, PhotosOf("ABO", 18, 20, 30));

            new CheckingChoice(SamplesOf(Chosen(both.Take(6))), library).Kinds().Should().Equal(new CheckedKind("Birds", false, new SampleCount(6, 6), 10));
        }

        // As when the owls got more photos with keywords after the birds were chosen together
        [Test]
        public void TheOnesChosenBeforeCountForTheKindTheyHaveNow()
        {
            var owls = PhotosOf("ABO", 70, 20).ToList();
            var library = LibraryOf(owls, PhotosOf("ABS", 70, 20, 30));

            new CheckingChoice(SamplesOf(Chosen(owls.Take(12))), library).Kinds().Select(kind => (kind.Name, kind.Chosen.Samples, kind.CanChoose)).Should().Equal(("Owls", 12, 18), ("Swans", 0, 30));
        }

        [Test]
        public void APhotoOfTwoKindsCountsForBoth()
        {
            var both = PhotosOf("ABS", 60, 20).Select(photo => photo with { Kinds = ["ABD", "ABS"] });
            var library = LibraryOf(both, PhotosOf("ABD", 200, 20, 30));

            var chosen = ChooseFrom(Samples.None, library);

            chosen.Should().HaveCount(30).And.OnlyContain(one => one.Photo.Photo.Kinds.Count == 2);
        }

        [Test]
        public void OnlyPhotosWithATimeOfDaysTheModelDoesntKnowThatTheUserHasntSeenAreChosen()
        {
            var photos = PhotosOf("AM", 60, 20).ToList();
            var learned = PhotosOf("AM", 40, 2, 100).ToList();
            SamplePhoto takenOut = SampleOf(photos[0]), seen = SampleOf(photos[1]), known = SampleOf(photos[2]);
            var samples = SamplesOf([takenOut, seen, known, new CategoryGiven(takenOut.Id, CategoryAnswer.Skip, default), new PhotoFeedback(seen.Id, null, null, true, null, new FoundByModel(1, new FoundHead(1, 2, 3, 4, true), [], true), default),
                .. learned.Select(photo => new LearnedShot("x", DateOnly.FromDateTime(photo.Taken!.Value), null, null))]);
            // The day of one without its time may still be known by its folder
            var library = new PhotoLibrary([.. LibraryOf(photos, learned, [Photo("no time.CR3", null, "AM")]).Folders.Values, new LibraryFolder("<library>/240517_a", [Photo("only its day.CR3", null, "AM")])]) { AnimalLines = Lines };

            var ever = Enumerable.Range(0, 60).SelectMany(number => ChooseFrom(samples, library, 1000, number)).Select(one => one.Photo.FileName).ToHashSet();

            ever.Should().BeEquivalentTo(photos.Skip(2).Select(photo => photo.Name));
        }

        [Test]
        public void NoMoreThanAskedForAreChosenAndNoneTwice()
        {
            var library = LibraryOf(PhotosOf("ABD", 60, 20), PhotosOf("ABS", 60, 20, 30));
            var choice = new CheckingChoice(Samples.None, library);

            var first = choice.Choose(7, new Random(1), NoneTried).Select(one => one.Photo).ToHashSet();
            var second = choice.Choose(1000, new Random(1), first).Select(one => one.Photo).ToList();

            first.Should().HaveCount(7);
            second.Should().HaveCount(60).And.NotIntersectWith(first);
            choice.Choose(0, new Random(1), NoneTried).Should().BeEmpty();
        }

        [Test]
        public void WithoutALibraryThereAreNoKinds()
        {
            new CheckingChoice(Samples.None, PhotoLibrary.None).Kinds().Should().BeEmpty();
            ChooseFrom(Samples.None, PhotoLibrary.None).Should().BeEmpty();
        }
    }
}
