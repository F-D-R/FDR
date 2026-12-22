using System;
using System.IO;
using AwesomeAssertions;
using FDR.Tools.Library.Test;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace FDR.Tuning.Test
{
    public class PreparedPhotoTest : TuningTestBase
    {
        private static readonly DateTime Taken = new(2024, 5, 17, 6, 12, 34);

        private static readonly byte[] Picture = TestRaws.Jpeg(1200, 800, new Rgb24(100, 80, 60));

        private static LibraryCandidate Candidate(string name, int? orientation = null) =>
            new("<library>/2024/240517_a", new LibraryPhoto(name, 1, default, false, Taken, "a camera", "a lens", 1200, 800, orientation, 400, 4, 0.004, 600, null));

        private string NewFile(string name, byte[] content)
        {
            var path = Path.Combine(tempFolderPath, name);
            File.WriteAllBytes(path, content);
            return path;
        }

        private static byte[] RawThatTracked(byte part) => TestCanonAutofocus.Cr3(Picture, TestCanonAutofocus.MakerNote(), TestCanonAutofocus.TimedMetadata(TestCanonAutofocus.Animal, part, 5000, 3000, 200, 200));

        private static (int, int) SizeOf(byte[] picture) => Image.Identify(picture).Size is var size ? (size.Width, size.Height) : default;

        [Test]
        public void ARawHasWhatTheListAndTheCameraTell()
        {
            var path = NewFile("1.CR3", RawOf(100));

            var photo = PreparedPhoto.Of(Candidate("RAW/1.CR3", 8), path, null)!;

            photo.Should().BeEquivalentTo(new
            {
                SmallCopy.Of(new FileInfo(path)).Id, Name = "1.CR3", Folder = "<library>/2024/240517_a/RAW", Camera = "a camera", Taken, Path = path,
                Data = new PhotoData(1200, 800, 8, "a lens", 400, 4, 0.004, 600, "Eye")
            });
            SizeOf(photo.Picture).Should().Be((800, 1200), "it's upright");
        }

        [Test]
        public void WhatTheCameraTrackedIsLookedAt()
        {
            var eye = NewFile("eye.CR3", RawThatTracked(TestCanonAutofocus.Eye));
            var nothing = NewFile("nothing.CR3", RawThatTracked(TestCanonAutofocus.Nothing));
            var withoutRecord = NewFile("without record.CR3", TestCanonAutofocus.Cr3(Picture, TestCanonAutofocus.MakerNote(), null));
            var older = NewFile("older.CR2", TestRaws.Cr2(Picture, TestRaws.Jpeg(16, 12), TestRaws.LosslessJpeg(1200, 800)));
            var jpg = NewFile("photo.jpg", Picture);

            string? TrackedOf(string path, bool? isTracked) => PreparedPhoto.Of(Candidate(Path.GetFileName(path)), path, isTracked) is { } photo ? photo.Data.Tracked ?? "not recorded" : null;

            (TrackedOf(eye, null), TrackedOf(eye, true), TrackedOf(eye, false)).Should().Be(("Eye", "Eye", null));
            (TrackedOf(nothing, null), TrackedOf(nothing, true), TrackedOf(nothing, false)).Should().Be(("Nothing", null, "Nothing"));
            (TrackedOf(withoutRecord, null), TrackedOf(withoutRecord, true), TrackedOf(withoutRecord, false)).Should().Be(("not recorded", null, "not recorded"));
            (TrackedOf(older, null), TrackedOf(older, true), TrackedOf(older, false)).Should().Be(("not recorded", null, "not recorded"));
            (TrackedOf(jpg, null), TrackedOf(jpg, true), TrackedOf(jpg, false)).Should().Be(("not recorded", null, "not recorded"));
        }

        [Test]
        public void OfAnAnimalWhatItCanBeMeasuredByIsKept()
        {
            var cr3 = NewFile("1.CR3", RawOf(100));
            var cr2 = NewFile("2.CR2", TestRaws.Cr2(Picture, TestRaws.Jpeg(16, 12), TestRaws.LosslessJpeg(1200, 800)));
            var jpg = NewFile("3.jpg", Picture);

            foreach (var answer in new[] { CategoryAnswer.Bird, CategoryAnswer.Mammal, CategoryAnswer.OtherAnimal })
            {
                Kept(cr3, answer).Should().BeEquivalentTo((SmallCopy.Of(new FileInfo(cr3)).Id + ".cr3.gz", SmallCopy.Of(new FileInfo(cr3)).Zipped));
                Kept(cr2, answer).Should().BeEquivalentTo((SmallCopy.IdOf(Picture) + ".jpg", Picture));
                Kept(jpg, answer).Should().BeEquivalentTo((PhotoPicture.IdOfJpg(Picture) + ".jpg", Picture));
            }

            (string, byte[]) Kept(string path, CategoryAnswer answer) => PreparedPhoto.Of(Candidate(Path.GetFileName(path)), path, null)!.CopyFor(answer);
        }

        [Test]
        public void OfAnythingElseThePictureShownIsKept()
        {
            var path = NewFile("1.CR3", RawOf(100));
            var photo = PreparedPhoto.Of(Candidate("1.CR3"), path, null)!;
            File.Delete(path);

            foreach (var answer in new[] { CategoryAnswer.Landscape, CategoryAnswer.People, CategoryAnswer.Buildings, CategoryAnswer.Vehicles, CategoryAnswer.Plants, CategoryAnswer.SomethingElse })
                photo.CopyFor(answer).Should().BeEquivalentTo((photo.Id + ".small.jpg", photo.Picture));
        }

        [TestCase("1.CR3")]
        [TestCase("1.CR2")]
        [TestCase("1.jpg")]
        public void AnAnimalWhoseFileIsGoneOrAnotherPhotoNowIsntKept(string name)
        {
            byte[] ContentOf(byte red)
            {
                var picture = TestRaws.Jpeg(1200, 800, new Rgb24(red, 80, 60));
                return Path.GetExtension(name) switch { ".CR3" => RawOf(red), ".CR2" => TestRaws.Cr2(picture, TestRaws.Jpeg(16, 12), TestRaws.LosslessJpeg(1200, 800)), _ => picture };
            }
            var path = NewFile(name, ContentOf(100));
            var photo = PreparedPhoto.Of(Candidate(name), path, null)!;

            File.WriteAllBytes(path, ContentOf(200));
            FluentActions.Invoking(() => photo.CopyFor(CategoryAnswer.Bird)).Should().Throw<InvalidDataException>().WithMessage("*another photo now*");
            File.Delete(path);
            FluentActions.Invoking(() => photo.CopyFor(CategoryAnswer.Bird)).Should().Throw<InvalidDataException>().WithMessage($"*{path} isn't there any more*");
        }

        // One taken over from before the tool has only its time and its camera on its line
        [Test]
        public void ASmallCopyTellsTheRest()
        {
            var raw = NewFile("1.CR3", TestCanonAutofocus.Cr3(Picture, TestCanonAutofocus.MakerNote(), TestCanonAutofocus.TimedMetadata(TestCanonAutofocus.Animal, TestCanonAutofocus.Eye, 5000, 3000, 200, 200), TestCanonAutofocus.Exposure600()));
            var copy = SmallCopy.Of(new FileInfo(raw));
            var copyPath = NewFile(copy.Id + ".cr3.gz", copy.Zipped);
            var sample = new SamplePhoto(copy.Id, SampleCategory.Animal, "1.CR3", "<library>/2024", copy.Camera, copy.Taken, default, copy.Id + ".cr3.gz");
            var listed = LibraryReader.Read(new LibraryPhoto("1.CR3", 0, default, false, null, null, null, null, null, null, null, null, null, null, null), raw, null);

            var photo = PreparedPhoto.Of(sample, copyPath, raw);

            photo.Should().BeEquivalentTo(new { sample.Id, sample.Name, sample.Folder, sample.Camera, sample.Taken, Path = raw, Data = PhotoData.Of(listed, "Eye") });
            (photo.Data.Aperture, photo.Data.FocalLength, photo.Data.Iso).Should().Be((4, 600, 400));
            SizeOf(photo.Picture).Should().Be((1200, 800));
        }

        [Test]
        public void TheDataOnItsLineCount()
        {
            var data = new PhotoData(1200, 800, 6, "a lens", 1, 2, 3, 4, "Nothing");
            var copy = SmallCopy.Of(new FileInfo(NewFile("1.CR3", RawOf(100))));

            PreparedPhoto.Of(new SamplePhoto(copy.Id, null, "1.CR3", null, null, null, default, "a", data), NewFile(copy.Id + ".cr3.gz", copy.Zipped), null).Data.Should().Be(data);
        }

        // The camera's own lies as the camera was held, the small one is upright already
        [TestCase("a.jpg", 800, 1200)]
        [TestCase("a.small.jpg", 1200, 800)]
        public void APictureKeptIsShownUpright(string copyName, int width, int height)
        {
            var sample = new SamplePhoto("a", null, "1.CR2", null, null, null, default, copyName, new PhotoData(1200, 800, 6, null, null, null, null, null, null));

            SizeOf(PreparedPhoto.Of(sample, NewFile(copyName, Picture), null).Picture).Should().Be((width, height));
        }
    }
}
