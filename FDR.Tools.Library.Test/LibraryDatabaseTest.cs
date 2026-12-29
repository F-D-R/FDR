using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using Microsoft.Data.Sqlite;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    [Platform("Win")]
    public class LibraryDatabaseTest : TempFolderTestBase
    {
        private string LibraryPath => Path.Combine(tempFolderPath, "place", "library.db");

        private static readonly PhotoInfo WholeInfo = new()
        {
            Captured = new DateTime(2024, 5, 17, 10, 11, 12, 340), TimeZone = "+02:00", Camera = "Canon EOS R5", Lens = "RF100-500mm F4.5-7.1 L IS USM", Iso = 400, Aperture = 5.6, ShutterSpeed = 1 / 2000.0, FocalLength = 500,
            ExposureCompensation = -0.67, FocusDistance = 12.5, Latitude = -10.5002778, Longitude = 10.5025, Altitude = 123.4, Width = 8192, Height = 5464
        };

        private static LibraryFile NewFile(string pictureID, long rootID, string folder, string name) => new() { PictureID = pictureID, RootID = rootID, Folder = folder, Name = name };

        [Test]
        public void ANewOneIsMadeWithItsTablesAndEnglish()
        {
            using (var database = LibraryDatabase.Open(LibraryPath)) database.Roots().Should().BeEmpty();

            TestFastStone.Scalar(LibraryPath, "pragma user_version").Should().Be(3L);
            TestFastStone.Scalar(LibraryPath, "select group_concat(name, ' ') from (select name from sqlite_master where type = 'table' order by name)").Should().Be("file info keyword language picture root");
            TestFastStone.Scalar(LibraryPath, "select code || name || position || is_deleted from language").Should().Be("enEnglish10");
        }

        [Test]
        public void WhatIsSavedIsReadBack()
        {
            using (var database = LibraryDatabase.Open(LibraryPath))
                database.InTransaction(() =>
                {
                    var root = database.AddRoot("<library>/Photos");
                    database.Save(new LibraryPicture("240517_001") { Info = WholeInfo });
                    database.Save(new LibraryPicture("Family"));
                    var file = NewFile("240517_001", root.ID, "2024/RAW", "240517_001.CR3");
                    (file.Size, file.Modified, file.Hash, file.Width, file.Height, file.Orientation) = (50_000_000_000, new DateTime(2024, 5, 18, 6, 0, 0, 123), "hash==", 5464, 8192, 8);
                    (file.Captured, file.Error, file.MissingSince) = (new DateTime(2024, 5, 19), "damaged", new DateTime(2026, 1, 2, 3, 4, 5));
                    database.Save(file);
                    file.ID.Should().BeGreaterThan(0);
                    database.Save(NewFile("Family", root.ID, "", "Family.jpg"));
                });

            using var again = LibraryDatabase.Open(LibraryPath);
            again.Roots().Should().Equal(new LibraryRoot(1, "<library>/Photos"));
            again.Pictures().Select(picture => (picture.ID, picture.Info)).Should().BeEquivalentTo([("240517_001", WholeInfo), ("Family", new PhotoInfo())]);
            var files = again.Files().ToList();
            files[0].Should().BeEquivalentTo(new LibraryFile()
            {
                ID = 1, PictureID = "240517_001", RootID = 1, Folder = "2024/RAW", Name = "240517_001.CR3", Size = 50_000_000_000, Modified = new DateTime(2024, 5, 18, 6, 0, 0, 123), Hash = "hash==",
                Width = 5464, Height = 8192, Orientation = 8, Captured = new DateTime(2024, 5, 19), Error = "damaged", MissingSince = new DateTime(2026, 1, 2, 3, 4, 5)
            });
            files[1].Should().BeEquivalentTo(new LibraryFile() { ID = 2, PictureID = "Family", RootID = 1, Folder = "", Name = "Family.jpg" });
        }

        [Test]
        public void WhatIsntKnownIsNullNotEmpty()
        {
            using (var database = LibraryDatabase.Open(LibraryPath)) database.InTransaction(() => database.Save(new LibraryPicture("Family")));

            TestFastStone.Scalar(LibraryPath, "select count(*) from picture where captured is null and camera is null and iso is null and latitude is null and width is null and title_en is null").Should().Be(1L);
        }

        [Test]
        public void ALaterFullUpdateTakesThePlaceOfTheEarlierOne()
        {
            using var database = LibraryDatabase.Open(LibraryPath);
            database.InTransaction(() =>
            {
                var (one, other) = (database.AddRoot("<library>/One"), database.AddRoot("<library>/Other"));
                database.SaveFullUpdate(one, new DateTime(2026, 12, 27, 20, 40, 5));
                database.SaveFullUpdate(other, new DateTime(2026, 12, 28));
                database.SaveFullUpdate(one, new DateTime(2026, 12, 29));
            });

            database.Roots().Select(root => root.LastFullUpdate).Should().Equal(new DateTime(2026, 12, 29), new DateTime(2026, 12, 28));
        }

        [Test]
        public void AFileHasAPictureAndAPlaceOfItsOwn()
        {
            using var database = LibraryDatabase.Open(LibraryPath);
            var root = 0L;
            database.InTransaction(() =>
            {
                root = database.AddRoot("a").ID;
                database.Save(new LibraryPicture("one"));
                database.Save(NewFile("ONE", root, "", "one.jpg"));
            });

            FluentActions.Invoking(() => database.InTransaction(() => database.Save(NewFile("two", root, "", "two.jpg")))).Should().Throw<SqliteException>().WithMessage("*FOREIGN KEY*");
            FluentActions.Invoking(() => database.InTransaction(() => database.Save(NewFile("one", root, "", "one.jpg")))).Should().Throw<SqliteException>().WithMessage("*UNIQUE*");
            FluentActions.Invoking(() => database.InTransaction(() => database.Delete(new LibraryPicture("one")))).Should().Throw<SqliteException>().WithMessage("*FOREIGN KEY*");
        }

        [Test]
        public void ASaveThatFailsSavesNothing()
        {
            using var database = LibraryDatabase.Open(LibraryPath);

            FluentActions.Invoking(() => database.InTransaction(() =>
            {
                database.Save(new LibraryPicture("240517_001"));
                throw new IOException("the disk is full");
            })).Should().Throw<IOException>();

            database.Pictures().Should().BeEmpty();
        }

        [Test]
        public void SavingAgainLeavesTheTexts()
        {
            using var database = LibraryDatabase.Open(LibraryPath);
            var picture = new LibraryPicture("240517_001") { Info = WholeInfo };
            LibraryFile file = null!;
            database.InTransaction(() =>
            {
                database.Save(picture);
                database.Save(file = NewFile("240517_001", database.AddRoot("a").ID, "", "240517_001.jpg"));
            });
            TestFastStone.Execute(LibraryPath, "update picture set title_en = 'Heron'; update file set title_en = 'Heron, cropped'");

            picture.Info = new PhotoInfo() { Iso = 100 };
            file.Size = 5;
            database.InTransaction(() =>
            {
                database.Save(picture);
                database.Save(file);
            });

            TestFastStone.Scalar(LibraryPath, "select title_en || iso || coalesce(camera, '-') from picture").Should().Be("Heron100-");
            TestFastStone.Scalar(LibraryPath, "select title_en || size from file").Should().Be("Heron, cropped5");
            database.HasTexts(picture).Should().BeTrue();
            database.HasTexts(file).Should().BeTrue();
        }

        [Test]
        public void TheTextsOfEveryLanguageCount()
        {
            using (LibraryDatabase.Open(LibraryPath)) { }
            TestFastStone.Execute(LibraryPath, """
                insert into language values ('hu', 'magyar', 2, 1);
                alter table picture add title_hu text; alter table picture add description_hu text; alter table picture add location_hu text; alter table picture add keywords_hu text;
                alter table file add title_hu text; alter table file add description_hu text; alter table file add location_hu text; alter table file add keywords_hu text;
                insert into picture (id, keywords_hu, title_en) values ('one', 'gem', null), ('two', null, 'Stork'), ('none', null, null);
                """);
            using var database = LibraryDatabase.Open(LibraryPath);
            LibraryPicture one = new("one"), two = new("two"), none = new("none");

            new[] { one, two, none }.Select(database.HasTexts).Should().Equal(true, true, false);
            database.HaveTheSameTexts(one, none).Should().BeFalse();
            database.InTransaction(() => database.CopyTexts([(one, two), (two, one), (two, none)]));

            TestFastStone.Scalar(LibraryPath, "select group_concat(id || ':' || coalesce(keywords_hu, '-') || coalesce(title_en, '-'), ' ') from (select * from picture order by id)").Should().Be("none:-Stork one:-Stork two:gem-");
            database.HaveTheSameTexts(one, none).Should().BeTrue();
        }

        [Test]
        public void ARootsFilesGoIntoTheOneAboveIt()
        {
            using var database = LibraryDatabase.Open(LibraryPath);
            database.InTransaction(() =>
            {
                var root = database.AddRoot("a/2024");
                database.Save(new LibraryPicture("one"));
                database.Save(NewFile("one", root.ID, "", "one.jpg"));
                database.Save(NewFile("one", root.ID, "day/RAW", "one.CR3"));
                database.MoveRoot(root, database.AddRoot("a"), "2024");
            });

            database.Roots().Select(root => root.Path).Should().Equal("a");
            database.Files().Select(file => (file.RootID, file.Folder)).Should().Equal((2, "2024"), (2, "2024/day/RAW"));
        }

        private const string AllTables = "select group_concat(sql, ';') from (select sql from sqlite_master where sql is not null order by type, name)";

        // A library as the version before the languages' names made it
        private void MakeOneOfVersion1()
        {
            using (var database = LibraryDatabase.Open(LibraryPath))
                database.InTransaction(() =>
                {
                    database.Save(new LibraryPicture("240517_001") { Info = WholeInfo });
                    database.Save(NewFile("240517_001", database.AddRoot("a").ID, "", "240517_001.jpg"));
                });
            TestFastStone.Execute(LibraryPath, "drop table keyword; drop table language; create table language (code text primary key, position integer not null); insert into language values ('en', 1); update picture set title_en = 'Heron'; pragma user_version = 1");
        }

        // Opened by an update, or by a page
        [TestCase(false)]
        [TestCase(true)]
        public void AnEarlierVersionsIsConvertedWithWhatItHas(bool isOnlyRead)
        {
            using (LibraryDatabase.Open(LibraryPath)) { }
            var tables = TestFastStone.Scalar(LibraryPath, AllTables);
            File.Delete(LibraryPath);
            MakeOneOfVersion1();

            using var database = isOnlyRead ? LibraryDatabase.OpenToRead(LibraryPath)! : LibraryDatabase.Open(LibraryPath);

            TestFastStone.Scalar(LibraryPath, "pragma user_version").Should().Be(3L);
            TestFastStone.Scalar(LibraryPath, AllTables).Should().Be(tables);
            database.Languages().Should().Equal(new LibraryLanguage("en", "English"));
            database.Pictures().Single().Info.Should().Be(WholeInfo);
            database.Files().Single().Name.Should().Be("240517_001.jpg");
            TestFastStone.Scalar(LibraryPath, "select title_en from picture").Should().Be("Heron");
        }

        // As a new one that got the same languages
        [Test]
        public void TheVersionBeforeTheKeywordsListGetsItInItsLanguages()
        {
            LibraryLanguage[] languages = [new("hu", "magyar"), new("en", "English"), new("de", "Deutsch", true)];
            using (var made = LibraryDatabase.Open(LibraryPath)) made.InTransaction(() => made.Save(languages));
            var tables = TestFastStone.Scalar(LibraryPath, AllTables);
            TestFastStone.Execute(LibraryPath, "drop table keyword; pragma user_version = 2");

            using var database = LibraryDatabase.OpenToRead(LibraryPath)!;

            TestFastStone.Scalar(LibraryPath, "pragma user_version").Should().Be(3L);
            TestFastStone.Scalar(LibraryPath, AllTables).Should().Be(tables);
            database.Languages().Should().Equal(languages);
            database.Keywords().Should().BeEmpty();
        }

        [Test]
        public void OnlyThePicturesWithKeywordsInTheLanguagesAskedForAreRead()
        {
            LibraryLanguage english = new("en", "English"), hungarian = new("hu", "magyar"), german = new("de", "Deutsch", true);
            using var database = LibraryDatabase.Open(LibraryPath);
            database.InTransaction(() =>
            {
                database.Save([english, hungarian, german]);
                foreach (var id in new[] { "in both", "in one", "in the other", "with a title", "without texts" }) database.Save(new LibraryPicture(id) { Info = WholeInfo });
                database.SaveText("in both", "keywords_en", "bird, animal");
                database.SaveText("in both", "keywords_hu", "madár");
                database.SaveText("in one", "keywords_hu", "tenger");
                database.SaveText("in the other", "keywords_de", "Vogel");
                database.SaveText("with a title", "title_en", "Heron");
            });

            string[] Read(params LibraryLanguage[] languages) => database.PicturesWithKeywords(languages).Select(picture => $"{picture.PictureID}: {string.Join(" + ", picture.Keywords)}").Order().ToArray();

            Read(english, hungarian).Should().Equal("in both: bird, animal + madár", "in one: tenger");
            Read(german).Should().Equal("in the other: Vogel");
            Read().Should().BeEmpty();
        }

        // In the middle of the first step, or of the second one after the first worked
        [TestCase("alter table language rename column position to something")]
        [TestCase("create table keyword (id integer)")]
        public void AConversionThatFailsChangesNothing(string obstacle)
        {
            MakeOneOfVersion1();
            TestFastStone.Execute(LibraryPath, obstacle);
            var tables = TestFastStone.Scalar(LibraryPath, AllTables);

            FluentActions.Invoking(() => LibraryDatabase.Open(LibraryPath)).Should().Throw<InvalidDataException>().WithMessage("The library * can't be opened: *");
            FluentActions.Invoking(() => LibraryDatabase.OpenToRead(LibraryPath)).Should().Throw<InvalidDataException>().WithMessage("The library * can't be opened: *");

            TestFastStone.Scalar(LibraryPath, "pragma user_version").Should().Be(1L);
            TestFastStone.Scalar(LibraryPath, AllTables).Should().Be(tables);
        }

        [Test]
        public void ANewerVersionsIsLeftAsItIs()
        {
            using (LibraryDatabase.Open(LibraryPath)) { }
            TestFastStone.Execute(LibraryPath, "pragma user_version = 1000");
            var before = File.ReadAllBytes(LibraryPath);

            FluentActions.Invoking(() => LibraryDatabase.Open(LibraryPath)).Should().Throw<InvalidDataException>().WithMessage("The library * was made by a newer version of the program, which this one can't open. It's left as it is.");

            File.ReadAllBytes(LibraryPath).Should().Equal(before);
        }

        [Test]
        public void AFileThatIsntALibraryIsLeftAsItIs()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LibraryPath)!);
            TestFastStone.Execute(LibraryPath, "create table something (id integer)");
            FluentActions.Invoking(() => LibraryDatabase.Open(LibraryPath)).Should().Throw<InvalidDataException>().WithMessage("* isn't a photo library. It's left as it is.");
            TestFastStone.Scalar(LibraryPath, "select count(*) from sqlite_master").Should().Be(1L);

            File.WriteAllText(LibraryPath, new string('x', 5000));
            FluentActions.Invoking(() => LibraryDatabase.Open(LibraryPath)).Should().Throw<DamagedLibraryException>().WithMessage($"The library {LibraryPath} is damaged. The web's Library page shows what you can do.");
            File.ReadAllText(LibraryPath).Should().Be(new string('x', 5000));
        }
    }
}
