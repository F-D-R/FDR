using System;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class CheckingAnswersTest
    {
        private static readonly PartPlace Place = new(PartSeen.Visible, 100, 200);
        private static readonly PartPlace NotVisible = new(PartSeen.NotVisible);
        private static readonly PartPlace NotSure = new(PartSeen.NotSure);

        private static CheckingAnswers Answers(PartPlace? head = null, PartPlace? eye = null, SharpnessAnswer? sharpness = null, bool? hasOthers = null, WithoutAnimalAnswer? withoutAnimal = null) =>
            new("a41f", head, eye, sharpness, hasOthers, withoutAnimal, default);

        // As the page asks them, one after the other
        [Test]
        public void EachStepIsWholeAndOnlyTheLastOneHasAll()
        {
            CheckingAnswers[] steps = [Answers(), Answers(Place), Answers(Place, Place), Answers(Place, Place, null, false)];

            foreach (var step in steps) (step.AreWhole, step.AreAllGiven, step.IsTakenBack).Should().Be((true, step == steps[^1], step == steps[0]));
        }

        [Test]
        public void WithoutAnEyeOnlyTheOtherAnimalsAreAsked()
        {
            foreach (var eye in new[] { NotVisible, NotSure })
            {
                (Answers(Place, eye).AreWhole, Answers(Place, eye).AreAllGiven).Should().Be((true, false));
                (Answers(Place, eye, null, true).AreWhole, Answers(Place, eye, null, true).AreAllGiven).Should().Be((true, true));
            }
        }

        // It isn't asked any more, and what was said is about the places clicked then
        [Test]
        public void AnEarlierAnswerOnTheSharpnessIsKeptAsLongAsThePlacesAreTheSame()
        {
            var before = Answers(Place, Place, SharpnessAnswer.Soft, false);
            var elsewhere = new PartPlace(PartSeen.Visible, 101, 200);

            foreach (var same in new[] { Answers(Place, Place), Answers(Place, Place, null, true), Answers(Place, Place) with { OtherEye = elsewhere } }) same.After(before).Sharpness.Should().Be(SharpnessAnswer.Soft);
            foreach (var other in new[] { Answers(), Answers(Place), Answers(Place, elsewhere), Answers(elsewhere, Place), Answers(Place, NotSure) }) other.After(before).Sharpness.Should().BeNull();
            Answers(Place, Place).After(null).Sharpness.Should().BeNull();
        }

        [Test]
        public void WithoutAHeadOnlyTheOtherAnimalsAreAsked()
        {
            (Answers(NotVisible, NotVisible).AreWhole, Answers(NotVisible, NotVisible).AreAllGiven).Should().Be((true, false));
            (Answers(NotVisible, NotVisible, null, true).AreWhole, Answers(NotVisible, NotVisible, null, true).AreAllGiven).Should().Be((true, true));
            foreach (var eye in new[] { Place, NotSure }) Answers(NotVisible, eye).AreWhole.Should().BeFalse();
        }

        [Test]
        public void WithoutAnAnimalThereIsNothingElseToSay([Values] WithoutAnimalAnswer withoutAnimal)
        {
            var answers = Answers(null, null, null, null, withoutAnimal);

            (answers.AreWhole, answers.AreAllGiven, answers.IsTakenBack).Should().Be((true, true, false));
            foreach (var more in new[] { answers with { Head = NotVisible }, answers with { HasOtherAnimals = false }, answers with { Eye = NotSure } }) more.AreWhole.Should().BeFalse();
        }

        // Where both are clearly visible, any time after the first one
        [Test]
        public void TheOtherEyeHasAPlaceAndOnlyComesWithTheFirstOne()
        {
            var other = new PartPlace(PartSeen.Visible, 300, 200);
            CheckingAnswers[] with = [Answers(Place, Place), Answers(Place, Place, null, false)];
            foreach (var answers in with)
            {
                var more = answers with { OtherEye = other };
                (more.AreWhole, more.AreAllGiven, more.IsTakenBack).Should().Be((true, answers.AreAllGiven, false));
                foreach (var place in new[] { NotVisible, NotSure, new PartPlace(PartSeen.Visible, 300) }) (answers with { OtherEye = place }).AreWhole.Should().BeFalse();
            }
            CheckingAnswers[] without = [Answers(), Answers(Place), Answers(Place, NotVisible), Answers(Place, NotSure), Answers(NotVisible, NotVisible), Answers(null, null, null, null, WithoutAnimalAnswer.Person), Answers() with { CantTellWhich = true }];
            foreach (var answers in without) (answers with { OtherEye = other }).AreWhole.Should().BeFalse();
        }

        // As in a flock where none stands out
        [Test]
        public void WhereItCantBeToldWhichAnimalCountsThereIsNothingElseToSay()
        {
            var answers = Answers() with { CantTellWhich = true };

            (answers.AreWhole, answers.AreAllGiven, answers.IsTakenBack, answers.AreOthersThere).Should().Be((true, true, false, true));
            foreach (var more in new[] { answers with { Head = Place }, answers with { Head = NotVisible, Eye = NotVisible }, answers with { HasOtherAnimals = true }, answers with { WithoutAnimal = WithoutAnimalAnswer.Neither } }) more.AreWhole.Should().BeFalse();
            (Answers().AreOthersThere, Answers(Place, Place, null, false).AreOthersThere, Answers(Place, Place, null, true).AreOthersThere).Should().Be((null, false, true));
            Answers(Place).After(answers).ChangedLater.Should().BeTrue();
        }

        [Test]
        public void NoAnswerIsWithoutTheOnesBeforeIt()
        {
            foreach (var answers in new[] { Answers(null, Place), Answers(Place, null, null, true), Answers(null, null, null, true) }) answers.AreWhole.Should().BeFalse();
        }

        [Test]
        public void APartHasItsPlaceIfItCanBeSeen()
        {
            Answers(NotSure, NotSure).AreWhole.Should().BeFalse("whether there's a head can be told");
            foreach (var place in new[] { new PartPlace(PartSeen.Visible), new PartPlace(PartSeen.Visible, 1), new PartPlace(PartSeen.Visible, null, 1), new PartPlace(PartSeen.NotVisible, 1, 1), new PartPlace(PartSeen.NotVisible, null, 1) })
            {
                place.IsWhole.Should().BeFalse();
                (Answers(place).AreWhole, Answers(Place, place).AreWhole).Should().Be((false, false));
            }
        }

        // Then the user had seen what the model found
        [Test]
        public void ItsKeptThatTheyWereChangedAfterAllWereGiven()
        {
            var all = Answers(Place, Place, null, false);
            var back = Answers(Place, Place);

            (Answers(Place).After(null).ChangedLater, back.After(Answers(Place)).ChangedLater).Should().Be((false, false));
            back.After(all).ChangedLater.Should().BeTrue();
            all.After(back.After(all)).ChangedLater.Should().BeTrue("it stays so");
            Answers().After(Answers(null, null, null, null, WithoutAnimalAnswer.Neither)).ChangedLater.Should().BeTrue();
        }
    }
}
