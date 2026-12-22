using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using FDR.Tools.Library.Test;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;

namespace FDR.Tuning.Test
{
    public class PhotoPictureTest
    {
        // Red on its left and blue on its right, with its EXIF
        private static byte[] RedAndBlue(int width, int height, Action<ExifProfile>? more = null)
        {
            using var image = new Image<Rgb24>(width, height, new Rgb24(200, 20, 20));
            image.ProcessPixelRows(rows =>
            {
                for (var y = 0; y < rows.Height; y++) rows.GetRowSpan(y)[(width / 2)..].Fill(new Rgb24(20, 20, 200));
            });
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.Orientation, (ushort)3);
            exif.SetValue(ExifTag.GPSLatitudeRef, "N");
            more?.Invoke(exif);
            image.Metadata.ExifProfile = exif;
            using var stream = new MemoryStream();
            image.SaveAsJpeg(stream);
            return stream.ToArray();
        }

        private static Image<Rgb24> SmallOf(byte[] jpeg, int? orientation) => Image.Load<Rgb24>(PhotoPicture.SmallOf(jpeg, orientation));

        [Test]
        public void ItsTurnedAsTheListSaysAndSmall()
        {
            using var small = SmallOf(RedAndBlue(3000, 2000), 6);

            (small.Width, small.Height).Should().Be((1280, 1920));
            small[640, 100].R.Should().BeGreaterThan(150, "the left side is up, turned right");
            small[640, 1800].B.Should().BeGreaterThan(150);
        }

        [Test]
        public void ASmallerOneIsntEnlarged()
        {
            using var small = SmallOf(RedAndBlue(900, 600), null);

            (small.Width, small.Height).Should().Be((900, 600));
            small[100, 300].R.Should().BeGreaterThan(150, "it lies as it is without an orientation, whatever its own EXIF says");
        }

        [Test]
        public void ItHasNoExif()
        {
            using var small = SmallOf(RedAndBlue(900, 600), 1);

            small.Metadata.ExifProfile.Should().BeNull();
        }

        [Test]
        public void AJpgIsTheSamePhotoWithOtherExif()
        {
            var jpg = RedAndBlue(900, 600);

            PhotoPicture.IdOfJpg(RedAndBlue(900, 600, exif => exif.SetValue(ExifTag.Model, "a camera filled in later"))).Should().Be(PhotoPicture.IdOfJpg(jpg));
            PhotoPicture.IdOfJpg(jpg).Should().MatchRegex("^[0-9a-f]{16}$");
        }

        [Test]
        public void AnotherPictureIsAnotherPhoto()
        {
            var jpg = RedAndBlue(900, 600);
            var other = (byte[])jpg.Clone();
            // In the picture's data, before the end's mark
            other[^20] ^= 1;

            PhotoPicture.IdOfJpg(other).Should().NotBe(PhotoPicture.IdOfJpg(jpg));
            PhotoPicture.IdOfJpg(TestRaws.Jpeg(64, 48)).Should().NotBe(PhotoPicture.IdOfJpg(TestRaws.Jpeg(48, 64)), "the size is in a segment that counts");
        }

        [Test]
        public void AFileThatIsntAWholeJpgIsRefused()
        {
            FluentActions.Invoking(() => PhotoPicture.IdOfJpg(new byte[100])).Should().Throw<InvalidDataException>();
            FluentActions.Invoking(() => PhotoPicture.IdOfJpg([0xFF])).Should().Throw<InvalidDataException>();
            FluentActions.Invoking(() => PhotoPicture.IdOfJpg(RedAndBlue(900, 600)[..40])).Should().Throw<InvalidDataException>();
        }
    }
}
