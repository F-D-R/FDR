using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    // The photos are text files telling what a photo would: "10:11:12 any words", the time taken and what makes the content its own
    [Platform("Win")]
    public class LibraryUpdateTest : TempFolderTestBase
    {
        private static readonly DateTime Day = new(2024, 5, 17);
        private static readonly DateTime Modified = new(2024, 5, 20, 6, 7, 8, DateTimeKind.Utc);
        private static readonly DateTime Now = new(2026, 12, 27, 10, 20, 30, DateTimeKind.Utc);

        private readonly ConcurrentQueue<string> read = new();
        private AppConfig configurations = null!;
        private Action<string>? beforeRead;
        private DateTime now;

        public override void SetUp()
        {
            base.SetUp();
            read.Clear();
            beforeRead = null;
            now = Now;
            configurations = new AppConfig();
            Directory.CreateDirectory(Photos);
            Patiently.Pauses = [TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero];
        }

        private string Photos => Path.Combine(tempFolderPath, "Photos");

        private string LibraryPath => Path.Combine(tempFolderPath, "place", "library.db");

        private sealed class TestClock(Func<DateTime> now) : TimeProvider
        {
            public override DateTimeOffset GetUtcNow() => new(now());
        }

        private string PathOf(string place) => Path.Combine(Photos, place.Replace('/', Path.DirectorySeparatorChar));

        // Another content has another modify date, as another photo would
        private static DateTime ModifiedOf(string content) => Modified.AddMinutes(content.Sum(letter => letter));

        // With its hash file as Hash writes it, unless it's a photo without one
        private void Write(string place, string content, bool withHash = true, DateTime? modified = null)
        {
            var path = PathOf(place);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
            File.SetLastWriteTimeUtc(path, modified ?? ModifiedOf(content));
            var hashPath = Verify.GetMd5FileName(new FileInfo(path));
            if (!withHash) File.Delete(hashPath);
            else
            {
                File.WriteAllText(hashPath, new HashFile("whole", content.Replace(' ', '_'), HashFile.CurrentVersion).ToText());
                File.SetLastWriteTimeUtc(hashPath, modified ?? ModifiedOf(content));
            }
        }

        private void Move(string from, string to, bool withHash = true)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PathOf(to))!);
            File.Move(PathOf(from), PathOf(to), true);
            var hashPath = Verify.GetMd5FileName(new FileInfo(PathOf(from)));
            if (withHash && File.Exists(hashPath)) File.Move(hashPath, Verify.GetMd5FileName(new FileInfo(PathOf(to))), true);
        }

        private PhotoInfo ReadPhoto(string path)
        {
            beforeRead?.Invoke(path);
            read.Enqueue(Path.GetRelativePath(Photos, path).Replace('\\', '/'));
            var words = File.ReadAllText(path).Split(' ');
            if (words[0] == "damaged") throw new InvalidDataException("It isn't a photo.");
            return new PhotoInfo() { Captured = words[0] == "none" ? null : Day + TimeSpan.Parse(words[0], CultureInfo.InvariantCulture), Camera = words.Length > 1 ? words[1] : null, Width = 60, Height = 40, Orientation = 1 };
        }

        private LibraryUpdate NewUpdate(IReadOnlyList<(string, string)>? drives = null)
        {
            read.Clear();
            reporter = new RecordingReporter();
            return new LibraryUpdate(reporter, configurations, LibraryPath) { ReadPhoto = ReadPhoto, MappedDrives = () => drives ?? [], Clock = new TestClock(() => now) };
        }

        private void Update(string? folder = null, CancellationToken token = default) => NewUpdate().Update(folder == null ? null : new DirectoryInfo(folder), token);

        private void Execute(string sql) => TestFastStone.Execute(LibraryPath, sql);

        private void Title(string pictureID, string title) => Execute($"update picture set title_en = '{title}' where id = '{pictureID}'");

        // As the user corrects a base name by hand
        private void Correct(string name, string pictureID) =>
            Execute($"update file set picture_id = '{pictureID}' where name = '{name}'; delete from picture where id not in (select picture_id from file)");

        // Every file as "folder/name of its picture", with what's special about it
        private string[] Files()
        {
            using var database = LibraryDatabase.Open(LibraryPath);
            return database.Files().Select(file => $"{(file.Folder.Length > 0 ? file.Folder + "/" : "")}{file.Name} of {file.PictureID}{(file.MissingSince != null ? ", missing" : "")}{(file.Error != null ? ", unreadable" : "")}{(file.Captured is { } time ? $", {time:HH:mm:ss}" : "")}").Order(StringComparer.Ordinal).ToArray();
        }

        // Every picture as "id time title", in the order of the names
        private string[] Pictures()
        {
            using var database = LibraryDatabase.Open(LibraryPath);
            return database.Pictures().OrderBy(picture => picture.ID, StringComparer.Ordinal).Select(picture => $"{picture.ID} {picture.Info.Captured?.ToString("HH:mm:ss", CultureInfo.InvariantCulture) ?? "-"} {TestFastStone.Scalar(LibraryPath, "select coalesce(title_en, '-') from picture where id = $id", ("$id", picture.ID))}").ToArray();
        }

        private Dictionary<string, long> IDs()
        {
            using var database = LibraryDatabase.Open(LibraryPath);
            return database.Files().ToDictionary(file => (file.Folder.Length > 0 ? file.Folder + "/" : "") + file.Name, file => file.ID);
        }

        private string[] Roots()
        {
            using var database = LibraryDatabase.Open(LibraryPath);
            return database.Roots().Select(root => root.Path).ToArray();
        }

        // The times of the last full updates by the folders' paths
        private (string, DateTime?)[] FullUpdates() => LibraryFolders.Read(LibraryPath).Select(folder => (folder.Path, folder.LastFullUpdate)).ToArray();

        private string Counts => reporter.Of(MessageType.Status).Single(message => message.StartsWith("Photo files: "))["Photo files: ".Length..];

        private string Total => reporter.Of(MessageType.Status).Single(message => message.StartsWith("The library has "));

        // Null without any
        private string? ToResolve => reporter.Of(MessageType.Status).SingleOrDefault(message => message.StartsWith("Problems: "));

        [Test]
        public void AFolderIsAddedWithEveryPhotoInIt()
        {
            Write("240517_Day/240517_001.jpg", "10:11:12 Canon", true, Modified);
            Write("240517_Day/RAW/240517_001.CR3", "10:11:12.34 Canon raw", false);
            Write("240517_Day/240517_001c.jpg", "10:11:12 Canon cropped");
            Write("240517_Day/240517_002.heic", "10:11:13 Phone", false);
            Write("Family.JPG", "none scan");

            Update(Photos);

            Roots().Should().Equal(Photos);
            Files().Should().Equal("240517_Day/240517_001.jpg of 240517_001, 10:11:12", "240517_Day/240517_001c.jpg of 240517_001, 10:11:12", "240517_Day/240517_002.heic of 240517_002", "240517_Day/RAW/240517_001.CR3 of 240517_001", "Family.JPG of Family");
            Pictures().Should().Equal("240517_001 10:11:12 -", "240517_002 10:11:13 -", "Family - -");
            using var database = LibraryDatabase.Open(LibraryPath);
            database.Files().Single(file => file.Name == "240517_001.jpg").Should().BeEquivalentTo(new { Size = 14L, Modified = (DateTime?)Modified, Hash = "10:11:12_Canon", Width = 60, Height = 40, Orientation = 1 });
            database.Files().Single(file => file.Name == "240517_001.CR3").Hash.Should().BeNull();
            Counts.Should().Be("5 new");
            Total.Should().Be("The library has 5 photo files of 3 pictures");
            reporter.Of(MessageType.Info).Should().Contain($"Added to the library: {Photos}");
        }

        [Test]
        public void HiddenAndSystemFoldersVideosAndOtherFilesAreLeftOut()
        {
            Write("240517_001.jpg", "10:11:12");
            foreach (var place in new[] { ".hidden/1.jpg", "@eaDir/2.jpg", "#recycle/3.jpg", "day/@eaDir/4.jpg", ".5.jpg", "6.mp4", "7.txt", "8.tif", "9.xmp" }) Write(place, "10:11:12 other", false);
            if (OperatingSystem.IsWindows())
            {
                Write("attribute/10.jpg", "10:11:12 other", false);
                File.SetAttributes(PathOf("attribute"), FileAttributes.Hidden | FileAttributes.Directory);
                Write("11.jpg", "10:11:12 other", false);
                File.SetAttributes(PathOf("11.jpg"), FileAttributes.Hidden);
            }

            Update(Photos);

            Files().Should().Equal("240517_001.jpg of 240517_001");
        }

        [Test]
        public void TheFolderIsWrittenWithItsVariable()
        {
            configurations.Variables["library"] = tempFolderPath;
            Write("240517_001.jpg", "10:11:12");

            Update(Photos);
            Roots().Should().Equal("<library>/Photos");
            Update();

            Counts.Should().Be("nothing changed");
            read.Should().BeEmpty();
        }

        [Test]
        public void OnlyNewAndChangedPhotosAreRead()
        {
            Write("a/240517_001.jpg", "10:11:12");
            Write("a/240517_002.jpg", "10:11:13");
            Write("a/240517_003.jpg", "10:11:14");
            Update(Photos);
            Title("240517_002", "Heron");
            var ids = IDs();

            Write("a/240517_002.jpg", "10:11:13 edited", false);
            Write("a/240517_003.jpg", "10:11:14", true, Modified);
            Write("a/240517_004.jpg", "10:11:15");
            Update();

            read.Should().BeEquivalentTo("a/240517_002.jpg", "a/240517_003.jpg", "a/240517_004.jpg");
            Counts.Should().Be("1 new, 2 changed");
            IDs().Should().Contain(ids);
            Pictures().Should().Equal("240517_001 10:11:12 -", "240517_002 10:11:13 Heron", "240517_003 10:11:14 -", "240517_004 10:11:15 -");
            TestFastStone.Scalar(LibraryPath, "select hash from file where name = '240517_002.jpg'").Should().Be(DBNull.Value);
        }

        [Test]
        public void AHashFileMadeLaterIsTakenWithoutReadingThePhoto()
        {
            Write("240517_001.jpg", "10:11:12", false);
            Update(Photos);

            Write("240517_001.jpg", "10:11:12");
            Update();

            read.Should().BeEmpty();
            TestFastStone.Scalar(LibraryPath, "select hash from file").Should().Be("10:11:12");
        }

        [Test]
        public void AnOlderOrDamagedHashFileIsNoHash()
        {
            Write("240517_001.jpg", "10:11:12", true, Modified);
            File.SetLastWriteTimeUtc(Verify.GetMd5FileName(new FileInfo(PathOf("240517_001.jpg"))), Modified.AddMinutes(-1));
            Write("240517_002.jpg", "10:11:13", true, Modified);
            var hashPath = Verify.GetMd5FileName(new FileInfo(PathOf("240517_002.jpg")));
            File.WriteAllText(hashPath, "two words, and as long as a hash file of version 2 is");
            File.SetLastWriteTimeUtc(hashPath, Modified);

            Update(Photos);

            TestFastStone.Scalar(LibraryPath, "select count(*) from file where hash is null").Should().Be(2L);
            reporter.Of(MessageType.Warning).Should().BeEmpty();
        }

        [Test]
        public void AHashFileOfVersion1IsntReadAsItHasNoHashOfTheContent()
        {
            Write("240517_001.jpg", "10:11:12", true, Modified);
            var hashPath = Verify.GetMd5FileName(new FileInfo(PathOf("240517_001.jpg")));
            File.WriteAllText(hashPath, Convert.ToBase64String(new byte[16]) + "\n");
            File.SetLastWriteTimeUtc(hashPath, Modified);
            Update(Photos);

            Update();

            reporter.Of(MessageType.Status).Should().Contain("Photos to read: 0");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ARenamedPhotoKeepsItsRowAndItsTexts(bool withHash)
        {
            Write("day/240517_001.jpg", "10:11:12", withHash);
            Write("day/RAW/240517_001.CR3", "10:11:12 raw", withHash);
            Update(Photos);
            Title("240517_001", "Heron");
            Execute("update file set title_en = 'Heron, small' where name = '240517_001.jpg'");
            var ids = IDs();

            Move("day/240517_001.jpg", "Place/240517_005.jpg", withHash);
            Move("day/RAW/240517_001.CR3", "Place/RAW/240517_005.CR3", withHash);
            Update();

            Files().Should().Equal("Place/240517_005.jpg of 240517_005", "Place/RAW/240517_005.CR3 of 240517_005");
            Pictures().Should().Equal("240517_005 10:11:12 Heron");
            IDs().Should().Equal(new Dictionary<string, long>() { ["Place/240517_005.jpg"] = ids["day/240517_001.jpg"], ["Place/RAW/240517_005.CR3"] = ids["day/RAW/240517_001.CR3"] });
            TestFastStone.Scalar(LibraryPath, "select title_en from file where name = '240517_005.jpg'").Should().Be("Heron, small");
            Counts.Should().Be("2 renamed or moved");
            if (withHash) read.Should().BeEmpty();
            reporter.Of(MessageType.Verbose).Should().Contain($"Renamed or moved: {PathOf("day/240517_001.jpg")} -> {PathOf("Place/240517_005.jpg")}");
        }

        [Test]
        public void AChangeOfLetterCaseIsARename()
        {
            Write("day/IMG_0001.JPG", "10:11:12");
            Update(Photos);
            Title("IMG_0001", "Heron");

            Move("day/IMG_0001.JPG", "day/img_0001.jpg");
            Update();

            Files().Should().Equal("day/img_0001.jpg of IMG_0001");
            Pictures().Should().Equal("IMG_0001 10:11:12 Heron");
            Counts.Should().Be("1 renamed or moved");
        }

        [Test]
        public void WithoutAHashItIsTheSameOnlyIfNoOtherFits()
        {
            Write("240517_001.jpg", "10:11:12 a", false, Modified);
            Write("240517_002.jpg", "10:11:12 b", false, Modified);
            Write("240517_003.jpg", "10:11:13 c", false, Modified);
            Update(Photos);

            Move("240517_001.jpg", "240517_011.jpg");
            Move("240517_002.jpg", "240517_012.jpg");
            Move("240517_003.jpg", "240517_013.jpg");
            Update();

            Files().Should().Equal("240517_001.jpg of 240517_001, missing", "240517_002.jpg of 240517_002, missing", "240517_011.jpg of 240517_011", "240517_012.jpg of 240517_012", "240517_013.jpg of 240517_013");
            Counts.Should().Be("2 new, 1 renamed or moved, 2 missing now");
        }

        [TestCase("10:11:12")]
        [TestCase("10:11:13")]
        public void WithoutAHashAJpgIsFoundByItsOwnTime(string time)
        {
            Write("RAW/240517_001.dng", "10:11:12 raw", false);
            Write("240517_001.jpg", time, false);
            Write("RAW/240517_002.CR3", "10:12:12.34 raw", false);
            Write("240517_002.jpg", time.Replace(":11:", ":12:"), false);
            Update(Photos);

            Move("240517_001.jpg", "240517_011.jpg");
            Move("240517_002.jpg", "240517_012.jpg");
            Update();

            Counts.Should().Be("2 renamed or moved");
        }

        [Test]
        public void WithTwoHashesThatDifferItIsAnotherPhoto()
        {
            Write("240517_001.jpg", "10:11:12 a", true, Modified);
            Update(Photos);

            File.Delete(PathOf("240517_001.jpg"));
            Write("240517_002.jpg", "10:11:12 b", true, Modified);
            Update();

            Files().Should().Equal("240517_001.jpg of 240517_001, missing", "240517_002.jpg of 240517_002");
        }

        [Test]
        public void ACopyHasARowOfItsOwn()
        {
            Write("a/240517_001.jpg", "10:11:12");
            Update(Photos);
            Title("240517_001", "Heron");
            var ids = IDs();

            Write("b/240517_009.jpg", "10:11:12");
            Update();

            IDs()["a/240517_001.jpg"].Should().Be(ids["a/240517_001.jpg"]);
            Pictures().Should().Equal("240517_001 10:11:12 Heron", "240517_009 10:11:12 -");
            Counts.Should().Be("1 new");
        }

        [Test]
        public void OfTwoCopiesEachIsFoundAtItsLikeliestPlace()
        {
            Write("a/240517_001.jpg", "10:11:12");
            Write("b/240517_002.jpg", "10:11:12");
            Update(Photos);
            var ids = IDs();

            Move("a/240517_001.jpg", "c/240517_001.jpg");
            Move("b/240517_002.jpg", "c/240517_002.jpg");
            Update();

            IDs().Should().Equal(new Dictionary<string, long>() { ["c/240517_001.jpg"] = ids["a/240517_001.jpg"], ["c/240517_002.jpg"] = ids["b/240517_002.jpg"] });
        }

        [Test]
        public void RenumberedPhotosTakeTheirTextsAlong()
        {
            foreach (var number in new[] { 1, 2, 3 })
            {
                Write($"240517_00{number}.jpg", $"10:11:1{number}");
                Write($"RAW/240517_00{number}.CR3", $"10:11:1{number} raw");
            }
            Update(Photos);
            foreach (var number in new[] { 1, 2, 3 }) Title($"240517_00{number}", $"title {number}");

            foreach (var number in new[] { 3, 2, 1 })
            {
                Move($"240517_00{number}.jpg", $"240517_00{number + 1}.jpg");
                Move($"RAW/240517_00{number}.CR3", $"RAW/240517_00{number + 1}.CR3");
            }
            Write("240517_001.jpg", "09:00:00 new");
            Update();

            Files().Should().Equal("240517_001.jpg of 240517_001", "240517_002.jpg of 240517_002", "240517_003.jpg of 240517_003", "240517_004.jpg of 240517_004", "RAW/240517_002.CR3 of 240517_002", "RAW/240517_003.CR3 of 240517_003", "RAW/240517_004.CR3 of 240517_004");
            Pictures().Should().Equal("240517_001 09:00:00 -", "240517_002 10:11:11 title 1", "240517_003 10:11:12 title 2", "240517_004 10:11:13 title 3");
            Counts.Should().Be("1 new, 6 renamed or moved");
            read.Should().Equal("240517_001.jpg");
        }

        [Test]
        public void TwoPhotosCanExchangeTheirNames()
        {
            Write("240517_001.jpg", "10:11:11");
            Write("240517_002.jpg", "10:11:12");
            Update(Photos);
            Title("240517_001", "Heron");
            Title("240517_002", "Stork");

            Move("240517_001.jpg", "x.jpg");
            Move("240517_002.jpg", "240517_001.jpg");
            Move("x.jpg", "240517_002.jpg");
            Update();

            Pictures().Should().Equal("240517_001 10:11:12 Stork", "240517_002 10:11:11 Heron");
            Counts.Should().Be("2 renamed or moved");
        }

        [Test]
        public void ARenamedJpgCopiesTheTextsOfThePictureThatStays()
        {
            Write("240517_001.jpg", "10:11:12");
            Write("RAW/240517_001.CR3", "10:11:12 raw");
            Update(Photos);
            Title("240517_001", "Heron");

            Move("240517_001.jpg", "Heron.jpg");
            Update();

            Files().Should().Equal("Heron.jpg of Heron", "RAW/240517_001.CR3 of 240517_001");
            Pictures().Should().Equal("240517_001 10:11:12 Heron", "Heron 10:11:12 Heron");
        }

        [Test]
        public void APhotoRenamedToAKnownPictureLeavesThatOnesTexts()
        {
            Write("240517_001.jpg", "10:11:12");
            Write("RAW/240517_002.CR3", "10:11:12 raw");
            Update(Photos);
            Title("240517_001", "Heron");
            Title("240517_002", "Stork");

            Move("240517_001.jpg", "240517_002.jpg");
            Update();

            Files().Should().Equal("240517_002.jpg of 240517_002", "RAW/240517_002.CR3 of 240517_002");
            Pictures().Should().Equal("240517_001 10:11:12 Heron", "240517_002 10:11:12 Stork");
        }

        [TestCase("10:11:12 raw edited")]
        [TestCase("10:11:12 raw")]
        public void APhotoRenamedToAPictureWithAnEditedRawLeavesThatOnesTexts(string raw)
        {
            Write("240517_001.jpg", "10:11:12");
            Write("240517_002.jpg", "10:11:13");
            Write("RAW/240517_001.CR3", "10:11:12 raw");
            Update(Photos);
            Title("240517_001", "Heron");
            Title("240517_002", "Stork");

            Write("RAW/240517_001.CR3", raw, true, Modified);
            Move("240517_001.jpg", "240517_003.jpg");
            Move("240517_002.jpg", "240517_001.jpg");
            Update();

            Files().Should().Equal("240517_001.jpg of 240517_001, 10:11:13", "240517_003.jpg of 240517_003", "RAW/240517_001.CR3 of 240517_001");
            Pictures().Should().Equal("240517_001 10:11:12 Heron", "240517_002 10:11:13 Stork", "240517_003 10:11:12 Heron");
        }

        [Test]
        public void APhotoRenamedToAPictureWithAMovedRawLeavesThatOnesTexts()
        {
            Write("240517_001.jpg", "10:11:12");
            Write("240517_002.jpg", "10:11:13");
            Write("RAW/240517_001.CR3", "10:11:12 raw");
            Update(Photos);
            Title("240517_001", "Heron");
            Title("240517_002", "Stork");

            Move("RAW/240517_001.CR3", "Other/240517_001.CR3");
            Move("240517_001.jpg", "240517_003.jpg");
            Move("240517_002.jpg", "240517_001.jpg");
            Update();

            Pictures().Should().Equal("240517_001 10:11:12 Heron", "240517_002 10:11:13 Stork", "240517_003 10:11:12 Heron");
        }

        [Test]
        public void APhotoRenamedToAPictureWhoseOthersWereReplacedBringsItsTexts()
        {
            Write("240517_001.jpg", "10:11:12");
            Write("Web/240517_001c.jpg", "10:11:12 small");
            Write("240517_002.jpg", "10:11:13");
            Write("Web/240517_002c.jpg", "10:11:13 small");
            Update(Photos);
            Title("240517_001", "Heron");
            Title("240517_002", "Stork");

            Move("240517_001.jpg", "240517_003.jpg");
            Move("240517_002.jpg", "240517_001.jpg");
            Move("Web/240517_002c.jpg", "Web/240517_001c.jpg");
            Update();

            Files().Should().Equal("240517_001.jpg of 240517_001", "240517_003.jpg of 240517_003", "Web/240517_001c.jpg of 240517_001");
            Pictures().Should().Equal("240517_001 10:11:13 Stork", "240517_003 10:11:12 Heron");
        }

        [Test]
        public void APhotoRenamedToTheNameOfADeletedOneLeavesThatOnesTexts()
        {
            Write("240517_001.jpg", "10:11:12");
            Write("240517_002.jpg", "10:11:13");
            Update(Photos);
            Title("240517_001", "Heron");
            Title("240517_002", "Stork");

            Move("240517_001.jpg", "240517_002.jpg");
            Update();

            // Its own time tells that it isn't the picture the texts are of
            Files().Should().Equal("240517_002.jpg of 240517_002, 10:11:12");
            Pictures().Select(picture => picture.Split(' ')[2]).Should().Equal("Heron", "Stork");
        }

        [Test]
        public void AnEditedPhotoKeepsItsCorrectedPicture()
        {
            Write("RAW/240517_001.CR3", "10:11:12 raw");
            Write("Web/Lake.jpg", "10:11:12");
            Update(Photos);
            Correct("Lake.jpg", "240517_001");
            Title("240517_001", "Heron");

            Write("Web/Lake.jpg", "10:11:12 edited");
            Update();

            Files().Should().Equal("RAW/240517_001.CR3 of 240517_001", "Web/Lake.jpg of 240517_001");
            Pictures().Should().Equal("240517_001 10:11:12 Heron");
            Counts.Should().Be("1 changed");
        }

        // The picture had the info of the phone's photo, which is another picture's now
        [Test]
        public void APictureWhoseShotLeftIsReadAgain()
        {
            Write("A phone/240517_001.jpg", "11:11:12 Phone");
            Write("Camera/240517_001.jpg", "10:11:12 Camera");
            Write("Lake.jpg", "11:11:12 Phone");
            Update(Photos);
            var ids = IDs();

            new LibraryChanges().JoinPictures(LibraryPath, ["240517_001", "Lake"], [ids["A phone/240517_001.jpg"], ids["Lake.jpg"]], "Lake");
            Update();

            read.Should().Equal("Camera/240517_001.jpg");
            Files().Should().Equal("A phone/240517_001.jpg of Lake", "Camera/240517_001.jpg of 240517_001", "Lake.jpg of Lake");
            using var database = LibraryDatabase.Open(LibraryPath);
            database.Pictures().Select(picture => (picture.ID, picture.Info.Captured, picture.Info.Camera)).Should().BeEquivalentTo([("240517_001", Day + new TimeSpan(10, 11, 12), "Camera"), ("Lake", Day + new TimeSpan(11, 11, 12), "Phone")]);
        }

        [TestCase("Lake.jpg", "Best/Lake.jpg")]
        [TestCase("Lake.jpg", "Web/Lake at dawn.jpg")]
        [TestCase("Lake.jpg", "Web/LAKE.jpg")]
        [TestCase("240517_009.jpg", "Best/240517_009.jpg")]
        [TestCase("240517_009.jpg", "Web/240517_009c.jpg")]
        public void AMovedOrRenamedPhotoKeepsItsCorrectedPicture(string name, string to)
        {
            Write("RAW/240517_001.CR3", "10:11:12 raw");
            Write($"Web/{name}", "10:11:12");
            Update(Photos);
            Correct(name, "240517_001");
            Title("240517_001", "Heron");

            Move($"Web/{name}", to);
            Update();

            Files().Should().BeEquivalentTo("RAW/240517_001.CR3 of 240517_001", $"{to} of 240517_001");
            Pictures().Should().Equal("240517_001 10:11:12 Heron");
            Counts.Should().Be("1 renamed or moved");
        }

        [TestCase("Lake.jpg", "240518_005.jpg", "240518_005")]
        [TestCase("240517_009.jpg", "240517_010.jpg", "240517_010")]
        [TestCase("Lake.jpg", "240517_001c.jpg", "240517_001")]
        public void ACorrectedPhotoRenamedToADateAndANumberGoesByItsName(string name, string to, string pictureID)
        {
            Write("RAW/240517_001.CR3", "10:11:12 raw");
            Write(name, "10:11:12");
            Update(Photos);
            Correct(name, "240517_001");

            Move(name, to);
            Update();
            Files().Should().BeEquivalentTo("RAW/240517_001.CR3 of 240517_001", $"{to} of {pictureID}");

            Move("RAW/240517_001.CR3", "RAW/240517_002.CR3");
            Update();
            Files().Should().BeEquivalentTo("RAW/240517_002.CR3 of 240517_002", $"{to} of {pictureID}");
        }

        [TestCase("Web/Lake.jpg")]
        [TestCase("Best/Lake at dawn.jpg")]
        public void ACorrectedPhotoGoesWithItsOriginal(string to)
        {
            Write("RAW/240517_001.CR3", "10:11:12 raw");
            Write("Web/Lake.jpg", "10:11:12");
            Update(Photos);
            Correct("Lake.jpg", "240517_001");
            Title("240517_001", "Heron");

            Move("RAW/240517_001.CR3", "RAW/240517_005.CR3");
            if (to != "Web/Lake.jpg") Move("Web/Lake.jpg", to);
            Update();

            Files().Should().BeEquivalentTo("RAW/240517_005.CR3 of 240517_005", $"{to} of 240517_005");
            Pictures().Should().Equal("240517_005 10:11:12 Heron");
        }

        [Test]
        public void ACorrectedPhotoWaitsForTheLastOfItsOriginals()
        {
            Write("240517_001.jpg", "10:11:12");
            Write("RAW/240517_001.CR3", "10:11:12 raw");
            Write("Web/Lake.jpg", "10:11:12 small");
            Update(Photos);
            Correct("Lake.jpg", "240517_001");

            Move("RAW/240517_001.CR3", "RAW/240517_005.CR3");
            Update();
            Files().Should().Contain("Web/Lake.jpg of 240517_001");

            Move("240517_001.jpg", "240517_005.jpg");
            Update();
            Files().Should().Equal("240517_005.jpg of 240517_005", "RAW/240517_005.CR3 of 240517_005", "Web/Lake.jpg of 240517_005");
            Pictures().Should().Equal("240517_005 10:11:12 -");
        }

        [Test]
        public void ACorrectedPhotoStaysWithAnOriginalMovedUnderItsName()
        {
            Write("240517_001.jpg", "10:11:12");
            Write("RAW/240517_001.CR3", "10:11:12 raw");
            Write("Web/Lake.jpg", "10:11:12 small");
            Update(Photos);
            Correct("Lake.jpg", "240517_001");

            Move("RAW/240517_001.CR3", "Other/240517_001.CR3");
            Move("240517_001.jpg", "240517_005.jpg");
            Update();

            Files().Should().Contain("Web/Lake.jpg of 240517_001");
        }

        [Test]
        public void ACorrectedPhotoStaysWithAnOriginalThatWasEdited()
        {
            Write("240517_001.jpg", "10:11:12");
            Write("RAW/240517_001.CR3", "10:11:12 raw");
            Write("Web/Lake.jpg", "10:11:12 small");
            Update(Photos);
            Correct("Lake.jpg", "240517_001");

            Write("RAW/240517_001.CR3", "10:11:12 raw edited");
            Move("240517_001.jpg", "240517_005.jpg");
            Update();

            Files().Should().Contain("Web/Lake.jpg of 240517_001");
        }

        [Test]
        public void ACorrectedPhotoDoesntStayWithAnOriginalReplacedByAnother()
        {
            Write("240517_001.jpg", "10:11:12");
            Write("240517_002.jpg", "10:11:13");
            Write("RAW/240517_001.CR3", "10:11:12 raw");
            Write("Web/Lake.jpg", "10:11:12 small");
            Update(Photos);
            Correct("Lake.jpg", "240517_001");

            Move("RAW/240517_001.CR3", "RAW/240517_005.CR3");
            Move("240517_002.jpg", "240517_001.jpg");
            Update();

            Files().Should().Equal("240517_001.jpg of 240517_001", "RAW/240517_005.CR3 of 240517_005", "Web/Lake.jpg of 240517_005");
        }

        [Test]
        public void ACorrectedPhotoDoesntGoWithAnotherCorrectedOne()
        {
            Write("240517_001.jpg", "10:11:12");
            Write("Web/Lake.jpg", "10:11:12 small");
            Write("Web/Shore.jpg", "10:11:12 smaller");
            Update(Photos);
            Correct("Lake.jpg", "240517_001");
            Correct("Shore.jpg", "240517_001");

            File.Delete(PathOf("240517_001.jpg"));
            Move("Web/Shore.jpg", "Web/240517_005.jpg");
            Update();

            Files().Should().Equal("240517_001.jpg of 240517_001, missing", "Web/240517_005.jpg of 240517_005", "Web/Lake.jpg of 240517_001");
        }

        [Test]
        public void ACorrectedPhotoDoesntGoWithItsOriginalIfItsNamedByDateAndNumberNow()
        {
            Write("RAW/240517_001.CR3", "10:11:12 raw");
            Write("Lake.jpg", "10:11:12");
            Update(Photos);
            Correct("Lake.jpg", "240517_001");

            Move("Lake.jpg", "240517_001c.jpg");
            Move("RAW/240517_001.CR3", "RAW/240517_002.CR3");
            Update();

            Files().Should().Equal("240517_001c.jpg of 240517_001", "RAW/240517_002.CR3 of 240517_002");
        }

        [Test]
        public void ACorrectedPhotoGoesWithTheRawOfOriginalsRenamedApart()
        {
            Write("240517_001.jpg", "10:11:12");
            Write("RAW/240517_001.CR3", "10:11:12 raw");
            Write("Web/Lake.jpg", "10:11:12 small");
            Update(Photos);
            Correct("Lake.jpg", "240517_001");

            Move("240517_001.jpg", "240517_004.jpg");
            Move("RAW/240517_001.CR3", "RAW/240517_005.CR3");
            Update();

            Files().Should().Contain("Web/Lake.jpg of 240517_005");
        }

        [Test]
        public void CorrectedPhotosGoWithTheirRenumberedOriginals()
        {
            foreach (var number in new[] { 1, 2 })
            {
                Write($"240517_00{number}.jpg", $"10:11:1{number}");
                Write($"Web/Lake {number}.jpg", $"10:11:1{number} small");
            }
            Update(Photos);
            foreach (var number in new[] { 1, 2 })
            {
                Correct($"Lake {number}.jpg", $"240517_00{number}");
                Title($"240517_00{number}", $"title {number}");
            }

            Move("240517_002.jpg", "240517_003.jpg");
            Move("240517_001.jpg", "240517_002.jpg");
            Write("240517_001.jpg", "09:00:00 new");
            Update();

            Files().Should().Equal("240517_001.jpg of 240517_001", "240517_002.jpg of 240517_002", "240517_003.jpg of 240517_003", "Web/Lake 1.jpg of 240517_002", "Web/Lake 2.jpg of 240517_003");
            Pictures().Should().Equal("240517_001 09:00:00 -", "240517_002 10:11:11 title 1", "240517_003 10:11:12 title 2");
        }

        [Test]
        public void ACorrectedPhotoStaysWithThePictureOfADeletedOriginal()
        {
            Write("240517_001.jpg", "10:11:12");
            Write("Web/Lake.jpg", "10:11:12 small");
            Update(Photos);
            Correct("Lake.jpg", "240517_001");
            Title("240517_001", "Heron");

            File.Delete(PathOf("240517_001.jpg"));
            Update();

            Files().Should().Equal("240517_001.jpg of 240517_001, missing", "Web/Lake.jpg of 240517_001");
            Pictures().Should().Equal("240517_001 10:11:12 Heron");
        }

        [Test]
        public void AMissingCorrectedPhotoGoesWithItsOriginalToo()
        {
            Write("240517_001.jpg", "10:11:12");
            Write("Web/Lake.jpg", "10:11:12 small");
            Update(Photos);
            Correct("Lake.jpg", "240517_001");
            Move("Web/Lake.jpg", "../Lake.jpg");
            Update();

            Move("240517_001.jpg", "240517_005.jpg");
            Update();
            Files().Should().Equal("240517_005.jpg of 240517_005", "Web/Lake.jpg of 240517_005, missing");

            Move("../Lake.jpg", "Best/Lake.jpg");
            Update();
            Files().Should().Equal("240517_005.jpg of 240517_005", "Best/Lake.jpg of 240517_005");
        }

        [Test]
        public void ACorrectedPhotoReplacedByAnotherDoesntComeBack()
        {
            Write("240517_001.jpg", "10:11:12");
            Write("240517_002.jpg", "10:11:13");
            Write("Web/Lake.jpg", "10:11:12 small");
            Update(Photos);
            Correct("Lake.jpg", "240517_001");

            Move("240517_001.jpg", "240517_005.jpg");
            Move("240517_002.jpg", "Web/Lake.jpg");
            Update();

            Files().Should().Equal("240517_005.jpg of 240517_005", "Web/Lake.jpg of Lake");
            Pictures().Should().Equal("240517_005 10:11:12 -", "Lake 10:11:13 -");
        }

        [Test]
        public void OfTwoCopiesACorrectedPhotoIsTheOneWithItsName()
        {
            Write("240517_001.jpg", "10:11:12");
            Write("Web/Lake.jpg", "10:11:12");
            Update(Photos);
            Correct("Lake.jpg", "240517_001");
            var id = IDs()["Web/Lake.jpg"];

            Write("Copy/240517_001d.jpg", "10:11:12");
            Move("Web/Lake.jpg", "Best/Lake.jpg");
            Update();

            IDs()["Best/Lake.jpg"].Should().Be(id);
            Files().Should().Equal("240517_001.jpg of 240517_001", "Best/Lake.jpg of 240517_001", "Copy/240517_001d.jpg of 240517_001");
        }

        [Test]
        public void ARenamedPhotoGetsTheHashItWasGivenSince()
        {
            Write("240517_001.jpg", "10:11:12", false);
            Update(Photos);

            File.Delete(PathOf("240517_001.jpg"));
            Write("240517_002.jpg", "10:11:12");
            Update();

            Counts.Should().Be("1 renamed or moved");
            TestFastStone.Scalar(LibraryPath, "select hash from file").Should().Be("10:11:12");
        }

        [Test]
        public void ALinkedFolderIsntEntered()
        {
            Write("a/240517_001.jpg", "10:11:12");
            // A junction, as a symbolic link needs a right most users don't have. It leads back above itself.
            Process.Start(new ProcessStartInfo("cmd", ["/c", "mklink", "/J", PathOf("a/link"), Photos]) { CreateNoWindow = true, RedirectStandardOutput = true })!.WaitForExit();
            Directory.Exists(PathOf("a/link/a")).Should().BeTrue();
            try
            {
                Update(Photos);
            }
            finally
            {
                Directory.Delete(PathOf("a/link"));
            }

            Files().Should().Equal("a/240517_001.jpg of 240517_001");
        }

        [Test]
        public void APhotoRenamedToAKnownPictureWithoutTextsBringsItsOwn()
        {
            Write("240517_001.jpg", "10:11:12");
            Write("RAW/240517_002.CR3", "10:11:12 raw");
            Write("240517_003.jpg", "10:11:13");
            Update(Photos);
            Title("240517_001", "Heron");
            Title("240517_003", "Stork");

            Move("240517_001.jpg", "240517_002.jpg");
            Move("240517_003.jpg", "240517_001.jpg");
            Update();

            Pictures().Should().Equal("240517_001 10:11:13 Stork", "240517_002 10:11:12 Heron");
        }

        [Test]
        public void ATextOfAFileThatWasReplacedIsntLost()
        {
            Write("a/240517_001.jpg", "10:11:12 one");
            Write("b/240517_001.jpg", "10:11:12 other");
            Update(Photos);
            Execute("update file set title_en = 'replaced' where folder = 'b'");

            Move("a/240517_001.jpg", "b/240517_001.jpg");
            Update();

            Files().Should().Equal("b/240517_001 (2).jpg of 240517_001, missing", "b/240517_001.jpg of 240517_001");
            TestFastStone.Scalar(LibraryPath, "select name from file where title_en = 'replaced'").Should().Be("240517_001 (2).jpg");

            Execute("update file set title_en = null");
            Write("a/240517_001.jpg", "10:11:12 third");
            Update();
            Move("a/240517_001.jpg", "b/240517_001.jpg");
            Update();
            Files().Should().Equal("b/240517_001 (2).jpg of 240517_001, missing", "b/240517_001.jpg of 240517_001");
        }

        [Test]
        public void APhotoThatIsGoneIsMissingUntilItsBack()
        {
            Write("240517_001.jpg", "10:11:12");
            Write("240517_002.jpg", "10:11:13");
            Update(Photos);
            Title("240517_001", "Heron");

            Move("240517_001.jpg", "../elsewhere/240517_001.jpg");
            Update();

            Files().Should().Equal("240517_001.jpg of 240517_001, missing", "240517_002.jpg of 240517_002");
            TestFastStone.Scalar(LibraryPath, "select missing_since from file where name = '240517_001.jpg'").Should().Be("2026-12-27T10:20:30");
            Counts.Should().Be("1 missing now");
            Total.Should().Be("The library has 2 photo files of 2 pictures, 1 of the files missing");

            Update();
            Counts.Should().Be("nothing changed");

            Move("../elsewhere/240517_001.jpg", "240517_001.jpg");
            Update();
            Files().Should().Equal("240517_001.jpg of 240517_001", "240517_002.jpg of 240517_002");
            Pictures()[0].Should().Be("240517_001 10:11:12 Heron");
            Counts.Should().Be("1 found again");
            read.Should().BeEmpty();
        }

        [Test]
        public void AMissingPhotoThatIsBackChangedIsThereAgain()
        {
            Write("240517_001.jpg", "10:11:12");
            Update(Photos);
            File.Delete(PathOf("240517_001.jpg"));
            Update();

            Write("240517_001.jpg", "10:11:12 edited");
            Update();

            Files().Should().Equal("240517_001.jpg of 240517_001");
            Counts.Should().Be("1 changed");
        }

        [Test]
        public void APhotoWithAnotherRecipeIsTheSameBesideItsCopy()
        {
            Write("a/240517_001.jpg", "10:11:12");
            Write("b/240517_001.jpg", "10:11:12");
            Update(Photos);
            var ids = IDs();

            Write("b/240517_001.jpg", "10:11:12", true, Modified);
            File.Delete(PathOf("a/240517_001.jpg"));
            Update();

            Files().Should().Equal("a/240517_001.jpg of 240517_001, missing", "b/240517_001.jpg of 240517_001");
            IDs().Should().Equal(ids);
            Counts.Should().Be("1 changed, 1 missing now");
        }

        [Test]
        public void AMissingPhotoIsFoundAgainInAnotherFolderOfTheLibrary()
        {
            var other = Path.Combine(tempFolderPath, "Other");
            Directory.CreateDirectory(other);
            Write("240517_001.jpg", "10:11:12");
            Write("../Other/240517_002.jpg", "10:11:13");
            Update(Photos);
            Title("240517_001", "Heron");
            Update(other);
            Move("240517_001.jpg", "../Other/day/240517_001.jpg");

            Update(other);

            Files().Should().Equal("240517_002.jpg of 240517_002", "day/240517_001.jpg of 240517_001");
            Pictures()[0].Should().Be("240517_001 10:11:12 Heron");
            Counts.Should().Be("1 renamed or moved");
        }

        [Test]
        public void ACopyInAnotherFolderOfTheLibraryLeavesTheFirstOne()
        {
            Write("240517_001.jpg", "10:11:12");
            Write("../Other/240517_001.jpg", "10:11:12");
            Update(Photos);
            Update(Path.Combine(tempFolderPath, "Other"));

            Files().Should().Equal("240517_001.jpg of 240517_001", "240517_001.jpg of 240517_001");
            Total.Should().Be("The library has 2 photo files of 1 pictures");
        }

        [Test]
        public void AFolderThatCantBeReachedIsLeftOut()
        {
            Write("240517_001.jpg", "10:11:12");
            Write("../Other/240517_002.jpg", "10:11:13");
            Update(Photos);
            Update(Path.Combine(tempFolderPath, "Other"));

            Directory.Move(Photos, Photos + " away");
            Write("../Other/240517_001.jpg", "10:11:12");
            Update();

            Files().Should().Equal("240517_001.jpg of 240517_001", "240517_001.jpg of 240517_001", "240517_002.jpg of 240517_002");
            reporter.Of(MessageType.Warning).Should().Equal($"{Photos} can't be reached, so it's left out, and none of its photos is marked as missing.");
            Counts.Should().Be("1 new");
        }

        [Test]
        public void AFolderIsAddedWhileAnotherOneIsAway()
        {
            Write("../Other/below/240517_001.jpg", "10:11:12");
            Write("2024/day/240517_002.jpg", "10:11:13");
            Write("240517_003.jpg", "10:11:14");
            Update(Path.Combine(tempFolderPath, "Other", "below"));
            Update(PathOf("2024/day"));
            Directory.Delete(Path.Combine(tempFolderPath, "Other"), true);
            Directory.Delete(PathOf("2024"), true);

            Update(Photos);

            Roots().Should().Equal(Path.Combine(tempFolderPath, "Other", "below"), Photos);
            Files().Should().Equal("2024/day/240517_002.jpg of 240517_002, missing", "240517_001.jpg of 240517_001", "240517_003.jpg of 240517_003");
        }

        [Test]
        public void AFolderWithAnUnknownVariableIsLeftOut()
        {
            configurations.Variables["library"] = tempFolderPath;
            Write("240517_001.jpg", "10:11:12");
            Update(Photos);

            configurations.Variables.Clear();
            Update();

            Files().Should().Equal("240517_001.jpg of 240517_001");
            reporter.Of(MessageType.Warning).Should().ContainSingle().Which.Should().StartWith("<library>/Photos is left out, and none of its photos is marked as missing: ");
        }

        [Test]
        [Platform("Win")]
        [SupportedOSPlatform("windows")]
        public void ASubfolderThatCantBeListedIsLeftOut()
        {
            Write("a/240517_001.jpg", "10:11:12");
            Write("a/below/240517_002.jpg", "10:11:13");
            Write("b/240517_003.jpg", "10:11:14");
            Update(Photos);
            File.Delete(PathOf("b/240517_003.jpg"));
            now = Now.AddDays(1);

            var folder = new DirectoryInfo(PathOf("a"));
            var security = folder.GetAccessControl();
            var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
            security.AddAccessRule(rule);
            folder.SetAccessControl(security);
            try
            {
                Update();
            }
            finally
            {
                security.RemoveAccessRule(rule);
                folder.SetAccessControl(security);
            }

            Files().Should().Equal("a/240517_001.jpg of 240517_001", "a/below/240517_002.jpg of 240517_002", "b/240517_003.jpg of 240517_003, missing");
            reporter.Of(MessageType.Warning).Should().ContainSingle().Which.Should().StartWith($"{PathOf("a")} can't be listed, so it's left out, and none of its photos is marked as missing: ");
            FullUpdates().Should().Equal((Photos, Now));
        }

        [Test]
        public void AFolderInTheLibraryIsUpdatedAlone()
        {
            Write("a/240517_001.jpg", "10:11:12");
            Write("a2/240517_002.jpg", "10:11:13");
            Update(Photos);
            Write("a/below/240517_003.jpg", "10:11:14");
            Write("a2/240517_004.jpg", "10:11:15");
            File.Delete(PathOf("a2/240517_002.jpg"));

            Update(PathOf("a"));

            Roots().Should().Equal(Photos);
            Files().Should().Equal("a/240517_001.jpg of 240517_001", "a/below/240517_003.jpg of 240517_003", "a2/240517_002.jpg of 240517_002");
            Counts.Should().Be("1 new");
        }

        [Test]
        public void APhotoMovedIntoTheUpdatedFolderIsFoundAgain()
        {
            Write("a/240517_001.jpg", "10:11:12");
            Write("b/240517_002.jpg", "10:11:13");
            Update(Photos);
            Title("240517_001", "Heron");
            Move("a/240517_001.jpg", "b/240517_001.jpg");

            Update(PathOf("b"));

            Files().Should().Equal("b/240517_001.jpg of 240517_001", "b/240517_002.jpg of 240517_002");
            Counts.Should().Be("1 renamed or moved");
        }

        [Test]
        public void AFolderAboveTakesThePlaceOfTheOnesInIt()
        {
            Write("2023/a/230517_001.jpg", "10:11:12");
            Write("2024/240517_001.jpg", "10:11:13");
            Write("2025/250517_001.jpg", "10:11:14");
            Update(PathOf("2023"));
            Update(PathOf("2024"));
            Title("230517_001", "Heron");
            var ids = IDs();

            Update(Photos);

            Roots().Should().Equal(Photos);
            Files().Should().Equal("2023/a/230517_001.jpg of 230517_001", "2024/240517_001.jpg of 240517_001", "2025/250517_001.jpg of 250517_001");
            IDs()["2023/a/230517_001.jpg"].Should().Be(ids["a/230517_001.jpg"]);
            Pictures()[0].Should().Be("230517_001 10:11:12 Heron");
            Counts.Should().Be("1 new");
            reporter.Of(MessageType.Info).Should().Contain($"Added to the library: {Photos}, in place of {PathOf("2023")} and {PathOf("2024")} in it");
        }

        [Test]
        public void AHiddenFolderOfTheLibraryIsRefused()
        {
            Write("240517_001.jpg", "10:11:12");
            Write("@eaDir/below/240517_002.jpg", "10:11:12");
            Update(Photos);

            FluentActions.Invoking(() => Update(PathOf("@eaDir/below"))).Should().Throw<InvalidDataException>().WithMessage("* can't be updated: the library is without the hidden and the system folders, as @eaDir is.");
        }

        // In a folder that isn't case-sensitive, as the tests' own is
        [Test]
        [Platform("Win")]
        public void AFolderTypedInAnotherLetterCaseIsTheSame()
        {
            var place = Path.Combine(Path.GetTempPath(), "FDR.Test_" + Guid.NewGuid());
            var folder = Path.Combine(place, "Photos", "Day");
            Directory.CreateDirectory(folder);
            try
            {
                File.WriteAllText(Path.Combine(folder, "240517_001.jpg"), "10:11:12");
                Update(Path.Combine(place, "photos"));
                Roots().Should().Equal(Path.Combine(place, "Photos"));

                Update(Path.Combine(place, "PHOTOS", "day"));

                Files().Should().Equal("Day/240517_001.jpg of 240517_001");
                Counts.Should().Be("nothing changed");
            }
            finally
            {
                Directory.Delete(place, true);
            }
        }

        [Test]
        [Platform("Win")]
        public void ADriveAndItsShareAreTheSameFolder()
        {
            // No share of this computer, so nothing is reached through it
            const string share = @"\\localhost\no-such-share";
            var drives = new[] { (tempFolderPath[..2], share) };
            Write("a/240517_001.jpg", "10:11:12");
            configurations.Variables["nas"] = share;

            NewUpdate(drives).Update(new DirectoryInfo(Photos), default);
            Roots().Should().Equal("<nas>" + Photos[2..].Replace('\\', '/'));

            FluentActions.Invoking(() => NewUpdate(drives).Update(new DirectoryInfo(PathOf("a")), default)).Should().Throw<DirectoryNotFoundException>().WithMessage(share + Photos[2..] + " *");
            Roots().Should().ContainSingle();
        }

        // A photo changed after the folder was listed is only found by the next update, so its start counts
        [Test]
        public void AFullUpdateIsSavedWithItsStart()
        {
            Write("240517_001.jpg", "10:11:12");
            beforeRead = _ => now = Now.AddHours(2);

            Update(Photos);
            FullUpdates().Should().Equal((Photos, Now));

            now = Now.AddDays(1);
            Update();
            FullUpdates().Should().Equal((Photos, Now.AddDays(1)));

            now = Now.AddDays(2);
            Update(Photos);
            FullUpdates().Should().Equal((Photos, Now.AddDays(2)));
        }

        [Test]
        public void AnUpdateOfAFolderInItIsNoFullOne()
        {
            Write("a/240517_001.jpg", "10:11:12");
            Update(Photos);

            now = Now.AddDays(1);
            Update(PathOf("a"));

            FullUpdates().Should().Equal((Photos, Now));
        }

        [Test]
        public void AStoppedUpdateIsNoFullOne()
        {
            foreach (var number in Enumerable.Range(1, 40)) Write($"240517_{number:000}.jpg", $"10:11:12 {number}");
            using var source = new CancellationTokenSource();
            beforeRead = _ => source.Cancel();

            FluentActions.Invoking(() => Update(Photos, source.Token)).Should().Throw<OperationCanceledException>();
            FullUpdates().Should().Equal((Photos, null));

            beforeRead = null;
            Update();
            FullUpdates().Should().Equal((Photos, Now));
        }

        // It's tried again at each update, so it has nothing to do with the folder's time
        [Test]
        public void AFullUpdateCanHaveAPhotoThatCantBeRead()
        {
            Write("240517_001.jpg", "damaged");

            Update(Photos);

            Files().Should().Equal("240517_001.jpg of 240517_001, unreadable");
            FullUpdates().Should().Equal((Photos, Now));
        }

        [Test]
        public void AFolderAwayKeepsTheTimeOfItsLastFullUpdate()
        {
            Write("240517_001.jpg", "10:11:12");
            Write("../Other/240517_002.jpg", "10:11:13");
            var other = Path.Combine(tempFolderPath, "Other");
            Update(Photos);
            Update(other);

            now = Now.AddDays(1);
            Directory.Move(Photos, Photos + " away");
            Update();

            FullUpdates().Should().Equal((other, Now.AddDays(1)), (Photos, Now));
        }

        [Test]
        public void AFolderAboveHasATimeOfItsOwn()
        {
            Write("2024/240517_001.jpg", "10:11:12");
            Write("../Other/240517_002.jpg", "10:11:13");
            var other = Path.Combine(tempFolderPath, "Other");
            Update(PathOf("2024"));
            Update(other);

            now = Now.AddDays(1);
            Update(Photos);

            FullUpdates().Should().Equal((other, Now), (Photos, Now.AddDays(1)));
            TestFastStone.Scalar(LibraryPath, "select count(*) from info").Should().Be(2L);
        }

        [Test]
        public void AnEmptyLibraryHasNothingToUpdate()
        {
            FluentActions.Invoking(() => Update()).Should().Throw<InvalidDataException>().WithMessage("The library has no folders yet. Update a folder first, which adds it to the library.");
        }

        [Test]
        public void AStoppedUpdateGoesOnFromThere()
        {
            foreach (var number in Enumerable.Range(1, 40)) Write($"240517_{number:000}.jpg", $"10:11:12 {number}");
            using var source = new CancellationTokenSource();
            var update = NewUpdate();
            reporter.CancelAtProgress(source, 5);

            FluentActions.Invoking(() => update.Update(new DirectoryInfo(Photos), source.Token)).Should().Throw<OperationCanceledException>().WithMessage("Stopped after reading * of the 40 photos. They're saved, and the next update goes on from there.");

            var saved = Files().Length;
            saved.Should().BeInRange(5, 39);
            read.Count.Should().Be(saved);
            Update();
            read.Count.Should().Be(40 - saved);
            Files().Should().HaveCount(40);
            Counts.Should().Be($"{40 - saved} new");
        }

        [Test]
        public void AStopWhileListingChangesNothing()
        {
            Write("240517_001.jpg", "10:11:12");
            Update(Photos);
            File.Delete(PathOf("240517_001.jpg"));
            using var source = new CancellationTokenSource();
            var update = NewUpdate();
            reporter.CancelAt(source, "Listing the photos in ", 1, MessageType.Detail);

            FluentActions.Invoking(() => update.Update(null, source.Token)).Should().Throw<OperationCanceledException>().WithMessage("Stopped while listing the photos in *");

            Files().Should().Equal("240517_001.jpg of 240517_001");
        }

        [Test]
        public void APhotoThatCantBeReadIsTriedAgainAtEachUpdate()
        {
            Write("240517_001.jpg", "damaged");
            Write("240517_002.jpg", "10:11:13");
            Update(Photos);

            Files().Should().Equal("240517_001.jpg of 240517_001, unreadable", "240517_002.jpg of 240517_002");
            reporter.Of(MessageType.Warning).Should().Equal($"{PathOf("240517_001.jpg")} can't be read: It isn't a photo.");
            Total.Should().Be("The library has 2 photo files of 2 pictures, 1 that can't be read");

            Update();
            read.Should().Equal("240517_001.jpg");
            reporter.Of(MessageType.Warning).Should().ContainSingle();
            Counts.Should().Be("nothing changed");

            Write("240517_001.jpg", "10:11:12");
            Update();
            Files()[0].Should().Be("240517_001.jpg of 240517_001");
            Pictures()[0].Should().Be("240517_001 10:11:12 -");
            Counts.Should().Be("1 changed");
        }

        [Test]
        public void AReadThatFailsForAMomentIsRepeated()
        {
            Write("240517_001.jpg", "10:11:12");
            var failures = 3;
            beforeRead = _ =>
            {
                if (failures-- > 0) throw new IOException("The network name is no longer available.");
            };

            Update(Photos);

            Files().Should().Equal("240517_001.jpg of 240517_001");
        }

        [Test]
        public void AFolderThatGoesAwayStopsTheUpdateWithWhatWasRead()
        {
            foreach (var number in Enumerable.Range(1, 40)) Write($"240517_{number:000}.jpg", $"10:11:12 {number}");
            var reads = 0;
            beforeRead = _ =>
            {
                if (Interlocked.Increment(ref reads) <= 20) return;
                lock (reporter)
                {
                    SpinWait.SpinUntil(() => read.Count == 20 && !Directory.Exists(Photos) || TryMoveAway(), 5000);
                    throw new IOException("The network path was not found.");
                }
            };

            FluentActions.Invoking(() => Update(Photos)).Should().Throw<DirectoryNotFoundException>().WithMessage($"{Photos} can't be reached anymore. What was read is saved, and the next update goes on from there.");

            Files().Should().OnlyContain(file => !file.Contains("missing") && !file.Contains("unreadable")).And.HaveCountGreaterThan(0).And.HaveCountLessThanOrEqualTo(20);
            FullUpdates().Should().Equal((Photos, null));

            bool TryMoveAway()
            {
                try
                {
                    Directory.Move(Photos, Photos + " away");
                    return true;
                }
                catch (IOException)
                {
                    return false;
                }
            }
        }

        [Test]
        public void APhotoDeletedMeanwhileIsLeftOut()
        {
            Write("240517_001.jpg", "10:11:12");
            Write("240517_002.jpg", "10:11:13");
            beforeRead = path =>
            {
                if (path.EndsWith("001.jpg")) File.Delete(path);
            };

            Update(Photos);

            Files().Should().Equal("240517_002.jpg of 240517_002");
            reporter.Of(MessageType.Warning).Should().BeEmpty();
        }

        [Test]
        public void OnlyOneUpdateRunsAtATime()
        {
            Write("240517_001.jpg", "10:11:12");
            beforeRead = _ => FluentActions.Invoking(() => new LibraryUpdate(new RecordingReporter(), configurations, LibraryPath).Update(new DirectoryInfo(Photos), default))
                .Should().Throw<IOException>().WithMessage("Another update of the library is running. Start this one again when that's done.");

            Update(Photos);

            Files().Should().Equal("240517_001.jpg of 240517_001");
            Directory.GetFiles(Path.GetDirectoryName(LibraryPath)!).Select(Path.GetFileName).Should().Equal("library.db");
        }

        [Test]
        public void RealPhotosAreReadAsTheyAre()
        {
            Directory.CreateDirectory(PathOf("RAW"));
            File.WriteAllBytes(PathOf("240517_001.jpg"), PhotoInfoReaderTest.Jpg(60, 40, null));
            File.WriteAllBytes(PathOf("RAW/240517_001.CR2"), TestRaws.Cr2(TestRaws.Jpeg(120, 80), TestRaws.Jpeg(16, 12), TestRaws.LosslessJpeg(140, 90)));

            new LibraryUpdate(reporter = new RecordingReporter(), configurations, LibraryPath).Update(new DirectoryInfo(Photos), default);

            using var database = LibraryDatabase.Open(LibraryPath);
            var picture = database.Pictures().Should().ContainSingle().Subject;
            (picture.Info.Iso, picture.Info.ShutterSpeed).Should().Be((400, 1 / 250.0));
            database.Files().Select(file => file.Name).Should().BeEquivalentTo("240517_001.jpg", "240517_001.CR2");
        }

        [Test]
        public void TheEndOfAnUpdateTellsTheProblemsOfTheWholeLibrary()
        {
            Write("a/240517_001.jpg", "10:11:12.34 One");
            Write("b/240517_002.jpg", "10:11:13.34 One");
            Update(Photos);

            ToResolve.Should().BeNull();

            Write("a/240517_002.jpg", "10:11:14.34 One other");
            Write("b/Lake.jpg", "10:11:12.34 One again");
            Write("b/Pond.jpg", "10:11:13.34 One again");
            Write("c/240520_001.jpg", "10:11:15.34 One");
            Update();

            ToResolve.Should().Be("Problems: 1 same name, 2 same shot, 1 another day");

            File.Delete(PathOf("b/Lake.jpg"));
            File.Delete(PathOf("a/240517_002.jpg"));
            Update(PathOf("a"));

            ToResolve.Should().Be("Problems: 2 same shot, 1 another day");
        }

        // The folder is the one of the settings
        [Test]
        public void TheRawFolderIsAPartOfItsFolderInTheProblems()
        {
            configurations.RawFolder = "Originals";
            Write("a/Originals/240520_001.CR3", "10:11:15.34 One");
            Write("a/240520_002.jpg", "10:11:16.34 One");
            Update(Photos);

            ToResolve.Should().Be("Problems: 1 another day");
        }
    }
}
