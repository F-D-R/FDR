using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class SampleTotalsTest
    {
        private static readonly DateOnly Day = new(2024, 5, 17);

        private static SamplePhoto PhotoOf(string id, string? camera, bool withCopy) => new(id, SampleCategory.Animal, id, null, camera, null, DateTime.MinValue, withCopy ? id + ".cr3.gz" : null);

        private static EarlierAnswer AnswerOn(string sample, int round, SharpnessAnswer answer, string? picture = null) => new(sample, Wizard.Sharpness, JToken.FromObject(answer), Day, round, 0.3, picture);

        private static Samples SamplesOf(params object[] lines) => lines.Aggregate(Samples.None, (samples, line) => samples.With(line));

        [Test]
        public void EverythingIsCounted()
        {
            var samples = SamplesOf(
                PhotoOf("a", "One", true), PhotoOf("b", "One", true), PhotoOf("c", "Another", true), PhotoOf("gone", null, false),
                AnswerOn("a", 2, SharpnessAnswer.Soft), AnswerOn("gone", 1, SharpnessAnswer.Trash, "eye.jpg"), AnswerOn("a", 1, SharpnessAnswer.Soft), AnswerOn("b", 1, SharpnessAnswer.CantJudge), AnswerOn("gone", 2, SharpnessAnswer.Sharp, "lost.jpg"),
                new EarlierAnswer("c", Wizard.Outline, new JArray(), Day, null, null, null),
                new LearnedShot("1", Day, "b", new CameraEye(1, 2, 3)), new LearnedShot("2", Day, "c", null), new LearnedShot("3", Day.AddDays(1), null, new CameraEye(1, 2, 3)));

            var totals = SampleTotals.Of(samples, new Dictionary<string, long>() { ["a.cr3.gz"] = 1000, ["b.cr3.gz"] = 500, ["another file"] = 7 }, ["eye.jpg"]);

            totals.Photos.Should().Be(new PhotoCount(4, 3));
            totals.CopiesLength.Should().Be(1500);
            totals.MissingFiles.Should().Be(2, "c's small copy and the picture lost.jpg aren't there");
            totals.Cameras.Should().Equal(("One", new PhotoCount(2, 2)), ("Another", new PhotoCount(1, 1)));
            totals.SharpnessRounds.Select(round => (round.Round, round.Answers, round.Photos)).Should().Equal((1, 3, new PhotoCount(3, 2)), (2, 2, new PhotoCount(2, 1)));
            totals.SharpnessRounds[0].Given.Should().BeEquivalentTo(new Dictionary<SharpnessAnswer, int>() { [SharpnessAnswer.Trash] = 1, [SharpnessAnswer.Soft] = 1, [SharpnessAnswer.CantJudge] = 1 });
            (totals.AllSharpness.Answers, totals.AllSharpness.Photos).Should().Be((5, new PhotoCount(3, 2)), "a photo asked about twice is one photo");
            totals.AllSharpness.Given[SharpnessAnswer.Soft].Should().Be(2);
            totals.Outlines.Should().Be(new PhotoCount(1, 1));
            totals.LearnedShots.Should().Be(new PhotoCount(3, 2));
            totals.WithCameraEye.Should().Be(2);
            totals.LearnedDays.Should().Be(2);
        }

        // The ones added in the tool are counted elsewhere (SampleCounts), but their copies are the store's too
        [Test]
        public void OnlyThePhotosTakenOverAreCounted()
        {
            var samples = SamplesOf(PhotoOf("a", "One", true), PhotoOf("new", "One", true) with { Category = null }, PhotoOf("skipped", "One", false) with { Category = null });

            var totals = SampleTotals.Of(samples, new Dictionary<string, long>() { ["a.cr3.gz"] = 1000, ["new.cr3.gz"] = 500 }, []);

            totals.Photos.Should().Be(new PhotoCount(1, 1));
            totals.Cameras.Should().Equal(("One", new PhotoCount(1, 1)));
            (totals.CopiesLength, totals.MissingFiles).Should().Be((1500, 0));
        }

        [Test]
        public void NoSamplesAreAllZero()
        {
            var totals = SampleTotals.Of(Samples.None, new Dictionary<string, long>(), []);

            totals.Photos.Should().Be(new PhotoCount(0, 0));
            totals.AllSharpness.Answers.Should().Be(0);
            totals.SharpnessRounds.Should().BeEmpty();
        }
    }
}
