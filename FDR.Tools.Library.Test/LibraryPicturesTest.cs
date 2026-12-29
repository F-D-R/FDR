using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    [Platform("Win")]
    public class LibraryPicturesTest : TempFolderTestBase
    {
        private string LibraryPath => Path.Combine(tempFolderPath, "library.db");

        // Each file by its place below the root, and its picture's row, made if it isn't there
        private static void Add(LibraryDatabase database, string picture, PhotoInfo info, params LibraryFile[] files)
        {
            database.InTransaction(() =>
            {
                database.Save(new LibraryPicture(picture) { Info = info });
                foreach (var file in files) database.Save(file);
            });
        }

        private static LibraryFile FileOf(string picture, string folder, string name, string? error = null, bool isMissing = false) =>
            new() { PictureID = picture, RootID = 1, Folder = folder, Name = name, Error = error, MissingSince = isMissing ? new DateTime(2026, 1, 2) : null };

        // As little as a picture needs to be counted
        private static readonly PhotoInfo SomeInfo = new() { Iso = 100 };

        private LibraryDatabase NewLibrary()
        {
            var database = LibraryDatabase.Open(LibraryPath);
            database.InTransaction(() => database.AddRoot("<library>/Photos"));
            return database;
        }

        [Test]
        public void WithoutALibraryThereAreNoneAndNothingIsMade()
        {
            LibraryPictures.Read(Path.Combine(tempFolderPath, "place", "library.db")).Should().BeNull();

            Directory.GetFileSystemEntries(tempFolderPath).Should().BeEmpty();
        }

        // As one is left when the program is stopped while it's made
        [Test]
        public void AnEmptyFileIsNoLibraryYetAndStaysEmpty()
        {
            File.WriteAllBytes(LibraryPath, []);

            LibraryPictures.Read(LibraryPath).Should().BeNull();

            new FileInfo(LibraryPath).Length.Should().Be(0);
        }

        [TestCase("pragma user_version = 1000", "*newer version of the program*")]
        [TestCase("create table other (id integer)", "*isn't a photo library*")]
        public void AnotherFileIsRefusedAndLeftAsItIs(string sql, string message)
        {
            TestFastStone.Execute(LibraryPath, sql);
            var before = File.ReadAllBytes(LibraryPath);

            FluentActions.Invoking(() => LibraryPictures.Read(LibraryPath)).Should().Throw<InvalidDataException>().WithMessage(message);

            File.ReadAllBytes(LibraryPath).Should().Equal(before);
        }

        [Test]
        public void ADamagedOneSaysSo()
        {
            NewLibrary().Dispose();
            TestFastStone.Execute(LibraryPath, "drop table file");

            FluentActions.Invoking(() => LibraryPictures.Read(LibraryPath)).Should().Throw<InvalidDataException>().WithMessage($"The library {LibraryPath} can't be read: *no such table*");
        }

        [Test]
        public void APictureIsCountedOnceWithItsInfoAndItsFileTypes()
        {
            using (var database = NewLibrary())
            {
                Add(database, "240517_001", new PhotoInfo() { Captured = new DateTime(2024, 5, 18, 1, 2, 3), Camera = "Canon EOS R5", Lens = "RF600mm F4 L IS USM", Iso = 400, Aperture = 5.6, ShutterSpeed = 0.0005, FocalLength = 600, Width = 5464, Height = 8192 },
                    FileOf("240517_001", "2024/RAW", "240517_001.CR3"), FileOf("240517_001", "2024", "240517_001.jpg"), FileOf("240517_001", "2024", "240517_001c.jpg"));
                Add(database, "Family", SomeInfo, FileOf("Family", "", "Family.jpg"));
            }

            var pictures = LibraryPictures.Read(LibraryPath)!;

            pictures.Pictures.Should().BeEquivalentTo([
                new CountedPicture(new DateOnly(2024, 5, 18), "Canon EOS R5", "RF600mm F4 L IS USM", 600, 5.6, 0.0005, 400, 5464, 8192, "RAW and JPG") { ID = "240517_001", Captured = new DateTime(2024, 5, 18, 1, 2, 3), Folders = [new PictureFolder("<library>/Photos", "2024/RAW"), new PictureFolder("<library>/Photos", "2024")], Searched = ["240517_001.CR3/240517_001.jpg/240517_001c.jpg"] },
                new CountedPicture(null, null, null, null, null, null, 100, null, null, "Only JPG") { ID = "Family", Folders = [new PictureFolder("<library>/Photos", "")], Searched = ["Family.jpg"] }]);
            pictures.Unreadable.Should().BeEmpty();
        }

        // The scans of film too
        [TestCase(PictureOrder.ByName, null, "010101_1 240517_1 240517_2 240517_3 980510_1 980510_2 Family")]
        [TestCase(PictureOrder.NewestFirst, null, "240517_2 240517_1 240517_3 010101_1 980510_2 980510_1 Family")]
        [TestCase(PictureOrder.ByName, "Given", "240517_1 240517_2 240517_3")]
        [TestCase(PictureOrder.NewestFirst, "Not given", "010101_1 980510_2 980510_1 Family")]
        public void AFiltersPicturesAreInTheOrderOfTheirNamesOrTheNewestFirst(PictureOrder order, string? shootingInfo, string expected)
        {
            using (var database = NewLibrary())
                foreach (var (name, info) in new (string, PhotoInfo)[]
                    {
                        ("Family", new()), ("980510_1", new()), ("980510_2", new()), ("240517_3", SomeInfo), ("240517_2", SomeInfo with { Captured = new DateTime(2024, 5, 17, 12, 0, 0) }), ("240517_1", SomeInfo with { Captured = new DateTime(2024, 5, 17, 11, 0, 0) }), ("010101_1", new())
                    })
                    Add(database, name, info, FileOf(name, "", $"{name}.jpg"));
            var pictures = LibraryPictures.Read(LibraryPath)!;

            var filter = new LibraryFilter() { Values = shootingInfo == null ? new Dictionary<LibraryProperty, string>() : new() { [LibraryProperty.ShootingInfo] = shootingInfo } };
            string.Join(" ", pictures.Find(filter, order, 1).Select(picture => picture.ID)).Should().Be(expected);
        }

        // The day of each is the start of its name. The ones without a day are together, as if they were of one.
        private static LibraryPictures PicturesOf(params string[] names) => new(names.Select(name => new CountedPicture(BaseName.DayOf(name), null, null, null, null, null, null, null, null, "Only JPG") { ID = name }).ToList(), []);

        private static List<string> InRandomOrder(LibraryPictures pictures, int randomNumber) => pictures.Find(new LibraryFilter(), PictureOrder.Random, randomNumber).Select(picture => picture.ID).ToList();

        [Test]
        public void InTheRandomOrderEachDayHasOnePictureFirstThenASecondOne()
        {
            var pictures = PicturesOf("240517_1", "240517_2", "240517_3", "240517_4", "240518_1", "240518_2", "240519_1", "Family", "Garden");

            foreach (var number in Enumerable.Range(1, 20))
            {
                var days = InRandomOrder(pictures, number).Select(name => name.Contains('_') ? name[..6] : "").ToList();
                days.Take(4).Should().BeEquivalentTo(["240517", "240518", "240519", ""]);
                days.Skip(4).Take(3).Should().BeEquivalentTo(["240517", "240518", ""]);
                days.Skip(7).Should().Equal("240517", "240517");
            }
        }

        [Test]
        public void EachNumberHasARandomOrderOfItsOwn()
        {
            var pictures = PicturesOf([.. Enumerable.Range(1, 8).SelectMany(day => new[] { $"24050{day}_1", $"24050{day}_2" })]);
            var orders = Enumerable.Range(1, 40).Select(number => InRandomOrder(pictures, number)).ToList();

            orders.Select(order => string.Join(" ", order)).Should().OnlyHaveUniqueItems();
            orders.Select(order => order[0][..6]).Distinct().Should().HaveCountGreaterThan(3, "any day can be the first");
            orders.Select(order => order.First(name => name.StartsWith("240501"))).Distinct().Should().HaveCount(2, "nor is it always the same one of a day");
            orders.Where(order => !order.Take(8).Select(name => name[..6]).SequenceEqual(order.Skip(8).Select(name => name[..6]))).Should().NotBeEmpty("the days have another order for their second ones");
        }

        // The page is loaded again after a while, and some pictures aren't found anymore, as they have keywords now
        [Test]
        public void ANumbersRandomOrderStaysAlsoWhenSomePicturesAreGone()
        {
            var names = Enumerable.Range(10, 20).Select(day => $"2405{day}_1").ToArray();
            var before = InRandomOrder(PicturesOf(names), 7);

            InRandomOrder(PicturesOf(names), 7).Should().Equal(before);
            InRandomOrder(PicturesOf([.. names.Where((_, index) => index % 3 > 0)]), 7).Should().Equal(before.Where(name => Array.IndexOf(names, name) % 3 > 0));
            before.Take(4).Should().Equal(["240525_1", "240510_1", "240514_1", "240513_1"], "also after the program was started again");
        }

        // A size that only scans have more often than the few of a camera
        [TestCase("Given", "Other sizes")]
        [TestCase(null, "6000 × 4000")]
        public void TheSizesAreGroupedAsInTheStatisticsWithoutTheScans(string? shootingInfo, string expected)
        {
            using (var database = NewLibrary())
                foreach (var number in Enumerable.Range(1, 10)) Add(database, $"240517_{number}", new PhotoInfo() { Iso = number == 1 ? 100 : null, Width = 6000, Height = 4000 }, FileOf($"240517_{number}", "", $"240517_{number}.jpg"));
            var pictures = LibraryPictures.Read(LibraryPath)!;
            var values = new Dictionary<LibraryProperty, string>() { [LibraryProperty.Iso] = "Up to 100" };
            if (shootingInfo != null) values.Add(LibraryProperty.ShootingInfo, shootingInfo);

            pictures.ChoicesOf(new LibraryFilter() { Values = values })[LibraryProperty.PictureSize].Select(count => count.Value).Should().Equal(expected);

            values.Add(LibraryProperty.PictureSize, expected);
            pictures.Find(new LibraryFilter() { Values = values }, PictureOrder.ByName, 1).Should().ContainSingle();
        }

        [Test]
        public void TheOtherValuesOfAChosenOneCanBeChosenToo()
        {
            using (var database = NewLibrary())
                foreach (var (name, camera, iso) in new[] { ("a", "Canon EOS R5", (int?)100), ("b", "Canon EOS R5", 200), ("c", "Canon EOS 40D", 100), ("d", "Canon EOS 40D", 100), ("e", "Canon EOS 30D", 200), ("f", null, null) })
                    Add(database, name, new PhotoInfo() { Camera = camera, Iso = iso }, FileOf(name, "", $"{name}.jpg"));
            var pictures = LibraryPictures.Read(LibraryPath)!;

            string Of(LibraryProperty property, params (LibraryProperty, string)[] chosen) =>
                string.Join(", ", pictures.ChoicesOf(new LibraryFilter() { Values = chosen.ToDictionary() })[property].Select(count => $"{count.Value} {count.Pictures}"));
            Of(LibraryProperty.Camera).Should().Be("Canon EOS 40D 2, Canon EOS R5 2, Canon EOS 30D 1, Not given 1");
            Of(LibraryProperty.Camera, (LibraryProperty.Camera, "Canon EOS R5"), (LibraryProperty.Iso, "Up to 100")).Should().Be("Canon EOS 40D 2, Canon EOS R5 1");
            Of(LibraryProperty.Iso, (LibraryProperty.Camera, "Canon EOS R5"), (LibraryProperty.Iso, "Up to 100")).Should().Be("Up to 100 1, 101–200 1");
            Of(LibraryProperty.ShootingInfo, (LibraryProperty.ShootingInfo, "Given")).Should().Be("Given 5, Not given 1");
        }

        private void Type(string picture, params (string Field, string Text)[] texts) =>
            TestFastStone.Execute(LibraryPath, $"update picture set {string.Join(", ", texts.Select(text => $"{text.Field} = '{text.Text}'"))} where id = '{picture}'");

        [Test]
        public void ThePicturesTextsAreCountedByTheirLanguages()
        {
            using (var database = NewLibrary())
            {
                database.InTransaction(() => database.Save([new("hu", "magyar"), new("en", "English"), new("fr", "français", true)]));
                foreach (var number in Enumerable.Range(1, 6)) Add(database, $"240517_{number}", SomeInfo, FileOf($"240517_{number}", "", $"240517_{number}.jpg"));
            }
            Type("240517_1", ("title_en", "Heron"), ("title_hu", "Gém"), ("location_hu", "Tó"), ("keywords_en", "bird"));
            Type("240517_2", ("title_fr", "Héron"), ("description_en", "By the lake"));
            Type("240517_4", ("title_hu", "Gólya"));
            Type("240517_5", ("title_hu", "Réce"));
            Type("240517_6", ("title_en", "Duck"));

            var pictures = LibraryPictures.Read(LibraryPath)!.Pictures;

            string Of(int number) => string.Join("; ", pictures[number - 1].TextLanguages.Select(text => $"{text.Key}: {text.Value}").Order());
            Of(1).Should().Be("Keywords: Only English; Location: Only Hungarian; Title: Hungarian and English");
            Of(2).Should().Be("Description: Only English", "a deleted language isn't used anymore");
            Of(3).Should().BeEmpty();
            Of(4).Should().Be("Title: Only Hungarian");
            Of(6).Should().Be("Title: Only English");
            pictures[4].TextLanguages.Should().BeSameAs(pictures[3].TextLanguages, "hundreds of thousands of pictures can have the same few");
            pictures[1].Searched.Should().Equal("240517_2.jpg", "By the lake");
        }

        [Test]
        public void ThePicturesWithAFileThatHasATextOfItsOwnAreFound()
        {
            using (var database = NewLibrary())
            {
                database.InTransaction(() => database.Save([new("hu", "magyar"), new("en", "English"), new("fr", "français", true)]));
                foreach (var number in Enumerable.Range(1, 5)) Add(database, $"240517_{number}", SomeInfo, FileOf($"240517_{number}", "", $"240517_{number}.CR3"), FileOf($"240517_{number}", "", $"240517_{number}.jpg"));
            }
            Type("240517_1", ("title_en", "Heron"));
            void TypeOfFile(string name, string field) => TestFastStone.Execute(LibraryPath, $"update file set {field} = 'Duck' where name = '{name}'");
            TypeOfFile("240517_2.jpg", "title_hu");
            TypeOfFile("240517_3.CR3", "keywords_en");
            TypeOfFile("240517_4.jpg", "title_fr");
            TypeOfFile("240517_5.jpg", "location_en");
            TestFastStone.Execute(LibraryPath, "update file set missing_since = '2024-06-01T00:00:00' where name = '240517_5.jpg'");

            var pictures = LibraryPictures.Read(LibraryPath)!;

            string Find(string value) => string.Join(" ", pictures.Find(new LibraryFilter() { Values = new Dictionary<LibraryProperty, string>() { [LibraryProperty.TextsOfFiles] = value } }, PictureOrder.ByName, 1).Select(picture => picture.ID));
            Find("Given").Should().Be("240517_2 240517_3 240517_5", "a missing file keeps its texts");
            Find("Not given").Should().Be("240517_1 240517_4", "a deleted language isn't used anymore");
        }

        [Test]
        public void ATextIsOnlyGivenInALibraryOfOneLanguage()
        {
            using (var database = NewLibrary()) Add(database, "240517_001", SomeInfo, FileOf("240517_001", "", "240517_001.jpg"));
            Type("240517_001", ("title_en", "Heron"));

            LibraryPictures.Read(LibraryPath)!.Pictures.Single().TextLanguages.Should().Equal(new Dictionary<LibraryProperty, string>() { [LibraryProperty.Title] = "Given" });
        }

        [TestCase("Given", 1, "en")]
        [TestCase("Only English", 2, "en")]
        [TestCase("Hungarian and English", 2, "hu", "en")]
        [TestCase("English and Hungarian", 3, "en", "hu")]
        [TestCase("English, Hungarian and French", 3, "en", "hu", "fr")]
        public void TheLanguagesOfATextAreNamedTogether(string expected, int all, params string[] codes)
        {
            LibraryPictures.NameOf(codes.Select(code => new LibraryLanguage(code, "")).ToList(), all).Should().Be(expected);
        }

        [Test]
        public void APictureIsSearchedInItsNameItsFilesAndItsTexts()
        {
            using (var database = NewLibrary())
            {
                Add(database, "240517_001", SomeInfo, FileOf("240517_001", "RAW", "240517_001.CR3"), FileOf("240517_001", "", "240517_001c.jpg"), FileOf("240517_001", "", "240517_001p.jpg", isMissing: true));
                Add(database, "240517_002", SomeInfo, FileOf("240517_002", "", "Lake.jpg"));
                Add(database, "IMG_1", SomeInfo, FileOf("IMG_1", "", "img_1.JPG"));
            }
            Type("240517_001", ("title_en", "Heron"), ("description_en", "By the lake"), ("location_en", "Lake"), ("keywords_en", "bird, water"));

            var pictures = LibraryPictures.Read(LibraryPath)!.Pictures;

            pictures.Select(picture => string.Join(" | ", picture.Searched)).Should().Equal("240517_001.CR3/240517_001c.jpg | Heron | By the lake | Lake | bird, water", "Lake.jpg | 240517_002", "img_1.JPG");
        }

        [Test]
        public void WithoutAShootingTimeTheDayIsTheOneInItsName()
        {
            using (var database = NewLibrary()) Add(database, "240517_001", SomeInfo, FileOf("240517_001", "", "240517_001.jpg"));

            LibraryPictures.Read(LibraryPath)!.Pictures.Single().Day.Should().Be(new DateOnly(2024, 5, 17));
        }

        [Test]
        public void APictureWithItsLensOrAnythingOfItsExposureIsCounted()
        {
            PhotoInfo[] infos = [new() { Lens = "28.8-46.1 mm" }, new() { Iso = 100 }, new() { Aperture = 5.6 }, new() { ShutterSpeed = 0.01 }, new() { FocalLength = 50 }];
            using (var database = NewLibrary())
                foreach (var (number, info) in infos.Index()) Add(database, $"240517_{number}", info, FileOf($"240517_{number}", "", $"240517_{number}.jpg"));

            var pictures = LibraryPictures.Read(LibraryPath)!;

            pictures.Pictures.Select(picture => new PhotoInfo() { Lens = picture.Lens, Iso = picture.Iso, Aperture = picture.Aperture, ShutterSpeed = picture.ShutterSpeed, FocalLength = picture.FocalLength }).Should().Equal(infos);
            pictures.WithoutInfo.Should().Be(0);
        }

        // A scanner can write its maker and the time of the scan
        [Test]
        public void AScanOfFilmIsntCounted()
        {
            using (var database = NewLibrary())
            {
                Add(database, "010803_10301", new PhotoInfo() { Camera = "Nikon", Captured = new DateTime(2001, 8, 5), Width = 3781, Height = 2522 }, FileOf("010803_10301", "", "010803_10301.jpg"));
                Add(database, "010803_10302", new PhotoInfo(), FileOf("010803_10302", "", "010803_10302.jpg"));
                Add(database, "010803_10303", new PhotoInfo(), FileOf("010803_10303", "", "010803_10303.jpg", isMissing: true));
                Add(database, "240517_001", SomeInfo, FileOf("240517_001", "", "240517_001.jpg"));
            }

            var pictures = LibraryPictures.Read(LibraryPath)!;

            pictures.Pictures.Select(picture => picture.Iso).Should().Equal(100);
            pictures.WithoutInfo.Should().Be(2);
        }

        [Test]
        public void TheMissingFilesDontCount()
        {
            using (var database = NewLibrary())
            {
                Add(database, "240517_001", SomeInfo, FileOf("240517_001", "RAW", "240517_001.CR3"), FileOf("240517_001", "", "240517_001.jpg", isMissing: true));
                Add(database, "240517_002", SomeInfo, FileOf("240517_002", "", "240517_002.jpg", isMissing: true));
            }

            LibraryPictures.Read(LibraryPath)!.Pictures.Select(picture => picture.FileTypes).Should().Equal("Only RAW");
        }

        [Test]
        public void ThePicturesFoldersAreTheOnesOfTheirFilesThatArentMissing()
        {
            using (var database = NewLibrary())
            {
                database.InTransaction(() => database.AddRoot("<library>/Others"));
                var ofTheOthers = FileOf("240517_001", "2024: May/a", "240517_001.jpg");
                ofTheOthers.RootID = 2;
                Add(database, "240517_001", SomeInfo, FileOf("240517_001", "", "240517_001.CR3"), ofTheOthers, FileOf("240517_001", "2024/b", "240517_001.jpg"), FileOf("240517_001", "gone", "240517_001.jpg", isMissing: true));
            }

            var pictures = LibraryPictures.Read(LibraryPath)!;

            pictures.Pictures.Single().Folders.Should().BeEquivalentTo([new PictureFolder("<library>/Photos", ""), new PictureFolder("<library>/Others", "2024: May/a"), new PictureFolder("<library>/Photos", "2024/b")]);
            pictures.Roots.Should().Equal("<library>/Others", "<library>/Photos");
        }

        // Tens of thousands of pictures have their files in the same few folders
        [Test]
        public void ThePicturesOfTheSameFoldersShareThem()
        {
            using (var database = NewLibrary())
                foreach (var picture in new[] { "240517_001", "240517_002" }) Add(database, picture, SomeInfo, FileOf(picture, "2024/RAW", $"{picture}.CR3"), FileOf(picture, "2024", $"{picture}.jpg"));

            var pictures = LibraryPictures.Read(LibraryPath)!.Pictures;

            pictures[0].Folders.Should().HaveCount(2);
            pictures[1].Folders.Should().BeSameAs(pictures[0].Folders);
        }

        [Test]
        public void ThePhotosThatCantBeReadAreListedByTheirPlace()
        {
            using (var database = NewLibrary())
            {
                Add(database, "240517_001", SomeInfo, FileOf("240517_001", "", "240517_001.jpg", "It's cut off."));
                Add(database, "240517_002", SomeInfo, FileOf("240517_002", "2024/RAW", "240517_002.CR3", "It's empty."), FileOf("240517_002", "2024", "240517_002.jpg"));
                Add(database, "240517_003", SomeInfo, FileOf("240517_003", "", "240517_003.jpg", "It's empty.", true));
            }

            LibraryPictures.Read(LibraryPath)!.Unreadable.Should().Equal("<library>/Photos/2024/RAW/240517_002.CR3: It's empty.", "<library>/Photos/240517_001.jpg: It's cut off.");
        }

        [TestCase("RAW and JPG", "1.CR3", "1.jpg")]
        [TestCase("RAW and JPG", "1.jpeg", "1.cr2", "1c.JPG")]
        [TestCase("RAW and JPG", "1.dng", "1.jpg", "1.heic")]
        [TestCase("RAW and HEIC", "1.dng", "1.HEIC")]
        [TestCase("HEIC and JPG", "1.jpg", "1.heic")]
        [TestCase("Only RAW", "1.CRW", "1.nef")]
        [TestCase("Only JPG", "1c.jpg")]
        [TestCase("Only HEIC", "1.heic")]
        public void TheFileTypesAreNamedTogether(string expected, params string[] fileNames)
        {
            LibraryPictures.FileTypesOf(fileNames).Should().Be(expected);
        }

        // The program or the computer stopped in the middle of a save: SQLite takes the save back when the file is opened, which it
        // can't in one opened as read-only
        [Test]
        public void AnUpdateThatWasCutOffDoesntStopTheReading()
        {
            using (var database = NewLibrary()) Add(database, "240517_001", SomeInfo with { Camera = "One" }, FileOf("240517_001", "", "240517_001.jpg"));
            var cutOff = Path.Combine(tempFolderPath, "cut off.db");
            using (var connection = TestFastStone.Connect(LibraryPath))
            {
                TestFastStone.Execute(connection, "pragma cache_size = 1");
                using var command = connection.CreateCommand();
                command.CommandText = """
                    begin immediate; update picture set camera = 'Two';
                    with recursive number (n) as (select 1 union all select n + 1 from number where n < 3000) insert into picture (id, camera) select 'picture ' || n, 'Two, with a long name to fill the pages' from number;
                    """;
                command.ExecuteNonQuery();
                File.Copy(LibraryPath, cutOff);
                File.Copy(LibraryPath + "-journal", cutOff + "-journal");
                TestFastStone.Execute(connection, "rollback");
            }
            new FileInfo(cutOff).Length.Should().BeGreaterThan(new FileInfo(LibraryPath).Length);

            LibraryPictures.Read(cutOff)!.Pictures.Select(picture => picture.Camera).Should().Equal("One");
        }

        [Test]
        public void TheCacheReadsTheLibraryAgainOnlyWhenItChanged()
        {
            var cache = new LibraryCache();
            cache.Load(LibraryPath).Should().BeNull();
            using (var database = NewLibrary()) Add(database, "240517_001", SomeInfo, FileOf("240517_001", "", "240517_001.jpg"));

            var first = cache.Load(LibraryPath)!;
            first.Pictures.Should().HaveCount(1);
            cache.Load(LibraryPath).Should().BeSameAs(first);

            using (var database = LibraryDatabase.Open(LibraryPath)) Add(database, "240517_002", SomeInfo, FileOf("240517_002", "", "240517_002.jpg"));
            cache.Load(LibraryPath)!.Pictures.Should().HaveCount(2);
        }

        // While the program that writes the file has it open, the file can have its old date
        [Test]
        public void TheCacheSeesAChangeThatLeftTheDate()
        {
            using (var database = NewLibrary()) Add(database, "240517_001", SomeInfo with { Camera = "One" }, FileOf("240517_001", "", "240517_001.jpg"));
            var cache = new LibraryCache();
            cache.Load(LibraryPath)!.Pictures.Single().Camera.Should().Be("One");
            var modified = File.GetLastWriteTimeUtc(LibraryPath);

            TestFastStone.Execute(LibraryPath, "update picture set camera = 'Two'");
            File.SetLastWriteTimeUtc(LibraryPath, modified);

            cache.Load(LibraryPath)!.Pictures.Single().Camera.Should().Be("Two");
        }

        // Two of the same date and number of changes, and then one put in the other's place, as a backup copy can be
        [Test]
        public void TheCacheKeepsLibrariesApart()
        {
            using (var database = NewLibrary()) Add(database, "240517_001", SomeInfo, FileOf("240517_001", "", "240517_001.jpg"));
            var other = Path.Combine(tempFolderPath, "other.db");
            File.Copy(LibraryPath, other);
            var modified = File.GetLastWriteTimeUtc(LibraryPath);
            foreach (var (path, camera) in new[] { (LibraryPath, "One"), (other, "Two") })
            {
                TestFastStone.Execute(path, $"update picture set camera = '{camera}'");
                File.SetLastWriteTimeUtc(path, modified);
            }
            var cache = new LibraryCache();

            cache.Load(LibraryPath)!.Pictures.Single().Camera.Should().Be("One");
            cache.Load(other)!.Pictures.Single().Camera.Should().Be("Two");
            cache.Load(LibraryPath)!.Pictures.Single().Camera.Should().Be("One");
            File.Copy(other, LibraryPath, true);
            File.SetLastWriteTimeUtc(LibraryPath, modified.AddHours(-1));
            cache.Load(LibraryPath)!.Pictures.Single().Camera.Should().Be("Two");
            File.Delete(LibraryPath);
            cache.Load(LibraryPath).Should().BeNull();
        }

        [Test]
        public void TheCacheTriesAgainAfterAnError()
        {
            TestFastStone.Execute(LibraryPath, "create table other (id integer)");
            var cache = new LibraryCache();

            FluentActions.Invoking(() => cache.Load(LibraryPath)).Should().Throw<InvalidDataException>();
            FluentActions.Invoking(() => cache.Load(LibraryPath)).Should().Throw<InvalidDataException>();
        }
    }
}
