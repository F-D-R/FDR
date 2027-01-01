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
    // The head and the eye of the animal the camera focused on, from the patches' scores given, and with the tiny model the tests
    // make on a made-up animal; and what's measured there
    public class AnimalHeadTest : TempFolderTestBase
    {
        private const int Patches = 48;
        private const int ClosePatches = 41;

        // Its eye is looked for as far from its place as it can be
        private const int LargeHead = 1000;
        private const int Cells = 168;

        // Patches 10 to 19 across and down, as cells
        private static readonly bool[] Animal = MaskOf(35, 35, 69, 69);

        // 14 pixels a patch, wholly within the photo
        private static readonly Rectangle Square = new(0, 0, 672, 672);

        private static bool[] MaskOf(int left, int top, int right, int bottom)
        {
            var mask = new bool[Cells * Cells];
            for (var row = top; row <= bottom; row++)
                for (var column = left; column <= right; column++) mask[row * Cells + column] = true;
            return mask;
        }

        private static double[] Scores(int across, double others, params (int Column, int Row, double Score)[] given)
        {
            var scores = Enumerable.Repeat(others, across * across).ToArray();
            foreach (var (column, row, score) in given) scores[row * across + column] = score;
            return scores;
        }

        private static (int Column, int Row, double Score) HeadIn(bool[] outline, params (int Column, int Row, double Score)[] given)
        {
            var (x, y, score, _) = AnimalHead.HeadOf(Scores(Patches, -5, given), outline, Square, 2000, 2000);
            return (x / 14, y / 14, score);
        }

        // The head

        // On the outline or touching it across or down, not slanting nor farther; another animal beside it scores more
        [TestCase(15, 15, true)]
        [TestCase(10, 19, true)]
        [TestCase(9, 12, true)]
        [TestCase(20, 12, true)]
        [TestCase(12, 9, true)]
        [TestCase(12, 20, true)]
        [TestCase(9, 9, false)]
        [TestCase(20, 20, false)]
        [TestCase(8, 12, false)]
        [TestCase(12, 21, false)]
        public void TheHeadIsTheBestPatchOnTheOutlineOrTouchingIt(int column, int row, bool head)
        {
            HeadIn(Animal, (column, row, 4), (12, 15, 3), (40, 40, 6)).Should().Be(head ? (column, row, 4) : (12, 15, 3));
        }

        // Patch 1 holds a quarter of cell 3 and the whole of cell 4 on each side: 32 of its 196 pixels are more than 0.15 of them,
        // 28 aren't, and then the whole square is looked at
        [TestCase(true)]
        [TestCase(false)]
        public void APatchBelongsToTheOutlineFromAShareOfItsPixels(bool enough)
        {
            var outline = new bool[Cells * Cells];
            outline[4 * Cells + 4] = outline[4 * Cells + 3] = true;
            outline[enough ? 3 * Cells + 4 : 3 * Cells + 3] = true;

            HeadIn(outline, (1, 1, 3), (40, 40, 6)).Should().Be(enough ? (1, 1, 3) : (40, 40, 6));
        }

        // With no clear head on the outline, the best of the whole square; none clear there either, still its best
        [TestCase(2.5, 6, 15, 2.5)]
        [TestCase(2.49, 6, 40, 6)]
        [TestCase(1, 2, 40, 2)]
        [TestCase(2, 1, 15, 2)]
        public void WithoutAClearHeadOnTheOutlineTheWholeSquareIsLookedAt(double onTheOutline, double elsewhere, int column, double score)
        {
            HeadIn(Animal, (15, 15, onTheOutline), (40, 40, elsewhere)).Should().Be((column, column, score));
        }

        [Test]
        public void AnEmptyOutlineTakesTheWholeSquare()
        {
            HeadIn(new bool[Cells * Cells], (15, 15, 3), (40, 40, 6)).Should().Be((40, 40, 6));
        }

        // An outline along the square's left edge doesn't touch the patches at its right edge a row above, nor the other way round
        [TestCase(0, 6, 47, 14)]
        [TestCase(161, 167, 0, 16)]
        public void ThePatchesOfTheSquaresTwoEdgesDontTouch(int left, int right, int column, int row)
        {
            HeadIn(MaskOf(left, 53, right, 55), (column, row, 4), (left == 0 ? 0 : 47, 15, 3)).Should().Be((left == 0 ? 0 : 47, 15, 3));
        }

        // The first 24 patches across lie left of the photo, the 25th half in it, which isn't more than half
        [Test]
        public void TheWholeSquareIsLookedAtWithinThePhoto()
        {
            var (x, y, score, _) = AnimalHead.HeadOf(Scores(Patches, -5, (5, 20, 9), (24, 20, 8), (30, 20, 4)), new bool[Cells * Cells], new Rectangle(-343, 0, 672, 672), 2000, 2000);

            (x, y, score).Should().Be(((int)Math.Round(-343 + 30.5 * 14), 287, 4));
        }

        // The patches joined across or down to the best that score more than 0.4 of it, or more than 0.3 if that's more: the size is
        // the square root of their area, here patches of 28 pixels
        [TestCase(5, 2.01, 4)]
        [TestCase(5, 2, 1)]
        [TestCase(0.5, 0.31, 4)]
        [TestCase(0.5, 0.29, 1)]
        public void TheHeadsSizeIsThatOfThePatchesJoinedToItsBest(double best, double joined, int patches)
        {
            var scores = Scores(Patches, -5, (15, 15, best), (16, 15, joined), (17, 15, joined), (15, 14, joined), (13, 15, joined), (14, 16, joined), (16, 13, joined));

            var (x, y, score, size) = AnimalHead.HeadOf(scores, Animal, new Rectangle(100, 200, 1344, 1344), 5000, 5000);

            (x, y, score, size).Should().Be((534, 634, best, (int)Math.Round(Math.Sqrt(patches) * 28)));
        }

        // A clear head's size stops where the outline does; a head found on the whole square isn't bound to it
        [Test]
        public void TheHeadsSizeStaysOnTheOutline()
        {
            AnimalHead.HeadOf(Scores(Patches, -5, (39, 15, 5), (40, 15, 4), (41, 15, 4), (42, 15, 4)), Animal, Square, 2000, 2000).Size.Should().Be(28);
            AnimalHead.HeadOf(Scores(Patches, -5, (19, 15, 5), (20, 15, 4), (21, 15, 4), (22, 15, 4)), Animal, Square, 2000, 2000).Size.Should().Be((int)Math.Round(Math.Sqrt(2) * 14));
        }

        // The eye

        // The close look's middle patch is at the head
        [TestCase(20, 20, 0, 0)]
        [TestCase(25, 20, 70, 0)]
        [TestCase(20, 12, 0, -112)]
        [TestCase(6, 34, -196, 196)]
        public void TheEyeIsTheBestPatchOfTheCloseLook(int column, int row, int across, int down)
        {
            AnimalHead.EyesOf(Scores(ClosePatches, -5, (column, row, 3)), 1000, 2000, LargeHead).Should().Be((new EyeSpot(1000 + across, 2000 + down, 3), (EyeSpot?)null));
        }

        // Within 200 pixels of the head across and down
        [TestCase(5, 20)]
        [TestCase(35, 20)]
        [TestCase(20, 5)]
        [TestCase(20, 35)]
        public void ThePatchesFarFromTheHeadArentLookedAt(int column, int row)
        {
            AnimalHead.EyesOf(Scores(ClosePatches, -5, (column, row, 4), (20, 21, 3)), 1000, 2000, LargeHead).Should().Be((new EyeSpot(1000, 2014, 3), (EyeSpot?)null));
        }

        // An eye is on its head: within 1.2 times its size, so 8 patches of a head of 100 pixels, and only the middle one of a tiny head
        [TestCase(100, 28, 20, true)]
        [TestCase(100, 29, 20, false)]
        [TestCase(100, 20, 12, true)]
        [TestCase(100, 20, 11, false)]
        [TestCase(100, 28, 28, true)]
        [TestCase(105, 11, 20, true)]
        [TestCase(104, 11, 20, false)]
        [TestCase(164, 34, 20, true)]
        [TestCase(163, 34, 20, false)]
        [TestCase(10, 21, 20, false)]
        public void ThePatchesOffTheHeadArentLookedAt(int headSize, int column, int row, bool looked)
        {
            var (eye, second) = AnimalHead.EyesOf(Scores(ClosePatches, -5, (column, row, 4), (20, 20, 2)), 1000, 2000, headSize);

            (eye, second).Should().Be((looked ? new EyeSpot(1000 + (column - 20) * 14, 2000 + (row - 20) * 14, 4) : new EyeSpot(1000, 2000, 2), (EyeSpot?)null));
        }

        [TestCase(28, true)]
        [TestCase(29, false)]
        public void TheSecondEyeIsOnTheHeadToo(int column, bool found) =>
            AnimalHead.EyesOf(Scores(ClosePatches, -5, (20, 20, 3), (column, 20, 2.9)), 1000, 2000, 100).Second.Should().Be(found ? new EyeSpot(1000 + (column - 20) * 14, 2000, 2.9) : null);

        // The patches within 45 pixels pull the place towards them, the more the nearer their scores are to the best, from 1.5 below
        // it on; the best's weight is 1.5
        [TestCase(21, 20, 2.25, 14 * 0.75 / 2.25, 0)]
        [TestCase(20, 23, 3, 0, 42 * 1.5 / 3)]
        [TestCase(23, 21, 2.25, 42 * 0.75 / 2.25, 14 * 0.75 / 2.25)]
        [TestCase(23, 22, 2.25, 0, 0)]
        [TestCase(21, 20, 1.5, 0, 0)]
        [TestCase(21, 20, 1, 0, 0)]
        public void TheEyesPlaceIsRefinedByItsNeighbours(int column, int row, double score, double across, double down)
        {
            var (eye, second) = AnimalHead.EyesOf(Scores(ClosePatches, -5, (20, 20, 3), (column, row, score)), 1000, 2000, LargeHead);

            eye.X.Should().BeApproximately(1000 + across, 1e-9);
            eye.Y.Should().BeApproximately(2000 + down, 1e-9);
            (eye.Score, second).Should().Be((3, (EyeSpot?)null));
        }

        // From 70 pixels away (4 and 3 patches), at most 1 below the best and at least 0.5; of two such spots the better one
        [TestCase(25, 20, 3, 2, true)]
        [TestCase(25, 20, 3, 2.5, true)]
        [TestCase(24, 23, 3, 2, true)]
        [TestCase(24, 22, 3, 2.9, false)]
        [TestCase(24, 20, 3, 2.9, false)]
        [TestCase(25, 20, 3, 1.99, false)]
        [TestCase(25, 20, 1.25, 0.5, true)]
        [TestCase(25, 20, 1.25, 0.49, false)]
        [TestCase(36, 20, 3, 2.9, false)]
        public void TheSecondEyeIsTheNextBestSpotApart(int column, int row, double best, double score, bool found)
        {
            var (eye, second) = AnimalHead.EyesOf(Scores(ClosePatches, -5, (20, 20, best), (column, row, score), (15, 20, score - 0.1)), 1000, 2000, LargeHead);

            eye.Score.Should().Be(best);
            if (found) second.Should().Be(new EyeSpot(1000 + (column - 20) * 14, 2000 + (row - 20) * 14, score));
            else second?.X.Should().Be(1000 - 70);
        }

        // The whole of it on a picture

        private AiModelSession Model(float headWeight = 0.5f)
        {
            var folder = Path.Combine(tempFolderPath, "Model");
            TestAnimals.WriteModelFolder(TestPlatform, folder, headWeight);
            return AiModelSession.Open(TestPlatform, AiModel.Check(TestPlatform, folder));
        }

        private static (double X, double Y) MiddleOf(Rectangle place) => (place.X + place.Width / 2.0, place.Y + place.Height / 2.0);

        [Test]
        public void TheHeadAndTheEyesAreFoundOnTheAnimalFocusedOn()
        {
            using var model = Model();
            using var picture = TestAnimals.Picture(true, true);

            var head = HeadOnThe(picture, model);

            TestAnimals.Head.Contains(head.X, head.Y).Should().BeTrue();
            head.Score.Should().BeApproximately(3.78, 0.02);
            head.Size.Should().BeInRange(100, 160);
            head.BodySize.Should().BeInRange(500, 580);
            var (eyeX, eyeY) = MiddleOf(TestAnimals.Eye);
            head.Eye.X.Should().BeApproximately(eyeX, 7);
            head.Eye.Y.Should().BeApproximately(eyeY, 7);
            head.Eye.Score.Should().BeApproximately(2.93, 0.02);
            var (secondX, secondY) = MiddleOf(TestAnimals.SecondSpot);
            head.SecondEye!.Value.X.Should().BeApproximately(secondX, 14);
            head.SecondEye!.Value.Y.Should().BeApproximately(secondY, 14);
            head.SecondEye!.Value.Score.Should().BeInRange(1.93, 2.92);
            head.OthersSeen.Should().BeFalse();
        }

        private static AnimalHead HeadOnThe(Image<Rgb24> picture, AiModelSession model) =>
            AnimalHead.Of(model, picture, AnimalOutline.Find(model, picture, TestAnimals.FocusedInTheMiddle(TestAnimals.Width, TestAnimals.Height), RotateMode.None)!);

        // A head of 100 pixels without an eye to see, and a spot that looks like one 160 pixels below it
        [Test]
        public void ASpotOffTheHeadIsntItsEye()
        {
            using var model = Model();
            using var picture = TestAnimals.Picture(false, false, (new(820, 300, 100, 100), new Rgb24(0, 0, 255)), (new(850, 490, 40, 40), new Rgb24(255, 255, 150)));

            var head = HeadOnThe(picture, model);

            head.Size.Should().BeInRange(80, 110);
            head.Eye.Y.Should().BeLessThan(490);
            head.SecondEye?.Y.Should().BeLessThan(490);
        }

        // On a head of 100 pixels an eye at its lower right corner, and below the head a spot that looks more like one
        [Test]
        public void TheOutlineIsThatOfTheEyeOnTheHead()
        {
            using var model = Model();
            using var picture = TestAnimals.Picture(false, false, (new(820, 300, 100, 100), new Rgb24(0, 0, 255)), (new(870, 350, 40, 40), new Rgb24(210, 210, 210)), (new(850, 490, 40, 40), TestAnimals.White));

            var animal = Measuring.AnimalOf(model, picture, TestAnimals.FocusedInTheMiddle(picture.Width, picture.Height), RotateMode.None, 0, 25)!;

            animal.Outline!.Sharpness.CentreX.Should().BeInRange(887, 893);
            animal.Outline!.Sharpness.CentreY.Should().BeInRange(367, 373);
        }

        // Another animal apart from it in the first look, or another head on it, as where two animals touch; the head stays the one
        // on the animal focused on
        [TestCase(true)]
        [TestCase(false)]
        public void OtherAnimalsAreSeen(bool apart)
        {
            using var model = Model();
            using var picture = TestAnimals.Picture(true, false, apart ? TestAnimals.Another : TestAnimals.AnotherHeadOnTheBody);

            var head = HeadOnThe(picture, model);

            head.OthersSeen.Should().BeTrue();
            TestAnimals.Head.Contains(head.X, head.Y).Should().BeTrue();
        }

        [Test]
        public void WithoutAnAutofocusPlaceNoAnimalIsLookedFor()
        {
            using var model = Model();
            using var picture = TestAnimals.Picture();

            Measuring.AnimalOf(model, picture, null, RotateMode.None, 1000, 25).Should().BeNull();
        }

        // The camera's picture lies as the sensor does, however the camera was held; the model looks at it upright, and the places
        // are kept in the picture's own pixels. The measures at the eyes are those of a tracked eye there.
        [TestCase(RotateMode.None, 900, 364, 900, 480)]
        [TestCase(RotateMode.Rotate180, 500, 636, 500, 520)]
        [TestCase(RotateMode.Rotate90, 364, 500, 480, 500)]
        [TestCase(RotateMode.Rotate270, 636, 900, 520, 900)]
        public void TheEyesAreMeasuredInThePicturesOwnPixels(RotateMode turn, int eyeX, int eyeY, int secondX, int secondY)
        {
            using var model = Model();
            using var picture = TestAnimals.Picture(true, true);
            picture.Mutate(context => context.Rotate((RotateMode)((360 - (int)turn) % 360)));
            picture[eyeX, eyeY].Should().Be(TestAnimals.White);
            picture[secondX, secondY].Should().Be(new Rgb24(255, 255, 150));

            var animal = Measuring.AnimalOf(model, picture, TestAnimals.FocusedInTheMiddle(picture.Width, picture.Height), turn, 0, 25)!;

            picture[animal.HeadX, animal.HeadY].Should().BeOneOf(new Rgb24(0, 0, 255), TestAnimals.White);
            (animal.HeadScore, animal.Eye.Score).Should().Be((3.8, 2.93));
            ShouldBeMeasuredAt(picture, animal.Eye, eyeX, eyeY, 7);
            ShouldBeMeasuredAt(picture, animal.SecondEye!, secondX, secondY, 14);
            animal.Eye.Sharpness.Steepness.Should().BeGreaterThan(0.3);
            using var upright = TestAnimals.Picture(true, true);
            ShouldHaveTheOutline(picture, animal, model, upright, turn, eyeX, eyeY);
        }

        // As far around it as half of its radius
        private static void ShouldHaveTheOutline(Image<Rgb24> picture, AnimalMeasure animal, AiModelSession model, Image<Rgb24> upright, RotateMode turn, int eyeX, int eyeY)
        {
            var (headX, headY, _, headSize) = AnimalHead.HeadOf(model, AnimalOutline.Find(model, upright, TestAnimals.FocusedInTheMiddle(upright.Width, upright.Height), RotateMode.None)!);
            var area = EyeArea.Of(model, upright, headX, headY, headSize);
            animal.Outline.Should().BeEquivalentTo(new EyeOutlineMeasure(Measuring.InArea(picture, area, [50], 20, turn).Single(), Math.Round(2 * area.Radius, 1)), options => options.WithStrictOrdering());
            animal.Outline!.Sharpness.DecidingEdges.Should().NotBeEmpty();
            animal.Outline!.Size.Should().BeInRange(36, 50, "the eye is a square of 40 pixels");
            animal.Outline!.Sharpness.Steepness.Should().Be(0.5);
            animal.Outline!.Sharpness.CentreX.Should().BeInRange(eyeX - 3, eyeX + 3);
            animal.Outline!.Sharpness.CentreY.Should().BeInRange(eyeY - 3, eyeY + 3);
        }

        private static void ShouldBeMeasuredAt(Image<Rgb24> picture, EyeMeasure eye, int x, int y, int within)
        {
            eye.Sharpness.CentreX.Should().BeInRange(x - within, x + within);
            eye.Sharpness.CentreY.Should().BeInRange(y - within, y + within);
            var tracked = new AutofocusPlace(picture.Width, picture.Height, null, null, FocusMode.Continuous, TrackedPart.Eye, DetectedSubject.Animal, new AutofocusBox(eye.Sharpness.CentreX, eye.Sharpness.CentreY, 1, 1));
            var there = Measuring.MeasurePicture(picture, null, new Exposure(null, null, null, null), tracked, null, false);
            (eye.Sharpness, eye.Light, eye.Detail).Should().Be((there.Sharpness!.WithoutDecidingEdges(), there.Light!, there.Detail!.Value), "the outline tells the sharpness, so only its edges are kept");
        }

        // As the AF place's: a picture of more rows than the calibration's is measured scaled down, the place kept in its own pixels.
        // The animal is at the lower end of a picture 8,000 pixels high.
        [Test]
        public void ALargerPicturesEyeIsMeasuredScaledDown()
        {
            using var model = Model();
            using var picture = new Image<Rgb24>(TestAnimals.Width, 8000, new Rgb24(0, 255, 0));
            using (var animalsPart = TestAnimals.Picture()) picture.Mutate(context => context.DrawImage(animalsPart, new Point(0, 7000), 1f));
            var place = new AutofocusPlace(TestAnimals.Width, 8000, new AutofocusBox(700, 7500, 100, 100), null, FocusMode.NotRecorded, TrackedPart.NotRecorded, DetectedSubject.NotRecorded, null);

            var animal = Measuring.AnimalOf(model, picture, place, RotateMode.None, 0, 25)!;

            var (eyeX, eyeY) = MiddleOf(TestAnimals.Eye);
            ShouldBeMeasuredAt(picture, animal.Eye, (int)eyeX, 7000 + (int)eyeY, 12);
            animal.Outline!.Size.Should().BeInRange(36, 50, "it's in the picture's own pixels");
            animal.Outline!.Sharpness.CentreX.Should().BeInRange((int)eyeX - 3, (int)eyeX + 3);
            animal.Outline!.Sharpness.CentreY.Should().BeInRange(7000 + (int)eyeY - 3, 7000 + (int)eyeY + 3);
        }

        // An unclear head's eye is measured too, for when the limit changes
        [Test]
        public void AnUnclearHeadsEyeIsMeasuredToo()
        {
            using var model = Model(0.3f);
            using var picture = TestAnimals.Picture();

            var animal = Measuring.AnimalOf(model, picture, TestAnimals.FocusedInTheMiddle(picture.Width, picture.Height), RotateMode.None, 0, 25)!;

            animal.HeadScore.Should().BeInRange(2, 2.49);
            animal.Eye.Score.Should().Be(2.93);
            animal.Outline!.Size.Should().BeInRange(36, 50);
            animal.SecondEye.Should().BeNull();
        }
    }
}
