using System;
using System.Linq;
using AwesomeAssertions;
using FDR.Tools.Library;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class SampleCountsTest
    {
        private static readonly DateOnly Day = new(2024, 5, 17);
        private static readonly PhotoData Lying = new(8192, 5464, 1, null, null, null, null, null, null);
        private static readonly PhotoData Standing = Lying with { Orientation = 8 };

        private static SamplePhoto PhotoOn(string id, DateOnly? day, string? camera = "One", PhotoData? data = null, PhotoGroup? group = PhotoGroup.Animals, bool withCopy = true) =>
            new(id, null, id + ".CR3", null, camera, day?.ToDateTime(new TimeOnly(6, 0)), default, withCopy ? id + ".jpg" : null, data) { Group = group };

        private static LibraryPhoto OfLibrary(string name, DateOnly day, string? camera, bool isStanding, PhotoGroup? group = PhotoGroup.Animals) =>
            new(name + ".CR3", name + ".jpg", day.ToDateTime(new TimeOnly(6, 0)), camera, null, 8192, 5464, isStanding ? 8 : 1, null, null, null, null, null) { Group = group };

        private static PhotoLibrary LibraryOf(params LibraryPhoto[] photos) => new([new LibraryFolder("<library>/a", photos)]);

        private static CategoryGiven Given(string sample, CategoryAnswer category) => new(sample, category, default);

        private static Samples SamplesOf(params object[] lines) => lines.Aggregate(Samples.None, (samples, line) => samples.With(line));

        // A number of animals by a camera, each on another day
        private static object[] AnimalsBy(string? camera, int count, DateOnly from) =>
            Enumerable.Range(0, count).Select(number => (object)PhotoOn($"{camera} {number}", from.AddDays(number), camera, Lying)).ToArray();

        // Samples and days, and the library's further photos if it has some; the lying ones, then the standing ones
        private static string TextOf(CameraCount camera) => $"{TextOf(camera.Lying)} {TextOf(camera.Standing)}";

        private static string TextOf(SampleCount count) => $"{count.Samples}/{count.Days}{(count.More > 0 ? "+" + count.More : "")}";

        [Test]
        public void TheSamplesAreCountedByWhatTheyShowTheCameraAndHowThePictureIsHeld()
        {
            var counts = SampleCounts.Of(SamplesOf(
                PhotoOn("a", Day, "One", Lying),
                PhotoOn("b", Day, "One", Lying),
                PhotoOn("c", Day.AddDays(1), "One", Lying),
                PhotoOn("d", Day, "One", Standing),
                PhotoOn("e", Day.AddDays(2), "Two", Standing),
                PhotoOn("f", Day.AddDays(2), "Two", Lying, PhotoGroup.EverythingElse)), PhotoLibrary.None);

            counts.Cameras.Should().Equal("One", "Two");
            counts.HasOtherCameras.Should().BeFalse();
            counts.Groups.Select(group => group.Group).Should().Equal(PhotoGroup.Animals, PhotoGroup.People, PhotoGroup.EverythingElse);
            counts.Groups[0].Cameras.Select(TextOf).Should().Equal("3/2 1/1", "0/0 1/1");
            TextOf(counts.Groups[0].All).Should().Be("5/3");
            TextOf(counts.Groups[1].All).Should().Be("0/0");
            counts.Groups[2].Cameras.Select(TextOf).Should().Equal("0/0 0/0", "1/1 0/0");
            TextOf(counts.Groups[2].All).Should().Be("1/1");
            counts.All.Group.Should().BeNull();
            counts.All.Cameras.Select(TextOf).Should().Equal("3/2 1/1", "1/1 1/1");
            TextOf(counts.All.All).Should().Be("6/3");
        }

        [Test]
        public void TheLibrarysFurtherPhotosAreBesideThem()
        {
            var counts = SampleCounts.Of(SamplesOf(PhotoOn("a", Day, "One", Lying), PhotoOn("b", Day, null, Lying)), LibraryOf(
                OfLibrary("1", Day, "One", false), OfLibrary("2", Day, "One", false), OfLibrary("3", Day, "One", true), OfLibrary("4", Day, "One", false, PhotoGroup.People), OfLibrary("5", Day, null, true),
                OfLibrary("6", Day, "One", false, null)));

            counts.Groups[0].Cameras.Select(TextOf).Should().Equal("1/1+2 0/0+1", "1/1 0/0+1");
            counts.Groups[1].Cameras.Select(TextOf).Should().Equal("0/0+1 0/0", "0/0 0/0");
            counts.All.Cameras.Select(TextOf).Should().Equal("1/1+3 0/0+1", "1/1 0/0+1");
            (TextOf(counts.Groups[0].All), TextOf(counts.All.All)).Should().Be(("2/1+4", "2/1+5"));
        }

        [Test]
        public void TheOnesNotToLearnFromArentCountedWithTheOthers()
        {
            var counts = SampleCounts.Of(SamplesOf(PhotoOn("a", Day, "One", Lying), PhotoOn("b", Day.AddDays(1), "One", Lying), PhotoOn("c", Day.AddDays(1), "One", Lying, null), PhotoOn("d", Day.AddDays(1), "One", Lying, null),
                new CheckingPhoto("b", default)), PhotoLibrary.None);

            TextOf(counts.All.All).Should().Be("1/1");
            (counts.NotToLearnFrom, counts.WithoutGroup).Should().Be((2, 0));
        }

        [TestCase(9, 0, true, true)]
        [TestCase(9, 1, true, false)]
        [TestCase(10, 0, false, false)]
        public void FewAreMarked(int samples, int more, bool isFew, bool isFewWithMore)
        {
            var count = new SampleCount(samples, 1) { More = more };

            (count.IsFew, count.IsFewWithMore).Should().Be((isFew, isFewWithMore));
        }

        // As a click on a number shows its samples, and the + takes from its photos
        [Test]
        public void EachNumberIsOfTheSamplesAndPhotosItsChoiceFinds()
        {
            PhotoGroup? GroupOf(int number) => number % 4 == 3 ? null : (PhotoGroup)(number % 4);
            var samples = SamplesOf(Enumerable.Range(0, 120).Select(number => (object)(PhotoOn($"{number}", Day.AddDays(number % 7), number % 3 == 0 ? "One" : "Two", number % 5 < 2 ? Standing : Lying, GroupOf(number), number % 11 != 0) with { Name = number % 13 == 0 ? $"{number}.jpg" : $"{number}.CR3" }))
                .Concat([Given("1", CategoryAnswer.Skip), Given("2", CategoryAnswer.Skip)]).ToArray());
            var library = LibraryOf(Enumerable.Range(0, 90).Select(number => OfLibrary($"of the library {number}", Day, number % 3 == 0 ? "One" : "Two", number % 5 < 2, GroupOf(number))).ToArray());
            var groups = new SampleGroups(samples, library);
            var counts = SampleCounts.Of(samples, library);
            (int, int) Found(SampleChoice choice) => (choice.Of(samples, groups).Count, choice.MoreOf(groups).Count);

            foreach (var group in counts.Groups.Append(counts.All))
            {
                Found(new SampleChoice(group.Group, null, null)).Should().Be((group.All.Samples, group.All.More));
                foreach (var (camera, count) in counts.Cameras.Zip(group.Cameras))
                {
                    Found(new SampleChoice(group.Group, camera, LibraryStatistics.Landscape)).Should().Be((count.Lying.Samples, count.Lying.More));
                    Found(new SampleChoice(group.Group, camera, LibraryStatistics.Portrait)).Should().Be((count.Standing.Samples, count.Standing.More));
                }
            }
            counts.Groups.SelectMany(group => group.Cameras).Should().OnlyContain(camera => camera.Lying.Samples > 0 && camera.Standing.Samples > 0 && camera.Lying.More > 0 && camera.Standing.More > 0);
        }

        // The numbers of a camera with few samples would only make the table wider
        [Test]
        public void TheCamerasWithTheMostSamplesAreInTheOrderTheyWereUsedAndTheRestTogether()
        {
            // The camera with one sample first
            int[] firstYears = [2010, 2002, 2009, 2005, 2008, 2006, 2007];
            firstYears.Should().HaveCount(SampleCounts.MostCameras + 2);
            var lines = firstYears.SelectMany((year, index) => AnimalsBy($"Camera {index + 1}", index + 1, new DateOnly(year, 5, 17))).ToArray();
            // However many photos of it the library has
            var library = LibraryOf(Enumerable.Range(0, 20).Select(number => OfLibrary($"{number}", Day, "Camera 1", false)).ToArray());

            var counts = SampleCounts.Of(SamplesOf(lines), library);
            var withOneWithoutACamera = SampleCounts.Of(SamplesOf([.. lines, .. AnimalsBy(null, 1, Day)]), PhotoLibrary.None);

            counts.Cameras.Should().Equal("Camera 4", "Camera 6", "Camera 7", "Camera 5", "Camera 3");
            counts.HasOtherCameras.Should().BeTrue();
            counts.All.Cameras.Select(TextOf).Should().Equal("4/4 0/0", "6/6 0/0", "7/7 0/0", "5/5 0/0", "3/3 0/0", "3/3+20 0/0");
            counts.All.All.Samples.Should().Be(28);
            withOneWithoutACamera.All.Cameras.Select(TextOf).Should().Equal("4/4 0/0", "6/6 0/0", "7/7 0/0", "5/5 0/0", "3/3 0/0", "4/4 0/0");
        }

        // Else the first ones couldn't be taken
        [Test]
        public void TheLibrarysCamerasFillTheRestOfThePlaces()
        {
            var photos = Enumerable.Range(1, 6).SelectMany(camera => Enumerable.Range(0, camera).Select(number => OfLibrary($"{camera} {number}", new DateOnly(2010 - camera, 5, 17), $"Camera {camera}", false))).ToArray();

            var empty = SampleCounts.Of(Samples.None, LibraryOf(photos));
            var withOne = SampleCounts.Of(SamplesOf(PhotoOn("a", Day, "Camera 1", Lying)), LibraryOf(photos));

            empty.Cameras.Should().Equal("Camera 6", "Camera 5", "Camera 4", "Camera 3", "Camera 2");
            empty.HasOtherCameras.Should().BeFalse();
            empty.Groups[0].Cameras.Select(TextOf).Should().Equal("0/0+6 0/0", "0/0+5 0/0", "0/0+4 0/0", "0/0+3 0/0", "0/0+2 0/0");
            withOne.Cameras.Should().Equal("Camera 6", "Camera 5", "Camera 4", "Camera 3", "Camera 1");
        }

        // As of a scan
        [Test]
        public void SamplesWithoutACameraAreWithTheOthers()
        {
            var counts = SampleCounts.Of(SamplesOf(AnimalsBy(null, 2, Day)), PhotoLibrary.None);

            counts.Cameras.Should().BeEmpty();
            counts.HasOtherCameras.Should().BeTrue();
            counts.All.Cameras.Select(TextOf).Should().Equal("2/2 0/0");
        }

        [Test]
        public void ASampleWithoutADayOrAPictureSizeIsCountedToo()
        {
            var counts = SampleCounts.Of(SamplesOf(PhotoOn("no day", null, "One", Lying), PhotoOn("no data", Day, "One", null), PhotoOn("no size", Day, "One", Lying with { Width = null }),
                PhotoOn("standing", Day, "One", Standing)), PhotoLibrary.None);

            counts.Groups[0].Cameras.Select(TextOf).Should().Equal("1/0 1/1");
            TextOf(counts.Groups[0].All).Should().Be("4/1");
            counts.WithoutSize.Should().Be(2);
        }

        [Test]
        public void WhatTheCameraTrackedIsCountedOnItsOwn()
        {
            var counts = SampleCounts.Of(SamplesOf(
                PhotoOn("a", Day, "One", Lying with { Tracked = "Eye" }),
                PhotoOn("b", Day, "One", Lying with { Tracked = "Eye" }, PhotoGroup.People),
                PhotoOn("c", Day, "One", Lying with { Tracked = "Body" }),
                PhotoOn("d", Day, "One", null)), PhotoLibrary.None);

            counts.Tracked.Select(tracked => (tracked.Value, TextOf(tracked.Count))).Should().Equal(("Eye", "2/1"), ("Body", "1/1"), ("Not recorded", "1/1"));
        }

        [Test]
        public void OnlySamplesWithAGroupAndACopyAreCounted()
        {
            var counts = SampleCounts.Of(SamplesOf(
                PhotoOn("counted", Day, "One", Lying),
                PhotoOn("without a group", Day, "Two", Lying, null),
                PhotoOn("gone", Day, "Two", Lying, PhotoGroup.Animals, false),
                PhotoOn("skipped", Day, "Two", Lying, PhotoGroup.Animals, false), Given("skipped", CategoryAnswer.Skip),
                PhotoOn("taken out", Day, "Two", Lying), Given("taken out", CategoryAnswer.Bird), Given("taken out", CategoryAnswer.Skip)), PhotoLibrary.None);

            counts.Cameras.Should().Equal("One");
            TextOf(counts.All.All).Should().Be("1/1");
            (counts.WithoutGroup, counts.TakenOut, counts.WithoutSize, counts.WithoutRaw).Should().Be((1, 1, 0, 0));
        }

        // A picture that was cut or put together, or a scan
        [Test]
        public void SamplesOfAJpgAloneArentCounted()
        {
            var counts = SampleCounts.Of(SamplesOf(
                PhotoOn("raw", Day, "One", Lying),
                PhotoOn("jpg", Day, "Two", Lying) with { Name = "jpg.jpg" },
                PhotoOn("jpg without a size", Day, "Two", null, null) with { Name = "other.JPG" },
                PhotoOn("gone jpg", Day, "Two", Lying, PhotoGroup.Animals, false) with { Name = "gone.jpg" },
                PhotoOn("taken out jpg", Day, "Two", Lying) with { Name = "taken out.jpg" }, Given("taken out jpg", CategoryAnswer.Skip)), PhotoLibrary.None);

            counts.Cameras.Should().Equal("One");
            TextOf(counts.All.All).Should().Be("1/1");
            counts.Tracked.Should().ContainSingle();
            (counts.WithoutRaw, counts.WithoutSize, counts.WithoutGroup).Should().Be((2, 0, 0));
        }
    }
}
