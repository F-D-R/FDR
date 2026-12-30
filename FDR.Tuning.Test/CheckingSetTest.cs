using System;
using System.Linq;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class CheckingSetTest
    {
        private static readonly DateTime Morning = new(2024, 5, 17, 6, 0, 0);

        private static SamplePhoto Sample(string id, DateTime? taken) => new(id, null, id + ".CR3", "<library>/240517_a", "Canon EOS R5", taken, default, id + ".gz");

        private static Samples SamplesOf(params object[] lines) => lines.Aggregate(Samples.None, (samples, line) => samples.With(line));

        [Test]
        public void ItsPhotosAreTheChosenSamplesTheNewestFirstWithoutTheOnesTakenOut()
        {
            var samples = SamplesOf(Sample("a", Morning), Sample("b", Morning.AddDays(1)), Sample("not chosen", Morning), Sample("taken out", Morning),
                new CheckingPhoto("a", default), new CheckingPhoto("b", default), new CheckingPhoto("taken out", default), new CheckingPhoto("without its line", default), new CategoryGiven("taken out", CategoryAnswer.Skip, default));

            new CheckingSet(samples).Photos.Select(photo => photo.Id).Should().Equal("b", "a");
        }

        [Test]
        public void NothingIsLearnedFromPhotosCloseToThem()
        {
            var late = new DateTime(2024, 5, 17, 23, 58, 0);
            var set = new CheckingSet(SamplesOf(Sample("a", Morning), Sample("b", late), new CheckingPhoto("a", default), new CheckingPhoto("b", default)));
            bool CanLearnAt(DateTime taken) => set.CanLearnFrom(DateOnly.FromDateTime(taken), taken);
            var day = DateOnly.FromDateTime(Morning);

            foreach (var minutes in new[] { -5, 5, 60 }) CanLearnAt(Morning.AddMinutes(minutes)).Should().BeTrue();
            foreach (var minutes in new[] { -4.9, 0, 4.9 }) CanLearnAt(Morning.AddMinutes(minutes)).Should().BeFalse();
            (CanLearnAt(late.AddMinutes(4)), CanLearnAt(late.AddMinutes(5))).Should().Be((false, true), "midnight changes nothing");
            (set.CanLearnFrom(day, null), set.CanLearnFrom(day.AddDays(2), null), set.CanLearnFrom(null, null)).Should().Be((false, true, true), "without its time it may be close to any of its day");
        }

        [Test]
        public void OneTakenOutOrWithFeedbackOrChosenAlreadyCantBeChosen()
        {
            var samples = SamplesOf(Sample("a", Morning), new CategoryGiven("out", CategoryAnswer.Skip, default), new CheckingPhoto("chosen", default),
                new PhotoFeedback("seen", null, null, true, null, new FoundByModel(1, new FoundHead(1, 2, 3, 4, true), [], true), default));

            new[] { "a", "new", "out", "chosen", "seen" }.Select(id => CheckingSet.CanTake(samples, id)).Should().Equal(true, true, false, false, false);
        }
    }
}
