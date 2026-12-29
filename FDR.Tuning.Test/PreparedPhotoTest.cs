using System;
using System.IO;
using AwesomeAssertions;
using FDR.Tools.Library;
using FDR.Tools.Library.Test;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace FDR.Tuning.Test
{
    public class PreparedPhotoTest : TuningTestBase
    {
        private static readonly DateTime Taken = new(2024, 5, 17, 6, 12, 34);

        private static readonly byte[] Picture = TestRaws.Jpeg(1200, 800, new Rgb24(100, 80, 60));

        private static LibraryCandidate Candidate(string name, int? orientation = null) =>
            new("<library>", new LibraryPhoto(name, null, Taken, "a camera", "a lens", 1200, 800, orientation, 400, 4, 0.004, 600, null));

        private PreparedPhoto PreparedOf(LibraryCandidate candidate) => PreparedPhoto.Of(candidate, ConfigurationsWith(("library", tempFolderPath)));

        private string NewFile(string name, byte[] content)
        {
            var path = Path.Combine(tempFolderPath, name);
            File.WriteAllBytes(path, content);
            return path;
        }

        private static byte[] RawThatTracked(byte part) => TestCanonAutofocus.Cr3(Picture, TestCanonAutofocus.MakerNote(), TestCanonAutofocus.TimedMetadata(TestCanonAutofocus.Animal, part, 5000, 3000, 200, 200));

        [Test]
        public void ACr3HasItsSmallCopyAndWhatTheLibraryAndTheCameraTell()
        {
            NewFolder("RAW");
            var small = SmallCopy.Of(new FileInfo(NewFile(Path.Combine("RAW", "1.CR3"), RawOf(100))));

            PreparedOf(Candidate("RAW/1.CR3", 8)).Should().BeEquivalentTo(new PreparedPhoto(small.Id, new PhotoData(1200, 800, 8, "a lens", 400, 4, 0.004, 600, "Eye"), small.Id + ".cr3.gz", small.Zipped));
        }

        // As a program for the RAWs writes its ending in small letters
        [Test]
        public void TheEndingsLettersDontMatter()
        {
            NewFile("1.cr3", RawOf(100));

            PreparedOf(Candidate("1.cr3")).CopyName.Should().EndWith(".cr3.gz");
        }

        [Test]
        public void AnOlderCamerasRawHasItsLargestPicture()
        {
            NewFile("1.CR2", TestRaws.Cr2(Picture, TestRaws.Jpeg(16, 12), TestRaws.LosslessJpeg(1200, 800)));

            PreparedOf(Candidate("1.CR2", 6)).Should().BeEquivalentTo(new PreparedPhoto(SmallCopy.IdOf(Picture), new PhotoData(1200, 800, 6, "a lens", 400, 4, 0.004, 600, null), SmallCopy.IdOf(Picture) + ".jpg", Picture));
        }

        [Test]
        public void WhatTheCameraTrackedIsKept()
        {
            NewFile("eye.CR3", RawThatTracked(TestCanonAutofocus.Eye));
            NewFile("nothing.CR3", RawThatTracked(TestCanonAutofocus.Nothing));
            NewFile("without record.CR3", TestCanonAutofocus.Cr3(Picture, TestCanonAutofocus.MakerNote(), null));

            string? TrackedOf(string name) => PreparedOf(Candidate(name)).Data.Tracked;

            (TrackedOf("eye.CR3"), TrackedOf("nothing.CR3"), TrackedOf("without record.CR3")).Should().Be(("Eye", "Nothing", null));
        }

        [TestCase("1.CR3")]
        [TestCase("1.CR2")]
        public void OneThatCantBeReadIsAnError(string name)
        {
            FluentActions.Invoking(() => PreparedOf(Candidate(name))).Should().Throw<IOException>();
            NewFile(name, new byte[1000]);
            FluentActions.Invoking(() => PreparedOf(Candidate(name))).Should().Throw<InvalidDataException>();
        }

        // The 10D's RAWs often say it was held lying when it was standing
        [Test]
        public void ACrwIsTurnedAsItsJpg()
        {
            using var picture = new Image<Rgb24>(120, 80, new Rgb24(20, 20, 20));
            picture.ProcessPixelRows(rows =>
            {
                for (var y = 0; y < 30; y++) rows.GetRowSpan(y)[..50].Fill(new Rgb24(240, 240, 240));
            });
            byte[] JpegOf(Action<IImageProcessingContext> change)
            {
                using var changed = picture.Clone(change);
                using var stream = new MemoryStream();
                changed.SaveAsJpeg(stream);
                return stream.ToArray();
            }
            NewFile("1.CRW", TestRaws.Crw(JpegOf(_ => { }), 0, Taken));
            NewFile("1.jpg", JpegOf(context => context.Rotate(RotateMode.Rotate270).Resize(2048, 3072)));
            var candidate = Candidate("1.CRW", 1);
            candidate = candidate with { Photo = candidate.Photo with { Width = 3072, Height = 2048 } };

            PreparedPhoto Prepared(string? jpg) => PreparedOf(candidate with { Photo = candidate.Photo with { Jpg = jpg } });

            Prepared("<library>/1.jpg").Data.Should().Be(new PhotoData(3072, 2048, 8, "a lens", 400, 4, 0.004, 600, null));
            (Prepared(null).Data.Orientation, Prepared("<library>/gone.jpg").Data.Orientation).Should().Be((1, 1));
        }
    }
}
