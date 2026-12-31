using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using FDR.Tools.Library.Test;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class SharpnessRoundsTest : TuningTestBase
    {
        private const SharpnessAnswer Trash = SharpnessAnswer.Trash, Soft = SharpnessAnswer.Soft, Sharp = SharpnessAnswer.Sharp, VerySharp = SharpnessAnswer.VerySharp, CantJudge = SharpnessAnswer.CantJudge;

        private static List<EyeSharpness> WordsOf(params SharpnessAnswer[] words) => words.Select((word, before) => new EyeSharpness("a", 3, 4, word, default) { Round = before + 1 }).ToList();

        [TestCase(null, false)]
        [TestCase(Soft, false, Soft)]
        [TestCase(Soft, true, Soft, Soft)]
        [TestCase(Sharp, false, Soft, Sharp)]
        [TestCase(Soft, false, Sharp, Soft)]
        [TestCase(Soft, true, Sharp, Soft, Trash)]
        [TestCase(Sharp, true, VerySharp, Trash, Sharp)]
        [TestCase(Trash, true, Trash, VerySharp, Trash)]
        [TestCase(Soft, true, Soft, Soft, VerySharp, Trash)]
        [TestCase(Sharp, false, VerySharp, Soft, Sharp, Trash)]
        [TestCase(Soft, false, VerySharp, Sharp, Soft, Trash)]
        [TestCase(Sharp, true, VerySharp, Soft, Sharp, Trash, VerySharp)]
        public void TheWordInTheMiddleCountsAndOfTwoTheLaterOne(SharpnessAnswer? word, bool isSettled, params SharpnessAnswer[] words)
        {
            var given = WordsOf(words);

            SharpnessRounds.WordOf(given).Should().Be(word);
            SharpnessRounds.WordOf(given.AsEnumerable().Reverse()).Should().Be(word, "it isn't by their order in the file");
            SharpnessRounds.IsSettled(given).Should().Be(isSettled);
        }

        [TestCase(CantJudge, false, CantJudge)]
        [TestCase(CantJudge, true, CantJudge, CantJudge)]
        [TestCase(Soft, false, CantJudge, Soft)]
        [TestCase(CantJudge, false, Soft, CantJudge)]
        [TestCase(CantJudge, true, CantJudge, Soft, CantJudge)]
        [TestCase(Soft, true, Soft, CantJudge, Soft)]
        [TestCase(Sharp, false, Soft, CantJudge, Sharp)]
        [TestCase(Sharp, false, CantJudge, Soft, CantJudge, Sharp)]
        [TestCase(CantJudge, false, Sharp, Soft, CantJudge, CantJudge)]
        public void CantJudgeCountsIfItWasSaidMoreOftenThanALevel(SharpnessAnswer word, bool isSettled, params SharpnessAnswer[] words)
        {
            SharpnessRounds.WordOf(WordsOf(words)).Should().Be(word);
            SharpnessRounds.IsSettled(WordsOf(words)).Should().Be(isSettled);
        }

        // By the words of the rounds before, so an eye judged in this one stays in it
        [Test]
        public void EveryEyeIsAskedTwiceAndThenOnlyTheOnesThatDontAgree()
        {
            int[] RoundsOf(params SharpnessAnswer[] words) => Enumerable.Range(1, 5).Where(round => SharpnessRounds.IsAskedIn(round, WordsOf(words))).ToArray();

            RoundsOf(Soft, Soft).Should().Equal(1, 2);
            RoundsOf(Soft, Sharp, Soft).Should().Equal(1, 2, 3);
            RoundsOf(Soft, CantJudge, Sharp).Should().Equal(1, 2, 3, 4, 5);
        }

        [Test]
        public void AnEyeThatCameLaterIsAskedTwiceToo()
        {
            EyeSharpness In(int round) => new("a", 3, 4, Soft, default) { Round = round };

            SharpnessRounds.IsAskedIn(4, [In(3)]).Should().BeTrue();
            SharpnessRounds.IsAskedIn(5, [In(3), In(4)]).Should().BeFalse();
        }

        [Test]
        public void EachRoundHasAnOrderOfItsOwn()
        {
            var samples = Enumerable.Range(10, 50).Select(number => number.ToString("x16")).ToList();
            List<string> OrderIn(int round) => samples.OrderBy(sample => SharpnessRounds.PlaceIn(round, sample), StringComparer.Ordinal).ToList();

            OrderIn(1).Should().Equal(samples);
            OrderIn(2).Should().NotEqual(samples).And.Equal(OrderIn(2)).And.BeEquivalentTo(samples);
            OrderIn(3).Should().NotEqual(OrderIn(2)).And.NotEqual(samples);
        }

        [Test]
        public void TheRoundsAreReadAgain()
        {
            var store = new SampleStore(NewFolder("work"));
            store.Load().SharpnessRound.Should().Be(1);
            store.Add(new EyeSharpness("a41f", 10, 20, Soft, default));
            store.Add(new SharpnessRound(2, default));
            store.Add(new EyeSharpness("a41f", 10, 20, Trash, default) { Round = 2 });
            store.Add(new EyeSharpness("a41f", 10, 20, Sharp, default) { Round = 2 });

            foreach (var read in new[] { store.Load(), new SampleStore(store.WorkFolderPath).Load() })
            {
                read.SharpnessRound.Should().Be(2);
                read.EyeSharpness["a41f"].Values.Select(word => (word.Round, word.Sharpness)).Should().Equal((1, Soft), (2, Sharp));
            }
        }

        [Test]
        public void AWordOfBeforeTheRoundsIsOfTheFirstOne()
        {
            var store = new SampleStore(NewFolder("work"));
            File.WriteAllText(store.FilePath, """{"type":"eye_sharpness","sample":"a41f","x":10,"y":20,"sharpness":"soft","given":"2026-12-30T01:02:03"}""" + "\n");

            store.Load().EyeSharpness["a41f"].Values.Should().Equal(new EyeSharpness("a41f", 10, 20, Soft, new DateTime(2026, 12, 30, 1, 2, 3)));
            store.Load().EyeSharpness["a41f"][1].Round.Should().Be(1);
        }
    }
}
