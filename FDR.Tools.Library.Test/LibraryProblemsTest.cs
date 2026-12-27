using System;
using System.Globalization;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    [Platform("Win")]
    public class LibraryProblemsTest : TempFolderTestBase
    {
        private const string Camera = "Canon EOS R5";

        private static readonly JpgAndRawFolders Folders = new("", "RAW");

        private LibraryDatabase database = null!;

        private string LibraryPath => Path.Combine(tempFolderPath, "library.db");

        public override void SetUp()
        {
            base.SetUp();
            database = LibraryDatabase.Open(LibraryPath);
            database.InTransaction(() => database.AddRoot("<library>/Photos"));
        }

        [TearDown]
        public void CloseTheLibrary() => database.Dispose();

        private static DateTime? TimeOf(string? time) => time == null ? null : DateTime.Parse(time.Length > 13 ? time : "2024-05-17T" + time, CultureInfo.InvariantCulture);

        // A picture with its files as "folder/name", with what's special about each after a "|": its own time, "#" and its hash,
        // "size" and its size, "modified" or "missing" and the day
        private void Add(string id, string? time, params string[] files) => AddWith(id, new PhotoInfo() { Captured = TimeOf(time), Camera = Camera, Width = 6000, Height = 4000 }, files);

        private void AddWith(string id, PhotoInfo info, params string[] files) => database.InTransaction(() =>
        {
            database.Save(new LibraryPicture(id) { Info = info });
            foreach (var parts in files.Select(file => file.Split('|')))
            {
                var above = parts[0].LastIndexOf('/');
                var file = new LibraryFile() { PictureID = id, RootID = 1, Folder = above < 0 ? "" : parts[0][..above], Name = parts[0][(above + 1)..], Size = 1000 };
                foreach (var special in parts.Skip(1))
                    if (special.StartsWith('#')) file.Hash = special;
                    else if (special.StartsWith("size ")) file.Size = long.Parse(special[5..], CultureInfo.InvariantCulture);
                    else if (special.StartsWith("modified ")) file.Modified = DateTime.Parse(special[9..], CultureInfo.InvariantCulture);
                    else if (special.StartsWith("missing ")) file.MissingSince = DateTime.Parse(special[8..], CultureInfo.InvariantCulture);
                    else file.Captured = TimeOf(special);
                database.Save(file);
            }
        });

        private LibraryProblems Problems(JpgAndRawFolders? folders = null) => LibraryProblems.Read(LibraryPath, folders ?? Folders)!;

        private static string TextOf(ProblemShot shot) =>
            $"{shot.BaseName} {shot.Captured?.ToString("HH:mm:ss.FF", CultureInfo.InvariantCulture) ?? "-"}: {string.Join(", ", shot.Files.Select(file => (file.Folder.Path.Length > 0 ? file.Folder.Path + "/" : "") + file.Name))}";

        private string[][] SameNames => Problems().SameName.Select(one => one.Shots.Select(TextOf).ToArray()).ToArray();

        private string[][] SameShots => Problems().SameShot.Select(one => one.Names.Select(TextOf).Prepend(one.AreExactCopies ? "exact copies" : "same time").ToArray()).ToArray();

        // Each folder with its photos' names
        private string[][] OtherDays(JpgAndRawFolders? folders = null) => Problems(folders).AnotherDay.Select(one => one.Pictures.Select(picture => picture.BaseName).Prepend(one.Folder.Path).ToArray()).ToArray();

        [Test]
        public void WithoutALibraryThereAreNone()
        {
            LibraryProblems.Read(Path.Combine(tempFolderPath, "place", "library.db"), Folders).Should().BeNull();

            Directory.Exists(Path.Combine(tempFolderPath, "place")).Should().BeFalse();
        }

        [Test]
        public void ALibraryWithoutAnyHasNoCases()
        {
            Problems().HasPhotos.Should().BeFalse();
            Add("240517_001", "10:11:12.34", "2024/RAW/240517_001.CR3", "2024/240517_001.jpg", "2024/240517_001c.jpg");
            Add("240517_002", "10:11:12.84", "2024/RAW/240517_002.CR3", "2024/240517_002.jpg");

            var problems = Problems();

            problems.HasPhotos.Should().BeTrue();
            problems.Roots.Should().Equal("<library>/Photos");
            Enum.GetValues<LibraryProblemType>().Should().AllSatisfy(type => problems.CountOf(type).Should().Be(0));
        }

        // Its RAW first, as it has the best place, and never the phone's HEIC
        [TestCase("a/240517_001.jpg b/240517_001.CR3", "240517_001.CR3")]
        [TestCase("a/240517_001.heic b/240517_001c.jpg", "240517_001c.jpg")]
        [TestCase("a/240517_001.heic", null)]
        public void AShotIsShownByItsBestFile(string files, string? shown)
        {
            Add("240517_001", "10:11:12.34", files.Split(' '));
            Add("240517_002", "10:11:12.34", "a/240517_002.jpg");

            Problems().SameShot.Single().Names[0].Shown?.Name.Should().Be(shown);
        }

        // Its RAW's picture has other colors, which don't look like a copy
        [Test]
        public void ExactCopiesAreShownByTheSameFile()
        {
            Add("240517_001", "10:11:12.34", "RAW/240517_001.CR3|#raw", "240517_001.jpg|#old", "print/240517_001p.jpg|#same");
            Add("Lake", "10:11:12.34", "Lake.jpg|#same");

            var copies = Problems().SameShot.Single();

            copies.Names.Select(name => name.Shown?.Name).Should().Equal("240517_001p.jpg", "Lake.jpg");
            copies.Names[0].Files.Select(file => file.Name).Should().Equal("240517_001p.jpg", "240517_001.CR3", "240517_001.jpg");
        }

        [Test]
        public void AFileHasTheVersionOfTheLastUpdate()
        {
            var modified = new DateTime(2024, 5, 18, 8, 0, 0, DateTimeKind.Utc);
            var folder = new PictureFolder("<library>/Photos", "2024");

            new ProblemFile(1, folder, "240517_001.jpg", 1000, modified).Version.Should().Be(LibraryPhoto.VersionOf(1000, modified));
            new ProblemFile(1, folder, "240517_001.jpg", null, modified).Version.Should().BeNull();
            Add("240517_001", "10:11:12.34", "a/240517_001.jpg|modified 2024-05-18", "b/240517_001.jpg|10:12:00.10|size 2000|modified 2024-05-19");
            Problems().SameName.Single().Shots.Select(shot => shot.Files.Single().Version).Should().Equal(LibraryPhoto.VersionOf(1000, new DateTime(2024, 5, 18)), LibraryPhoto.VersionOf(2000, new DateTime(2024, 5, 19)));
        }

        [Test]
        public void ADamagedLibrarySaysSo()
        {
            database.Dispose();
            TestFastStone.Execute(LibraryPath, "drop table file");

            FluentActions.Invoking(() => Problems()).Should().Throw<InvalidDataException>().WithMessage($"The library {LibraryPath} can't be read: *no such table*");
        }

        [Test]
        public void EachTypeHasItsOwnCount()
        {
            Add("240517_001", "10:11:12.34", "a/240517_001.jpg", "b/240517_001.jpg|10:12:00.10");
            foreach (var number in Enumerable.Range(1, 2)) Add($"Lake {number}", $"11:0{number}:00.10", $"Lake {number}.jpg");
            foreach (var number in Enumerable.Range(1, 2)) Add($"Pond {number}", $"11:0{number}:00.10", $"Pond {number}.jpg");
            foreach (var number in Enumerable.Range(1, 3)) Add($"240520_{number}", $"12:0{number}:00.10", $"day {number}/240520_{number}.jpg");
            foreach (var number in Enumerable.Range(1, 4)) Add($"240517_10{number}", $"13:0{number}:00.10", $"gone {number}/240517_10{number}.jpg|missing 2026-12-27");

            var problems = Problems();

            Enum.GetValues<LibraryProblemType>().Select(problems.CountOf).Should().Equal(1, 2, 3, 4);
        }

        [Test]
        public void TheShotsOfABaseNameAreInTheOrderOfTheirTimesWithTheirFiles()
        {
            Add("240517_012", "05:20:15.72", "b/RAW/240517_012.CR3", "b/240517_012c.jpg", "b/240517_012.jpg", "a/240517_012.jpg|05:20:11.4", "a/240517_012c.jpg|05:20:11.4", "c/240517_012.jpg|05:30:00");
            Add("240517_013", "05:21:00.10", "b/240517_013.jpg");

            SameNames.Should().BeEquivalentTo([
                (string[])["240517_012 05:20:11.4: a/240517_012.jpg, a/240517_012c.jpg", "240517_012 05:20:15.72: b/RAW/240517_012.CR3, b/240517_012.jpg, b/240517_012c.jpg", "240517_012 05:30:00: c/240517_012.jpg"]], options => options.WithStrictOrdering());
        }

        [Test]
        public void TheCasesOfTheSameNameAreInTheOrderOfTheNames()
        {
            foreach (var name in new[] { "Pond", "lake", "Hill" }) Add(name, "10:11:12.34", $"a/{name}.jpg", $"b/{name}.jpg|10:30:00.10");

            Problems().SameName.Select(one => one.BaseName).Should().Equal("Hill", "lake", "Pond");
        }

        // A drone's JPG is often a second later than its RAW, and a JPG saved by another program has no fraction
        [TestCase("10:11:12", "10:11:13")]
        [TestCase("10:11:12.34", "10:11:12")]
        [TestCase("10:11:12", "10:11:12.34")]
        public void ATimeWithoutTheFractionIsOfTheSameShot(string raw, string jpg)
        {
            Add("240517_001", raw, "240517_001.DNG", $"240517_001.jpg|{jpg}");

            SameNames.Should().BeEmpty();
        }

        // Of the files with other times than the picture's: the second is up to one second from the first, the third isn't
        [Test]
        public void TimesWithoutAFractionAreComparedWithTheFirstOne()
        {
            Add("240517_001", "05:00:00", "a/240517_001.jpg", "b/240517_001.jpg|10:00:00", "c/240517_001.jpg|10:00:01", "d/240517_001.jpg|10:00:02");

            SameNames.Should().BeEquivalentTo([(string[])["240517_001 05:00:00: a/240517_001.jpg", "240517_001 10:00:00: b/240517_001.jpg, c/240517_001.jpg", "240517_001 10:00:02: d/240517_001.jpg"]], options => options.WithStrictOrdering());
        }

        // The JPG without it comes first by its time
        [Test]
        public void AnotherShotHasItsFractionToo()
        {
            Add("240517_001", "05:00:00.10", "a/240517_001.jpg", "b/240517_001.jpg|10:00:00", "b/240517_001.CR3|10:00:00.34", "c/240517_001.jpg|10:00:00.84");

            SameNames.Single().Should().Equal("240517_001 05:00:00.1: a/240517_001.jpg", "240517_001 10:00:00.34: b/240517_001.CR3, b/240517_001.jpg", "240517_001 10:00:00.84: c/240517_001.jpg");
        }

        // The picture's time is from the RAW that's gone
        [Test]
        public void MissingFilesAreOfNoShot()
        {
            Add("240517_001", "10:11:12.34", "a/240517_001.CR3|missing 2026-12-27", "b/240517_001.jpg|10:30:00.10");
            Add("240517_002", "10:12:12.34", "a/240517_002.CR3|missing 2026-12-27", "b/240517_002.jpg|10:12:12", "c/240517_002.jpg|10:12:13");
            Add("Lake", "10:30:00.10", "Lake.jpg|missing 2026-12-27|#1");
            Add("Pond", "10:30:00.10", "Pond.jpg|missing 2026-12-27|#1");

            SameNames.Should().BeEmpty();
            SameShots.Should().BeEmpty();
        }

        [Test]
        public void AFileWithoutATimeIsOfThePicturesShot()
        {
            Add("240517_001", null, "a/240517_001.jpg", "b/240517_001.jpg");
            Add("240517_002", null, "a/240517_002.jpg", "b/240517_002.jpg|10:11:12.34");

            SameNames.Should().BeEmpty();
        }

        [Test]
        public void TheSameTimeOfTheSameCameraIsTheSameShot()
        {
            Add("Lake at dawn", "05:12:08.34", "Calendar/Lake at dawn.jpg");
            Add("240517_001", "05:12:08.34", "2024/RAW/240517_001.CR3", "2024/240517_001.jpg");
            Add("240517_002", "05:12:08.84", "2024/240517_002.jpg");

            SameShots.Should().BeEquivalentTo([(string[])["same time", "240517_001 05:12:08.34: 2024/RAW/240517_001.CR3, 2024/240517_001.jpg", "Lake at dawn 05:12:08.34: Calendar/Lake at dawn.jpg"]], options => options.WithStrictOrdering());
        }

        // A phone writes thousandths, and another program may keep two of them
        [Test]
        public void TheTimeCountsToTheHundredth()
        {
            Add("Lake", "05:12:08.345", "Lake.jpg");
            Add("Pond", "05:12:08.34", "Pond.jpg");
            Add("Hill", "05:12:08.35", "Hill.jpg");

            SameShots.Single().Skip(1).Select(shot => shot.Split(' ')[0]).Should().Equal("Lake", "Pond");
        }

        [Test]
        public void WithoutAFractionTheTimeIsNotEnough()
        {
            Add("240517_001", "05:12:08", "240517_001.jpg");
            Add("240517_002", "05:12:08", "240517_002.jpg");

            SameShots.Should().BeEmpty();
        }

        // The JPG saved by another program lost the fraction, its RAW has it
        [Test]
        public void AFractionInOneOfThePicturesFilesIsEnough()
        {
            Add("240517_001", "05:12:08.34", "RAW/240517_001.CR3|missing 2026-12-27", "240517_001.jpg|05:12:08");
            Add("Lake", "05:12:08.34", "Lake.jpg");

            SameShots.Should().HaveCount(1);
        }

        [Test]
        public void AnotherCameraOrAnUnknownOneIsNotTheSameShot()
        {
            Add("Lake", "05:12:08.34", "Lake.jpg");
            AddWith("Pond", new PhotoInfo() { Captured = TimeOf("05:12:08.34"), Camera = "Canon EOS 6D" }, "Pond.jpg");
            AddWith("Hill", new PhotoInfo() { Captured = TimeOf("05:12:08.34") }, "Hill.jpg");
            AddWith("Tree", new PhotoInfo() { Captured = TimeOf("05:12:08.34") }, "Tree.jpg");

            SameShots.Should().BeEmpty();
        }

        // It has the time of its first photo
        [Test]
        public void APanoramaIsNotItsFirstPhoto()
        {
            Add("240517_001", "05:12:08.34", "240517_001.jpg");
            Add("240517_001-005p", "05:12:08.34", "240517_001-005p.jpg");
            AddWith("Lake", new PhotoInfo() { Captured = TimeOf("05:12:08.34"), Camera = Camera, Width = 9000, Height = 4000 }, "Lake.jpg");
            AddWith("Tower", new PhotoInfo() { Captured = TimeOf("05:12:08.34"), Camera = Camera, Width = 4000, Height = 9000 }, "Tower.jpg");

            SameShots.Should().BeEmpty();
        }

        [Test]
        public void TheSameContentIsTheSameShotWithoutATimeToo()
        {
            AddWith("Pond", new PhotoInfo(), "b/Pond.jpg|#1");
            AddWith("Lake", new PhotoInfo(), "a/Lake.jpg|#1", "a/Lake c.jpg|#2");
            AddWith("Hill", new PhotoInfo(), "a/Hill.jpg|#3", "b/Hill.jpg|#3");
            AddWith("Tree", new PhotoInfo(), "a/Tree.jpg");
            AddWith("Rock", new PhotoInfo(), "a/Rock.jpg");

            SameShots.Should().BeEquivalentTo([(string[])["exact copies", "Lake -: a/Lake.jpg, a/Lake c.jpg", "Pond -: b/Pond.jpg"]], options => options.WithStrictOrdering());
        }

        // A recipe saved into a RAW isn't in the hash
        [Test]
        public void ExactCopiesHaveTheSameSizeToo()
        {
            Add("240517_001", "05:12:08.34", "240517_001.CR3|#1|size 2000");
            Add("240517_002", "05:12:08.34", "240517_002.CR3|#1");

            SameShots.Single()[0].Should().Be("same time");
        }

        [Test]
        public void ThreeNamesOfOneShotAreOneCaseAndNotAllExactCopies()
        {
            Add("A", "05:12:08.34", "A.jpg|#1");
            Add("B", "05:12:08.34", "B.jpg|#1");
            Add("C", "05:12:08.34", "C.jpg|#2");
            Add("D", null, "D.jpg|#2");

            SameShots.Should().BeEquivalentTo([(string[])["same time", "A 05:12:08.34: A.jpg", "B 05:12:08.34: B.jpg", "C 05:12:08.34: C.jpg", "D -: D.jpg"]], options => options.WithStrictOrdering());
        }

        // Whichever of them is found first
        [Test]
        public void NamesTiedByTheirContentAndByTheirTimeAreOneCase()
        {
            Add("A", "05:12:08.34", "A.jpg");
            Add("B", "05:12:08.34", "B.jpg|#1");
            Add("C", null, "C.jpg|#1");
            Add("D", "05:12:08.34", "D.jpg");

            Problems().SameShot.Single().Names.Select(name => name.BaseName).Should().Equal("A", "B", "C", "D");
        }

        // Its JPG has another photo's number: its RAW tells which
        [Test]
        public void OnlyTheFilesOfTheShotAreInACase()
        {
            Add("240517_001", "05:12:08.34", "RAW/240517_001.CR3", "240517_001.jpg|05:12:09.10");
            Add("240517_002", "05:12:09.10", "RAW/240517_002.CR3");

            SameShots.Should().BeEquivalentTo([(string[])["same time", "240517_001 05:12:09.1: 240517_001.jpg", "240517_002 05:12:09.1: RAW/240517_002.CR3"]], options => options.WithStrictOrdering());
        }

        [Test]
        public void TheCasesOfTheSameShotAreInTheOrderOfTheirTimes()
        {
            foreach (var (name, time) in new[] { ("A", "07:00:00.10"), ("B", "06:00:00.10"), ("C", "08:00:00.10") })
                foreach (var copy in Enumerable.Range(1, 2)) Add(name + copy, time, $"{name}{copy}.jpg");

            Problems().SameShot.Select(one => one.Names[0].BaseName).Should().Equal("B1", "A1", "C1");
        }

        [TestCase("2024-05-17T00:00:01", false)]
        [TestCase("2024-05-17T23:59:59", false)]
        [TestCase("2024-05-18T05:59:59", false, Description = "The hours after midnight belong to the evening")]
        [TestCase("2024-05-18T06:00:00", true)]
        [TestCase("2024-05-16T23:59:59", true)]
        [TestCase("2024-05-16T02:00:00", true)]
        [TestCase("2024-05-19T02:00:00", true)]
        [TestCase("2014-05-17T10:00:00", true)]
        public void TheDayInTheNameHasToBeTheShootings(string time, bool isListed)
        {
            Add("240517_001", time, "240517_001.jpg");

            OtherDays().Should().HaveCount(isListed ? 1 : 0);
        }

        [Test]
        public void OnlyADayInTheNameAndAKnownCameraAndTimeCount()
        {
            Add("Lake", "10:11:12.34", "Lake.jpg");
            Add("240600_001", "10:11:12.34", "240600_001.jpg");
            Add("99991231_001", "10:11:13.34", "99991231_001.jpg|missing 2026-12-27");
            AddWith("240520_001", new PhotoInfo() { Captured = TimeOf("10:11:14.34") }, "240520_001.jpg");
            Add("240520_002", null, "240520_002.jpg");

            OtherDays().Should().BeEmpty();
        }

        [Test]
        public void ACaseIsAFolderOfPhotosWithItsDays()
        {
            Add("240519_002", "2024-05-18T18:00:00.1", "2024/Lake/RAW/240519_002.CR3", "2024/Lake/240519_002.jpg", "2024/Best/240519_002c.jpg");
            Add("240518_001", "2024-05-17T18:11:00.1", "2024/Lake/raw/240518_001.CR3");
            Add("240518_003", "2024-05-17T21:35:00.1", "2024/Lake/240518_003.jpg", "2024/Best/240518_003c.jpg");
            Add("240518_004", "2024-05-18T21:35:00.1", "2024/Lake/240518_004.jpg");
            Add("240518_005", "2024-05-17T10:00:00.1", "RAW/240518_005.CR3");

            var problems = Problems();

            problems.AnotherDay.Select(one => (one.Folder, one.FirstNamed, one.LastNamed, one.FirstCaptured, one.LastCaptured, string.Join(" ", one.Pictures.Select(picture => picture.BaseName)))).Should().Equal(
                (new PictureFolder("<library>/Photos", ""), new DateOnly(2024, 5, 18), new DateOnly(2024, 5, 18), TimeOf("10:00:00.1")!.Value, TimeOf("10:00:00.1")!.Value, "240518_005"),
                (new PictureFolder("<library>/Photos", "2024/Lake"), new DateOnly(2024, 5, 18), new DateOnly(2024, 5, 19), TimeOf("18:11:00.1")!.Value, TimeOf("2024-05-18T18:00:00.1")!.Value, "240518_001 240518_003 240519_002"));
        }

        [TestCase("", "RAW", "a", "a", "a/JPG")]
        [TestCase("JPG", "RAW", "a", "a", "a")]
        [TestCase("JPG", "", "a", "a/RAW", "a")]
        [TestCase("", "", "a", "a/RAW", "a/JPG")]
        public void TheRawAndTheJpgFolderArePartsOfTheirFolder(string jpgFolder, string rawFolder, params string[] expected)
        {
            Add("240518_001", "10:11:12.1", "a/240518_001.jpg");
            Add("240518_002", "10:11:12.2", "a/RAW/240518_002.CR3");
            Add("240518_003", "10:11:12.3", "a/JPG/240518_003.jpg");

            var folders = OtherDays(new JpgAndRawFolders(jpgFolder, rawFolder)).SelectMany(one => one.Skip(1).Select(name => (Name: name, Folder: one[0]))).OrderBy(one => one.Name).Select(one => one.Folder);

            folders.Should().Equal(expected);
        }

        // The JPG with another photo's number doesn't tell the day
        [Test]
        public void TheDayIsTheOneOfThePicturesOwnShot()
        {
            Add("240517_001", "10:11:12.34", "RAW/240517_001.CR3", "240517_001.jpg|2024-05-12T10:11:12.34");

            OtherDays().Should().BeEmpty();
            SameNames.Should().HaveCount(1);
        }

        [Test]
        public void MissingFilesAreByFolderWithTheTimesTheyWereFoundMissing()
        {
            Add("240517_002", "10:11:12.34", "2024/Lake/240517_002.jpg|missing 2026-12-27", "2024/Lake/RAW/240517_002.CR3|missing 2026-12-26");
            Add("240517_001", "10:11:13.34", "2024/Lake/240517_001.jpg|missing 2026-12-20", "2024/Lake/RAW/240517_001.CR3");

            Problems().MissingFiles.Select(one => (one.Folder.Path, one.First, one.Last, string.Join(" ", one.Files.Select(file => file.Name)))).Should().Equal(
                ("2024/Lake", new DateTime(2026, 12, 20), new DateTime(2026, 12, 27), "240517_001.jpg 240517_002.jpg"),
                ("2024/Lake/RAW", new DateTime(2026, 12, 26), new DateTime(2026, 12, 26), "240517_002.CR3"));
        }

        [Test]
        public void EachRootHasItsOwnFolders()
        {
            database.InTransaction(() =>
            {
                var other = database.AddRoot("<library>/Phone");
                database.Save(new LibraryPicture("IMG_0001"));
                foreach (var root in new[] { 1, other.ID }) database.Save(new LibraryFile() { PictureID = "IMG_0001", RootID = root, Folder = "2024", Name = "IMG_0001.jpg", MissingSince = new DateTime(2026, 12, 27) });
            });

            Problems().MissingFiles.Select(one => one.Folder).Should().Equal(new PictureFolder("<library>/Phone", "2024"), new PictureFolder("<library>/Photos", "2024"));
        }

        [Test]
        public void TheFilesHaveTheirNumbersInTheLibrary()
        {
            Add("Lake", "05:12:08.34", "Lake.jpg");
            Add("Pond", "05:12:08.34", "Pond.jpg");

            var ids = database.Files().ToDictionary(file => file.Name, file => file.ID);

            Problems().SameShot.Single().Names.SelectMany(name => name.Files).ToDictionary(file => file.Name, file => file.ID).Should().Equal(ids);
        }

        [Test]
        public void TheCacheReadsThemAgainOnlyAfterAChangeOrWithOtherFolders()
        {
            var cache = new LibraryCache();
            Add("240518_001", "10:11:12.1", "a/RAW/240518_001.CR3");
            database.Dispose();
            var first = cache.LoadProblems(LibraryPath, Folders);

            cache.LoadProblems(LibraryPath, Folders).Should().BeSameAs(first);
            cache.LoadProblems(LibraryPath, new JpgAndRawFolders("", ""))!.AnotherDay.Single().Folder.Path.Should().Be("a/RAW");
            cache.LoadProblems(LibraryPath, new JpgAndRawFolders("RAW", ""))!.AnotherDay.Single().Folder.Path.Should().Be("a");
            TestFastStone.Execute(LibraryPath, "delete from file");
            cache.LoadProblems(LibraryPath, new JpgAndRawFolders("RAW", ""))!.HasPhotos.Should().BeFalse();
        }
    }
}
