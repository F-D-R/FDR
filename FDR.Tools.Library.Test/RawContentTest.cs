using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using AwesomeAssertions;
using MetadataExtractor.Formats.Exif;
using static MetadataExtractor.DirectoryExtensions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;

namespace FDR.Tools.Library.Test
{
    // What a conversion reads of a RAW (its JPEG images and its metadata, see RawContent) and what it writes into the JPG (see
    // ExifBlock)
    [TestFixture]
    public class RawContentTest
    {
        private static byte[] Cr3()
        {
            return TestRaws.Cr3(TestRaws.Jpeg(64, 48), TestRaws.Jpeg(32, 24), TestRaws.Jpeg(16, 12));
        }

        private static byte[] LargestJpegOf(byte[] raw, string fileName)
        {
            var file = new FileParts(raw);
            return RawContent.Read(file, fileName, true).ReadLargestJpeg(file, out _, out _, out _);
        }

        [Test]
        public void ReadInPartsItGivesWhatTheWholeFileGives()
        {
            // The start of the file, then the parts the structures point to (as on the NAS), here with a start that holds almost
            // nothing, so nearly every part is read on its own
            var bytes = Cr3();
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".CR3");
            File.WriteAllBytes(path, bytes);
            try
            {
                using var handle = File.OpenHandle(path);
                var parts = new FileParts(handle, 64);
                var content = RawContent.Read(parts, path, true);
                var whole = new FileParts(bytes);
                var wholeContent = RawContent.Read(whole, path, true);

                content.ReadLargestJpeg(parts, out int width, out int height, out _).Should().Equal(wholeContent.ReadLargestJpeg(whole, out _, out _, out _));
                (width, height).Should().Be((64, 48));
                content.JpegAreas.Should().Equal(wholeContent.JpegAreas);
                content.Metadata.ExifEntries.Select(entry => entry.Tag).Should().Equal(wholeContent.Metadata.ExifEntries.Select(entry => entry.Tag)).And.NotBeEmpty();
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Test]
        public void ADamagedImageIsAnErrorRatherThanASmallerOne()
        {
            // The full-size JPEG cut off: the preview would do, but nobody would notice the smaller JPG
            var full = TestRaws.Jpeg(64, 48);
            var raw = TestRaws.Cr3(full[..^10], TestRaws.Jpeg(32, 24), TestRaws.Jpeg(16, 12));

            System.Action read = () => LargestJpegOf(raw, "a.CR3");

            read.Should().Throw<InvalidDataException>().WithMessage("Its JPEG image isn't whole: *");
        }

        // Of a RAW with images of 640x480, 320x240 or the given size, and 160x120
        [TestCase(100, 320, 240, 160)]
        [TestCase(160, 320, 240, 160)]
        [TestCase(161, 320, 240, 320)]
        [TestCase(320, 320, 240, 320)]
        [TestCase(321, 320, 240, 640)]
        [TestCase(641, 320, 240, 640)]
        [TestCase(300, 240, 320, 640, Description = "one of another shape isn't the whole photo, or has black bars")]
        [TestCase(300, 320, 214, 640)]
        [TestCase(300, 320, 238, 320, Description = "nearly the same shape, only rounded")]
        public void TheSmallestImageWithASideIsRead(int side, int width, int height, int expectedWidth)
        {
            var file = new FileParts(TestRaws.Cr3(TestRaws.Jpeg(640, 480), TestRaws.Jpeg(width, height), TestRaws.Jpeg(160, 120)));

            var jpeg = RawContent.Read(file, "a.CR3", false).ReadJpegOfSide(file, side, out var readWidth, out var readHeight, out _);

            readWidth.Should().Be(expectedWidth);
            Image.Identify(jpeg).Size.Should().Be(new Size(readWidth, readHeight));
        }

        [Test]
        public void TheImageReadHasItsOwnColorSpace()
        {
            var file = new FileParts(TestRaws.Dng(TestRaws.Jpeg(640, 480), 3, 1));

            RawContent.Read(file, "a.DNG", false).ReadJpegOfSide(file, 100, out _, out _, out var colorSpace);

            colorSpace.Should().Be(3);
        }

        [Test]
        public void ARawWithoutAJpegImageIsAnError()
        {
            var raw = TestRaws.Crw(new byte[1000], 0, new DateTime(2004, 7, 3));

            System.Action read = () => LargestJpegOf(raw, "a.CRW");

            read.Should().Throw<InvalidDataException>().WithMessage("It has no JPEG image.");
        }

        [Test]
        public void AStructurePastTheEndIsAnError()
        {
            // A RAW cut off (e.g. a copy that didn't finish)
            var raw = Cr3();

            System.Action read = () => LargestJpegOf(raw[..^100], "a.CR3");

            read.Should().Throw<InvalidDataException>().WithMessage("The box mdat runs past its container*");
        }

        [Test]
        public void OnlyTheRawFormatsAreRead()
        {
            RawContent.CanRead("a.cr3").Should().BeTrue();
            RawContent.CanRead("a.NEF").Should().BeTrue();
            RawContent.CanRead("a.arw").Should().BeTrue();
            RawContent.CanRead("a.dng").Should().BeTrue();
            RawContent.CanRead("a.JPG").Should().BeFalse();
            RawContent.CanRead("a.tif").Should().BeFalse();

            System.Action read = () => RawContent.Read(new FileParts(Cr3()), "a.tif", true);

            read.Should().Throw<InvalidDataException>().WithMessage("It isn't a RAW that can be converted, only CR3, CR2, CRW, DNG, NEF, ARW files are.");
        }

        [TestCase(0, 1)]
        [TestCase(90, 6)]
        [TestCase(180, 3)]
        [TestCase(270, 8)]
        [TestCase(-90, 8)]
        [TestCase(450, 6)]
        [TestCase(45, 1)]
        public void ACrwsRotationIsTheOrientationThatShowsItUpright(int rotation, int orientation)
        {
            RawContent.OrientationOf(rotation).Should().Be((ushort)orientation);
        }

        // The longest focal length, the shortest, and how many units make a millimetre, at 23 to 25 of the camera settings
        [TestCase(40, 17, 1, 26, 17.0, 40.0)]
        [TestCase(900, 900, 5, 49, 180.0, 180.0)]
        [TestCase(0, 17, 1, 26, null, null)]
        [TestCase(40, 0, 1, 26, null, null)]
        [TestCase(40, 17, 0, 26, null, null)]
        [TestCase(40, 17, 1, 25, null, null)]
        public void ACrwTellsItsSizeAndItsLensFocalLengths(int longest, int shortest, int unit, int length, double? shortestInMillimetres, double? longestInMillimetres)
        {
            var settings = new ushort[49];
            (settings[23], settings[24], settings[25]) = ((ushort)longest, (ushort)shortest, (ushort)unit);

            var content = RawContent.Read(new FileParts(TestRaws.Crw(TestRaws.Jpeg(48, 32), 90, new DateTime(2004, 7, 3), settings[..length])), "a.CRW", true);

            content.CrwSize.Should().Be((3072, 2048));
            content.CrwFocalLengths.Should().Be(shortestInMillimetres == null ? null : (shortestInMillimetres.Value, longestInMillimetres!.Value));
        }

        [Test]
        public void ARawOfAnotherFormatHasItsSizeAndLensInItsExif()
        {
            var content = RawContent.Read(new FileParts(Cr3()), "a.CR3", true);

            content.CrwSize.Should().BeNull();
            content.CrwFocalLengths.Should().BeNull();
        }

        [Test]
        public void AnExifTheJpegHasIsReplaced()
        {
            // A DNG's preview may have an EXIF of its own: the JPG has the RAW's only, right after the start marker
            byte[] jpeg;
            using (var image = new Image<Rgb24>(32, 24))
            {
                var profile = new ExifProfile();
                profile.SetValue(ExifTag.Software, "the preview's");
                image.Metadata.ExifProfile = profile;
                using var stream = new MemoryStream();
                image.SaveAsJpeg(stream);
                jpeg = stream.ToArray();
            }
            var metadata = new RawMetadata();
            metadata.ImageEntries.Add(TiffEntry.Ascii(ExifBlock.MakeTag, TestRaws.Make));

            var jpg = ExifBlock.WithExif(jpeg, 32, 24, metadata, false);

            jpg[2..4].Should().Equal(0xFF, 0xE1);
            Enumerable.Range(0, jpg.Length - 6).Count(at => jpg.AsSpan(at, 6).SequenceEqual("Exif\0\0"u8)).Should().Be(1);
            var image0 = MetadataExtractor.ImageMetadataReader.ReadMetadata(new MemoryStream(jpg)).OfType<ExifIfd0Directory>().Single();
            image0.GetString(ExifDirectoryBase.TagMake).Should().Be(TestRaws.Make);
            image0.ContainsTag(ExifDirectoryBase.TagSoftware).Should().BeFalse();
            using var decoded = Image.Load(jpg);
            decoded.Width.Should().Be(32);
        }

        [Test]
        public void AnExifTooLongForAJpgIsAnError()
        {
            // An APP1 segment holds 64 KB at most
            var metadata = new RawMetadata();
            metadata.ExifEntries.Add(TiffEntry.Undefined(0x9286, new byte[40000]));
            metadata.ExifEntries.Add(TiffEntry.Undefined(0xA40B, new byte[30000]));

            System.Action write = () => ExifBlock.WithExif(TestRaws.Jpeg(16, 12), 16, 12, metadata, false);

            write.Should().Throw<InvalidDataException>().WithMessage("The EXIF data is too long for a JPG (* bytes).");
        }
    }
}
