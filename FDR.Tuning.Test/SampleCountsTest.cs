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

        private static SamplePhoto PhotoOn(string id, DateOnly? day, string? camera = "One", PhotoData? data = null, bool withCopy = true, SampleCategory? before = null) =>
            new(id, before, id + ".CR3", null, camera, day?.ToDateTime(new TimeOnly(6, 0)), default, withCopy ? id + ".jpg" : null, data);

        private static CategoryGiven Given(string sample, CategoryAnswer category) => new(sample, category, default);

        private static Samples SamplesOf(params object[] lines) => lines.Aggregate(Samples.None, (samples, line) => samples.With(line));

        // A number of birds by a camera, each on another day
        private static object[] BirdsBy(string? camera, int count, DateOnly from) =>
            Enumerable.Range(0, count).SelectMany(number => new object[] { PhotoOn($"{camera} {number}", from.AddDays(number), camera, Lying), Given($"{camera} {number}", CategoryAnswer.Bird) }).ToArray();

        // Samples and days, the lying ones, then the standing ones
        private static string TextOf(CameraCount camera) => $"{TextOf(camera.Lying)} {TextOf(camera.Standing)}";

        private static string TextOf(SampleCount count) => $"{count.Samples}/{count.Days}";

        [Test]
        public void TheSamplesAreCountedByWhatTheyShowTheCameraAndHowThePictureIsHeld()
        {
            var counts = SampleCounts.Of(SamplesOf(
                PhotoOn("a", Day, "One", Lying), Given("a", CategoryAnswer.Bird),
                PhotoOn("b", Day, "One", Lying), Given("b", CategoryAnswer.Bird),
                PhotoOn("c", Day.AddDays(1), "One", Lying), Given("c", CategoryAnswer.Bird),
                PhotoOn("d", Day, "One", Standing), Given("d", CategoryAnswer.Bird),
                PhotoOn("e", Day.AddDays(2), "Two", Standing), Given("e", CategoryAnswer.Bird),
                PhotoOn("f", Day.AddDays(2), "Two", Lying), Given("f", CategoryAnswer.Landscape)));

            counts.Cameras.Should().Equal("One", "Two");
            counts.HasOtherCameras.Should().BeFalse();
            counts.Categories.Select(category => category.Category).Should().Equal(Enum.GetValues<CategoryAnswer>().Where(category => category != CategoryAnswer.Skip).Cast<CategoryAnswer?>());
            var birds = counts.Categories.Single(category => category.Category == CategoryAnswer.Bird);
            birds.Cameras.Select(TextOf).Should().Equal("3/2 1/1", "0/0 1/1");
            TextOf(birds.All).Should().Be("5/3");
            var landscapes = counts.Categories.Single(category => category.Category == CategoryAnswer.Landscape);
            landscapes.Cameras.Select(TextOf).Should().Equal("0/0 0/0", "1/1 0/0");
            TextOf(landscapes.All).Should().Be("1/1");
            TextOf(counts.Categories.Single(category => category.Category == CategoryAnswer.People).All).Should().Be("0/0");
            counts.All.Category.Should().BeNull();
            counts.All.Cameras.Select(TextOf).Should().Equal("3/2 1/1", "1/1 1/1");
            TextOf(counts.All.All).Should().Be("6/3");
        }

        // As a click on a number shows its samples
        [Test]
        public void EachNumberIsOfTheSamplesItsChoicesFind()
        {
            var photos = Enumerable.Range(0, 60).Select(number => PhotoOn($"{number}", Day.AddDays(number % 7), number % 3 == 0 ? "One" : "Two", number % 5 < 2 ? Standing : Lying, number % 11 != 0) with { Name = number % 13 == 0 ? $"{number}.jpg" : $"{number}.CR3" });
            var samples = SamplesOf(photos.SelectMany((photo, number) => new object[] { photo, Given(photo.Id, (CategoryAnswer)(number % 10)) }).ToArray());
            var counts = SampleCounts.Of(samples);
            int Found(CategoryAnswer? answer, string? camera = null, string? orientation = null) =>
                samples.Photos.Values.Count(new CategoryChoices(PhotoSource.Checked, null, null, camera, orientation, null, null, default, default, answer).FitOf(samples));

            foreach (var category in counts.Categories.Append(counts.All))
            {
                Found(category.Category).Should().Be(category.All.Samples);
                foreach (var (camera, count) in counts.Cameras.Zip(category.Cameras))
                {
                    Found(category.Category, camera, LibraryStatistics.Landscape).Should().Be(count.Lying.Samples);
                    Found(category.Category, camera, LibraryStatistics.Portrait).Should().Be(count.Standing.Samples);
                }
            }
            counts.All.Cameras.Should().OnlyContain(camera => camera.Lying.Samples > 0 && camera.Standing.Samples > 0);
        }

        // The numbers of a camera with few samples would only make the table wider
        [Test]
        public void TheCamerasWithTheMostSamplesAreInTheOrderTheyWereUsedAndTheRestTogether()
        {
            // The camera with one sample first
            int[] firstYears = [2010, 2002, 2009, 2005, 2008, 2006, 2007];
            firstYears.Should().HaveCount(SampleCounts.MostCameras + 2);
            var lines = firstYears.SelectMany((year, index) => BirdsBy($"Camera {index + 1}", index + 1, new DateOnly(year, 5, 17))).ToArray();

            var counts = SampleCounts.Of(SamplesOf(lines));
            var withOneWithoutACamera = SampleCounts.Of(SamplesOf([.. lines, .. BirdsBy(null, 1, Day)]));

            counts.Cameras.Should().Equal("Camera 4", "Camera 6", "Camera 7", "Camera 5", "Camera 3");
            counts.HasOtherCameras.Should().BeTrue();
            counts.All.Cameras.Select(TextOf).Should().Equal("4/4 0/0", "6/6 0/0", "7/7 0/0", "5/5 0/0", "3/3 0/0", "3/3 0/0");
            counts.All.All.Samples.Should().Be(28);
            withOneWithoutACamera.All.Cameras.Select(TextOf).Should().Equal("4/4 0/0", "6/6 0/0", "7/7 0/0", "5/5 0/0", "3/3 0/0", "4/4 0/0");
        }

        // As of a scan
        [Test]
        public void SamplesWithoutACameraAreWithTheOthers()
        {
            var counts = SampleCounts.Of(SamplesOf(BirdsBy(null, 2, Day)));

            counts.Cameras.Should().BeEmpty();
            counts.HasOtherCameras.Should().BeTrue();
            counts.All.Cameras.Select(TextOf).Should().Equal("2/2 0/0");
        }

        [Test]
        public void ASampleWithoutADayOrAPictureSizeIsCountedToo()
        {
            var counts = SampleCounts.Of(SamplesOf(
                PhotoOn("no day", null, "One", Lying), Given("no day", CategoryAnswer.Bird),
                PhotoOn("no data", Day, "One", null), Given("no data", CategoryAnswer.Bird),
                PhotoOn("no size", Day, "One", Lying with { Width = null }), Given("no size", CategoryAnswer.Bird)));

            counts.Categories[0].Cameras.Select(TextOf).Should().Equal("1/0 0/0");
            TextOf(counts.Categories[0].All).Should().Be("3/1");
            counts.WithoutSize.Should().Be(2);
        }

        [Test]
        public void WhatTheCameraTrackedIsCountedOnItsOwn()
        {
            var counts = SampleCounts.Of(SamplesOf(
                PhotoOn("a", Day, "One", Lying with { Tracked = "Eye" }), Given("a", CategoryAnswer.Bird),
                PhotoOn("b", Day, "One", Lying with { Tracked = "Eye" }), Given("b", CategoryAnswer.Mammal),
                PhotoOn("c", Day, "One", Lying with { Tracked = "Body" }), Given("c", CategoryAnswer.Bird),
                PhotoOn("d", Day, "One", null), Given("d", CategoryAnswer.Bird)));

            counts.Tracked.Select(tracked => (tracked.Value, TextOf(tracked.Count))).Should().Equal(("Eye", "2/1"), ("Body", "1/1"), ("Not recorded", "1/1"));
        }

        [Test]
        public void OnlySamplesWithACategoryAndACopyAreCounted()
        {
            var counts = SampleCounts.Of(SamplesOf(
                PhotoOn("counted", Day, "One", Lying), Given("counted", CategoryAnswer.Bird),
                PhotoOn("not checked", Day, "Two", Lying, true, SampleCategory.Animal),
                PhotoOn("gone", Day, "Two", Lying, false, SampleCategory.Animal),
                PhotoOn("skipped", Day, "Two", Lying, false), Given("skipped", CategoryAnswer.Skip),
                PhotoOn("without a copy", Day, "Two", Lying, false), Given("without a copy", CategoryAnswer.Bird),
                PhotoOn("taken out", Day, "Two", Lying), Given("taken out", CategoryAnswer.Bird), Given("taken out", CategoryAnswer.Skip)));

            counts.Cameras.Should().Equal("One");
            TextOf(counts.All.All).Should().Be("1/1");
            (counts.NotChecked, counts.Skipped, counts.SkippedWithCopy, counts.WithoutSize).Should().Be((1, 2, 1, 0));
        }

        // A picture that was cut or put together, or a scan
        [Test]
        public void SamplesOfAJpgAloneArentCounted()
        {
            var counts = SampleCounts.Of(SamplesOf(
                PhotoOn("raw", Day, "One", Lying), Given("raw", CategoryAnswer.Bird),
                PhotoOn("jpg", Day, "Two", Lying) with { Name = "jpg.jpg" }, Given("jpg", CategoryAnswer.Bird),
                PhotoOn("jpg without a size", Day, "Two", null) with { Name = "other.JPG" }, Given("jpg without a size", CategoryAnswer.People),
                PhotoOn("skipped jpg", Day, "Two", Lying) with { Name = "skipped.jpg" }, Given("skipped jpg", CategoryAnswer.Skip)));

            counts.Cameras.Should().Equal("One");
            TextOf(counts.All.All).Should().Be("1/1");
            counts.Tracked.Should().ContainSingle();
            (counts.WithoutRaw, counts.WithoutSize).Should().Be((2, 0));
        }
    }
}
