using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    // The pictures' texts read, and saved as the page Pictures does it
    [Platform("Win")]
    public class LibraryTextsTest : LibraryTestBase
    {
        private LibraryChanges changes = null!;

        public override void SetUp()
        {
            base.SetUp();
            changes = new LibraryChanges();
            database.InTransaction(() => database.Save([new("hu", "magyar"), new("en", "English"), new("fr", "français", true)]));
        }

        private void SetText(string field, string picture, string text) => TestFastStone.Execute(LibraryPath, $"update picture set {field} = $text where id = $id", ("$text", text), ("$id", picture));

        private object? TextOf(string field, string picture) => TestFastStone.Scalar(LibraryPath, $"select {field} from picture where id = $id", ("$id", picture));

        private string[] Read(params string[] baseNames) => LibraryTexts.Read(LibraryPath, baseNames)!.Pictures
            .Select(picture => $"{picture.BaseName}: {string.Join(", ", picture.Texts.Select(text => $"{text.Key}={text.Value}"))}").ToArray();

        [Test]
        public void TheTextsAreReadInTheLanguagesInUse()
        {
            foreach (var name in new[] { "240517_001", "240517_002", "240517_003" }) Add(name, "10:11:12.34", $"{name}.jpg");
            SetText("title_en", "240517_001", "Heron");
            SetText("keywords_hu", "240517_001", "madár, tó");
            SetText("title_fr", "240517_002", "Héron");
            SetText("location_en", "240517_003", "Lake");

            Read("240517_003", "240517_001", "240517_002", "240517_004").Should().Equal("240517_003: location_en=Lake", "240517_001: keywords_hu=madár, tó, title_en=Heron", "240517_002: ");
            LibraryTexts.Read(LibraryPath, [])!.Languages.Select(language => language.Code).Should().Equal("hu", "en");
        }

        [Test]
        public void APictureIsShownWithItsBestFileThatsThere()
        {
            Add("240517_001", "10:11:12.34", "2024/240517_001.jpg", "2024/RAW/240517_001.CR3|modified 2024-05-18", "2024/240517_001c.jpg");
            Add("240517_002", "10:11:12.34", "2024/RAW/240517_002.CR3|missing 2024-06-01", "2024/240517_002c.jpg", "2024/240517_002.jpg");
            Add("240517_003", null, "2024/240517_003.jpg|missing 2024-06-01");
            Add("240517_004", null, "2024/web/240517_004m.jpg", "2024/240517_004m.jpg", "2024/240517_004c.jpg");

            var pictures = LibraryTexts.Read(LibraryPath, ["240517_001", "240517_002", "240517_003", "240517_004"])!.Pictures;

            pictures.Select(picture => $"{picture.File.Folder.Root}/{picture.File.Folder.Path}/{picture.File.Name}").Should().Equal("<library>/Photos/2024/RAW/240517_001.CR3", "<library>/Photos/2024/240517_002.jpg", "<library>/Photos/2024/240517_004c.jpg");
            pictures[0].Captured.Should().Be(TimeOf("10:11:12.34"));
            pictures[0].File.Should().Be(new PhotoFile(database.Files().Single(file => file.Name == "240517_001.CR3").ID, new PictureFolder("<library>/Photos", "2024/RAW"), "240517_001.CR3", 1000, new DateTime(2024, 5, 18)));
        }

        [Test]
        public void ThePicturesFilesAreCountedWithTheMissingOnes()
        {
            Add("240517_001", null, "2024/240517_001.jpg", "2024/RAW/240517_001.CR3", "2024/240517_001c.jpg|missing 2024-06-01");
            Add("240517_002", null, "2024/240517_002.jpg");

            LibraryTexts.Read(LibraryPath, ["240517_001", "240517_002"])!.Pictures.Select(picture => (picture.Files, picture.MissingFiles)).Should().Equal((3, 1), (1, 0));
        }

        [Test]
        public void WithoutALibraryThereAreNoTexts()
        {
            LibraryTexts.Read(Path.Combine(tempFolderPath, "place", "library.db"), ["240517_001"]).Should().BeNull();

            Directory.Exists(Path.Combine(tempFolderPath, "place")).Should().BeFalse();
        }

        [Test]
        public void TheTextsAreSaved()
        {
            var changed = 0;
            changes.Changed += () => changed++;
            foreach (var name in new[] { "240517_001", "240517_002" }) Add(name, "10:11:12.34", $"{name}.jpg");
            SetText("title_en", "240517_001", "Heron");
            SetText("location_en", "240517_001", "Lake");
            SetText("keywords_en", "240517_002", "bird");

            changes.SaveTexts(LibraryPath, [new("240517_001", "title_en", "Heron", " Grey heron\n"), new("240517_001", "title_hu", null, "Szürke gém"), new("240517_002", "keywords_en", "bird", " "), new("240517_002", "description_hu", "", "A tónál,\nreggel")]).Should().BeEmpty();

            Read("240517_001", "240517_002").Should().Equal("240517_001: title_hu=Szürke gém, title_en=Grey heron, location_en=Lake", "240517_002: description_hu=A tónál,\nreggel");
            TextOf("keywords_en", "240517_002").Should().Be(DBNull.Value, "an empty text is none");
            changed.Should().Be(1);
            database.ChangesOfTheUser.Should().Be(1);
        }

        // Of three texts one was changed elsewhere, and one is there already as it's typed
        [TestCase("Stork", "Stork")]
        [TestCase(null, null)]
        [TestCase(" ", null)]
        public void NothingIsSavedOverATextThatWasChangedMeanwhile(string? now, string? told)
        {
            var changed = 0;
            changes.Changed += () => changed++;
            foreach (var name in new[] { "240517_001", "240517_002", "240517_003" }) Add(name, "10:11:12.34", $"{name}.jpg");
            if (now != null) SetText("title_en", "240517_002", now);
            SetText("title_en", "240517_003", "Heron");
            TextChange[] texts = [new("240517_001", "title_en", null, "Heron"), new("240517_002", "title_en", "Duck", "Heron"), new("240517_003", "title_en", "Duck", "Heron ")];

            changes.SaveTexts(LibraryPath, texts).Should().Equal(new TextConflict("240517_002", "title_en", told));

            Read("240517_001").Should().Equal("240517_001: ");
            (changed, database.ChangesOfTheUser).Should().Be((0, 0));

            changes.SaveTexts(LibraryPath, [texts[0], texts[1] with { Before = told }, texts[2]]).Should().BeEmpty();

            Read("240517_001", "240517_002", "240517_003").Should().Equal("240517_001: title_en=Heron", "240517_002: title_en=Heron", "240517_003: title_en=Heron");
        }

        [Test]
        public void APictureThatsNotInTheLibraryAnymoreIsTold()
        {
            Add("240517_001", "10:11:12.34", "240517_001.jpg");

            changes.SaveTexts(LibraryPath, [new("240517_001", "title_en", null, "Heron"), new("Lake", "title_en", null, "Heron")]).Should().Equal(new TextConflict("Lake", "title_en", null) { IsGone = true });

            Read("240517_001").Should().Equal("240517_001: ");
        }

        private long FileIDOf(string name) => database.Files().Single(file => file.Name == name).ID;

        private object? TextOfFile(string field, string name) => TestFastStone.Scalar(LibraryPath, $"select {field} from file where name = $name", ("$name", name));

        [Test]
        public void ATextOfAFileIsSavedOnlyForThatFile()
        {
            Add("240517_001", "10:11:12.34", "240517_001.CR3", "240517_001.jpg", "240517_001c.jpg");
            SetText("title_en", "240517_001", "Heron");
            var fileID = FileIDOf("240517_001.jpg");

            changes.SaveTexts(LibraryPath, [new("240517_001", "title_en", null, " Grey heron ") { FileID = fileID }, new("240517_001", "title_hu", null, "Gém")]).Should().BeEmpty();

            TextOfFile("title_en", "240517_001.jpg").Should().Be("Grey heron");
            TextOfFile("title_hu", "240517_001.jpg").Should().Be(DBNull.Value);
            foreach (var other in new[] { "240517_001.CR3", "240517_001c.jpg" }) TextOfFile("title_en", other).Should().Be(DBNull.Value);
            Read("240517_001").Should().Equal("240517_001: title_hu=Gém, title_en=Heron");

            changes.SaveTexts(LibraryPath, [new("240517_001", "title_en", "Grey heron", " ") { FileID = fileID }]).Should().BeEmpty();

            TextOfFile("title_en", "240517_001.jpg").Should().Be(DBNull.Value, "the picture's text is used again");
            database.ChangesOfTheUser.Should().Be(2);
        }

        [Test]
        public void NothingIsSavedOverATextOfAFileThatWasChangedMeanwhile()
        {
            Add("240517_001", "10:11:12.34", "240517_001.jpg");
            var fileID = FileIDOf("240517_001.jpg");
            changes.SaveTexts(LibraryPath, [new("240517_001", "title_en", null, "Stork") { FileID = fileID }]);

            changes.SaveTexts(LibraryPath, [new("240517_001", "title_en", null, "Duck"), new("240517_001", "title_en", null, "Heron") { FileID = fileID }])
                .Should().Equal(new TextConflict("240517_001", "title_en", "Stork") { FileID = fileID });

            TextOfFile("title_en", "240517_001.jpg").Should().Be("Stork");
            Read("240517_001").Should().Equal("240517_001: ");
        }

        // The number can be another file's by now
        [TestCase("240517_002.jpg")]
        [TestCase(null)]
        public void AFileThatsNotThePicturesAnymoreIsTold(string? other)
        {
            Add("240517_001", "10:11:12.34", "240517_001.jpg");
            Add("240517_002", "10:11:13", "240517_002.jpg");
            var fileID = other == null ? 1000 : FileIDOf(other);

            changes.SaveTexts(LibraryPath, [new("240517_001", "title_en", null, "Heron") { FileID = fileID }]).Should().Equal(new TextConflict("240517_001", "title_en", null) { FileID = fileID, IsGone = true });

            TextOfFile("title_en", "240517_002.jpg").Should().Be(DBNull.Value);
        }

        [Test]
        public void ATextInALanguageDeletedMeanwhileIsntSaved()
        {
            Add("240517_001", "10:11:12.34", "240517_001.jpg");

            FluentActions.Invoking(() => changes.SaveTexts(LibraryPath, [new("240517_001", "title_en", null, "Heron"), new("240517_001", "title_fr", null, "Héron")])).Should().Throw<InvalidDataException>()
                .WithMessage("French was deleted on the page Languages. Restore it there, then save again.");

            Read("240517_001").Should().Equal("240517_001: ");
        }

        [TestCase("title_de")]
        [TestCase("camera")]
        [TestCase("title_en\" = 'x' --")]
        public void OnlyTheTextsAreSaved(string field)
        {
            Add("240517_001", "10:11:12.34", "240517_001.jpg");

            FluentActions.Invoking(() => changes.SaveTexts(LibraryPath, [new("240517_001", field, null, "Heron")])).Should().Throw<ArgumentException>();

            Read("240517_001").Should().Equal("240517_001: ");
            database.Pictures().Single().Info.Camera.Should().Be(Camera);
        }

        [Test]
        public void NothingIsSavedWhileTheLibraryIsUpdated()
        {
            Add("240517_001", "10:11:12.34", "240517_001.jpg");
            using (LibraryLock.Take(LibraryPath, ""))
                FluentActions.Invoking(() => changes.SaveTexts(LibraryPath, [new("240517_001", "title_en", null, "Heron")])).Should().Throw<IOException>().WithMessage(LibraryLock.IsBeingUpdated);

            Read("240517_001").Should().Equal("240517_001: ");
        }
    }
}
