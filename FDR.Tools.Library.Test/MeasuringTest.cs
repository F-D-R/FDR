using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using static FDR.Tools.Library.Test.TestCanonAutofocus;

namespace FDR.Tools.Library.Test
{
    // What's measured of a photo: the sharpness, the light and the detail at its AF place, the exposure, the shooting time and
    // the colour averages
    [TestFixture]
    public class MeasuringTest : TempFolderTestBase
    {
        private static readonly Exposure NoExposure = new(null, null, null, null);

        private static AutofocusPlace Tracking(int imageWidth, int imageHeight, TrackedPart part, AutofocusBox box) =>
            new(imageWidth, imageHeight, null, null, FocusMode.Continuous, part, DetectedSubject.Animal, box);

        private static AutofocusPlace EyeAt(int imageWidth, int imageHeight, int centreX, int centreY) =>
            Tracking(imageWidth, imageHeight, TrackedPart.Eye, new AutofocusBox(centreX, centreY, 40, 40));

        // Nothing tracked, the points in focus given, the AF area a small box at the picture's centre
        private static AutofocusPlace PointsInFocus(int imageWidth, int imageHeight, params AutofocusBox[] points) =>
            new(imageWidth, imageHeight, new AutofocusBox(imageWidth / 2, imageHeight / 2, 10, 10), "Whole Area AF", FocusMode.Single, TrackedPart.Nothing, DetectedSubject.Nothing, null, points);

        // Four parts of 200 columns, from 50 to 200 in the middle of each: a ramp over 3 pixels at 100, an ideal step at 300, a
        // ramp over 6 pixels at 500, and flat at 50 from 600; each part starts dark again, 100 pixels from the last one's middle
        private static byte FourEdges(int x, int y)
        {
            int offset = x % 200 - 100;
            return (x / 200) switch
            {
                0 => (byte)Math.Clamp(50 + 50 * (offset + 1), 50, 200),
                1 => offset < 0 ? (byte)50 : (byte)200,
                2 => (byte)Math.Clamp(50 + 25 * (offset + 1), 50, 200),
                _ => 50,
            };
        }

        private static AutofocusBox PointAt(int centreX, int centreY) => new(centreX, centreY, 100, 100);

        private static PhotoMeasures MeasureAt(Func<int, int, byte> brightness, int width, int height, AutofocusPlace place)
        {
            using var picture = TestPictures.Gray(width, height, brightness);
            return Measuring.MeasurePicture(picture, null, NoExposure, place, null, false);
        }

        // From 50 to 200 between columns 199 and 200
        private static byte Step(int x, int y) => x < 200 ? (byte)50 : (byte)200;

        // An ideal edge: the brightness changes by half of its rise a pixel on both of its sides, so there are 2 strong edges in a
        // row, 256 in 128 rows. Half of the light square is dark, so its median falls between; the Laplacian is ±150 beside the
        // edge, in 2 of the detail square's 192 columns.
        [Test]
        public void AnIdealEdgeMeasuresAHalf()
        {
            var measures = MeasureAt(Step, 400, 300, EyeAt(400, 300, 200, 150));

            measures.Sharpness!.WithoutDecidingEdges().Should().Be(new SharpnessMeasure(200, 150, 0.5, 256));
            measures.Light.Should().Be(new LightMeasure(125, 200, 0, 0));
            measures.Detail.Should().Be(234.4);
            (measures.Width, measures.Height).Should().Be((400, 300));
        }

        // An edge over more pixels: one over their number
        [TestCase(2, 0.5)]
        [TestCase(3, 0.3333)]
        [TestCase(4, 0.25)]
        [TestCase(5, 0.2)]
        [TestCase(6, 0.1667)]
        public void AnEdgeMeasuresByThePixelsItTakes(int pixels, double steepness)
        {
            var measures = MeasureAt((x, y) => (byte)Math.Clamp((int)Math.Round(50 + 150.0 / pixels * (x - 199)), 50, 200), 400, 300, EyeAt(400, 300, 200, 150));

            measures.Sharpness!.Steepness.Should().Be(steepness);
        }

        // The noise makes single pixels of an edge steeper: here the edge is over 3 pixels, but cut to the pixel in every fifth row,
        // so it's a half there, and beside it a little over a third, as the port measures it
        [Test]
        public void ASingleSteepPixelOfAnEdgeDoesntCount()
        {
            var measures = MeasureAt((x, y) => y % 5 == 0 ? (x < 201 ? (byte)50 : (byte)200) : (byte)Math.Clamp(50 + 50 * (x - 199), 50, 200), 400, 300, EyeAt(400, 300, 200, 150));

            measures.Sharpness!.Steepness.Should().Be(0.3727);
        }

        // Where nothing changes there's no edge, though one is near: a dark disk on an even ground has such pixels all around its
        // rim, and measured 0 with them
        [Test]
        public void EvenPixelsBesideAnEdgeArentEdges()
        {
            var measures = MeasureAt((x, y) => Disk(x, y, 40), 400, 300, EyeAt(400, 300, 200, 150));

            measures.Sharpness!.WithoutDecidingEdges().Should().Be(new SharpnessMeasure(200, 150, 0.5628, 292));
        }

        // Dark, around the picture's centre, a pixel on its rim by the share of it inside
        private static byte Disk(int x, int y, int radius)
        {
            int inside = 0;
            for (int across = 0; across < 8; across++)
                for (int down = 0; down < 8; down++)
                    if (Math.Pow(x + (across + 0.5) / 8 - 200, 2) + Math.Pow(y + (down + 0.5) / 8 - 150, 2) <= radius * radius) inside++;
            return (byte)Math.Round(200 - 150 * inside / 64.0);
        }

        // Against plain Python ports, written apart from the program (the light's and the detail's of the prototype), on a picture of
        // coloured blocks of 3 pixels: the same values at its centre, and at two corners, where the squares are moved in
        [TestCase(150, 100, 0.4898, 7133, 150, 100, 128, 202, 0.0688, 0.0135, 17781.0)]
        [TestCase(20, 30, 0.4826, 7081, 71, 71, 128, 203, 0.0706, 0.0142, 17653.4)]
        [TestCase(290, 195, 0.4871, 7109, 229, 129, 128, 201, 0.0691, 0.0125, 17822.2)]
        public void TheMeasuresAreThePorts(int centreX, int centreY, double steepness, int strongEdges, int measuredX, int measuredY, double median, double brightestTenth, double burnt, double dark, double detail)
        {
            using var picture = new Image<Rgb24>(300, 200);
            for (int y = 0; y < 200; y++)
                for (int x = 0; x < 300; x++)
                {
                    long hash = (x / 3 * 73856093L) ^ (y / 3 * 19349663L);
                    picture[x, y] = new Rgb24((byte)((hash >> 4) & 255), (byte)((hash >> 12) & 255), (byte)((hash >> 20) & 255));
                }

            var measures = Measuring.MeasurePicture(picture, null, NoExposure, EyeAt(300, 200, centreX, centreY), null, false);

            measures.Sharpness!.WithoutDecidingEdges().Should().Be(new SharpnessMeasure(measuredX, measuredY, steepness, strongEdges));
            measures.Light.Should().Be(new LightMeasure(median, brightestTenth, burnt, dark));
            measures.Detail.Should().Be(detail);
        }

        // The edges are measured by their direction, and the average of the directions is the photo's: with an edge of another direction
        // and softness in each quarter, over 2, 3, 4 and 6 pixels, and those where the quarters meet, as the port measures it, 0.5
        // without the directions
        [Test]
        public void TheDirectionsAreAveraged()
        {
            static byte FourDirections(int x, int y)
            {
                double across = x < 200 ? x - 168 : x - 232, down = y < 150 ? y - 118 : y - 182;
                var (distance, pixels) = (x < 200, y < 150) switch
                {
                    (true, true) => (across, 2),
                    (false, true) => (down, 3),
                    (true, false) => ((across + down) / Math.Sqrt(2), 4),
                    _ => ((across - down) / Math.Sqrt(2), 6),
                };
                return (byte)Math.Round(Math.Clamp(125 + 150.0 / pixels * distance, 50, 200));
            }

            MeasureAt(FourDirections, 400, 300, EyeAt(400, 300, 200, 150)).Sharpness!.WithoutDecidingEdges().Should().Be(new SharpnessMeasure(200, 150, 0.3551, 613));
        }

        // Motion blur leaves the edges along the movement sharp: a dark square whose sides across it are over 6 pixels, those along it
        // over 2, is halfway between the two, not as sharp as the sharp ones
        [Test]
        public void AMovementIsntHiddenByTheEdgesAlongIt()
        {
            static byte MovedSideways(int x, int y) =>
                (byte)Math.Round(200 - 150 * Math.Clamp((43 - Math.Abs(x - 200)) / 6.0, 0, 1) * Math.Clamp((41 - Math.Abs(y - 150)) / 2.0, 0, 1));

            MeasureAt(MovedSideways, 400, 300, EyeAt(400, 300, 200, 150)).Sharpness!.WithoutDecidingEdges().Should().Be(new SharpnessMeasure(200, 150, 0.3333, 936));
        }

        // The same on a curve: a round pupil moved sideways stays sharp only at its top and bottom, and the soft edges left and right of it count as
        // well, as the port measures it, in the square and in an eye's outline
        [TestCase(1, 0.5639, 164)]
        [TestCase(4, 0.4247, 190)]
        [TestCase(8, 0.2977, 230)]
        [TestCase(15, 0.2298, 464)]
        public void AMovementIsNoticedOnARoundEyeToo(int pixels, double steepness, int strongEdges)
        {
            byte Moved(int x, int y) => (byte)Math.Round(Enumerable.Range(0, pixels).Average(step => Disk(x + step - pixels / 2, y, 25)));

            MeasureAt(Moved, 400, 300, EyeAt(400, 300, 200, 150)).Sharpness!.WithoutDecidingEdges().Should().Be(new SharpnessMeasure(200, 150, steepness, strongEdges));
            InArea(Moved, Area(152, 102, SquareOf(24))).WithoutDecidingEdges().Should().Be(new SharpnessMeasure(200, 150, steepness, strongEdges));
        }

        // The ten at the limit of the steepest tenth, as many above it as below: an edge getting steeper from row to row, one pixel of it in each
        [Test]
        public void TheSteepnessIsOfTenEdgesAtTheLimitOfTheSteepestTenth()
        {
            var sharpness = MeasureAt((x, y) => (byte)Math.Round(125 + 75 * Math.Tanh((x - 200) / (0.8 + 4 * (300 - y) / 300.0))), 400, 300, EyeAt(400, 300, 200, 150)).Sharpness!;

            sharpness.WithoutDecidingEdges().Should().Be(new SharpnessMeasure(200, 150, 0.2223, 128));
            sharpness.DecidingEdges!.Select(edge => (edge.X, edge.Direction)).Should().HaveCount(10).And.AllBeEquivalentTo((200, 0));
            sharpness.DecidingEdges!.Select(edge => edge.Y).Should().BeEquivalentTo(Enumerable.Range(196, 10));
            sharpness.DecidingEdges!.Select(edge => edge.Steepness).Should().Equal(0.2162, 0.2162, 0.2162, 0.223, 0.223, 0.223, 0.223, 0.223, 0.2297, 0.2297);
        }

        // Of each direction up to ten, and the average of the directions' averages is the steepness, so it can be told from what's kept
        [Test]
        public void TheSteepnessIsTheAverageOfTheDecidingEdgesByTheirDirections()
        {
            byte Uneven(int x, int y) => (byte)Math.Round(Enumerable.Range(0, 8).Average(step => Disk(x + step - 4, y, 40)));

            foreach (var sharpness in new[] { MeasureAt(Uneven, 400, 300, EyeAt(400, 300, 200, 150)).Sharpness!, InArea(Uneven, Area(152, 102, SquareOf(24))) })
            {
                var directions = sharpness.DecidingEdges!.GroupBy(edge => edge.Direction).ToList();
                directions.Select(direction => direction.Key).Should().BeEquivalentTo([0, 1, 2, 3]);
                directions.Should().OnlyContain(direction => direction.Count() > 1 && direction.Count() <= 10);
                directions.Average(direction => direction.Average(edge => edge.Steepness)).Should().BeApproximately(sharpness.Steepness!.Value, 0.0001);
                sharpness.DecidingEdges!.Should().OnlyContain(edge => Math.Abs(Math.Sqrt(Math.Pow(edge.X - 200, 2) + Math.Pow(edge.Y - 150, 2)) - 40) < 6);
            }
        }

        // A direction counts from 6 edges on: beside a soft bar, over 6 pixels, a sharp line reaching into the square by 6 edges and by 5
        [TestCase(258, 0.3333)]
        [TestCase(259, 0.1667)]
        public void ADirectionOfFewerThan6EdgesIsLeftOut(int lineFrom, double steepness)
        {
            byte BarAndLine(int x, int y) => x >= 230 ? (x >= lineFrom && y == 213 ? (byte)200 : (byte)50) : (byte)Math.Clamp(x < 190 ? 50 + 25 * (x - 159) : 200 - 25 * (x - 189), 50, 200);

            MeasureAt(BarAndLine, 400, 300, EyeAt(400, 300, 200, 150)).Sharpness!.Steepness.Should().Be(steepness);
        }

        // An edge counts from a rise of 24 on
        [Test]
        public void ARiseOf24IsEnoughForAnEdge()
        {
            var measures = MeasureAt((x, y) => x < 200 ? (byte)50 : (byte)74, 400, 300, EyeAt(400, 300, 200, 150));

            measures.Sharpness!.WithoutDecidingEdges().Should().Be(new SharpnessMeasure(200, 150, 0.5, 256));
        }

        // Flat, or with an edge too weak to be told from the noise: no steepness, no strong edges
        [TestCase(73)]
        [TestCase(50)]
        public void TooFewStrongEdgesGiveNoSteepness(int bright)
        {
            var measures = MeasureAt((x, y) => x < 200 ? (byte)50 : (byte)bright, 400, 300, EyeAt(400, 300, 200, 150));

            measures.Sharpness!.WithoutDecidingEdges().Should().Be(new SharpnessMeasure(200, 150, null, 0));
        }

        // A steepness takes 80 strong edges at least: a bright line reaching into the square by 40 pixels, with an edge above and below it, and by 39
        [TestCase(225, 0.5, 80)]
        [TestCase(226, null, 78)]
        public void ASteepnessTakesAtLeast80StrongEdges(int lineFrom, double? steepness, int strongEdges)
        {
            var measures = MeasureAt((x, y) => x >= lineFrom && y == 210 ? (byte)200 : (byte)50, 400, 300, EyeAt(400, 300, 200, 150));

            measures.Sharpness!.WithoutDecidingEdges().Should().Be(new SharpnessMeasure(200, 150, steepness, strongEdges));
            (measures.Sharpness.DecidingEdges != null).Should().Be(steepness != null);
        }

        // The box is in the camera's pixels, twice the picture's here; the square at an edge of the picture is moved in, as the
        // prototype's was, and so is its centre
        [TestCase(800, 600, 400, 300, 200, 150)]
        [TestCase(400, 300, 10, 150, 71, 150)]
        [TestCase(400, 300, 395, 299, 329, 229)]
        public void TheSquareIsInThePicturesPixelsAndInsideIt(int imageWidth, int imageHeight, int centreX, int centreY, int measuredX, int measuredY)
        {
            var measures = MeasureAt((x, y) => x < measuredX ? (byte)50 : (byte)200, 400, 300, EyeAt(imageWidth, imageHeight, centreX, centreY));

            measures.Sharpness!.WithoutDecidingEdges().Should().Be(new SharpnessMeasure(measuredX, measuredY, 0.5, 256));
        }

        // A face, a head or a body is measured at its sharpest spot, the square moved across its box in steps of 32 pixels: here
        // where the ideal edge at column 500 is, not the soft one at 300, the first such square of the rows from the top. The
        // light and the detail around it, the dark beyond the edge taking 52 of the 192 columns, as the prototype's port measures
        // them; at the box's centre there's nothing dark.
        [TestCase("Face")]
        [TestCase("Head")]
        [TestCase("Body")]
        public void AFaceHeadOrBodyIsMeasuredAtItsSharpestSpot(string part)
        {
            byte TwoEdges(int x, int y) => x < 300 ? (byte)50 : x < 306 ? (byte)(50 + 25 * (x - 299)) : x < 500 ? (byte)200 : (byte)10;

            var measures = MeasureAt(TwoEdges, 800, 400, Tracking(800, 400, Enum.Parse<TrackedPart>(part), new AutofocusBox(400, 200, 400, 200)));

            measures.Sharpness!.WithoutDecidingEdges().Should().Be(new SharpnessMeasure(456, 164, 0.5, 256));
            measures.Light.Should().Be(new LightMeasure(200, 200, 0, 0.2708));
            measures.Detail.Should().Be(376.0);
        }

        // An eye is measured in the square at its centre, as calibrated, though its box is larger and holds a sharper spot
        [Test]
        public void AnEyeIsMeasuredAtItsCentreThoughItsBoxIsLarge()
        {
            byte TwoEdges(int x, int y) => x < 300 ? (byte)50 : x < 306 ? (byte)(50 + 25 * (x - 299)) : x < 500 ? (byte)200 : (byte)50;

            var measures = MeasureAt(TwoEdges, 800, 400, Tracking(800, 400, TrackedPart.Eye, new AutofocusBox(330, 200, 400, 200)));

            measures.Sharpness!.Steepness.Should().Be(0.1667);
            (measures.Sharpness.CentreX, measures.Sharpness.CentreY).Should().Be((330, 200));
        }

        // With no strong edges anywhere in it, the square at the box's centre, without a steepness
        [Test]
        public void ABoxWithoutEdgesIsMeasuredAtItsCentre()
        {
            var measures = MeasureAt((x, y) => 120, 800, 400, Tracking(800, 400, TrackedPart.Body, new AutofocusBox(400, 200, 400, 200)));

            measures.Sharpness!.WithoutDecidingEdges().Should().Be(new SharpnessMeasure(400, 200, null, 0));
        }

        // A box a little larger than a square across has its squares 7 pixels before its centre, so the square at its centre, its
        // light and its detail lie partly beyond theirs, across and, unless it's tall, down too: a gentle slope without strong
        // edges, 99 at the centre
        [TestCase(142, 100)]
        [TestCase(142, 142)]
        [TestCase(142, 300)]
        public void ABoxALittleLargerThanASquareWithoutEdgesIsMeasuredAtItsCentre(int width, int height)
        {
            var measures = MeasureAt((x, y) => (byte)(x / 4 + y / 4), 400, 400, Tracking(400, 400, TrackedPart.Face, new AutofocusBox(200, 200, width, height)));

            measures.Sharpness!.WithoutDecidingEdges().Should().Be(new SharpnessMeasure(200, 200, null, 0));
            measures.Light.Should().Be(new LightMeasure(99, 126, 0, 0));
            measures.Detail.Should().Be(1.0);
        }

        // The square at such a box's centre counts the strong edges beyond its only square's too: those of a bright line starting 60
        // pixels on from the centre, 10 as the port counts them; the box turned upright with the line
        [TestCase(142, 100)]
        [TestCase(100, 142)]
        public void TheSquareAtABoxsCentreCountsItsOwnStrongEdges(int width, int height)
        {
            byte BrightLine(int x, int y) => (width > height ? x >= 260 && y == 260 : y >= 260 && x == 260) ? (byte)200 : (byte)50;

            var measures = MeasureAt(BrightLine, 400, 400, Tracking(400, 400, TrackedPart.Face, new AutofocusBox(200, 200, width, height)));

            measures.Sharpness!.WithoutDecidingEdges().Should().Be(new SharpnessMeasure(200, 200, null, 10));
        }

        // Nothing tracked, the AF area is measured at its centre, though it's large
        [Test]
        public void TheAfAreaAloneIsMeasuredAtItsCentre()
        {
            var place = new AutofocusPlace(400, 300, new AutofocusBox(210, 150, 300, 200), "Whole area AF", FocusMode.Continuous, TrackedPart.Nothing, DetectedSubject.Nothing, null);

            var measures = MeasureAt(Step, 400, 300, place);

            measures.Sharpness!.WithoutDecidingEdges().Should().Be(new SharpnessMeasure(210, 150, 0.5, 256));
            measures.Points.Should().BeNull();
        }

        // Nothing tracked, the AF points in focus are measured, each in its square: the median of the sharpest three of enough
        // strong edges, the flat one left out (a third the ramp over 3 pixels); the light and the
        // detail around that one, the middle square, its ramp at its middle
        [Test]
        public void ThePointsInFocusAreMeasuredByTheMedianOfTheSharpestThree()
        {
            var measures = MeasureAt(FourEdges, 800, 300, PointsInFocus(800, 300, PointAt(700, 150), PointAt(500, 150), PointAt(100, 150), PointAt(300, 150)));

            measures.Sharpness!.WithoutDecidingEdges().Should().Be(new SharpnessMeasure(100, 150, 0.3333, 256));
            measures.Points.Should().BeEquivalentTo(new PointsMeasure(4, 4, [new(300, 150, 0.5, 256), new(100, 150, 0.3333, 256), new(500, 150, 0.1667, 640)]), options => options.WithStrictOrdering());
            measures.Sharpness.DecidingEdges.Should().HaveCount(10).And.OnlyContain(edge => Math.Abs(edge.X - 100) < 3);
            measures.Light.Should().Be(new LightMeasure(75, 200, 0, 0));
            measures.Detail.Should().Be(26.0);
        }

        // With two squares of enough strong edges their average, the light and the detail around the softer one; with one its own
        [Test]
        public void WithTwoSquaresOfEnoughEdgesTheirAverageWithOneItsOwn()
        {
            var two = MeasureAt(FourEdges, 800, 300, PointsInFocus(800, 300, PointAt(300, 150), PointAt(700, 150), PointAt(500, 150)));
            var one = MeasureAt(FourEdges, 800, 300, PointsInFocus(800, 300, PointAt(700, 150), PointAt(300, 150)));

            two.Sharpness!.WithoutDecidingEdges().Should().Be(new SharpnessMeasure(500, 150, Math.Round((0.5 + 0.1667) / 2, 4), 640));
            two.Points.Should().BeEquivalentTo(new PointsMeasure(3, 3, [new(300, 150, 0.5, 256), new(500, 150, 0.1667, 640)]), options => options.WithStrictOrdering());
            two.Sharpness.DecidingEdges.Should().HaveCount(20).And.Contain(edge => Math.Abs(edge.X - 300) < 3).And.Contain(edge => Math.Abs(edge.X - 500) < 5);
            (two.Light, two.Detail).Should().Be((new LightMeasure(62.5, 200, 0, 0), 6.5));
            one.Sharpness!.WithoutDecidingEdges().Should().Be(new SharpnessMeasure(300, 150, 0.5, 256));
            one.Points.Should().BeEquivalentTo(new PointsMeasure(2, 2, [new(300, 150, 0.5, 256)]));
        }

        // With no square of enough strong edges, no steepness, at the square of the most: those of a bright line's end 60 rows below a
        // square's centre, 10 as the port counts them, though the flat one is the first
        [Test]
        public void WithNoSquareOfEnoughEdgesTheOneOfTheMostWithoutSteepness()
        {
            var measures = MeasureAt((x, y) => x >= 260 && x < 400 && y == 210 ? (byte)200 : (byte)50, 800, 300, PointsInFocus(800, 300, PointAt(650, 150), PointAt(200, 150)));

            measures.Sharpness!.WithoutDecidingEdges().Should().Be(new SharpnessMeasure(200, 150, null, 10));
            measures.Points.Should().BeEquivalentTo(new PointsMeasure(2, 2, []));
        }

        // A point of two squares or more across or down is split into as many as fit, spread evenly, e.g. a zone of 568×569 into 4
        // by 4, the ideal edge at column 613 in four of them, the middle of the first three from the top the sharpness's; points of
        // 256 and 180 pixels, flat, have 2 and 1 across and down
        [Test]
        public void APointOfTwoSquaresOrMoreIsSplitIntoSquares()
        {
            var place = PointsInFocus(1400, 800, new AutofocusBox(400, 400, 568, 569), new AutofocusBox(1000, 200, 256, 256), new AutofocusBox(1000, 600, 180, 173));

            var measures = MeasureAt((x, y) => x < 613 ? (byte)50 : (byte)200, 1400, 800, place);

            measures.Sharpness!.WithoutDecidingEdges().Should().Be(new SharpnessMeasure(613, 329, 0.5, 256));
            measures.Points.Should().BeEquivalentTo(new PointsMeasure(3, 21, [new(613, 187, 0.5, 256), new(613, 329, 0.5, 256), new(613, 471, 0.5, 256)]), options => options.WithStrictOrdering());
        }

        // A tracked eye, face or head is measured at its box though points are in focus; with the tracking not recorded the points
        // are; with none in focus, or none recorded, the AF area at its centre
        [Test]
        public void ThePointsInFocusAreMeasuredOnlyWithNothingTracked()
        {
            var points = new[] { PointAt(300, 150) };
            var eye = new AutofocusPlace(800, 300, new AutofocusBox(400, 150, 10, 10), null, FocusMode.Continuous, TrackedPart.Eye, DetectedSubject.Animal, new AutofocusBox(500, 150, 40, 40), points);
            var notRecorded = new AutofocusPlace(800, 300, new AutofocusBox(400, 150, 10, 10), null, FocusMode.Continuous, TrackedPart.NotRecorded, DetectedSubject.NotRecorded, null, points);

            var atEye = MeasureAt(FourEdges, 800, 300, eye);
            var atPoints = MeasureAt(FourEdges, 800, 300, notRecorded);
            var noneInFocus = MeasureAt(FourEdges, 800, 300, PointsInFocus(800, 300) with { Area = new AutofocusBox(500, 150, 10, 10) });
            var noneRecorded = MeasureAt(FourEdges, 800, 300, notRecorded with { Area = new AutofocusBox(500, 150, 10, 10), PointsInFocus = null });

            (atEye.Sharpness!.WithoutDecidingEdges(), atEye.Points).Should().Be((new SharpnessMeasure(500, 150, 0.1667, 640), (PointsMeasure?)null));
            atPoints.Sharpness!.WithoutDecidingEdges().Should().Be(new SharpnessMeasure(300, 150, 0.5, 256));
            atPoints.Points.Should().NotBeNull();
            (noneInFocus.Sharpness!.WithoutDecidingEdges(), noneInFocus.Points).Should().Be((new SharpnessMeasure(500, 150, 0.1667, 640), (PointsMeasure?)null));
            (noneRecorded.Sharpness!.WithoutDecidingEdges(), noneRecorded.Points).Should().Be((new SharpnessMeasure(500, 150, 0.1667, 640), (PointsMeasure?)null));
        }

        // A picture of more rows than the calibration's is measured as the picture scaled down to that many, bicubic, part by part:
        // the same measures as on the whole picture scaled, at the eye, at a face's sharpest spot and at the points in focus, the
        // places in its own pixels. Coloured blocks of 3 pixels, so the scaling mixes them.
        [Test]
        public void APictureOfMoreRowsThanTheCalibrationsIsMeasuredScaledDown()
        {
            int width = 600, height = 2 * Measuring.ReferenceHeight;
            using var picture = new Image<Rgb24>(width, height);
            picture.ProcessPixelRows(accessor =>
            {
                for (int y = 0; y < height; y++)
                {
                    var row = accessor.GetRowSpan(y);
                    for (int x = 0; x < width; x++)
                    {
                        long hash = (x / 3 * 73856093L) ^ (y / 3 * 19349663L);
                        row[x] = new Rgb24((byte)((hash >> 4) & 255), (byte)((hash >> 12) & 255), (byte)((hash >> 20) & 255));
                    }
                }
            });
            using var scaled = picture.Clone(context => context.Resize(width / 2, height / 2, KnownResamplers.Bicubic));
            AutofocusPlace[] places = [Tracking(width, height, TrackedPart.Eye, new AutofocusBox(300, 5000, 80, 80)),
                Tracking(width, height, TrackedPart.Face, new AutofocusBox(310, 8000, 500, 420)),
                PointsInFocus(width, height, new AutofocusBox(100, 400, 180, 173), new AutofocusBox(500, 10800, 568, 569), new AutofocusBox(250, 3000, 360, 360))];

            foreach (var place in places)
            {
                var measures = Measuring.MeasurePicture(picture, null, NoExposure, place, null, false);
                var expected = Measuring.MeasurePicture(scaled, null, NoExposure, place, null, false);

                (measures.Width, measures.Height).Should().Be((width, height));
                measures.Sharpness.Should().BeEquivalentTo(InTwiceAsLarge(expected.Sharpness!), options => options.WithStrictOrdering());
                measures.Sharpness!.Steepness.Should().NotBeNull();
                (measures.Light, measures.Detail).Should().Be((expected.Light, expected.Detail));
                measures.Points?.Sharpest.Should().Equal(expected.Points!.Sharpest.Select(InTwiceAsLarge));
            }
        }

        // A pixel is two across and two down there, and its middle the second of them
        private static SharpnessMeasure InTwiceAsLarge(SharpnessMeasure measured) => measured with
        {
            CentreX = 2 * measured.CentreX,
            CentreY = 2 * measured.CentreY,
            DecidingEdges = measured.DecidingEdges?.Select(edge => edge with { X = 2 * edge.X + 1, Y = 2 * edge.Y + 1 }).ToArray()
        };

        // The square told for a place is the one measured, moved in at the picture's edges: an edge just inside each of its sides counts,
        // one just outside doesn't
        [TestCase(200, 150, 136, 86)]
        [TestCase(10, 295, 7, 165)]
        [TestCase(395, 10, 265, 7)]
        public void TheSquareAtAPlaceIsTheOneMeasured(int x, int y, int left, int top)
        {
            int EdgesOf(int firstBright, bool isAcross) => MeasureAt((atX, atY) => (isAcross ? atX : atY) < firstBright ? (byte)50 : (byte)200, 400, 300, EyeAt(400, 300, x, y)).Sharpness!.StrongEdges;

            Measuring.SquareAt(x, y, new Size(400, 300), RotateMode.None).Should().Be(new RectangleF(left, top, 128, 128));

            foreach (var (start, isAcross) in new[] { (left, true), (top, false) })
            {
                EdgesOf(start - 2, isAcross).Should().Be(0);
                EdgesOf(start + 2, isAcross).Should().BePositive();
                EdgesOf(start + 128 - 2, isAcross).Should().BePositive();
                EdgesOf(start + 128 + 2, isAcross).Should().Be(0);
            }
        }

        // Soft around the place, over 5 pixels, and a sharp edge 30 pixels beside it, which decides in the square
        private static byte SoftBesideSharp(int x, int y) => x >= 230 ? (byte)50 : (byte)Math.Clamp(50 + 30 * (x - 199), 50, 200);

        private static EyeArea Area(int left, int top, params string[] rows) => new(left, top, rows, 3, false);

        private static SharpnessMeasure InArea(Func<int, int, byte> brightness, EyeArea area, int leastEdges = 3)
        {
            using var picture = TestPictures.Gray(400, 300, brightness);
            return Measuring.InArea(picture, area, [0], leastEdges, RotateMode.None).Single();
        }

        [Test]
        public void TheEdgesInTheAreaDecide()
        {
            MeasureAt(SoftBesideSharp, 400, 300, EyeAt(400, 300, 200, 150)).Sharpness!.Steepness.Should().BeGreaterThan(0.4);

            InArea(SoftBesideSharp, Area(182, 130, SquareOf(10))).Steepness.Should().Be(0.2);
            InArea(SoftBesideSharp, Area(210, 130, SquareOf(10))).Steepness.Should().Be(0.5);
        }

        private static string[] SquareOf(int cells) => [.. Enumerable.Repeat(new string('#', cells), cells)];

        // Of any shape, cell by cell. The edges are at the columns 199 and 200, so 8 in a cell with both, and the middle is that of the whole. They take a
        // direction of at least 6.
        [TestCase(198, 100, 8, "#")]
        [TestCase(200, 100, 4, "#")]
        [TestCase(201, 100, 0, "#")]
        [TestCase(198, 100, 16, "#", ".", "#")]
        [TestCase(194, 100, 24, "##", ".#", "#.", ".#")]
        [TestCase(194, 100, 0, "#.")]
        [TestCase(198, 285, 16, "#", "#")]
        [TestCase(198, 294, 0, "#")]
        [TestCase(198, 400, 0, "#")]
        [TestCase(-100, 100, 0, "#")]
        public void OnlyTheEdgesInTheAreaCount(int left, int top, int strongEdges, params string[] rows)
        {
            var measured = InArea(Step, Area(left, top, rows));

            (measured.StrongEdges, measured.Steepness).Should().Be((strongEdges, strongEdges >= 6 ? 0.5 : (double?)null));
            (measured.CentreX, measured.CentreY).Should().Be((left + rows[0].Length * 2, top + rows.Length * 2));
        }

        // Of 7 x 7 cells, a circle as large has a radius of 15.8 pixels, and the edges' pixels end 20 pixels to the right of the area
        [Test]
        public void TheEdgesAroundTheAreaCountUpToAPartOfItsRadius()
        {
            using var picture = TestPictures.Gray(400, 300, Step);
            var area = Area(199 - 20 - 28, 100, [.. Enumerable.Repeat("#######", 7)]);

            var measured = Measuring.InArea(picture, area, [0, 100, 130, 200, 1000], 3, RotateMode.None);

            // Above and below, it's measured from the corners. Ten times the radius is up to the picture's top, where the edges start 7 pixels in, and down to 285.
            var most = area.Radius * 1.3;
            int BesideTheArea(double across) => across > most ? 0 : 28 + 2 * (int)Math.Round(Math.Sqrt(most * most - across * across));
            measured.Select(at => at.StrongEdges).Take(3).Should().Equal(0, 0, BesideTheArea(20.5) + BesideTheArea(21.5));
            measured[3].StrongEdges.Should().BeGreaterThan(measured[2].StrongEdges);
            measured[4].StrongEdges.Should().Be(2 * (285 - 7));
            measured.Select(at => at.Steepness).Should().Equal(null, null, 0.5, 0.5, 0.5);
            measured.Should().OnlyContain(at => at.CentreX == 199 - 20 - 14 && at.CentreY == 114);
        }

        [Test]
        public void TheAreaNeedsAsManyEdgesAsAskedFor()
        {
            InArea(Step, Area(198, 100, "#"), 8).Steepness.Should().Be(0.5);
            InArea(Step, Area(198, 100, "#"), 9).Should().Be(new SharpnessMeasure(200, 102, null, 8));
        }

        // Each of these cells has 8
        [TestCase(2, null)]
        [TestCase(3, 0.5)]
        public void AnEyeTakesAtLeast20StrongEdges(int cells, double? steepness) =>
            InArea(Step, Area(198, 100, [.. Enumerable.Repeat("#", cells)]), Measuring.LeastEdgesOfAnEye).Steepness.Should().Be(steepness);

        [Test]
        public void OnlyTheEdgesBesideBurntOutLightDontCount() =>
            InArea((x, y) => x < 200 ? (byte)50 : x < 204 || y < 150 ? (byte)200 : (byte)250, Area(198, 100, [.. Enumerable.Repeat("#", 28)])).StrongEdges.Should().Be(2 * 45);

        [Test]
        public void TheAreaIsFoundInATurnedPictureToo([Values] RotateMode turn)
        {
            using var picture = TestPictures.Gray(400, 300, (x, y) => (byte)(x < 100 || y < 90 ? 50 : 180));
            var area = Area(80, 80, "##########.", ".##########", ".##########", ".......####");
            var upright = Measuring.InArea(picture, area, [0, 50], 3, RotateMode.None);
            upright.Should().OnlyContain(at => at.StrongEdges > 20);
            upright[1].StrongEdges.Should().BeGreaterThan(upright[0].StrongEdges);

            picture.Mutate(context => context.Rotate((RotateMode)((360 - (int)turn) % 360)));
            var turned = Measuring.InArea(picture, area, [0, 50], 3, turn);

            turned.Select(at => (at.Steepness, at.StrongEdges)).Should().Equal(upright.Select(at => (at.Steepness, at.StrongEdges)));
        }

        [Test]
        public void TheAreaOfALargerPictureIsMeasuredScaledDown()
        {
            int width = 600, height = 2 * Measuring.ReferenceHeight;
            using var picture = TestPictures.Gray(width, height, (x, y) => (byte)((((x / 3 * 73856093L) ^ (y / 3 * 19349663L)) >> 4) & 127));
            using var scaled = picture.Clone(context => context.Resize(width / 2, height / 2, KnownResamplers.Bicubic));

            var expected = Measuring.InArea(scaled, Area(140, 4000, "####", "####"), [0, 100], 3, RotateMode.None);

            expected.Should().OnlyContain(at => at.StrongEdges > 0);
            expected[1].StrongEdges.Should().BeGreaterThan(expected[0].StrongEdges);
            Measuring.InArea(picture, Area(280, 8000, [.. Enumerable.Repeat("########", 4)]), [0, 100], 3, RotateMode.None).Should().BeEquivalentTo(expected.Select(InTwiceAsLarge), options => options.WithStrictOrdering());
        }

        // Light that's burnt out is cut off in the picture, so its edge looks steep even if it's soft. The edges are at the columns 199 and 200, 20 in each,
        // and see 5 pixels far.
        [TestCase(200, 249, 40)]
        [TestCase(200, 250, 0)]
        [TestCase(204, 250, 0)]
        [TestCase(205, 250, 20)]
        [TestCase(206, 250, 40)]
        public void TheEdgesBesideBurntOutLightDontCount(int brightFrom, int bright, int strongEdges)
        {
            byte Lit(int place) => place < 200 ? (byte)50 : place < brightFrom ? (byte)200 : (byte)bright;

            // The light on each side of the edge
            var around = Area(190, 140, SquareOf(5));
            InArea((x, y) => Lit(x), around).StrongEdges.Should().Be(strongEdges);
            InArea((x, y) => Lit(399 - x), around).StrongEdges.Should().Be(strongEdges);
            InArea((x, y) => Lit(y + 50), around).StrongEdges.Should().Be(strongEdges);
            InArea((x, y) => Lit(349 - y), around).StrongEdges.Should().Be(strongEdges);
        }

        // A picture is scaled by its rows before it was turned
        [TestCase(1000, 2, RotateMode.None, 256)]
        [TestCase(1000, 2, RotateMode.Rotate180, 256)]
        [TestCase(1000, 2, RotateMode.Rotate90, 128)]
        [TestCase(2, 1000, RotateMode.Rotate90, 256)]
        [TestCase(2, 1000, RotateMode.Rotate270, 256)]
        [TestCase(2, 1000, RotateMode.None, 128)]
        public void TheSquareOfALargerPictureIsLarger(int width, int height, RotateMode turn, int size)
        {
            // 2 stands for twice the calibration's rows
            var upright = new Size(width == 2 ? 2 * Measuring.ReferenceHeight : width, height == 2 ? 2 * Measuring.ReferenceHeight : height);

            Measuring.SquareAt(600, 400, upright, turn).Should().Be(new RectangleF(600 - size / 2, 400 - size / 2, size, size));
        }

        [Test]
        public void TheSquareOfALargerPictureIsMovedInToo() =>
            Measuring.SquareAt(995, 10_920, new Size(1000, 2 * Measuring.ReferenceHeight), RotateMode.None).Should().Be(new RectangleF(730, 10_658, 256, 256));

        // Without an AF place only the averages are measured
        [Test]
        public void WithoutAnAfPlaceNothingIsMeasuredThere()
        {
            using var picture = TestPictures.Gray(64, 48, (x, y) => 90);

            var measures = Measuring.MeasurePicture(picture, null, NoExposure, null, "the camera recorded no AF area", false);

            (measures.Sharpness, measures.Light, measures.Detail, measures.WhyNoPlace).Should().Be(((SharpnessMeasure?)null, (LightMeasure?)null, (double?)null, "the camera recorded no AF area"));
            measures.ColumnAverages[0].Should().Equal(900, 900, 900, 900, 900, 900, 900, 900);
        }

        // A picture smaller than the squares is measured as it is
        [Test]
        public void APictureSmallerThanTheSquaresIsMeasuredWhole()
        {
            var measures = MeasureAt((x, y) => x < 32 ? (byte)50 : (byte)200, 64, 48, EyeAt(64, 48, 32, 24));

            measures.Sharpness!.CentreX.Should().Be(32);
            measures.Light.Should().Be(new LightMeasure(125, 200, 0, 0));
        }

        // The light square's burnt out pixels: any colour at 250 or more, here an eighth, bright red (249 isn't), 53 bright; its dark
        // ones: a brightness under 25, another eighth (25 isn't); its median between the bright reds and the gray half, at 100
        [Test]
        public void TheLightTellsTheBurntAndTheDark()
        {
            using var picture = new Image<Rgb24>(400, 300, new Rgb24(100, 100, 100));
            for (int y = 0; y < 300; y++)
                for (int x = 104; x < 200; x++)
                    picture[x, y] = x < 128 ? new Rgb24(250, 0, 0) : x < 152 ? new Rgb24(249, 0, 0) : x < 176 ? new Rgb24(20, 20, 20) : new Rgb24(25, 25, 25);

            var light = Measuring.MeasurePicture(picture, null, NoExposure, EyeAt(400, 300, 200, 150), null, false).Light!;

            (light.BurntShare, light.DarkShare, light.Median, light.BrightestTenth).Should().Be((0.125, 0.125, 76.5, 100));
        }

        // Each colour over every 8 columns and every 8 rows, in tenths, the last 8 fewer: red grows across, blue down
        [Test]
        public void TheAveragesAreOverEvery8ColumnsAndRows()
        {
            using var picture = new Image<Rgb24>(20, 10);
            for (int y = 0; y < 10; y++)
                for (int x = 0; x < 20; x++)
                    picture[x, y] = new Rgb24((byte)(10 * x), 100, (byte)(20 * y));

            var (columns, rows) = Measuring.Averages(picture);

            columns[0].Should().Equal(350, 1150, 1750);
            columns[1].Should().Equal(1000, 1000, 1000);
            columns[2].Should().Equal(900, 900, 900);
            rows[0].Should().Equal(950, 950);
            rows[2].Should().Equal(700, 1700);
        }

        [TestCase(new double[] { 1, 2, 3, 4 }, 0.9, 3.7)]
        [TestCase(new double[] { 1, 2, 3, 4 }, 0.5, 2.5)]
        [TestCase(new double[] { 5 }, 0.9, 5)]
        [TestCase(new double[0], 0.9, 0)]
        public void APercentileIsInterpolatedAsNumpys(double[] ordered, double part, double expected)
        {
            Measuring.Percentile(ordered, part).Should().BeApproximately(expected, 1e-12);
        }

        [TestCase("2024:05:17 06:12:34", "56", "2024-05-17 06:12:34.56")]
        [TestCase("2024:05:17 06:12:34", "5", "2024-05-17 06:12:34.5")]
        [TestCase("2024:05:17 06:12:34 ", null, "2024-05-17 06:12:34")]
        [TestCase("2024:05:17 06:12:34", "5x", "2024-05-17 06:12:34")]
        [TestCase("not a date", "56", null)]
        [TestCase(null, "56", null)]
        public void TheShootingTimeIsToTheFractionOfASecond(string? date, string? subSecond, string? expected)
        {
            Measuring.TakenOf(date, subSecond).Should().Be(expected == null ? null : DateTime.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));
        }

        // The exposure value at ISO 100: log2(f² / t) - log2(ISO / 100); nothing without any of the three
        [Test]
        public void TheLightValueComesFromTheExposure()
        {
            new Exposure(1 / 250.0, 4, 400, 600).LightValue.Should().BeApproximately(Math.Log2(4000) - 2, 1e-12);
            new Exposure(1 / 250.0, null, 400, 600).LightValue.Should().BeNull();
            new Exposure(null, 4, 400, null).LightValue.Should().BeNull();
            new Exposure(1 / 250.0, 4, null, 600).LightValue.Should().BeNull();
        }

        private string WriteFile(string name, byte[] bytes)
        {
            var path = Path.Combine(tempFolderPath, name);
            File.WriteAllBytes(path, bytes);
            return path;
        }

        // The RAW's own picture, its full-size JPEG, at the eye the camera tracked, scaled from its pixels to the picture's; the
        // shooting time and the exposure from its Exif data
        [Test]
        public void APhotoWithARawIsMeasuredOnTheRawsPicture()
        {
            var raw = WriteFile("eye.cr3", Cr3(TestPictures.EdgeAtTheEye, MakerNote(), TimedMetadata(Animal, Eye, 4956, 3101, 156, 158), Exposure600()));
            var jpg = WriteFile("eye.jpg", TestRaws.Jpeg(16, 12));

            var measures = Measuring.Measure(new FileInfo(raw), new FileInfo(jpg));

            (measures.Width, measures.Height).Should().Be((1024, 683));
            measures.Taken.Should().Be(new DateTime(2024, 5, 17, 6, 12, 34, 560));
            measures.Exposure.Should().Be(new Exposure(1 / 250.0, 4, 400, 600));
            measures.Place!.TrackedBox.Should().Be(new AutofocusBox(4956, 3101, 156, 158));
            measures.Sharpness!.WithoutDecidingEdges().Should().Be(new SharpnessMeasure(620, 388, 0.3333, 256));
            measures.Light.Should().Be(new LightMeasure(50, 200, 0, 0));
            measures.Detail.Should().Be(26.0);
            measures.ColumnAverages[1][77].Should().Be(500);
            measures.ColumnAverages[1][79].Should().Be(2000);
        }

        // Above ISO 65535 the ISO entry says 65535, and ISOSpeed tells it
        [Test]
        public void AnIsoAbove65535IsReadFromIsoSpeed()
        {
            var raw = WriteFile("high.cr3", Cr3(TestPictures.EdgeAtTheEye, MakerNote(), null, (0x8827, 3, new ushort[] { 65535 }), (0x8833, 4, new uint[] { 102400 })));

            Measuring.Measure(new FileInfo(raw), new FileInfo(raw)).Exposure.Iso.Should().Be(102400);
        }

        // An AF record that's missing is told, and the rest measured
        [Test]
        public void AnAfPlaceThatCantBeReadIsToldAndTheRestMeasured()
        {
            var settings = new ushort[49];
            settings[0] = 98;
            var makerNote = new TestTiff(true).Directory("maker note", null, (0x0001, 3, settings)).ToArray();
            var raw = WriteFile("noinfo.cr3", Cr3(TestPictures.EdgeAtTheEye, makerNote, null));

            var measures = Measuring.Measure(new FileInfo(raw), new FileInfo(raw));

            (measures.Place, measures.PlaceUnreadable, measures.WhyNoPlace).Should().Be(((AutofocusPlace?)null, true, "Its maker note has no AF info."));
            measures.Sharpness.Should().BeNull();
            measures.ColumnAverages[0].Should().HaveCount(128);
        }

        // A camera whose AF place isn't read yet: its picture is measured all the same
        [Test]
        public void ARawOfACameraNotReadYetIsMeasuredWithoutAnAfPlace()
        {
            var raw = WriteFile("other.cr3", TestRaws.Cr3(TestRaws.Model, TestPictures.EdgeAtTheEye, new byte[100], null));

            var measures = Measuring.Measure(new FileInfo(raw), new FileInfo(raw));

            (measures.Place, measures.PlaceUnreadable, measures.WhyNoPlace).Should().Be(((AutofocusPlace?)null, false, "the AF place of its camera isn't read yet (Canon EOS Test)"));
            (measures.Width, measures.Height).Should().Be((1024, 683));
        }

        // A photo without a RAW is measured on its JPG, its shooting time and exposure from the JPG's EXIF data
        [Test]
        public void APhotoWithoutARawIsMeasuredOnItsJpg()
        {
            var rawBytes = Cr3(TestPictures.EdgeAtTheEye, MakerNote(), null, Exposure600());
            var raw = WriteFile("source.cr3", rawBytes);
            using var handle = File.OpenHandle(raw);
            var file = new FileParts(handle, 256 * 1024);
            var content = RawContent.Read(file, "source.cr3", true);
            var jpeg = content.ReadLargestJpeg(file, out int width, out int height, out _);
            var jpg = WriteFile("phone.jpg", ExifBlock.WithExif(jpeg, width, height, content.Metadata, false));

            var measures = Measuring.Measure(null, new FileInfo(jpg));

            (measures.Place, measures.WhyNoPlace).Should().Be(((AutofocusPlace?)null, "it has no RAW"));
            measures.Taken.Should().Be(new DateTime(2024, 5, 17, 6, 12, 34, 560));
            measures.Exposure.Should().Be(new Exposure(1 / 250.0, 4, 400, 600));
            (measures.Width, measures.Height).Should().Be((1024, 683));
        }

        // A TIFF entry's fractions, unsigned and signed, NaN where the denominator is 0; an entry of another type has none
        [Test]
        public void AnEntrysRationalsAreItsFractions()
        {
            static byte[] Pairs(params int[] numbers) => numbers.SelectMany(BitConverter.GetBytes).ToArray();

            new TiffEntry(0x829A, 5, 2, Pairs(1, 250, 3, 0)).Rationals().Should().Equal(1 / 250.0, double.NaN);
            new TiffEntry(0x9204, 10, 2, Pairs(-1, 3, 2, 1)).Rationals().Should().Equal(-1 / 3.0, 2.0);
            TiffEntry.Short(0x8827, 400).Rationals().Should().BeEmpty();
        }

        // A JPG without EXIF data has no shooting time and no exposure
        [Test]
        public void AJpgWithoutExifHasNoExposure()
        {
            var jpg = WriteFile("plain.jpg", TestRaws.Jpeg(16, 12));

            var measures = Measuring.Measure(null, new FileInfo(jpg));

            (measures.Taken, measures.Exposure).Should().Be(((DateTime?)null, NoExposure));
            measures.ColumnAverages[0].Should().HaveCount(2);
        }

        // A RAW whose structures can't be read isn't measured
        [Test]
        public void ABrokenRawIsntMeasured()
        {
            var raw = WriteFile("broken.cr3", "This is no RAW at all."u8.ToArray());

            FluentActions.Invoking(() => Measuring.Measure(new FileInfo(raw), new FileInfo(raw))).Should().Throw<InvalidDataException>();
        }
    }
}
