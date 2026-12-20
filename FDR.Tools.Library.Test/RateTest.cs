using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using AwesomeAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using static FDR.Tools.Library.Test.TestCanonAutofocus;

namespace FDR.Tools.Library.Test
{
    // Which photos Rate finds to rate, and what it says about the others; what it reads of their AF places; how it measures them,
    // keeps the measurements in each folder and takes them from there again
    [TestFixture]
    public class RateTest : TempFolderTestBase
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

        // A CR3 is one of the test camera, a JPG a small picture, as Rate measures them; another file holds its name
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

        // A photo of an R5 Mark II whose eye is on an ideal edge, shot the hundredths given after the test RAWs' date taken
        private static void WritePhoto(string jpgPath, string rawPath, string name, string hundredths = "56")
        {
            Write(jpgPath, name + ".jpg");
            Directory.CreateDirectory(rawPath);
            File.WriteAllBytes(Path.Combine(rawPath, name + ".cr3"), EyeCr3(hundredths));
        }

        private static byte[] EyeCr3(string hundredths) => Cr3(TestPictures.EdgeAtTheEye, MakerNote(), TimedMetadata(Animal, Eye, 4956, 3101, 156, 158), Exposure600(hundredths));

        private Rate RateWith(string jpgFolder, string rawFolder) => new(reporter, new JpgAndRawFolders(jpgFolder, rawFolder), new RateSettings());

        private Rate RateWithList(string jpgFolder, string rawFolder, string name = "ratings.csv") =>
            new(reporter, new JpgAndRawFolders(jpgFolder, rawFolder), new RateSettings { CsvList = { Write = true, Name = name } });

        // The list's text after its byte order mark, which CsvListTest checks
        private static string ListIn(string folderPath, string name = "ratings.csv")
        {
            var content = File.ReadAllBytes(Path.Combine(folderPath, name));
            return Encoding.UTF8.GetString(content, 3, content.Length - 3);
        }

        private Rate.FolderToRate[] FoldersToRate(Rate rate, string folderPath)
        {
            var folder = new DirectoryInfo(folderPath);
            return rate.FoldersToRate(folder, Common.GetFiles(folder, "*.*", true, token).Where(file => !Common.IsHiddenByName(file.Name)).ToList()).ToArray();
        }

        // Paired by the name in any letter case; a crop's or a phone's JPG has no RAW of its name, a RAW not converted yet no JPG.
        // Hidden files, FDR's own and the videos aren't photos. Each folder says what it leaves out, naming the files in the details.
        // In each of the four ways the JPG and the RAW folders can be set, each empty or named.
        [TestCase("", "RAW")]
        [TestCase("", "")]
        [TestCase("JPG", "RAW")]
        [TestCase("JPG", "")]
        public void APhotoIsAJpgWithItsRawOfTheSameName(string jpgFolder, string rawFolder)
        {
            var folderPath = NewFolder("250607");
            Write(Path.Combine(folderPath, jpgFolder), "IMG_0001.jpg", "IMG_0002.JPG", "IMG_0002c.jpg", "phone.jpg", ".IMG_0004.jpg", ".IMG_0001.jpg.md5", "clip.mp4");
            Write(Path.Combine(folderPath, rawFolder), "IMG_0001.cr3", "img_0002.CR3", "IMG_0003.cr3", ".IMG_0004.cr3", ".IMG_0001.cr3.md5");

            RateWith(jpgFolder, rawFolder).RateFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Status).Should().Contain("Photos to rate: 2, in 1 folder");
            reporter.Of(MessageType.Warning).Should().Equal(
                $"JPGs without a RAW of the same name, not rated (e.g. crops, panoramas, a phone's photos): 2 in {folderPath}",
                $"RAWs without their JPG, not rated until they're converted: 1 in {folderPath}");
            reporter.Of(MessageType.Verbose).Should().Contain(new[] {
                $"Not rated, as it has no RAW: {Path.Combine(folderPath, jpgFolder, "IMG_0002c.jpg")}",
                $"Not rated, as it has no RAW: {Path.Combine(folderPath, jpgFolder, "phone.jpg")}",
                $"Not rated, as it has no JPG: {Path.Combine(folderPath, rawFolder, "IMG_0003.cr3")}",
                $"Photos to rate in {folderPath}: 2" });
            var photos = FoldersToRate(RateWith(jpgFolder, rawFolder), folderPath).Single().Photos;
            photos.Select(photo => (photo.Jpg.Name, photo.Raw?.Name)).Should().Equal(("IMG_0001.jpg", "IMG_0001.cr3"), ("IMG_0002.JPG", "img_0002.CR3"));
        }

        // A day's resized copies aren't rated, without a word, nor with a RAW folder named a panorama's frames, which are beside their
        // RAWs outside it so; RAWs alone are warned of, as they'd be rated once converted. The system's own folders aren't gone into.
        // In each of the four ways the folders can be set.
        [TestCase("", "RAW")]
        [TestCase("", "")]
        [TestCase("JPG", "RAW")]
        [TestCase("JPG", "")]
        public void EachFolderOfPhotosBelowIsRatedOnItsOwn(string jpgFolder, string rawFolder)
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

            RateWith(jpgFolder, rawFolder).RateFolder(new DirectoryInfo(yearPath), false, token);

            reporter.Of(MessageType.Status).Should().Contain("Photos to rate: 3, in 2 folders");
            reporter.Of(MessageType.Warning).Should().Equal(
                $"RAWs without their JPG, not rated until they're converted: 1 in {otherDayPath}",
                $"RAWs without their JPG, not rated until they're converted: 1 in {notConvertedPath}");
            FoldersToRate(RateWith(jpgFolder, rawFolder), yearPath).Where(folder => folder.Photos.Count > 0).Select(folder => (folder.Folder.FullName, folder.Photos.Count))
                .Should().Equal((dayPath, 2), (otherDayPath, 1));
            reporter.Of(MessageType.Info).Should().Equal($"Measurements of the 2 photos in {dayPath}: 2 measured", $"AF places of the 2 photos in {dayPath}: none in 2",
                $"Poses of the 2 photos measured in {dayPath}: 1 pose of 2 photos; no movement", $"Levels of the 2 photos in {dayPath}: 2 without a level (2 no AF place)",
                $"Measurements of the 1 photo in {otherDayPath}: 1 measured", $"AF places of the 1 photo in {otherDayPath}: none in 1",
                $"Poses of the 1 photo measured in {otherDayPath}: 1 pose of a single photo; no movement", $"Levels of the 1 photo in {otherDayPath}: 1 without a level (1 no AF place)");
        }

        // E.g. a phone's photos, or resized copies to be rated; also given with a separator at the end. Its subfolders of JPGs only
        // aren't rated. In each of the four ways the folders can be set.
        [TestCase("", "RAW", false)]
        [TestCase("", "RAW", true)]
        [TestCase("", "", false)]
        [TestCase("JPG", "RAW", false)]
        [TestCase("JPG", "", false)]
        public void AFolderOfJpgsOnlyIsRatedWhenItsTheFolderGiven(string jpgFolder, string rawFolder, bool withTrailingSeparator)
        {
            var folderPath = NewFolder("phone");
            Write(Path.Combine(folderPath, jpgFolder), "PXL_1.jpg", "PXL_2.jpg");
            Write(Path.Combine(folderPath, jpgFolder, "HD"), "PXL_1.jpg");

            RateWith(jpgFolder, rawFolder).RateFolder(new DirectoryInfo(withTrailingSeparator ? folderPath + Path.DirectorySeparatorChar : folderPath), false, token);

            reporter.Of(MessageType.Status).Should().Contain("Photos to rate: 2, in 1 folder");
            reporter.Of(MessageType.Warning).Should().BeEmpty();
            FoldersToRate(RateWith(jpgFolder, rawFolder), folderPath).Single().Photos.Should().OnlyContain(photo => photo.Raw == null);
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

            RateWith(jpgFolder, rawFolder).RateFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Info).Should().Equal(
                $"Measurements of the 8 photos in {folderPath}: 7 measured",
                $"AF places of the 8 photos in {folderPath}: the eye in 1, the face in 1, the AF points in focus in 1, the AF area in 1, none in 4",
                $"Photos with too few clear edges at their AF place for a sharpness value: 4 in {folderPath}",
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
            reporter.CancelAt(tokenSource, "Photos to rate", 1, MessageType.Status);

            FluentActions.Invoking(() => RateWith("", "RAW").RateFolder(new DirectoryInfo(folderPath), false, tokenSource.Token))
                .Should().Throw<OperationCanceledException>().WithMessage($"Rate cancelled after measuring 0 of 2 photos in {folderPath}; the measurements so far are kept.");
            File.Exists(MeasurementsFile.PathIn(new DirectoryInfo(folderPath))).Should().BeFalse();
        }

        // A folder of JPGs only below isn't rated; in each of the four ways the folders can be set
        [TestCase("", "RAW", "the folder itself", "RAW")]
        [TestCase("", "", "the folder itself", "the folder itself")]
        [TestCase("JPG", "RAW", "JPG", "RAW")]
        [TestCase("JPG", "", "JPG", "the folder itself")]
        public void NoPhotosToRateIsWarnedOfWithTheFolders(string jpgFolder, string rawFolder, string jpgFolderShown, string rawFolderShown)
        {
            var folderPath = NewFolder("2025");
            Write(Path.Combine(folderPath, "phone", jpgFolder), "PXL_1.jpg");

            RateWith(jpgFolder, rawFolder).RateFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Warning).Should().Equal($"No photos to rate in {folderPath}: a photo to rate is a JPG in the JPG folder ({jpgFolderShown}) with its RAW of the same name in the RAW folder ({rawFolderShown}).");
            reporter.Of(MessageType.Status).Should().NotContain(message => message.StartsWith("Photos to rate"));
        }

        // Its folder of photos is rated as if given, with its JPGs in the JPG folder beside it, found in any letter case, or with
        // the JPG folder empty in the folder above, but not the folder above's other subfolders; also given with a separator at
        // the end. With the next test, the four ways a folder can be given itself.
        [TestCase("", false)]
        [TestCase("", true)]
        [TestCase("JPG", false)]
        public void ARawFolderGivenItselfRatesItsFolderOfPhotos(string jpgFolder, bool withTrailingSeparator)
        {
            var folderPath = NewFolder("250607");
            var rawFolderPath = Path.Combine(folderPath, "raw");
            var jpgFolderOnDisk = jpgFolder.Length == 0 ? "" : "Jpg";
            Write(Path.Combine(folderPath, jpgFolderOnDisk), "a.jpg", "b.jpg", ".a.jpg.md5");
            Write(rawFolderPath, "a.cr3", "b.cr3", "c.cr3");
            Write(Path.Combine(folderPath, "other", jpgFolderOnDisk), "x.jpg");
            Write(Path.Combine(folderPath, "other", "RAW"), "x.cr3");

            RateWith(jpgFolder, "RAW").RateFolder(new DirectoryInfo(withTrailingSeparator ? rawFolderPath + Path.DirectorySeparatorChar : rawFolderPath), false, token);

            reporter.Of(MessageType.Status).Should().Contain("Photos to rate: 2, in 1 folder");
            reporter.Of(MessageType.Warning).Should().Equal($"RAWs without their JPG, not rated until they're converted: 1 in {folderPath}");
        }

        // Its RAWs in the RAW folder beside it, or with the RAW folder empty in the folder above itself
        [TestCase("RAW", "RAW")]
        [TestCase("", "")]
        public void AJpgFolderGivenItselfRatesItsFolderOfPhotos(string rawFolder, string rawFolderOnDisk)
        {
            var folderPath = NewFolder("250607");
            var jpgFolderPath = Path.Combine(folderPath, "Jpg");
            Write(jpgFolderPath, "a.jpg", "b.jpg");
            Write(Path.Combine(folderPath, rawFolderOnDisk), "a.cr3");
            Write(Path.Combine(folderPath, "other", "JPG"), "x.jpg");
            Write(Path.Combine(folderPath, "other", rawFolderOnDisk), "x.cr3");

            RateWith("JPG", rawFolder).RateFolder(new DirectoryInfo(jpgFolderPath), false, token);

            reporter.Of(MessageType.Status).Should().Contain("Photos to rate: 1, in 1 folder");
            reporter.Of(MessageType.Warning).Should().Equal($"JPGs without a RAW of the same name, not rated (e.g. crops, panoramas, a phone's photos): 1 in {folderPath}");
        }

        // As its folder of photos given, which then is a folder of JPGs only, though the RAW folder is there; in the four ways a
        // folder can be given itself: the JPG folder with the RAW folder named or empty, the RAW folder with the JPG folder named
        // or empty
        [TestCase("JPG", "RAW", "JPG")]
        [TestCase("JPG", "", "JPG")]
        [TestCase("JPG", "RAW", "RAW")]
        [TestCase("", "RAW", "RAW")]
        public void AFolderOfJpgsOnlyIsRatedGivenItsJpgOrRawFolder(string jpgFolder, string rawFolder, string given)
        {
            var folderPath = NewFolder("phone");
            Write(Path.Combine(folderPath, jpgFolder), "PXL_1.jpg", "PXL_2.jpg");
            Directory.CreateDirectory(Path.Combine(folderPath, rawFolder));

            RateWith(jpgFolder, rawFolder).RateFolder(new DirectoryInfo(Path.Combine(folderPath, given)), false, token);

            reporter.Of(MessageType.Status).Should().Contain("Photos to rate: 2, in 1 folder");
            reporter.Of(MessageType.Warning).Should().BeEmpty();
        }

        // Given the folder both are, its photos are counted once. A folder is taken for a JPG or RAW folder by its name only, so
        // one named RAW is a folder of photos of its own with the RAW folder empty.
        [TestCase("RAW", "RAW", "Photos to rate: 1, in 1 folder")]
        [TestCase("", "", "Photos to rate: 1, in 1 folder")]
        public void AFolderIsTakenForAJpgOrRawFolderByItsName(string jpgFolder, string rawFolder, string status)
        {
            var folderPath = NewFolder("250607");
            var givenPath = Path.Combine(folderPath, "RAW");
            Write(givenPath, "a.jpg", "a.cr3");
            Write(folderPath, "b.jpg", "b.cr3");

            RateWith(jpgFolder, rawFolder).RateFolder(new DirectoryInfo(givenPath), false, token);

            reporter.Of(MessageType.Status).Should().Contain(status);
            reporter.Of(MessageType.Verbose).Should().Contain($"Photos to rate in {(jpgFolder.Length == 0 ? givenPath : folderPath)}: 1");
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

            var foldersToRate = FoldersToRate(RateWith(jpgFolder, rawFolder), tempFolderPath);

            var expected = photos == 0 ? new (string, int)[0] : new[] { (folderPath, photos) };
            foldersToRate.Where(folder => folder.Photos.Count > 0).Select(folder => (folder.Folder.FullName, folder.Photos.Count)).Should().Equal(expected);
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

        private const string EyeMeasures = "sharpness 375 in the 128-pixel square at the eye, centred at 620, 388; brightness 50 of 255 there; 1/250 s, f/4, ISO 400, 600 mm";

        // Runs Rate with a new reporter, so its messages are the run's own
        private void RunAgain(string jpgFolder, string rawFolder, string folderPath, bool reanalyze = false)
        {
            reporter = new RecordingReporter();
            RateWith(jpgFolder, rawFolder).RateFolder(new DirectoryInfo(folderPath), reanalyze, token);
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

            RateWith(jpgFolder, rawFolder).RateFolder(new DirectoryInfo(folderPath), false, token);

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
            photos[0].Measures.Sharpness.Should().Be(new SharpnessMeasure(620, 388, 0.375, 768));
            photos[0].Measured.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
            if (OperatingSystem.IsWindows()) File.GetAttributes(MeasurementsFile.PathIn(new DirectoryInfo(folderPath))).Should().HaveFlag(FileAttributes.Hidden);
            Directory.GetFiles(folderPath, ".ratings*").Select(Path.GetFileName).Should().Equal(".ratings.json.gz");
        }

        // Gzipped JSON: its format, the version that wrote it, the names in camel case, the enumerations by name, nothing worked out
        // from the rest (the AF place's box, the light value)
        [Test]
        public void TheFileIsGzippedJsonOfItsFormat()
        {
            var (folderPath, _, _) = TwoPhotos("", "RAW");

            RateWith("", "RAW").RateFolder(new DirectoryInfo(folderPath), false, token);

            using var reader = new StreamReader(new GZipStream(File.OpenRead(MeasurementsFile.PathIn(new DirectoryInfo(folderPath))), CompressionMode.Decompress), Encoding.UTF8);
            var json = JObject.Parse(reader.ReadToEnd());
            json.Value<int>("format").Should().Be(1);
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

            Rate.Described(measures).Should().Be(expected);
        }

        // Where the sharpness was measured, as the levels take it: nowhere without an AF place, or without a sharpness measure there
        [Test]
        public void APhotoWithoutASharpnessMeasureIsMeasuredNowhere()
        {
            static PhotoMeasures Measures(AutofocusPlace? place, SharpnessMeasure? sharpness) =>
                new(8192, 5464, null, new Exposure(null, null, null, null), place, null, false, sharpness, null, null, [[]], [[]]);
            var place = new AutofocusPlace(8192, 5464, null, null, FocusMode.Single, TrackedPart.Nothing, DetectedSubject.Nothing, null);
            var area = place with { Area = new AutofocusBox(100, 200, 568, 569) };

            Rate.MeasuredAtOf(Measures(null, null)).Should().BeNull();
            Rate.MeasuredAtOf(Measures(place, null)).Should().BeNull();
            Rate.MeasuredAtOf(Measures(area, new SharpnessMeasure(100, 200, 0.33, 50))).Should().Be("the AF area");
        }

        // A photo of an R5 Mark II whose AF info is in its picture's own pixels, so its picture is the camera's own: the ideal edge at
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
        // face or head and the AF points in focus by their own limits. Run again with other limits, the levels change, though nothing
        // is measured again.
        [Test]
        public void EachFolderTellsItsPhotosLevelsByTheLimits()
        {
            var folderPath = NewFolder("250607");
            WriteSixPlaces(folderPath);

            RateWith("", "RAW").RateFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Info).Should().Contain($"Levels of the 6 photos in {folderPath}: 3 Sharp, 3 without a level (1 the body tracked, 1 the AF area alone, 1 too few clear edges)");
            reporter.Of(MessageType.Verbose).Should().Contain(new[] {
                $"No level for {Path.Combine(folderPath, "alone.jpg")}, pose 1: only the AF area is recorded, with no AF point in focus, which doesn't tell where the camera focused",
                $"No level for {Path.Combine(folderPath, "body.jpg")}, pose 1: the camera tracked the body, which doesn't tell how sharp the eye is",
                $"Level of {Path.Combine(folderPath, "eye.jpg")}: Sharp, pose 1 (sharpness 375 at the eye, Sharp from 330)",
                $"Level of {Path.Combine(folderPath, "face.jpg")}: Sharp, pose 2 (sharpness 375 at the face, Sharp from 330)",
                $"No level for {Path.Combine(folderPath, "flat.jpg")}, pose 1: too few clear edges at the eye for a sharpness value",
                $"Level of {Path.Combine(folderPath, "points.jpg")}: Sharp, pose 1 (sharpness 375 at the AF points in focus, Sharp from 330)" });

            reporter = new RecordingReporter();
            var settings = new RateSettings();
            (settings.SharpnessLimits.TrackedEyeFaceOrHead.TrashBelow, settings.SharpnessLimits.TrackedEyeFaceOrHead.SharpFrom, settings.SharpnessLimits.TrackedEyeFaceOrHead.VerySharpFrom) = (390, 400, 410);
            settings.SharpnessLimits.AutofocusPointsInFocus.VerySharpFrom = 375;
            new Rate(reporter, new JpgAndRawFolders("", "RAW"), settings).RateFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Info).Should().Contain(new[] { $"Measurements of the 6 photos in {folderPath}: 6 from the earlier measurements",
                $"Levels of the 6 photos in {folderPath}: 2 Trash, 1 Sharp (1 of them very sharp), 3 without a level (1 the body tracked, 1 the AF area alone, 1 too few clear edges)" });
            reporter.Of(MessageType.Verbose).Should().Contain(new[] {
                $"Level of {Path.Combine(folderPath, "eye.jpg")}: Trash, pose 1 (sharpness 375 at the eye, Trash below 390)",
                $"Level of {Path.Combine(folderPath, "points.jpg")}: Sharp, very sharp, pose 1 (sharpness 375 at the AF points in focus, very sharp from 375)" });
        }

        // An R5 Mark II's photo of the ideal edge at the eye, as OwnSizeCr3's, with a bright bar across it at the place given, shot
        // the hundredths given after the test RAWs' date taken
        private static byte[] BarCr3(int barAt, string hundredths) =>
            Cr3(TestPictures.GrayJpeg(1024, 683, (x, y) => Math.Abs(x - barAt) < 4 ? (byte)255 : x < 624 ? (byte)50 : (byte)200),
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
            settings.SharpnessLimits.TrackedEyeFaceOrHead.VerySharpFrom = 375;
            settings.SharpnessLimits.AutofocusPointsInFocus.VerySharpFrom = 375;

            new Rate(reporter, new JpgAndRawFolders("", "RAW"), settings).RateFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Info).Should().Contain(new[] { $"Poses of the 4 photos measured in {folderPath}: 2 poses, 1 of them of a single photo, the largest of 3; no movement",
                $"Levels of the 4 photos in {folderPath}: 1 Sharp (1 of them very sharp), 2 Best, 1 without a level (1 the body tracked)" });
            reporter.Of(MessageType.Verbose).Should().Contain(new[] {
                $"No level for {Path.Combine(folderPath, "body.jpg")}, pose 1: the camera tracked the body, which doesn't tell how sharp the eye is",
                $"Level of {Path.Combine(folderPath, "eye.jpg")}: Best, the sharpest of its pose, pose 1 (sharpness 375 at the eye, very sharp from 375)",
                $"Level of {Path.Combine(folderPath, "face.jpg")}: Best, the sharpest of its pose, pose 2 (sharpness 375 at the face, very sharp from 375)",
                $"Level of {Path.Combine(folderPath, "points.jpg")}: Sharp, very sharp, pose 1 (sharpness 375 at the AF points in focus, very sharp from 375)" });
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

            RateWith("", "RAW").RateFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Info).Should().Contain($"Poses of the 4 photos measured in {folderPath}: 2 poses, the largest of 2 photos; no movement");
        }

        // A folder whose photos can't be measured has no poses
        [Test]
        public void AFolderWithNoPhotoMeasuredHasNoPoses()
        {
            var folderPath = NewFolder("250607");
            Write(folderPath, "a.jpg");
            File.WriteAllText(Path.Combine(folderPath, "a.cr3"), "This is no RAW at all.");

            RateWith("", "").RateFolder(new DirectoryInfo(folderPath), false, token);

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
            settings.SharpnessLimits.TrackedEyeFaceOrHead.VerySharpFrom = 375;
            return settings;
        }

        // Shots of other poses within half a second, the shortest movement set to it, are a movement, whose Best are its sharpest of
        // other poses, as many as the setting
        [Test]
        public void EachFolderTellsItsMovementsAndTheirBest()
        {
            var folderPath = NewFolder("250607");
            var settings = WriteAMovement(folderPath);

            new Rate(reporter, new JpgAndRawFolders("", "RAW"), settings).RateFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Info).Should().Contain(new[] { $"Poses of the 5 photos measured in {folderPath}: 5 poses, each of a single photo; 1 movement, of 5 photos",
                $"Levels of the 5 photos in {folderPath}: 3 Sharp (3 of them very sharp), 2 Best" });
            reporter.Of(MessageType.Verbose).Should().Contain(new[] {
                $"Movement 1 in {folderPath}: 5 photos in 0.5 s, from a.jpg to e.jpg",
                $"Level of {Path.Combine(folderPath, "a.jpg")}: Best, one of the 2 sharpest of its movement, each of another pose, pose 1, movement 1 (sharpness 375 at the eye, very sharp from 375)",
                $"Level of {Path.Combine(folderPath, "c.jpg")}: Sharp, very sharp, pose 3, movement 1 (sharpness 375 at the eye, very sharp from 375)" });
        }

        private const string CsvListHeader = "Photo;Measured at;Size in frame;Sharpness;Pose;Movement;Level;Level text;No level reason\r\n";

        // Each folder's list has a row for each photo measured, in the order of their names: where it was measured, its sharpness
        // only with a level, its pose, its level as the number and in words, else why it has none. The start tells the list is
        // written, each folder that it was.
        [Test]
        public void EachFolderGetsTheCsvListOfItsPhotos()
        {
            var folderPath = NewFolder("250607");
            WriteSixPlaces(folderPath);

            RateWithList("", "RAW").RateFolder(new DirectoryInfo(folderPath), false, token);

            ListIn(folderPath).Should().Be(CsvListHeader
                + "alone;the AF area;;;1;;;;the AF area alone\r\n"
                + "body;the body;;;1;;;;the body tracked\r\n"
                + "eye;the eye;;375;1;;2;Sharp;\r\n"
                + "face;the face;;375;2;;2;Sharp;\r\n"
                + "flat;the eye;;;1;;;;too few clear edges\r\n"
                + "points;the AF points in focus;;375;1;;2;Sharp;\r\n");
            reporter.Of(MessageType.Status).Should().Contain("Outputs: the CSV list, ratings.csv in each folder rated");
            reporter.Of(MessageType.Info).Should().EndWith($"CSV list written in {folderPath}: ratings.csv, 6 photos");
            reporter.Of(MessageType.Status).Should().NotContain(message => message.StartsWith("CSV lists", StringComparison.Ordinal));
        }

        // A movement's number, and Best, the level 3
        [Test]
        public void TheCsvListTellsTheMovementsAndTheBest()
        {
            var folderPath = NewFolder("250607");
            var settings = WriteAMovement(folderPath);
            settings.CsvList.Write = true;

            new Rate(reporter, new JpgAndRawFolders("", "RAW"), settings).RateFolder(new DirectoryInfo(folderPath), false, token);

            ListIn(folderPath).Should().Contain("\r\na;the eye;;375;1;1;3;Best;\r\n").And.Contain("\r\nc;the eye;;375;3;1;2;Sharp;\r\n");
        }

        // Off by default, so nothing is written, and the start tells the photos are only measured; nor are lists counted
        [Test]
        public void NoCsvListIsWrittenWhenItsOff()
        {
            var (folderPath, _, _) = TwoPhotos("", "RAW");
            var second = NewFolder("250608");
            WritePhoto(second, Path.Combine(second, "RAW"), "a");

            RateWith("", "RAW").RateFolder(new DirectoryInfo(tempFolderPath), false, token);

            File.Exists(Path.Combine(folderPath, "ratings.csv")).Should().BeFalse();
            File.Exists(Path.Combine(second, "ratings.csv")).Should().BeFalse();
            reporter.Of(MessageType.Status).Should().Contain("Outputs: none turned on in the settings, so the photos are only measured, their levels told")
                .And.NotContain(message => message.StartsWith("CSV", StringComparison.Ordinal));
            reporter.Of(MessageType.Info).Should().NotContain(message => message.Contains("CSV", StringComparison.Ordinal));
        }

        // Written only when it changed, so an unchanged list keeps its date; under the name set; a photo gone has no row
        [Test]
        public void AnUnchangedCsvListKeepsItsDate()
        {
            var (folderPath, jpgPath, rawPath) = TwoPhotos("", "RAW");
            var path = Path.Combine(folderPath, "Értékelés.CSV");
            RateWithList("", "RAW", "Értékelés.CSV").RateFolder(new DirectoryInfo(folderPath), false, token);
            var old = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(path, old);

            reporter = new RecordingReporter();
            RateWithList("", "RAW", "Értékelés.CSV").RateFolder(new DirectoryInfo(folderPath), false, token);

            File.GetLastWriteTimeUtc(path).Should().Be(old);
            reporter.Of(MessageType.Status).Should().Contain("Outputs: the CSV list, Értékelés.CSV in each folder rated");
            reporter.Of(MessageType.Info).Should().EndWith($"CSV list unchanged in {folderPath}: Értékelés.CSV");

            File.Delete(Path.Combine(jpgPath, "b.jpg"));
            File.Delete(Path.Combine(rawPath, "b.cr3"));
            reporter = new RecordingReporter();
            RateWithList("", "RAW", "Értékelés.CSV").RateFolder(new DirectoryInfo(folderPath), false, token);

            File.GetLastWriteTimeUtc(path).Should().NotBe(old);
            ListIn(folderPath, "Értékelés.CSV").Should().Be(CsvListHeader + "a;the eye;;;1;;;;a small preview only\r\n");
            reporter.Of(MessageType.Info).Should().EndWith($"CSV list written in {folderPath}: Értékelés.CSV, 1 photo");
        }

        // Only the photos measured, so a folder whose photos can't be measured has a list of its header alone
        [Test]
        public void APhotoThatCantBeMeasuredHasNoRow()
        {
            var folderPath = NewFolder("250607");
            Write(folderPath, "a.jpg");
            File.WriteAllText(Path.Combine(folderPath, "a.cr3"), "This is no RAW at all.");

            RateWithList("", "").RateFolder(new DirectoryInfo(folderPath), false, token);

            ListIn(folderPath).Should().Be(CsvListHeader);
            reporter.Of(MessageType.Info).Should().EndWith($"CSV list written in {folderPath}: ratings.csv, 0 photos");
        }

        // A list that can't be written, e.g. one open in Excel, is an error, with what to do, as the measurements are kept; the run
        // goes on with the next folder and leaves no temporary file. A run of several folders tells at the end how many lists were
        // written, unchanged and not written.
        [Test]
        public void ACsvListThatCantBeWrittenIsAnError()
        {
            var rootPath = NewFolder("2025");
            var first = Path.Combine(rootPath, "250607");
            var second = Path.Combine(rootPath, "250608");
            WritePhoto(first, Path.Combine(first, "RAW"), "a");
            WritePhoto(second, Path.Combine(second, "RAW"), "a");
            Directory.CreateDirectory(Path.Combine(first, "ratings.csv"));

            RateWithList("", "RAW").RateFolder(new DirectoryInfo(rootPath), false, token);

            reporter.Of(MessageType.Error).Should().ContainSingle().Which.Should().StartWith($"Can't write the CSV list {Path.Combine(first, "ratings.csv")}: ")
                .And.EndWith(". Close it if it's open, e.g. in Excel, and rate the folder again, which takes seconds, as its measurements are kept.");
            MeasuredIn(first).Should().ContainSingle();
            Directory.GetFileSystemEntries(first).Select(Path.GetFileName).Should().BeEquivalentTo("a.jpg", "RAW", "ratings.csv", MeasurementsFile.FileName);
            ListIn(second).Should().StartWith(CsvListHeader + "a;");
            reporter.Of(MessageType.Info).Should().Contain($"CSV list written in {second}: ratings.csv, 1 photo");
            reporter.Of(MessageType.Status).Should().EndWith("CSV lists: 1 written, 1 not written");

            Directory.Delete(Path.Combine(first, "ratings.csv"));
            reporter = new RecordingReporter();
            RateWithList("", "RAW").RateFolder(new DirectoryInfo(rootPath), false, token);

            reporter.Of(MessageType.Error).Should().BeEmpty();
            reporter.Of(MessageType.Status).Should().EndWith("CSV lists: 1 written, 1 unchanged");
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
            RateWith(jpgFolder, rawFolder).RateFolder(new DirectoryInfo(folderPath), false, token);
            Tamper(folderPath, "a.cr3", Sharpness50);
            var path = MeasurementsFile.PathIn(new DirectoryInfo(folderPath));
            var written = File.GetLastWriteTimeUtc(path);

            RunAgain(jpgFolder, rawFolder, folderPath);

            reporter.Of(MessageType.Info).Should().StartWith($"Measurements of the 2 photos in {folderPath}: 2 from the earlier measurements");
            reporter.Of(MessageType.Verbose).Should().Contain($"Measures of {Path.Combine(jpgPath, "a.jpg")}, from the earlier measurements: {EyeMeasures.Replace("375", "500")}");
            File.GetLastWriteTimeUtc(path).Should().Be(written);
            reporter.ReportedProgress.Should().BeEmpty();
        }

        // A RAW whose date or size changed since, e.g. by a recipe saved in DPP, is measured again
        [TestCase(true)]
        [TestCase(false)]
        public void AChangedPhotoIsMeasuredAgain(bool sizeChanged)
        {
            var (folderPath, jpgPath, rawPath) = TwoPhotos("", "RAW");
            RateWith("", "RAW").RateFolder(new DirectoryInfo(folderPath), false, token);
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

        // Re-analyze measures every photo again
        [Test]
        public void ReanalyzeMeasuresEveryPhotoAgain()
        {
            var (folderPath, jpgPath, _) = TwoPhotos("", "RAW");
            RateWith("", "RAW").RateFolder(new DirectoryInfo(folderPath), false, token);
            Tamper(folderPath, "a.cr3", Sharpness50);

            RunAgain("", "RAW", folderPath, true);

            reporter.Of(MessageType.Info).Should().StartWith($"Measurements of the 2 photos in {folderPath}: 2 measured again as asked");
            reporter.Of(MessageType.Verbose).Should().Contain($"Measures of {Path.Combine(jpgPath, "a.jpg")}, measured again as asked: {EyeMeasures}");
            MeasuredIn(folderPath)[0].Measures.Sharpness!.Steepness.Should().Be(0.375);
        }

        // Measured an older way, a photo is measured again, as a pose's shots are compared by their measures
        [Test]
        public void APhotoMeasuredAnOlderWayIsMeasuredAgain()
        {
            var (folderPath, jpgPath, _) = TwoPhotos("", "RAW");
            RateWith("", "RAW").RateFolder(new DirectoryInfo(folderPath), false, token);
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
            RateWith(jpgFolder, rawFolder).RateFolder(new DirectoryInfo(folderPath), false, token);
            MeasuredIn(folderPath)[0].Hash.Should().Be("AAAA");
            Tamper(folderPath, "a.cr3", photo => Sharpness50(photo) with { Measures = Sharpness50(photo).Measures with { Taken = null } });
            RenamePhoto(jpgPath, rawPath, "a", "c");

            RunAgain(jpgFolder, rawFolder, folderPath);

            reporter.Of(MessageType.Info).Should().StartWith($"Measurements of the 2 photos in {folderPath}: 1 from the earlier measurements, 1 found renamed");
            reporter.Of(MessageType.Verbose).Should().Contain($"Measures of {Path.Combine(jpgPath, "c.jpg")}, found renamed from a.cr3: {EyeMeasures.Replace("375", "500")}");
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
            RateWith(jpgFolder, rawFolder).RateFolder(new DirectoryInfo(folderPath), false, token);
            MeasuredIn(folderPath).Single().Measures.Taken.Should().Be(new DateTime(2024, 5, 17, 6, 12, 34, 560));
            Tamper(folderPath, "PXL_1.jpg", photo => photo with { Measures = photo.Measures with { Detail = 1 } });
            File.Move(Path.Combine(jpgPath, "PXL_1.jpg"), Path.Combine(jpgPath, "PXL_2.jpg"));

            RunAgain(jpgFolder, rawFolder, folderPath);

            reporter.Of(MessageType.Info).Should().StartWith($"Measurements of the 1 photo in {folderPath}: 1 found renamed");
            MeasuredIn(folderPath).Select(photo => (photo.File, photo.Measures.Detail)).Should().Equal(("PXL_2.jpg", 1.0));
        }

        // A renamed photo measured again as asked takes the renamed one's place in the file, which isn't marked gone
        [Test]
        public void ARenamedPhotoMeasuredAgainTakesItsPlace()
        {
            var (folderPath, jpgPath, rawPath) = TwoPhotos("", "RAW");
            RateWith("", "RAW").RateFolder(new DirectoryInfo(folderPath), false, token);
            Tamper(folderPath, "a.cr3", Sharpness50);
            RenamePhoto(jpgPath, rawPath, "a", "c");

            RunAgain("", "RAW", folderPath, true);

            reporter.Of(MessageType.Info).Should().StartWith($"Measurements of the 2 photos in {folderPath}: 2 measured again as asked");
            reporter.Of(MessageType.Info).Should().NotContain(message => message.StartsWith("Photos gone"));
            MeasuredIn(folderPath).Select(photo => (photo.File, photo.Gone, photo.Measures.Sharpness!.Steepness)).Should().Equal(("b.cr3", null, 0.375), ("c.cr3", null, 0.375));
        }

        // A hash file that can't be read, here of a newer format, gives no hash, and the photo is measured all the same
        [Test]
        public void APhotoWhoseHashFileCantBeReadIsMeasured()
        {
            var (folderPath, _, rawPath) = TwoPhotos("", "RAW");
            File.WriteAllText(Path.Combine(rawPath, ".a.cr3.md5"), "FDR hash 9\nof another shape\n");

            RateWith("", "RAW").RateFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Info).Should().StartWith($"Measurements of the 2 photos in {folderPath}: 2 measured");
            MeasuredIn(folderPath).Select(photo => photo.Hash).Should().Equal(new string?[] { null, null });
        }

        // A RAW of the size and date of a gone photo, whose shooting time can't be read, is no renamed photo
        [Test]
        public void ARawWhoseShootingTimeCantBeReadIsntTakenForARenamedPhoto()
        {
            var (folderPath, jpgPath, rawPath) = TwoPhotos("", "RAW");
            RateWith("", "RAW").RateFolder(new DirectoryInfo(folderPath), false, token);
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
            RateWith("", "RAW").RateFolder(new DirectoryInfo(folderPath), false, token);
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
            RateWith(jpgFolder, rawFolder).RateFolder(new DirectoryInfo(folderPath), false, token);
            Tamper(folderPath, "a.cr3", Sharpness50);
            RenamePhoto(jpgPath, rawPath, "a", "c");

            RunAgain(jpgFolder, rawFolder, folderPath);

            reporter.Of(MessageType.Info).Should().StartWith($"Measurements of the 2 photos in {folderPath}: 1 from the earlier measurements, 1 found renamed");
            reporter.Of(MessageType.Verbose).Should().Contain($"Measures of {Path.Combine(jpgPath, "c.jpg")}, found renamed from a.cr3: {EyeMeasures.Replace("375", "500")}");
            MeasuredIn(folderPath).Select(photo => photo.File).Should().Equal("b.cr3", "c.cr3");
        }

        // Of the same size and date, but shot at another hundredth, it's another photo; the one gone is marked so
        [Test]
        public void AnotherShootingTimeIsAnotherPhoto()
        {
            var (folderPath, jpgPath, rawPath) = TwoPhotos("", "RAW");
            RateWith("", "RAW").RateFolder(new DirectoryInfo(folderPath), false, token);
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
            RateWith(jpgFolder, rawFolder).RateFolder(new DirectoryInfo(folderPath), false, token);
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
            RateWith("", "RAW").RateFolder(new DirectoryInfo(folderPath), false, token);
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

        // Measurements of a newer format are left as they are, and the folder isn't rated
        [Test]
        public void MeasurementsOfANewerFormatAreLeftAlone()
        {
            var (folderPath, _, _) = TwoPhotos("", "RAW");
            var path = MeasurementsFile.PathIn(new DirectoryInfo(folderPath));
            WriteGzipped(path, "{\"format\":2,\"photos\":\"of another shape\"}");
            var bytes = File.ReadAllBytes(path);

            RateWith("", "RAW").RateFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Warning).Should().Equal($"The measurements in {folderPath} are left as they are and its photos aren't rated, as they're of format 2, which only a newer version can read.");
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
            WriteGzipped(MeasurementsFile.PathIn(new DirectoryInfo(first)), "{\"format\":2}");

            RateWithList("", "RAW").RateFolder(new DirectoryInfo(rootPath), false, token);

            File.Exists(Path.Combine(first, "ratings.csv")).Should().BeFalse();
            reporter.Of(MessageType.Error).Should().BeEmpty();
            reporter.Of(MessageType.Status).Should().EndWith("CSV lists: 1 written, 1 not written");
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

            RateWith("", "RAW").RateFolder(new DirectoryInfo(folderPath), false, token);

            var aside = Directory.GetFiles(folderPath, ".ratings-unreadable-*.json.gz").Should().ContainSingle().Subject;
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
            File.WriteAllText(Path.Combine(folderPath, "ratings.csv"), "the earlier list");
            using var tokenSource = new CancellationTokenSource();
            reporter.CancelAt(tokenSource, "AF places of the 2 photos", 1, MessageType.Info);

            FluentActions.Invoking(() => RateWithList("", "RAW").RateFolder(new DirectoryInfo(folderPath), false, tokenSource.Token))
                .Should().Throw<OperationCanceledException>().WithMessage($"Rate cancelled while finding the poses in {folderPath}; its measurements are kept.");

            MeasuredIn(folderPath).Should().HaveCount(2);
            File.ReadAllText(Path.Combine(folderPath, "ratings.csv")).Should().Be("the earlier list");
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
                FluentActions.Invoking(() => RateWith("", "RAW").RateFolder(new DirectoryInfo(folderPath), false, tokenSource.Token))
                    .Should().Throw<OperationCanceledException>().WithMessage($"Rate cancelled after measuring 1 of 3 photos in {folderPath}; the measurements so far are kept.");
            }
            finally
            {
                Common.MemoryForFilesAtATime = memory;
            }

            MeasuredIn(folderPath).Should().ContainSingle();
            reporter.Of(MessageType.Info).Should().BeEmpty();
        }

        // Cancelled while measuring again as asked, the photos not measured yet keep their earlier measurements, not marked gone
        [Test]
        public void CancelledWhileMeasuringAgainThePhotosNotMeasuredYetKeepTheirMeasurements()
        {
            var (folderPath, jpgPath, rawPath) = TwoPhotos("", "RAW");
            WritePhoto(jpgPath, rawPath, "c", "58");
            RateWith("", "RAW").RateFolder(new DirectoryInfo(folderPath), false, token);
            var before = MeasuredIn(folderPath);
            using var tokenSource = new CancellationTokenSource();
            reporter = new RecordingReporter();
            reporter.CancelAtProgress(tokenSource, 1);
            var memory = Common.MemoryForFilesAtATime;
            Common.MemoryForFilesAtATime = 1;
            try
            {
                FluentActions.Invoking(() => RateWith("", "RAW").RateFolder(new DirectoryInfo(folderPath), true, tokenSource.Token))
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

            Rate.Described(measures).Should().Be(expected);
        }

        [TestCase(1 / 250.0, 4.0, 400, 600.0, "1/250 s, f/4, ISO 400, 600 mm")]
        [TestCase(0.5, 5.6, 12800, 70.5, "1/2 s, f/5.6, ISO 12800, 70.5 mm")]
        [TestCase(2.0, null, null, null, "2 s")]
        [TestCase(1.3, null, 100, null, "1.3 s, ISO 100")]
        [TestCase(null, null, null, null, "nothing to tell")]
        public void TheExposureIsDescribed(double? time, double? fNumber, int? iso, double? focalLength, string expected)
        {
            var measures = new PhotoMeasures(800, 400, null, new Exposure(time, fNumber, iso, focalLength), null, "it has no RAW", false, null, null, null, [[], [], []], [[], [], []]);

            Rate.Described(measures).Should().Be(expected);
        }
    }
}
