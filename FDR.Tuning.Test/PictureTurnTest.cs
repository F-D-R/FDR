using System;
using System.IO;
using AwesomeAssertions;
using FDR.Tools.Library.Test;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace FDR.Tuning.Test
{
    // A CRW's turning, told by its JPG as the list's reader reads both. The CRW is 3072 × 2048, its own picture smaller.
    public class PictureTurnTest : TuningTestBase
    {
        private const int Iso = 200;

        // Large blots of light and dark, another picture with another seed
        private static Image<Rgb24> Photo(int seed = 1)
        {
            var random = new Random(seed);
            var picture = new Image<Rgb24>(12, 8);
            picture.ProcessPixelRows(rows =>
            {
                for (var y = 0; y < rows.Height; y++)
                    foreach (ref var pixel in rows.GetRowSpan(y)) pixel = new Rgb24((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256));
            });
            picture.Mutate(context => context.Resize(3072, 2048));
            return picture;
        }

        private static byte[] JpegOf(Image<Rgb24> picture, ushort? orientation = null)
        {
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.ExposureTime, new Rational(1, 250));
            exif.SetValue(ExifTag.ISOSpeedRatings, [Iso]);
            if (orientation is { } given) exif.SetValue(ExifTag.Orientation, given);
            picture.Metadata.ExifProfile = exif;
            using var stream = new MemoryStream();
            picture.SaveAsJpeg(stream);
            return stream.ToArray();
        }

        private static byte[] JpgOf(Action<IImageProcessingContext> change, ushort? orientation = null, int seed = 1)
        {
            using var picture = Photo(seed);
            picture.Mutate(change);
            return JpegOf(picture, orientation);
        }

        // Of a CRW with this rotation, in degrees
        private int? OrientationOf(int rotation, byte[] jpg, byte[]? rawPicture = null)
        {
            var (path, jpgPath) = (Path.Combine(tempFolderPath, "photo.CRW"), Path.Combine(tempFolderPath, "photo.jpg"));
            File.WriteAllBytes(path, TestRaws.Crw(rawPicture ?? JpgOf(context => context.Resize(768, 512)), rotation, new DateTime(2005, 3, 28, 8, 18, 54)));
            File.WriteAllBytes(jpgPath, jpg);
            var photo = LibraryReader.Read(new LibraryPhoto("photo.CRW", 1, default, true, null, null, null, null, null, null, null, null, null, null, null), path, jpgPath);
            (photo.Width, photo.Height, photo.Iso).Should().Be((3072, 2048, Iso));
            return photo.Orientation;
        }

        [TestCase(RotateMode.None, 1)]
        [TestCase(RotateMode.Rotate180, 3)]
        [TestCase(RotateMode.Rotate90, 6)]
        [TestCase(RotateMode.Rotate270, 8)]
        public void ACrwIsTurnedAsItsJpgWas(RotateMode turn, int orientation)
        {
            OrientationOf(0, JpgOf(context => context.Rotate(turn))).Should().Be(orientation);
            OrientationOf(90, JpgOf(context => context.Rotate(turn))).Should().Be(orientation, "the JPG was turned after the camera had turned it");
        }

        [Test]
        public void AChangedJpgTellsItToo()
        {
            OrientationOf(0, JpgOf(context => context.Rotate(RotateMode.Rotate270).Brightness(1.3f).Contrast(1.2f).Saturate(0.5f))).Should().Be(8);
        }

        [Test]
        public void AJpgIsTakenAsItsShown()
        {
            OrientationOf(0, JpgOf(_ => { }, 6)).Should().Be(6);
            OrientationOf(0, JpgOf(context => context.Rotate(RotateMode.Rotate90), 6)).Should().Be(3);
        }

        [TestCase(RotateMode.None, 1500, 400, 1200, 1500, 1)]
        [TestCase(RotateMode.Rotate90, 0, 500, 2048, 2300, 6)]
        [TestCase(RotateMode.Rotate270, 150, 700, 1800, 2200, 8)]
        [TestCase(RotateMode.Rotate270, 100, 900, 1900, 1300, 8)]
        public void ACutJpgIsFoundInThePhoto(RotateMode turn, int left, int top, int width, int height, int orientation)
        {
            OrientationOf(0, JpgOf(context => context.Rotate(turn).Crop(new Rectangle(left, top, width, height)))).Should().Be(orientation, "neither its shape nor its place tells it");
        }

        [TestCase(3072)]
        [TestCase(3172)]
        public void AStraightenedJpgTellsItToo(int height)
        {
            OrientationOf(0, JpgOf(context => context.Rotate(RotateMode.Rotate90).Crop(new Rectangle(0, 150, 2048, 2700)).Resize(2048, height))).Should().Be(6, "it's stretched, so it's less alike");
        }

        [Test]
        public void ACutJpgIsFoundInAPhotoWithABurntOutSky()
        {
            using var photo = Photo();
            photo.ProcessPixelRows(rows =>
            {
                for (var y = 0; y < 1200; y++) rows.GetRowSpan(y).Fill(new Rgb24(255, 255, 255));
            });
            using var raw = photo.Clone(context => context.Resize(768, 512));
            photo.Mutate(context => context.Rotate(RotateMode.Rotate90).Crop(new Rectangle(0, 600, 800, 1000)));

            OrientationOf(0, JpegOf(photo), JpegOf(raw)).Should().Be(6);
        }

        [Test]
        public void WhatTheCameraRecordedStaysWhenTheJpgDoesntTell()
        {
            OrientationOf(270, JpgOf(context => context.Rotate(RotateMode.Rotate90), null, 2)).Should().Be(8, "it's another picture");
            using var other = Photo(2);
            other.Mutate(context => context.Rotate(RotateMode.Rotate90));
            OrientationOf(270, JpgOf(context => context.Rotate(RotateMode.Rotate90).DrawImage(other, 0.7f))).Should().Be(8, "it's only somewhat alike");
            OrientationOf(270, JpgOf(context => context.Rotate(RotateMode.Rotate90).Resize(4096, 6144))).Should().Be(8, "it's larger than the photo");
            OrientationOf(270, JpgOf(context => context.Rotate(RotateMode.Rotate90).Crop(new Rectangle(900, 900, 150, 100)))).Should().Be(8, "so small a part is like many places");
            OrientationOf(270, JpgOf(context => context.Rotate(RotateMode.Rotate90).Resize(8, 12))).Should().Be(8, "it's an icon");
            OrientationOf(270, JpgOf(context => context.BackgroundColor(Color.Gray).Brightness(0))).Should().Be(8, "there's nothing on it");
        }

        [Test]
        public void WhatTheCameraRecordedStaysWhenThePhotoLooksTheSameTurned()
        {
            // Its lower half is the upper one upside down
            using var photo = Photo();
            using var lower = photo.Clone(context => context.Crop(new Rectangle(0, 0, 3072, 1024)).Rotate(RotateMode.Rotate180));
            photo.Mutate(context => context.DrawImage(lower, new Point(0, 1024), 1));
            using var raw = photo.Clone(context => context.Resize(768, 512));

            OrientationOf(180, JpegOf(photo), JpegOf(raw)).Should().Be(3);
            OrientationOf(0, JpegOf(photo), JpegOf(raw)).Should().Be(1);
        }

        [Test]
        public void WhatTheCameraRecordedStaysWhenAPictureCantBeRead()
        {
            var jpg = JpgOf(context => context.Rotate(RotateMode.Rotate90));

            OrientationOf(270, jpg, [1, 2, 3, 4]).Should().Be(8);
            // Now a lossless one, which isn't read as a picture, but its size and its EXIF are
            jpg[jpg.AsSpan().IndexOf(new byte[] { 0xFF, 0xC0 }) + 1] = 0xC3;
            OrientationOf(270, jpg).Should().Be(8);
        }
    }
}
