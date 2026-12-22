using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class LibraryPickerTest
    {
        private static readonly DateTime Morning = new(2024, 5, 17, 6, 0, 0);

        internal static LibraryPhoto Photo(string name, DateTime? taken) => new(name, 1, default, false, taken, null, null, null, null, null, null, null, null, null, null);

        internal static LibraryFolder Folder(string name, params LibraryPhoto[] photos) => new(name, default, photos);

        // Photos a minute apart
        private static LibraryPhoto[] Photos(DateTime from, int count) => Enumerable.Range(0, count).Select(number => Photo($"RAW/{number}.CR3", from.AddMinutes(number))).ToArray();

        private static LibraryPicker PickerOf(IEnumerable<LibraryFolder> folders, Samples? samples = null, IEnumerable<LibraryCandidate>? offered = null, Func<LibraryPhoto, bool>? fits = null, int seed = 1, PhotoOrder order = PhotoOrder.Random) =>
            new(folders, fits ?? (_ => true), order, samples ?? Samples.None, offered?.ToList() ?? [], new Random(seed));

        private static List<LibraryCandidate> AllOf(LibraryPicker picker)
        {
            var all = new List<LibraryCandidate>();
            while (picker.Take() is { } one) all.Add(one);
            return all;
        }

        private static Samples SampleOf(string folder, string name, DateTime? taken) => Samples.None.With(new SamplePhoto("id", null, name, folder, null, taken, default, null));

        [Test]
        public void EveryFolderHasItsTurnHoweverManyPhotosItHas()
        {
            var folders = new[] { Folder("a", Photos(Morning, 300)), Folder("b", Photos(Morning.AddDays(1), 2)), Folder("c", Photos(Morning.AddDays(2), 3)) };

            var taken = AllOf(PickerOf(folders));

            taken.Take(3).Select(one => one.Folder).Should().BeEquivalentTo("a", "b", "c");
            taken.Skip(3).Take(3).Select(one => one.Folder).Should().BeEquivalentTo("a", "b", "c");
            taken.Skip(6).Take(2).Select(one => one.Folder).Should().BeEquivalentTo("a", "c");
            taken.Should().HaveCount(305).And.OnlyHaveUniqueItems();
        }

        [Test]
        public void ThePhotosAndTheFoldersAreByChance()
        {
            var folders = Enumerable.Range(0, 5).Select(number => Folder($"{number}", Photos(Morning.AddDays(number), 50))).ToList();

            var first = Enumerable.Range(0, 20).Select(seed => PickerOf(folders, null, null, null, seed).Take()!).ToList();

            first.Select(one => one.Folder).Distinct().Should().HaveCountGreaterThan(3);
            first.Select(one => one.Photo.Name).Distinct().Should().HaveCountGreaterThan(10);
        }

        [TestCase(PhotoOrder.NewestFirst, "3 4 5 1 2 a.jpg b.jpg aa.jpg c.jpg")]
        [TestCase(PhotoOrder.OldestFirst, "a.jpg b.jpg aa.jpg 1 2 3 4 5 c.jpg")]
        public void ByShootingTimeTheDaysFollowEachOtherWhateverFolderTheyreIn(PhotoOrder order, string expected)
        {
            var folders = new[]
            {
                Folder("240517_a", Photo("2", Morning.AddHours(2)), Photo("1", Morning)),
                Folder("240518_b", Photo("4", Morning.AddDays(1).AddHours(1))),
                Folder("240518_c", Photo("5", Morning.AddDays(1).AddHours(2)), Photo("3", Morning.AddDays(1))),
                Folder("240516_more scans", Photo("aa.jpg", null)),
                Folder("240516 scans", Photo("b.jpg", null), Photo("a.jpg", null)),
                Folder("1 without a day", Photo("c.jpg", null))
            };

            AllOf(PickerOf(folders, null, null, null, 1, order)).Select(one => one.Photo.Name).Should().Equal(expected.Split(' '));
        }

        [TestCase(PhotoOrder.NewestFirst)]
        [TestCase(PhotoOrder.OldestFirst)]
        public void ByShootingTimeItGoesOnAfterTheOnesShown(PhotoOrder order)
        {
            var forward = order == PhotoOrder.OldestFirst ? 1 : -1;
            var (before, next) = (Photo("before", Morning.AddDays(-forward)), Photo("next", Morning.AddDays(forward)));
            var folders = new[] { Folder("a", [.. Enumerable.Range(0, 6).Select(number => Photo($"{number}", Morning.AddMinutes(number))), before, next]) };
            LibraryCandidate Shown(int number) => new("a", folders[0].Photos[number]);

            AllOf(PickerOf(folders, null, [Shown(3), Shown(0), new LibraryCandidate("a", before)], null, 1, order)).Select(one => one.Photo.Name).Should().Equal("4", "5", "next", "1", "2");
        }

        [Test]
        public void OfAMinuteThereIsOnePhotoOnly([Values] PhotoOrder order)
        {
            var folders = new[]
            {
                Folder("a", Photo("1", Morning), Photo("2", Morning.AddSeconds(59)), Photo("3", Morning.AddSeconds(60))),
                Folder("b", Photo("4", Morning.AddSeconds(30)))
            };

            for (var seed = 0; seed < 10; seed++)
                AllOf(PickerOf(folders, null, null, null, seed, order)).Select(one => one.Photo.Taken!.Value.Minute).Should().BeEquivalentTo([0, 1]);
        }

        [Test]
        public void AMinuteWithASampleOrOneShownIsLeftOut()
        {
            var folders = new[] { Folder("a", Photos(Morning, 4)) };

            var taken = AllOf(PickerOf(folders, SampleOf("another folder", "renamed.CR3", Morning.AddMinutes(1).AddSeconds(20)), [new LibraryCandidate("b", Photo("shown", Morning.AddMinutes(2)))]));

            taken.Select(one => one.Photo.Name).Should().BeEquivalentTo("RAW/0.CR3", "RAW/3.CR3");
        }

        // As a scan
        [Test]
        public void APhotoWithoutATimeIsKnownByItsName()
        {
            var folders = new[] { Folder("a", Photo("1.jpg", null), Photo("2.jpg", null), Photo("3.jpg", null)), Folder("b", Photo("1.jpg", null)) };

            var taken = AllOf(PickerOf(folders, SampleOf("a", "1.jpg", null), [new LibraryCandidate("a", Photo("3.jpg", null))]));

            taken.Select(one => (one.Folder, one.Photo.Name)).Should().BeEquivalentTo([("a", "2.jpg"), ("b", "1.jpg")]);
        }

        [Test]
        public void AScanInItsRawFolderIsKnownAsTheSampleHasIt()
        {
            var candidate = new LibraryCandidate("a", Photo("RAW/1.dng", null));

            (candidate.FolderOfFile, candidate.FileName).Should().Be(("a/RAW", "1.dng"));
            (new LibraryCandidate("a", Photo("1.jpg", null)).FolderOfFile, new LibraryCandidate("a", Photo("1.jpg", null)).FileName).Should().Be(("a", "1.jpg"));
            AllOf(PickerOf([Folder("a", candidate.Photo)], SampleOf(candidate.FolderOfFile, candidate.FileName, null))).Should().BeEmpty();
        }

        [Test]
        public void OnlyTheOnesThatFitAndCouldBeRead([Values] PhotoOrder order)
        {
            var folders = new[] { Folder("a", Photo("1", Morning) with { Error = "It's damaged." }, Photo("2", Morning.AddMinutes(1)), Photo("3", Morning.AddMinutes(2))), Folder("b", Photo("4", Morning.AddMinutes(3)) with { Error = "It's damaged." }) };

            AllOf(PickerOf(folders, null, null, photo => photo.Name != "3", 1, order)).Select(one => one.Photo.Name).Should().Equal("2");
        }

        [Test]
        public void ManyTakingAtTheSameTimeGetDifferentOnes()
        {
            var picker = PickerOf([Folder("a", Photos(Morning, 500)), Folder("b", Photos(Morning.AddDays(1), 500))]);

            var taken = Enumerable.Range(0, 1000).AsParallel().WithDegreeOfParallelism(8).Select(_ => picker.Take()).ToList();

            taken.Should().NotContainNulls().And.OnlyHaveUniqueItems();
            picker.Take().Should().BeNull();
        }
    }
}
