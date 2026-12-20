using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using static FDR.Tools.Library.Test.TestCanonAutofocus;

namespace FDR.Tools.Library.Test
{
    // What's measured of a photo: the sharpness, the light and the detail at its AF place, the exposure, the shooting time and
    // the colour averages, as the prototype measured them for the calibration
    [TestFixture]
    public class MeasuringTest : TempFolderTestBase
    {
        private static readonly Exposure NoExposure = new(null, null, null, null);

        private static AutofocusPlace Tracking(int imageWidth, int imageHeight, TrackedPart part, AutofocusBox box) =>
            new(imageWidth, imageHeight, null, null, FocusMode.Continuous, part, DetectedSubject.Animal, box);

        private static AutofocusPlace EyeAt(int imageWidth, int imageHeight, int centreX, int centreY) =>
            Tracking(imageWidth, imageHeight, TrackedPart.Eye, new AutofocusBox(centreX, centreY, 40, 40));

        private static PhotoMeasures MeasureAt(Func<int, int, byte> brightness, int width, int height, AutofocusPlace place)
        {
            using var picture = TestPictures.Gray(width, height, brightness);
            return Measuring.MeasurePicture(picture, null, NoExposure, place, null, false);
        }

        // From 50 to 200 between columns 199 and 200
        private static byte Step(int x, int y) => x < 200 ? (byte)50 : (byte)200;

        // An ideal edge: after the blur, its step from pixel to pixel is 3/8 of its rise on both of its sides, a row of 6 strong
        // edges with the flat pixels at 4 and 5 from it whose rise reaches it (measured 0, as the prototype did): 768 in 128
        // rows. Half of the light square is dark, so its median falls between; the Laplacian is ±150 beside the edge, in 2 of
        // the detail square's 192 columns.
        [Test]
        public void AnIdealEdgeMeasures0375()
        {
            var measures = MeasureAt(Step, 400, 300, EyeAt(400, 300, 200, 150));

            measures.Sharpness.Should().Be(new SharpnessMeasure(200, 150, 0.375, 768));
            measures.Light.Should().Be(new LightMeasure(125, 200, 0, 0));
            measures.Detail.Should().Be(234.4);
            (measures.Width, measures.Height).Should().Be((400, 300));
        }

        // A soft edge, a ramp over 6 pixels: its steepest steps are 25 of the rise of 150
        [Test]
        public void ARampIsLessSteep()
        {
            var measures = MeasureAt((x, y) => (byte)Math.Clamp(50 + 25 * (x - 199), 50, 200), 400, 300, EyeAt(400, 300, 200, 150));

            measures.Sharpness!.Steepness.Should().Be(0.1667);
            measures.Sharpness.StrongEdges.Should().Be(640);
        }

        // Against a plain port of the prototype's own code (numpy's rolling maxima, its percentile and its median), on a picture of
        // coloured blocks of 3 pixels: the same values at its centre, and at two corners, where the squares are moved in
        [TestCase(150, 100, 0.3655, 392, 150, 100, 128, 202, 0.0688, 0.0135, 17781.0)]
        [TestCase(20, 30, 0.3672, 403, 71, 71, 128, 203, 0.0706, 0.0142, 17653.4)]
        [TestCase(290, 195, 0.3707, 401, 229, 129, 128, 201, 0.0691, 0.0125, 17822.2)]
        public void TheMeasuresAreThePrototypes(int centreX, int centreY, double steepness, int strongEdges, int measuredX, int measuredY, double median, double brightestTenth, double burnt, double dark, double detail)
        {
            using var picture = new Image<Rgb24>(300, 200);
            for (int y = 0; y < 200; y++)
                for (int x = 0; x < 300; x++)
                {
                    long hash = (x / 3 * 73856093L) ^ (y / 3 * 19349663L);
                    picture[x, y] = new Rgb24((byte)((hash >> 4) & 255), (byte)((hash >> 12) & 255), (byte)((hash >> 20) & 255));
                }

            var measures = Measuring.MeasurePicture(picture, null, NoExposure, EyeAt(300, 200, centreX, centreY), null, false);

            measures.Sharpness.Should().Be(new SharpnessMeasure(measuredX, measuredY, steepness, strongEdges));
            measures.Light.Should().Be(new LightMeasure(median, brightestTenth, burnt, dark));
            measures.Detail.Should().Be(detail);
        }

        // Flat, or with an edge too weak to be told from the noise (a rise of 20, under 24): no steepness, no strong edges
        [TestCase(70)]
        [TestCase(50)]
        public void TooFewStrongEdgesGiveNoSteepness(int bright)
        {
            var measures = MeasureAt((x, y) => x < 200 ? (byte)50 : (byte)bright, 400, 300, EyeAt(400, 300, 200, 150));

            measures.Sharpness.Should().Be(new SharpnessMeasure(200, 150, null, 0));
        }

        // A steepness takes 12 strong edges at least: a bright corner whose edges reach into the square's corner by 11, and by 12
        // (the flat pixels beside them, measured 0), as the prototype's port counts them
        [TestCase(258, 219, null, 11)]
        [TestCase(265, 217, 0.0, 12)]
        public void ASteepnessTakesAtLeast12StrongEdges(int fromX, int fromY, double? steepness, int strongEdges)
        {
            var measures = MeasureAt((x, y) => x >= fromX && y >= fromY ? (byte)200 : (byte)50, 400, 300, EyeAt(400, 300, 200, 150));

            measures.Sharpness.Should().Be(new SharpnessMeasure(200, 150, steepness, strongEdges));
        }

        // The box is in the camera's pixels, twice the picture's here; the square at an edge of the picture is moved in, as the
        // prototype's was, and so is its centre
        [TestCase(800, 600, 400, 300, 200, 150)]
        [TestCase(400, 300, 10, 150, 71, 150)]
        [TestCase(400, 300, 395, 299, 329, 229)]
        public void TheSquareIsInThePicturesPixelsAndInsideIt(int imageWidth, int imageHeight, int centreX, int centreY, int measuredX, int measuredY)
        {
            var measures = MeasureAt((x, y) => x < measuredX ? (byte)50 : (byte)200, 400, 300, EyeAt(imageWidth, imageHeight, centreX, centreY));

            measures.Sharpness.Should().Be(new SharpnessMeasure(measuredX, measuredY, 0.375, 768));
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

            measures.Sharpness.Should().Be(new SharpnessMeasure(456, 164, 0.375, 768));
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

            measures.Sharpness.Should().Be(new SharpnessMeasure(400, 200, null, 0));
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

            measures.Sharpness.Should().Be(new SharpnessMeasure(200, 200, null, 0));
            measures.Light.Should().Be(new LightMeasure(99, 126, 0, 0));
            measures.Detail.Should().Be(1.0);
        }

        // The square at such a box's centre counts the strong edges beyond its only square's too: the dark pixels 5 before a
        // bright line 68 pixels on from the centre, in the lines its rise reaches up to the square's last, 10 as the prototype
        // counts them; the box turned upright with the line
        [TestCase(142, 100)]
        [TestCase(100, 142)]
        public void TheSquareAtABoxsCentreCountsItsOwnStrongEdges(int width, int height)
        {
            byte BrightLine(int x, int y) => (width > height ? x >= 268 && y == 260 : y >= 268 && x == 260) ? (byte)200 : (byte)50;

            var measures = MeasureAt(BrightLine, 400, 400, Tracking(400, 400, TrackedPart.Face, new AutofocusBox(200, 200, width, height)));

            measures.Sharpness.Should().Be(new SharpnessMeasure(200, 200, null, 10));
        }

        // Nothing tracked, the AF area is measured at its centre, though it's large
        [Test]
        public void TheAfAreaAloneIsMeasuredAtItsCentre()
        {
            var place = new AutofocusPlace(400, 300, new AutofocusBox(210, 150, 300, 200), "Whole area AF", FocusMode.Continuous, TrackedPart.Nothing, DetectedSubject.Nothing, null);

            var measures = MeasureAt(Step, 400, 300, place);

            measures.Sharpness.Should().Be(new SharpnessMeasure(210, 150, 0.375, 768));
        }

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
            measures.Sharpness.Should().Be(new SharpnessMeasure(620, 388, 0.375, 768));
            measures.Light.Should().Be(new LightMeasure(50, 200, 0, 0));
            measures.Detail.Should().Be(234.4);
            measures.ColumnAverages[1][77].Should().Be(500);
            measures.ColumnAverages[1][78].Should().Be(2000);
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
