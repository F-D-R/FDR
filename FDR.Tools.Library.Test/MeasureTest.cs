using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using AwesomeAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using XmpCore;
using static FDR.Tools.Library.Test.TestCanonAutofocus;

namespace FDR.Tools.Library.Test
{
    // Which photos Measure finds to measure, and what it says about the others; what it reads of their AF places; how it measures them,
    // keeps the measurements in each folder and takes them from there again
    [TestFixture]
    public class MeasureTest : TempFolderTestBase
    {
        private readonly CancellationToken token = new();

        private string NewFolder(params string[] path)
        {
            var folderPath = Path.Combine([tempFolderPath, .. path]);
            Directory.CreateDirectory(folderPath);
            return folderPath;
        }

        // A CR3 of a camera whose AF place isn't read
        private static readonly byte[] TestCameraCr3 = TestRaws.Cr3(TestRaws.Jpeg(64, 48), TestRaws.Jpeg(32, 24), TestRaws.Jpeg(16, 12));

        private static readonly byte[] SmallJpeg = TestRaws.Jpeg(16, 12);

        // A CR3 is one of the test camera, a JPG a small picture, as Measure measures them; another file holds its name
        private static void Write(string folderPath, params string[] names)
        {
            Directory.CreateDirectory(folderPath);
            foreach (var name in names)
            {
                if (name.EndsWith(".cr3", StringComparison.OrdinalIgnoreCase))
                    File.WriteAllBytes(Path.Combine(folderPath, name), TestCameraCr3);
                else if (name.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
                    File.WriteAllBytes(Path.Combine(folderPath, name), SmallJpeg);
                else
                    File.WriteAllText(Path.Combine(folderPath, name), name);
            }
        }

        // A photo of an R5 Mark II whose eye is on an edge, shot the hundredths given after the test RAWs' date taken
        private static void WritePhoto(string jpgPath, string rawPath, string name, string hundredths = "56")
        {
            Write(jpgPath, name + ".jpg");
            Directory.CreateDirectory(rawPath);
            File.WriteAllBytes(Path.Combine(rawPath, name + ".cr3"), EyeCr3(hundredths));
        }

        private static byte[] EyeCr3(string hundredths) => Cr3(TestPictures.EdgeAtTheEye, MakerNote(), TimedMetadata(Animal, Eye, 4956, 3101, 156, 158), Exposure600(hundredths));

        private Measure MeasureWith(string jpgFolder, string rawFolder) => new(reporter, TestPlatform, new JpgAndRawFolders(jpgFolder, rawFolder), new RateSettings());

        private Measure MeasureWithList(string jpgFolder, string rawFolder, string name = "measurements.xlsx") =>
            new(reporter, TestPlatform, new JpgAndRawFolders(jpgFolder, rawFolder), new RateSettings { ExcelList = { Write = true, Name = name } });

        private static string ListIn(string folderPath, string name = "measurements.xlsx") =>
            string.Concat(MeasurementsWorkbookTest.RowsOf(File.ReadAllBytes(Path.Combine(folderPath, name))).Select(row => row + "\r\n"));

        private Measure.FolderToMeasure[] FoldersToMeasure(Measure measure, string folderPath)
        {
            var folder = new DirectoryInfo(folderPath);
            return measure.FoldersToMeasure(folder, Common.GetFiles(folder, "*.*", true, token).Where(file => !Common.IsHiddenByName(file.Name)).ToList()).ToArray();
        }

        // Paired by the name in any letter case; a phone's JPG has no RAW, a RAW not converted yet no JPG, and a modified JPG beside
        // its original is no photo of its own.
        // Hidden files, FDR's own and the videos aren't photos. Each folder says what it leaves out, naming the files in the details.
        // In each of the four ways the JPG and the RAW folders can be set, each empty or named.
        [TestCase("", "RAW")]
        [TestCase("", "")]
        [TestCase("JPG", "RAW")]
        [TestCase("JPG", "")]
        public void APhotoIsARawWithItsJpg(string jpgFolder, string rawFolder)
        {
            var folderPath = NewFolder("250607");
            Write(Path.Combine(folderPath, jpgFolder), "IMG_0001.jpg", "img_0001 crop.jpg", "IMG_0002.JPG", "IMG_0002c.jpg", "phone.jpg", ".IMG_0004.jpg", ".IMG_0001.jpg.md5", "clip.mp4");
            Write(Path.Combine(folderPath, rawFolder), "IMG_0001.cr3", "img_0002.CR3", "IMG_0003.cr3", ".IMG_0004.cr3", ".IMG_0001.cr3.md5");

            MeasureWith(jpgFolder, rawFolder).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Status).Should().Contain("Photos to measure: 2, in 1 folder");
            reporter.Of(MessageType.Warning).Should().Equal(
                $"JPGs without a RAW, not measured (e.g. a phone's photos, panoramas): 1 in {folderPath}",
                $"RAWs without their JPG, not measured until they're converted: 1 in {folderPath}");
            reporter.Of(MessageType.Verbose).Should().Contain(new[] {
                $"Not measured, as it has no RAW: {Path.Combine(folderPath, jpgFolder, "phone.jpg")}",
                $"Not measured, as it has no JPG: {Path.Combine(folderPath, rawFolder, "IMG_0003.cr3")}",
                $"Photos to measure in {folderPath}: 2" });
            reporter.Of(MessageType.Verbose).Should().NotContain(message => message.Contains("IMG_0002c") || message.Contains("crop"));
            PairsIn(jpgFolder, rawFolder, folderPath).Should().BeEquivalentTo(new (string?, string?)[] { ("IMG_0001.jpg", "IMG_0001.cr3"), ("IMG_0002.JPG", "img_0002.CR3") });
            FoldersToMeasure(MeasureWith(jpgFolder, rawFolder), folderPath).Single().Photos.Select(photo => string.Join(", ", photo.OtherJpgs.Select(jpg => jpg.Name))).Should().BeEquivalentTo("img_0001 crop.jpg", "IMG_0002c.jpg");
        }

        private (string? Jpg, string? Raw)[] PairsIn(string jpgFolder, string rawFolder, string folderPath) =>
            FoldersToMeasure(MeasureWith(jpgFolder, rawFolder), folderPath).Single().Photos.Select(photo => (photo.Jpg?.Name, photo.Raw?.Name)).ToArray();

        // Its own JPG deleted, but a modified one kept, so Cleanup keeps the RAW too: a crop, a second version, one named in words, a
        // panorama that starts with it. A digit after the name is another photo's. In each of the four ways the folders can be set.
        [TestCase("", "RAW")]
        [TestCase("", "")]
        [TestCase("JPG", "RAW")]
        [TestCase("JPG", "")]
        public void ARawWithOnlyAModifiedJpgIsMeasuredToo(string jpgFolder, string rawFolder)
        {
            var folderPath = NewFolder("250607");
            Write(Path.Combine(folderPath, jpgFolder), "IMG_0001c.jpg", "IMG_0001m2.jpg", "img_0002 crop.JPG", "IMG_00030.jpg", "IMG_0004-0006p.jpg");
            Write(Path.Combine(folderPath, rawFolder), "IMG_0001.cr3", "IMG_0002.cr3", "IMG_0003.cr3", "IMG_0004.cr3");

            MeasureWith(jpgFolder, rawFolder).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Status).Should().Contain("Photos to measure: 3, in 1 folder");
            reporter.Of(MessageType.Warning).Should().Equal(
                $"JPGs without a RAW, not measured (e.g. a phone's photos, panoramas): 1 in {folderPath}",
                $"RAWs without their JPG, not measured until they're converted: 1 in {folderPath}");
            reporter.Of(MessageType.Verbose).Should().Contain(new[] {
                $"Not measured, as it has no RAW: {Path.Combine(folderPath, jpgFolder, "IMG_00030.jpg")}",
                $"Not measured, as it has no JPG: {Path.Combine(folderPath, rawFolder, "IMG_0003.cr3")}",
                $"Its own JPG is gone, but it's measured, as a modified one is there: {Path.Combine(folderPath, rawFolder, "IMG_0001.cr3")} (IMG_0001c.jpg, IMG_0001m2.jpg)",
                $"Its own JPG is gone, but it's measured, as a modified one is there: {Path.Combine(folderPath, rawFolder, "IMG_0002.cr3")} (img_0002 crop.JPG)" });
            PairsIn(jpgFolder, rawFolder, folderPath).Should().BeEquivalentTo(new (string?, string?)[] { (null, "IMG_0001.cr3"), (null, "IMG_0002.cr3"), (null, "IMG_0004.cr3") });
        }

        // The longest name it goes on from, so the other RAW is one whose JPG was deleted
        [Test]
        public void AJpgBelongsToOneRawOnly()
        {
            var folderPath = NewFolder("250607");
            Write(folderPath, "IMG_0001a.jpg", "IMG_0002ac.jpg");
            Write(Path.Combine(folderPath, "RAW"), "IMG_0001.cr3", "IMG_0001a.cr3", "IMG_0002.cr3", "IMG_0002a.cr3");

            PairsIn("", "RAW", folderPath).Should().BeEquivalentTo(new (string?, string?)[] { ("IMG_0001a.jpg", "IMG_0001a.cr3"), (null, "IMG_0002a.cr3") });
            FoldersToMeasure(MeasureWith("", "RAW"), folderPath).Single().RawsWithoutJpg.Select(raw => raw.Name).Should().BeEquivalentTo("IMG_0001.cr3", "IMG_0002.cr3");
        }

        // Named by its RAW then; its measurements are taken from the file as before, and it keeps its pose and its row of the list
        [TestCase("", "RAW")]
        [TestCase("", "")]
        [TestCase("JPG", "RAW")]
        [TestCase("JPG", "")]
        public void APhotoStaysMeasuredWhenOnlyItsModifiedJpgIsLeft(string jpgFolder, string rawFolder)
        {
            var (folderPath, jpgPath, rawPath) = TwoPhotos(jpgFolder, rawFolder);
            MeasureWithList(jpgFolder, rawFolder).MeasureFolder(new DirectoryInfo(folderPath), false, token);
            var list = ListIn(folderPath);
            File.Move(Path.Combine(jpgPath, "b.jpg"), Path.Combine(jpgPath, "bm.jpg"));

            reporter = new RecordingReporter();
            MeasureWithList(jpgFolder, rawFolder).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            var raw = Path.Combine(rawPath, "b.cr3");
            reporter.Of(MessageType.Info).Should().Contain(new[] { $"Measurements of the 2 photos in {folderPath}: 2 from the earlier measurements",
                $"Poses of the 2 photos measured in {folderPath}: 1 pose of 2 photos; no movement", $"Excel list unchanged in {folderPath}: measurements.xlsx" });
            reporter.Of(MessageType.Verbose).Should().Contain(new[] { $"Measures of {raw}, from the earlier measurements: {EyeMeasures}",
                $"No level for {raw}, pose 1: the RAW holds only a small preview, 1024×683 pixels of the camera's 8192×5464" });
            ListIn(folderPath).Should().Be(list).And.Contain("b");
            MeasuredIn(folderPath).Select(photo => (photo.File, photo.Gone)).Should().Equal(("a.cr3", null), ("b.cr3", null));
        }

        // A day's resized copies aren't measured, without a word, nor with a RAW folder named a panorama's frames, which are beside their
        // RAWs outside it so; RAWs alone are warned of, as they'd be measured once converted. The system's own folders aren't gone into.
        // In each of the four ways the folders can be set.
        [TestCase("", "RAW")]
        [TestCase("", "")]
        [TestCase("JPG", "RAW")]
        [TestCase("JPG", "")]
        public void EachFolderOfPhotosBelowIsMeasuredOnItsOwn(string jpgFolder, string rawFolder)
        {
            var yearPath = NewFolder("2025");
            var dayPath = Path.Combine(yearPath, "250607");
            Write(Path.Combine(dayPath, jpgFolder), "a.jpg", "b.jpg");
            Write(Path.Combine(dayPath, rawFolder), "a.cr3", "b.cr3");
            Write(Path.Combine(dayPath, jpgFolder, "HD"), "a.jpg", "b.jpg");
            if (rawFolder.Length > 0) Write(Path.Combine(dayPath, "panorama"), "p1.jpg", "p1.cr3");
            var otherDayPath = Path.Combine(yearPath, "250608");
            Write(Path.Combine(otherDayPath, jpgFolder), "c.jpg");
            Write(Path.Combine(otherDayPath, rawFolder), "c.cr3", "d.cr3");
            var notConvertedPath = Path.Combine(yearPath, "250609");
            Write(Path.Combine(notConvertedPath, rawFolder), "e.cr3");
            Write(Path.Combine(yearPath, "@eaDir", jpgFolder), "f.jpg");
            Write(Path.Combine(yearPath, "@eaDir", rawFolder), "f.cr3");

            MeasureWith(jpgFolder, rawFolder).MeasureFolder(new DirectoryInfo(yearPath), false, token);

            reporter.Of(MessageType.Status).Should().Contain("Photos to measure: 3, in 2 folders");
            reporter.Of(MessageType.Warning).Should().Equal(
                $"RAWs without their JPG, not measured until they're converted: 1 in {otherDayPath}",
                $"RAWs without their JPG, not measured until they're converted: 1 in {notConvertedPath}");
            FoldersToMeasure(MeasureWith(jpgFolder, rawFolder), yearPath).Where(folder => folder.Photos.Count > 0).Select(folder => (folder.Folder.FullName, folder.Photos.Count))
                .Should().Equal((dayPath, 2), (otherDayPath, 1));
            reporter.Of(MessageType.Info).Should().Equal($"Measurements of the 2 photos in {dayPath}: 2 measured", $"AF places of the 2 photos in {dayPath}: none in 2",
                $"Poses of the 2 photos measured in {dayPath}: 1 pose of 2 photos; no movement", $"Levels of the 2 photos in {dayPath}: 2 without a level (2 no AF place)",
                $"Measurements of the 1 photo in {otherDayPath}: 1 measured", $"AF places of the 1 photo in {otherDayPath}: none in 1",
                $"Poses of the 1 photo measured in {otherDayPath}: 1 pose of a single photo; no movement", $"Levels of the 1 photo in {otherDayPath}: 1 without a level (1 no AF place)");
        }

        // E.g. a phone's photos, or resized copies to be measured; also given with a separator at the end. Its subfolders of JPGs only
        // aren't measured. In each of the four ways the folders can be set.
        [TestCase("", "RAW", false)]
        [TestCase("", "RAW", true)]
        [TestCase("", "", false)]
        [TestCase("JPG", "RAW", false)]
        [TestCase("JPG", "", false)]
        public void AFolderOfJpgsOnlyIsMeasuredWhenItsTheFolderGiven(string jpgFolder, string rawFolder, bool withTrailingSeparator)
        {
            var folderPath = NewFolder("phone");
            Write(Path.Combine(folderPath, jpgFolder), "PXL_1.jpg", "PXL_2.jpg");
            Write(Path.Combine(folderPath, jpgFolder, "HD"), "PXL_1.jpg");

            MeasureWith(jpgFolder, rawFolder).MeasureFolder(new DirectoryInfo(withTrailingSeparator ? folderPath + Path.DirectorySeparatorChar : folderPath), false, token);

            reporter.Of(MessageType.Status).Should().Contain("Photos to measure: 2, in 1 folder");
            reporter.Of(MessageType.Warning).Should().BeEmpty();
            FoldersToMeasure(MeasureWith(jpgFolder, rawFolder), folderPath).Single().Photos.Should().OnlyContain(photo => photo.Raw == null);
            reporter.Of(MessageType.Info).Should().Equal($"Measurements of the 2 photos in {folderPath}: 2 measured", $"AF places of the 2 photos in {folderPath}: none in 2",
                $"Poses of the 2 photos measured in {folderPath}: 2 poses, each of a single photo; no movement", $"Levels of the 2 photos in {folderPath}: 2 without a level (2 no AF place)");
            reporter.Of(MessageType.Verbose).Should().Contain(new[] { $"No AF place for {Path.Combine(folderPath, jpgFolder, "PXL_1.jpg")}: it has no RAW",
                $"No level for {Path.Combine(folderPath, jpgFolder, "PXL_1.jpg")}, pose 1: no AF place: it has no RAW" });
            MeasurementsFile.Read(new DirectoryInfo(folderPath))!.Select(photo => photo.File).Should().Equal("PXL_1.jpg", "PXL_2.jpg");
        }

        // Each folder says what its photos' AF places are, each photo's in the details: the box of what the camera tracked, else the
        // AF points in focus, else its AF area, else none and why; an AF record that can't be read is warned of, the photo measured
        // all the same, and a RAW that can't be read at all isn't measured. The photos whose small pictures are flat at their place
        // have no sharpness value, and no level, as their RAWs hold only a small preview. In each of the four ways the folders can
        // be set.
        [TestCase("", "RAW")]
        [TestCase("", "")]
        [TestCase("JPG", "RAW")]
        [TestCase("JPG", "")]
        public void EachFolderTellsItsPhotosAfPlaces(string jpgFolder, string rawFolder)
        {
            var folderPath = NewFolder("250607");
            var jpgPath = Path.Combine(folderPath, jpgFolder);
            var rawPath = Path.Combine(folderPath, rawFolder);
            Write(jpgPath, "alone.jpg", "broken.jpg", "eye.jpg", "face.jpg", "noarea.jpg", "noinfo.jpg", "nothing.jpg", "other.jpg");
            Write(rawPath, "other.cr3");
            File.WriteAllText(Path.Combine(rawPath, "broken.cr3"), "This is no RAW at all.");
            File.WriteAllBytes(Path.Combine(rawPath, "eye.cr3"), Cr3(MakerNote(), TimedMetadata(Animal, Eye, 4956, 3101, 156, 158)));
            File.WriteAllBytes(Path.Combine(rawPath, "face.cr3"), Cr3(MakerNote(), TimedMetadata(5, Face, 4000, 3000, 400, 420)));
            File.WriteAllBytes(Path.Combine(rawPath, "nothing.cr3"), Cr3(MakerNote(), TimedMetadata(0, Nothing, 0, 0, 0, 0)));
            var noPointInFocus = AutofocusInfo(FlexibleZoneThree, 1053, 1, new Point(859, -347, 227, 227, false, false));
            File.WriteAllBytes(Path.Combine(rawPath, "noarea.cr3"), Cr3(MakerNote(Servo, noPointInFocus), TimedMetadata(Animal, Nothing, 0, 0, 0, 0)));
            var selectedOnly = AutofocusInfo(FlexibleZoneThree, 1053, 1, new Point(859, -347, 227, 227, false, true));
            File.WriteAllBytes(Path.Combine(rawPath, "alone.cr3"), Cr3(MakerNote(Servo, selectedOnly), TimedMetadata(Animal, Nothing, 0, 0, 0, 0)));
            var settingsOnly = new TestTiff(true).Directory("maker note", null, (0x0001, 3, new ushort[49])).ToArray();
            File.WriteAllBytes(Path.Combine(rawPath, "noinfo.cr3"), Cr3(settingsOnly, null));

            MeasureWith(jpgFolder, rawFolder).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Info).Should().Equal(
                $"Measurements of the 8 photos in {folderPath}: 7 measured",
                $"AF places of the 8 photos in {folderPath}: the eye in 1, the face in 1, the AF points in focus in 1, the AF area in 1, none in 4",
                $"Photos with too few clear edges for a sharpness value: 4 in {folderPath}",
                $"Poses of the 7 photos measured in {folderPath}: 1 pose of 7 photos; no movement",
                $"Levels of the 8 photos in {folderPath}: 7 without a level (3 no AF place, 4 a small preview only), 1 not measured");
            reporter.Of(MessageType.Warning).Should().Equal($"RAWs whose AF place can't be read: 1 in {folderPath}", $"Photos that can't be measured: 1 in {folderPath}");
            reporter.Of(MessageType.Verbose).Should().Contain(new[] {
                $"AF place of {Path.Combine(jpgPath, "eye.jpg")}: the eye, 156×158 pixels centred at 4956, 3101 (an animal; Flexible Zone AF 3, continuous AF)",
                $"AF place of {Path.Combine(jpgPath, "face.jpg")}: the face, 400×420 pixels centred at 4000, 3000 (a person; Flexible Zone AF 3, continuous AF)",
                $"AF place of {Path.Combine(jpgPath, "nothing.jpg")}: the AF point in focus, 227×227 pixels centred at 4955, 3079 (nothing tracked; Flexible Zone AF 3, continuous AF)",
                $"AF place of {Path.Combine(jpgPath, "alone.jpg")}: the AF area, 227×227 pixels centred at 4955, 3079 (an animal, nothing tracked; Flexible Zone AF 3, continuous AF)",
                $"No AF place for {Path.Combine(jpgPath, "noarea.jpg")}: the camera recorded no AF area",
                $"No AF place for {Path.Combine(jpgPath, "other.jpg")}: the AF place of its camera isn't read yet (Canon EOS Test)" });
            reporter.Of(MessageType.Verbose).Should().Contain($"Can't read the AF place of {Path.Combine(rawPath, "noinfo.cr3")}: Its maker note has no AF info.");
            reporter.Of(MessageType.Verbose).Should().Contain(message => message.StartsWith($"Can't measure {Path.Combine(rawPath, "broken.cr3")}: The box "));
        }

        // Cancelled before measuring, it says how far it got, and writes no measurements
        [Test]
        public void CancelledWhileMeasuringItSaysHowFarItGot()
        {
            var folderPath = NewFolder("250607");
            Write(folderPath, "a.jpg", "b.jpg");
            Write(Path.Combine(folderPath, "RAW"), "a.cr3", "b.cr3");
            using var tokenSource = new CancellationTokenSource();
            reporter.CancelAt(tokenSource, "Photos to measure", 1, MessageType.Status);

            FluentActions.Invoking(() => MeasureWith("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, tokenSource.Token))
                .Should().Throw<OperationCanceledException>().WithMessage($"Measuring cancelled after 0 of 2 photos in {folderPath}; the measurements so far are kept.");
            File.Exists(MeasurementsFile.PathIn(new DirectoryInfo(folderPath))).Should().BeFalse();
        }

        // A folder of JPGs only below isn't measured; in each of the four ways the folders can be set
        [TestCase("", "RAW", "the folder itself", "RAW")]
        [TestCase("", "", "the folder itself", "the folder itself")]
        [TestCase("JPG", "RAW", "JPG", "RAW")]
        [TestCase("JPG", "", "JPG", "the folder itself")]
        public void NoPhotosToMeasureIsWarnedOfWithTheFolders(string jpgFolder, string rawFolder, string jpgFolderShown, string rawFolderShown)
        {
            var folderPath = NewFolder("2025");
            Write(Path.Combine(folderPath, "phone", jpgFolder), "PXL_1.jpg");

            MeasureWith(jpgFolder, rawFolder).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Warning).Should().Equal($"No photos to measure in {folderPath}: a photo to measure is a RAW in the RAW folder ({rawFolderShown}) with its JPG, also a modified one, in the JPG folder ({jpgFolderShown}).");
            reporter.Of(MessageType.Status).Should().NotContain(message => message.StartsWith("Photos to measure"));
        }

        // Its folder of photos is measured as if given, with its JPGs in the JPG folder beside it, found in any letter case, or with
        // the JPG folder empty in the folder above, but not the folder above's other subfolders; also given with a separator at
        // the end. With the next test, the four ways a folder can be given itself.
        [TestCase("", false)]
        [TestCase("", true)]
        [TestCase("JPG", false)]
        public void ARawFolderGivenItselfMeasuresItsFolderOfPhotos(string jpgFolder, bool withTrailingSeparator)
        {
            var folderPath = NewFolder("250607");
            var rawFolderPath = Path.Combine(folderPath, "raw");
            var jpgFolderOnDisk = jpgFolder.Length == 0 ? "" : "Jpg";
            Write(Path.Combine(folderPath, jpgFolderOnDisk), "a.jpg", "b.jpg", ".a.jpg.md5");
            Write(rawFolderPath, "a.cr3", "b.cr3", "c.cr3");
            Write(Path.Combine(folderPath, "other", jpgFolderOnDisk), "x.jpg");
            Write(Path.Combine(folderPath, "other", "RAW"), "x.cr3");

            MeasureWith(jpgFolder, "RAW").MeasureFolder(new DirectoryInfo(withTrailingSeparator ? rawFolderPath + Path.DirectorySeparatorChar : rawFolderPath), false, token);

            reporter.Of(MessageType.Status).Should().Contain("Photos to measure: 2, in 1 folder");
            reporter.Of(MessageType.Warning).Should().Equal($"RAWs without their JPG, not measured until they're converted: 1 in {folderPath}");
        }

        // Its RAWs in the RAW folder beside it, or with the RAW folder empty in the folder above itself
        [TestCase("RAW", "RAW")]
        [TestCase("", "")]
        public void AJpgFolderGivenItselfMeasuresItsFolderOfPhotos(string rawFolder, string rawFolderOnDisk)
        {
            var folderPath = NewFolder("250607");
            var jpgFolderPath = Path.Combine(folderPath, "Jpg");
            Write(jpgFolderPath, "a.jpg", "b.jpg");
            Write(Path.Combine(folderPath, rawFolderOnDisk), "a.cr3");
            Write(Path.Combine(folderPath, "other", "JPG"), "x.jpg");
            Write(Path.Combine(folderPath, "other", rawFolderOnDisk), "x.cr3");

            MeasureWith("JPG", rawFolder).MeasureFolder(new DirectoryInfo(jpgFolderPath), false, token);

            reporter.Of(MessageType.Status).Should().Contain("Photos to measure: 1, in 1 folder");
            reporter.Of(MessageType.Warning).Should().Equal($"JPGs without a RAW, not measured (e.g. a phone's photos, panoramas): 1 in {folderPath}");
        }

        // As its folder of photos given, which then is a folder of JPGs only, though the RAW folder is there; in the four ways a
        // folder can be given itself: the JPG folder with the RAW folder named or empty, the RAW folder with the JPG folder named
        // or empty
        [TestCase("JPG", "RAW", "JPG")]
        [TestCase("JPG", "", "JPG")]
        [TestCase("JPG", "RAW", "RAW")]
        [TestCase("", "RAW", "RAW")]
        public void AFolderOfJpgsOnlyIsMeasuredGivenItsJpgOrRawFolder(string jpgFolder, string rawFolder, string given)
        {
            var folderPath = NewFolder("phone");
            Write(Path.Combine(folderPath, jpgFolder), "PXL_1.jpg", "PXL_2.jpg");
            Directory.CreateDirectory(Path.Combine(folderPath, rawFolder));

            MeasureWith(jpgFolder, rawFolder).MeasureFolder(new DirectoryInfo(Path.Combine(folderPath, given)), false, token);

            reporter.Of(MessageType.Status).Should().Contain("Photos to measure: 2, in 1 folder");
            reporter.Of(MessageType.Warning).Should().BeEmpty();
        }

        // Given the folder both are, its photos are counted once. A folder is taken for a JPG or RAW folder by its name only, so
        // one named RAW is a folder of photos of its own with the RAW folder empty.
        [TestCase("RAW", "RAW", "Photos to measure: 1, in 1 folder")]
        [TestCase("", "", "Photos to measure: 1, in 1 folder")]
        public void AFolderIsTakenForAJpgOrRawFolderByItsName(string jpgFolder, string rawFolder, string status)
        {
            var folderPath = NewFolder("250607");
            var givenPath = Path.Combine(folderPath, "RAW");
            Write(givenPath, "a.jpg", "a.cr3");
            Write(folderPath, "b.jpg", "b.cr3");

            MeasureWith(jpgFolder, rawFolder).MeasureFolder(new DirectoryInfo(givenPath), false, token);

            reporter.Of(MessageType.Status).Should().Contain(status);
            reporter.Of(MessageType.Verbose).Should().Contain($"Photos to measure in {(jpgFolder.Length == 0 ? givenPath : folderPath)}: 1");
        }

        // The JPG and the RAW folders as set, found in any letter case, one folder for both too; a JPG outside the JPG folder isn't
        // the folder of photos'
        [TestCase("", "", "", "", 1)]
        [TestCase("", "raw", "", "RAW", 1)]
        [TestCase("JPG", "RAW", "jpg", "Raw", 1)]
        [TestCase("JPG", "", "JPG", "", 1)]
        [TestCase("RAW", "RAW", "RAW", "RAW", 1)]
        [TestCase("JPG", "RAW", "", "RAW", 0)]
        public void TheJpgAndRawFoldersAreTakenAsSet(string jpgFolder, string rawFolder, string jpgFolderOnDisk, string rawFolderOnDisk, int photos)
        {
            var folderPath = NewFolder("250607");
            Write(Path.Combine(folderPath, jpgFolderOnDisk), "a.jpg");
            Write(Path.Combine(folderPath, rawFolderOnDisk), "a.cr3");

            var foldersToMeasure = FoldersToMeasure(MeasureWith(jpgFolder, rawFolder), tempFolderPath);

            var expected = photos == 0 ? new (string, int)[0] : new[] { (folderPath, photos) };
            foldersToMeasure.Where(folder => folder.Photos.Count > 0).Select(folder => (folder.Folder.FullName, folder.Photos.Count)).Should().Equal(expected);
        }
        private (string Folder, string Jpgs, string Raws) TwoPhotos(string jpgFolder, string rawFolder)
        {
            var folderPath = NewFolder("250607");
            var jpgPath = Path.Combine(folderPath, jpgFolder);
            var rawPath = Path.Combine(folderPath, rawFolder);
            WritePhoto(jpgPath, rawPath, "a", "56");
            WritePhoto(jpgPath, rawPath, "b", "57");
            return (folderPath, jpgPath, rawPath);
        }

        private const string EyeMeasures = "sharpness 333 in the 128-pixel square at the eye, centred at 620, 388; brightness 50 of 255 there; 1/250 s, f/4, ISO 400, 600 mm";

        // Runs Measure with a new reporter, so its messages are the run's own
        private void RunAgain(string jpgFolder, string rawFolder, string folderPath, bool measureAgain = false)
        {
            reporter = new RecordingReporter();
            MeasureWith(jpgFolder, rawFolder).MeasureFolder(new DirectoryInfo(folderPath), measureAgain, token);
        }

        // The file's measurements of a photo changed, so a test can tell whether a run took them from the file or measured again
        private static void Tamper(string folderPath, string file, Func<MeasuredPhoto, MeasuredPhoto> change)
        {
            var folder = new DirectoryInfo(folderPath);
            MeasurementsFile.Write(folder, MeasurementsFile.Read(folder)!.Select(photo => photo.File == file ? change(photo) : photo).ToList());
        }

        private static MeasuredPhoto Sharpness50(MeasuredPhoto photo) => photo with { Measures = photo.Measures with { Sharpness = photo.Measures.Sharpness! with { Steepness = 0.5 } } };

        private static MeasuredPhoto[] MeasuredIn(string folderPath) => MeasurementsFile.Read(new DirectoryInfo(folderPath))!.ToArray();

        // Each photo is measured on its RAW and kept in the hidden file of its folder of photos, with its RAW's name, size and last
        // change; each photo's measures in the details. In each of the four ways the folders can be set.
        [TestCase("", "RAW")]
        [TestCase("", "")]
        [TestCase("JPG", "RAW")]
        [TestCase("JPG", "")]
        public void EachPhotoIsMeasuredAndKeptInItsFolder(string jpgFolder, string rawFolder)
        {
            var (folderPath, jpgPath, rawPath) = TwoPhotos(jpgFolder, rawFolder);

            MeasureWith(jpgFolder, rawFolder).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Info).Should().Equal($"Measurements of the 2 photos in {folderPath}: 2 measured", $"AF places of the 2 photos in {folderPath}: the eye in 2",
                $"Poses of the 2 photos measured in {folderPath}: 1 pose of 2 photos; no movement", $"Levels of the 2 photos in {folderPath}: 2 without a level (2 a small preview only)");
            reporter.Of(MessageType.Verbose).Should().Contain(new[] { $"Measures of {Path.Combine(jpgPath, "a.jpg")}, measured: {EyeMeasures}", $"Measures of {Path.Combine(jpgPath, "b.jpg")}, measured: {EyeMeasures}",
                $"No level for {Path.Combine(jpgPath, "a.jpg")}, pose 1: the RAW holds only a small preview, 1024×683 pixels of the camera's 8192×5464" });
            reporter.Of(MessageType.Status).Should().Contain("Measuring done: 2 photos in 1 folder");
            reporter.ReportedProgress.Should().Contain((2, 2));
            var photos = MeasuredIn(folderPath);
            var raw = new FileInfo(Path.Combine(rawPath, "a.cr3"));
            photos.Select(photo => (photo.File, photo.Size, photo.LastChange, photo.Hash, photo.MeasuringVersion, photo.Model, photo.Gone))
                .Should().Equal(("a.cr3", raw.Length, raw.LastWriteTimeUtc, null, Measuring.Version, null, null), ("b.cr3", raw.Length, new FileInfo(Path.Combine(rawPath, "b.cr3")).LastWriteTimeUtc, null, Measuring.Version, null, null));
            photos.Select(photo => photo.Measures.Taken).Should().Equal(new DateTime(2024, 5, 17, 6, 12, 34, 560), new DateTime(2024, 5, 17, 6, 12, 34, 570));
            photos[0].Measures.Sharpness!.WithoutDecidingEdges().Should().Be(new SharpnessMeasure(620, 388, 0.3333, 256));
            photos[0].Measured.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
            if (OperatingSystem.IsWindows()) File.GetAttributes(MeasurementsFile.PathIn(new DirectoryInfo(folderPath))).Should().HaveFlag(FileAttributes.Hidden);
            Directory.GetFiles(folderPath, ".measurements*").Select(Path.GetFileName).Should().Equal(".measurements.json.gz");
        }

        // Gzipped JSON: its format, the version that wrote it, the names in camel case, the enumerations by name, nothing worked out
        // from the rest (the AF place's box, the light value)
        [Test]
        public void TheFileIsGzippedJsonOfItsFormat()
        {
            var (folderPath, _, _) = TwoPhotos("", "RAW");

            MeasureWith("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);

            using var reader = new StreamReader(new GZipStream(File.OpenRead(MeasurementsFile.PathIn(new DirectoryInfo(folderPath))), CompressionMode.Decompress), Encoding.UTF8);
            var json = JObject.Parse(reader.ReadToEnd());
            json.Value<int>("format").Should().Be(8);
            json.Value<string>("program").Should().Be(MeasurementsFile.ProgramVersion).And.MatchRegex(@"^\d+\.\d+\.\d+\.\d+$");
            var photo = (JObject)json["photos"]![0]!;
            photo.Value<string>("file").Should().Be("a.cr3");
            photo.ContainsKey("hash").Should().BeFalse("nulls are left out");
            photo.Value<int>("measuringVersion").Should().Be(Measuring.Version);
            var place = (JObject)photo["measures"]!["place"]!;
            (place.Value<string>("tracked"), place.Value<string>("subject"), place.Value<string>("focusMode")).Should().Be(("eye", "animal", "continuous"));
            place.ContainsKey("box").Should().BeFalse();
            ((JObject)photo["measures"]!["exposure"]!).ContainsKey("lightValue").Should().BeFalse();
            photo["measures"]!["columnAverages"]!.Count().Should().Be(3);
            ((JObject)photo["measures"]!).Properties().Select(property => property.Name).Should().BeEquivalentTo("width", "height", "taken", "exposure", "place", "placeUnreadable", "sharpness", "light", "detail", "columnAverages", "rowAverages");
        }

        // The sharpness at the AF points in focus as the details tell it: the median of the sharpest three squares, the average of
        // two, the one, or none with enough clear edges; in thousandths, cut, as the levels take it
        [TestCase(3, 16, "sharpness 329 at the AF points in focus (the median of the sharpest 3 of 16 squares), centred at 100, 200")]
        [TestCase(2, 2, "sharpness 329 at the AF points in focus (the average of the 2 of 2 squares with enough clear edges), centred at 100, 200")]
        [TestCase(1, 1, "sharpness 329 at the AF points in focus (the 1 of 1 square with enough clear edges), centred at 100, 200")]
        [TestCase(0, 4, "too few clear edges for a sharpness value at the AF points in focus (none of 4 squares with enough clear edges), centred at 100, 200")]
        public void TheSharpnessAtThePointsInFocusIsDescribed(int sharpest, int squares, string expected)
        {
            var place = new AutofocusPlace(8192, 5464, new AutofocusBox(100, 200, 568, 569), null, FocusMode.Single, TrackedPart.Nothing, DetectedSubject.Nothing, null);
            var square = new SharpnessMeasure(100, 200, sharpest > 0 ? 0.3299 : null, 50);
            var measures = new PhotoMeasures(8192, 5464, null, new Exposure(null, null, null, null), place, null, false, square, null, null, [[]], [[]],
                new PointsMeasure(1, squares, Enumerable.Repeat(square, sharpest).ToArray()));

            Measure.Described(measures).Should().Be(expected);
        }

        // Where the sharpness was measured, as the levels take it: nowhere without an AF place, or without a sharpness measure there
        [Test]
        public void APhotoWithoutASharpnessMeasureIsMeasuredNowhere()
        {
            static PhotoMeasures Measures(AutofocusPlace? place, SharpnessMeasure? sharpness) =>
                new(8192, 5464, null, new Exposure(null, null, null, null), place, null, false, sharpness, null, null, [[]], [[]]);
            var place = new AutofocusPlace(8192, 5464, null, null, FocusMode.Single, TrackedPart.Nothing, DetectedSubject.Nothing, null);
            var area = place with { Area = new AutofocusBox(100, 200, 568, 569) };

            Measure.MeasuredAtOf(Measures(null, null)).Should().BeNull();
            Measure.MeasuredAtOf(Measures(place, null)).Should().BeNull();
            Measure.MeasuredAtOf(Measures(area, new SharpnessMeasure(100, 200, 0.33, 50))).Should().Be("the AF area");
        }

        // A photo of an R5 Mark II whose AF info is in its picture's own pixels, so its picture is the camera's own: the edge at
        // column 624 of 1024 (y 388 is 47 pixels below the centre), with its AF point and what was tracked
        private static byte[] OwnSizeCr3(Point point, byte tracked, ushort centreX, ushort centreY, ushort width, ushort height) =>
            Cr3(TestPictures.EdgeAtTheEye, MakerNote(Servo, AutofocusInfo(1024, 683, FlexibleZoneThree, 1053, 1, point)), TimedMetadata(Animal, tracked, centreX, centreY, width, height));

        // Photos measured at each place: the AF area alone, the body, the eye, the face, the eye with too few clear edges and the AF
        // points in focus, their RAWs in the RAW folder
        private static void WriteSixPlaces(string folderPath)
        {
            var rawPath = Path.Combine(folderPath, "RAW");
            Write(folderPath, "alone.jpg", "body.jpg", "eye.jpg", "face.jpg", "flat.jpg", "points.jpg");
            Directory.CreateDirectory(rawPath);
            var atTheEdge = new Point(112, -47, 180, 173, true, true);
            File.WriteAllBytes(Path.Combine(rawPath, "alone.cr3"), OwnSizeCr3(atTheEdge with { InFocus = false }, Nothing, 0, 0, 0, 0));
            File.WriteAllBytes(Path.Combine(rawPath, "body.cr3"), OwnSizeCr3(atTheEdge, 3, 600, 400, 500, 300));
            File.WriteAllBytes(Path.Combine(rawPath, "eye.cr3"), OwnSizeCr3(atTheEdge, Eye, 624, 388, 40, 40));
            File.WriteAllBytes(Path.Combine(rawPath, "face.cr3"), OwnSizeCr3(atTheEdge, Face, 624, 300, 300, 200));
            File.WriteAllBytes(Path.Combine(rawPath, "flat.cr3"), OwnSizeCr3(atTheEdge, Eye, 200, 388, 40, 40));
            File.WriteAllBytes(Path.Combine(rawPath, "points.cr3"), OwnSizeCr3(atTheEdge, Nothing, 0, 0, 0, 0));
        }

        // Each folder says how many photos have each level, and of those without one why, each photo's in the details: a tracked eye,
        // a tracked face and the AF points in focus, each by its own limits. Run again with other limits, the levels change, though nothing
        // is measured again.
        [Test]
        public void EachFolderTellsItsPhotosLevelsByTheLimits()
        {
            var folderPath = NewFolder("250607");
            WriteSixPlaces(folderPath);

            MeasureWith("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Info).Should().Contain($"Levels of the 6 photos in {folderPath}: 3 Sharp, 3 without a level (1 the body tracked, 1 the AF area alone, 1 too few clear edges)");
            reporter.Of(MessageType.Verbose).Should().Contain(new[] {
                $"No level for {Path.Combine(folderPath, "alone.jpg")}, pose 1: only the AF area is recorded, with no AF point in focus, which doesn't tell where the camera focused",
                $"No level for {Path.Combine(folderPath, "body.jpg")}, pose 1: the camera tracked the body, which doesn't tell how sharp the eye is",
                $"Level of {Path.Combine(folderPath, "eye.jpg")}: Sharp, pose 1 (sharpness 333 at the eye, Sharp from 300)",
                $"Level of {Path.Combine(folderPath, "face.jpg")}: Sharp, pose 2 (sharpness 333 at the face, Sharp from 330)",
                $"No level for {Path.Combine(folderPath, "flat.jpg")}, pose 1: too few clear edges at the eye for a sharpness value",
                $"Level of {Path.Combine(folderPath, "points.jpg")}: Sharp, pose 1 (sharpness 333 at the AF points in focus, Sharp from 300)" });

            reporter = new RecordingReporter();
            var settings = new RateSettings();
            (settings.SharpnessLimits.Eye.TrashBelow, settings.SharpnessLimits.Eye.SharpFrom, settings.SharpnessLimits.Eye.VerySharpFrom) = (390, 400, 410);
            settings.SharpnessLimits.AutofocusPointsInFocus.VerySharpFrom = 333;
            new Measure(reporter, TestPlatform, new JpgAndRawFolders("", "RAW"), settings).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Info).Should().Contain(new[] { $"Measurements of the 6 photos in {folderPath}: 6 from the earlier measurements",
                $"Levels of the 6 photos in {folderPath}: 1 Trash, 2 Sharp (1 of them very sharp), 3 without a level (1 the body tracked, 1 the AF area alone, 1 too few clear edges)" });
            reporter.Of(MessageType.Verbose).Should().Contain(new[] {
                $"Level of {Path.Combine(folderPath, "eye.jpg")}: Trash, pose 1 (sharpness 333 at the eye, Trash below 390)",
                $"Level of {Path.Combine(folderPath, "points.jpg")}: Sharp, very sharp, pose 1 (sharpness 333 at the AF points in focus, very sharp from 333)" });
        }

        // An R5 Mark II's photo of the edge at the eye, as OwnSizeCr3's, with a bright bar across it at the place given, shot
        // the hundredths given after the test RAWs' date taken
        private static byte[] BarCr3(int barAt, string hundredths) =>
            Cr3(TestPictures.GrayJpeg(1024, 683, (x, y) => Math.Abs(x - barAt) < 4 ? (byte)255 : TestPictures.EdgeOver3Pixels(x, y)),
                MakerNote(Servo, AutofocusInfo(1024, 683, FlexibleZoneThree, 1053, 1, new Point(112, -47, 180, 173, true, true))), TimedMetadata(Animal, Eye, 624, 388, 40, 40), Exposure600(hundredths));

        // Each folder says how many poses and movements it has, each photo's pose and movement in the details, and its Best: the
        // sharpest very sharp shot of a pose, the AF place on the same spot (the face's sharpest spot is elsewhere), a photo
        // without a level in the pose by its frame
        [Test]
        public void EachFolderTellsItsPosesAndTheirBest()
        {
            var folderPath = NewFolder("250607");
            var rawPath = Path.Combine(folderPath, "RAW");
            Write(folderPath, "body.jpg", "eye.jpg", "face.jpg", "points.jpg");
            Directory.CreateDirectory(rawPath);
            var atTheEdge = new Point(112, -47, 180, 173, true, true);
            File.WriteAllBytes(Path.Combine(rawPath, "body.cr3"), OwnSizeCr3(atTheEdge, 3, 600, 400, 500, 300));
            File.WriteAllBytes(Path.Combine(rawPath, "eye.cr3"), OwnSizeCr3(atTheEdge, Eye, 624, 388, 40, 40));
            File.WriteAllBytes(Path.Combine(rawPath, "face.cr3"), OwnSizeCr3(atTheEdge, Face, 624, 300, 300, 200));
            File.WriteAllBytes(Path.Combine(rawPath, "points.cr3"), OwnSizeCr3(atTheEdge, Nothing, 0, 0, 0, 0));
            var settings = new RateSettings();
            settings.SharpnessLimits.Eye.VerySharpFrom = 333;
            settings.SharpnessLimits.TrackedFaceOrHead.VerySharpFrom = 333;
            settings.SharpnessLimits.AutofocusPointsInFocus.VerySharpFrom = 333;

            new Measure(reporter, TestPlatform, new JpgAndRawFolders("", "RAW"), settings).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Info).Should().Contain(new[] { $"Poses of the 4 photos measured in {folderPath}: 2 poses, 1 of them of a single photo, the largest of 3; no movement",
                $"Levels of the 4 photos in {folderPath}: 1 Sharp (1 of them very sharp), 2 Best, 1 without a level (1 the body tracked)" });
            reporter.Of(MessageType.Verbose).Should().Contain(new[] {
                $"No level for {Path.Combine(folderPath, "body.jpg")}, pose 1: the camera tracked the body, which doesn't tell how sharp the eye is",
                $"Level of {Path.Combine(folderPath, "eye.jpg")}: Best, the sharpest of its pose, pose 1 (sharpness 333 at the eye, very sharp from 333)",
                $"Level of {Path.Combine(folderPath, "face.jpg")}: Best, the sharpest of its pose, pose 2 (sharpness 333 at the face, very sharp from 333)",
                $"Level of {Path.Combine(folderPath, "points.jpg")}: Sharp, very sharp, pose 1 (sharpness 333 at the AF points in focus, very sharp from 333)" });
        }

        // Several poses, none of a single photo
        [Test]
        public void EachFolderTellsItsPosesOfSeveralPhotos()
        {
            var folderPath = NewFolder("250607");
            var rawPath = Path.Combine(folderPath, "RAW");
            Write(folderPath, "a.jpg", "b.jpg", "c.jpg", "d.jpg");
            Directory.CreateDirectory(rawPath);
            foreach (var (name, barAt, hundredths) in new[] { ("a", 50, "00"), ("b", 50, "30"), ("c", 500, "60"), ("d", 500, "90") })
                File.WriteAllBytes(Path.Combine(rawPath, name + ".cr3"), BarCr3(barAt, hundredths));

            MeasureWith("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Info).Should().Contain($"Poses of the 4 photos measured in {folderPath}: 2 poses, the largest of 2 photos; no movement");
        }

        // A folder whose photos can't be measured has no poses
        [Test]
        public void AFolderWithNoPhotoMeasuredHasNoPoses()
        {
            var folderPath = NewFolder("250607");
            Write(folderPath, "a.jpg");
            File.WriteAllText(Path.Combine(folderPath, "a.cr3"), "This is no RAW at all.");

            MeasureWith("", "").MeasureFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Info).Should().Equal($"AF places of the 1 photo in {folderPath}: none in 1", $"Levels of the 1 photo in {folderPath}: 1 not measured");
        }

        // Five shots of other poses within half a second, and the settings that make them a movement with 2 Best
        private static RateSettings WriteAMovement(string folderPath)
        {
            var rawPath = Path.Combine(folderPath, "RAW");
            Write(folderPath, "a.jpg", "b.jpg", "c.jpg", "d.jpg", "e.jpg");
            Directory.CreateDirectory(rawPath);
            foreach (var (name, barAt, hundredths) in new[] { ("a", 50, "00"), ("b", 200, "12"), ("c", 350, "25"), ("d", 500, "37"), ("e", 800, "50") })
                File.WriteAllBytes(Path.Combine(rawPath, name + ".cr3"), BarCr3(barAt, hundredths));
            var settings = new RateSettings { Movements = { ShortestSeconds = 0.5, BestPerMovement = 2 } };
            settings.SharpnessLimits.Eye.VerySharpFrom = 333;
            return settings;
        }

        // Shots of other poses within half a second, the shortest movement set to it, are a movement, whose Best are its sharpest of
        // other poses, as many as the setting
        [Test]
        public void EachFolderTellsItsMovementsAndTheirBest()
        {
            var folderPath = NewFolder("250607");
            var settings = WriteAMovement(folderPath);

            new Measure(reporter, TestPlatform, new JpgAndRawFolders("", "RAW"), settings).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Info).Should().Contain(new[] { $"Poses of the 5 photos measured in {folderPath}: 5 poses, each of a single photo; 1 movement, of 5 photos",
                $"Levels of the 5 photos in {folderPath}: 3 Sharp (3 of them very sharp), 2 Best" });
            reporter.Of(MessageType.Verbose).Should().Contain(new[] {
                $"Movement 1 in {folderPath}: 5 photos in 0.5 s, from a.jpg to e.jpg",
                $"Level of {Path.Combine(folderPath, "a.jpg")}: Best, one of the 2 sharpest of its movement, each of another pose, pose 1, movement 1 (sharpness 333 at the eye, very sharp from 333)",
                $"Level of {Path.Combine(folderPath, "c.jpg")}: Sharp, very sharp, pose 3, movement 1 (sharpness 333 at the eye, very sharp from 333)" });
        }

        private const string ListHeader = "Photo;Measured at;Size in frame;Sharpness;Pose;Movement;Level;Level text;No level reason\r\n";

        // Each folder's list has a row for each photo measured, in the order of their names: where it was measured, its sharpness
        // only with a level, its pose, its level as the number and in words, else why it has none. The start tells the list is
        // written, each folder that it was.
        [Test]
        public void EachFolderGetsTheExcelListOfItsPhotos()
        {
            var folderPath = NewFolder("250607");
            WriteSixPlaces(folderPath);

            MeasureWithList("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);

            ListIn(folderPath).Should().Be(ListHeader
                + "alone;the AF area;;;1;;;;the AF area alone\r\n"
                + "body;the body;;;1;;;;the body tracked\r\n"
                + "eye;the eye;;333;1;;2;Sharp;\r\n"
                + "face;the face;;333;2;;2;Sharp;\r\n"
                + "flat;the eye;;;1;;;;too few clear edges\r\n"
                + "points;the AF points in focus;;333;1;;2;Sharp;\r\n");
            reporter.Of(MessageType.Status).Should().Contain("Outputs: the Excel list, measurements.xlsx in each folder measured");
            reporter.Of(MessageType.Info).Should().EndWith($"Excel list written in {folderPath}: measurements.xlsx, 6 photos");
            reporter.Of(MessageType.Status).Should().NotContain(message => message.StartsWith("Excel lists", StringComparison.Ordinal));
        }

        // A movement's number, and Best, the level 3
        [Test]
        public void TheExcelListTellsTheMovementsAndTheBest()
        {
            var folderPath = NewFolder("250607");
            var settings = WriteAMovement(folderPath);
            settings.ExcelList.Write = true;

            new Measure(reporter, TestPlatform, new JpgAndRawFolders("", "RAW"), settings).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            ListIn(folderPath, "250607_measurements.xlsx").Should().Contain("\r\na;the eye;;333;1;1;3;Best;\r\n").And.Contain("\r\nc;the eye;;333;3;1;2;Sharp;\r\n");
        }

        // Each folder's list with its name, so Excel can open them together, by default too; measured again it's the same file
        [TestCase(null, "250607_Lake_measurements.xlsx", "250608_measurements.xlsx")]
        [TestCase("{pfolder:0,6}.xlsx", "250607.xlsx", "250608.xlsx")]
        public void TheExcelListHasItsFoldersName(string? name, string firstName, string secondName)
        {
            var rootPath = NewFolder("2025");
            var first = Path.Combine(rootPath, "250607_Lake");
            var second = Path.Combine(rootPath, "250608");
            WritePhoto(first, Path.Combine(first, "RAW"), "a");
            WritePhoto(second, Path.Combine(second, "RAW"), "b");
            var settings = new RateSettings { ExcelList = { Write = true } };
            if (name != null) settings.ExcelList.Name = name;
            void MeasureBoth() => new Measure(reporter, TestPlatform, new JpgAndRawFolders("", "RAW"), settings).MeasureFolder(new DirectoryInfo(rootPath), false, token);

            MeasureBoth();

            ListIn(first, firstName).Should().StartWith(ListHeader + "a;");
            ListIn(second, secondName).Should().StartWith(ListHeader + "b;");
            reporter.Of(MessageType.Status).Should().Contain($"Outputs: the Excel list, {name ?? "{pfolder}_measurements.xlsx"} in each folder measured");
            reporter.Of(MessageType.Info).Should().Contain([$"Excel list written in {first}: {firstName}, 1 photo", $"Excel list written in {second}: {secondName}, 1 photo"]);

            MeasureBoth();

            reporter.Of(MessageType.Info).Should().Contain($"Excel list unchanged in {first}: {firstName}");
            Directory.GetFiles(rootPath, "*.xlsx", SearchOption.AllDirectories).Select(Path.GetFileName).Should().BeEquivalentTo(firstName, secondName);
        }

        // A part starting after the end of a folder's name leaves that folder without a list, which is an error, and the others get theirs
        [Test]
        public void AFolderWhoseNameIsTooShortForTheExcelListsNameIsAnError()
        {
            var rootPath = NewFolder("2025");
            var first = Path.Combine(rootPath, "250607");
            var second = Path.Combine(rootPath, "250608_Lake");
            WritePhoto(first, Path.Combine(first, "RAW"), "a");
            WritePhoto(second, Path.Combine(second, "RAW"), "b");

            MeasureWithList("", "RAW", "{pfolder:7,20}.xlsx").MeasureFolder(new DirectoryInfo(rootPath), false, token);

            reporter.Of(MessageType.Error).Should().Equal($"Can't name the Excel list in {first}: {{pfolder:7,20}} starts at character 7, counted from 0, but \"250607\" has only 6 characters. "
                + "Change the list's file name in the settings, and measure the folder again, which takes seconds, as its measurements are kept.");
            MeasuredIn(first).Should().ContainSingle();
            Directory.GetFiles(rootPath, "*.xlsx", SearchOption.AllDirectories).Select(Path.GetFileName).Should().Equal("Lake.xlsx");
            reporter.Of(MessageType.Status).Should().EndWith("Excel lists: 1 written, 1 not written");
        }

        // Off by default, so nothing is written, and the start tells the photos are only measured; nor are lists counted
        [Test]
        public void NoExcelListIsWrittenWhenItsOff()
        {
            var (folderPath, _, _) = TwoPhotos("", "RAW");
            var second = NewFolder("250608");
            WritePhoto(second, Path.Combine(second, "RAW"), "a");

            MeasureWith("", "RAW").MeasureFolder(new DirectoryInfo(tempFolderPath), false, token);

            Directory.GetFiles(folderPath, "*.xlsx").Should().BeEmpty();
            Directory.GetFiles(second, "*.xlsx").Should().BeEmpty();
            reporter.Of(MessageType.Status).Should().Contain("Outputs: none turned on in the settings, so the photos are only measured, their levels told")
                .And.NotContain(message => message.StartsWith("Excel", StringComparison.Ordinal));
            reporter.Of(MessageType.Info).Should().NotContain(message => message.Contains("Excel", StringComparison.Ordinal));
        }

        // Written only when it changed, so an unchanged list keeps its date; under the name set; a photo gone has no row
        [Test]
        public void AnUnchangedExcelListKeepsItsDate()
        {
            var (folderPath, jpgPath, rawPath) = TwoPhotos("", "RAW");
            var path = Path.Combine(folderPath, "Értékelés.XLSX");
            MeasureWithList("", "RAW", "Értékelés.XLSX").MeasureFolder(new DirectoryInfo(folderPath), false, token);
            var old = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(path, old);

            reporter = new RecordingReporter();
            MeasureWithList("", "RAW", "Értékelés.XLSX").MeasureFolder(new DirectoryInfo(folderPath), false, token);

            File.GetLastWriteTimeUtc(path).Should().Be(old);
            reporter.Of(MessageType.Status).Should().Contain("Outputs: the Excel list, Értékelés.XLSX in each folder measured");
            reporter.Of(MessageType.Info).Should().EndWith($"Excel list unchanged in {folderPath}: Értékelés.XLSX");

            File.Delete(Path.Combine(jpgPath, "b.jpg"));
            File.Delete(Path.Combine(rawPath, "b.cr3"));
            reporter = new RecordingReporter();
            MeasureWithList("", "RAW", "Értékelés.XLSX").MeasureFolder(new DirectoryInfo(folderPath), false, token);

            File.GetLastWriteTimeUtc(path).Should().NotBe(old);
            ListIn(folderPath, "Értékelés.XLSX").Should().Be(ListHeader + "a;the eye;;;1;;;;a small preview only\r\n");
            reporter.Of(MessageType.Info).Should().EndWith($"Excel list written in {folderPath}: Értékelés.XLSX, 1 photo");
        }

        // Only the photos measured, so a folder whose photos can't be measured has a list of its header alone
        [Test]
        public void APhotoThatCantBeMeasuredHasNoRow()
        {
            var folderPath = NewFolder("250607");
            Write(folderPath, "a.jpg");
            File.WriteAllText(Path.Combine(folderPath, "a.cr3"), "This is no RAW at all.");

            MeasureWithList("", "").MeasureFolder(new DirectoryInfo(folderPath), false, token);

            ListIn(folderPath).Should().Be(ListHeader);
            reporter.Of(MessageType.Info).Should().EndWith($"Excel list written in {folderPath}: measurements.xlsx, 0 photos");
        }

        // A list that can't be written, e.g. one open in Excel, is an error, with what to do, as the measurements are kept; the run
        // goes on with the next folder and leaves no temporary file. A run of several folders tells at the end how many lists were
        // written, unchanged and not written.
        [Test]
        public void AnExcelListThatCantBeWrittenIsAnError()
        {
            var rootPath = NewFolder("2025");
            var first = Path.Combine(rootPath, "250607");
            var second = Path.Combine(rootPath, "250608");
            WritePhoto(first, Path.Combine(first, "RAW"), "a");
            WritePhoto(second, Path.Combine(second, "RAW"), "a");
            Directory.CreateDirectory(Path.Combine(first, "measurements.xlsx"));

            MeasureWithList("", "RAW").MeasureFolder(new DirectoryInfo(rootPath), false, token);

            reporter.Of(MessageType.Error).Should().ContainSingle().Which.Should().StartWith($"Can't write the Excel list {Path.Combine(first, "measurements.xlsx")}: ")
                .And.EndWith(". Close it if it's open, e.g. in Excel, and measure the folder again, which takes seconds, as its measurements are kept.");
            MeasuredIn(first).Should().ContainSingle();
            Directory.GetFileSystemEntries(first).Select(Path.GetFileName).Should().BeEquivalentTo("a.jpg", "RAW", "measurements.xlsx", MeasurementsFile.FileName);
            ListIn(second).Should().StartWith(ListHeader + "a;");
            reporter.Of(MessageType.Info).Should().Contain($"Excel list written in {second}: measurements.xlsx, 1 photo");
            reporter.Of(MessageType.Status).Should().EndWith("Excel lists: 1 written, 1 not written");

            Directory.Delete(Path.Combine(first, "measurements.xlsx"));
            reporter = new RecordingReporter();
            MeasureWithList("", "RAW").MeasureFolder(new DirectoryInfo(rootPath), false, token);

            reporter.Of(MessageType.Error).Should().BeEmpty();
            reporter.Of(MessageType.Status).Should().EndWith("Excel lists: 1 written, 1 unchanged");
        }

        // A photo of an R5 Mark II whose eye is on the edge over 3 pixels, sharpness 333: Sharp by the default limits, not very sharp
        private static void WriteSharpPhoto(string jpgPath, string rawPath, string name)
        {
            Write(jpgPath, name + ".jpg");
            Directory.CreateDirectory(rawPath);
            File.WriteAllBytes(Path.Combine(rawPath, name + ".cr3"), OwnSizeCr3(new Point(112, -47, 180, 173, true, true), Eye, 624, 388, 40, 40));
        }

        private Measure MeasureWithSidecars(string jpgFolder, string rawFolder, RateSettings? settings = null)
        {
            settings ??= new RateSettings();
            settings.XmpSidecars.Write = true;
            return new Measure(reporter, TestPlatform, new JpgAndRawFolders(jpgFolder, rawFolder), settings);
        }

        private static RateSettings TrashBelow390()
        {
            var settings = new RateSettings();
            (settings.SharpnessLimits.Eye.TrashBelow, settings.SharpnessLimits.Eye.SharpFrom, settings.SharpnessLimits.Eye.VerySharpFrom) = (390, 400, 410);
            return settings;
        }

        private static string? RatingIn(string sidecarPath) => XmpMetaFactory.ParseFromBuffer(File.ReadAllBytes(sidecarPath)).GetPropertyString(XmpConstants.NsXmp, "Rating");

        private static XmpSidecar.Note? SidecarNoteIn(string folderPath, string raw) => MeasurementsFile.NoteOf<XmpSidecar.Note>(MeasuredIn(folderPath).Single(photo => photo.File == raw), XmpSidecar.NoteName);

        // As Lightroom writes one, with a develop setting and a keyword
        private static void WriteLightroomSidecar(string path, string rating) => File.WriteAllText(path, $"""
            <x:xmpmeta xmlns:x="adobe:ns:meta/">
             <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
              <rdf:Description rdf:about="" xmlns:xmp="http://ns.adobe.com/xap/1.0/" xmlns:crs="http://ns.adobe.com/camera-raw-settings/1.0/" xmlns:dc="http://purl.org/dc/elements/1.1/"
               xmp:Rating="{rating}" crs:Exposure2012="+0.35">
               <dc:subject><rdf:Bag><rdf:li>bird</rdf:li></rdf:Bag></dc:subject>
              </rdf:Description>
             </rdf:RDF>
            </x:xmpmeta>
            """);

        private static void LightroomsAreKept(string path)
        {
            var xmp = XmpMetaFactory.ParseFromBuffer(File.ReadAllBytes(path));
            xmp.GetPropertyString("http://ns.adobe.com/camera-raw-settings/1.0/", "Exposure2012").Should().Be("+0.35");
            xmp.GetArrayItem(XmpConstants.NsDC, "subject", 1).Value.Should().Be("bird");
        }

        // A RAW whose photo has a level gets its rating in a new sidecar beside it, named as the RAW with .xmp, a photo without a
        // level none; the start tells the sidecars are written, each folder how many, each photo's in the details, and the
        // measurements note it. In each of the four ways the folders can be set.
        [TestCase("", "RAW")]
        [TestCase("", "")]
        [TestCase("JPG", "RAW")]
        [TestCase("JPG", "")]
        public void EachRawGetsItsLevelsRatingInItsSidecar(string jpgFolder, string rawFolder)
        {
            var folderPath = NewFolder("250607");
            var jpgPath = Path.Combine(folderPath, jpgFolder);
            var rawPath = Path.Combine(folderPath, rawFolder);
            WriteSharpPhoto(jpgPath, rawPath, "a");
            WritePhoto(jpgPath, rawPath, "b");

            MeasureWithSidecars(jpgFolder, rawFolder).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            RatingIn(Path.Combine(rawPath, "a.xmp")).Should().Be("2");
            Directory.GetFiles(folderPath, "*.xmp", SearchOption.AllDirectories).Should().Equal(Path.Combine(rawPath, "a.xmp"));
            reporter.Of(MessageType.Status).Should().Contain("Outputs: the RAWs' XMP sidecars");
            reporter.Of(MessageType.Info).Should().EndWith($"XMP sidecars in {folderPath}: 1 written (1 new)");
            reporter.Of(MessageType.Verbose).Should().Contain($"Sidecar of {Path.Combine(rawPath, "a.cr3")}: 2 stars (Sharp), in a new sidecar")
                .And.NotContain(message => message.Contains("b.cr3", StringComparison.Ordinal) && message.StartsWith("Sidecar", StringComparison.Ordinal));
            SidecarNoteIn(folderPath, "a.cr3").Should().Be(new XmpSidecar.Note(2, null, true));
            SidecarNoteIn(folderPath, "b.cr3").Should().BeNull();
            reporter.Of(MessageType.Status).Should().NotContain(message => message.StartsWith("XMP", StringComparison.Ordinal));
        }

        // Each level's rating as the table says it; an empty one leaves that level's photos alone
        [Test]
        public void TheRatingsAreTheTablesAndAnEmptyOneLeavesItsLevelAlone()
        {
            var folderPath = NewFolder("250607");
            var settings = WriteAMovement(folderPath);
            (settings.XmpSidecars.Ratings.Sharp, settings.XmpSidecars.Ratings.Best) = (null, 5);

            MeasureWithSidecars("", "RAW", settings).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            Directory.GetFiles(Path.Combine(folderPath, "RAW"), "*.xmp").Should().HaveCount(2);
            RatingIn(Path.Combine(folderPath, "RAW", "a.xmp")).Should().Be("5");
            File.Exists(Path.Combine(folderPath, "RAW", "c.xmp")).Should().BeFalse();
            reporter.Of(MessageType.Info).Should().EndWith($"XMP sidecars in {folderPath}: 2 written (2 new)");
            reporter.Of(MessageType.Verbose).Should().Contain($"Sidecar of {Path.Combine(folderPath, "RAW", "a.cr3")}: 5 stars (Best), in a new sidecar");
        }

        // Measure's own ratings follow the levels in each run: rejected as Trash by other limits, then, as Trash is left alone, put
        // back, deleting the sidecars made for them
        [Test]
        public void MeasuresOwnRatingsFollowTheLevels()
        {
            var folderPath = NewFolder("250607");
            var rawPath = Path.Combine(folderPath, "RAW");
            WriteSharpPhoto(folderPath, rawPath, "a");
            WriteSharpPhoto(folderPath, rawPath, "b");
            MeasureWithSidecars("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);

            reporter = new RecordingReporter();
            MeasureWithSidecars("", "RAW", TrashBelow390()).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            RatingIn(Path.Combine(rawPath, "a.xmp")).Should().Be("-1");
            reporter.Of(MessageType.Info).Should().EndWith($"XMP sidecars in {folderPath}: 2 written");
            reporter.Of(MessageType.Verbose).Should().Contain($"Sidecar of {Path.Combine(rawPath, "a.cr3")}: Rejected (Trash), written");
            SidecarNoteIn(folderPath, "a.cr3").Should().Be(new XmpSidecar.Note(-1, null, true));

            reporter = new RecordingReporter();
            var settings = TrashBelow390();
            settings.XmpSidecars.Ratings.Trash = null;
            MeasureWithSidecars("", "RAW", settings).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            Directory.GetFiles(rawPath, "*.xmp").Should().BeEmpty();
            reporter.Of(MessageType.Info).Should().EndWith($"XMP sidecars in {folderPath}: 2 put back");
            reporter.Of(MessageType.Verbose).Should().Contain($"Sidecar of {Path.Combine(rawPath, "a.cr3")}: put back as it was before, no sidecar, so it's deleted");
            MeasuredIn(folderPath).Should().OnlyContain(photo => photo.Outputs == null);
        }

        // A note this version can't read is taken for none, so the rating there is kept as set by hand
        [Test]
        public void ANoteThatCantBeReadIsTakenForNone()
        {
            var folderPath = NewFolder("250607");
            WriteSharpPhoto(folderPath, Path.Combine(folderPath, "RAW"), "a");
            MeasureWithSidecars("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);
            Tamper(folderPath, "a.cr3", photo => photo with { Outputs = new() { [XmpSidecar.NoteName] = JObject.Parse("""{"rating":"many"}""") } });

            reporter = new RecordingReporter();
            MeasureWithSidecars("", "RAW", TrashBelow390()).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            RatingIn(Path.Combine(folderPath, "RAW", "a.xmp")).Should().Be("2");
            reporter.Of(MessageType.Info).Should().EndWith($"XMP sidecars in {folderPath}: 1 kept as set by hand");
        }

        // A rating as a sidecar has it, in the words of the ratings' choices, any other as it is
        [TestCase(null, "no rating")]
        [TestCase("0", "no rating")]
        [TestCase("-1", "rejected")]
        [TestCase("1", "1 star")]
        [TestCase("5", "5 stars")]
        [TestCase("6", "rating 6")]
        [TestCase("-2", "rating -2")]
        [TestCase("2.5", "rating 2.5")]
        [TestCase("high", "rating high")]
        public void ASidecarsRatingIsToldInWords(string? rating, string words)
        {
            Measure.WordsOfWritten(rating).Should().Be(words);
        }

        // Written only when it changes, so an unchanged sidecar keeps its date, and so do the measurements
        [Test]
        public void AnUnchangedSidecarKeepsItsDate()
        {
            var folderPath = NewFolder("250607");
            WriteSharpPhoto(folderPath, Path.Combine(folderPath, "RAW"), "a");
            MeasureWithSidecars("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);
            var sidecar = Path.Combine(folderPath, "RAW", "a.xmp");
            var measurements = MeasurementsFile.PathIn(new DirectoryInfo(folderPath));
            var old = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(sidecar, old);
            File.SetLastWriteTimeUtc(measurements, old);

            reporter = new RecordingReporter();
            MeasureWithSidecars("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);

            File.GetLastWriteTimeUtc(sidecar).Should().Be(old);
            File.GetLastWriteTimeUtc(measurements).Should().Be(old);
            reporter.Of(MessageType.Info).Should().EndWith($"XMP sidecars in {folderPath}: 1 unchanged");
            reporter.Of(MessageType.Verbose).Should().Contain($"Sidecar of {Path.Combine(folderPath, "RAW", "a.cr3")}: 2 stars (Sharp), unchanged");
        }

        // One set by hand or by another program is kept, replaced when asked, everything else kept; Measure's then is put back to
        // what was there when its level is left alone
        [Test]
        public void ARatingSetByHandIsKeptUnlessReplaced()
        {
            var folderPath = NewFolder("250607");
            var rawPath = Path.Combine(folderPath, "RAW");
            WriteSharpPhoto(folderPath, rawPath, "a");
            var sidecar = Path.Combine(rawPath, "a.xmp");
            WriteLightroomSidecar(sidecar, "4");
            var bytes = File.ReadAllBytes(sidecar);

            MeasureWithSidecars("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);

            File.ReadAllBytes(sidecar).Should().Equal(bytes);
            reporter.Of(MessageType.Info).Should().EndWith($"XMP sidecars in {folderPath}: 1 kept as set by hand");
            reporter.Of(MessageType.Verbose).Should().Contain($"Sidecar of {Path.Combine(rawPath, "a.cr3")}: 4 stars kept, as set by hand, rather than 2 stars (Sharp)");

            reporter = new RecordingReporter();
            MeasureWithSidecars("", "RAW", new RateSettings { XmpSidecars = { ReplaceRatings = true } }).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            RatingIn(sidecar).Should().Be("2");
            LightroomsAreKept(sidecar);
            reporter.Of(MessageType.Status).Should().Contain("Outputs: the RAWs' XMP sidecars, replacing ratings already set");
            reporter.Of(MessageType.Info).Should().EndWith($"XMP sidecars in {folderPath}: 1 replaced");
            reporter.Of(MessageType.Verbose).Should().Contain($"Sidecar of {Path.Combine(rawPath, "a.cr3")}: 2 stars (Sharp), replacing 4 stars");

            reporter = new RecordingReporter();
            MeasureWithSidecars("", "RAW", new RateSettings { XmpSidecars = { Ratings = { Sharp = null } } }).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            RatingIn(sidecar).Should().Be("4");
            LightroomsAreKept(sidecar);
            reporter.Of(MessageType.Info).Should().EndWith($"XMP sidecars in {folderPath}: 1 put back");
            reporter.Of(MessageType.Verbose).Should().Contain($"Sidecar of {Path.Combine(rawPath, "a.cr3")}: put back as it was before, 4 stars");
        }

        // Measure's changed by hand since is the user's: kept, also when Measure would have none now
        [Test]
        public void MeasuresRatingChangedByHandIsKept()
        {
            var folderPath = NewFolder("250607");
            var rawPath = Path.Combine(folderPath, "RAW");
            WriteSharpPhoto(folderPath, rawPath, "a");
            MeasureWithSidecars("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);
            var sidecar = Path.Combine(rawPath, "a.xmp");
            WriteLightroomSidecar(sidecar, "0");

            reporter = new RecordingReporter();
            MeasureWithSidecars("", "RAW", TrashBelow390()).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            RatingIn(sidecar).Should().Be("0");
            reporter.Of(MessageType.Verbose).Should().Contain($"Sidecar of {Path.Combine(rawPath, "a.cr3")}: no rating kept, as set by hand, rather than Rejected (Trash)");

            reporter = new RecordingReporter();
            MeasureWithSidecars("", "RAW", new RateSettings { XmpSidecars = { Ratings = { Sharp = null } } }).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            RatingIn(sidecar).Should().Be("0");
            LightroomsAreKept(sidecar);
            reporter.Of(MessageType.Info).Should().EndWith($"XMP sidecars in {folderPath}: none written, as none of its photos has a rating to write");
            SidecarNoteIn(folderPath, "a.cr3").Should().Be(new XmpSidecar.Note(2, null, true));
        }

        // An unrated one, as Lightroom writes 0 for it, gets the rating, everything else kept, and gets back its 0
        [Test]
        public void AnUnratedSidecarGetsTheRating()
        {
            var folderPath = NewFolder("250607");
            var rawPath = Path.Combine(folderPath, "RAW");
            WriteSharpPhoto(folderPath, rawPath, "a");
            var sidecar = Path.Combine(rawPath, "a.xmp");
            WriteLightroomSidecar(sidecar, "0");

            MeasureWithSidecars("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);

            RatingIn(sidecar).Should().Be("2");
            LightroomsAreKept(sidecar);
            reporter.Of(MessageType.Info).Should().EndWith($"XMP sidecars in {folderPath}: 1 written");
            reporter.Of(MessageType.Verbose).Should().Contain($"Sidecar of {Path.Combine(rawPath, "a.cr3")}: 2 stars (Sharp), written");

            reporter = new RecordingReporter();
            MeasureWithSidecars("", "RAW", new RateSettings { XmpSidecars = { Ratings = { Sharp = null } } }).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            RatingIn(sidecar).Should().Be("0");
            reporter.Of(MessageType.Verbose).Should().Contain($"Sidecar of {Path.Combine(rawPath, "a.cr3")}: put back as it was before, no rating");
        }

        // Found by its name in any letter case, also when hidden, and written into, no second one made
        [Test]
        public void ASidecarInAnyLetterCaseIsWrittenInto()
        {
            var folderPath = NewFolder("250607");
            var rawPath = Path.Combine(folderPath, "RAW");
            WriteSharpPhoto(folderPath, rawPath, "a");
            var sidecar = Path.Combine(rawPath, "A.XMP");
            WriteLightroomSidecar(sidecar, "4");
            if (OperatingSystem.IsWindows()) File.SetAttributes(sidecar, FileAttributes.Hidden);

            MeasureWithSidecars("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);

            Directory.GetFiles(rawPath, "*", new EnumerationOptions { AttributesToSkip = 0 }).Select(Path.GetFileName).Should().BeEquivalentTo("a.cr3", "A.XMP");
            RatingIn(sidecar).Should().Be("4");
            reporter.Of(MessageType.Info).Should().EndWith($"XMP sidecars in {folderPath}: 1 kept as set by hand");
        }

        // Where the file system tells the letter cases apart, the one named as the RAW is written into, the other left alone
        [Test]
        public void OfTwoSidecarsInOtherLetterCasesTheOneNamedAsTheRawIsWritten()
        {
            var folderPath = NewFolder("250607");
            var rawPath = Path.Combine(folderPath, "RAW");
            WriteSharpPhoto(folderPath, rawPath, "a");
            WriteLightroomSidecar(Path.Combine(rawPath, "A.XMP"), "4");
            WriteLightroomSidecar(Path.Combine(rawPath, "a.XMP"), "0");
            WriteLightroomSidecar(Path.Combine(rawPath, "a.xmp"), "0");
            if (Directory.GetFiles(rawPath).Length < 4) Assert.Ignore("The file system doesn't tell the letter cases apart");

            MeasureWithSidecars("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);

            RatingIn(Path.Combine(rawPath, "a.xmp")).Should().Be("2");
            RatingIn(Path.Combine(rawPath, "A.XMP")).Should().Be("4");
            RatingIn(Path.Combine(rawPath, "a.XMP")).Should().Be("0");

            File.Delete(Path.Combine(rawPath, "a.xmp"));
            reporter = new RecordingReporter();
            MeasureWithSidecars("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);

            RatingIn(Path.Combine(rawPath, "A.XMP")).Should().Be("4");
            RatingIn(Path.Combine(rawPath, "a.XMP")).Should().Be("0");
        }

        // Left alone, with a warning, why in the details; the others are written
        [Test]
        public void ASidecarThatCantBeReadIsLeftAlone()
        {
            var folderPath = NewFolder("250607");
            var rawPath = Path.Combine(folderPath, "RAW");
            WriteSharpPhoto(folderPath, rawPath, "a");
            WriteSharpPhoto(folderPath, rawPath, "b");
            File.WriteAllText(Path.Combine(rawPath, "a.xmp"), "not XMP at all");

            MeasureWithSidecars("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);

            File.ReadAllText(Path.Combine(rawPath, "a.xmp")).Should().Be("not XMP at all");
            RatingIn(Path.Combine(rawPath, "b.xmp")).Should().Be("2");
            reporter.Of(MessageType.Warning).Should().Equal($"XMP sidecars that can't be read, left alone: 1 in {folderPath}");
            reporter.Of(MessageType.Verbose).Should().Contain(message => message.StartsWith($"Can't read the XMP sidecar {Path.Combine(rawPath, "a.xmp")}: ", StringComparison.Ordinal));
            reporter.Of(MessageType.Info).Should().EndWith($"XMP sidecars in {folderPath}: 1 written (1 new)");
        }

        // An error with the first's name and why, what to do, as the measurements are kept; the run goes on with the next folder.
        // A run of several folders tells the totals at the end.
        [Test]
        public void ASidecarThatCantBeWrittenIsAnError()
        {
            var rootPath = NewFolder("2025");
            var first = Path.Combine(rootPath, "250607");
            var second = Path.Combine(rootPath, "250608");
            WriteSharpPhoto(first, Path.Combine(first, "RAW"), "a");
            WriteSharpPhoto(second, Path.Combine(second, "RAW"), "a");
            Directory.CreateDirectory(Path.Combine(first, "RAW", "a.xmp"));

            MeasureWithSidecars("", "RAW").MeasureFolder(new DirectoryInfo(rootPath), false, token);

            reporter.Of(MessageType.Error).Should().ContainSingle().Which.Should().StartWith($"XMP sidecars that can't be written: 1 in {first}, e.g. a.xmp: ")
                .And.EndWith(" Measure the folder again once they can be written, which takes seconds, as its measurements are kept.");
            reporter.Of(MessageType.Verbose).Should().Contain(message => message.StartsWith($"Can't write the XMP sidecar {Path.Combine(first, "RAW", "a.xmp")}: ", StringComparison.Ordinal));
            reporter.Of(MessageType.Info).Should().NotContain(message => message.StartsWith($"XMP sidecars in {first}", StringComparison.Ordinal));
            SidecarNoteIn(first, "a.cr3").Should().BeNull();
            RatingIn(Path.Combine(second, "RAW", "a.xmp")).Should().Be("2");
            reporter.Of(MessageType.Status).Should().EndWith("XMP sidecars: 1 written (1 new), 1 can't be written");

            Directory.Delete(Path.Combine(first, "RAW", "a.xmp"));
            reporter = new RecordingReporter();
            MeasureWithSidecars("", "RAW").MeasureFolder(new DirectoryInfo(rootPath), false, token);

            reporter.Of(MessageType.Error).Should().BeEmpty();
            reporter.Of(MessageType.Status).Should().EndWith("XMP sidecars: 1 written (1 new), 1 unchanged");
        }

        // No photo with a rating to write: each folder says so, the totals too; with the Excel list both outputs are told
        [Test]
        public void NoRatingToWriteIsTold()
        {
            var (folderPath, _, _) = TwoPhotos("", "RAW");
            var second = NewFolder("250608");
            WritePhoto(second, Path.Combine(second, "RAW"), "a");

            MeasureWithSidecars("", "RAW", new RateSettings { ExcelList = { Write = true } }).MeasureFolder(new DirectoryInfo(tempFolderPath), false, token);

            Directory.GetFiles(tempFolderPath, "*.xmp", SearchOption.AllDirectories).Should().BeEmpty();
            reporter.Of(MessageType.Status).Should().Contain("Outputs: the Excel list, {pfolder}_measurements.xlsx in each folder measured; the RAWs' XMP sidecars")
                .And.EndWith("XMP sidecars: none written, as no photo has a rating to write");
            reporter.Of(MessageType.Info).Should().Contain($"XMP sidecars in {folderPath}: none written, as none of its photos has a rating to write");
        }

        // A folder of JPGs only, measured as the folder given, has no RAWs for sidecars
        [Test]
        public void AFolderOfJpgsOnlyGetsNoSidecars()
        {
            var folderPath = NewFolder("250607");
            Write(folderPath, "a.jpg");

            MeasureWithSidecars("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);

            Directory.GetFiles(folderPath, "*.xmp", SearchOption.AllDirectories).Should().BeEmpty();
            reporter.Of(MessageType.Info).Should().EndWith($"No XMP sidecars in {folderPath}, as it has no RAWs: they're written for the RAWs only");
        }

        // Off by default, so nothing is written, nor told
        [Test]
        public void NoSidecarIsWrittenWhenItsOff()
        {
            var folderPath = NewFolder("250607");
            WriteSixPlaces(folderPath);

            MeasureWith("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);

            Directory.GetFiles(folderPath, "*.xmp", SearchOption.AllDirectories).Should().BeEmpty();
            reporter.Messages.Should().NotContain(message => message.Message.Contains("XMP", StringComparison.Ordinal) || message.Message.Contains("idecar", StringComparison.Ordinal));
            SidecarNoteIn(folderPath, "eye.cr3").Should().BeNull();
        }

        // The note follows its photo, renamed with its sidecar, as Rename takes it along, or measured again; one that can't be
        // measured now is left alone, its sidecar and note kept
        [Test]
        public void TheNoteFollowsItsPhoto()
        {
            var folderPath = NewFolder("250607");
            var rawPath = Path.Combine(folderPath, "RAW");
            WriteSharpPhoto(folderPath, rawPath, "a");
            WriteHashFile(rawPath, "a.cr3", "AAAA");
            MeasureWithSidecars("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);
            RenamePhoto(folderPath, rawPath, "a", "c");
            File.Move(Path.Combine(rawPath, "a.xmp"), Path.Combine(rawPath, "c.xmp"));

            reporter = new RecordingReporter();
            MeasureWithSidecars("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Info).Should().Contain($"Measurements of the 1 photo in {folderPath}: 1 found renamed").And.EndWith($"XMP sidecars in {folderPath}: 1 unchanged");
            SidecarNoteIn(folderPath, "c.cr3").Should().Be(new XmpSidecar.Note(2, null, true));

            File.SetLastWriteTimeUtc(Path.Combine(rawPath, "c.cr3"), File.GetLastWriteTimeUtc(Path.Combine(rawPath, "c.cr3")).AddMinutes(1));
            reporter = new RecordingReporter();
            MeasureWithSidecars("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Info).Should().Contain($"Measurements of the 1 photo in {folderPath}: 1 measured again as changed since").And.EndWith($"XMP sidecars in {folderPath}: 1 unchanged");
            SidecarNoteIn(folderPath, "c.cr3").Should().Be(new XmpSidecar.Note(2, null, true));

            File.WriteAllText(Path.Combine(rawPath, "c.cr3"), "This is no RAW at all.");
            reporter = new RecordingReporter();
            MeasureWithSidecars("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);

            RatingIn(Path.Combine(rawPath, "c.xmp")).Should().Be("2");
            reporter.Of(MessageType.Info).Should().EndWith($"XMP sidecars in {folderPath}: none written, as none of its photos has a rating to write");
            SidecarNoteIn(folderPath, "c.cr3").Should().Be(new XmpSidecar.Note(2, null, true));
        }

        // In the measurements file, among the photo's outputs, what was there before left out when there was none; an output's
        // note this version doesn't know is kept, also when the sidecars are off
        [Test]
        public void TheNotesAreKeptWithTheMeasurements()
        {
            var folderPath = NewFolder("250607");
            var rawPath = Path.Combine(folderPath, "RAW");
            WriteSharpPhoto(folderPath, rawPath, "a");
            WriteSharpPhoto(folderPath, rawPath, "b");
            MeasureWithSidecars("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);

            using (var reader = new StreamReader(new GZipStream(File.OpenRead(MeasurementsFile.PathIn(new DirectoryInfo(folderPath))), CompressionMode.Decompress), Encoding.UTF8))
                JObject.Parse(reader.ReadToEnd())["photos"]![0]!["outputs"]!.ToString(Newtonsoft.Json.Formatting.None).Should().Be("""{"xmpSidecar":{"rating":2,"made":true}}""");

            var unknown = JObject.Parse("""{"tag":"green"}""");
            Tamper(folderPath, "a.cr3", photo => photo with { Outputs = new(photo.Outputs!) { ["fastStone"] = unknown } });
            reporter = new RecordingReporter();
            MeasureWithSidecars("", "RAW", TrashBelow390()).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            MeasuredIn(folderPath)[0].Outputs!.Keys.Should().BeEquivalentTo("fastStone", "xmpSidecar");
            MeasuredIn(folderPath)[0].Outputs!["fastStone"].ToString(Newtonsoft.Json.Formatting.None).Should().Be("""{"tag":"green"}""");
            SidecarNoteIn(folderPath, "a.cr3").Should().Be(new XmpSidecar.Note(-1, null, true));

            File.Delete(Path.Combine(folderPath, "b.jpg"));
            reporter = new RecordingReporter();
            MeasureWith("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);

            MeasuredIn(folderPath)[0].Outputs!["fastStone"].ToString(Newtonsoft.Json.Formatting.None).Should().Be("""{"tag":"green"}""");
            MeasuredIn(folderPath)[1].Gone.Should().NotBeNull();
        }

        // Cancelled once the levels are known, no sidecar is written, the measurements kept
        [Test]
        public void CancelledWhileWritingTheSidecarsItSaysSo()
        {
            var folderPath = NewFolder("250607");
            WriteSharpPhoto(folderPath, Path.Combine(folderPath, "RAW"), "a");
            using var tokenSource = new CancellationTokenSource();
            reporter.CancelAt(tokenSource, "Levels of the 1 photo", 1, MessageType.Info);

            FluentActions.Invoking(() => MeasureWithSidecars("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, tokenSource.Token))
                .Should().Throw<OperationCanceledException>().WithMessage($"Measuring cancelled while writing the XMP sidecars in {folderPath}; what was written so far is noted with its measurements.");

            Directory.GetFiles(folderPath, "*.xmp", SearchOption.AllDirectories).Should().BeEmpty();
            MeasuredIn(folderPath).Should().ContainSingle();
        }

        private static RateSettings MovementWithKeywords(string folderPath)
        {
            var settings = WriteAMovement(folderPath);
            settings.XmpSidecars.PoseKeywords = true;
            return settings;
        }

        private static List<string> KeywordsIn(string sidecarPath, string ns, string name)
        {
            var xmp = XmpMetaFactory.ParseFromBuffer(File.ReadAllBytes(sidecarPath));
            return Enumerable.Range(1, xmp.CountArrayItems(ns, name)).Select(index => xmp.GetArrayItem(ns, name, index).Value).ToList();
        }

        private static List<string> FlatKeywordsIn(string sidecarPath) => KeywordsIn(sidecarPath, XmpConstants.NsDC, "subject");

        private static List<string> KeywordsWithPathsIn(string sidecarPath) => KeywordsIn(sidecarPath, "http://ns.adobe.com/lightroom/1.0/", "hierarchicalSubject");

        // Each photo measured gets its pose and its movement as keywords, also one whose level's rating is left alone, in a sidecar
        // made for them; the start tells it, each photo's in the details, and the measurements note them
        [Test]
        public void EachPhotoGetsItsPoseAsKeywords()
        {
            var folderPath = NewFolder("250607");
            var rawPath = Path.Combine(folderPath, "RAW");
            var settings = MovementWithKeywords(folderPath);
            settings.XmpSidecars.Ratings.Sharp = null;

            MeasureWithSidecars("", "RAW", settings).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            Directory.GetFiles(rawPath, "*.xmp").Should().HaveCount(5);
            RatingIn(Path.Combine(rawPath, "a.xmp")).Should().Be("3");
            FlatKeywordsIn(Path.Combine(rawPath, "a.xmp")).Should().Equal("Pose 1", "Movement 1");
            RatingIn(Path.Combine(rawPath, "c.xmp")).Should().BeNull();
            FlatKeywordsIn(Path.Combine(rawPath, "c.xmp")).Should().Equal("Pose 3", "Movement 1");
            KeywordsWithPathsIn(Path.Combine(rawPath, "c.xmp")).Should().Equal("Measure|Pose 3", "Measure|Movement 1");
            reporter.Of(MessageType.Status).Should().Contain("Outputs: the RAWs' XMP sidecars, with the poses as keywords");
            reporter.Of(MessageType.Info).Should().EndWith($"XMP sidecars in {folderPath}: 5 written (5 new)");
            reporter.Of(MessageType.Verbose).Should().Contain(new[] {
                $"Sidecar of {Path.Combine(rawPath, "a.cr3")}: 3 stars (Best), Pose 1, Movement 1, in a new sidecar",
                $"Sidecar of {Path.Combine(rawPath, "c.cr3")}: Pose 3, Movement 1, in a new sidecar" });
            SidecarNoteIn(folderPath, "c.cr3").Should().Be(new XmpSidecar.Note(null, null, true, ["Measure|Pose 3", "Measure|Movement 1"]));
        }

        // The same keywords again leave the sidecars alone, and the measurements
        [Test]
        public void TheSameKeywordsKeepTheSidecarsDate()
        {
            var folderPath = NewFolder("250607");
            var rawPath = Path.Combine(folderPath, "RAW");
            var settings = MovementWithKeywords(folderPath);
            settings.XmpSidecars.Ratings.Sharp = null;
            MeasureWithSidecars("", "RAW", settings).MeasureFolder(new DirectoryInfo(folderPath), false, token);
            var old = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            var files = new[] { Path.Combine(rawPath, "a.xmp"), Path.Combine(rawPath, "c.xmp"), MeasurementsFile.PathIn(new DirectoryInfo(folderPath)) };
            foreach (var file in files) File.SetLastWriteTimeUtc(file, old);

            reporter = new RecordingReporter();
            settings.XmpSidecars.ReplaceRatings = true;
            MeasureWithSidecars("", "RAW", settings).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            files.Select(File.GetLastWriteTimeUtc).Should().AllBeEquivalentTo(old);
            reporter.Of(MessageType.Status).Should().Contain("Outputs: the RAWs' XMP sidecars, with the poses as keywords, replacing ratings already set");
            reporter.Of(MessageType.Info).Should().EndWith($"XMP sidecars in {folderPath}: 5 unchanged");
            reporter.Of(MessageType.Verbose).Should().Contain(new[] {
                $"Sidecar of {Path.Combine(rawPath, "a.cr3")}: 3 stars (Best), Pose 1, Movement 1, unchanged",
                $"Sidecar of {Path.Combine(rawPath, "c.cr3")}: Pose 3, Movement 1, unchanged" });
        }

        // Turned off, they're taken out: a sidecar made for them alone is deleted, the others keep their rating
        [Test]
        public void TurnedOffThePosesKeywordsAreTakenOut()
        {
            var folderPath = NewFolder("250607");
            var rawPath = Path.Combine(folderPath, "RAW");
            var settings = MovementWithKeywords(folderPath);
            settings.XmpSidecars.Ratings.Sharp = null;
            MeasureWithSidecars("", "RAW", settings).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            reporter = new RecordingReporter();
            settings.XmpSidecars.PoseKeywords = false;
            MeasureWithSidecars("", "RAW", settings).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            File.Exists(Path.Combine(rawPath, "c.xmp")).Should().BeFalse();
            RatingIn(Path.Combine(rawPath, "a.xmp")).Should().Be("3");
            FlatKeywordsIn(Path.Combine(rawPath, "a.xmp")).Should().BeEmpty();
            reporter.Of(MessageType.Status).Should().Contain("Outputs: the RAWs' XMP sidecars");
            reporter.Of(MessageType.Info).Should().EndWith($"XMP sidecars in {folderPath}: 5 put back");
            reporter.Of(MessageType.Verbose).Should().Contain(new[] {
                $"Sidecar of {Path.Combine(rawPath, "a.cr3")}: 3 stars (Best), unchanged; Pose 1, Movement 1 taken out",
                $"Sidecar of {Path.Combine(rawPath, "c.cr3")}: put back as it was before, no sidecar, so it's deleted" });
            SidecarNoteIn(folderPath, "a.cr3").Should().Be(new XmpSidecar.Note(3, null, true));
            SidecarNoteIn(folderPath, "c.cr3").Should().BeNull();
        }

        // Measure's keywords of another numbering are replaced, also without a note, the user's own kept
        [Test]
        public void KeywordsOfAnotherPoseAreReplaced()
        {
            var folderPath = NewFolder("250607");
            var rawPath = Path.Combine(folderPath, "RAW");
            var settings = MovementWithKeywords(folderPath);
            settings.XmpSidecars.Ratings.Sharp = null;
            var sidecar = Path.Combine(rawPath, "c.xmp");
            File.WriteAllText(sidecar, """
                <x:xmpmeta xmlns:x="adobe:ns:meta/">
                 <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
                  <rdf:Description rdf:about="" xmlns:crs="http://ns.adobe.com/camera-raw-settings/1.0/" xmlns:dc="http://purl.org/dc/elements/1.1/"
                    xmlns:lr="http://ns.adobe.com/lightroom/1.0/" crs:Exposure2012="+0.35">
                   <dc:subject><rdf:Bag><rdf:li>bird</rdf:li><rdf:li>Pose 7</rdf:li></rdf:Bag></dc:subject>
                   <lr:hierarchicalSubject><rdf:Bag><rdf:li>Animals|bird</rdf:li><rdf:li>Measure|Pose 7</rdf:li></rdf:Bag></lr:hierarchicalSubject>
                  </rdf:Description>
                 </rdf:RDF>
                </x:xmpmeta>
                """);

            MeasureWithSidecars("", "RAW", settings).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            FlatKeywordsIn(sidecar).Should().Equal("bird", "Pose 3", "Movement 1");
            KeywordsWithPathsIn(sidecar).Should().Equal("Animals|bird", "Measure|Pose 3", "Measure|Movement 1");
            LightroomsAreKept(sidecar);
            reporter.Of(MessageType.Info).Should().EndWith($"XMP sidecars in {folderPath}: 5 written (4 new)");
            reporter.Of(MessageType.Verbose).Should().Contain($"Sidecar of {Path.Combine(rawPath, "c.cr3")}: Pose 3, Movement 1, in place of Pose 7");
        }

        // A rating set by hand is kept and the keywords written beside it, each told on its own
        [Test]
        public void ARatingKeptAsSetByHandGetsTheKeywords()
        {
            var folderPath = NewFolder("250607");
            var rawPath = Path.Combine(folderPath, "RAW");
            var settings = MovementWithKeywords(folderPath);
            WriteLightroomSidecar(Path.Combine(rawPath, "c.xmp"), "4");

            MeasureWithSidecars("", "RAW", settings).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            RatingIn(Path.Combine(rawPath, "c.xmp")).Should().Be("4");
            FlatKeywordsIn(Path.Combine(rawPath, "c.xmp")).Should().Equal("bird", "Pose 3", "Movement 1");
            reporter.Of(MessageType.Info).Should().EndWith($"XMP sidecars in {folderPath}: 4 written (4 new), 1 kept as set by hand");
            reporter.Of(MessageType.Verbose).Should().Contain($"Sidecar of {Path.Combine(rawPath, "c.cr3")}: 4 stars kept, as set by hand, rather than 2 stars (Sharp); Pose 3, Movement 1, written");
        }

        // Numbered with as many digits as the folder has poses and movements, so they sort right; a photo not measured gets none
        [Test]
        public void TheKeywordsNumbersHaveTheFoldersDigits()
        {
            var found = new PosesFound([new PhotoInPoses(3, 2, null), null, new PhotoInPoses(112, null, BestType.SharpestOfThePose)], 120, Enumerable.Repeat(new Movement([0], 1), 10).ToList(), []);

            Measure.KeywordsOf(found).Should().BeEquivalentTo(new List<string>?[] { ["Measure|Pose 003", "Measure|Movement 02"], null, ["Measure|Pose 112"] }, options => options.WithStrictOrdering());
            Measure.KeywordsOf(new PosesFound([new PhotoInPoses(9, 1, null)], 9, [new Movement([0], 1)], [])).Should().BeEquivalentTo(new List<string>?[] { ["Measure|Pose 9", "Measure|Movement 1"] });
        }

        // A photo whose RAW hasn't changed takes its measurements from the file, which isn't written again, so it keeps its date.
        // In each of the four ways the folders can be set.
        [TestCase("", "RAW")]
        [TestCase("", "")]
        [TestCase("JPG", "RAW")]
        [TestCase("JPG", "")]
        public void AnUnchangedPhotoIsTakenFromTheFile(string jpgFolder, string rawFolder)
        {
            var (folderPath, jpgPath, _) = TwoPhotos(jpgFolder, rawFolder);
            MeasureWith(jpgFolder, rawFolder).MeasureFolder(new DirectoryInfo(folderPath), false, token);
            Tamper(folderPath, "a.cr3", Sharpness50);
            var path = MeasurementsFile.PathIn(new DirectoryInfo(folderPath));
            var written = File.GetLastWriteTimeUtc(path);

            RunAgain(jpgFolder, rawFolder, folderPath);

            reporter.Of(MessageType.Info).Should().StartWith($"Measurements of the 2 photos in {folderPath}: 2 from the earlier measurements");
            reporter.Of(MessageType.Verbose).Should().Contain($"Measures of {Path.Combine(jpgPath, "a.jpg")}, from the earlier measurements: {EyeMeasures.Replace("333", "500")}");
            File.GetLastWriteTimeUtc(path).Should().Be(written);
            reporter.ReportedProgress.Should().BeEmpty();
        }

        // A RAW whose date or size changed since, e.g. by a recipe saved in DPP, is measured again
        [TestCase(true)]
        [TestCase(false)]
        public void AChangedPhotoIsMeasuredAgain(bool sizeChanged)
        {
            var (folderPath, jpgPath, rawPath) = TwoPhotos("", "RAW");
            MeasureWith("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);
            Tamper(folderPath, "a.cr3", Sharpness50);
            var raw = Path.Combine(rawPath, "a.cr3");
            var date = File.GetLastWriteTimeUtc(raw);
            if (sizeChanged)
            {
                File.AppendAllText(raw, "recipe");
                File.SetLastWriteTimeUtc(raw, date);
            }
            else
                File.SetLastWriteTimeUtc(raw, date.AddMinutes(1));

            RunAgain("", "RAW", folderPath);

            reporter.Of(MessageType.Info).Should().StartWith($"Measurements of the 2 photos in {folderPath}: 1 measured again as changed since, 1 from the earlier measurements");
            reporter.Of(MessageType.Verbose).Should().Contain($"Measures of {Path.Combine(jpgPath, "a.jpg")}, measured again as changed since: {EyeMeasures}");
            var measured = MeasuredIn(folderPath)[0];
            (measured.Size, measured.LastChange).Should().Be((new FileInfo(raw).Length, File.GetLastWriteTimeUtc(raw)));
        }

        // Measuring again is for the photos an older AI model measured, so without a model nothing is
        [Test]
        public void MeasuringAgainLeavesThePhotosMeasuredWithoutAModel()
        {
            var (folderPath, _, _) = TwoPhotos("", "RAW");
            MeasureWith("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);
            Tamper(folderPath, "a.cr3", Sharpness50);

            RunAgain("", "RAW", folderPath, true);

            reporter.Of(MessageType.Info).Should().StartWith($"Measurements of the 2 photos in {folderPath}: 2 from the earlier measurements");
            reporter.Of(MessageType.Status).Should().EndWith("\"Measure again\" (-force) changed nothing, as this run doesn't use the AI model");
            MeasuredIn(folderPath)[0].Measures.Sharpness!.Steepness.Should().Be(0.5);
        }

        // Measured an older way, a photo is measured again, as a pose's shots are compared by their measures
        [Test]
        public void APhotoMeasuredAnOlderWayIsMeasuredAgain()
        {
            var (folderPath, jpgPath, _) = TwoPhotos("", "RAW");
            MeasureWith("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);
            Tamper(folderPath, "a.cr3", photo => Sharpness50(photo) with { MeasuringVersion = Measuring.Version - 1 });

            RunAgain("", "RAW", folderPath);

            reporter.Of(MessageType.Info).Should().StartWith($"Measurements of the 2 photos in {folderPath}: 1 measured again as measured an older way, 1 from the earlier measurements");
            reporter.Of(MessageType.Verbose).Should().Contain($"Measures of {Path.Combine(jpgPath, "a.jpg")}, measured again as measured an older way: {EyeMeasures}");
            MeasuredIn(folderPath)[0].MeasuringVersion.Should().Be(Measuring.Version);
        }

        private static void WriteHashFile(string rawPath, string raw, string contentHash) =>
            File.WriteAllText(Path.Combine(rawPath, $".{raw}.md5"), $"FDR hash 2\nfile md5 F{contentHash}\ncontent md5 {contentHash}\n");

        private static void RenamePhoto(string jpgPath, string rawPath, string from, string to)
        {
            File.Move(Path.Combine(jpgPath, from + ".jpg"), Path.Combine(jpgPath, to + ".jpg"));
            File.Move(Path.Combine(rawPath, from + ".cr3"), Path.Combine(rawPath, to + ".cr3"));
            if (File.Exists(Path.Combine(rawPath, $".{from}.cr3.md5"))) File.Move(Path.Combine(rawPath, $".{from}.cr3.md5"), Path.Combine(rawPath, $".{to}.cr3.md5"));
        }

        // A renamed photo is found by the content's hash in its hash file, which Rename takes along, though its shooting time had
        // been read otherwise; it keeps its measurements. In each of the four ways the folders can be set.
        [TestCase("", "RAW")]
        [TestCase("", "")]
        [TestCase("JPG", "RAW")]
        [TestCase("JPG", "")]
        public void ARenamedPhotoIsFoundByItsHash(string jpgFolder, string rawFolder)
        {
            var (folderPath, jpgPath, rawPath) = TwoPhotos(jpgFolder, rawFolder);
            WriteHashFile(rawPath, "a.cr3", "AAAA");
            MeasureWith(jpgFolder, rawFolder).MeasureFolder(new DirectoryInfo(folderPath), false, token);
            MeasuredIn(folderPath)[0].Hash.Should().Be("AAAA");
            Tamper(folderPath, "a.cr3", photo => Sharpness50(photo) with { Measures = Sharpness50(photo).Measures with { Taken = null } });
            RenamePhoto(jpgPath, rawPath, "a", "c");

            RunAgain(jpgFolder, rawFolder, folderPath);

            reporter.Of(MessageType.Info).Should().StartWith($"Measurements of the 2 photos in {folderPath}: 1 from the earlier measurements, 1 found renamed");
            reporter.Of(MessageType.Verbose).Should().Contain($"Measures of {Path.Combine(jpgPath, "c.jpg")}, found renamed from a.cr3: {EyeMeasures.Replace("333", "500")}");
            MeasuredIn(folderPath).Select(photo => (photo.File, photo.Hash, photo.Gone)).Should().Equal(("b.cr3", null, null), ("c.cr3", "AAAA", null));
        }

        // A phone's JPG with the test RAWs' shooting time and exposure in its EXIF data
        private byte[] JpgWithExif()
        {
            var raw = Path.Combine(NewFolder("source"), "source.cr3");
            File.WriteAllBytes(raw, Cr3(TestPictures.EdgeAtTheEye, MakerNote(), null, Exposure600()));
            using var handle = File.OpenHandle(raw);
            var file = new FileParts(handle, 256 * 1024);
            var content = RawContent.Read(file, "source.cr3", true);
            var jpeg = content.ReadLargestJpeg(file, out int width, out int height, out _);
            return ExifBlock.WithExif(jpeg, width, height, content.Metadata, false);
        }

        // In a folder of JPGs only, a renamed JPG without a hash file is found by its size, date and the shooting time of its own
        // EXIF data. In each of the four ways the folders can be set.
        [TestCase("", "RAW")]
        [TestCase("", "")]
        [TestCase("JPG", "RAW")]
        [TestCase("JPG", "")]
        public void ARenamedJpgWithoutARawIsFoundByItsShootingTime(string jpgFolder, string rawFolder)
        {
            var folderPath = NewFolder("phone");
            var jpgPath = Path.Combine(folderPath, jpgFolder);
            Directory.CreateDirectory(jpgPath);
            File.WriteAllBytes(Path.Combine(jpgPath, "PXL_1.jpg"), JpgWithExif());
            MeasureWith(jpgFolder, rawFolder).MeasureFolder(new DirectoryInfo(folderPath), false, token);
            MeasuredIn(folderPath).Single().Measures.Taken.Should().Be(new DateTime(2024, 5, 17, 6, 12, 34, 560));
            Tamper(folderPath, "PXL_1.jpg", photo => photo with { Measures = photo.Measures with { Detail = 1 } });
            File.Move(Path.Combine(jpgPath, "PXL_1.jpg"), Path.Combine(jpgPath, "PXL_2.jpg"));

            RunAgain(jpgFolder, rawFolder, folderPath);

            reporter.Of(MessageType.Info).Should().StartWith($"Measurements of the 1 photo in {folderPath}: 1 found renamed");
            MeasuredIn(folderPath).Select(photo => (photo.File, photo.Measures.Detail)).Should().Equal(("PXL_2.jpg", 1.0));
        }

        // A renamed photo measured again, here as measured an older way, takes the renamed one's place in the file, which isn't marked gone
        [Test]
        public void ARenamedPhotoMeasuredAgainTakesItsPlace()
        {
            var (folderPath, jpgPath, rawPath) = TwoPhotos("", "RAW");
            MeasureWith("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);
            Tamper(folderPath, "a.cr3", photo => Sharpness50(photo) with { MeasuringVersion = Measuring.Version - 1 });
            RenamePhoto(jpgPath, rawPath, "a", "c");

            RunAgain("", "RAW", folderPath);

            reporter.Of(MessageType.Info).Should().StartWith($"Measurements of the 2 photos in {folderPath}: 1 measured again as measured an older way, 1 from the earlier measurements");
            reporter.Of(MessageType.Info).Should().NotContain(message => message.StartsWith("Photos gone"));
            MeasuredIn(folderPath).Select(photo => (photo.File, photo.Gone, photo.Measures.Sharpness!.Steepness)).Should().Equal(("b.cr3", null, 0.3333), ("c.cr3", null, 0.3333));
        }

        // A hash file that can't be read, here of a newer format, gives no hash, and the photo is measured all the same
        [Test]
        public void APhotoWhoseHashFileCantBeReadIsMeasured()
        {
            var (folderPath, _, rawPath) = TwoPhotos("", "RAW");
            File.WriteAllText(Path.Combine(rawPath, ".a.cr3.md5"), "FDR hash 9\nof another shape\n");

            MeasureWith("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Info).Should().StartWith($"Measurements of the 2 photos in {folderPath}: 2 measured");
            MeasuredIn(folderPath).Select(photo => photo.Hash).Should().Equal(new string?[] { null, null });
        }

        // A RAW of the size and date of a gone photo, whose shooting time can't be read, is no renamed photo
        [Test]
        public void ARawWhoseShootingTimeCantBeReadIsntTakenForARenamedPhoto()
        {
            var (folderPath, jpgPath, rawPath) = TwoPhotos("", "RAW");
            MeasureWith("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);
            File.Delete(Path.Combine(jpgPath, "a.jpg"));
            File.Delete(Path.Combine(rawPath, "a.cr3"));
            Write(jpgPath, "c.jpg");
            var broken = new FileInfo(Path.Combine(rawPath, "c.cr3"));
            File.WriteAllText(broken.FullName, "This is no RAW at all.");
            broken.Refresh();
            Tamper(folderPath, "a.cr3", photo => photo with { Size = broken.Length, LastChange = broken.LastWriteTimeUtc });

            RunAgain("", "RAW", folderPath);

            reporter.Of(MessageType.Warning).Should().Equal($"Photos that can't be measured: 1 in {folderPath}");
            reporter.Of(MessageType.Info).Should().Contain($"Photos gone since they were measured: 1 in {folderPath}");
        }

        // Another content's hash isn't the photo's, though its size, date and shooting time are the same
        [Test]
        public void AnotherHashIsAnotherPhoto()
        {
            var (folderPath, jpgPath, rawPath) = TwoPhotos("", "RAW");
            WriteHashFile(rawPath, "a.cr3", "AAAA");
            MeasureWith("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);
            RenamePhoto(jpgPath, rawPath, "a", "c");
            WriteHashFile(rawPath, "c.cr3", "CCCC");

            RunAgain("", "RAW", folderPath);

            reporter.Of(MessageType.Info).Should().Contain(new[] { $"Measurements of the 2 photos in {folderPath}: 1 measured, 1 from the earlier measurements", $"Photos gone since they were measured: 1 in {folderPath}" });
        }

        // Without a hash file, a renamed photo is found by its size, date and shooting time to the hundredth. In each of the four
        // ways the folders can be set.
        [TestCase("", "RAW")]
        [TestCase("", "")]
        [TestCase("JPG", "RAW")]
        [TestCase("JPG", "")]
        public void ARenamedPhotoWithoutAHashFileIsFoundBySizeDateAndShootingTime(string jpgFolder, string rawFolder)
        {
            var (folderPath, jpgPath, rawPath) = TwoPhotos(jpgFolder, rawFolder);
            MeasureWith(jpgFolder, rawFolder).MeasureFolder(new DirectoryInfo(folderPath), false, token);
            Tamper(folderPath, "a.cr3", Sharpness50);
            RenamePhoto(jpgPath, rawPath, "a", "c");

            RunAgain(jpgFolder, rawFolder, folderPath);

            reporter.Of(MessageType.Info).Should().StartWith($"Measurements of the 2 photos in {folderPath}: 1 from the earlier measurements, 1 found renamed");
            reporter.Of(MessageType.Verbose).Should().Contain($"Measures of {Path.Combine(jpgPath, "c.jpg")}, found renamed from a.cr3: {EyeMeasures.Replace("333", "500")}");
            MeasuredIn(folderPath).Select(photo => photo.File).Should().Equal("b.cr3", "c.cr3");
        }

        // Of the same size and date, but shot at another hundredth, it's another photo; the one gone is marked so
        [Test]
        public void AnotherShootingTimeIsAnotherPhoto()
        {
            var (folderPath, jpgPath, rawPath) = TwoPhotos("", "RAW");
            MeasureWith("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);
            var date = File.GetLastWriteTimeUtc(Path.Combine(rawPath, "a.cr3"));
            File.Delete(Path.Combine(rawPath, "a.cr3"));
            File.Delete(Path.Combine(jpgPath, "a.jpg"));
            WritePhoto(jpgPath, rawPath, "c", "58");
            File.SetLastWriteTimeUtc(Path.Combine(rawPath, "c.cr3"), date);

            RunAgain("", "RAW", folderPath);

            reporter.Of(MessageType.Info).Should().Contain(new[] { $"Measurements of the 2 photos in {folderPath}: 1 measured, 1 from the earlier measurements", $"Photos gone since they were measured: 1 in {folderPath}" });
            MeasuredIn(folderPath).Select(photo => (photo.File, photo.Gone != null)).Should().Equal(("a.cr3", true), ("b.cr3", false), ("c.cr3", false));
        }

        // A photo whose JPG or RAW is deleted, e.g. while culling, keeps its measurements, marked with when it was found gone,
        // once; back again, it takes them from the file. In each of the four ways the folders can be set.
        [TestCase("", "RAW", true)]
        [TestCase("", "", true)]
        [TestCase("JPG", "RAW", true)]
        [TestCase("JPG", "", true)]
        [TestCase("", "RAW", false)]
        public void AGonePhotoKeepsItsMeasurementsMarked(string jpgFolder, string rawFolder, bool jpgDeleted)
        {
            var (folderPath, jpgPath, rawPath) = TwoPhotos(jpgFolder, rawFolder);
            MeasureWith(jpgFolder, rawFolder).MeasureFolder(new DirectoryInfo(folderPath), false, token);
            var deleted = jpgDeleted ? Path.Combine(jpgPath, "a.jpg") : Path.Combine(rawPath, "a.cr3");
            var bytes = File.ReadAllBytes(deleted);
            var date = File.GetLastWriteTimeUtc(deleted);
            File.Delete(deleted);

            RunAgain(jpgFolder, rawFolder, folderPath);

            reporter.Of(MessageType.Info).Should().Contain(new[] { $"Measurements of the 1 photo in {folderPath}: 1 from the earlier measurements", $"Photos gone since they were measured: 1 in {folderPath}" });
            var gone = MeasuredIn(folderPath)[0].Gone;
            gone.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
            var path = MeasurementsFile.PathIn(new DirectoryInfo(folderPath));
            var written = File.GetLastWriteTimeUtc(path);

            RunAgain(jpgFolder, rawFolder, folderPath);

            reporter.Of(MessageType.Info).Should().NotContain(message => message.StartsWith("Photos gone"));
            MeasuredIn(folderPath)[0].Gone.Should().Be(gone);
            File.GetLastWriteTimeUtc(path).Should().Be(written);

            File.WriteAllBytes(deleted, bytes);
            File.SetLastWriteTimeUtc(deleted, date);
            RunAgain(jpgFolder, rawFolder, folderPath);

            reporter.Of(MessageType.Info).Should().StartWith($"Measurements of the 2 photos in {folderPath}: 2 from the earlier measurements");
            MeasuredIn(folderPath).Select(photo => photo.Gone).Should().Equal(new DateTime?[] { null, null });
        }

        // A photo that can't be measured again keeps its earlier measurements, without a gone mark
        [Test]
        public void APhotoThatCantBeMeasuredAgainKeepsItsMeasurements()
        {
            var (folderPath, _, rawPath) = TwoPhotos("", "RAW");
            MeasureWith("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);
            var before = MeasuredIn(folderPath)[0];
            File.WriteAllText(Path.Combine(rawPath, "a.cr3"), "This is no RAW at all.");

            RunAgain("", "RAW", folderPath);

            reporter.Of(MessageType.Warning).Should().Equal($"Photos that can't be measured: 1 in {folderPath}");
            reporter.Of(MessageType.Info).Should().NotContain(message => message.StartsWith("Photos gone"));
            MeasuredIn(folderPath)[0].Should().BeEquivalentTo(before);
        }

        private static void WriteGzipped(string path, string text)
        {
            using var stream = new GZipStream(File.Create(path), CompressionLevel.Optimal);
            stream.Write(Encoding.UTF8.GetBytes(text));
        }

        // Measurements of a newer format are left as they are, and the folder isn't measured
        [Test]
        public void MeasurementsOfANewerFormatAreLeftAlone()
        {
            var (folderPath, _, _) = TwoPhotos("", "RAW");
            var path = MeasurementsFile.PathIn(new DirectoryInfo(folderPath));
            WriteGzipped(path, $"{{\"format\":{MeasurementsFile.CurrentFormat + 1},\"photos\":\"of another shape\"}}");
            var bytes = File.ReadAllBytes(path);

            MeasureWith("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Warning).Should().Equal($"The measurements in {folderPath} are left as they are and its photos aren't measured, as they're of format {MeasurementsFile.CurrentFormat + 1}, which only a newer version can read.");
            reporter.Of(MessageType.Info).Should().BeEmpty();
            File.ReadAllBytes(path).Should().Equal(bytes);
        }

        // Nor gets a list, counted with the lists not written, the warning saying why, so the counts add up to the folders
        [Test]
        public void AFolderWhoseMeasurementsAreLeftAloneGetsNoList()
        {
            var rootPath = NewFolder("2025");
            var first = Path.Combine(rootPath, "250607");
            var second = Path.Combine(rootPath, "250608");
            WritePhoto(first, Path.Combine(first, "RAW"), "a");
            WritePhoto(second, Path.Combine(second, "RAW"), "a");
            WriteGzipped(MeasurementsFile.PathIn(new DirectoryInfo(first)), $"{{\"format\":{MeasurementsFile.CurrentFormat + 1}}}");

            MeasureWithList("", "RAW").MeasureFolder(new DirectoryInfo(rootPath), false, token);

            File.Exists(Path.Combine(first, "measurements.xlsx")).Should().BeFalse();
            reporter.Of(MessageType.Error).Should().BeEmpty();
            reporter.Of(MessageType.Status).Should().EndWith("Excel lists: 1 written, 1 not written");
        }

        // Measurements that can't be read are kept under another name, and the photos measured afresh
        [TestCase(null)]
        [TestCase("not JSON")]
        [TestCase("[1, 2]")]
        [TestCase("{\"format\":1}")]
        [TestCase("{\"format\":0,\"photos\":[]}")]
        [TestCase("{\"format\":1,\"photos\":[{\"file\":\"a.cr3\"}]}")]
        [TestCase("{\"format\":1,\"photos\":[{\"file\":\"a.cr3\",\"lastChange\":\"yesterday\"}]}")]
        public void MeasurementsThatCantBeReadAreSetAside(string? json)
        {
            var (folderPath, _, _) = TwoPhotos("", "RAW");
            var path = MeasurementsFile.PathIn(new DirectoryInfo(folderPath));
            if (json == null) File.WriteAllText(path, "not gzipped");
            else WriteGzipped(path, json);
            var bytes = File.ReadAllBytes(path);

            MeasureWith("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);

            var aside = Directory.GetFiles(folderPath, ".measurements-unreadable-*.json.gz").Should().ContainSingle().Subject;
            reporter.Of(MessageType.Warning).Should().ContainSingle().Which.Should().StartWith($"The measurements in {folderPath} can't be read, so its photos are measured afresh; the file is kept as {Path.GetFileName(aside)}. ");
            File.ReadAllBytes(aside).Should().Equal(bytes);
            reporter.Of(MessageType.Info).Should().StartWith($"Measurements of the 2 photos in {folderPath}: 2 measured");
            MeasuredIn(folderPath).Should().HaveCount(2);
        }

        // Cancelled while finding the poses, it says so, and the photos' measurements are kept, the list as it was
        [Test]
        public void CancelledWhileFindingThePosesItSaysSo()
        {
            var (folderPath, _, _) = TwoPhotos("", "RAW");
            File.WriteAllText(Path.Combine(folderPath, "measurements.xlsx"), "the earlier list");
            using var tokenSource = new CancellationTokenSource();
            reporter.CancelAt(tokenSource, "AF places of the 2 photos", 1, MessageType.Info);

            FluentActions.Invoking(() => MeasureWithList("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, tokenSource.Token))
                .Should().Throw<OperationCanceledException>().WithMessage($"Measuring cancelled while finding the poses in {folderPath}; its measurements are kept.");

            MeasuredIn(folderPath).Should().HaveCount(2);
            File.ReadAllText(Path.Combine(folderPath, "measurements.xlsx")).Should().Be("the earlier list");
            reporter.Of(MessageType.Info).Should().NotContain(message => message.StartsWith("Poses of") || message.StartsWith("Levels of"));
        }

        // Cancelled while measuring, the photos measured so far are kept
        [Test]
        public void CancelledWhileMeasuringTheMeasuredPhotosAreKept()
        {
            var (folderPath, jpgPath, rawPath) = TwoPhotos("", "RAW");
            WritePhoto(jpgPath, rawPath, "c", "58");
            using var tokenSource = new CancellationTokenSource();
            reporter.CancelAtProgress(tokenSource, 1);
            var memory = Common.MemoryForFilesAtATime;
            Common.MemoryForFilesAtATime = 1;
            try
            {
                FluentActions.Invoking(() => MeasureWith("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, tokenSource.Token))
                    .Should().Throw<OperationCanceledException>().WithMessage($"Measuring cancelled after 1 of 3 photos in {folderPath}; the measurements so far are kept.");
            }
            finally
            {
                Common.MemoryForFilesAtATime = memory;
            }

            MeasuredIn(folderPath).Should().ContainSingle();
            reporter.Of(MessageType.Info).Should().BeEmpty();
        }

        // Cancelled while measuring again those measured an older way, the photos not measured yet keep their earlier measurements, not marked gone
        [Test]
        public void CancelledWhileMeasuringAgainThePhotosNotMeasuredYetKeepTheirMeasurements()
        {
            var (folderPath, jpgPath, rawPath) = TwoPhotos("", "RAW");
            WritePhoto(jpgPath, rawPath, "c", "58");
            MeasureWith("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);
            foreach (var photo in MeasuredIn(folderPath)) Tamper(folderPath, photo.File, measured => measured with { MeasuringVersion = Measuring.Version - 1 });
            var before = MeasuredIn(folderPath);
            using var tokenSource = new CancellationTokenSource();
            reporter = new RecordingReporter();
            reporter.CancelAtProgress(tokenSource, 1);
            var memory = Common.MemoryForFilesAtATime;
            Common.MemoryForFilesAtATime = 1;
            try
            {
                FluentActions.Invoking(() => MeasureWith("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, tokenSource.Token))
                    .Should().Throw<OperationCanceledException>();
            }
            finally
            {
                Common.MemoryForFilesAtATime = memory;
            }

            var after = MeasuredIn(folderPath);
            after.Select(photo => (photo.File, photo.Gone)).Should().Equal(("a.cr3", null), ("b.cr3", null), ("c.cr3", null));
            after.Select(photo => photo.Measured).Except(before.Select(photo => photo.Measured)).Should().ContainSingle();
        }

        // What each photo's measures are, in the details
        [TestCase("Eye", 0.312, "sharpness 312 in the 128-pixel square at the eye, centred at 456, 164; brightness 200 of 255 there")]
        [TestCase("Face", 0.312, "sharpness 312 at the sharpest spot of the face, centred at 456, 164; brightness 200 of 255 there")]
        [TestCase("Body", null, "too few clear edges for a sharpness value at the sharpest spot of the body, centred at 456, 164; brightness 200 of 255 there")]
        [TestCase("Nothing", 0.4, "sharpness 400 at the AF area's centre, centred at 456, 164; brightness 200 of 255 there")]
        public void EachPhotosMeasuresAreDescribed(string tracked, double? steepness, string expected)
        {
            var box = new AutofocusBox(456, 164, 100, 100);
            var part = Enum.Parse<TrackedPart>(tracked);
            var place = new AutofocusPlace(800, 400, box, null, FocusMode.Continuous, part, DetectedSubject.Animal, part == TrackedPart.Nothing ? null : box);
            var measures = new PhotoMeasures(800, 400, null, new Exposure(null, null, null, null), place, null, false, new SharpnessMeasure(456, 164, steepness, 100),
                new LightMeasure(200.4, 220, 0, 0), 100, [[], [], []], [[], [], []]);

            Measure.Described(measures).Should().Be(expected);
        }

        [TestCase(1 / 250.0, 4.0, 400, 600.0, "1/250 s, f/4, ISO 400, 600 mm")]
        [TestCase(0.5, 5.6, 12800, 70.5, "1/2 s, f/5.6, ISO 12800, 70.5 mm")]
        [TestCase(2.0, null, null, null, "2 s")]
        [TestCase(1.3, null, 100, null, "1.3 s, ISO 100")]
        [TestCase(null, null, null, null, "nothing to tell")]
        public void TheExposureIsDescribed(double? time, double? fNumber, int? iso, double? focalLength, string expected)
        {
            var measures = new PhotoMeasures(800, 400, null, new Exposure(time, fNumber, iso, focalLength), null, "it has no RAW", false, null, null, null, [[], [], []], [[], [], []]);

            Measure.Described(measures).Should().Be(expected);
        }

        // FastStone's marks in a test's own database, never the real one: FastStone closed, no network drive, a fixed time
        private string FastStoneFolder => Path.Combine(tempFolderPath, "FastStone");

        private string FastStoneDatabasePath => Path.Combine(FastStoneFolder, FastStoneMarkSettings.DatabaseFileName);

        private static readonly DateTime FastStoneNow = new(2026, 12, 21, 2, 8, 20);

        private Measure MeasureWithMarks(string jpgFolder, string rawFolder, RateSettings? settings = null, Func<bool>? fastStoneRuns = null)
        {
            settings ??= new RateSettings();
            settings.FastStoneMarks.Write = true;
            settings.FastStoneMarks.DatabaseFolder ??= FastStoneFolder;
            if (settings.FastStoneMarks.DatabaseFolder == "") settings.FastStoneMarks.DatabaseFolder = FastStoneFolder;
            settings.FastStoneMarks.DatabasePathOn(TestPlatform).Should().StartWith(tempFolderPath);
            if (settings.FastStoneMarks.DatabaseFolder == FastStoneFolder && !File.Exists(FastStoneDatabasePath)) TestFastStone.Create(FastStoneFolder);
            return new Measure(reporter, TestPlatform, new JpgAndRawFolders(jpgFolder, rawFolder), settings) { FastStoneRuns = fastStoneRuns ?? (() => false), MappedDrives = () => [], Now = () => FastStoneNow };
        }

        // FastStone's own place, the test's here (see TempFolderTestBase), at the start's check and for the marks
        [Test]
        public void AnEmptyDatabaseFolderIsFastStonesOwnPlace()
        {
            var folderPath = NewFolder("250607");
            WriteSharpPhoto(folderPath, Path.Combine(folderPath, "RAW"), "a");
            var ownPlace = Path.Combine(TestPlatform.LocalApplicationDataFolderPath, "FastStone", "FSIV");
            var databasePath = TestFastStone.Create(ownPlace);
            var settings = new RateSettings();
            settings.FastStoneMarks.Write = true;
            settings.FastStoneMarks.DatabaseFolder = "";
            settings.FastStoneMarks.DatabasePathOn(TestPlatform).Should().Be(databasePath).And.StartWith(tempFolderPath);

            new Measure(reporter, TestPlatform, new JpgAndRawFolders("", "RAW"), settings) { FastStoneRuns = () => false, MappedDrives = () => [], Now = () => FastStoneNow }
                .MeasureFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Error).Should().BeEmpty();
            TestFastStone.RowsOf(databasePath, TestFastStone.NameOf(folderPath)).Should().Equal(("A.JPG", 0L, 2L));
        }

        private static FastStone.Note? MarkNoteIn(string folderPath, string raw) => MeasurementsFile.NoteOf<FastStone.Note>(MeasuredIn(folderPath).Single(photo => photo.File == raw), FastStone.NoteName);

        private static FastStone.Note JpgNote(int mark, FastStone.Marks before) => new(new FastStone.FileNote(mark, before), null);

        // A photo's JPG whose photo has a level gets its mark in FastStone, the folder added to FastStone's list as FastStone keeps
        // it, with the last access now, a photo without a level none; the start tells the marks are set, each folder how many,
        // each file's in the details, and the measurements note it. In each of the four ways the folders can be set.
        [TestCase("", "RAW")]
        [TestCase("", "")]
        [TestCase("JPG", "RAW")]
        [TestCase("JPG", "")]
        public void EachPhotosJpgGetsItsLevelsMarkInFastStone(string jpgFolder, string rawFolder)
        {
            var folderPath = NewFolder("250607");
            var jpgPath = Path.Combine(folderPath, jpgFolder);
            var rawPath = Path.Combine(folderPath, rawFolder);
            WriteSharpPhoto(jpgPath, rawPath, "a");
            WritePhoto(jpgPath, rawPath, "b");
            WriteSharpPhoto(jpgPath, rawPath, "c");

            MeasureWithMarks(jpgFolder, rawFolder).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            TestFastStone.FolderNames(FastStoneDatabasePath).Should().Equal(TestFastStone.NameOf(jpgPath));
            TestFastStone.RowsOf(FastStoneDatabasePath, TestFastStone.NameOf(jpgPath)).Should().Equal(("A.JPG", 0L, 2L), ("C.JPG", 0L, 2L));
            TestFastStone.Scalar(FastStoneDatabasePath, "SELECT lastAccess FROM FolderList").Should().Be((long)FastStoneDatabase.PackedTimeOf(FastStoneNow));
            reporter.Of(MessageType.Status).Should().Contain("Outputs: FastStone's marks on the JPGs");
            reporter.Of(MessageType.Info).Should().EndWith($"FastStone's marks in {folderPath}: 2 set (the folder added to FastStone's list)");
            reporter.Of(MessageType.Verbose).Should().Contain($"FastStone's mark of {Path.Combine(jpgPath, "a.jpg")}: 2 stars (Sharp), was unmarked")
                .And.NotContain(message => message.StartsWith("FastStone's mark of", StringComparison.Ordinal) && message.Contains("b.jpg", StringComparison.Ordinal));
            MarkNoteIn(folderPath, "a.cr3").Should().Be(JpgNote(2, FastStone.Marks.None));
            MarkNoteIn(folderPath, "b.cr3").Should().BeNull();
            reporter.Of(MessageType.Error).Should().BeEmpty();
        }

        // The RAW's modified JPGs too, with or without its own beside them, each with its own note: one rated by hand is kept for itself
        // alone, and replaced with the replacing on. The next run knows all of Measure's marks again, and leaves the measurements' file as
        // it is. In each of the four ways the folders can be set.
        [TestCase("", "RAW")]
        [TestCase("", "")]
        [TestCase("JPG", "RAW")]
        [TestCase("JPG", "")]
        public void EachJpgOfARawGetsItsLevelsMark(string jpgFolder, string rawFolder)
        {
            var folderPath = NewFolder("250607");
            var jpgPath = Path.Combine(folderPath, jpgFolder);
            var rawPath = Path.Combine(folderPath, rawFolder);
            WriteSharpPhoto(jpgPath, rawPath, "a");
            WriteSharpPhoto(jpgPath, rawPath, "b");
            Write(jpgPath, "ac.jpg", "aM.JPG", "am2.jpg");
            File.Move(Path.Combine(jpgPath, "b.jpg"), Path.Combine(jpgPath, "b crop.jpg"));
            var database = TestFastStone.Create(FastStoneFolder);
            TestFastStone.AddFile(database, TestFastStone.AddFolder(database, TestFastStone.NameOf(jpgPath)), "AC.JPG", 0, 4);

            MeasureWithMarks(jpgFolder, rawFolder).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            MarksIn(jpgPath).Should().BeEquivalentTo("A.JPG 2", "AC.JPG 4", "AM.JPG 2", "AM2.JPG 2", "B CROP.JPG 2");
            reporter.Of(MessageType.Info).Should().EndWith($"FastStone's marks in {folderPath}: 4 set, 1 kept as set by hand");
            reporter.Of(MessageType.Verbose).Should().Contain(new[] { $"FastStone's mark of {Path.Combine(jpgPath, "aM.JPG")}: 2 stars (Sharp), was unmarked",
                $"FastStone's mark of {Path.Combine(jpgPath, "b crop.jpg")}: 2 stars (Sharp), was unmarked", $"FastStone's mark of {Path.Combine(jpgPath, "ac.jpg")}: 4 stars kept, as set by hand, rather than 2 stars (Sharp)" });

            var measurementsPath = MeasurementsFile.PathIn(new DirectoryInfo(folderPath));
            var written = File.GetLastWriteTimeUtc(measurementsPath);
            reporter = new RecordingReporter();
            MeasureWithMarks(jpgFolder, rawFolder).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Info).Should().EndWith($"FastStone's marks in {folderPath}: 4 unchanged, 1 kept as set by hand");
            File.GetLastWriteTimeUtc(measurementsPath).Should().Be(written);

            MeasureWithMarks(jpgFolder, rawFolder, new RateSettings { FastStoneMarks = { ReplaceMarks = true } }).MeasureFolder(new DirectoryInfo(folderPath), false, token);
            MarksIn(jpgPath).Should().BeEquivalentTo("A.JPG 2", "AC.JPG 2", "AM.JPG 2", "AM2.JPG 2", "B CROP.JPG 2");

            MeasureWithMarks(jpgFolder, rawFolder, new RateSettings { FastStoneMarks = { Files = MarkedFiles.Raws } }).MeasureFolder(new DirectoryInfo(folderPath), false, token);
            MarksIn(jpgPath).Where(marks => marks.Contains(".JPG")).Should().BeEquivalentTo("A.JPG 0", "AC.JPG 4", "AM.JPG 0", "AM2.JPG 0", "B CROP.JPG 0");
        }

        // "A.JPG 2", "A.JPG T" for the tag, "A.JPG 0" unmarked
        private string[] MarksIn(string path) => TestFastStone.RowsOf(FastStoneDatabasePath, TestFastStone.NameOf(path)).Select(row => $"{row.Name} {(row.Tag == 1 ? "T" : "")}{(row.Tag == 1 && row.Rating == 0 ? "" : row.Rating)}").ToArray();

        // Work was put into it, and Cleanup would delete its RAW too once it's gone; a mark Measure set there before is put back. Its
        // own JPG gets the mark, and one set by hand on the modified one stays, also with the replacing on.
        [Test]
        public void AModifiedJpgIsNeverMarkedAsTrash()
        {
            var folderPath = NewFolder("250607");
            WriteSharpPhoto(folderPath, Path.Combine(folderPath, "RAW"), "a");
            Write(folderPath, "ac.jpg", "am.jpg");
            var database = TestFastStone.Create(FastStoneFolder);
            TestFastStone.AddFile(database, TestFastStone.AddFolder(database, TestFastStone.NameOf(folderPath)), "AC.JPG", 0, 4);
            MeasureWithMarks("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);
            MarksIn(folderPath).Should().BeEquivalentTo("A.JPG 2", "AC.JPG 4", "AM.JPG 2");

            reporter = new RecordingReporter();
            var settings = TrashBelow390();
            settings.FastStoneMarks.ReplaceMarks = true;
            MeasureWithMarks("", "RAW", settings).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            MarksIn(folderPath).Should().BeEquivalentTo("A.JPG T", "AC.JPG 4", "AM.JPG 0");
            reporter.Of(MessageType.Info).Should().EndWith($"FastStone's marks in {folderPath}: 1 set, 1 put back");
            reporter.Of(MessageType.Verbose).Should().Contain(new[] { $"FastStone's mark of {Path.Combine(folderPath, "am.jpg")}: put back as it was before, unmarked",
                $"No FastStone mark on {Path.Combine(folderPath, "ac.jpg")}: a modified JPG never gets the one for Trash" });
        }

        // One photo's level says nothing about the whole; its first photo's own JPG and its crop get their marks
        [Test]
        public void APanoramaGetsNoMark()
        {
            var folderPath = NewFolder("250607");
            WriteSharpPhoto(folderPath, Path.Combine(folderPath, "RAW"), "250607_010");
            Write(folderPath, "250607_010c.jpg", "250607_010-015p.jpg", "250607_010-015p2.jpg");

            MeasureWithMarks("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);

            MarksIn(folderPath).Should().BeEquivalentTo("250607_010.JPG 2", "250607_010C.JPG 2");
            reporter.Of(MessageType.Verbose).Should().Contain(new[] { $"No FastStone mark on {Path.Combine(folderPath, "250607_010-015p.jpg")}: it's a panorama, and the level is of its first photo alone",
                $"No FastStone mark on {Path.Combine(folderPath, "250607_010-015p2.jpg")}: it's a panorama, and the level is of its first photo alone" });
        }

        // A level without a mark is left alone, so there's nothing to say about the files that wouldn't get it
        [Test]
        public void ALevelWithoutAMarkSaysNothingOfTheModifiedJpgs()
        {
            var folderPath = NewFolder("250607");
            WriteSharpPhoto(folderPath, Path.Combine(folderPath, "RAW"), "250607_010");
            Write(folderPath, "250607_010c.jpg", "250607_010-015p.jpg");
            var settings = TrashBelow390();
            settings.FastStoneMarks.Marks.Trash = null;

            MeasureWithMarks("", "RAW", settings).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Info).Should().EndWith($"FastStone's marks in {folderPath}: none set, as none of its photos has a mark to set");
            reporter.Of(MessageType.Verbose).Should().NotContain(message => message.StartsWith("No FastStone mark", StringComparison.Ordinal));
        }

        // The RAWs, or both, each file with its own note; the files no longer chosen get back what they had, a row Measure added left
        // unmarked, the JPG's here, the RAW its rating set by hand
        [Test]
        public void TheRawsOrBothGetTheMarksAndTheOnesNoLongerChosenArePutBack()
        {
            var folderPath = NewFolder("250607");
            var rawPath = Path.Combine(folderPath, "RAW");
            WriteSharpPhoto(folderPath, rawPath, "a");
            var database = TestFastStone.Create(FastStoneFolder);
            TestFastStone.AddFile(database, TestFastStone.AddFolder(database, TestFastStone.NameOf(rawPath)), "A.CR3", 0, 4);

            MeasureWithMarks("", "RAW", new RateSettings { FastStoneMarks = { Files = MarkedFiles.Raws, ReplaceMarks = true } }).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Status).Should().Contain("Outputs: FastStone's marks on the RAWs, replacing marks already set");
            TestFastStone.FolderNames(FastStoneDatabasePath).Should().Equal(TestFastStone.NameOf(rawPath));
            TestFastStone.RowsOf(FastStoneDatabasePath, TestFastStone.NameOf(rawPath)).Should().Equal(("A.CR3", 0L, 2L));
            reporter.Of(MessageType.Info).Should().EndWith($"FastStone's marks in {folderPath}: 1 replaced");
            reporter.Of(MessageType.Verbose).Should().Contain($"FastStone's mark of {Path.Combine(rawPath, "a.cr3")}: 2 stars (Sharp), replacing 4 stars");
            MarkNoteIn(folderPath, "a.cr3").Should().Be(new FastStone.Note(null, new FastStone.FileNote(2, new FastStone.Marks(false, 4))));

            reporter = new RecordingReporter();
            MeasureWithMarks("", "RAW", new RateSettings { FastStoneMarks = { Files = MarkedFiles.JpgsAndRaws, ReplaceMarks = true } }).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Status).Should().Contain("Outputs: FastStone's marks on the JPGs and the RAWs, replacing marks already set");
            TestFastStone.RowsOf(FastStoneDatabasePath, TestFastStone.NameOf(folderPath)).Should().Equal(("A.JPG", 0L, 2L));
            reporter.Of(MessageType.Info).Should().EndWith($"FastStone's marks in {folderPath}: 1 set, 1 unchanged (the folder added to FastStone's list)");
            reporter.Of(MessageType.Verbose).Should().Contain($"FastStone's mark of {Path.Combine(rawPath, "a.cr3")}: 2 stars (Sharp), unchanged");
            MarkNoteIn(folderPath, "a.cr3").Should().Be(new FastStone.Note(new FastStone.FileNote(2, FastStone.Marks.None), new FastStone.FileNote(2, new FastStone.Marks(false, 4))));

            reporter = new RecordingReporter();
            MeasureWithMarks("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);

            TestFastStone.RowsOf(FastStoneDatabasePath, TestFastStone.NameOf(rawPath)).Should().Equal(("A.CR3", 0L, 4L));
            reporter.Of(MessageType.Info).Should().EndWith($"FastStone's marks in {folderPath}: 1 unchanged, 1 put back");
            reporter.Of(MessageType.Verbose).Should().Contain($"FastStone's mark of {Path.Combine(rawPath, "a.cr3")}: put back as it was before, 4 stars");
            MarkNoteIn(folderPath, "a.cr3").Should().Be(JpgNote(2, FastStone.Marks.None));
        }

        // A mark set by hand is kept, or replaced with the replacing on, what was there noted; put back when Measure's mark no longer
        // applies, here as its level is left alone now
        [Test]
        public void AMarkSetByHandIsKeptOrReplacedAndPutBack()
        {
            var folderPath = NewFolder("250607");
            WriteSharpPhoto(folderPath, Path.Combine(folderPath, "RAW"), "a");
            var database = TestFastStone.Create(FastStoneFolder);
            TestFastStone.AddFile(database, TestFastStone.AddFolder(database, TestFastStone.NameOf(folderPath)), "A.JPG", 0, 3);

            MeasureWithMarks("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);

            TestFastStone.RowsOf(database, TestFastStone.NameOf(folderPath)).Should().Equal(("A.JPG", 0L, 3L));
            reporter.Of(MessageType.Info).Should().EndWith($"FastStone's marks in {folderPath}: 1 kept as set by hand");
            reporter.Of(MessageType.Verbose).Should().Contain($"FastStone's mark of {Path.Combine(folderPath, "a.jpg")}: 3 stars kept, as set by hand, rather than 2 stars (Sharp)");
            MarkNoteIn(folderPath, "a.cr3").Should().BeNull();

            reporter = new RecordingReporter();
            MeasureWithMarks("", "RAW", new RateSettings { FastStoneMarks = { ReplaceMarks = true } }).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            TestFastStone.RowsOf(database, TestFastStone.NameOf(folderPath)).Should().Equal(("A.JPG", 0L, 2L));
            reporter.Of(MessageType.Info).Should().EndWith($"FastStone's marks in {folderPath}: 1 replaced");
            reporter.Of(MessageType.Verbose).Should().Contain($"FastStone's mark of {Path.Combine(folderPath, "a.jpg")}: 2 stars (Sharp), replacing 3 stars");
            MarkNoteIn(folderPath, "a.cr3").Should().Be(JpgNote(2, new FastStone.Marks(false, 3)));

            reporter = new RecordingReporter();
            MeasureWithMarks("", "RAW", new RateSettings { FastStoneMarks = { Marks = { Sharp = null } } }).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            TestFastStone.RowsOf(database, TestFastStone.NameOf(folderPath)).Should().Equal(("A.JPG", 0L, 3L));
            reporter.Of(MessageType.Info).Should().EndWith($"FastStone's marks in {folderPath}: 1 put back");
            reporter.Of(MessageType.Verbose).Should().Contain($"FastStone's mark of {Path.Combine(folderPath, "a.jpg")}: put back as it was before, 3 stars");
            MeasuredIn(folderPath).Should().OnlyContain(photo => photo.Outputs == null);
        }

        // Measure's own marks are brought up to date; its tag left beside a rating set by hand since is taken off, the rating staying,
        // and the mark is the user's from then on
        [Test]
        public void MeasuresOwnMarksAreUpdatedAndItsTagBesideARatingSetByHandTakenOff()
        {
            var folderPath = NewFolder("250607");
            WriteSharpPhoto(folderPath, Path.Combine(folderPath, "RAW"), "a");
            MeasureWithMarks("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);

            reporter = new RecordingReporter();
            MeasureWithMarks("", "RAW", TrashBelow390()).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            TestFastStone.RowsOf(FastStoneDatabasePath, TestFastStone.NameOf(folderPath)).Should().Equal(("A.JPG", 1L, 0L));
            reporter.Of(MessageType.Info).Should().EndWith($"FastStone's marks in {folderPath}: 1 set");
            reporter.Of(MessageType.Verbose).Should().Contain($"FastStone's mark of {Path.Combine(folderPath, "a.jpg")}: tag (Trash), was 2 stars");
            MarkNoteIn(folderPath, "a.cr3").Should().Be(JpgNote(-1, FastStone.Marks.None));

            TestFastStone.Execute(FastStoneDatabasePath, "UPDATE FileList SET ratings = 3");
            reporter = new RecordingReporter();
            MeasureWithMarks("", "RAW", TrashBelow390()).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            TestFastStone.RowsOf(FastStoneDatabasePath, TestFastStone.NameOf(folderPath)).Should().Equal(("A.JPG", 0L, 3L));
            reporter.Of(MessageType.Info).Should().EndWith($"FastStone's marks in {folderPath}: 1 tag taken off");
            reporter.Of(MessageType.Verbose).Should().Contain($"FastStone's mark of {Path.Combine(folderPath, "a.jpg")}: Measure's tag taken off, as rated 3 stars by hand");
            MarkNoteIn(folderPath, "a.cr3").Should().BeNull();

            reporter = new RecordingReporter();
            MeasureWithMarks("", "RAW", TrashBelow390()).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Info).Should().EndWith($"FastStone's marks in {folderPath}: 1 kept as set by hand");
        }

        // The marks follow the folder renamed in FastStone, which keeps its marks, so Measure's own are still its own; a folder renamed
        // elsewhere is one FastStone doesn't know, its marks staying with the old path, so its files are taken as never marked
        [Test]
        public void TheMarksFollowAFolderRenamedInFastStoneNotOneRenamedElsewhere()
        {
            var rootPath = NewFolder("2025");
            var folderPath = Path.Combine(rootPath, "250607");
            WriteSharpPhoto(folderPath, Path.Combine(folderPath, "RAW"), "a");
            MeasureWithMarks("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);
            var renamed = Path.Combine(rootPath, "250607_Pécs");
            Directory.Move(folderPath, renamed);
            TestFastStone.Execute(FastStoneDatabasePath, "UPDATE FolderList SET folderName = $name", ("$name", TestFastStone.NameOf(renamed)));

            reporter = new RecordingReporter();
            MeasureWithMarks("", "RAW", TrashBelow390()).MeasureFolder(new DirectoryInfo(renamed), false, token);

            TestFastStone.RowsOf(FastStoneDatabasePath, TestFastStone.NameOf(renamed)).Should().Equal(("A.JPG", 1L, 0L));
            reporter.Of(MessageType.Info).Should().EndWith($"FastStone's marks in {renamed}: 1 set");

            var elsewhere = Path.Combine(rootPath, "250607_Győr");
            Directory.Move(renamed, elsewhere);
            reporter = new RecordingReporter();
            MeasureWithMarks("", "RAW").MeasureFolder(new DirectoryInfo(elsewhere), false, token);

            TestFastStone.FolderNames(FastStoneDatabasePath).Should().Equal(TestFastStone.NameOf(renamed), TestFastStone.NameOf(elsewhere));
            TestFastStone.RowsOf(FastStoneDatabasePath, TestFastStone.NameOf(elsewhere)).Should().Equal(("A.JPG", 0L, 2L));
            reporter.Of(MessageType.Info).Should().EndWith($"FastStone's marks in {elsewhere}: 1 set (the folder added to FastStone's list)");
            MarkNoteIn(elsewhere, "a.cr3").Should().Be(JpgNote(2, FastStone.Marks.None));
        }

        // Turned on, marks that can't be set stop the run before any measuring, with what to do
        [Test]
        public void FastStoneOpenAtTheStartStopsTheRun()
        {
            var folderPath = NewFolder("250607");
            WriteSharpPhoto(folderPath, Path.Combine(folderPath, "RAW"), "a");

            var measuring = () => MeasureWithMarks("", "RAW", null, () => true).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            measuring.Should().Throw<InvalidOperationException>().WithMessage("FastStone is open: close it and run Measure again, as its marks can only be written while it's closed.");
            MeasurementsFile.Read(new DirectoryInfo(folderPath)).Should().BeNull();
            TestFastStone.FolderNames(FastStoneDatabasePath).Should().BeEmpty();
        }

        [Test]
        public void FastStonesDatabaseLockedAtTheStartStopsTheRun()
        {
            var folderPath = NewFolder("250607");
            WriteSharpPhoto(folderPath, Path.Combine(folderPath, "RAW"), "a");
            var measure = MeasureWithMarks("", "RAW");
            using var fastStone = TestFastStone.Connect(FastStoneDatabasePath);
            TestFastStone.Execute(fastStone, "PRAGMA locking_mode=EXCLUSIVE");
            TestFastStone.Execute(fastStone, "BEGIN EXCLUSIVE");

            var measuring = () => measure.MeasureFolder(new DirectoryInfo(folderPath), false, token);

            measuring.Should().Throw<InvalidOperationException>().WithMessage("FastStone is open: close it and run Measure again, as its marks can only be written while it's closed.");
            MeasurementsFile.Read(new DirectoryInfo(folderPath)).Should().BeNull();
        }

        [Test]
        public void FastStonesMarksOnLinuxStopTheRun()
        {
            var folderPath = NewFolder("250607");
            WriteSharpPhoto(folderPath, Path.Combine(folderPath, "RAW"), "a");
            var settings = new RateSettings { FastStoneMarks = { Write = true, DatabaseFolder = FastStoneFolder } };

            var measuring = () => new Measure(reporter, TestPlatformOn(false), new JpgAndRawFolders("", "RAW"), settings) { FastStoneRuns = () => false }.MeasureFolder(new DirectoryInfo(folderPath), false, token);

            measuring.Should().Throw<InvalidOperationException>().WithMessage("FastStone's marks are for Windows only, as FastStone is: turn them off on this computer (RateSettings.FastStoneMarks.Write).");
            MeasurementsFile.Read(new DirectoryInfo(folderPath)).Should().BeNull();
        }

        // Every file's marks are checked at the start, those of other folders too
        [TestCase("missing", "FastStone's marks can't be set, as there's no FSIV.db in {0}: set the folder where FastStone keeps its database (RateSettings.FastStoneMarks.DatabaseFolder).")]
        [TestCase("version", "FastStone's marks can't be set, as its database is of version 11, which Measure doesn't know, only 10.")]
        [TestCase("values", "FastStone's marks can't be set, as its database has tags and ratings Measure doesn't know (0 and 7), maybe of another version.")]
        public void FastStonesDatabaseMissingOrUnknownAtTheStartStopsTheRun(string what, string message)
        {
            var folderPath = NewFolder("250607");
            WriteSharpPhoto(folderPath, Path.Combine(folderPath, "RAW"), "a");
            var databaseFolder = Path.Combine(tempFolderPath, "Elsewhere");
            if (what != "missing")
            {
                var database = TestFastStone.Create(databaseFolder, what == "version" ? 11 : 10);
                TestFastStone.AddFile(database, TestFastStone.AddFolder(database, @"F:\OTHER\"), "A.JPG", 0, 7);
            }

            var measuring = () => MeasureWithMarks("", "RAW", new RateSettings { FastStoneMarks = { DatabaseFolder = databaseFolder } }).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            measuring.Should().Throw<InvalidOperationException>().WithMessage(string.Format(message, databaseFolder));
            MeasurementsFile.Read(new DirectoryInfo(folderPath)).Should().BeNull();
        }

        // FastStone started while Measure measured: each folder's marks left out with an error of its own, the run going on, nothing
        // noted; its database locked then is the same. Run again once it's closed, the marks are set.
        [TestCase(false)]
        [TestCase(true)]
        public void FastStoneStartedWhileMeasuringLeavesEachFoldersMarksOut(bool byTheLock)
        {
            var rootPath = NewFolder("2025");
            var first = Path.Combine(rootPath, "250607");
            var second = Path.Combine(rootPath, "250608");
            WriteSharpPhoto(first, Path.Combine(first, "RAW"), "a");
            WriteSharpPhoto(second, Path.Combine(second, "RAW"), "a");
            TestFastStone.Create(FastStoneFolder);
            Microsoft.Data.Sqlite.SqliteConnection? fastStone = null;
            int asked = 0;
            bool Runs()
            {
                if (asked++ == 0) return false;
                if (!byTheLock) return true;
                if (fastStone == null)
                {
                    fastStone = TestFastStone.Connect(FastStoneDatabasePath);
                    TestFastStone.Execute(fastStone, "PRAGMA locking_mode=EXCLUSIVE");
                    TestFastStone.Execute(fastStone, "BEGIN EXCLUSIVE");
                }
                return false;
            }

            try
            {
                MeasureWithMarks("", "RAW", null, Runs).MeasureFolder(new DirectoryInfo(rootPath), false, token);
            }
            finally
            {
                fastStone?.Dispose();
            }

            reporter.Of(MessageType.Error).Should().Equal(new[] { first, second }.Select(folder => $"FastStone's marks in {folder} were left out, as FastStone is open: close it and measure the folder again, which takes seconds, as its measurements are kept."));
            reporter.Of(MessageType.Status).Should().NotContain(message => message.StartsWith("FastStone's marks: ", StringComparison.Ordinal));
            TestFastStone.FolderNames(FastStoneDatabasePath).Should().BeEmpty();
            MarkNoteIn(first, "a.cr3").Should().BeNull();

            reporter = new RecordingReporter();
            MeasureWithMarks("", "RAW").MeasureFolder(new DirectoryInfo(rootPath), false, token);

            reporter.Of(MessageType.Error).Should().BeEmpty();
            reporter.Of(MessageType.Status).Should().EndWith("FastStone's marks: 2 set");
        }

        // A database changed meanwhile, its values ones Measure doesn't know in the folder's rows, leaves the folder's marks out
        [Test]
        public void ADatabaseRefusedWhenAFoldersMarksAreSetLeavesThemOut()
        {
            var folderPath = NewFolder("250607");
            WriteSharpPhoto(folderPath, Path.Combine(folderPath, "RAW"), "a");
            var database = TestFastStone.Create(FastStoneFolder);
            var folderID = TestFastStone.AddFolder(database, TestFastStone.NameOf(folderPath));
            int asked = 0;
            bool Runs()
            {
                if (asked++ == 1) TestFastStone.AddFile(database, folderID, "A.JPG", 0, 7);
                return false;
            }

            MeasureWithMarks("", "RAW", null, Runs).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Error).Should().Equal($"FastStone's marks in {folderPath} were left out, as its database has tags and ratings Measure doesn't know (0 and 7), maybe of another version.");
            TestFastStone.RowsOf(database, TestFastStone.NameOf(folderPath)).Should().Equal(("A.JPG", 0L, 7L));
        }

        // Marks set but their notes not kept make the next run take them for set by hand: an error says so
        [Test]
        public void MarksWhoseNotesCantBeKeptAreAnError()
        {
            var folderPath = NewFolder("250607");
            WriteSharpPhoto(folderPath, Path.Combine(folderPath, "RAW"), "a");
            MeasureWithMarks("", "RAW").MeasureFolder(new DirectoryInfo(folderPath), false, token);
            var measurements = Path.Combine(folderPath, MeasurementsFile.FileName);
            File.SetAttributes(measurements, File.GetAttributes(measurements) | FileAttributes.ReadOnly);

            reporter = new RecordingReporter();
            try
            {
                MeasureWithMarks("", "RAW", TrashBelow390()).MeasureFolder(new DirectoryInfo(folderPath), false, token);
            }
            finally
            {
                File.SetAttributes(measurements, File.GetAttributes(measurements) & ~FileAttributes.ReadOnly);
            }

            TestFastStone.RowsOf(FastStoneDatabasePath, TestFastStone.NameOf(folderPath)).Should().Equal(("A.JPG", 1L, 0L));
            reporter.Of(MessageType.Error).Should().ContainSingle().Which.Should().StartWith($"FastStone's marks in {folderPath} are set, but what they replaced can't be kept with its measurements, so the next run takes them for marks set by hand: ");
            reporter.Of(MessageType.Info).Should().EndWith($"FastStone's marks in {folderPath}: 1 set");
            MarkNoteIn(folderPath, "a.cr3").Should().Be(JpgNote(2, FastStone.Marks.None));
        }

        // Each output's notes are kept with the others'
        [Test]
        public void TheMarksNotesAreKeptWithTheSidecars()
        {
            var folderPath = NewFolder("250607");
            WriteSharpPhoto(folderPath, Path.Combine(folderPath, "RAW"), "a");

            MeasureWithMarks("", "RAW", new RateSettings { XmpSidecars = { Write = true } }).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            SidecarNoteIn(folderPath, "a.cr3").Should().Be(new XmpSidecar.Note(2, null, true));
            MarkNoteIn(folderPath, "a.cr3").Should().Be(JpgNote(2, FastStone.Marks.None));
        }

        // A folder of JPGs only, measured as the folder given, has none for marks on the RAWs; its JPGs not chosen are looked at still
        [Test]
        public void AFolderOfJpgsOnlyHasNoRawsForTheMarks()
        {
            var folderPath = NewFolder("Resized");
            Write(folderPath, "a.jpg");

            MeasureWithMarks("", "RAW", new RateSettings { FastStoneMarks = { Files = MarkedFiles.Raws } }).MeasureFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Info).Should().Contain($"No FastStone marks in {folderPath}, as it has no RAWs: they're set on the RAWs only")
                .And.EndWith($"FastStone's marks in {folderPath}: none set, as none of its photos has a mark to set");
            TestFastStone.FolderNames(FastStoneDatabasePath).Should().BeEmpty();
        }
    }
}
