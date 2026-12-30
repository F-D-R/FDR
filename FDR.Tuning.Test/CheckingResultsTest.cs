using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using FDR.Tools.Library;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class CheckingResultsTest
    {
        private const string Folder = "<library>/a";

        private static readonly DateTime Morning = new(2024, 5, 17, 6, 0, 0);

        private static readonly IReadOnlyList<KeywordLine> Lines =
            new[] { ("A", "Animals"), ("AB", "Birds"), ("ABD", "Ducks"), ("ABO", "Owls"), ("ABS", "Swans"), ("AM", "Mammals"), ("AR", "Reptiles") }.Select(line => new KeywordLine(line.Item1, null, line.Item2, new Dictionary<string, string>())).ToList();

        private static readonly PartPlace NotVisible = new(PartSeen.NotVisible);
        private static readonly PartPlace AtTheHead = new(PartSeen.Visible, 1000, 800);
        private static readonly PartPlace Elsewhere = new(PartSeen.Visible, 3000, 800);
        private static readonly PartPlace AtTheEye = new(PartSeen.Visible, 1040, 780);

        // Its head and eye are where the places above are, and it sees no others
        private static readonly FoundByModel Found = new(1, new FoundHead(1000, 800, 177, 5, true), [new FoundEye(1040, 780, 3)], false);

        private readonly List<LibraryPhoto> photos = [];
        private readonly List<object> lines = [];
        private readonly Dictionary<string, KeptFindings> found = [];

        [SetUp]
        public void WithoutPhotos()
        {
            photos.Clear();
            lines.Clear();
            found.Clear();
        }

        // Enough of a kind that the model is checked with it, on 20 days, none of them chosen, and none close to another
        private void AddToLibrary(string kind, int count = 40)
        {
            var start = Morning.AddMinutes(photos.Count);
            photos.AddRange(Enumerable.Range(0, count).Select(number => Photo($"{kind} {number}.CR3", start.AddDays(number % 20).AddHours(number / 20), kind)).ToList());
        }

        private static LibraryPhoto Photo(string name, DateTime taken, params string[] kinds) => new(name, "a.jpg", taken, "Canon EOS R5", null, 1200, 800, null, null, null, null, null, null) { Kinds = kinds };

        // A chosen photo of a day of its own, of which all the questions are answered and the model has looked at it
        private string AddChosen(string name, PartPlace head, PartPlace eye, bool hasOthers, params string[] kinds)
        {
            var photo = Photo(name + ".CR3", Morning.AddDays(-1 - lines.Count), kinds);
            photos.Add(photo);
            lines.AddRange([new SamplePhoto(name, null, photo.Name, Folder, photo.Camera, photo.Taken, default, "a.gz"), new CheckingPhoto(name, default),
                new CheckingAnswers(name, head, eye, head.Seen == PartSeen.Visible ? SharpnessAnswer.Sharp : null, hasOthers, null, default)]);
            found[name] = new KeptFindings(name, 1, 1, Found, new FoundBox(1040, 780, 40, 40), []);
            return name;
        }

        private CheckingResults Results => new(lines.Aggregate(Samples.None, (samples, line) => samples.With(line)), new PhotoLibrary([new LibraryFolder(Folder, photos)]) { AnimalLines = Lines }, found);

        private static (int Right, int All) Of(KindResults kind, ResultPart part) => (kind.Parts[part].Right, kind.Parts[part].All);

        [Test]
        public void EachKindHasItsResultsAndCountsInATotal()
        {
            // There are no owls to check with yet
            foreach (var kind in new[] { "ABD", "ABO", "ABS", "AM" }) AddToLibrary(kind);
            AddChosen("duck 1", AtTheHead, AtTheEye, false, "ABD");
            AddChosen("duck 2", Elsewhere, AtTheEye, true, "ABD");
            AddChosen("duck 3", AtTheHead, NotVisible, false, "ABD");
            AddChosen("swan", AtTheHead, Elsewhere, false, "ABS");
            AddChosen("fox", AtTheHead, AtTheEye, true, "AM");

            var kinds = Results.Kinds();

            kinds.Select(kind => (kind.Code, kind.Name, kind.IsTotal, kind.IsOfTheOthers, kind.Photos)).Should().Equal(
                ("AB", "Birds", true, false, new SampleCount(4, 4)), ("ABD", "Ducks", false, false, new SampleCount(3, 3)), ("ABS", "Swans", false, false, new SampleCount(1, 1)),
                ("AM", "Mammals", true, false, new SampleCount(1, 1)), (null, "All", true, false, new SampleCount(5, 5)));
            kinds.Select(kind => Of(kind, ResultPart.Head)).Should().Equal((3, 4), (2, 3), (1, 1), (1, 1), (4, 5));
            kinds.Select(kind => Of(kind, ResultPart.Eye)).Should().Equal((2, 3), (2, 2), (0, 1), (1, 1), (3, 4));
            kinds.Select(kind => Of(kind, ResultPart.Others)).Should().Equal((3, 4), (2, 3), (1, 1), (0, 1), (3, 5));
        }

        // The ones with too few are together, and the ones that are too few even so only in the totals
        [Test]
        public void KindsWithTooFewPhotosAreTogether()
        {
            AddToLibrary("ABD");
            AddToLibrary("ABS", 15);
            AddToLibrary("ABO", 15);
            AddChosen("duck", AtTheHead, AtTheEye, false, "ABD");
            AddChosen("swan", AtTheHead, AtTheEye, false, "ABS");
            AddChosen("owl", AtTheHead, AtTheEye, false, "ABO");
            AddChosen("fox", AtTheHead, AtTheEye, false, "AM");
            AddChosen("without a kind", AtTheHead, AtTheEye, false);

            Results.Kinds().Select(kind => (kind.Name, kind.IsTotal, kind.IsOfTheOthers, kind.Photos.Samples)).Should().Equal(
                ("Birds", true, false, 3), ("Birds", false, true, 2), ("Ducks", false, false, 1), ("Mammals", true, false, 1), ("All", true, false, 5));
            (Results.NameOf("AB", true), Results.NameOf("AB", false), Results.NameOf("ABD", false), Results.NameOf(null, true), Results.NameOf("X", false)).Should().Be(("Birds", "Birds, the others", "Ducks", "All", null));
        }

        // As it's told of what kind it is by the library
        [Test]
        public void APhotoThatIsntInTheLibraryAnyMoreCountsForAll()
        {
            AddToLibrary("ABD");
            AddChosen("duck", AtTheHead, AtTheEye, false, "ABD");
            AddChosen("gone", AtTheHead, AtTheEye, false, "ABD");
            photos.RemoveAt(photos.Count - 1);

            Results.Kinds().Select(kind => (kind.Name, kind.Photos.Samples)).Should().Equal(("Birds", 1), ("Ducks", 1), ("All", 2));
        }

        [Test]
        public void APhotoOfTwoKindsCountsOnceInATotal()
        {
            AddToLibrary("ABD");
            AddToLibrary("ABS");
            AddChosen("duck and swan", AtTheHead, AtTheEye, false, "ABD", "ABS");

            Results.Kinds().Select(kind => (kind.Name, kind.Photos.Samples)).Should().Equal(("Birds", 1), ("Ducks", 1), ("Swans", 1), ("All", 1));
        }

        [Test]
        public void OnlyAnsweredPhotosTheModelHasLookedAtCount()
        {
            AddToLibrary("ABD");
            AddChosen("duck", AtTheHead, AtTheEye, false, "ABD");
            found.Remove(AddChosen("not looked at", AtTheHead, AtTheEye, false, "ABD"));
            lines.Add(new CheckingAnswers(AddChosen("not all answered", AtTheHead, AtTheEye, false, "ABD"), AtTheHead, null, null, null, null, default));
            var nothing = AddChosen("nothing found", AtTheHead, AtTheEye, false, "ABD");
            found[nothing] = found[nothing] with { Found = null, Measured = null };
            var changed = AddChosen("changed", AtTheHead, AtTheEye, false, "ABD");
            lines.Add(new CheckingAnswers(changed, AtTheHead, AtTheEye, SharpnessAnswer.Soft, false, null, default) { ChangedLater = true });

            var results = Results;

            results.Kinds()[^1].Photos.Samples.Should().Be(2);
            (results.NothingFound, results.ChangedLater).Should().Be((1, 1));
        }

        [Test]
        public void WhereItCantBeToldWhichAnimalCountsOnlyTheOthersAreCounted()
        {
            AddToLibrary("ABD");
            AddChosen("duck", AtTheHead, AtTheEye, false, "ABD");
            lines.Add(new CheckingAnswers(AddChosen("flock", Elsewhere, Elsewhere, true, "ABD"), null, null, null, null, null, default) { CantTellWhich = true });

            var all = Results.Kinds()[^1];

            all.Photos.Samples.Should().Be(2);
            (Of(all, ResultPart.Head), Of(all, ResultPart.Eye), Of(all, ResultPart.Others)).Should().Be(((1, 1), (1, 1), (1, 2)));
        }

        [Test]
        public void TheUsersOwnWordCounts()
        {
            AddToLibrary("ABD");
            var duck = AddChosen("duck", Elsewhere, AtTheEye, false, "ABD");
            lines.Add(new FoundCorrection(duck, Found, FoundResult.WrongAnimal, null, default));

            var all = Results.Kinds()[^1];

            all.Parts[ResultPart.Head].Counts.Should().BeEquivalentTo(new Dictionary<FoundResult, int>() { [FoundResult.WrongAnimal] = 1 });
            all.Parts[ResultPart.Eye].All.Should().Be(0, "it's of another animal");
        }

        // As where the only box is on a reflection, and the real one has none
        [Test]
        public void OthersCanBeMissedAndSeenWithoutNeedInOnePhoto()
        {
            AddToLibrary("ABD");
            FoundBox[] box = [new(100, 200, 50, 60)];
            void SeesSome(string name) => found[name] = found[name] with { Found = Found with { OthersSeen = true }, Others = box };
            AddChosen("missed", AtTheHead, AtTheEye, true, "ABD");
            SeesSome(AddChosen("blurred", AtTheHead, AtTheEye, false, "ABD"));
            SeesSome(AddChosen("right", AtTheHead, AtTheEye, true, "ABD"));
            SeesSome(AddChosen("reflection", AtTheHead, AtTheEye, true, "ABD"));
            lines.Add(new FoundCorrection("reflection", Found with { OthersSeen = true }, null, null, default) { Others = FoundResult.Wrong, OtherBoxes = box });

            var results = Results;

            var others = results.Kinds()[^1].Parts[ResultPart.Others];
            others.Counts.Should().BeEquivalentTo(new Dictionary<FoundResult, int>() { [FoundResult.Right] = 1, [FoundResult.Missed] = 2, [FoundResult.SeenWithoutNeed] = 2 });
            (others.All, others.Right, others.Likely!.Value.Percent).Should().Be((4, 1, 25));
            string[] PhotosOf(FoundResult result) => results.PhotosOf(null, true, ResultPart.Others, result).Select(photo => photo.Id).ToArray();
            PhotosOf(FoundResult.Missed).Should().Equal("missed", "reflection");
            PhotosOf(FoundResult.SeenWithoutNeed).Should().Equal("blurred", "reflection");
        }

        // It isn't compared then, on the page it has a dash
        [Test]
        public void APartThatIsntComparedHasNoResults()
        {
            AddToLibrary("ABD");
            lines.Add(new CheckingAnswers(AddChosen("person", AtTheHead, AtTheEye, false, "ABD"), null, null, null, null, WithoutAnimalAnswer.Person, default));

            var all = Results.Kinds()[^1];

            foreach (var part in new[] { ResultPart.Eye, ResultPart.Others }) (all.Parts[part].All, all.Parts[part].Counts.Count, all.Parts[part].Likely).Should().Be((0, 0, null));
        }

        [Test]
        public void EachNumberHasItsPhotos()
        {
            AddToLibrary("ABD");
            AddToLibrary("ABS", 15);
            AddToLibrary("ABO", 15);
            AddChosen("duck 1", AtTheHead, AtTheEye, false, "ABD");
            AddChosen("duck 2", Elsewhere, AtTheEye, true, "ABD");
            AddChosen("swan", Elsewhere, NotVisible, false, "ABS");
            AddChosen("owl", AtTheHead, Elsewhere, true, "ABO");
            var results = Results;

            foreach (var kind in results.Kinds())
                foreach (var (part, counts) in kind.Parts)
                    foreach (var result in Enum.GetValues<FoundResult>())
                        results.PhotosOf(kind.Code, kind.IsTotal, part, result).Should().HaveCount(counts.Counts.GetValueOrDefault(result), $"{kind.Name} {part} {result}");
            results.PhotosOf("AB", true, ResultPart.Head, FoundResult.Wrong).Select(photo => photo.Id).Should().Equal("duck 2", "swan");
            results.PhotosOf("AB", false, ResultPart.Head, FoundResult.Wrong).Select(photo => photo.Id).Should().Equal("swan");
            results.PhotosOf("ABD", false, ResultPart.Head, FoundResult.Wrong).Select(photo => photo.Id).Should().Equal("duck 2");
            results.PhotosOf(null, true, ResultPart.Others, FoundResult.Missed).Select(photo => photo.Id).Should().Equal("duck 2", "owl");
        }

        // The values of Wilson's interval
        [TestCase(10, 0, 100, 72.2, 100)]
        [TestCase(0, 10, 0, 0, 27.8)]
        [TestCase(21, 9, 70, 52.1, 83.3)]
        [TestCase(210, 90, 70, 64.6, 74.9)]
        public void FewPhotosAreLessSure(int right, int wrong, double percent, double low, double high)
        {
            var likely = new PartResults(right + wrong, new Dictionary<FoundResult, int>() { [FoundResult.Right] = right, [FoundResult.Wrong] = wrong }).Likely!.Value;

            likely.Percent.Should().BeApproximately(percent, 0.05);
            likely.Low.Should().BeApproximately(low, 0.05);
            likely.High.Should().BeApproximately(high, 0.05);
        }

        [Test]
        public void WithoutPhotosNothingIsLikely()
        {
            new PartResults(0, new Dictionary<FoundResult, int>()).Likely.Should().BeNull();
            Results.Kinds().Should().ContainSingle().Which.Photos.Samples.Should().Be(0);
        }
    }
}
