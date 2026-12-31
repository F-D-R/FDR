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
        private static SamplePhoto Sample(string id, int? iso = null) => new(id, null, id + ".CR3", null, "a camera", null, default, id + ".gz", new PhotoData(6000, 4000, 1, "a lens", iso, null, null, null, null));

        private static object[] Judged(string sample, SharpnessAnswer word, int? iso = null) => [Sample(sample, iso), new EarlierEye(sample, 1000, 800), new EyeSharpness(sample, 1000, 800, word, default)];

        private static Samples SamplesOf(params object[] lines) => lines.Aggregate(Samples.None, (samples, line) => samples.With(line));

        private static MeasuredEye Measured(string sample, double? steepness = 0.2816, double detail = 0) => new(sample, 1000, 800, Measuring.Version, new SharpnessMeasure(1000, 800, steepness, 50), new LightMeasure(1, 2, 0, 0), detail);

        private static KeptFindings Found(string sample, double? size, int headX = 1000, int headY = 800) =>
            new(sample, 1, Measuring.Version, new FoundByModel(1, new FoundHead(headX, headY, 300, 5, true), [], false), null, []) { AnimalSize = size };

        private static SharpnessResults ResultsOf(Samples samples, IEnumerable<MeasuredEye> measured, params KeptFindings[] found) =>
            new(samples, measured.ToDictionary(eye => (eye.Sample, eye.X, eye.Y)), new Dictionary<(string, EyeLine), MarkedEye>(), found.ToDictionary(one => one.Sample));

        [Test]
        public void TheWordIsBesideWhatWasMeasuredAtTheEye()
        {
            var eye = ResultsOf(SamplesOf(Judged("a", SharpnessAnswer.VerySharp)), [Measured("a")]).Eyes.Should().ContainSingle().Subject;

            eye.Should().BeEquivalentTo(new { Sample = "a", X = 1000, Y = 800, Word = SharpnessAnswer.VerySharp, Sharpness = 281.6, Name = "a.CR3", Camera = "a camera", Lens = "a lens" });
            eye.Factors.Should().BeEmpty("nothing else is known");
        }

        [Test]
        public void TheOnesThatCantBeCountedAreTold()
        {
            var results = ResultsOf(SamplesOf([.. Judged("a", SharpnessAnswer.Soft), .. Judged("b", SharpnessAnswer.CantJudge), .. Judged("c", SharpnessAnswer.Trash), .. Judged("d", SharpnessAnswer.Sharp), .. Judged("e", SharpnessAnswer.Sharp), Sample("f"), new EarlierEye("f", 1, 2), .. Judged("g", SharpnessAnswer.CantJudge)]),
                [Measured("a"), Measured("b"), Measured("c", null), Measured("d") with { X = 1001 }]);

            results.Eyes.Select(eye => eye.Sample).Should().Equal("a");
            (results.CantJudge, results.TooFewEdges, results.NotMeasured, results.NotJudged).Should().Be((2, 1, 2, 1));
        }

        // Of the ISO a higher one makes it less sharp
        [TestCase(1000, 70, 0, 0)]
        [TestCase(4000, 280, -2, 2)]
        [TestCase(500, 35, 1, -1)]
        public void TheIsoAndTheDetailCountByTheirDoublings(int iso, double detail, double isoCounts, double detailCounts)
        {
            var factors = ResultsOf(SamplesOf(Judged("a", SharpnessAnswer.Soft, iso)), [Measured("a", 0.3, detail)]).Eyes.Single().Factors;

            factors.Should().BeEquivalentTo(new Dictionary<SharpnessFactor, FactorValue>() { [SharpnessFactor.Iso] = new(iso, isoCounts), [SharpnessFactor.Detail] = new(detail, detailCounts) });
        }

        [Test]
        public void TheSizeCountsAsInRate()
        {
            foreach (var (size, counts) in new[] { (700.0, 0.0), (1400, 1), (350, -1), (5000, 1) })
                ResultsOf(SamplesOf(Judged("a", SharpnessAnswer.Soft)), [Measured("a")], Found("a", size)).Eyes.Single().Factors.Should().BeEquivalentTo(new Dictionary<SharpnessFactor, FactorValue>() { [SharpnessFactor.Size] = new(size, counts) });
        }

        // 36 pixels across and 48 down are 60 of its length
        [TestCase(36, 48, 4000, 60, 0)]
        [TestCase(-72, 96, 4000, 120, 1)]
        [TestCase(0, 30, 5464, 30, -1)]
        [TestCase(72, 96, 10928, 60, 0)]
        [TestCase(36, 48, null, 60, 0)]
        public void TheSizeOfTheEyeCountsByItsLength(double across, double down, int? height, double size, double counts)
        {
            var photo = Sample("a") with { Data = new PhotoData(6000, height, 1, null, null, null, null, null, null) };
            var samples = SamplesOf([.. Judged("a", SharpnessAnswer.Soft), photo, new EyeSize("a", 1000, 800, new EyeLine(1000, 780, 1000 + across, 780 + down), default)]);

            ResultsOf(samples, [Measured("a")]).Eyes.Single().Factors.Should().BeEquivalentTo(new Dictionary<SharpnessFactor, FactorValue>() { [SharpnessFactor.EyeSize] = new(size, counts) }, "it's in the pixels the sharpness is measured in");
        }

        [Test]
        public void ASizeOfTheEyeThatCantBeToldIsntThere()
        {
            foreach (var line in new[] { null, new EyeLine(1000, 800, 1000, 800) })
                ResultsOf(SamplesOf([.. Judged("a", SharpnessAnswer.Soft), new EyeSize("a", 1000, 800, line, default)]), [Measured("a")]).Eyes.Single().Factors.Should().BeEmpty();
        }

        [Test]
        public void WhatsMeasuredOnTheMarkedEyeIsBesideTheSquares()
        {
            EyeLine line = new(980, 800, 1020, 800), another = new(980, 800, 1021, 800);
            object[] MarkedBy(string sample, EyeLine? longest) => [.. Judged(sample, SharpnessAnswer.Soft), new EyeSize(sample, 1000, 800, longest, default)];
            MarkedEye At(string sample, EyeLine ofLine, double? steepness, int edges) => new(sample, ofLine, MarkedEye.Version, new SharpnessMeasure(1, 2, steepness, edges));
            var samples = SamplesOf([.. MarkedBy("a", line), .. MarkedBy("b", line), .. MarkedBy("c", another), .. MarkedBy("d", null), .. Judged("e", SharpnessAnswer.Soft)]);
            MarkedEye[] marked = [At("a", line, 0.23456, 40), At("b", line, null, 11), At("c", line, 0.3, 40), At("d", line, 0.3, 40), At("e", line, 0.3, 40)];

            var results = new SharpnessResults(samples, "abcde".Select(sample => Measured(sample.ToString())).ToDictionary(eye => (eye.Sample, eye.X, eye.Y)), marked.ToDictionary(eye => (eye.Sample, eye.Line)), new Dictionary<string, KeptFindings>());

            results.Eyes.Select(eye => eye.OnTheEye).Should().Equal(new SharpnessOnTheEye(234.6, 40), new SharpnessOnTheEye(null, 11), null, null, null);
            results.Eyes.Should().OnlyContain(eye => eye.Sharpness == 281.6);
        }

        [Test]
        public void TheWordsOfTheRoundsAreToldAndHowWellTheyAgree()
        {
            object[] JudgedBy(string sample, params SharpnessAnswer[] words) =>
                [Sample(sample, null), new EarlierEye(sample, 1000, 800), .. words.Select((word, before) => new EyeSharpness(sample, 1000, 800, word, default) { Round = before + 1 })];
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
            ResultsOf(SamplesOf(Judged("a", SharpnessAnswer.Soft)), [Measured("a")], Found("a", 700, headX, headY)).Eyes.Single().Factors.ContainsKey(SharpnessFactor.Size).Should().Be(isKnown);
        }

        [Test]
        public void ASizeThatIsntKnownIsntThere()
        {
            foreach (var found in new[] { Found("a", null), Found("a", 0), Found("a", 700) with { Found = null }, Found("b", 700) })
                ResultsOf(SamplesOf(Judged("a", SharpnessAnswer.Soft)), [Measured("a")], found).Eyes.Single().Factors.Should().BeEmpty();
        }
    }
}
