using System;
using System.IO;
using AwesomeAssertions;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;

namespace FDR.Tools.Library.Test
{
    public class PhotoInfoReaderTest : TempFolderTestBase
    {
        private PhotoInfo Read(string name, byte[] content)
        {
            var path = Path.Combine(tempFolderPath, name);
            File.WriteAllBytes(path, content);
            return PhotoInfoReader.Read(path);
        }

        internal static byte[] Jpg(int width, int height, Action<ExifProfile>? exif, int noise = 0)
        {
            using var image = new Image<Rgb24>(width, height);
            var random = new Random(1);
            if (noise > 0) image.ProcessPixelRows(rows =>
            {
                for (var y = 0; y < rows.Height; y++)
                    foreach (ref var pixel in rows.GetRowSpan(y)) pixel = new Rgb24((byte)random.Next(noise), (byte)random.Next(noise), (byte)random.Next(noise));
            });
            if (exif != null)
            {
                var profile = new ExifProfile();
                exif(profile);
                image.Metadata.ExifProfile = profile;
            }
            using var stream = new MemoryStream();
            image.SaveAsJpeg(stream);
            return stream.ToArray();
        }

        private static void WholeExif(ExifProfile exif)
        {
            exif.SetValue(ExifTag.Make, "Canon");
            exif.SetValue(ExifTag.Model, "Canon EOS 40D ");
            exif.SetValue(ExifTag.Orientation, (ushort)8);
            exif.SetValue(ExifTag.DateTimeOriginal, "2009:07:12 11:35:14");
            exif.SetValue(ExifTag.SubsecTimeOriginal, "25");
            exif.SetValue(ExifTag.LensModel, "EF50mm f/1.4 USM");
            exif.SetValue(ExifTag.ISOSpeedRatings, [(ushort)800]);
            exif.SetValue(ExifTag.FNumber, new Rational(25, 10));
            exif.SetValue(ExifTag.ExposureTime, new Rational(1, 640));
            exif.SetValue(ExifTag.FocalLength, new Rational(50, 1));
        }

        private static readonly PhotoInfo WholeInfo = new()
        {
            Captured = new DateTime(2009, 7, 12, 11, 35, 14, 250), Camera = "Canon EOS 40D", Lens = "EF50mm f/1.4 USM", Width = 60, Height = 40, Orientation = 8,
            Iso = 800, Aperture = 2.5, ShutterSpeed = 1 / 640.0, FocalLength = 50
        };

        [Test]
        public void AJpgTellsAllItsExifHas()
        {
            Read("photo.jpg", Jpg(60, 40, WholeExif)).Should().Be(WholeInfo);
            PhotoInfoReader.Read(Jpg(60, 40, WholeExif)).Should().Be(WholeInfo);
        }

        [TestCase(1, 60, 40)]
        [TestCase(4, 60, 40)]
        [TestCase(5, 40, 60)]
        [TestCase(8, 40, 60)]
        [TestCase(null, 60, 40)]
        public void TheUprightSizeIsTheTurnedOnes(int? orientation, int width, int height)
        {
            var info = WholeInfo with { Orientation = orientation };

            (info.UprightWidth, info.UprightHeight).Should().Be((width, height));
        }

        [TestCase("+02:00", "+02:00")]
        [TestCase("-11:30", "-11:30")]
        [TestCase("   :  ", null)]
        [TestCase("Z", null)]
        public void TheTimeZoneIsAsWrittenIfItIsOne(string written, string? timeZone)
        {
            Read("photo.jpg", Jpg(60, 40, exif =>
            {
                WholeExif(exif);
                exif.SetValue(ExifTag.OffsetTimeOriginal, written);
            })).Should().Be(WholeInfo with { TimeZone = timeZone });
        }

        [TestCase(-2, 3, -0.67)]
        [TestCase(0, 1, 0)]
        [TestCase(1, 0, null)]
        public void TheExposureCompensationIsGivenWithTwoDecimals(int numerator, int denominator, double? compensation)
        {
            Read("photo.jpg", Jpg(60, 40, exif =>
            {
                WholeExif(exif);
                exif.SetValue(ExifTag.ExposureBiasValue, new SignedRational(numerator, denominator, false));
            })).ExposureCompensation.Should().Be(compensation);
        }

        private static Action<ExifProfile> At(uint degrees, uint minutes, uint seconds, string latitude, string longitude, byte? altitudeReference) => exif =>
        {
            WholeExif(exif);
            exif.SetValue(ExifTag.GPSLatitudeRef, latitude);
            exif.SetValue(ExifTag.GPSLatitude, [new Rational(degrees), new Rational(minutes), new Rational(seconds)]);
            exif.SetValue(ExifTag.GPSLongitudeRef, longitude);
            exif.SetValue(ExifTag.GPSLongitude, [new Rational(degrees), new Rational(minutes), new Rational(seconds)]);
            if (altitudeReference == null) return;
            exif.SetValue(ExifTag.GPSAltitudeRef, altitudeReference.Value);
            exif.SetValue(ExifTag.GPSAltitude, new Rational(12345, 100));
        };

        [Test]
        public void ThePlaceIsInDegreesAndMetres()
        {
            Read("photo.jpg", Jpg(60, 40, At(10, 30, 9, "N", "E", 0))).Should().Be(WholeInfo with { Latitude = 10.5025, Longitude = 10.5025, Altitude = 123.4 });
            Read("photo.jpg", Jpg(60, 40, At(10, 30, 1, "S", "W", 1))).Should().Be(WholeInfo with { Latitude = -10.5002778, Longitude = -10.5002778, Altitude = -123.4 });
            Read("photo.jpg", Jpg(60, 40, At(10, 30, 9, "N", "E", null))).Should().Be(WholeInfo with { Latitude = 10.5025, Longitude = 10.5025 });
        }

        [Test]
        public void APlaceOfZerosIsNone()
        {
            Read("photo.jpg", Jpg(60, 40, At(0, 0, 0, "N", "E", 0))).Should().Be(WholeInfo);
        }

        // Canon's file info, with the farthest and the nearest place the lens may be focused at
        private static byte[] FocusedAt(ushort farthest, ushort nearest, int length = 30)
        {
            var info = new ushort[length];
            (info[0], info[20], info[21]) = ((ushort)(length * 2), farthest, nearest);
            return TestCanonAutofocus.Cr3(new TestTiff(true).Directory("maker note", null, (0x0093, 3, info)).ToArray(), null);
        }

        [TestCase(1210, 1190, 12.0)]
        [TestCase(333, 332, 3.32)]
        [TestCase(65535, 737, 7.37)]
        [TestCase(65535, 65535, null)]
        [TestCase(0, 0, null)]
        [TestCase(0, 120, null)]
        [TestCase(120, 0, null)]
        public void TheFocusDistanceIsBetweenItsLimitsOrTheNearestOne(int farthest, int nearest, double? distance)
        {
            Read("photo.CR3", FocusedAt((ushort)farthest, (ushort)nearest)).FocusDistance.Should().Be(distance);
        }

        [Test]
        public void AFileInfoWithoutTheFocusDistanceIsNoMatter()
        {
            var info = new ushort[] { 8, 1, 2, 3 };

            Read("photo.CR3", TestCanonAutofocus.Cr3(new TestTiff(true).Directory("maker note", null, (0x0093, 3, info)).ToArray(), null)).FocusDistance.Should().BeNull();
        }

        [Test]
        public void AScanTellsItsSizeOnly()
        {
            Read("photo.jpg", Jpg(60, 40, null)).Should().Be(new PhotoInfo() { Width = 60, Height = 40 });
        }

        [Test]
        public void ALargeJpgIsReadFromItsStart()
        {
            var jpg = Jpg(600, 400, WholeExif, 255);
            jpg.Length.Should().BeGreaterThan(PhotoInfoReader.StartLength);

            Read("photo.jpg", jpg).Should().Be(WholeInfo with { Width = 600, Height = 400 });
            foreach (var one in new[] { jpg, Jpg(600, 400, null, 255) }) PhotoInfoReader.DirectoriesOfStart(one[..PhotoInfoReader.StartLength], false).Should().NotBeNull();
        }

        [Test]
        public void AJpgWithLongSegmentsBeforeItsPictureIsReadFurther()
        {
            // Two comments of 65,533 bytes right after the start, as an editor's data or a large thumbnail would be
            var jpg = Jpg(60, 40, WholeExif);
            byte[] comment = [0xFF, 0xFE, 0xFF, 0xFF, .. new byte[65533]];
            byte[] longer = [.. jpg[..2], .. comment, .. comment, .. comment, .. jpg[2..]];

            PhotoInfoReader.DirectoriesOfStart(longer[..PhotoInfoReader.StartLength], false).Should().BeNull();
            Read("photo.jpg", longer).Should().Be(WholeInfo);
        }

        [Test]
        public void ADamagedFileIsAnError()
        {
            FluentActions.Invoking(() => Read("photo.jpg", new byte[1000])).Should().Throw<Exception>();
            FluentActions.Invoking(() => Read("photo.CR3", new byte[1000])).Should().Throw<Exception>();
        }

        [TestCase("Canon", "Canon EOS 40D", "Canon EOS 40D")]
        [TestCase("DJI", "FC3582", "DJI FC3582")]
        [TestCase(null, "FC3582", "FC3582")]
        [TestCase("DJI", null, "DJI")]
        [TestCase(" ", "", null)]
        public void TheCameraIsNamedWithItsMakerOnce(string? make, string? model, string? camera)
        {
            Read("photo.jpg", Jpg(60, 40, exif =>
            {
                exif.SetValue(ExifTag.DateTimeOriginal, "2009:07:12 11:35:14");
                if (make != null) exif.SetValue(ExifTag.Make, make);
                if (model != null) exif.SetValue(ExifTag.Model, model);
            })).Camera.Should().Be(camera);
        }

        [TestCase((ushort)0)]
        [TestCase((ushort)9)]
        public void AnOrientationThatIsntOneIsNotGiven(ushort orientation)
        {
            Read("photo.jpg", Jpg(60, 40, exif => exif.SetValue(ExifTag.Orientation, orientation))).Orientation.Should().BeNull();
        }

        [Test]
        public void ARawTellsAllItsExifHas()
        {
            var raw = TestCanonAutofocus.Cr3(TestRaws.Jpeg(120, 80), TestCanonAutofocus.MakerNote(), null,
                [.. TestCanonAutofocus.Exposure600(), (0xA002, 4, new uint[] { 8192 }), (0xA003, 4, new uint[] { 5464 }), (0xA434, 2, "EF600mm f/4L IS II USM")]);

            var photo = Read("photo.CR3", raw);

            photo.Should().Be(new PhotoInfo()
            {
                Captured = photo.Captured, Camera = TestCanonAutofocus.R5MarkII, Lens = "EF600mm f/4L IS II USM", Width = 8192, Height = 5464, Orientation = 3, Iso = 400, Aperture = 4, ShutterSpeed = 1 / 250.0, FocalLength = 600,
                Latitude = photo.Latitude, Longitude = photo.Longitude
            });
            photo.Captured!.Value.Millisecond.Should().Be(560);
        }

        [Test]
        public void ARawsLensIsTheMakerNotesIfItsExifHasNone()
        {
            var settings = new ushort[49];
            (settings[0], settings[23], settings[24], settings[25]) = (98, 200, 70, 1);
            byte[] MakerNote(params (ushort, ushort, object)[] more) => new TestTiff(true).Directory("maker note", null, [(0x0001, 3, settings), .. more]).ToArray();

            Read("photo.CR3", TestCanonAutofocus.Cr3(MakerNote((0x0095, 2, "EF70-200mm f/2.8L IS USM")), null)).Lens.Should().Be("EF70-200mm f/2.8L IS USM");
            Read("photo.CR3", TestCanonAutofocus.Cr3(MakerNote(), null)).Lens.Should().Be("70-200 mm");
            (settings[23], settings[24], settings[25]) = (900, 900, 5);
            Read("photo.CR3", TestCanonAutofocus.Cr3(MakerNote(), null)).Lens.Should().Be("180 mm");
            settings[25] = 0;
            Read("photo.CR3", TestCanonAutofocus.Cr3(MakerNote(), null)).Lens.Should().BeNull();
        }

        [Test]
        public void ARawWithMoreImagesGivesThePhotosOwnData()
        {
            // Their directories are before the exposure's
            foreach (var (name, raw) in new[] { ("photo.dng", TestRaws.Dng(TestRaws.Jpeg(120, 80), null, null)), ("photo.NEF", TestRaws.Nef(TestRaws.Jpeg(120, 80))), ("photo.CR2", TestRaws.Cr2(TestRaws.Jpeg(120, 80), TestRaws.Jpeg(16, 12), TestRaws.LosslessJpeg(140, 90))) })
            {
                var photo = Read(name, raw);

                photo.Iso.Should().Be(400, name);
                photo.ShutterSpeed.Should().Be(1 / 250.0, name);
                photo.Captured.Should().NotBeNull(name);
            }
        }

        [Test]
        public void ARawsSizeIsItsExifsOrItsLargestImages()
        {
            byte[] Dng(params (ushort, ushort, object)[] exif) => new TestTiff(true)
                .Directory("small", null, (0x0100, 4, new uint[] { 256 }), (0x0101, 4, new uint[] { 171 }), (0x014A, 4, new TestTiff.Places("raw", "preview")), (0x8769, 4, new TestTiff.Place("exif")))
                .Directory("raw", null, (0x0100, 4, new uint[] { 4032 }), (0x0101, 4, new uint[] { 3024 }))
                .Directory("preview", null, (0x0100, 4, new uint[] { 1920 }), (0x0101, 4, new uint[] { 1440 }))
                .Directory("exif", null, [(0x829A, 5, new (uint, uint)[] { (1, 100) }), .. exif]).ToArray();

            var photo = Read("photo.dng", Dng());

            (photo.Width, photo.Height, photo.ShutterSpeed).Should().Be((4032, 3024, 0.01));
            photo = Read("photo.dng", Dng((0xA002, 4, new uint[] { 4000 }), (0xA003, 4, new uint[] { 3000 })));
            (photo.Width, photo.Height).Should().Be((4000, 3000));
        }

        // As a Nikon D70 writes it: the start has only the thumbnail's size, and the sensor's has margins the photo doesn't
        private static byte[] NefWithItsSensorFarAway(byte[] picture, params (ushort, ushort, object)[] exif) => new TestTiff(false)
            .Directory("thumbnail", null, (0x0100, 4, new uint[] { 160 }), (0x0101, 4, new uint[] { 120 }), (0x0112, 3, new ushort[] { 8 }), (0x014A, 4, new TestTiff.Places("preview", "sensor")), (0x8769, 4, new TestTiff.Place("exif")))
            .Directory("preview", null, (0x0103, 3, new ushort[] { 6 }), (0x0201, 4, new TestTiff.Place("picture")), (0x0202, 4, new TestTiff.LengthOf("picture")))
            .Directory("exif", null, [(0x829A, 5, new (uint, uint)[] { (1, 100) }), .. exif])
            .Directory("long", null, (0xC634, 7, new byte[PhotoInfoReader.StartLength]))
            .Directory("sensor", null, (0x0100, 4, new uint[] { 304 }), (0x0101, 4, new uint[] { 202 }))
            .Block("picture", picture).ToArray();

        [Test]
        public void ANefsSizeIsItsOwnPicturesNotItsThumbnails()
        {
            var photo = Read("photo.nef", NefWithItsSensorFarAway(TestRaws.Jpeg(300, 200)));

            (photo.Width, photo.Height, photo.Orientation, photo.ShutterSpeed).Should().Be((300, 200, 8, 0.01));
        }

        [Test]
        public void ARawsOwnPictureDoesntCountIfItsSmallerOrDamagedOrTheExifGivesTheSize()
        {
            (int?, int?) SizeOf(byte[] raw) => Read("photo.nef", raw) is var photo ? (photo.Width, photo.Height) : default;

            SizeOf(NefWithItsSensorFarAway(TestRaws.Jpeg(120, 80))).Should().Be((160, 120));
            SizeOf(NefWithItsSensorFarAway(TestRaws.Jpeg(300, 200)[..^100])).Should().Be((160, 120));
            SizeOf(NefWithItsSensorFarAway(TestRaws.Jpeg(300, 200), (0xA002, 4, new uint[] { 280 }), (0xA003, 4, new uint[] { 190 }))).Should().Be((280, 190));
        }

        [Test]
        public void ARawWithItsExposureFarFromItsStartIsReadFurther()
        {
            var raw = new TestTiff(true)
                .Directory("small", null, (0x0100, 4, new uint[] { 4032 }), (0x0101, 4, new uint[] { 3024 }), (0x014A, 4, new TestTiff.Place("long")), (0x8769, 4, new TestTiff.Place("exif")))
                .Directory("long", null, (0xC634, 7, new byte[PhotoInfoReader.StartLength]))
                .Directory("exif", null, (0x829A, 5, new (uint, uint)[] { (1, 100) })).ToArray();

            PhotoInfoReader.DirectoriesOfStart(raw[..PhotoInfoReader.StartLength], false).Should().BeNull();
            Read("photo.dng", raw).ShutterSpeed.Should().Be(0.01);
        }

        private static byte[] Crw(ushort shortest = 17)
        {
            var settings = new ushort[49];
            (settings[23], settings[24], settings[25]) = (40, shortest, 1);
            return TestRaws.Crw(TestRaws.Jpeg(48, 32), 270, new DateTime(2005, 3, 28, 8, 18, 54), settings);
        }

        [Test]
        public void ACrwTellsNoExposure()
        {
            var photo = Read("photo.CRW", Crw());

            photo.Should().Be(new PhotoInfo() { Captured = new DateTime(2005, 3, 28, 8, 18, 54), Camera = photo.Camera, Lens = "17-40 mm", Width = 3072, Height = 2048, Orientation = 8 });
            photo.Camera.Should().NotBeNull();
            Read("photo.CRW", Crw(40)).Lens.Should().Be("40 mm");
        }
    }
}
