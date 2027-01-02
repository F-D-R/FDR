using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using FDR.Tools.Library;
using FDR.Tools.Library.Test;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace FDR.Tuning.Test
{
    public class EyePictureTest : TuningTestBase
    {
        // Each pixel tells its place
        private static readonly Image<Rgb24> Photo = PhotoOf(1000, 700);

        private static Rgb24 ColorOf(int x, int y) => new((byte)(x % 251), (byte)(y % 241), (byte)(x / 251 * 16 + y / 241));

        private static Image<Rgb24> PhotoOf(int width, int height)
        {
            var photo = new Image<Rgb24>(width, height);
            photo.ProcessPixelRows(rows =>
            {
                for (var y = 0; y < rows.Height; y++)
                    for (var x = 0; x < rows.Width; x++) rows.GetRowSpan(y)[x] = ColorOf(x, y);
            });
            return photo;
        }

        // In the middle, at each edge and corner, and at the photo's last pixel
        [TestCase(500, 350)]
        [TestCase(20, 350)]
        [TestCase(990, 350)]
        [TestCase(500, 0)]
        [TestCase(500, 690)]
        [TestCase(0, 0)]
        [TestCase(999, 699)]
        [TestCase(1400, 350)]
        [TestCase(500, -400)]
        public void TheEyeIsInTheMiddleAndNothingIsScaled(int x, int y)
        {
            using var part = EyePicture.PartOf(Photo, x, y);

            (part.Width, part.Height).Should().Be((EyePicture.Side, EyePicture.Side));
            var different = 0;
            for (var row = 0; row < EyePicture.Side; row++)
                for (var column = 0; column < EyePicture.Side; column++)
                {
                    var (ofX, ofY) = (x + column - EyePicture.Side / 2, y + row - EyePicture.Side / 2);
                    var expected = ofX >= 0 && ofX < Photo.Width && ofY >= 0 && ofY < Photo.Height ? ColorOf(ofX, ofY) : EyePicture.Beyond;
                    if (part[column, row] != expected) different++;
                }
            different.Should().Be(0);
        }

        // A RAW whose picture lies as the camera was held, with a sharp bright square on its dark ground
        private (SampleStore Store, EyeToJudge Eye, Image<Rgb24> Upright) Shown(ushort orientation, int x, int y)
        {
            using var picture = new Image<Rgb24>(1200, 800, new Rgb24(40, 40, 40));
            picture.ProcessPixelRows(rows =>
            {
                for (var row = 200; row < 280; row++) rows.GetRowSpan(row)[300..400].Fill(new Rgb24(220, 220, 220));
            });
            using var jpeg = new MemoryStream();
            picture.SaveAsJpeg(jpeg);
            var raw = new FileInfo(Path.Combine(NewFolder("photos"), "1.CR3"));
            File.WriteAllBytes(raw.FullName, TestRaws.Cr3(jpeg.ToArray(), orientation));
            var store = new SampleStore(Path.Combine(tempFolderPath, "work"));
            var photo = store.AddRaw(raw, SampleCategory.Animal, null);
            return (store, new EyeToJudge(photo, x, y, null), AiModelSession.UprightPictureOf(raw));
        }

        // The square's middle is at 350, 240 of the picture as the camera wrote it
        [TestCase((ushort)1, 350, 240)]
        [TestCase((ushort)3, 850, 560)]
        [TestCase((ushort)6, 560, 350)]
        [TestCase((ushort)8, 240, 850)]
        public void ItsShownUprightAndMeasuredWhereItIs(ushort orientation, int x, int y)
        {
            var (store, eye, upright) = Shown(orientation, x, y);

            using var part = Image.Load<Rgb24>(EyePicture.Of(store, eye));
            using var expected = EyePicture.PartOf(upright, x, y);
            upright.Dispose();

            part[300, 300].R.Should().BeGreaterThan(200);
            Enumerable.Range(0, EyePicture.Side).SelectMany(row => Enumerable.Range(0, EyePicture.Side).Select(column => part[column, row] == expected[column, row])).Should().NotContain(false, "a PNG loses nothing");
            var measured = store.MeasuredEyes.Load().Should().ContainSingle().Which.Value;
            measured.Should().BeEquivalentTo(new { Sample = eye.Photo.Id, X = x, Y = y, MeasuringVersion = Measuring.Version });
            measured.Sharpness.Should().BeEquivalentTo(new { CentreX = 350, CentreY = 240 }, "it's measured in the picture as the camera wrote it, as Measure does");
            measured.Sharpness.Steepness.Should().BeGreaterThan(0.3);
            measured.Light.BrightestTenth.Should().BeGreaterThan(200);
        }

        [Test]
        public void ItsMeasuredOnlyOnce()
        {
            var (store, eye, upright) = Shown(1, 350, 240);
            upright.Dispose();

            for (var time = 0; time < 2; time++) EyePicture.Of(store, eye);
            File.ReadAllLines(store.MeasuredEyes.FilePath).Should().ContainSingle();

            EyePicture.Of(store, eye with { X = 351 });
            store.MeasuredEyes.Load().Keys.Should().BeEquivalentTo([(eye.Photo.Id, 350, 240), (eye.Photo.Id, 351, 240)]);
        }
    }
}
