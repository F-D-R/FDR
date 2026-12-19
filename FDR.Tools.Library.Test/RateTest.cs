using System;
using System.IO;
using System.Linq;
using System.Threading;
using AwesomeAssertions;
using NUnit.Framework;
using static FDR.Tools.Library.Test.TestCanonAutofocus;

namespace FDR.Tools.Library.Test
{
    // Which photos Rate finds to rate, and what it says about the others; what it reads of their AF places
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

        // A CR3 is one of the test camera, as Rate reads it; another file holds its name
        private static void Write(string folderPath, params string[] names)
        {
            Directory.CreateDirectory(folderPath);
            foreach (var name in names)
            {
                if (name.EndsWith(".cr3", StringComparison.OrdinalIgnoreCase))
                    File.WriteAllBytes(Path.Combine(folderPath, name), TestCameraCr3);
                else
                    File.WriteAllText(Path.Combine(folderPath, name), name);
            }
        }

        private Rate RateWith(string jpgFolder, string rawFolder) => new(reporter, new JpgAndRawFolders(jpgFolder, rawFolder), new RateSettings());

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
            reporter.Of(MessageType.Info).Should().Equal($"AF places of the 2 photos in {dayPath}: none in 2", $"AF places of the 1 photo in {otherDayPath}: none in 1");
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
            reporter.Of(MessageType.Info).Should().Equal($"AF places of the 2 photos in {folderPath}: none in 2");
            reporter.Of(MessageType.Verbose).Should().Contain($"No AF place for {Path.Combine(folderPath, jpgFolder, "PXL_1.jpg")}: it has no RAW");
        }

        // Each folder says what its photos' AF places are, each photo's in the details: the box of what the camera tracked, else its
        // AF area, else none and why; a RAW that can't be read is warned of. In each of the four ways the folders can be set.
        [TestCase("", "RAW")]
        [TestCase("", "")]
        [TestCase("JPG", "RAW")]
        [TestCase("JPG", "")]
        public void EachFolderTellsItsPhotosAfPlaces(string jpgFolder, string rawFolder)
        {
            var folderPath = NewFolder("250607");
            var jpgPath = Path.Combine(folderPath, jpgFolder);
            var rawPath = Path.Combine(folderPath, rawFolder);
            Write(jpgPath, "broken.jpg", "eye.jpg", "face.jpg", "noarea.jpg", "nothing.jpg", "other.jpg");
            Write(rawPath, "other.cr3");
            File.WriteAllText(Path.Combine(rawPath, "broken.cr3"), "This is no RAW at all.");
            File.WriteAllBytes(Path.Combine(rawPath, "eye.cr3"), Cr3(MakerNote(), TimedMetadata(Animal, Eye, 4956, 3101, 156, 158)));
            File.WriteAllBytes(Path.Combine(rawPath, "face.cr3"), Cr3(MakerNote(), TimedMetadata(5, Face, 4000, 3000, 400, 420)));
            File.WriteAllBytes(Path.Combine(rawPath, "nothing.cr3"), Cr3(MakerNote(), TimedMetadata(0, Nothing, 0, 0, 0, 0)));
            var noPointInFocus = AutofocusInfo(FlexibleZoneThree, 1053, 1, new Point(859, -347, 227, 227, false, false));
            File.WriteAllBytes(Path.Combine(rawPath, "noarea.cr3"), Cr3(MakerNote(Servo, noPointInFocus), TimedMetadata(Animal, Nothing, 0, 0, 0, 0)));

            RateWith(jpgFolder, rawFolder).RateFolder(new DirectoryInfo(folderPath), false, token);

            reporter.Of(MessageType.Info).Should().Equal($"AF places of the 6 photos in {folderPath}: the eye in 1, the face in 1, the AF area in 1, none in 3");
            reporter.Of(MessageType.Warning).Should().Equal($"RAWs whose AF place can't be read: 1 in {folderPath}");
            reporter.Of(MessageType.Verbose).Should().Contain(new[] {
                $"AF place of {Path.Combine(jpgPath, "eye.jpg")}: the eye, 156×158 pixels centred at 4956, 3101 (an animal; Flexible Zone AF 3, continuous AF)",
                $"AF place of {Path.Combine(jpgPath, "face.jpg")}: the face, 400×420 pixels centred at 4000, 3000 (a person; Flexible Zone AF 3, continuous AF)",
                $"AF place of {Path.Combine(jpgPath, "nothing.jpg")}: the AF area, 227×227 pixels centred at 4955, 3079 (nothing tracked; Flexible Zone AF 3, continuous AF)",
                $"No AF place for {Path.Combine(jpgPath, "noarea.jpg")}: the camera recorded no AF area",
                $"No AF place for {Path.Combine(jpgPath, "other.jpg")}: the AF place of its camera isn't read yet (Canon EOS Test)" });
            reporter.Of(MessageType.Verbose).Should().Contain(message => message.StartsWith($"Can't read the AF place of {Path.Combine(rawPath, "broken.cr3")}: The box "));
        }

        // Cancelled while the AF places are read, it says how far it got
        [Test]
        public void CancelledWhileReadingTheAfPlacesItSaysHowFarItGot()
        {
            var folderPath = NewFolder("250607");
            Write(folderPath, "a.jpg", "b.jpg");
            Write(Path.Combine(folderPath, "RAW"), "a.cr3", "b.cr3");
            using var tokenSource = new CancellationTokenSource();
            reporter.CancelAt(tokenSource, "Photos to rate", 1, MessageType.Status);

            FluentActions.Invoking(() => RateWith("", "RAW").RateFolder(new DirectoryInfo(folderPath), false, tokenSource.Token))
                .Should().Throw<OperationCanceledException>().WithMessage($"Rate cancelled after reading the AF places of 0 of 2 photos in {folderPath}.");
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
    }
}
