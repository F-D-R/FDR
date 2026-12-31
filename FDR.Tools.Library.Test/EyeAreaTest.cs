using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace FDR.Tools.Library.Test
{
    public class EyeAreaTest : TempFolderTestBase
    {
        private const int Across = 41;
        private const int Patch = AiModel.PatchSize;

        // The look is at 1000, 2000, so its corner is at 713, 1713, and that of the square with the colours at 671, 1671
        private const int LookX = 1000, LookY = 2000, Left = 713, Top = 1713;

        private static readonly Size Large = new(8000, 6000);
        private static readonly Rgb24 Feathers = new(120, 100, 80);

        private static double[] Scores(double others, params (int Column, int Row, double Score)[] some)
        {
            var scores = Enumerable.Repeat(others, Across * Across).ToArray();
            foreach (var (column, row, score) in some) scores[row * Across + column] = score;
            return scores;
        }

        // Without any difference in the colours
        private static EyeArea AreaOf(Size picture, double others, params (int Column, int Row, double Score)[] some) => AreaOf(Scores(others, some), picture);

        private static EyeArea AreaOf(params (int Column, int Row, double Score)[] some) => AreaOf(Large, 0.5, some);

        // With some places in another colour, in the photo's pixels
        private static EyeArea AreaOf(double[] scores, Size picture, params (Rectangle Place, Rgb24 Colour)[] places) => AreaOf(scores, AnimalHead.EyeReach, picture, places);

        private static EyeArea AreaOf(double[] scores, double reach, Size picture, params (Rectangle Place, Rgb24 Colour)[] places)
        {
            var corner = EyeArea.SquareAt(LookX, LookY).Location;
            using var square = new Image<Rgb24>(AiModelSession.SquareSize, AiModelSession.SquareSize, Feathers);
            square.ProcessPixelRows(rows =>
            {
                foreach (var (place, colour) in places)
                    for (var y = place.Top; y < place.Bottom; y++) rows.GetRowSpan(y - corner.Y)[(place.Left - corner.X)..(place.Right - corner.X)].Fill(colour);
            });
            return EyeArea.Of(scores, AnimalOutline.ColoursOf(square), LookX, LookY, reach, picture);
        }

        private static (int Column, int Row, double Score)[] Patches(int column, int row, int across, int down, double score) =>
            [.. Enumerable.Range(0, across * down).Select(at => (column + at % across, row + at / across, score))];

        private static bool HasTheMiddleOf(EyeArea area, int column, int row) => area.Contains(Left + (column + 0.5) * Patch, Top + (row + 0.5) * Patch);

        [Test]
        public void TheSquareOfTheColoursGoesOnBeyondTheLookByWholePatches() =>
            EyeArea.SquareAt(LookX, LookY).Should().Be(new Rectangle(Left - 3 * Patch, Top - 3 * Patch, 672, 672));

        [Test]
        public void ThePatchesThatLookTheMostLikeAnEyeBelongToIt()
        {
            var area = AreaOf([.. Patches(18, 19, 4, 3, 3), (22, 20, 2.5), (17, 20, 1)]);

            (area.Score, area.ReachesTheEdge).Should().Be((3, false));
            HasTheMiddleOf(area, 18, 20).Should().BeTrue();
            HasTheMiddleOf(area, 21, 20).Should().BeTrue();
            HasTheMiddleOf(area, 22, 20).Should().BeTrue();
            HasTheMiddleOf(area, 17, 20).Should().BeFalse();
            HasTheMiddleOf(area, 20, 18).Should().BeFalse();
            area.Cells.Should().BeInRange(12 * 12 * 3 / 4, 13 * 13);
        }

        // 60% of the best one's score, and if that's low too, 0.3
        [TestCase(3, 1.9, true)]
        [TestCase(3, 1.7, false)]
        [TestCase(0.4, 0.35, true)]
        [TestCase(0.4, 0.25, false)]
        public void ThoseThatLookMuchLessLikeAnEyeDont(double best, double score, bool belong)
        {
            var area = AreaOf(Large, score - 0.1, [.. Patches(15, 15, 11, 11, score), (20, 20, best)]);

            HasTheMiddleOf(area, 17, 20).Should().Be(belong);
        }

        // Another eye in the look, or the tip of the beak
        [Test]
        public void ThoseNotJoinedToItDont()
        {
            var area = AreaOf([.. Patches(18, 19, 3, 3, 3), .. Patches(26, 19, 3, 3, 2.9)]);

            HasTheMiddleOf(area, 19, 20).Should().BeTrue();
            HasTheMiddleOf(area, 27, 20).Should().BeFalse();
        }

        // As the eye itself is looked for
        [Test]
        public void ItsTheEyeNearTheHeadsMiddle()
        {
            var area = AreaOf([.. Patches(35, 19, 3, 3, 4), .. Patches(19, 20, 3, 3, 3), .. Patches(2, 19, 3, 3, 4)]);

            area.Score.Should().Be(3);
            HasTheMiddleOf(area, 20, 21).Should().BeTrue();
        }

        // The dark eye is 10 pixels to the right and 6 down of the patches, which go beyond it on two sides and end before it on the others
        [Test]
        public void ItsEdgeIsWhereTheColoursChange()
        {
            var eye = new Rectangle(Left + 16 * Patch + 11, Top + 17 * Patch + 7, 112, 84);

            var area = AreaOf(Scores(-0.5, Patches(16, 17, 8, 6, 2)), Large, (eye, new Rgb24(20, 15, 10)));

            (area.Left, area.Top).Should().Match<(int Left, int Top)>(at => Math.Abs(at.Left - eye.Left) <= 4 && Math.Abs(at.Top - eye.Top) <= 4);
            (area.Width, area.Height).Should().Match<(int Width, int Height)>(size => Math.Abs(size.Width - eye.Width) <= 8 && Math.Abs(size.Height - eye.Height) <= 8);
        }

        // The light in the eye and its white rim have other colours, but there's nothing else inside an eye
        [Test]
        public void WhatsInsideBelongsToItToo()
        {
            var eye = new Rectangle(Left + 16 * Patch, Top + 16 * Patch, 126, 126);

            var area = AreaOf(Scores(-0.5, [.. Patches(16, 16, 9, 9, 2), .. Patches(20, 20, 1, 1, -3)]), Large, (eye, new Rgb24(20, 15, 10)), (new Rectangle(LookX - 6, LookY - 6, 12, 12), new Rgb24(255, 255, 255)));

            area.Contains(LookX, LookY).Should().BeTrue();
            area.Rows.Should().OnlyContain(row => !row.Trim('.').Contains('.'));
        }

        // The colours can take a part of the eye for what's around it, up to its middle
        [Test]
        public void ItHasNoDents()
        {
            var eye = new Rectangle(Left + 16 * Patch, Top + 16 * Patch, 126, 126);
            var dent = new Rectangle(LookX - 6, LookY - 20, eye.Right - LookX + 6, 40);

            var area = AreaOf(Scores(-0.5, [.. Patches(16, 16, 9, 9, 1.3), .. Patches(20, 19, 5, 3, -3), (18, 18, 2)]), Large, (eye, new Rgb24(20, 15, 10)), (dent, Feathers));

            area.Contains(LookX, LookY).Should().BeTrue();
            area.Contains(eye.Right - 5, LookY).Should().BeTrue();
            area.Width.Should().BeInRange(112, 134);
        }

        // Its spread leaves nothing of an eye that's one patch, in the middle of others that look much less like one
        [Test]
        public void AVerySmallEyeIsItsPatch()
        {
            var area = AreaOf(Large, -5, (20, 20, 2));

            area.Contains(LookX, LookY).Should().BeTrue();
            (area.Width, area.Height, area.Cells).Should().Match<(int Width, int Height, int Cells)>(size => size.Width >= 12 && size.Width <= 16 && size.Height >= 12 && size.Height <= 16 && size.Cells >= 9 && size.Cells <= 16);
        }

        // The look is wider than where the eye is looked for
        [TestCase(0, 19, 21, 3, true)]
        [TestCase(1, 19, 20, 3, false)]
        [TestCase(20, 19, 21, 3, true)]
        [TestCase(20, 19, 20, 3, false)]
        [TestCase(19, 0, 3, 21, true)]
        [TestCase(19, 1, 3, 20, false)]
        [TestCase(19, 20, 3, 21, true)]
        [TestCase(19, 20, 3, 20, false)]
        public void ItsToldIfItReachesTheEdgeOfTheLook(int column, int row, int across, int down, bool reaches) =>
            AreaOf(Patches(column, row, across, down, 3)).ReachesTheEdge.Should().Be(reaches);

        [Test]
        public void WhatTheLookDidntSeeDoesntBelongToIt()
        {
            var area = AreaOf(Patches(0, 0, 21, 21, 3));

            area.Left.Should().BeInRange(Left, Left + 8);
            area.Top.Should().BeInRange(Top, Top + 8);
        }

        // The photo ends 100 pixels to the right of the look's middle, or that far below it
        [TestCase(1100, 6000, 21, 3)]
        [TestCase(8000, 2100, 3, 21)]
        public void WhatsBeyondThePhotoDoesntMakeItALargeOne(int width, int height, int across, int down)
        {
            var scores = Scores(0.5, Patches(20, 20, across, down, 3));

            EyeArea.MiddleOfALargeOne(scores, LookX, LookY, AnimalHead.EyeReach, new Size(width, height)).Should().BeNull();
            EyeArea.MiddleOfALargeOne(scores, LookX, LookY, AnimalHead.EyeReach, Large).Should().NotBeNull();
        }

        // From 40% of the best one's score on, though those between 40% and 60% don't belong to it. In the middle of the look is 1000, 2000.
        [TestCase(0, 19, 21, 3, 1.3, 1000 - 10 * 14, 2000)]
        [TestCase(0, 19, 21, 3, 1.1, null, null)]
        [TestCase(1, 19, 20, 3, 1.3, null, null)]
        [TestCase(20, 19, 21, 3, 1.3, 1000 + 10 * 14, 2000)]
        [TestCase(19, 0, 3, 23, 1.3, 1000, 2000 - 9 * 14)]
        [TestCase(18, 18, 23, 23, 1.3, 1000 + 9 * 14, 2000 + 9 * 14)]
        public void ALargeOneIsLookedAtAgainFromItsMiddle(int column, int row, int across, int down, double score, int? x, int? y) =>
            EyeArea.MiddleOfALargeOne(Scores(0.5, [.. Patches(column, row, across, down, score), (20, 20, 3)]), LookX, LookY, AnimalHead.EyeReach, Large).Should().Be(x == null ? null : new Point(x.Value, y!.Value));

        // Its best patch is 112 pixels from the look's middle
        [TestCase(112, true)]
        [TestCase(111, false)]
        public void OnlyWhatsWithinTheReachCanBeIt(double reach, bool found)
        {
            var scores = Scores(-5, [(20, 20, 2), (28, 20, 4), .. Patches(29, 20, 12, 1, 3)]);

            var area = AreaOf(scores, reach, Large);

            (HasTheMiddleOf(area, 28, 20), HasTheMiddleOf(area, 20, 20), area.Score).Should().Be((found, !found, found ? 4 : 2));
            (EyeArea.MiddleOfALargeOne(scores, LookX, LookY, reach, Large) != null).Should().Be(found);
        }

        // The patches are at 958 to 1042 across and 1958 to 2042 down
        [TestCase(1002, 2100)]
        [TestCase(1100, 2002)]
        public void WhatsBeyondThePhotoDoesnt(int width, int height)
        {
            var area = AreaOf(new Size(width, height), -0.5, Patches(18, 18, 5, 5, 3));

            (area.Left + area.Width, area.Top + area.Height).Should().Match<(int Right, int Bottom)>(end => end.Right <= width + 2 && end.Bottom <= height + 2);
            (width < 1050 ? area.Left + area.Width - width : area.Top + area.Height - height).Should().BeInRange(-4, 2);
        }

        // Though there's another that isn't joined to it, of which the spread leaves more
        [Test]
        public void AVerySmallEyeIsItsPatchBesideALargerOneToo()
        {
            var area = AreaOf(Large, -5, [(20, 20, 2), .. Patches(26, 19, 3, 3, 1.9)]);

            area.Contains(LookX, LookY).Should().BeTrue();
            area.Width.Should().BeInRange(12, 16);
        }

        // The model can take what's beyond a small photo for the eye
        [Test]
        public void AnEyeBeyondThePhotoIsItsPatch() =>
            AreaOf(new Size(900, 600), -5, (20, 20, 2)).Contains(LookX, LookY).Should().BeTrue();

        // Its cells are at 1000 to 1004 and 1008 to 1012 across, and at 500 to 504 down
        [TestCase(1000, 500, true, 0)]
        [TestCase(1003.9, 503.9, true, 0)]
        [TestCase(999.9, 500, false, 0.1)]
        [TestCase(1000, 499.9, false, 0.1)]
        [TestCase(1012, 504, false, 0)]
        [TestCase(990, 502, false, 10)]
        [TestCase(1022, 502, false, 10)]
        [TestCase(1002, 495, false, 5)]
        [TestCase(1002, 509, false, 5)]
        [TestCase(1006, 502, false, 2)]
        [TestCase(1015, 508, false, 5)]
        public void ThePlaceOfTheNearestCellTellsHowFarItIs(double x, double y, bool isIn, double distance)
        {
            var area = new EyeArea(1000, 500, ["#.#"], 3, false);

            area.Contains(x, y).Should().Be(isIn);
            area.DistanceTo(x, y).Should().BeApproximately(distance, 1e-9);
        }

        // The cell in the middle has one on each side
        [Test]
        public void APlaceInTheMiddleIsInItToo()
        {
            var area = new EyeArea(1000, 500, ["###", "###", "###"], 3, false);

            area.DistanceTo(1006, 506).Should().Be(0);
            area.Distances()(1006, 515).Should().Be(3);
        }

        // As wide as a circle of 9 cells of 16 pixels
        [Test]
        public void ItsRadiusIsThatOfACircleAsLarge()
        {
            var area = new EyeArea(1000, 500, ["###.", "####", "..##"], 3, false);

            (area.Cells, area.Width, area.Height).Should().Be((9, 16, 12));
            (area.Radius * area.Radius * Math.PI).Should().BeApproximately(9 * 16, 1e-9);
        }

        // A pale one at the head's place, and what looks more like an eye from 140 pixels below it on, to beyond the look's edge
        [TestCase(100, true)]
        [TestCase(170, false)]
        public void TheOneOnTheHeadIsTaken(int headSize, bool atTheHead)
        {
            var folder = Path.Combine(tempFolderPath, "Model");
            TestAnimals.WriteModelFolder(TestPlatform, folder);
            using var model = AiModelSession.Open(TestPlatform, AiModel.Check(TestPlatform, folder));
            using var picture = TestAnimals.Picture(false, false, (new(680, 380, 40, 40), new Rgb24(255, 255, 150)), (new(680, 540, 40, 200), new Rgb24(255, 255, 255)));

            var area = EyeArea.Of(model, picture, 700, 400, headSize);

            (area.Contains(700, 400), area.Contains(700, 560)).Should().Be((atTheHead, !atTheHead));
        }

        // The head's close look isn't taken twice: the scores given count, here with the eye where the photo has none
        [Test]
        public void TheScoresOfALookTakenAlreadyCount()
        {
            var folder = Path.Combine(tempFolderPath, "Model");
            TestAnimals.WriteModelFolder(TestPlatform, folder);
            using var model = AiModelSession.Open(TestPlatform, AiModel.Check(TestPlatform, folder));
            using var picture = TestAnimals.Picture();
            var (x, y) = (TestAnimals.Eye.X + 20, TestAnimals.Eye.Y + 20);

            EyeArea.Of(model, picture, x, y, 200, model.EyeScoresOf(model.LookClosely(picture, x, y))).Should().BeEquivalentTo(EyeArea.Of(model, picture, x, y, 200));
            EyeArea.Of(model, picture, x, y, 200, Scores(-3, (28, 20, 2))).Contains(x + 8 * Patch, y).Should().BeTrue();
        }

        // An eye of 420 by 280 pixels, looked at from its left: the look ends 73 pixels before it does. In the middle of the second look is a dark pupil,
        // which doesn't look like an eye itself.
        [Test]
        public void TheRestOfALargeEyeIsLookedAtToo()
        {
            var eye = new Rectangle(560, 340, 420, 280);
            var folder = Path.Combine(tempFolderPath, "Model");
            TestAnimals.WriteModelFolder(TestPlatform, folder);
            using var model = AiModelSession.Open(TestPlatform, AiModel.Check(TestPlatform, folder));
            using var picture = TestAnimals.Picture(false, false, (eye, new Rgb24(255, 255, 255)), (new(700, 450, 66, 60), new Rgb24(0, 0, 0)));

            var area = EyeArea.Of(model, picture, 620, 480, 400);

            area.ReachesTheEdge.Should().BeFalse();
            new[] { area.Left - eye.Left, area.Top - eye.Top, area.Left + area.Width - eye.Right, area.Top + area.Height - eye.Bottom }.Should().OnlyContain(off => Math.Abs(off) <= 6);
            area.Cells.Should().BeGreaterThan(area.Rows.Length * area.Rows[0].Length * 95 / 100);
        }
    }
}
