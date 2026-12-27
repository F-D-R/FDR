using System;
using System.IO;
using AwesomeAssertions;
using FDR.Tools.Library.Test;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;

namespace FDR.Tuning.Test
{
    public class LibraryReaderTest : TuningTestBase
    {
        private static LibraryPhoto Listed(string name) => new(name, 1234, new DateTime(2024, 5, 18, 6, 0, 0, DateTimeKind.Utc), false, null, null, null, null, null, null, null, null, null, null, null);

        private LibraryPhoto Read(string name, byte[] content, byte[]? jpg = null)
        {
            var path = Path.Combine(tempFolderPath, name);
            File.WriteAllBytes(path, content);
            var jpgPath = jpg == null ? null : Path.Combine(tempFolderPath, "of the raw.jpg");
            if (jpgPath != null) File.WriteAllBytes(jpgPath, jpg!);
            return LibraryReader.Read(Listed(name), path, jpgPath);
        }

        private static byte[] Jpg(int width, int height, Action<ExifProfile>? exif)
        {
            using var image = new Image<Rgb24>(width, height);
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

        private static readonly LibraryPhoto WholePhoto = Listed("photo.jpg") with
        {
            Taken = new DateTime(2009, 7, 12, 11, 35, 14, 250), Camera = "Canon EOS 40D", Lens = "EF50mm f/1.4 USM", Width = 60, Height = 40, Orientation = 8,
            Iso = 800, Aperture = 2.5, Shutter = 1 / 640.0, FocalLength = 50
        };

        [Test]
        public void AJpgTellsAllItsExifHas()
        {
            Read("photo.jpg", Jpg(60, 40, WholeExif)).Should().Be(WholePhoto);
        }

        [Test]
        public void ADamagedFileIsAnError()
        {
            FluentActions.Invoking(() => Read("photo.jpg", new byte[1000])).Should().Throw<Exception>();
            FluentActions.Invoking(() => Read("photo.CR3", new byte[1000])).Should().Throw<Exception>();
        }

        [Test]
        public void ARawTellsAllItsExifHas()
        {
            // Its size and lens beside the exposure; the JPG isn't needed, so one that can't be read is no matter
            var raw = TestCanonAutofocus.Cr3(TestRaws.Jpeg(120, 80), TestCanonAutofocus.MakerNote(), null,
                [.. TestCanonAutofocus.Exposure600(), (0xA002, 4, new uint[] { 8192 }), (0xA003, 4, new uint[] { 5464 }), (0xA434, 2, "EF600mm f/4L IS II USM")]);

            var photo = Read("photo.CR3", raw, new byte[10]);

            photo.Should().Be(Listed("photo.CR3") with
            {
                Taken = photo.Taken, Camera = TestCanonAutofocus.R5MarkII, Lens = "EF600mm f/4L IS II USM", Width = 8192, Height = 5464, Orientation = 3, Iso = 400, Aperture = 4, Shutter = 1 / 250.0, FocalLength = 600
            });
            photo.Taken!.Value.Millisecond.Should().Be(560);
            photo.IsRaw.Should().BeTrue();
        }

        private static byte[] Crw(ushort shortest = 17)
        {
            var settings = new ushort[49];
            (settings[23], settings[24], settings[25]) = (40, shortest, 1);
            return TestRaws.Crw(TestRaws.Jpeg(48, 32), 270, new DateTime(2005, 3, 28, 8, 18, 54), settings);
        }

        [Test]
        public void ACrwsExposureIsItsJpgs()
        {
            var photo = Read("photo.CRW", Crw(), Jpg(60, 40, WholeExif));

            photo.Should().Be(Listed("photo.CRW") with
            {
                Taken = new DateTime(2005, 3, 28, 8, 18, 54), Camera = photo.Camera, Lens = "EF50mm f/1.4 USM", Width = 3072, Height = 2048, Orientation = 8, Iso = 800, Aperture = 2.5, Shutter = 1 / 640.0, FocalLength = 50
            });
            photo.Camera.Should().NotBeNull().And.NotBe("Canon EOS 40D");
        }

        [Test]
        public void ACrwWithoutAJpgHasNoExposure()
        {
            var photo = Read("photo.CRW", Crw());

            photo.Should().Be(Listed("photo.CRW") with { Taken = new DateTime(2005, 3, 28, 8, 18, 54), Camera = photo.Camera, Lens = "17-40 mm", Width = 3072, Height = 2048, Orientation = 8 });
            Read("photo.CRW", Crw(40)).Lens.Should().Be("40 mm");
            Read("photo.CRW", Crw(), Jpg(60, 40, null)).Lens.Should().Be("17-40 mm");
        }
    }
}
