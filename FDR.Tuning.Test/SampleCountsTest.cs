using System;
using System.Linq;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class SampleCountsTest
    {
        // One kept for checking, and one for learning
        private static readonly DateOnly CheckingDay = Enumerable.Range(0, 100).Select(number => new DateOnly(2024, 5, 1).AddDays(number)).First(CheckingDays.IsOneInFour);
        private static readonly DateOnly LearningDay = Enumerable.Range(0, 100).Select(number => new DateOnly(2024, 5, 1).AddDays(number)).First(day => !CheckingDays.IsOneInFour(day));

        private static readonly PhotoData Portrait = new(8192, 5464, 8, null, null, null, null, null, "Eye");

        private static SamplePhoto PhotoOn(string id, DateOnly day, string? camera = "One", PhotoData? data = null, bool withCopy = true, SampleCategory? before = null) =>
            new(id, before, id, null, camera, day.ToDateTime(new TimeOnly(6, 0)), default, withCopy ? id + ".jpg" : null, data);

        private static CategoryGiven Given(string sample, CategoryAnswer category) => new(sample, category, default);

        private static Samples SamplesOf(params object[] lines) => lines.Aggregate(Samples.None, (samples, line) => samples.With(line));

        private static (string, int, int)[] ValuesOf(System.Collections.Generic.IReadOnlyList<SampleCount> counts) => counts.Select(count => (count.Value, count.ForLearning, count.ForChecking)).ToArray();

        // The same whatever the version: a day once for checking is never learned from
        [Test]
        public void TheDaysForCheckingStayTheSame()
        {
            Enumerable.Range(1, 31).Where(day => CheckingDays.IsOneInFour(new DateOnly(2024, 5, day))).Should().Equal(MayDaysForChecking);
        }

        private static readonly int[] MayDaysForChecking = [4, 9, 13, 14, 15, 16, 17, 18, 21, 24];

        [Test]
        public void AboutOneDayInFourIsForChecking()
        {
            var share = Enumerable.Range(0, 5000).Count(number => CheckingDays.IsOneInFour(new DateOnly(2010, 1, 1).AddDays(number))) / 5000.0;

            share.Should().BeInRange(0.23, 0.27);
        }

        [Test]
        public void TheDaysFromBeforeTheToolAreAlwaysForLearning()
        {
            var isForChecking = (Samples samples) => new CheckingDays(samples).IsForChecking(PhotoOn("new", CheckingDay));

            isForChecking(Samples.None).Should().BeTrue();
            isForChecking(SamplesOf(PhotoOn("another new one", CheckingDay))).Should().BeTrue();
            isForChecking(SamplesOf(PhotoOn("old", CheckingDay, null, null, true, SampleCategory.Animal))).Should().BeFalse();
            isForChecking(SamplesOf(new LearnedShot("shot", CheckingDay, null, null))).Should().BeFalse();
            isForChecking(SamplesOf(new LearnedShot("shot", LearningDay, null, null))).Should().BeTrue();
            new CheckingDays(Samples.None).IsForChecking(PhotoOn("new", LearningDay)).Should().BeFalse();
        }

        [Test]
        public void AScansDayIsItsFoldersAndWithoutOneItsForLearning()
        {
            var scan = new SamplePhoto("scan", null, "1.jpg", $"<library>/2024/{CheckingDay:yyMMdd}_a", null, null, default, "scan.jpg");

            scan.Day.Should().Be(CheckingDay);
            new CheckingDays(Samples.None).IsForChecking(scan).Should().BeTrue();
            new CheckingDays(Samples.None).IsForChecking(scan with { Folder = "<library>/scans" }).Should().BeFalse();
            new CheckingDays(Samples.None).IsForChecking(scan with { Folder = null }).Should().BeFalse();
        }

        [Test]
        public void TheSamplesAreCountedByEachPropertyOnItsOwn()
        {
            var counts = SampleCounts.Of(SamplesOf(
                PhotoOn("a", LearningDay, "One", Portrait), Given("a", CategoryAnswer.Bird),
                PhotoOn("b", CheckingDay, "One", Portrait with { Orientation = 1, Tracked = "Nothing" }), Given("b", CategoryAnswer.Bird),
                PhotoOn("c", CheckingDay, null, null), Given("c", CategoryAnswer.Landscape),
                PhotoOn("not checked", LearningDay, "Two", null, true, SampleCategory.Animal),
                PhotoOn("gone", LearningDay, "Two", null, false, SampleCategory.Animal),
                PhotoOn("skipped", LearningDay, "Two", null, false), Given("skipped", CategoryAnswer.Skip),
                PhotoOn("taken out", LearningDay, "Two"), Given("taken out", CategoryAnswer.Bird), Given("taken out", CategoryAnswer.Skip)));

            ValuesOf(counts.Categories).Should().Equal(("Bird", 1, 1), ("Mammal", 0, 0), ("Other animal", 0, 0), ("Landscape", 0, 1), ("People", 0, 0), ("Buildings", 0, 0), ("Vehicles", 0, 0), ("Plants", 0, 0), ("Something else", 0, 0));
            counts.Categories[0].All.Should().Be(2);
            counts.Properties.Select(property => property.Property).Should().Equal("Camera", "Orientation", "Picture size", "What the camera tracked");
            ValuesOf(counts.Properties[0].Counts).Should().Equal(("One", 1, 1), ("Not given", 0, 1));
            ValuesOf(counts.Properties[1].Counts).Should().Equal(("Landscape", 0, 1), ("Not given", 0, 1), ("Portrait", 1, 0));
            ValuesOf(counts.Properties[2].Counts).Should().Equal(("8192 × 5464", 1, 1), ("Not given", 0, 1));
            ValuesOf(counts.Properties[3].Counts).Should().Equal(("Eye", 1, 0), ("Not recorded", 0, 1), ("Nothing", 0, 1));
            (counts.NotChecked, counts.Skipped, counts.SkippedWithCopy).Should().Be((1, 2, 1));
        }
    }
}
