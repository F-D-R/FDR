using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using FDR.Tools.Library;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class SharpnessResultsTest
    {
        private static SamplePhoto Sample(string id) => new(id, null, id + ".CR3", null, "a camera", null, default, id + ".gz", new PhotoData(6000, 4000, 1, "a lens", null, null, null, null, null));

        private static object[] Judged(string sample, SharpnessAnswer word) => [Sample(sample), new EarlierEye(sample, 1000, 800), new EyeSharpness(sample, 1000, 800, word, default)];

        private static Samples SamplesOf(params object[] lines) => lines.Aggregate(Samples.None, (samples, line) => samples.With(line));

        private static MeasuredEye Measured(string sample, double? steepness = 0.2816) => new(sample, 1000, 800, Measuring.Version, new SharpnessMeasure(1000, 800, steepness, 50), new LightMeasure(1, 2, 0, 0), 30);

        private static KeptFindings Found(string sample, double? size, int headX = 1000, int headY = 800) =>
            new(sample, 1, Measuring.Version, new FoundByModel(1, new FoundHead(headX, headY, 300, 5, true), [], false), null, []) { AnimalSize = size };

        private static SharpnessResults ResultsOf(Samples samples, IEnumerable<MeasuredEye> measured, params KeptFindings[] found) =>
            new(samples, measured.ToDictionary(eye => (eye.Sample, eye.X, eye.Y)), found.ToDictionary(one => one.Sample), new Dictionary<string, FoundEyeArea>());

        [Test]
        public void TheWordIsBesideWhatWasMeasuredAtTheEye()
        {
            var eye = ResultsOf(SamplesOf(Judged("a", SharpnessAnswer.VerySharp)), [Measured("a")]).Eyes.Should().ContainSingle().Subject;

            eye.Should().BeEquivalentTo(new { Sample = "a", X = 1000, Y = 800, Word = SharpnessAnswer.VerySharp, Sharpness = 281.6, Name = "a.CR3", Camera = "a camera", Lens = "a lens", Size = (FactorValue?)null, Found = (EyeFoundThere?)null });
        }

        [Test]
        public void TheOnesThatCantBeCountedAreTold()
        {
            var results = ResultsOf(SamplesOf([.. Judged("a", SharpnessAnswer.Soft), .. Judged("b", SharpnessAnswer.CantJudge), .. Judged("c", SharpnessAnswer.Trash), .. Judged("d", SharpnessAnswer.Sharp), .. Judged("e", SharpnessAnswer.Sharp), Sample("f"), new EarlierEye("f", 1, 2), .. Judged("g", SharpnessAnswer.CantJudge)]),
                [Measured("a"), Measured("b"), Measured("c", null), Measured("d") with { X = 1001 }]);

            results.Eyes.Select(eye => eye.Sample).Should().Equal("a");
            (results.CantJudge, results.TooFewEdges, results.NotMeasured, results.NotJudged).Should().Be((2, 1, 2, 1));
        }

        [Test]
        public void TheSizeCountsAsInRate()
        {
            foreach (var (size, counts) in new[] { (700.0, 0.0), (1400, 1), (350, -1), (5000, 1) })
                ResultsOf(SamplesOf(Judged("a", SharpnessAnswer.Soft)), [Measured("a")], Found("a", size)).Eyes.Single().Size.Should().Be(new FactorValue(size, counts));
        }

        private static FoundEyeArea AreaOf(string sample, EyeArea? area, params SharpnessMeasure[] around) => new(sample, 1, FoundEyeArea.Version, area, area == null ? null : around);

        private static EyeFoundThere? FoundThereOf(Samples samples, params FoundEyeArea[] areas) =>
            new SharpnessResults(samples, new[] { Measured("a") }.ToDictionary(eye => (eye.Sample, eye.X, eye.Y)), new Dictionary<string, KeptFindings>(), areas.ToDictionary(area => area.Sample)).Eyes.Single().Found;

        [Test]
        public void WhatsMeasuredInTheAreaTheModelFoundIsBesideTheSquares()
        {
            var samples = SamplesOf(Judged("a", SharpnessAnswer.Soft));
            var area = new EyeArea(993, 790, [".#", "##"], 3, false);

            var found = FoundThereOf(samples, AreaOf("a", area, new SharpnessMeasure(1, 2, null, 2), new SharpnessMeasure(1, 2, 0.23456, 40)))!;

            found.Around.Should().Equal(new SharpnessOnTheEye(null, 2), new SharpnessOnTheEye(234.6, 40));
            found.Should().BeEquivalentTo(new { area.Left, area.Top, area.Rows, IsAtTheEye = true, Radius = 3.9 });
            FoundThereOf(samples, AreaOf("b", area)).Should().BeNull("it hasn't been looked for yet");
            FoundThereOf(samples, AreaOf("a", null)).Should().BeEquivalentTo(new { Around = Array.Empty<SharpnessOnTheEye>(), Rows = Array.Empty<string>(), IsAtTheEye = false, Size = (FactorValue?)null }, "none was found");
        }

        // Of a circle as large, 85 pixels across change nothing. In a photo that's measured at half its size they're half as many.
        [TestCase(18, 19, 4000, 83.5, -0.026)]
        [TestCase(36, 38, 4000, 166.9, 0.973)]
        [TestCase(36, 38, 10928, 83.5, -0.026)]
        [TestCase(18, 19, null, 83.5, -0.026)]
        [TestCase(3, 3, 4000, 13.5, -2.654)]
        public void TheSizeOfTheAreaIsThatOfACircleAsLarge(int down, int across, int? height, double pixels, double counts)
        {
            var photo = Sample("a") with { Data = new PhotoData(6000, height, 1, null, null, null, null, null, null) };
            var area = new EyeArea(950, 750, Enumerable.Repeat(new string('#', across), down).ToArray(), 3, false);

            var size = FoundThereOf(SamplesOf([.. Judged("a", SharpnessAnswer.Soft), photo]), AreaOf("a", area))!.Size!;

            size.Value.Should().Be(pixels);
            size.Counts.Should().BeApproximately(counts, 0.001);
        }

        // The eye is at 1000, 800; its area may be 80 pixels away, as the user can click beside the eye
        [TestCase(998, 798, true)]
        [TestCase(1080, 800, true)]
        [TestCase(1081, 800, false)]
        [TestCase(916, 798, true)]
        [TestCase(915, 798, false)]
        [TestCase(1000, 880, true)]
        [TestCase(1000, 881, false)]
        [TestCase(1000, 716, true)]
        [TestCase(1000, 715, false)]
        [TestCase(1060, 860, false)]
        public void AnAreaElsewhereIsntTheEye(int left, int top, bool isAtTheEye) =>
            FoundThereOf(SamplesOf(Judged("a", SharpnessAnswer.Soft)), AreaOf("a", new EyeArea(left, top, ["#"], 3, false)))!.IsAtTheEye.Should().Be(isAtTheEye);

        [Test]
        public void OnlyTheCellsOfTheAreaCountForItsPlace()
        {
            var samples = SamplesOf(Judged("a", SharpnessAnswer.Soft));

            FoundThereOf(samples, AreaOf("a", new EyeArea(850, 790, ["#" + new string('.', 75) + "#"], 3, false)))!.IsAtTheEye.Should().BeFalse();
        }

        // The eye clicked is the one judged, also if the user marked the size of another one in the picture
        [Test]
        public void TheAreaIsComparedWithThePlaceClicked()
        {
            var samples = SamplesOf([.. Judged("a", SharpnessAnswer.Soft), new EyeSize("a", 1000, 800, new EyeLine(1100, 790, 1160, 810), default)]);

            FoundThereOf(samples, AreaOf("a", new EyeArea(1130, 798, ["#"], 3, false)))!.IsAtTheEye.Should().BeFalse();
            FoundThereOf(samples, AreaOf("a", new EyeArea(998, 798, ["#"], 3, false)))!.IsAtTheEye.Should().BeTrue();
        }

        [Test]
        public void TheWordsOfTheRoundsAreToldAndHowWellTheyAgree()
        {
            object[] JudgedBy(string sample, params SharpnessAnswer[] words) =>
                [Sample(sample), new EarlierEye(sample, 1000, 800), .. words.Select((word, before) => new EyeSharpness(sample, 1000, 800, word, default) { Round = before + 1 })];
            var samples = SamplesOf([.. JudgedBy("once", SharpnessAnswer.Soft), .. JudgedBy("the same", SharpnessAnswer.Soft, SharpnessAnswer.Soft), .. JudgedBy("not settled", SharpnessAnswer.Soft, SharpnessAnswer.VerySharp),
                .. JudgedBy("settled", SharpnessAnswer.Soft, SharpnessAnswer.Trash, SharpnessAnswer.Sharp), .. JudgedBy("not a level", SharpnessAnswer.CantJudge, SharpnessAnswer.CantJudge)]);

            var results = ResultsOf(samples, new[] { "once", "the same", "not settled", "settled" }.Select(sample => Measured(sample)));

            results.Eyes.Should().BeEquivalentTo(new object[]
            {
                new { Sample = "once", Word = SharpnessAnswer.Soft, Words = new[] { "Soft" } },
                new { Sample = "the same", Word = SharpnessAnswer.Soft, Words = new[] { "Soft", "Soft" } },
                new { Sample = "not settled", Word = SharpnessAnswer.VerySharp, Words = new[] { "Soft", "Very sharp" } },
                new { Sample = "settled", Word = SharpnessAnswer.Soft, Words = new[] { "Soft", "Trash", "Sharp" } }
            });
            (results.JudgedTwice, results.SameTwice, results.NotSettled, results.CantJudge).Should().Be((4, 2, 1, 1));
        }

        // The head is 300 pixels large
        [TestCase(1300, 800, true)]
        [TestCase(1301, 800, false)]
        [TestCase(700, 800, true)]
        [TestCase(699, 800, false)]
        [TestCase(1000, 1100, true)]
        [TestCase(1000, 1101, false)]
        [TestCase(1000, 499, false)]
        public void TheSizeOfAnotherAnimalDoesntCount(int headX, int headY, bool isKnown)
        {
            (ResultsOf(SamplesOf(Judged("a", SharpnessAnswer.Soft)), [Measured("a")], Found("a", 700, headX, headY)).Eyes.Single().Size != null).Should().Be(isKnown);
        }

        [Test]
        public void ASizeThatIsntKnownIsntThere()
        {
            foreach (var found in new[] { Found("a", null), Found("a", 0), Found("a", 700) with { Found = null }, Found("b", 700) })
                ResultsOf(SamplesOf(Judged("a", SharpnessAnswer.Soft)), [Measured("a")], found).Eyes.Single().Size.Should().BeNull();
        }
    }
}
