using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using FDR.Tools.Library;
using FDR.Tools.Library.Test;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;

namespace FDR.Tuning.Test
{
    public class PhotoPictureTest : TuningTestBase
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

        private static Image<Rgb24> SmallOf(byte[] jpeg, int? orientation) => Image.Load<Rgb24>(PhotoPicture.SmallOf(jpeg, orientation, 1920));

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

        // The camera's own lies as the camera was held, the small one of before the groups is upright already
        [TestCase("a.jpg", true, 320, 480)]
        [TestCase("a.jpg", false, 600, 900)]
        [TestCase("a.small.jpg", true, 480, 320)]
        [TestCase("a.small.jpg", false, 900, 600)]
        public void APictureKeptIsShownUpright(string copyName, bool isSmall, int width, int height)
        {
            var path = Path.Combine(tempFolderPath, copyName);
            File.WriteAllBytes(path, RedAndBlue(900, 600));

            using var picture = Image.Load<Rgb24>(PhotoPicture.Of(SampleOf("1.CR2", copyName), path, isSmall));

            (picture.Width, picture.Height).Should().Be((width, height));
        }

        [Test]
        public void ACopyThatLiesRightIsShownAsItIs()
        {
            var path = Path.Combine(tempFolderPath, "a.jpg");
            File.WriteAllBytes(path, RedAndBlue(900, 600));
            var sample = SampleOf("1.CR2", "a.jpg");

            PhotoPicture.Of(sample with { Data = sample.Data! with { Orientation = 1 } }, path, false).Should().Equal(File.ReadAllBytes(path));
            PhotoPicture.Of(sample with { Data = null }, path, false).Should().Equal(File.ReadAllBytes(path));
        }

        // By the RAW's own EXIF, which the small copy still has: the test RAWs' pictures lie upside down
        [Test]
        public void ASmallCopyShowsTheRawsPicture()
        {
            var raw = Path.Combine(tempFolderPath, "1.CR3");
            File.WriteAllBytes(raw, TestCanonAutofocus.Cr3(RedAndBlue(1200, 800), TestCanonAutofocus.MakerNote(), null));
            var path = raw + ".gz";
            File.WriteAllBytes(path, SmallCopy.Of(new FileInfo(raw)).Zipped);

            using var small = Image.Load<Rgb24>(PhotoPicture.Of(SampleOf("1.CR3", "1.CR3.gz"), path, true));
            using var whole = Image.Load<Rgb24>(PhotoPicture.Of(SampleOf("1.CR3", "1.CR3.gz"), path, false));

            (small.Width, small.Height, small.Metadata.ExifProfile).Should().Be((480, 320, null));
            small[400, 160].R.Should().BeGreaterThan(150, "the left side is on the right");
            (whole.Width, whole.Height).Should().Be((1200, 800));
            whole.Metadata.ExifProfile!.TryGetValue(ExifTag.Orientation, out var orientation).Should().BeTrue("the browser turns it");
            orientation!.Value.Should().Be(3);
        }

        private static SamplePhoto SampleOf(string name, string copy) => new("a", null, name, null, null, null, default, copy, new PhotoData(900, 600, 6, null, null, null, null, null, null));
    }
}
