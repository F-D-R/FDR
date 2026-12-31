using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace FDR.Tools.Library.Test
{
    // The search of the whole picture for other heads: its squares, the heads in one by the scores given, each head once, and with the
    // tiny model the tests make another animal in the picture; when it's needed, and which head decides
    public class AnimalSearchTest : TempFolderTestBase
    {
        private const int Patches = 48;

        // 14 pixels a patch, in a photo of 2,000 pixels, of which 3%, 60 pixels, is a bit over 4 patches
        private static readonly Rectangle Square = new(0, 0, 672, 672);
        private const int Side = 2000;

        private static double[] Scores(double others, params (int Column, int Row, double Score)[] given)
        {
            var scores = Enumerable.Repeat(others, Patches * Patches).ToArray();
            foreach (var (column, row, score) in given) scores[row * Patches + column] = score;
            return scores;
        }

        private static readonly double[] AllAnimal = Scores(1);

        private static List<(int Column, int Row)> HeadsIn(double[] outlineScores, params (int Column, int Row, double Score)[] given) =>
            AnimalSearch.HeadsOf(Scores(-5, given), outlineScores, Square, Side, Side).Select(head => ((int)(head.X / 14), (int)(head.Y / 14))).ToList();

        // The squares

        // Three along the longer side and two along the shorter, as Python had them for a photo of 3:2; larger ones for a square photo,
        // which three of 40% and two wouldn't cover
        [TestCase(8192, 5464, 3277, new[] { 0, 2458, 4915 }, new[] { 0, 2187 })]
        [TestCase(5464, 8192, 3277, new[] { 0, 2187 }, new[] { 0, 2458, 4915 })]
        [TestCase(4000, 3000, 1650, new[] { 0, 1175, 2350 }, new[] { 0, 1350 })]
        [TestCase(1000, 1000, 550, new[] { 0, 450 }, new[] { 0, 225, 450 })]
        public void SixSquaresCoverThePhoto(int width, int height, int side, int[] lefts, int[] tops)
        {
            var squares = AnimalSearch.SquaresOf(width, height);

            squares.Should().BeEquivalentTo(lefts.SelectMany(left => tops.Select(top => new Rectangle(left, top, side, side))));
            foreach (var starts in new[] { lefts, tops })
                starts.Zip(starts.Skip(1)).Should().OnlyContain(pair => pair.Second < pair.First + side, "each overlaps the next");
            (lefts[^1] + side, tops[^1] + side).Should().Be((width, height));
        }

        // The heads in a square

        // Clear ones only, the best first
        [Test]
        public void TheClearHeadsOfASquareAreFound()
        {
            HeadsIn(AllAnimal, (10, 10, 2.5), (30, 10, 2.49), (10, 30, 4)).Should().Equal((10, 30), (10, 10));
        }

        // On an animal's patch or touching one, slanting too, as reeds can look like a head
        [TestCase(20, 20, true)]
        [TestCase(21, 21, true)]
        [TestCase(19, 20, true)]
        [TestCase(22, 20, false)]
        [TestCase(20, 18, false)]
        public void AHeadHasToBeOnAnAnimal(int column, int row, bool found)
        {
            HeadsIn(Scores(0.1, (20, 20, 0.11)), (column, row, 4)).Should().HaveCount(found ? 1 : 0);
        }

        // The outermost patches are left to the next square, and what's beyond the photo's edges isn't looked at
        [TestCase(0, 20, 2000, false)]
        [TestCase(1, 20, 2000, true)]
        [TestCase(47, 20, 2000, false)]
        [TestCase(46, 20, 2000, true)]
        [TestCase(20, 0, 2000, false)]
        [TestCase(20, 1, 2000, true)]
        [TestCase(20, 47, 2000, false)]
        [TestCase(20, 46, 2000, true)]
        [TestCase(20, 20, 280, false)]
        [TestCase(19, 19, 280, true)]
        [TestCase(20, 19, 280, false)]
        [TestCase(19, 20, 280, false)]
        public void AHeadHasToBeWithinTheSquareAndThePhoto(int column, int row, int photoSide, bool found)
        {
            AnimalSearch.HeadsOf(Scores(-5, (column, row, 4)), AllAnimal, Square, photoSide, photoSide).Should().HaveCount(found ? 1 : 0);
        }

        // Patches near the best one are the same head's: within 3% of the photo's longer side, 60 pixels, or a head's size
        [Test]
        public void AHeadIsFoundOnceInASquare()
        {
            HeadsIn(AllAnimal, (20, 20, 4), (24, 20, 3.9)).Should().Equal((20, 20));
            HeadsIn(AllAnimal, (20, 20, 4), (25, 20, 3.9)).Should().Equal((20, 20), (25, 20));
            // 81 patches joined to the best one, 9 x 9, so the head is 126 pixels large
            var large = Enumerable.Range(0, 81).Select(at => (20 + at % 9, 20 + at / 9, 2.0)).Append((20, 20, 4)).ToList();
            HeadsIn(AllAnimal, [.. large, (29, 20, 3.9)]).Should().HaveCount(1);
            HeadsIn(AllAnimal, [.. large, (30, 20, 3.9)]).Should().Equal((20, 20), (30, 20));
        }

        // The head's by its patches, the animal's by the piece of the outline's scores it's on, in the photo's pixels
        [Test]
        public void AHeadHasItsSizeAndItsAnimals()
        {
            var animals = Enumerable.Range(0, 100).Select(at => (10 + at % 10, 10 + at / 10, 1.0)).Concat(Enumerable.Range(0, 16).Select(at => (30 + at % 4, 30 + at / 4, 1.0))).ToArray();
            var twiceAsLarge = new Rectangle(100, 200, 1344, 1344);

            var heads = AnimalSearch.HeadsOf(Scores(-5, (12, 12, 4), (13, 12, 2), (12, 13, 2), (13, 13, 2), (31, 31, 3)), Scores(0, animals), twiceAsLarge, 4000, 4000);

            heads.Should().Equal(new HeadFound(450, 550, 4, 56, 280, false), new HeadFound(982, 1082, 3, 28, 112, false));
        }

        // Each head once

        private static HeadFound Head(double x, double y, double score, int size = 50) => new(x, y, score, size, 500, false);

        [Test]
        public void AHeadOfSeveralSquaresIsKeptOnceByItsBestScore()
        {
            AnimalSearch.Merged([Head(500, 500, 3), Head(530, 540, 4), Head(1000, 500, 2.6)], Side, 1000).Should().Equal(Head(530, 540, 4), Head(1000, 500, 2.6));
        }

        // Apart by more than 3% of the longer side and by more than the larger head
        [TestCase(1060, 50, 50, 1)]
        [TestCase(1061, 50, 50, 2)]
        [TestCase(1200, 200, 50, 1)]
        [TestCase(1200, 50, 200, 1)]
        [TestCase(1201, 200, 50, 2)]
        public void TwoHeadsAreAHeadApart(int x, int size, int otherSize, int heads)
        {
            AnimalSearch.Merged([Head(1000, 500, 4, size), Head(x, 500, 3, otherSize)], Side, 1000).Should().HaveCount(heads);
        }

        [Test]
        public void TheBestEightHeadsAreKept()
        {
            AnimalSearch.Merged(Enumerable.Range(0, 10).Select(at => Head(at * 100, 500, 3 + at / 10.0)), Side, 1000).Select(head => (int)head.X).Should().Equal(900, 800, 700, 600, 500, 400, 300, 200);
        }

        // The whole of it on a picture

        private AiModelSession Model()
        {
            var folder = Path.Combine(tempFolderPath, "Model");
            TestAnimals.WriteModelFolder(TestPlatform, folder);
            return AiModelSession.Open(TestPlatform, AiModel.Check(TestPlatform, folder));
        }

        private static AnimalMeasure AnimalOf(AiModelSession model, Image<Rgb24> picture, int sharpFrom, RotateMode turn = RotateMode.None) =>
            Measuring.AnimalOf(model, picture, TestAnimals.FocusedInTheMiddle(picture.Width, picture.Height), turn, sharpFrom, 25)!;

        // The other animal's eye is measured as the first one's, in the picture's own pixels however the camera was held
        [TestCase(RotateMode.None, 1265, 775)]
        [TestCase(RotateMode.Rotate180, 135, 225)]
        [TestCase(RotateMode.Rotate90, 775, 135)]
        [TestCase(RotateMode.Rotate270, 225, 1265)]
        public void AnotherAnimalsEyeIsFoundWhereTheFirstHasNoHead(RotateMode turn, int eyeX, int eyeY)
        {
            using var model = Model();
            using var picture = TestAnimals.Picture(false, false, TestAnimals.Another);
            picture.Mutate(context => context.Rotate((RotateMode)((360 - (int)turn) % 360)));
            picture[eyeX, eyeY].Should().Be(TestAnimals.White);

            var animal = AnimalOf(model, picture, 0, turn);

            animal.HeadScore.Should().BeNegative();
            (animal.OthersSeen, animal.OnAnotherAnimal).Should().Be((true, null));
            var other = animal.Others!.Should().ContainSingle().Which;
            (other.Eye.Score, other.OnAnotherAnimal, other.OthersSeen, other.Others).Should().Be((2.93, true, null, null));
            other.HeadScore.Should().BeInRange(3.4, 3.6);
            other.HeadX.Should().BeInRange(eyeX - 20, eyeX + 20);
            other.HeadY.Should().BeInRange(eyeY - 20, eyeY + 20);
            other.Eye.Sharpness.CentreX.Should().BeInRange(eyeX - 7, eyeX + 7);
            other.Eye.Sharpness.CentreY.Should().BeInRange(eyeY - 7, eyeY + 7);
            other.Eye.Sharpness.Steepness.Should().BeGreaterThan(0.3);
            other.HeadSize.Should().BeInRange(30, 60);
            other.BodySize.Should().BeInRange(215, 265);
            other.Outline!.Size.Should().BeInRange(36, 50);
            other.Outline!.Sharpness.Steepness.Should().Be(0.5);
            other.Outline!.Sharpness.CentreX.Should().BeInRange(eyeX - 3, eyeX + 3);
            other.Outline!.Sharpness.CentreY.Should().BeInRange(eyeY - 3, eyeY + 3);
        }

        // As at the first one's: its other eye, or another part of a large one. The darker blue belongs to the head, but isn't clear alone.
        [Test]
        public void AnotherAnimalsSecondSpotIsMeasuredToo()
        {
            using var model = Model();
            using var picture = TestAnimals.Picture(false, false, [TestAnimals.Another[0], (new(1225, 735, 80, 80), new Rgb24(0, 0, 200)), TestAnimals.Another[1], (new(1245, 835, 40, 40), new Rgb24(255, 255, 150))]);

            var second = AnimalOf(model, picture, 0).Others!.Should().ContainSingle().Which.SecondEye!;

            second.Sharpness.CentreX.Should().BeInRange(1265 - 14, 1265 + 14);
            second.Sharpness.CentreY.Should().BeInRange(855 - 14, 855 + 14);
        }

        // 100 pixels below a head of 40 without an eye to see
        [Test]
        public void ASpotOffAnotherAnimalsHeadIsntItsEye()
        {
            using var model = Model();
            using var picture = TestAnimals.Picture(false, false, [TestAnimals.Another[0], (TestAnimals.AnotherEye, new Rgb24(0, 0, 255)), (new(1245, 855, 40, 40), new Rgb24(255, 255, 150))]);

            var other = AnimalOf(model, picture, 0).Others!.Should().ContainSingle().Which;

            other.HeadSize.Should().BeInRange(30, 60);
            other.Eye.Sharpness.CentreY.Should().BeLessThan(855);
        }

        // The first animal's own head was looked at closer already, so it isn't among the others; another one touching it is, and it's
        // another animal's, though the two are one outline
        [Test]
        public void TheFirstAnimalsClearHeadIsntFoundAgain()
        {
            using var model = Model();
            using var picture = TestAnimals.Picture(true, false, [.. TestAnimals.Another, .. TestAnimals.AnotherHeadOnTheBody]);

            var animal = AnimalOf(model, picture, 1000);

            TestAnimals.Head.Contains(animal.HeadX, animal.HeadY).Should().BeTrue();
            animal.Others!.Should().HaveCount(2).And.OnlyContain(other => other.OnAnotherAnimal == true);
            animal.Others!.Select(other => (other.HeadX, other.HeadY)).Should().ContainSingle(head => TestAnimals.EyeOnTheBody.Contains(head.HeadX, head.HeadY))
                .And.ContainSingle(head => TestAnimals.AnotherEye.Contains(head.HeadX, head.HeadY));
        }

        // An unclear head may be a clear one seen in a square of another size, so it isn't left out
        [Test]
        public void TheFirstAnimalsUnclearHeadCanBeFoundAgain()
        {
            using var model = Model();
            using var picture = TestAnimals.Picture();
            var place = TestAnimals.FocusedInTheMiddle(picture.Width, picture.Height);
            var outline = AnimalOutline.Find(model, picture, place, RotateMode.None)!;
            var head = AnimalHead.Of(model, picture, outline);

            AnimalSearch.Find(model, picture, outline, head).Should().BeEmpty();
            AnimalSearch.Find(model, picture, outline, null).Should().NotBeEmpty().And.OnlyContain(again => !again.OnAnotherAnimal && again.BodySize == outline.BodySize);
        }

        // Only where another head may tell more: not at a sharp eye, nor where no other animal is seen
        [TestCase(true, 0, false)]
        [TestCase(true, 1000, true)]
        [TestCase(false, 1000, false)]
        public void ThePictureIsSearchedOnlyIfNeeded(bool withAnother, int sharpFrom, bool searched)
        {
            using var model = Model();
            using var picture = TestAnimals.Picture(true, false, withAnother ? TestAnimals.Another : []);

            var animal = AnimalOf(model, picture, sharpFrom);

            (animal.OthersSeen, animal.Others != null).Should().Be((withAnother, searched));
        }

        // When it's needed, and which head decides

        // The size changes nothing: the square root of 350 x 1,400 is 700
        private static AnimalMeasure Measure(double headScore, double? steepness, double eyeScore = 3, int headSize = 350) =>
            new(4000, 3000, headScore, headSize, 1400, new EyeMeasure(eyeScore, new SharpnessMeasure(4000, 3000, steepness, 50), new LightMeasure(100, 200, 0, 0), 100), null);

        // An unclear head always; a clear one if it isn't sharp and others were seen, or it isn't known, as measured before that was
        // kept; too few edges aren't sharp either. Compared as the level is: the thousandths, after the size correction.
        [TestCase(2.49, 0.5, false, true)]
        [TestCase(2.5, 0.2999, true, true)]
        [TestCase(2.5, 0.2999, null, true)]
        [TestCase(2.5, 0.2999, false, false)]
        [TestCase(2.5, 0.3, true, false)]
        [TestCase(2.5, 0.3, null, false)]
        [TestCase(2.5, null, true, true)]
        [TestCase(2.5, null, false, false)]
        public void TheSearchIsNeededWhereTheHeadIsntClearOrNotSharpBesideOthers(double headScore, double? steepness, bool? othersSeen, bool needed)
        {
            (Measure(headScore, steepness) with { OthersSeen = othersSeen }).NeedsTheSearch(5464, 300, 25).Should().Be(needed);
            (Measure(headScore, steepness) with { OthersSeen = othersSeen, Others = [] }).NeedsTheSearch(5464, 300, 25).Should().BeFalse("it was searched already");
        }

        [Test]
        public void TheSearchIsNeededByTheSharpnessAfterTheSizeCorrection()
        {
            (Measure(3, 0.2850, 3, 1400) with { OthersSeen = true }).NeedsTheSearch(5464, 300, 25).Should().BeFalse("it's 300 with the 15 for a size twice as large");
            (Measure(3, 0.2850, 3, 1400) with { OthersSeen = true }).NeedsTheSearch(10928, 300, 25).Should().BeTrue("it's half as large in the pixels measured");
        }

        // The sharpest of the clear heads after the size correction, the first one with the same; of the others only one with a clear
        // eye, the first one's isn't asked for
        [TestCase(3, 0.25, 3, 0.35, 1.5, 350, "other")]
        [TestCase(3, 0.25, 3, 0.35, 1.49, 350, "first")]
        [TestCase(3, 0.25, 2.49, 0.35, 3, 350, "first")]
        [TestCase(3, 0.25, 3, 0.25, 3, 350, "first")]
        [TestCase(3, 0.25, 3, 0.2449, 3, 1400, "other")]
        [TestCase(3, 0.25, 3, null, 3, 350, "first")]
        [TestCase(3, null, 3, 0.1, 3, 350, "other")]
        [TestCase(2.49, 0.5, 3, 0.1, 3, 350, "other")]
        [TestCase(2.49, 0.5, 3, 0.1, 1, 350, null)]
        [TestCase(2.49, 0.5, 2.49, 0.6, 3, 350, null)]
        public void TheSharpestClearHeadDecides(double firstScore, double? first, double otherScore, double? other, double otherEye, int otherSize, string? decides)
        {
            var found = Measure(otherScore, other, otherEye, otherSize);
            var animal = Measure(firstScore, first, 0) with { Others = [Measure(3, 0, 3), found] };
            if (firstScore < 2.5 && decides == null) animal = animal with { Others = [found] };

            animal.Deciding(5464, 25).Should().BeSameAs(decides switch { "first" => animal, "other" => found, _ => null });
        }

        // The sharpness after the correction by the eye's size, 25 for twice as large, wherever the eye itself is measured
        [Test]
        public void TheSharpnessAtTheEyesOutlineTellsWhichDecidesAndWhetherToSearch()
        {
            AnimalMeasure WithOutline(double steepness, double size, double inTheSquare) => Measure(3, inTheSquare) with { OthersSeen = true, Outline = new EyeOutlineMeasure(new SharpnessMeasure(4000, 3000, steepness, 30), size) };
            WithOutline(0.2750, 170, 0.1).NeedsTheSearch(5464, 300, 25).Should().BeFalse("it's 300 at the outline");
            WithOutline(0.2749, 170, 0.5).NeedsTheSearch(5464, 300, 25).Should().BeTrue("it's 299 at the outline");

            var (small, large) = (WithOutline(0.31, 42.5, 0.5), WithOutline(0.29, 85, 0.1));
            (small with { Others = [large] }).Deciding(5464, 25).Should().BeSameAs(large);
        }

        // As much as the setting says, so it can change which head decides and whether the picture has to be searched
        [Test]
        public void TheSettingForTheEyesSizeTellsWhichDecidesAndWhetherToSearch()
        {
            AnimalMeasure WithOutline(double steepness, double size) => Measure(3, 0.1) with { OthersSeen = true, Outline = new EyeOutlineMeasure(new SharpnessMeasure(4000, 3000, steepness, 30), size) };
            WithOutline(0.2750, 170).NeedsTheSearch(5464, 300, 24).Should().BeTrue("it's 299");
            WithOutline(0.3000, 42.5).NeedsTheSearch(5464, 300, 0).Should().BeFalse("no size counts");
            WithOutline(0.3000, 42.5).NeedsTheSearch(5464, 300, 1).Should().BeTrue("it's 299");

            var (small, large) = (WithOutline(0.31, 42.5), WithOutline(0.29, 85));
            var animal = small with { Others = [large] };
            animal.Deciding(5464, 0).Should().BeSameAs(animal);
            animal.Deciding(5464, 19).Should().BeSameAs(animal);
            animal.Deciding(5464, 21).Should().BeSameAs(large);
        }

        [Test]
        public void WithoutASearchTheFirstHeadDecidesIfItsClear()
        {
            var clear = Measure(2.5, null, 0);
            clear.Deciding(5464, 25).Should().BeSameAs(clear);
            Measure(2.49, 0.5).Deciding(5464, 25).Should().BeNull();
        }
    }
}
