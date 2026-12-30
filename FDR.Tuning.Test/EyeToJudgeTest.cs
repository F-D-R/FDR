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

        // Else the page can't tell what it means
        [Test]
        public void EachWordHasItsMeaning()
        {
            Enum.GetValues<SharpnessAnswer>().Select(answer => answer.GetAttribute<DisplayAttribute>()?.Description).Should().NotContainNulls().And.OnlyHaveUniqueItems();
        }
    }
}
