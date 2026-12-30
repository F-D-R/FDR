using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    [Platform("Win")]
    public class LibraryChangesTest : LibraryTestBase
    {
        private const string ChangedSince = "The library was changed since this page was opened. Reload the page.";

        private static readonly JpgAndRawFolders Folders = new("", "RAW");

        private LibraryChanges changes = null!;

        public override void SetUp()
        {
            base.SetUp();
            changes = new LibraryChanges();
        }

        private LibraryProblems Problems => LibraryProblems.Read(LibraryPath, Folders)!;

        // Every file as "name of its picture", with what's special about it
        private string[] Files => database.Files().OrderBy(file => file.Name, StringComparer.Ordinal).Select(file => $"{file.Name} of {file.PictureID}{(file.Captured is { } time ? $" {time:HH:mm:ss.FF}" : "")}{(file.MissingSince != null ? ", missing" : "")}").ToArray();

        private string[] Pictures => database.Pictures().Select(picture => picture.ID).Order(StringComparer.Ordinal).ToArray();

        private LibraryRow[] Everything => database.RowsOf(Pictures, database.Files().Select(file => file.ID)).ToArray();

        private long IDOf(string name) => database.Files().Single(file => file.Name == name).ID;

        private void SetText(string field, string text, string name) => TestFastStone.Execute(LibraryPath, name.Contains('.') ? $"update file set {field} = $text where name = $name" : $"update picture set {field} = $text where id = $name", ("$text", text), ("$name", name));

        private string? TextOf(string field, string name) => TestFastStone.Scalar(LibraryPath, name.Contains('.') ? $"select {field} from file where name = $name" : $"select {field} from picture where id = $name", ("$name", name)) as string;

        // As the page does with the only case of the same shot
        private int Join(string baseName)
        {
            var names = Problems.SameShot.Single().Names;
            return changes.JoinPictures(LibraryPath, names.Select(name => name.BaseName).ToList(), names.SelectMany(name => name.Files).Select(file => file.ID).ToList(), baseName);
        }

        [TestCase("240517_001")]
        [TestCase("Lake")]
        public void OneShotBecomesOnePictureWithTheChosenName(string baseName)
        {
            Add("240517_001", "10:11:12.34", "RAW/240517_001.CR3", "240517_001.jpg");
            Add("Lake", "10:11:12.34", "web/Lake.jpg", "print/Lake.jpg");
            Add("Pond", "11:11:12.34", "Pond.jpg");

            Join(baseName);

            Files.Should().Equal($"240517_001.CR3 of {baseName}", $"240517_001.jpg of {baseName}", $"Lake.jpg of {baseName}", $"Lake.jpg of {baseName}", "Pond.jpg of Pond");
            Pictures.Should().Equal(baseName, "Pond");
            Problems.SameShot.Should().BeEmpty();
        }

        [Test]
        public void MoreThanTwoNamesBecomeOneToo()
        {
            foreach (var name in new[] { "240517_001", "Lake", "Pond" }) Add(name, "10:11:12.34", $"{name}.jpg");

            // One can be there twice, as different shots of it can each be the same as another's
            changes.JoinPictures(LibraryPath, ["240517_001", "Lake", "Pond", "Lake"], database.Files().Select(file => file.ID).ToList(), "Lake");

            Files.Should().Equal("240517_001.jpg of Lake", "Lake.jpg of Lake", "Pond.jpg of Lake");
            Pictures.Should().Equal("Lake");
        }

        // The chosen one's info first. The size is the RAW's.
        [Test]
        public void ThePictureHasTheInfoOfAllItsFiles()
        {
            AddWith("Lake", new PhotoInfo() { Captured = TimeOf("10:11:12.34"), Camera = Camera, Iso = 100, Width = 60, Height = 40 }, "Lake.jpg");
            AddWith("240517_001", new PhotoInfo() { Captured = TimeOf("10:11:12.34"), Camera = Camera, Iso = 200, Lens = "RF28mm F2.8 STM", Width = 6000, Height = 4000 }, "240517_001.CR3");
            TestFastStone.Execute(LibraryPath, "update file set width = 6000, height = 4000 where name = '240517_001.CR3'; update file set width = 60, height = 40 where name = 'Lake.jpg'");

            Join("Lake");

            database.Pictures().Single().Info.Should().Be(new PhotoInfo() { Captured = TimeOf("10:11:12.34"), Camera = Camera, Iso = 100, Lens = "RF28mm F2.8 STM", Width = 6000, Height = 4000 });
        }

        // The times of one shot can differ a little, and it isn't taken for two then
        [TestCase("10:11:12.34", "10:11:12.345", "10:11:12.34", "10:11:12.34")]
        [TestCase("10:11:12", "10:11:13", "10:11:12", "10:11:13")]
        public void AFileKeepsItsOwnTime(string time, string other, string ofPicture, string own)
        {
            Add("240517_001", time, "240517_001.DNG|#same");
            Add("Lake", other, "Lake.jpg|#same");

            Join("240517_001");

            Files.Should().Equal("240517_001.DNG of 240517_001", $"Lake.jpg of 240517_001 {own}");
            database.Pictures().Single().Info.Captured.Should().Be(TimeOf(ofPicture));
            Problems.SameName.Should().BeEmpty();
            Problems.SameShot.Should().BeEmpty();
        }

        [Test]
        public void EmptyTextsAreFilledInAndDifferentOnesAreKeptByTheFiles()
        {
            Add("240517_001", "10:11:12.34", "240517_001.jpg");
            Add("Lake", "10:11:12.34", "web/Lake.jpg", "Lake2.jpg");
            SetText("title_en", "Morning", "240517_001");
            SetText("location_en", "By the lake", "240517_001");
            SetText("title_en", "Lake", "Lake");
            SetText("location_en", "By the lake", "Lake");
            SetText("keywords_en", "lake, water", "Lake");
            SetText("title_en", "Lake on the web", "Lake2.jpg");

            Join("240517_001");

            new[] { "title_en", "location_en", "keywords_en", "description_en" }.Select(field => TextOf(field, "240517_001")).Should().Equal("Morning", "By the lake", "lake, water", null);
            new[] { "title_en", "location_en", "keywords_en", "description_en" }.Select(field => TextOf(field, "Lake.jpg")).Should().Equal("Lake", null, null, null);
            new[] { "title_en", "location_en", "keywords_en", "description_en" }.Select(field => TextOf(field, "Lake2.jpg")).Should().Equal("Lake on the web", null, null, null);
            new[] { "title_en", "location_en", "keywords_en", "description_en" }.Select(field => TextOf(field, "240517_001.jpg")).Should().OnlyContain(text => text == null);
        }

        [Test]
        public void MissingFilesGoWithTheOthers()
        {
            Add("240517_001", "10:11:12.34", "240517_001.jpg");
            Add("Lake", "10:11:12.34", "Lake.jpg", "Lake.CR3|missing 2026-12-27", "Lake2.jpg|12:00:00.5|missing 2026-12-27");

            Join("240517_001");

            Files.Should().Equal("240517_001.jpg of 240517_001", "Lake.CR3 of 240517_001, missing", "Lake.jpg of 240517_001", "Lake2.jpg of 240517_001 12:00:00.5, missing");
            Pictures.Should().Equal("240517_001");
        }

        // Its picture's info may be the one of the shot that left, so the next update reads its files again
        [TestCase("10:11:12.34", "", "|12:00:00.5", true)]
        [TestCase("12:00:00.5", "|10:11:12.34", "", false)]
        public void AnotherShotStaysWithItsPicture(string time, string timeOfTheShot, string timeOfAnother, bool isReadAgain)
        {
            Add("Lake", "10:11:12.34", "Lake.jpg|modified 2024-05-18");
            Add("IMG_0001", time, $"phone/IMG_0001.jpg|modified 2024-05-18{timeOfTheShot}", $"gone/phone/IMG_0001.jpg|missing 2026-12-27{timeOfTheShot}",
                $"camera/IMG_0001.jpg|modified 2024-05-19{timeOfAnother}", $"gone/camera/IMG_0001.jpg|missing 2026-12-27|modified 2024-05-20{timeOfAnother}");

            Join("Lake");

            database.Files().Where(file => file.PictureID == "Lake").Select(file => file.Folder).Should().BeEquivalentTo("", "phone", "gone/phone");
            database.Files().Where(file => file.PictureID == "IMG_0001").Select(file => (file.Folder, file.Modified == null)).Should().BeEquivalentTo([("camera", isReadAgain), ("gone/camera", isReadAgain)]);
            Problems.SameName.Should().BeEmpty();
        }

        [Test]
        public void UndoPutsEverythingBack()
        {
            Add("240517_001", "10:11:12.34", "240517_001.CR3", "240517_001.jpg|10:11:13");
            AddWith("Lake", new PhotoInfo() { Captured = TimeOf("10:11:12.34"), Camera = Camera, Latitude = 47.5, Longitude = 19.05, Iso = 100 }, "Lake.jpg|modified 2024-05-18", "print/Lake.CR3|missing 2026-12-27");
            Add("Pond", "10:11:12.34", "Pond.jpg", "print/Pond.jpg|12:00:00.5|modified 2024-05-18");
            SetText("title_en", "Morning", "240517_001");
            SetText("title_en", "Lake", "Lake");
            SetText("keywords_en", "lake", "Lake");
            var before = Everything;

            var number = Join("240517_001");

            Everything.Should().NotEqual(before);
            changes.TakeBack(LibraryPath, number);
            Everything.Should().Equal(before);
        }

        [Test]
        public void EachChangeIsUndoneByItsNumber()
        {
            Add("Lake", "10:11:12.34", "Lake.jpg");
            Add("Lake 2", "10:11:12.34", "Lake 2.jpg");
            var first = Join("Lake");
            Add("Pond", "11:11:12.34", "Pond.jpg");
            Add("Pond 2", "11:11:12.34", "Pond 2.jpg");
            var second = Join("Pond");

            changes.TakeBack(LibraryPath, first);

            Pictures.Should().Equal("Lake", "Lake 2", "Pond");
            changes.TakeBack(LibraryPath, second);
            Pictures.Should().Equal("Lake", "Lake 2", "Pond", "Pond 2");
        }

        [TestCase("update picture set title_en = 'Lake'")]
        [TestCase("update file set missing_since = '2026-12-27T10:00:00' where name = 'Lake.jpg'")]
        [TestCase("delete from file where name = 'Lake.jpg'")]
        [TestCase("insert into picture (id) values ('Lake')")]
        public void WhatWasChangedSinceIsntUndone(string change)
        {
            Add("240517_001", "10:11:12.34", "240517_001.jpg");
            Add("Lake", "10:11:12.34", "Lake.jpg");
            var number = Join("240517_001");
            TestFastStone.Execute(LibraryPath, change);
            var before = Everything;

            changes.Invoking(one => one.TakeBack(LibraryPath, number)).Should().Throw<InvalidDataException>().WithMessage("It can't be undone anymore, as the library was changed since. Reload the page.");

            Everything.Should().Equal(before);
        }

        [Test]
        public void AnUnknownChangeOrOneOfAnotherLibraryIsntUndone()
        {
            Add("240517_001", "10:11:12.34", "240517_001.jpg");
            Add("Lake", "10:11:12.34", "Lake.jpg");
            var number = Join("240517_001");
            var other = Path.Combine(tempFolderPath, "other.db");
            LibraryDatabase.Open(other).Dispose();

            foreach (var (path, wrong) in new[] { (LibraryPath, 0), (LibraryPath, number + 1), (other, number) })
                changes.Invoking(one => one.TakeBack(path, wrong)).Should().Throw<InvalidDataException>().WithMessage("It can't be undone anymore*");

            Pictures.Should().Equal("240517_001");
        }

        // What the page has isn't what the library has now
        [TestCase("update file set missing_since = '2026-12-27T10:00:00' where name = 'Lake.jpg'", "240517_001")]
        [TestCase("delete from file where name = 'Lake.jpg'", "240517_001")]
        [TestCase("update file set missing_since = '2026-12-27T10:00:00' where name like 'Lake%'", "240517_001")]
        [TestCase("update file set picture_id = '240517_001'", "240517_001")]
        [TestCase("update file set picture_id = '240517_001'; delete from picture where id = 'Lake'", "240517_001")]
        [TestCase("insert into picture (id) values ('Pond'); update file set picture_id = 'Pond' where name = 'Lake.jpg'; delete from picture where id = 'Lake'", "240517_001")]
        [TestCase("select 1", "Pond")]
        public void ACaseThatChangedSinceIsntJoined(string change, string baseName)
        {
            Add("240517_001", "10:11:12.34", "240517_001.jpg");
            Add("Lake", "10:11:12.34", "Lake.jpg", "Lake2.jpg");
            var ids = new[] { IDOf("240517_001.jpg"), IDOf("Lake.jpg"), IDOf("Lake2.jpg") };
            TestFastStone.Execute(LibraryPath, change);
            var before = Everything;

            changes.Invoking(one => one.JoinPictures(LibraryPath, ["240517_001", "Lake"], ids, baseName)).Should().Throw<InvalidDataException>().WithMessage(ChangedSince);

            Everything.Should().Equal(before);
        }

        [Test]
        public void NothingIsChangedWhileTheLibraryIsUpdated()
        {
            Add("240517_001", "10:11:12.34", "240517_001.jpg");
            Add("Lake", "10:11:12.34", "Lake.jpg");
            Add("Pond", "11:11:12.34", "Pond.jpg|missing 2026-12-27");
            var pond = IDOf("Pond.jpg");
            var before = Everything;
            LibraryChanges.IsBeingUpdated(LibraryPath).Should().BeFalse();

            using (LibraryLock.Take(LibraryPath, ""))
            {
                LibraryChanges.IsBeingUpdated(LibraryPath).Should().BeTrue();
                this.Invoking(test => test.Join("Lake")).Should().Throw<IOException>().WithMessage("The library is being updated. Try it again when that's done.");
                changes.Invoking(one => one.RemoveMissing(LibraryPath, pond, true)).Should().Throw<IOException>();
            }

            Everything.Should().Equal(before);
            LibraryChanges.IsBeingUpdated(LibraryPath).Should().BeFalse();
            Join("Lake");
            Pictures.Should().Equal("Lake", "Pond");
        }

        // What an update that was cut off left behind
        [Test]
        public void ALeftLockFileIsNoUpdate()
        {
            File.WriteAllText(LibraryPath + ".lock", "");

            LibraryChanges.IsBeingUpdated(LibraryPath).Should().BeFalse();
        }

        // The lock file of a change that has just ended, while another program, e.g. a virus scanner, still has it open: Windows
        // deletes it only when that one closes it, and refuses it to all others until then
        private FileStream LockFileBeingDeleted()
        {
            var path = LibraryPath + ".lock";
            using var ofTheChange = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.DeleteOnClose);
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }

        [Test]
        public void ALockFileBeingDeletedIsNoUpdate()
        {
            using var held = LockFileBeingDeleted();

            FluentActions.Invoking(() => LibraryChanges.IsBeingUpdated(LibraryPath)).Should().NotThrow().Which.Should().BeFalse();
        }

        [Test]
        public void AChangeWaitsUntilTheLockFileOfTheOneBeforeIsDeleted()
        {
            var animal = new KeywordLine("A", null, "Animal", new Dictionary<string, string>());
            using var held = LockFileBeingDeleted();

            var saving = Task.Run(() => changes.SaveKeywords(LibraryPath, [], [animal]));
            saving.Invoking(change => change.Wait(TimeSpan.FromMilliseconds(300))).Should().NotThrow().Which.Should().BeFalse();
            held.Dispose();

            saving.Wait(TimeSpan.FromSeconds(5)).Should().BeTrue();
            LibraryKeywords.Read(LibraryPath)!.Lines.Should().Equal(animal);
        }

        [Test]
        public void WithoutALibraryNothingIsChangedAndNoneIsMade()
        {
            var path = Path.Combine(tempFolderPath, "none.db");

            changes.Invoking(one => one.RemoveMissing(path, 1, true)).Should().Throw<InvalidDataException>().WithMessage(ChangedSince);

            File.Exists(path).Should().BeFalse();
        }

        [Test]
        public void AFoldersMissingFilesAreRemoved()
        {
            Add("240517_001", "10:11:12.34", "a/240517_001.jpg|missing 2026-12-27", "a/RAW/240517_001.CR3|missing 2026-12-27");
            Add("240517_002", "10:11:13.34", "a/240517_002.jpg|missing 2026-12-27");
            Add("240517_003", "10:11:14.34", "a/240517_003.jpg");

            changes.RemoveMissing(LibraryPath, new PictureFolder("<library>/Photos", "a"), 2, false).Should().BeEmpty();

            Files.Should().Equal("240517_001.CR3 of 240517_001, missing", "240517_003.jpg of 240517_003");
            Pictures.Should().Equal("240517_001", "240517_003");
        }

        [Test]
        public void OneMissingFileIsRemoved()
        {
            Add("240517_001", "10:11:12.34", "240517_001.jpg|missing 2026-12-27");
            Add("240517_002", "10:11:13.34", "240517_002.jpg|missing 2026-12-27");

            changes.RemoveMissing(LibraryPath, IDOf("240517_001.jpg"), false).Should().BeEmpty();

            Files.Should().Equal("240517_002.jpg of 240517_002, missing");
            Pictures.Should().Equal("240517_002");
        }

        // The texts of 001 are still there with its RAW
        [Test]
        public void TextsAreLostOnlyIfThatsAllowed()
        {
            Add("240517_001", "10:11:12.34", "240517_001.jpg|missing 2026-12-27", "RAW/240517_001.CR3");
            Add("240517_002", "10:11:13.34", "240517_002.jpg|missing 2026-12-27");
            Add("240517_003", "10:11:14.34", "240517_003.jpg|missing 2026-12-27", "RAW/240517_003.CR3|missing 2026-12-27");
            Add("240517_004", "10:11:15.34", "240517_004.jpg|missing 2026-12-27");
            foreach (var name in new[] { "240517_001", "240517_002", "240517_003.jpg" }) SetText("title_en", "Lake", name);
            var before = Everything;
            var folder = new PictureFolder("<library>/Photos", "");

            changes.RemoveMissing(LibraryPath, folder, 4, false).Should().Equal("240517_002", "240517_003.jpg");

            Everything.Should().Equal(before);
            changes.RemoveMissing(LibraryPath, folder, 4, true).Should().Equal("240517_002", "240517_003.jpg");
            Files.Should().Equal("240517_001.CR3 of 240517_001", "240517_003.CR3 of 240517_003, missing");
            Pictures.Should().Equal("240517_001", "240517_003");
        }

        // Found again by an update, or more of the folder missing now
        [Test]
        public void WhatIsntMissingAsThePageSaysIsntRemoved()
        {
            Add("240517_001", "10:11:12.34", "a/240517_001.jpg");
            Add("240517_002", "10:11:13.34", "a/240517_002.jpg|missing 2026-12-27");
            var before = Everything;
            var found = IDOf("240517_001.jpg");

            changes.Invoking(one => one.RemoveMissing(LibraryPath, found, true)).Should().Throw<InvalidDataException>().WithMessage(ChangedSince);
            changes.Invoking(one => one.RemoveMissing(LibraryPath, 1000, true)).Should().Throw<InvalidDataException>().WithMessage(ChangedSince);
            changes.Invoking(one => one.RemoveMissing(LibraryPath, new PictureFolder("<library>/Photos", "a"), 2, true)).Should().Throw<InvalidDataException>().WithMessage(ChangedSince);

            Everything.Should().Equal(before);
        }

        [Test]
        public void ADamagedLibrarySaysSo()
        {
            database.Dispose();
            TestFastStone.Execute(LibraryPath, "drop table file");

            changes.Invoking(one => one.RemoveMissing(LibraryPath, 1, true)).Should().Throw<InvalidDataException>().WithMessage($"The library {LibraryPath} can't be changed: *no such table*");
        }
    }
}
