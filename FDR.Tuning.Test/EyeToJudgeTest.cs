using System;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using AwesomeAssertions;
using FDR.Tools.Library;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class EyeToJudgeTest
    {
        private static SamplePhoto Sample(string id) => new(id, null, id + ".CR3", null, null, null, default, id + ".gz");

        private static CheckingAnswers Clicked(string sample, int x, int y) => new(sample, new PartPlace(PartSeen.Visible, 1, 2), new PartPlace(PartSeen.Visible, x, y), null, null, null, default);

        private static EyeSharpness Judged(string sample, int x, int y, SharpnessAnswer sharpness) => new(sample, x, y, sharpness, default);

        private static Samples SamplesOf(params object[] lines) => lines.Aggregate(Samples.None, (samples, line) => samples.With(line));

        private static (string, int, int, SharpnessAnswer?)[] EyesOf(params object[] lines) => EyeToJudge.AllOf(SamplesOf(lines)).Select(eye => (eye.Photo.Id, eye.X, eye.Y, eye.Sharpness)).ToArray();

        [Test]
        public void TheyreTheOnesClickedAndTheOnesJudgedBeforeTheTool()
        {
            EyesOf(Sample("c"), Sample("a"), Sample("b"), Sample("without an eye"), new EarlierEye("c", 5, 6), Clicked("a", 3, 4), Clicked("b", 7, 8)).Should().Equal(("a", 3, 4, null), ("b", 7, 8, null), ("c", 5, 6, null));
        }

        [Test]
        public void TheOneClickedCountsOverTheOneOfBefore()
        {
            EyesOf(Sample("a"), Clicked("a", 3, 4), new EarlierEye("a", 5, 6)).Should().Equal(("a", 3, 4, null));
            EyesOf(Sample("a"), Clicked("a", 3, 4), new EarlierEye("a", 5, 6), new CheckingAnswers("a", null, null, null, null, null, default)).Should().Equal(("a", 5, 6, null));
        }

        [Test]
        public void OfTwoClickedItsTheFirst()
        {
            EyesOf(Sample("a"), Clicked("a", 3, 4) with { OtherEye = new PartPlace(PartSeen.Visible, 5, 6) }).Should().Equal(("a", 3, 4, null));
        }

        [Test]
        public void AnEyeThatCantBeSeenOrShownIsntThere()
        {
            EyesOf(Sample("not visible"), Sample("taken out"), Sample("no copy") with { Copy = null }, Sample("a JPG") with { Name = "1.jpg" },
                Clicked("not visible", 1, 2) with { Eye = new PartPlace(PartSeen.NotVisible) }, Clicked("taken out", 1, 2), new CategoryGiven("taken out", CategoryAnswer.Skip, default),
                Clicked("no copy", 1, 2), new EarlierEye("a JPG", 1, 2), new EarlierEye("without its line", 1, 2)).Should().BeEmpty();
        }

        [Test]
        public void TheLastWordOnItCounts()
        {
            EyesOf(Sample("a"), Clicked("a", 3, 4), Judged("a", 3, 4, SharpnessAnswer.Trash), Judged("a", 3, 4, SharpnessAnswer.CantJudge)).Should().Equal(("a", 3, 4, SharpnessAnswer.CantJudge));
        }

        [TestCase(3, 5)]
        [TestCase(5, 4)]
        public void AnEyeClickedElsewhereSinceIsToBeJudgedAgain(int x, int y)
        {
            EyesOf(Sample("a"), new EarlierEye("a", 3, 4), Judged("a", 3, 4, SharpnessAnswer.Sharp), Clicked("a", x, y)).Should().Equal(("a", x, y, null));
        }

        [Test]
        public void TheWordInTheMiddleOfTheRoundsCounts()
        {
            object[] lines = [Sample("a"), new EarlierEye("a", 3, 4), Judged("a", 3, 4, SharpnessAnswer.Soft), Judged("a", 3, 4, SharpnessAnswer.VerySharp) with { Round = 2 }, Judged("a", 3, 4, SharpnessAnswer.Sharp) with { Round = 3 }];

            var eye = EyeToJudge.AllOf(SamplesOf(lines)).Single();

            eye.Sharpness.Should().Be(SharpnessAnswer.Sharp);
            eye.Words.Select(word => word.Sharpness).Should().Equal(SharpnessAnswer.Soft, SharpnessAnswer.VerySharp, SharpnessAnswer.Sharp);
        }

        // The words of the eye clicked before don't tell anything about it
        [Test]
        public void OnlyTheWordsAboutThisEyeCount()
        {
            var eye = EyeToJudge.AllOf(SamplesOf(Sample("a"), new EarlierEye("a", 3, 4), Judged("a", 3, 4, SharpnessAnswer.Trash), Clicked("a", 5, 4), Judged("a", 5, 4, SharpnessAnswer.Sharp) with { Round = 2 })).Single();

            (eye.Words.Count, eye.Sharpness).Should().Be((1, SharpnessAnswer.Sharp));
        }

        [Test]
        public void ItsSizeIsTheOneMarkedLast()
        {
            var (first, last) = (new EyeSize("a", 3, 4, new EyeLine(1, 4, 5, 4), default), new EyeSize("a", 3, 4, new EyeLine(0, 4, 6, 4), default));
            EyeSize? SizeOf(params object[] lines) => EyeToJudge.AllOf(SamplesOf([Sample("a"), new EarlierEye("a", 3, 4), .. lines])).Single().Size;

            SizeOf().Should().BeNull("nothing is said about it");
            SizeOf(first, last).Should().Be(last);
            SizeOf(first, new EyeSize("a", 3, 4, null, default)).Should().Be(new EyeSize("a", 3, 4, null, default), "that it can't be told is an answer too");
            SizeOf(first, Clicked("a", 3, 5)).Should().BeNull("it's another eye");
            SizeOf(first, Clicked("a", 5, 4)).Should().BeNull("it's another eye");
        }

        [Test]
        public void OnlyALevelIsAJudgement()
        {
            foreach (var (sharpness, isJudged) in new (SharpnessAnswer?, bool)[] { (null, false), (SharpnessAnswer.CantJudge, false), (SharpnessAnswer.Trash, true), (SharpnessAnswer.VerySharp, true) })
                new EyeToJudge(Sample("a"), 3, 4, sharpness).IsJudged.Should().Be(isJudged);
        }

        // Else the page can't tell what it means
        [Test]
        public void EachWordHasItsMeaning()
        {
            Enum.GetValues<SharpnessAnswer>().Select(answer => answer.GetAttribute<DisplayAttribute>()?.Description).Should().NotContainNulls().And.OnlyHaveUniqueItems();
        }
    }
}
