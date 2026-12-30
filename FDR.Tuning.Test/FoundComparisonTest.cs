using System;
using System.Linq;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class FoundComparisonTest
    {
        // Its circle is 100 pixels large around the middle
        private static readonly FoundHead Head = new(1000, 800, 177, 5, true);
        private static readonly FoundHead NotClear = Head with { Score = 1, IsClear = false };

        private static readonly PartPlace NotVisible = new(PartSeen.NotVisible);

        private static PartPlace At(int x, int y) => new(PartSeen.Visible, x, y);

        private static FoundByModel Found(FoundHead head, bool othersSeen = false) => new(1, head, [new FoundEye(1040, 780, 3), new FoundEye(1300, 780, 2.5)], othersSeen);

        // A box is there where others are seen
        private static readonly FoundBox Reflection = new(1000, 1600, 300, 200);

        private static PhotoFindings Findings(FoundByModel? found) =>
            new(6000, 4000, [], found, found == null ? null : new FoundBox(1040, 780, 40, 40), found?.OthersSeen == true ? [Reflection] : [], []);

        private static CheckingAnswers Answers(PartPlace head, PartPlace eye, bool hasOthers = false) =>
            new("a41f", head, eye, head.Seen == PartSeen.Visible ? SharpnessAnswer.Sharp : null, hasOthers, null, default);

        private static FoundComparison Compare(CheckingAnswers answers, FoundByModel found, FoundCorrection? correction = null) => FoundComparison.Of(answers, Findings(found), correction)!;

        [TestCase(1000, 800, FoundResult.Right)]
        [TestCase(1070, 870, FoundResult.Right)]
        [TestCase(1072, 872, FoundResult.Wrong)]
        [TestCase(901, 800, FoundResult.Right)]
        [TestCase(899, 800, FoundResult.Wrong)]
        public void TheHeadIsRightIfTheUsersIsInTheCircle(int x, int y, FoundResult result)
        {
            Compare(Answers(At(x, y), NotVisible), Found(Head)).Head.Should().Be(result);
        }

        [Test]
        public void AHeadThatIsntClearIsntFound()
        {
            foreach (var place in new[] { At(1000, 800), At(3000, 800) })
            {
                var comparison = Compare(Answers(place, NotVisible), Found(NotClear));

                (comparison.Head, comparison.CanCorrectHead).Should().Be((FoundResult.NotFound, false));
            }
        }

        [Test]
        public void WithoutAHeadItsRightToFindNone()
        {
            CheckingAnswers[] without = [Answers(NotVisible, NotVisible), new("a41f", null, null, null, null, WithoutAnimalAnswer.Neither, default)];
            foreach (var answers in without)
            {
                (Compare(answers, Found(NotClear)).Head, Compare(answers, Found(Head)).Head).Should().Be((FoundResult.Right, FoundResult.Wrong));
                (Compare(answers, Found(Head)).CanCorrectHead, Compare(answers, Found(Head)).Eye).Should().Be((false, null));
            }
            (Compare(without[0], Found(Head)).Others, Compare(without[1], Found(Head)).Others).Should().Be((FoundResult.Right, null));
        }

        // Half of the square, 20 pixels, and 15% of the head's size, 26.55
        [TestCase(1040, 780, FoundResult.Right)]
        [TestCase(1086, 780, FoundResult.Right)]
        [TestCase(1087, 780, FoundResult.Wrong)]
        [TestCase(1040, 734, FoundResult.Right)]
        [TestCase(1040, 733, FoundResult.Wrong)]
        [TestCase(1300, 780, FoundResult.Wrong)]
        public void TheEyeIsRightIfItsEdgeCanBeInTheSquare(int x, int y, FoundResult result)
        {
            Compare(Answers(At(1000, 800), At(x, y)), Found(Head)).Eye.Should().Be(result);
        }

        // The model's first one is at 1040, 780, whichever of them was clicked first
        [Test]
        public void EitherEyeIsRightWhereBothAreMarked()
        {
            var (found, far, further) = (At(1050, 785), At(900, 780), At(1300, 780));
            FoundResult? EyeOf(PartPlace eye, PartPlace? other) => Compare(Answers(At(1000, 800), eye) with { OtherEye = other }, Found(Head)).Eye;

            (EyeOf(far, null), EyeOf(far, found), EyeOf(found, far), EyeOf(far, further)).Should().Be((FoundResult.Wrong, FoundResult.Right, FoundResult.Right, FoundResult.Wrong));
        }

        [Test]
        public void AnEyeThatCantBeSeenIsntCompared()
        {
            foreach (var eye in new[] { NotVisible, new PartPlace(PartSeen.NotSure) })
            {
                var comparison = Compare(Answers(At(1000, 800), eye), Found(Head));

                (comparison.Eye, comparison.CanCorrectEye).Should().Be((null, false));
            }
        }

        [Test]
        public void TheOtherAnimalsAreRightIfBothSayTheSame([Values] bool there, [Values] bool seen)
        {
            var comparison = Compare(Answers(At(1000, 800), NotVisible, there), Found(Head, seen));

            (comparison.Others, comparison.CanCorrectOthers).Should().Be((there == seen ? FoundResult.Right : FoundResult.Wrong, there && seen));
            comparison.OthersInDetail.Should().Equal(there == seen ? FoundResult.Right : there ? FoundResult.Missed : FoundResult.SeenWithoutNeed);
        }

        // Both say there are some, but the box is on a reflection, and the real one wasn't found
        [Test]
        public void TheBoxesCanBeToldWrong()
        {
            var correction = new FoundCorrection("a41f", Found(Head, true), null, null, default) { Others = FoundResult.Wrong, OtherBoxes = [Reflection] };
            FoundComparison Told(bool there, bool seen, FoundHead head, FoundCorrection correction) => Compare(Answers(At(1000, 800), At(1040, 780), there), Found(head, seen), correction);

            var told = Told(true, true, Head, correction);
            (told.Head, told.Eye, told.Others, told.CanCorrectOthers).Should().Be((FoundResult.Right, FoundResult.Right, FoundResult.Wrong, true));
            told.OthersInDetail.Should().Equal(FoundResult.Missed, FoundResult.SeenWithoutNeed);
            Told(true, true, Head, correction with { Others = FoundResult.Right }).Others.Should().Be(FoundResult.Right);
            Told(true, true, Head with { X = 1001 }, correction).Others.Should().Be(FoundResult.Wrong, "the boxes are the same");
            Told(true, true, Head, correction with { OtherBoxes = [Reflection with { X = 900 }] }).Others.Should().Be(FoundResult.Right, "that was about another box");
            Told(false, false, Head, correction).Others.Should().Be(FoundResult.Right, "the boxes are gone");
        }

        // There's no right head or eye, but several animals for certain
        [TestCase(true, FoundResult.Right, "")]
        [TestCase(false, FoundResult.Wrong, " | Other animals: wrong, the model saw none")]
        public void WhereItCantBeToldWhichAnimalCountsOnlyTheOthersAreCompared(bool seen, FoundResult others, string about)
        {
            var answers = new CheckingAnswers("a41f", null, null, null, null, null, default) { CantTellWhich = true };

            foreach (var head in new[] { Head, NotClear })
            {
                var comparison = Compare(answers, Found(head, seen), new FoundCorrection("a41f", Found(head), FoundResult.WrongAnimal, FoundResult.Wrong, default));

                (comparison.Head, comparison.Eye, comparison.Others).Should().Be((null, null, others));
                (comparison.CanCorrectHead, comparison.CanCorrectEye, comparison.CanCorrectOthers).Should().Be((false, false, seen));
                string.Join(" | ", comparison.About).Should().Be("Head and eye: not compared, as you can't tell which animal counts" + about);
            }
        }

        [Test]
        public void WithoutABoxTheresNothingToTell()
        {
            var comparison = FoundComparison.Of(Answers(At(1000, 800), NotVisible, true), Findings(Found(Head, true)) with { Others = [] }, null)!;

            (comparison.Others, comparison.CanCorrectOthers, string.Join(" | ", comparison.About)).Should().Be((FoundResult.Right, false, "Other animals: right"));
        }

        [Test]
        public void TheUsersOwnWordCounts()
        {
            var answers = Answers(At(1000, 800), At(1040, 780));
            FoundCorrection Correction(FoundResult? head, FoundResult? eye) => new("a41f", Found(Head), head, eye, default);

            var none = Compare(answers, Found(Head));
            (none.Head, none.Eye, none.CanCorrectHead, none.CanCorrectEye).Should().Be((FoundResult.Right, FoundResult.Right, true, true));
            var head = Compare(answers, Found(Head), Correction(FoundResult.Wrong, null));
            (head.Head, head.Eye).Should().Be((FoundResult.Wrong, FoundResult.Right));
            var eye = Compare(answers, Found(Head), Correction(null, FoundResult.Wrong));
            (eye.Head, eye.Eye).Should().Be((FoundResult.Right, FoundResult.Wrong));
            var animal = Compare(answers, Found(Head), Correction(FoundResult.WrongAnimal, FoundResult.Right));
            (animal.Head, animal.Eye, animal.CanCorrectHead, animal.CanCorrectEye).Should().Be((FoundResult.WrongAnimal, null, true, false));
        }

        // As after another version of the model learned more
        [Test]
        public void TheUsersWordIsOnlyOfThePlacesItWasSaidOf()
        {
            var answers = Answers(At(1000, 800), At(1040, 780));
            var correction = new FoundCorrection("a41f", Found(Head), FoundResult.WrongAnimal, null, default);

            Compare(answers, Found(Head with { Score = 6, Size = 200 }) with { ModelVersion = 2 }, correction).Head.Should().Be(FoundResult.WrongAnimal, "it's the same place");
            foreach (var found in new[] { Found(Head with { X = 1001 }), Found(Head with { Y = 801 }), Found(Head) with { Eyes = [new FoundEye(1041, 780, 3)] }, Found(Head) with { Eyes = [] } })
                Compare(answers, found, correction).Head.Should().Be(FoundResult.Right);
        }

        [Test]
        public void ACorrectionKeepsTheOneOfTheOtherPart()
        {
            FoundCorrection Correction(FoundResult? head, FoundResult? eye) => new("a41f", Found(Head), head, eye, default);
            (FoundResult?, FoundResult?) PartsOf(FoundCorrection correction) => (correction.Head, correction.Eye);
            var before = Correction(FoundResult.Wrong, FoundResult.Wrong);

            PartsOf(Correction(FoundResult.Right, null).After(before)).Should().Be((FoundResult.Right, FoundResult.Wrong));
            PartsOf(Correction(null, FoundResult.Right).After(before)).Should().Be((FoundResult.Wrong, FoundResult.Right));
            PartsOf(Correction(null, FoundResult.Right).After(null)).Should().Be((null, FoundResult.Right));
            PartsOf(Correction(null, FoundResult.Right).After(before with { Found = Found(Head with { X = 5 }) })).Should().Be((null, FoundResult.Right), "that was about another place");
        }

        [Test]
        public void ACorrectionKeepsTheOneOfTheBoxes()
        {
            var before = new FoundCorrection("a41f", Found(Head), FoundResult.Wrong, null, default) { Others = FoundResult.Wrong, OtherBoxes = [Reflection] };
            var head = new FoundCorrection("a41f", Found(Head with { X = 5 }), FoundResult.Right, null, default);
            FoundCorrection others = head with { Head = null, Found = Found(Head), Others = FoundResult.Right, OtherBoxes = [Reflection with { X = 7 }] };

            (head.After(before).Head, head.After(before).Others, head.After(before).OtherBoxes).Should().Be((FoundResult.Right, FoundResult.Wrong, before.OtherBoxes));
            (others.After(before).Head, others.After(before).Others, others.After(before).OtherBoxes).Should().Be((FoundResult.Wrong, FoundResult.Right, others.OtherBoxes));
            head.After(null).Others.Should().BeNull();
        }

        [Test]
        public void ThereIsNothingToCompareWhileSomethingIsMissing()
        {
            var answers = Answers(At(1000, 800), At(1040, 780));

            FoundComparison.Of(answers, Findings(null), null).Should().BeNull();
            FoundComparison.Of(answers with { HasOtherAnimals = null }, Findings(Found(Head)), null).Should().BeNull();
        }

        [Test]
        public void WhatCantBeCorrectedIsToldInWords()
        {
            string TextOf(CheckingAnswers answers, FoundByModel found) => string.Join(" | ", Compare(answers, found).About);

            TextOf(Answers(At(1000, 800), At(3000, 780)), Found(Head)).Should().Be("Other animals: right");
            TextOf(Answers(At(1000, 800), NotVisible, true), Found(NotClear)).Should().Be("Head: it isn't clear for the model | Other animals: wrong, the model saw none");
            TextOf(Answers(At(1000, 800), NotVisible, true), Found(Head, true)).Should().BeEmpty("each has its buttons");
            TextOf(Answers(NotVisible, NotVisible), Found(NotClear, true)).Should().Be("Head: right, there's no clear one for the model | Other animals: wrong, the model saw some");
            TextOf(new CheckingAnswers("a41f", null, null, null, null, WithoutAnimalAnswer.Person, default), Found(Head)).Should().Be("Head: wrong, there's a clear one for the model");
        }
    }
}
