using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using FDR.Tools.Library;
using FDR.Tools.Library.Test;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class LibraryReaderTest : TuningTestBase
    {
        private const string Folder = "2024/240517_a";

        private static readonly DateTime Taken = new(2024, 5, 17, 6, 12, 34, 560);
        private static readonly PhotoInfo Info = new() { Captured = Taken, Camera = "a camera", Lens = "a lens", Iso = 400, Aperture = 4, ShutterSpeed = 0.004, FocalLength = 600, Width = 6000, Height = 4000 };

        private LibraryDatabase database = null!;

        [SetUp]
        public void NewLibrary()
        {
            WriteConfigurations("""{ "FormatVersion": 1 }""");
            database = LibraryDatabase.Open(LibraryPath);
            database.InTransaction(() => database.AddRoot("<library>/photos"));
        }

        [TearDown]
        public void CloseTheLibrary() => database.Dispose();

        private static LibraryFile FileOf(string folder, string name, int? width = 6000, int? height = 4000, int? orientation = null) => new() { PictureID = "", RootID = 1, Folder = folder, Name = name, Width = width, Height = height, Orientation = orientation };

        private void Add(string id, PhotoInfo info, params LibraryFile[] files) => database.InTransaction(() =>
        {
            database.Save(new LibraryPicture(id) { Info = info });
            foreach (var file in files)
            {
                file.PictureID = id;
                database.Save(file);
            }
        });

        private PhotoLibrary? Read(params (string, string?)[] variables) => LibraryReader.Read(LibraryPath, ConfigurationsWith(variables.Length > 0 ? variables : [("library", tempFolderPath)]), Keywords);

        private static readonly GroupKeywords Keywords = new("animal", "people");

        [Test]
        public void ARawHasItsOwnSizeAndWhatThePictureTells()
        {
            Add("240517_001", Info with { Width = 4000, Height = 6000 }, FileOf(Folder + "/RAW", "240517_001.CR3", 4000, 6000, 8), FileOf(Folder, "240517_001.jpg", 2000, 3000));

            var folder = Read()!.Folders.Values.Single();

            folder.Folder.Should().Be("<library>/photos/2024/240517_a");
            folder.Photos.Should().Equal(new LibraryPhoto("RAW/240517_001.CR3", "<library>/photos/2024/240517_a/240517_001.jpg", Taken, "a camera", "a lens", 6000, 4000, 8, 400, 4, 0.004, 600, null) { PictureID = "240517_001" });
            folder.Photos[0].ShownAs.Should().Be(LibraryStatistics.Portrait);
        }

        // As the samples' folders are written
        [TestCase("", "<library>/photos", "1.CR3")]
        [TestCase("RAW", "<library>/photos", "RAW/1.CR3")]
        [TestCase("a", "<library>/photos/a", "1.CR3")]
        [TestCase("a/b/raw", "<library>/photos/a/b", "raw/1.CR3")]
        [TestCase("a/RAW/b", "<library>/photos/a/RAW/b", "1.CR3")]
        public void ARawIsInItsFolderOfPhotos(string folder, string expectedFolder, string expectedName)
        {
            Add("1", Info, FileOf(folder, "1.CR3"));

            var photo = Read()!.Photos.Single();

            (photo.Folder, photo.Photo.Name).Should().Be((expectedFolder, expectedName));
            photo.PathOnThisComputer(ConfigurationsWith(("library", tempFolderPath))).Should().Be(Path.GetFullPath(Path.Combine(tempFolderPath, "photos", folder, "1.CR3")));
        }

        [Test]
        public void OnlyTheRawsThatAreThereAreRead()
        {
            var missing = FileOf(Folder, "1.CR3");
            var missingJpg = FileOf(Folder, "2.jpg");
            (missing.MissingSince, missingJpg.MissingSince) = (Taken, Taken);
            Add("1", Info, missing, FileOf(Folder, "1.jpg"));
            Add("2", Info, FileOf(Folder, "2.CR3"), missingJpg);
            Add("3", Info, FileOf(Folder, "3.jpg"));
            Add("4", Info, FileOf(Folder, "4.CR2"), FileOf(Folder, "4.jpg"));

            var library = Read()!;

            library.Photos.Select(photo => (photo.Photo.Name, photo.Photo.Jpg)).Should().BeEquivalentTo([("2.CR3", null), ("4.CR2", "<library>/photos/2024/240517_a/4.jpg")]);
        }

        // As a CR2 and a DNG made of it
        [Test]
        public void TheRawsOfAPictureAreOnePhoto()
        {
            Add("240517_001", Info, FileOf(Folder, "240517_001c.jpg"), FileOf(Folder, "240517_001.jpg"), FileOf(Folder, "240517_001_edited.dng"), FileOf(Folder, "240517_001.CR2"));

            var library = Read()!;

            library.Photos.Should().HaveCount(2);
            library.Photos.Where(photo => photo.Photo.Jpg != null).Select(photo => (photo.Photo.Name, photo.Photo.Jpg)).Should().Equal(("240517_001.CR2", "<library>/photos/2024/240517_a/240517_001.jpg"));
        }

        [Test]
        public void AFilesOwnTimeAndErrorCount()
        {
            var other = FileOf("another", "1.CR3");
            (other.Captured, other.Error) = (Taken.AddDays(1), "It's damaged.");
            Add("1", Info, FileOf(Folder, "1.CR3"), other);

            Read()!.Photos.Select(photo => (photo.Folder[^7..], photo.Photo.Taken, photo.Photo.Error)).Should().BeEquivalentTo([("40517_a", (DateTime?)Taken, null), ("another", (DateTime?)Taken.AddDays(1), "It's damaged.")]);
        }

        // The words of a deleted language don't count, as the user doesn't see them
        [Test]
        public void TheGroupIsByThePicturesKeywordsInAnyLanguage()
        {
            database.InTransaction(() => database.Save([new LibraryLanguage("en", "English"), new LibraryLanguage("hu", "magyar"), new LibraryLanguage("de", "Deutsch", true)]));
            foreach (var id in new[] { "1", "2", "3", "4", "5" }) Add(id, Info, FileOf(Folder, id + ".CR2"), FileOf(Folder, id + ".dng"), FileOf(Folder, id + ".jpg"));
            database.InTransaction(() =>
            {
                database.SaveText("1", "keywords_en", "bird, animal");
                database.SaveText("2", "keywords_en", "forest");
                database.SaveText("2", "keywords_hu", "animal");
                database.SaveText("3", "keywords_hu", "tenger");
                database.SaveText("4", "keywords_de", "animal");
                database.SaveText("5", "title_en", "animal");
            });

            Read()!.Photos.OrderBy(photo => photo.Photo.Name).Select(photo => photo.Photo.Group).Should().Equal(PhotoGroup.Animals, PhotoGroup.Animals, PhotoGroup.Animals, PhotoGroup.Animals, PhotoGroup.EverythingElse, PhotoGroup.EverythingElse, null, null, null, null);
        }

        [Test]
        public void ThePhotosOfAnimalsHaveTheirKindsByTheKeywordList()
        {
            database.InTransaction(() => database.SaveKeywords([Line("A", "Animals", "animal"), Line("AB", "Birds", "bird"), Line("AM", "Mammals", "mammal"), Line("P", "People", "people")]));
            foreach (var (id, keywords) in new[] { ("1", "animal, bird"), ("2", "animal"), ("3", "bird"), ("4", null) })
            {
                Add(id, Info, FileOf(Folder, id + ".CR3"));
                if (keywords != null) database.InTransaction(() => database.SaveText(id, "keywords_en", keywords));
            }

            var library = Read()!;

            library.AnimalLines.Select(line => line.ListText).Should().Equal("Animals", "Birds", "Mammals");
            library.Photos.OrderBy(photo => photo.Photo.Name).Select(photo => string.Join(",", photo.Photo.Kinds)).Should().Equal("AB", "A", "", "");
        }

        private static KeywordLine Line(string code, string text, string keyword) => new(code, null, text, new Dictionary<string, string>() { ["en"] = keyword });

        // The user turned only the JPG, as the library's picture tells
        [TestCase(6000, 4000, 1, 4000, 6000, true, "Portrait")]
        [TestCase(4000, 6000, 8, 6000, 4000, true, "Landscape")]
        [TestCase(6000, 4000, 1, 6000, 4000, false, "Landscape")]
        [TestCase(4000, 4000, 1, 4000, 4000, false, "Square")]
        [TestCase(6000, 4000, 1, 2000, 4000, false, "Landscape")]
        [TestCase(6000, 4000, 1, 3000, 6000, false, "Landscape")]
        [TestCase(4000, 6000, 5, 4000, 6000, false, "Portrait")]
        [TestCase(null, null, null, 4000, 6000, false, "Not given")]
        public void APhotoTurnedOnlyInItsJpgIsKnown(int? width, int? height, int? orientation, int shownWidth, int shownHeight, bool isTurned, string shownAs)
        {
            Add("1", Info with { Width = shownWidth, Height = shownHeight }, FileOf(Folder, "1.CRW", width, height, orientation));

            var photo = Read()!.Photos.Single().Photo;

            (photo.IsTurnedInItsJpg, photo.ShownAs).Should().Be((isTurned, shownAs));
        }

        [Test]
        public void EachOfTheLibrarysFoldersIsWrittenWithAVariableOfThisComputer()
        {
            database.InTransaction(() =>
            {
                database.AddRoot("<other>");
                database.AddRoot("<without>/photos");
                database.AddRoot(Path.Combine(tempFolderPath, "scans"));
            });
            Add("1", Info, FileOf("a", "1.CR3"));
            var files = Enumerable.Range(2, 3).Select(root => new LibraryFile() { PictureID = "", RootID = root, Folder = "b", Name = $"{root}.CR3" }).ToArray();
            Add("2", Info, files);

            Read(("library", tempFolderPath), ("other", Path.Combine(tempFolderPath, "elsewhere")), ("without", null))!.Folders.Keys.Should().BeEquivalentTo("<library>/photos/a", "<other>/b", "<library>/scans/b");
        }

        [Test]
        public void TheLibrarysFileStaysAsItIs()
        {
            Add("1", Info, FileOf(Folder, "1.CR3"));
            database.Dispose();
            var before = File.ReadAllBytes(LibraryPath);

            Read().Should().NotBeNull();
            LibraryReader.FoldersOf(LibraryPath).Should().Equal("<library>/photos");

            File.ReadAllBytes(LibraryPath).Should().Equal(before);
            Directory.GetFiles(Path.GetDirectoryName(LibraryPath)!).Should().Equal(LibraryPath);
        }

        [Test]
        public void OneOfAnEarlierVersionIsLeftToTheWeb()
        {
            database.Dispose();
            TestFastStone.Execute(LibraryPath, "pragma user_version = 1");
            var before = File.ReadAllBytes(LibraryPath);

            foreach (var read in new[] { () => { Read(); }, () => LibraryReader.CheckVersion(LibraryPath) })
                read.Should().Throw<InvalidDataException>().WithMessage($"The photo library {LibraryPath} was made by an earlier version*");

            File.ReadAllBytes(LibraryPath).Should().Equal(before);
        }

        [Test]
        public void WithoutALibraryNoneIsMade()
        {
            var path = Path.Combine(tempFolderPath, "none", "library.db");

            LibraryReader.Read(path, ConfigurationsWith(), Keywords).Should().BeNull();
            LibraryReader.FoldersOf(path).Should().BeEmpty();
            FluentActions.Invoking(() => LibraryReader.CheckVersion(path)).Should().NotThrow();

            Directory.Exists(Path.GetDirectoryName(path)).Should().BeFalse();
        }
    }
}
