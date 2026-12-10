using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using AwesomeAssertions;
using MetadataExtractor.Formats.Exif;
using static MetadataExtractor.DirectoryExtensions;
using MetadataExtractor.Formats.Jpeg;
using SixLabors.ImageSharp;

namespace FDR.Tools.Library.Test
{
    // A conversion makes each RAW's JPG of the largest JPEG image the RAW holds, with the RAW's EXIF, next to it or where the
    // pattern says, and leaves a RAW that has a JPG alone
    [TestFixture]
    public class ConversionTest : TempFolderTestBase
    {
        private static readonly DateTime RawDate = new(2024, 5, 17, 4, 12, 34, DateTimeKind.Utc);

        private string WriteRaw(string name, byte[] bytes, string? folderPath = null)
        {
            var path = Path.Combine(folderPath ?? tempFolderPath, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
            File.SetLastWriteTimeUtc(path, RawDate);
            return path;
        }

        private static byte[] Cr3(int width = 64, int height = 48)
        {
            return TestRaws.Cr3(TestRaws.Jpeg(width, height), TestRaws.Jpeg(32, 24), TestRaws.Jpeg(16, 12));
        }

        private static IReadOnlyList<MetadataExtractor.Directory> MetadataOf(string path)
        {
            return MetadataExtractor.ImageMetadataReader.ReadMetadata(path);
        }

        private static (int Width, int Height) SizeOf(string path)
        {
            var jpeg = MetadataOf(path).OfType<JpegDirectory>().Single();
            return (jpeg.GetImageWidth(), jpeg.GetImageHeight());
        }

        // The EXIF every test RAW has (see TestRaws): the camera, the date, the exposure, the GPS position, the JPEG's size, and
        // not the maker note or the sensor's color filter pattern
        private static void ShouldHaveTheRawsExif(string jpgPath, string make, int orientation, int width, int height)
        {
            var metadata = MetadataOf(jpgPath);
            metadata.Sum(directory => directory.Errors.Count).Should().Be(0);
            var image = metadata.OfType<ExifIfd0Directory>().Single();
            image.GetString(ExifDirectoryBase.TagMake).Should().Be(make);
            image.GetInt32(ExifDirectoryBase.TagOrientation).Should().Be(orientation);
            image.GetString(ExifDirectoryBase.TagDateTime).Should().Be(TestRaws.DateTaken);
            image.ContainsTag(0x0111).Should().BeFalse("the RAW's strips aren't the JPG's");
            image.ContainsTag(0x0103).Should().BeFalse("nor is its compression");

            var exif = metadata.OfType<ExifSubIfdDirectory>().Single();
            exif.GetString(ExifDirectoryBase.TagDateTimeOriginal).Should().Be(TestRaws.DateTaken);
            exif.GetRational(ExifDirectoryBase.TagExposureTime).Should().Be(new MetadataExtractor.Rational(1, 250));
            exif.GetInt32(ExifDirectoryBase.TagIsoEquivalent).Should().Be(TestRaws.Iso);
            exif.GetByteArray(ExifDirectoryBase.TagExifVersion).Should().Equal("0231"u8.ToArray());
            exif.GetInt32(ExifDirectoryBase.TagExifImageWidth).Should().Be(width);
            exif.GetInt32(ExifDirectoryBase.TagExifImageHeight).Should().Be(height);
            exif.ContainsTag(ExifDirectoryBase.TagMakernote).Should().BeFalse("its offsets would point into nothing");
            exif.ContainsTag(ExifDirectoryBase.TagCfaPattern).Should().BeFalse("it's the sensor's");

            var gps = metadata.OfType<GpsDirectory>().Single();
            gps.GetGeoLocation()!.Value.Latitude.Should().BeApproximately(47 + 30 / 60.0 + 15 / 3600.0, 0.000001);

            using var decoded = Image.Load(jpgPath);
            (decoded.Width, decoded.Height).Should().Be((width, height));
        }

        [Test]
        public void ACr2GivesItsFullSizeJpegWithItsExif()
        {
            // Not the lossless sensor data, larger as it is, nor the thumbnail
            var raw = WriteRaw("a.CR2", TestRaws.Cr2(TestRaws.Jpeg(96, 64), TestRaws.Jpeg(16, 12), TestRaws.LosslessJpeg(4000, 3000)));
            var jpg = Path.Combine(tempFolderPath, "a.JPG");

            new Conversion(reporter).ConvertFile(new FileInfo(raw), jpg, new ConvertConfig());

            ShouldHaveTheRawsExif(jpg, TestRaws.Make, 6, 96, 64);
            MetadataOf(jpg).OfType<ExifInteropDirectory>().Single().GetString(1).Should().Be("R98");
            File.GetLastWriteTimeUtc(jpg).Should().Be(RawDate, "the JPG has the RAW's date");
        }

        [Test]
        public void ANefGivesItsPreviewWithItsExifInLittleEndian()
        {
            // A big-endian TIFF: the values are turned around, the texts and bytes stay
            var raw = WriteRaw("a.NEF", TestRaws.Nef(TestRaws.Jpeg(80, 60)));
            var jpg = Path.Combine(tempFolderPath, "a.jpg");

            new Conversion(reporter).ConvertFile(new FileInfo(raw), jpg, new ConvertConfig());

            ShouldHaveTheRawsExif(jpg, "NIKON CORPORATION", 8, 80, 60);
        }

        [Test]
        public void AnArwGivesItsFullSizeJpegWithItsExif()
        {
            // The full-size JPEG of the third directory, not the preview of the first nor the thumbnail of the second
            var raw = WriteRaw("a.ARW", TestRaws.Arw(TestRaws.Jpeg(80, 54), TestRaws.Jpeg(160, 106)));
            var jpg = Path.Combine(tempFolderPath, "a.JPG");

            new Conversion(reporter).ConvertFile(new FileInfo(raw), jpg, new ConvertConfig());

            ShouldHaveTheRawsExif(jpg, "SONY", 6, 160, 106);
        }

        [Test]
        public void ACr3GivesItsFullSizeJpegWithItsExif()
        {
            // Not the preview or the thumbnail, and not the sensor data of the second track
            var raw = WriteRaw("a.CR3", Cr3(64, 48));
            var jpg = Path.Combine(tempFolderPath, "a.JPG");

            new Conversion(reporter).ConvertFile(new FileInfo(raw), jpg, new ConvertConfig());

            ShouldHaveTheRawsExif(jpg, TestRaws.Make, 3, 64, 48);
        }

        [TestCase(0, 1)]
        [TestCase(90, 6)]
        [TestCase(180, 3)]
        [TestCase(270, 8)]
        public void ACrwGivesItsJpegWithItsCameraDateAndOrientation(int rotation, int orientation)
        {
            // Its metadata isn't EXIF: the camera, the date and the orientation are made into EXIF. DPP's recipe after it doesn't
            // matter.
            var taken = new DateTime(2004, 7, 3, 18, 45, 10);
            var raw = WriteRaw("a.CRW", TestRaws.Crw(TestRaws.Jpeg(48, 32), rotation, taken).Concat(HashFileTest.RecipeTrailer(500)).ToArray());
            var jpg = Path.Combine(tempFolderPath, "a.JPG");

            new Conversion(reporter).ConvertFile(new FileInfo(raw), jpg, new ConvertConfig());

            SizeOf(jpg).Should().Be((48, 32));
            var metadata = MetadataOf(jpg);
            var image = metadata.OfType<ExifIfd0Directory>().Single();
            image.GetString(ExifDirectoryBase.TagMake).Should().Be(TestRaws.Make);
            image.GetString(ExifDirectoryBase.TagModel).Should().Be(TestRaws.Model);
            image.GetInt32(ExifDirectoryBase.TagOrientation).Should().Be(orientation);
            image.GetString(ExifDirectoryBase.TagDateTime).Should().Be("2004:07:03 18:45:10");
            var exif = metadata.OfType<ExifSubIfdDirectory>().Single();
            exif.GetString(ExifDirectoryBase.TagDateTimeOriginal).Should().Be("2004:07:03 18:45:10");
            exif.GetByteArray(ExifDirectoryBase.TagExifVersion).Should().Equal("0230"u8.ToArray(), "a RAW without one gets one");
            exif.GetInt32(ExifDirectoryBase.TagExifImageWidth).Should().Be(48);
        }

        [Test]
        public void WithoutCopyExifTheJpgIsTheRawsImageAsItIs()
        {
            var full = TestRaws.Jpeg(64, 48);
            var raw = WriteRaw("a.CR3", TestRaws.Cr3(full, TestRaws.Jpeg(32, 24), TestRaws.Jpeg(16, 12)));
            var jpg = Path.Combine(tempFolderPath, "a.JPG");

            new Conversion(reporter).ConvertFile(new FileInfo(raw), jpg, new ConvertConfig() { CopyExif = false });

            File.ReadAllBytes(jpg).Should().Equal(full);
        }

        [Test]
        public void AConvertedJpgGetsItsHashFile()
        {
            // Made of the bytes the JPG was written of, as Hash would make it: hidden, with the JPG's date. So a later Hash, e.g.
            // the import's hash action, leaves the JPG to Verify instead of reading it back.
            var raw = WriteRaw("a.CR3", Cr3());
            var jpg = Path.Combine(tempFolderPath, "a.JPG");

            new Conversion(reporter).ConvertFile(new FileInfo(raw), jpg, new ConvertConfig());

            var md5 = Path.Combine(tempFolderPath, ".a.JPG.md5");
            HashFile.Parse(File.ReadAllText(md5)).ToText().Should().Be(HashFile.Compute(new FileInfo(jpg)).ToText());
            File.GetAttributes(md5).HasFlag(FileAttributes.Hidden).Should().BeTrue();
            File.GetLastWriteTimeUtc(md5).Should().Be(RawDate);
            reporter.Of(MessageType.Warning).Should().BeEmpty();
        }

        [Test]
        public void WithoutHashTheJpgGetsNoHashFile()
        {
            var raw = WriteRaw("a.CR3", Cr3());

            new Conversion(reporter).ConvertFile(new FileInfo(raw), Path.Combine(tempFolderPath, "a.JPG"), new ConvertConfig() { Hash = false });

            Directory.GetFiles(tempFolderPath).Select(f => Path.GetFileName(f)).Should().BeEquivalentTo("a.CR3", "a.JPG");
        }

        [Test]
        public void AJpgThatIsntWholeGetsNoHashFile()
        {
            // Verify doesn't check the structure of a photo that matches its hash file, so only a whole JPG gets one. The RAW's
            // image is checked as it's read, so this guards against a broken EXIF insertion: the JPG is left to Hash, which marks it.
            var jpg = Path.Combine(tempFolderPath, "a.JPG");
            var bytes = TestRaws.Jpeg(64, 48)[..^20];
            File.WriteAllBytes(jpg, bytes);

            new Verify(reporter).WriteHashFileOfNewPhoto(jpg, bytes, RawDate);

            Directory.GetFiles(tempFolderPath).Select(f => Path.GetFileName(f)).Should().BeEquivalentTo("a.JPG");
            reporter.Of(MessageType.Warning).Should().ContainSingle().Which.Should().StartWith("a.JPG isn't whole, so it got no hash file: ");
        }

        [Test]
        public void AHashFileThatCantBeWrittenLeavesTheJpgWithAWarning()
        {
            // The JPG is complete, so it's no failure of the conversion: Hash makes its hash file later, reading it back
            var raw = WriteRaw("a.CR3", Cr3());
            Directory.CreateDirectory(Path.Combine(tempFolderPath, ".a.JPG.md5"));

            new Conversion(reporter).ConvertFile(new FileInfo(raw), Path.Combine(tempFolderPath, "a.JPG"), new ConvertConfig());

            File.Exists(Path.Combine(tempFolderPath, "a.JPG")).Should().BeTrue();
            reporter.Of(MessageType.Warning).Should().ContainSingle().Which.Should().StartWith("a.JPG got no hash file, Hash makes it: ");
        }

        [Test]
        public void AnOldHashFileOfTheJpgsNameIsReplaced()
        {
            // Its photo is gone (the JPG's name was free), so it's a leftover, e.g. of a JPG deleted by hand
            var raw = WriteRaw("a.CR3", Cr3());
            var jpg = Path.Combine(tempFolderPath, "a.JPG");
            var md5 = Path.Combine(tempFolderPath, ".a.JPG.md5");
            File.WriteAllText(md5, "an old one");
            File.SetAttributes(md5, FileAttributes.Hidden);

            new Conversion(reporter).ConvertFile(new FileInfo(raw), jpg, new ConvertConfig());

            HashFile.Parse(File.ReadAllText(md5)).ToText().Should().Be(HashFile.Compute(new FileInfo(jpg)).ToText());
            File.GetLastWriteTimeUtc(md5).Should().Be(RawDate);
        }

        [Test]
        public void AJpgThatExistsIsntOverwritten()
        {
            var raw = WriteRaw("a.CR3", Cr3());
            var jpg = Path.Combine(tempFolderPath, "a.JPG");
            File.WriteAllText(jpg, "the camera's");

            System.Action convert = () => new Conversion(reporter).ConvertFile(new FileInfo(raw), jpg, new ConvertConfig());

            convert.Should().Throw<IOException>().WithMessage($"Destination file already exists: {jpg}");
            File.ReadAllText(jpg).Should().Be("the camera's");
            Directory.GetFiles(tempFolderPath).Select(f => Path.GetFileName(f)).Should().BeEquivalentTo("a.CR3", "a.JPG");
        }

        [Test]
        public void TheJpgIsWrittenUnderATemporaryNameFirst()
        {
            // So a conversion cut off while it writes leaves no broken JPG under its name, which the next run would take for
            // finished; unlike the import's JPG, which is written under its name at once (see ImportTest)
            var raw = WriteRaw("a.CR3", Cr3());
            var names = new ConcurrentQueue<string>();
            using var watcher = new FileSystemWatcher(tempFolderPath);
            watcher.Created += (_, e) => names.Enqueue("created " + e.Name);
            watcher.Renamed += (_, e) => names.Enqueue($"renamed {e.OldName} to {e.Name}");
            watcher.EnableRaisingEvents = true;

            new Conversion(reporter).ConvertFile(new FileInfo(raw), Path.Combine(tempFolderPath, "a.JPG"), new ConvertConfig() { Hash = false });

            // The events come in order, so once a file written after the conversion is seen, its files were seen too
            File.WriteAllText(Path.Combine(tempFolderPath, "last"), "");
            SpinWait.SpinUntil(() => names.Contains("created last"), TimeSpan.FromSeconds(10)).Should().BeTrue();
            names.Should().Equal("created .a.JPG" + Conversion.TemporaryEnd, "renamed .a.JPG" + Conversion.TemporaryEnd + " to a.JPG", "created last");
        }

        [Test]
        public void TheTemporaryNameIsAHelperFiles()
        {
            Verify.IsHelperFile(".a.JPG" + Conversion.TemporaryEnd).Should().BeTrue("a leftover isn't taken for a photo");
        }

        [Test]
        public void AFoldersRawsGetTheirJpgsAndTheOnesWithAJpgAreLeftAlone()
        {
            // b has the camera's JPG, c a .jpeg, d one whose name differs in case only (on Windows the same name); e.CR2 and e.CR3
            // would make the same JPG: the first one by name makes it
            WriteRaw("a.CR3", Cr3());
            WriteRaw("b.CR3", Cr3());
            File.WriteAllText(Path.Combine(tempFolderPath, "b.JPG"), "the camera's");
            WriteRaw("c.CR3", Cr3());
            File.WriteAllText(Path.Combine(tempFolderPath, "c.jpeg"), "the camera's");
            WriteRaw("d.CR3", Cr3());
            File.WriteAllText(Path.Combine(tempFolderPath, "D.jpg"), "the camera's");
            WriteRaw("e.CR2", TestRaws.Cr2(TestRaws.Jpeg(96, 64), TestRaws.Jpeg(16, 12), TestRaws.LosslessJpeg(4000, 3000)));
            WriteRaw("e.CR3", Cr3());

            new Conversion(reporter).ConvertFilesInFolder(tempFolder, new ConvertConfig() { ExtensionCase = CharacterCasing.upper });

            Directory.GetFiles(tempFolderPath).Select(f => Path.GetFileName(f)).Should().BeEquivalentTo(
                "a.CR3", "a.JPG", ".a.JPG.md5", "b.CR3", "b.JPG", "c.CR3", "c.jpeg", "d.CR3", "D.jpg", "e.CR2", "e.CR3", "e.JPG", ".e.JPG.md5");
            File.ReadAllText(Path.Combine(tempFolderPath, "b.JPG")).Should().Be("the camera's");
            File.ReadAllText(Path.Combine(tempFolderPath, "c.jpeg")).Should().Be("the camera's");
            File.ReadAllText(Path.Combine(tempFolderPath, "D.jpg")).Should().Be("the camera's");
            SizeOf(Path.Combine(tempFolderPath, "e.JPG")).Should().Be((96, 64), "it's the CR2's");
            File.GetLastWriteTimeUtc(Path.Combine(tempFolderPath, "a.JPG")).Should().Be(RawDate);

            reporter.Of(MessageType.Verbose).Should().Contain("b.CR3 has a JPG already, skipping it: b.JPG")
                .And.Contain("c.CR3 has a JPG already, skipping it: c.jpeg")
                .And.Contain("d.CR3 has a JPG already, skipping it: D.jpg");
            reporter.Of(MessageType.Warning).Should().Equal("e.CR3 would make the same JPG as e.CR2, skipping it: e.JPG");
            reporter.Of(MessageType.Error).Should().BeEmpty();
            reporter.Of(MessageType.Success).Should().ContainSingle().Which.Should().EndWith("folder succeeded: 2 files were converted, 4 skipped as they have a JPG.");
        }

        [Test]
        public void AMarkedRawWhoseJpgExistsIsSkipped()
        {
            // Its JPG is named after it without the marker of an invalid file, so the one there is found, and no second JPG is
            // made under the marked name
            WriteRaw("a_invalid.CR3", Cr3());
            File.WriteAllText(Path.Combine(tempFolderPath, "a.jpg"), "the camera's");

            new Conversion(reporter).ConvertFilesInFolder(tempFolder, new ConvertConfig());

            Directory.GetFiles(tempFolderPath).Select(f => Path.GetFileName(f)).Should().BeEquivalentTo("a_invalid.CR3", "a.jpg");
            reporter.Of(MessageType.Verbose).Should().Contain("a_invalid.CR3 has a JPG already, skipping it: a.jpg");
        }

        [Test]
        public void RunAgainItConvertsNothing()
        {
            WriteRaw("a.CR3", Cr3());
            var config = new ConvertConfig();
            new Conversion(reporter).ConvertFilesInFolder(tempFolder, config);
            var jpg = File.ReadAllBytes(Path.Combine(tempFolderPath, "a.jpg"));

            new Conversion(reporter).ConvertFilesInFolder(tempFolder, config);

            File.ReadAllBytes(Path.Combine(tempFolderPath, "a.jpg")).Should().Equal(jpg);
            reporter.Of(MessageType.Success).Last().Should().EndWith("succeeded: 0 files were converted, 1 skipped as they have a JPG.");
        }

        [TestCase(CharacterCasing.upper, "a.cr3", "a.JPG")]
        [TestCase(CharacterCasing.lower, "a.CR3", "a.jpg")]
        [TestCase(CharacterCasing.unchanged, "a.CR3", "a.jpg")]
        [TestCase(CharacterCasing.unchanged, "a.cr3", "a.jpg")]
        public void TheJpgsExtensionHasTheConfigurationsCase(CharacterCasing extensionCase, string rawName, string jpgName)
        {
            // A RAW has no JPG extension of its own for unchanged to keep, so its JPG gets .jpg, as for lower
            WriteRaw(rawName, Cr3());

            new Conversion(reporter).ConvertFilesInFolder(tempFolder, new ConvertConfig() { ExtensionCase = extensionCase });

            Directory.GetFiles(tempFolderPath).Select(f => Path.GetFileName(f)).Should().BeEquivalentTo(rawName, jpgName, "." + jpgName + ".md5");
        }

        [Test]
        public void TheRawsOfARawFolderGetTheirJpgsAboveIt()
        {
            // Double dots go up; a JPG there counts as the RAW's as well
            var rawFolderPath = Path.Combine(tempFolderPath, "RAW");
            WriteRaw("a.CR3", Cr3(), rawFolderPath);
            WriteRaw("b.CR3", Cr3(), rawFolderPath);
            File.WriteAllText(Path.Combine(tempFolderPath, "b.jpg"), "the camera's");

            new Conversion(reporter).ConvertFilesInFolder(new DirectoryInfo(rawFolderPath), new ConvertConfig() { FilenamePattern = "../{name}" });

            Directory.GetFiles(tempFolderPath).Select(f => Path.GetFileName(f)).Should().BeEquivalentTo("a.jpg", ".a.jpg.md5", "b.jpg");
            Directory.GetFiles(rawFolderPath).Select(f => Path.GetFileName(f)).Should().BeEquivalentTo("a.CR3", "b.CR3");
            File.ReadAllText(Path.Combine(tempFolderPath, "b.jpg")).Should().Be("the camera's");
        }

        [Test]
        public void TheFolderOfThePatternIsMade()
        {
            WriteRaw("a.CR3", Cr3());

            new Conversion(reporter).ConvertFilesInFolder(tempFolder, new ConvertConfig() { FilenamePattern = "jpg/{name}_{counter:2}" });

            Directory.GetFiles(Path.Combine(tempFolderPath, "jpg")).Select(f => Path.GetFileName(f)).Should().BeEquivalentTo("a_01.jpg", ".a_01.jpg.md5");
            Directory.GetFiles(tempFolderPath, "*", SearchOption.AllDirectories).Should().NotContain(f => f.EndsWith(Conversion.TemporaryEnd));
        }

        [Test]
        public void ABrokenRawIsAnErrorAndTheOthersAreConverted()
        {
            WriteRaw("a.CR3", "not a raw"u8.ToArray());
            WriteRaw("b.CR3", Cr3());

            new Conversion(reporter).ConvertFilesInFolder(tempFolder, new ConvertConfig() { StopOnError = false });

            Directory.GetFiles(tempFolderPath).Select(f => Path.GetFileName(f)).Should().BeEquivalentTo("a.CR3", "b.CR3", "b.jpg", ".b.jpg.md5");
            reporter.Of(MessageType.Error).Should().HaveCount(2);
            reporter.Of(MessageType.Error)[0].Should().StartWith("Failed to convert a.CR3, skipping it: ");
            reporter.Of(MessageType.Error)[1].Should().EndWith("folder resulted in 1 errors: 1 files were converted, 0 skipped as they have a JPG.");
        }

        [Test]
        public void ABrokenRawStopsTheRunWithStopOnError()
        {
            WriteRaw("a.CR3", "not a raw"u8.ToArray());

            System.Action convert = () => new Conversion(reporter).ConvertFilesInFolder(tempFolder, new ConvertConfig());

            convert.Should().Throw<Exception>();
            Directory.GetFiles(tempFolderPath).Select(f => Path.GetFileName(f)).Should().Equal("a.CR3");
        }

        [Test]
        public void TheStartLineTellsThePattern()
        {
            // As Rename's does, so the output tells where the JPGs go and how they're named
            WriteRaw("a.CR3", Cr3());

            new Conversion(reporter).ConvertFilesInFolder(tempFolder, new ConvertConfig() { FileFilter = "*.CR3" });

            reporter.Of(MessageType.Info).Should().Contain($"Converting *.CR3 files in {tempFolderPath} to \"{{name}}\"");
            File.Exists(Path.Combine(tempFolderPath, "a.jpg")).Should().BeTrue();
        }
    }
}
