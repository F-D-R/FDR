using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using FDR.Tools.Library;
using FDR.Tools.Library.Test;
using Newtonsoft.Json;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class SmallCopyTest : TuningTestBase
    {
        private byte[] Unzipped(SmallCopy copy, string name)
        {
            var zippedPath = Path.Combine(tempFolderPath, "copy" + SmallCopy.Extension);
            File.WriteAllBytes(zippedPath, copy.Zipped);
            SmallCopy.Unzip(zippedPath, Path.Combine(tempFolderPath, name));
            return File.ReadAllBytes(Path.Combine(tempFolderPath, name));
        }

        [Test]
        public void OnlyTheRawImageDataIsBlanked()
        {
            var raw = NewRaw("photos", "photo.CR3");
            var before = File.ReadAllBytes(raw.FullName);

            var after = Unzipped(SmallCopy.Of(raw), "copy.CR3");

            // The test RAWs' raw image data, between the full-size JPEG and the timed metadata, is 7,000 bytes of C3
            var start = before.AsSpan().IndexOf(Enumerable.Repeat((byte)0xC3, 7000).ToArray());
            var expected = before.ToArray();
            expected.AsSpan(start, 7000).Clear();
            after.Should().Equal(expected);
        }

        [Test]
        public void ItMeasuresAsThePhoto()
        {
            var raw = NewRaw("photos", "photo.CR3");
            Unzipped(SmallCopy.Of(raw), "copy.CR3");

            var copy = new FileInfo(Path.Combine(tempFolderPath, "copy.CR3"));

            var measures = Measuring.Measure(raw, raw);
            measures.Place!.Tracked.Should().Be(TrackedPart.Eye, "else the test wouldn't see the camera's records missing");
            JsonConvert.SerializeObject(Measuring.Measure(copy, copy)).Should().Be(JsonConvert.SerializeObject(measures));
        }

        [Test]
        public void ItTellsTheCameraAndTheTime()
        {
            var copy = SmallCopy.Of(NewRaw("photos", "photo.CR3"));

            copy.Camera.Should().Be(TestCanonAutofocus.R5MarkII);
            copy.Taken.Should().NotBeNull();
        }

        [Test]
        public void ThePhotoIsOnlyRead()
        {
            var raw = NewRaw("photos", "photo.CR3");
            var before = (File.ReadAllBytes(raw.FullName), raw.LastWriteTimeUtc);

            SmallCopy.Of(raw);

            File.ReadAllBytes(raw.FullName).Should().Equal(before.Item1);
            File.GetLastWriteTimeUtc(raw.FullName).Should().Be(before.LastWriteTimeUtc);
            Directory.GetFiles(raw.DirectoryName!).Should().Equal(raw.FullName);
        }

        [Test]
        public void TheIdIsThePicturesWhateverTheFile()
        {
            var id = SmallCopy.Of(NewRaw("photos", "photo.CR3")).Id;
            var changed = new FileInfo(Path.Combine(NewFolder("elsewhere"), "renamed.cr3"));
            File.WriteAllBytes(changed.FullName, TestCanonAutofocus.Cr3(TestRaws.Jpeg(1200, 800, new(100, 80, 60)), TestCanonAutofocus.MakerNote(), null));

            SmallCopy.Of(changed).Id.Should().Be(id).And.MatchRegex("^[0-9a-f]{16}$");
            SmallCopy.Of(NewRaw("photos", "another.CR3", 200)).Id.Should().NotBe(id);
        }

        [Test]
        public void ItsUnzippedInMemoryAsFromItsFile()
        {
            var copy = SmallCopy.Of(NewRaw("photos", "photo.CR3"));

            copy.Unzip().Should().Equal(Unzipped(copy, "copy.CR3"));
        }

        [Test]
        public void OnlyACr3HasOne()
        {
            var raw = new FileInfo(Path.Combine(tempFolderPath, "photo.CR2"));
            File.WriteAllBytes(raw.FullName, TestRaws.Cr2(TestRaws.Jpeg(64, 48), TestRaws.Jpeg(16, 12), TestRaws.LosslessJpeg(64, 48)));

            FluentActions.Invoking(() => SmallCopy.Of(raw)).Should().Throw<InvalidDataException>().WithMessage("*photo.CR2 isn't a CR3*");
        }

        [Test]
        public void ADamagedPhotoHasNone()
        {
            var raw = NewRaw("photos", "photo.CR3");
            File.WriteAllBytes(raw.FullName, RawOf(100)[..2000]);

            FluentActions.Invoking(() => SmallCopy.Of(raw)).Should().Throw<InvalidDataException>();
        }
    }
}
