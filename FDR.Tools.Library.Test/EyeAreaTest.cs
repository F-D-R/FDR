using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace FDR.Tools.Library.Test
{
    public class EyeAreaTest : TempFolderTestBase
    {
        private const int Across = 41;

        private static readonly Size Large = new(8000, 6000);

        // The close look's scores, -5 but for the ones given; the look is at 1000, 2000, so its corner at 713, 1713
        private static EyeArea AreaOf(params (int Column, int Row, double Score)[] some) => AreaOf(Large, some);

        private static EyeArea AreaOf(Size picture, params (int Column, int Row, double Score)[] some)
        {
            var scores = Enumerable.Repeat(-5.0, Across * Across).ToArray();
            foreach (var (column, row, score) in some) scores[row * Across + column] = score;
            return EyeArea.Of(scores, 1000, 2000, picture);
        }

        [Test]
        public void TheBlocksJoinedToTheBestOneBelongToIt()
        {
            var area = AreaOf((20, 20, 3), (21, 20, 2), (21, 21, 2.5), (22, 21, 1.5), (19, 20, 1.3), (20, 19, 1.4));

            area.Should().BeEquivalentTo(new EyeArea(713 + 19 * 14, 1713 + 19 * 14, [".#..", "###.", "..##"], 3, false));
            area.Blocks.Should().Be(6);
        }

        // 40% of the best one's score, and if that's low too, 0.3
        [TestCase(3, 1.21, true)]
        [TestCase(3, 1.19, false)]
        [TestCase(1, 0.41, true)]
        [TestCase(0.5, 0.31, true)]
        [TestCase(0.5, 0.29, false)]
        [TestCase(-1, -1.1, false)]
        public void ABlockThatLooksMuchLessLikeAnEyeDoesnt(double best, double score, bool belongs) =>
            AreaOf((20, 20, best), (21, 20, score)).Rows.Should().Equal(belongs ? "##" : "#");

        [Test]
        public void ABlockNotJoinedToItDoesnt() =>
            AreaOf((20, 20, 3), (21, 21, 2.9), (23, 20, 2.9), (20, 22, 2.9)).Rows.Should().Equal("#");

        // As the eye itself is looked for
        [Test]
        public void ItsTheEyeNearTheHeadsMiddle()
        {
            var area = AreaOf((36, 20, 4), (20, 21, 3), (3, 20, 4));

            (area.Left, area.Top, area.Score).Should().Be((993, 2007, 3));
        }

        // The look is wider than where the eye is looked for
        [Test]
        public void ItGoesOnUpToTheEdgeOfTheLook()
        {
            var row = Enumerable.Range(0, 21).Select(column => (column, 20, 3.0)).ToArray();

            AreaOf(row).Should().BeEquivalentTo(new { Left = 713, Rows = new[] { new string('#', 21) }, ReachesTheEdge = true });
            AreaOf(row[1..]).ReachesTheEdge.Should().BeFalse();
            AreaOf([.. Enumerable.Range(20, 21).Select(column => (column, 20, 3.0))]).ReachesTheEdge.Should().BeTrue();
            AreaOf([.. Enumerable.Range(0, 21).Select(down => (20, down, 3.0))]).ReachesTheEdge.Should().BeTrue();
            AreaOf([.. Enumerable.Range(20, 21).Select(down => (20, down, 3.0))]).ReachesTheEdge.Should().BeTrue();
        }

        // The block at the look's middle has its own middle at 1000, 2000
        [TestCase(1001, 2001, true)]
        [TestCase(1000, 2001, false)]
        [TestCase(1001, 2000, false)]
        public void WhatsBeyondThePhotoDoesnt(int width, int height, bool belongs)
        {
            var area = AreaOf(new Size(width, height), (19, 19, 3), (19, 20, 2), (20, 19, 2), (20, 20, 2));

            area.Rows.Should().Equal(belongs ? ["##", "##"] : width == 1000 ? ["#", "#"] : ["##"]);
        }

        [TestCase(713 + 19 * 14, 1713 + 19 * 14, false)]
        [TestCase(713 + 20 * 14, 1713 + 19 * 14, true)]
        [TestCase(713 + 21 * 14 - 0.1, 1713 + 20 * 14 - 0.1, true)]
        [TestCase(713 + 21 * 14, 1713 + 19 * 14, false)]
        [TestCase(713 + 19 * 14, 1713 + 20 * 14, true)]
        [TestCase(713 + 19 * 14 - 0.1, 1713 + 20 * 14, false)]
        [TestCase(713 + 20 * 14, 1713 + 19 * 14 - 0.1, false)]
        [TestCase(713 + 20 * 14, 1713 + 21 * 14, false)]
        public void APlaceIsInItIfItsInOneOfItsBlocks(double x, double y, bool isIn) =>
            AreaOf((20, 19, 3), (20, 20, 3), (19, 20, 3)).Contains(x, y).Should().Be(isIn);

        // Its blocks are at 1000 to 1014 and 1028 to 1042 across, and at 500 to 514 down
        [TestCase(1000, 500, 0)]
        [TestCase(1042, 514, 0)]
        [TestCase(990, 507, 10)]
        [TestCase(1052, 507, 10)]
        [TestCase(1007, 495, 5)]
        [TestCase(1007, 519, 5)]
        [TestCase(1021, 507, 7)]
        [TestCase(1045, 518, 5)]
        public void ThePlaceOfTheNearestBlockTellsHowFarItIs(double x, double y, double distance) =>
            new EyeArea(1000, 500, ["#.#"], 3, false).DistanceTo(x, y).Should().Be(distance);

        // An eye of 420 by 280 pixels, looked at from its left: the look ends 73 pixels before it does. The blocks are of its own places, so one more or
        // less on each side.
        [Test]
        public void TheRestOfALargeEyeIsLookedAtToo()
        {
            var folder = Path.Combine(tempFolderPath, "Model");
            TestAnimals.WriteModelFolder(TestPlatform, folder);
            using var model = AiModelSession.Open(TestPlatform, AiModel.Check(TestPlatform, folder));
            using var picture = TestAnimals.Picture(false, false, (new Rectangle(560, 340, 420, 280), new Rgb24(255, 255, 255)));

            var area = EyeArea.Of(model, picture, 620, 480);

            area.ReachesTheEdge.Should().BeFalse();
            area.Left.Should().BeInRange(546, 574);
            (area.Rows[0].Length * EyeArea.BlockSize).Should().BeInRange(406, 448);
            (area.Rows.Length * EyeArea.BlockSize).Should().BeInRange(266, 308);
            area.Blocks.Should().Be(area.Rows.Length * area.Rows[0].Length);

            // One that's seen whole stays where the first look found it
            var whole = EyeArea.Of(model, picture, 770, 480);
            whole.ReachesTheEdge.Should().BeFalse();
            ((whole.Left - (770 - 287)) % EyeArea.BlockSize, (whole.Top - (480 - 287)) % EyeArea.BlockSize).Should().Be((0, 0));
        }
    }
}
