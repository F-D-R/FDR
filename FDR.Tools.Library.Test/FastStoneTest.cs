using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using NUnit.Framework;
using static FDR.Tools.Library.FastStone;

namespace FDR.Tools.Library.Test
{
    // What a file's marks in FastStone become (the table settled in B11's point 3), the names FastStone keeps a folder by, and its
    // database: opening it while FastStone is closed only, the version and the values Measure knows, folders and rows added as
    // FastStone adds them
    [TestFixture]
    public class FastStoneTest : TempFolderTestBase
    {
        // "0" unmarked, "T" the tag, "3" a rating, "T3" both; "-" no row
        private static Marks? MarksOf(string text) => text == "-" ? null : new Marks(text.Contains('T'), text.TrimStart('T') is { Length: > 0 } rating ? int.Parse(rating) : 0);

        // "2>0": Measure set 2, the file was unmarked before
        private static FileNote? NoteOf(string text) => text == "-" ? null : new FileNote(int.Parse(text.Split('>')[0]), MarksOf(text.Split('>')[1])!);

        // there, wanted, the note, replacing: the outcome, the marks written, the note after
        [TestCase("0", "2", "-", false, "Set", "2", "2>0")]
        [TestCase("0", "-1", "-", false, "Set", "T", "-1>0")]
        [TestCase("-", "2", "-", false, "Set", "2", "2>0")]
        [TestCase("-", "2", "-1>3", false, "Set", "2", "2>0")]
        [TestCase("-", "-", "2>0", false, "-", "-", "-")]
        [TestCase("3", "2", "-", false, "KeptAsSetByHand", "-", "-")]
        [TestCase("3", "2", "-", true, "Replaced", "2", "2>3")]
        [TestCase("T", "2", "-", true, "Replaced", "2", "2>T")]
        [TestCase("2", "1", "2>0", false, "Set", "1", "1>0")]
        [TestCase("2", "-1", "2>4", false, "Set", "T", "-1>4")]
        [TestCase("2", "2", "2>0", false, "Unchanged", "-", "2>0")]
        [TestCase("2", "2", "2>0", true, "Unchanged", "-", "2>0")]
        [TestCase("2", "-", "2>4", false, "PutBack", "4", "-")]
        [TestCase("T", "-", "-1>T3", true, "PutBack", "T3", "-")]
        [TestCase("4", "2", "2>0", false, "KeptAsSetByHand", "-", "2>0")]
        [TestCase("0", "2", "2>0", false, "KeptAsSetByHand", "-", "2>0")]
        [TestCase("4", "2", "2>0", true, "Replaced", "2", "2>4")]
        [TestCase("4", "-", "2>0", false, "-", "-", "2>0")]
        [TestCase("T3", "-1", "-1>0", false, "TagTakenOff", "3", "-")]
        [TestCase("T3", "-", "-1>0", false, "TagTakenOff", "3", "-")]
        [TestCase("T3", "2", "-1>0", false, "TagTakenOff", "3", "-")]
        [TestCase("T3", "-1", "-1>0", true, "Replaced", "T", "-1>T3")]
        [TestCase("T2", "2", "2>0", false, "KeptAsSetByHand", "-", "2>0")]
        [TestCase("T2", "2", "-", false, "KeptAsSetByHand", "-", "-")]
        [TestCase("4", "-", "-", false, "-", "-", "-")]
        [TestCase("2", "2", "-", false, "Unchanged", "-", "-")]
        [TestCase("2", "2", "-", true, "Unchanged", "-", "2>2")]
        public void AFilesMarksBecome(string there, string wanted, string note, bool replace, string outcome, string to, string noteAfter)
        {
            var step = StepOf(MarksOf(there), wanted == "-" ? null : int.Parse(wanted), NoteOf(note), replace);

            step.Should().Be(new Step(outcome == "-" ? null : Enum.Parse<Outcome>(outcome), MarksOf(to), NoteOf(noteAfter)));
        }

        // The JPG first, each with whether it's chosen, so a file not chosen still puts back Measure's earlier marks
        [TestCase(MarkedFiles.Jpgs, true, false)]
        [TestCase(MarkedFiles.Raws, false, true)]
        [TestCase(MarkedFiles.JpgsAndRaws, true, true)]
        public void TheFilesOfAPhotoAreItsJpgAndItsRaw(MarkedFiles files, bool jpgChosen, bool rawChosen)
        {
            FilesOf(files).Should().Equal((true, jpgChosen), (false, rawChosen));
        }

        // Each file's on its own, one of the others by its name after the RAW's; two notes with the same marks are the same, in any
        // order, so the measurements aren't written again for them, and one taken away leaves nothing behind
        [Test]
        public void APhotosNoteKeepsEachFilesOwn()
        {
            var (jpg, raw, crop, second) = (NoteOf("1>0")!, NoteOf("2>0")!, NoteOf("3>0")!, NoteOf("4>0")!);

            var note = new Note(null, null).With(true, null, jpg).With(false, null, raw).With(true, "c.jpg", crop).With(true, "m2.jpg", second);

            (note.Of(true, null), note.Of(false, null), note.Of(true, "c.jpg"), note.Of(true, "m2.jpg"), note.Of(true, "m.jpg")).Should().Be((jpg, raw, crop, second, null));
            var same = new Note(jpg, raw, new Dictionary<string, FileNote> { ["m2.jpg"] = second, ["c.jpg"] = crop });
            (note == same, note.GetHashCode() == same.GetHashCode()).Should().Be((true, true));
            (note == same.With(true, "c.jpg", second), note == same.With(true, "c.jpg", null), note.With(true, "c.jpg", null) == same, note == same.With(true, "c.jpg", null).With(true, "c2.jpg", crop)).Should().Be((false, false, false, false));
            (note == same.With(true, null, null), note == same.With(false, null, null)).Should().Be((false, false));
            note.With(true, "c.jpg", null).With(true, "m2.jpg", null).OtherJpgs.Should().BeNull();
            note.Of(true, "c.jpg").Should().Be(crop, "a note taken away is taken from a copy");
        }

        [TestCase("Best", false, null)]
        [TestCase("Sharp", false, null)]
        [TestCase("Soft", false, null)]
        [TestCase("Trash", false, "a modified JPG never gets the one for Trash")]
        [TestCase("Sharp", true, "it's a panorama, and the level is of its first photo alone")]
        [TestCase("Trash", true, "it's a panorama, and the level is of its first photo alone")]
        public void AModifiedJpgOrAPanoramaMayNotGetTheMark(string level, bool panorama, string? why)
        {
            WhyNoMark(Enum.Parse<Level>(level), panorama).Should().Be(why);
        }

        // By the range of its photos' numbers, the second as long as the first and higher
        [TestCase("250607_010-015p", "250607_010", true)]
        [TestCase("250607_010-015p2", "250607_010", true)]
        [TestCase("250607_0998-1002p", "250607_0998", true)]
        [TestCase("IMG_0010-0015", "IMG_0010", true)]
        [TestCase("IMG_0001-2", "IMG_0001", false)]
        [TestCase("IMG_0001-00015", "IMG_0001", false)]
        [TestCase("250607_010-010", "250607_010", false)]
        [TestCase("250607_010-005", "250607_010", false)]
        [TestCase("250607_010-Edit", "250607_010", false)]
        [TestCase("250607_010-", "250607_010", false)]
        [TestCase("250607_010_015p", "250607_010", false)]
        [TestCase("250607_010c-015", "250607_010", false)]
        [TestCase("250607_010m015", "250607_010", false)]
        [TestCase("250607_010", "250607_010", false)]
        [TestCase("heron-2", "heron", false)]
        public void APanoramaIsNamedByItsPhotosNumbers(string jpgName, string rawName, bool panorama)
        {
            Raw.IsPanoramaFrom(jpgName, rawName).Should().Be(panorama);
        }

        // In capitals, letter for letter, with a backslash at the end; a \\server\share path first by the drive letter mapped to
        // it, the longest share first, and as given
        [TestCase(@"F:\FDR\2026\260802_Pacsmag", "", @"F:\FDR\2026\260802_PACSMAG\")]
        [TestCase(@"F:\FDR\2026\260802_Pacsmag\", "", @"F:\FDR\2026\260802_PACSMAG\")]
        [TestCase(@"F:\FDR\2026\260823_Pécs", "", @"F:\FDR\2026\260823_PÉCS\")]
        [TestCase(@"\\nas\photo\2026\a", "", @"\\NAS\PHOTO\2026\A\")]
        [TestCase(@"\\NAS\Photo\2026\a", @"F:=\\nas\photo", @"F:\2026\A\|\\NAS\PHOTO\2026\A\")]
        [TestCase(@"\\NAS\Photo\2026\a", @"F:\=\\nas\photo\", @"F:\2026\A\|\\NAS\PHOTO\2026\A\")]
        [TestCase(@"\\nas\photo", @"F:=\\nas\photo", @"F:\|\\NAS\PHOTO\")]
        [TestCase(@"\\nas\photos\a", @"F:=\\nas\photo", @"\\NAS\PHOTOS\A\")]
        [TestCase(@"\\nas\photo\2026\a", @"F:=\\nas\photo|G:=\\nas\photo\2026", @"G:\A\|F:\2026\A\|\\NAS\PHOTO\2026\A\")]
        [TestCase(@"\\nas\photo\a", @"H:=\\nas\photo|F:=\\nas\photo", @"F:\A\|H:\A\|\\NAS\PHOTO\A\")]
        [TestCase(@"F:\a", @"F:=\\nas\photo", @"F:\A\")]
        public void AFolderIsLookedUpByTheNamesFastStoneKeepsItBy(string path, string mapped, string names)
        {
            var drives = mapped.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(pair => (pair.Split('=')[0], pair.Split('=')[1]));

            FastStoneDatabase.NamesOf(path, drives).Should().Equal(names.Split('|'));
        }

        // The system's: a program running by its name, FastStone Image Viewer's being FSViewer.exe, and each network drive with the
        // share it stands for, whatever is mapped
        [Test]
        public void TheSystemTellsWhetherFastStoneRunsAndTheDrivesMapped()
        {
            using var running = System.Diagnostics.Process.GetCurrentProcess();
            FastStoneDatabase.Runs(running.ProcessName).Should().BeTrue();
            FastStoneDatabase.Runs("No program of this name runs " + Guid.NewGuid().ToString("N")).Should().BeFalse();
            FastStoneDatabase.ProgramName.Should().Be("FSViewer");
            FastStoneDatabase.ProgramRuns().Should().Be(FastStoneDatabase.Runs("FSViewer"));
            FastStoneDatabase.MappedDrives().Should().OnlyContain(mapped => mapped.Drive.Length == 2 && mapped.Drive[1] == ':' && mapped.Share.StartsWith(@"\\"));
            FastStoneDatabase.MappedDrives().Select(mapped => mapped.Drive).Should().BeEquivalentTo(DriveInfo.GetDrives().Where(drive => drive.DriveType == DriveType.Network && drive.IsReady).Select(drive => drive.Name.TrimEnd('\\')));
        }

        // As FastStone keeps a folder's last access: the one in the user's database decoded so
        [Test]
        public void TheTimeIsPackedAsFastStoneKeepsIt()
        {
            FastStoneDatabase.PackedTimeOf(new DateTime(2026, 12, 20, 17, 53, 38)).Should().Be(1570016947);
            FastStoneDatabase.PackedTimeOf(new DateTime(1980, 1, 1, 0, 0, 1)).Should().Be((1 << 21) | (1 << 16));
            FastStoneDatabase.PackedTimeOf(new DateTime(2107, 12, 31, 23, 59, 59)).Should().Be(unchecked((int)0xFF9FBF7D));
        }

        [TestCase(false, 0, "unmarked")]
        [TestCase(true, 0, "tag")]
        [TestCase(false, 1, "1 star")]
        [TestCase(false, 3, "3 stars")]
        [TestCase(true, 1, "tag and 1 star")]
        public void AFilesMarksInWords(bool tag, int rating, string words)
        {
            Measure.WordsOf(new Marks(tag, rating)).Should().Be(words);
        }

        private string DatabaseFolder() => Path.Combine(tempFolderPath, "FSIV");

        [Test]
        public void ADatabaseNotThereIsRefused()
        {
            var path = Path.Combine(DatabaseFolder(), "FSIV.db");

            var opening = () => FastStoneDatabase.Open(path, true);

            opening.Should().Throw<FastStoneDatabase.UnavailableException>().Which.Should().Match<FastStoneDatabase.UnavailableException>(exception => !exception.Open
                && exception.Message == $"there's no FSIV.db in {DatabaseFolder()}: set the folder where FastStone keeps its database (RateSettings.FastStoneMarks.DatabaseFolder)");
        }

        [Test]
        public void AFileThatIsntADatabaseIsRefused()
        {
            Directory.CreateDirectory(DatabaseFolder());
            var path = Path.Combine(DatabaseFolder(), "FSIV.db");
            File.WriteAllText(path, "not a database, but long enough to be taken for one's header, which it isn't, at all");

            var opening = () => FastStoneDatabase.Open(path, true);

            opening.Should().Throw<FastStoneDatabase.UnavailableException>().Which.Should().Match<FastStoneDatabase.UnavailableException>(exception => !exception.Open
                && exception.Message.StartsWith("its database can't be read: "));
        }

        [TestCase(9)]
        [TestCase(11)]
        public void AnotherVersionIsRefused(long version)
        {
            var path = TestFastStone.Create(DatabaseFolder(), version);

            var opening = () => FastStoneDatabase.Open(path, false);

            opening.Should().Throw<FastStoneDatabase.UnavailableException>().WithMessage($"its database is of version {version}, which Measure doesn't know, only 10");
        }

        [Test]
        public void SeveralVersionsAreRefused()
        {
            var path = TestFastStone.Create(DatabaseFolder());
            TestFastStone.Execute(path, "INSERT INTO DBSettings VALUES (10, -1, 3)");

            var opening = () => FastStoneDatabase.Open(path, false);

            opening.Should().Throw<FastStoneDatabase.UnavailableException>().WithMessage("its database is of version 10, 10, which Measure doesn't know, only 10");
        }

        [TestCase("FileList", "ratings", "its database has no FileList.ratings, so it's of a version Measure doesn't know")]
        [TestCase("FileList", "imgSize2", "its database has no FileList.imgSize2, so it's of a version Measure doesn't know")]
        [TestCase("FolderList", "lastAccess", "its database has no FolderList.lastAccess, so it's of a version Measure doesn't know")]
        [TestCase("DBSettings", "", "its database has no DBSettings, so it's of a version Measure doesn't know")]
        public void AColumnMissingIsRefused(string table, string column, string message)
        {
            var path = TestFastStone.Create(DatabaseFolder());
            if (column == "") TestFastStone.Execute(path, $"DROP TABLE {table}");
            else TestFastStone.Execute(path, $"ALTER TABLE {table} DROP COLUMN {column}");

            var opening = () => FastStoneDatabase.Open(path, false);

            opening.Should().Throw<FastStoneDatabase.UnavailableException>().WithMessage(message);
        }

        // A tag other than on or off, or a rating outside 0 to 5, would mean another meaning: every file's checked when asked, and
        // a folder's when its marks are set; empty is taken for none
        [TestCase(2, 0, "2 and 0")]
        [TestCase(0, 6, "0 and 6")]
        [TestCase(0, -1, "0 and -1")]
        [TestCase(1, "3 stars", "1 and '3 stars'")]
        [TestCase(1.5, 0, "1.5 and 0")]
        [TestCase(0, 2.5, "0 and 2.5")]
        public void TagsAndRatingsMeasureDoesntKnowAreRefused(object tag, object rating, string found)
        {
            var path = TestFastStone.Create(DatabaseFolder());
            var odd = TestFastStone.AddFolder(path, @"F:\ODD\");
            var other = TestFastStone.AddFolder(path, @"F:\OTHER\");
            TestFastStone.AddFile(path, other, "FINE.JPG", null, null);
            TestFastStone.AddFile(path, odd, "A.JPG", tag, rating);

            var opening = () => FastStoneDatabase.Open(path, true);

            opening.Should().Throw<FastStoneDatabase.UnavailableException>().WithMessage($"its database has tags and ratings Measure doesn't know ({found}), maybe of another version");
            using var database = FastStoneDatabase.Open(path, false);
            database.Invoking(opened => opened.Check([other])).Should().NotThrow();
            database.Invoking(opened => opened.Check([other, odd])).Should().Throw<FastStoneDatabase.UnavailableException>();
        }

        // FastStone locks its database for itself while it runs
        [Test]
        public void ADatabaseLockedIsFastStoneOpen()
        {
            var path = TestFastStone.Create(DatabaseFolder());
            using var fastStone = TestFastStone.Connect(path);
            TestFastStone.Execute(fastStone, "PRAGMA locking_mode=EXCLUSIVE");
            TestFastStone.Execute(fastStone, "BEGIN EXCLUSIVE");

            var opening = () => FastStoneDatabase.Open(path, false);

            opening.Should().Throw<FastStoneDatabase.UnavailableException>().Which.Should().Match<FastStoneDatabase.UnavailableException>(exception => exception.Open
                && exception.Message == "FastStone is open, as its database is locked");
        }

        // Held by another program for itself, e.g. a backup, it can't be opened at all
        [Test]
        public void ADatabaseHeldByAnotherProgramIsRefused()
        {
            var path = TestFastStone.Create(DatabaseFolder());
            using var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

            var opening = () => FastStoneDatabase.Open(path, false);

            opening.Should().Throw<FastStoneDatabase.UnavailableException>().Which.Should().Match<FastStoneDatabase.UnavailableException>(exception => !exception.Open
                && exception.Message.StartsWith("its database can't be read: "));
        }

        // FastStone writing into it as the marks are to be written, after the checks
        [Test]
        public void ADatabaseBeingWrittenIsFastStoneOpen()
        {
            var path = TestFastStone.Create(DatabaseFolder());
            using var database = FastStoneDatabase.Open(path, true);
            using var fastStone = TestFastStone.Connect(path);
            TestFastStone.Execute(fastStone, "BEGIN IMMEDIATE");

            var beginning = () => database.Begin();

            beginning.Should().Throw<FastStoneDatabase.UnavailableException>().Which.Should().Match<FastStoneDatabase.UnavailableException>(exception => exception.Open
                && exception.Message == "FastStone is open, as its database is locked");
        }

        // By the first of its names FastStone knows, the lowest ID of the folder's entries, each row once by its name, the first
        [Test]
        public void AFolderIsFoundByTheFirstNameFastStoneKnows()
        {
            var path = TestFastStone.Create(DatabaseFolder());
            var other = TestFastStone.AddFolder(path, @"\\NAS\PHOTO\A\");
            var first = TestFastStone.AddFolder(path, @"F:\A\");
            TestFastStone.AddFolder(path, @"F:\A\");
            TestFastStone.AddFile(path, other, "X.JPG", 1, 0);
            TestFastStone.AddFile(path, first, "A.JPG", 1, 0);
            TestFastStone.AddFile(path, first, "B.JPG", 0, 3);
            TestFastStone.AddFile(path, first, "B.JPG", 1, 0);
            TestFastStone.AddFile(path, first, "C.JPG", null, null);

            using var database = FastStoneDatabase.Open(path, true);
            var found = database.Find([@"F:\A\", @"\\NAS\PHOTO\A\"]);

            found.Should().Match<FastStoneDatabase.Folder>(folder => folder.Name == @"F:\A\" && folder.ID == first);
            found.Rows.ToDictionary(row => row.Key, row => row.Value.Marks).Should().BeEquivalentTo(new Dictionary<string, Marks>
                { ["A.JPG"] = new(true, 0), ["B.JPG"] = new(false, 3), ["C.JPG"] = Marks.None });
            database.Find([@"G:\A\", @"\\NAS\PHOTO\A\"]).ID.Should().Be(other);
            database.Find([@"G:\B\", @"\\NAS\PHOTO\B\"]).Should().Match<FastStoneDatabase.Folder>(folder => folder.Name == @"G:\B\" && folder.ID == null && folder.Rows.Count == 0);
        }

        // As FastStone adds them: the folder with its last access, a bare row for a file it hasn't read, the rest 0, which FastStone
        // fills in on its next visit; marks set on a row leave its details alone; all at once
        [Test]
        public void FoldersAndRowsAreAddedAsFastStoneAddsThem()
        {
            var path = TestFastStone.Create(DatabaseFolder());
            var known = TestFastStone.AddFolder(path, @"F:\A\");
            TestFastStone.AddFile(path, known, "A.JPG", 0, 0);

            using (var database = FastStoneDatabase.Open(path, true))
            using (var transaction = database.Begin())
            {
                var added = database.AddFolder(@"F:\B\", new DateTime(2026, 12, 20, 17, 53, 38));
                database.AddRow(added, "B.JPG", new Marks(true, 0));
                database.SetMarks((long)TestFastStone.Scalar(path, "SELECT ID FROM FileList WHERE fileName = 'A.JPG'")!, new Marks(false, 2));
                transaction.Commit();
            }

            TestFastStone.FolderNames(path).Should().Equal(@"F:\A\", @"F:\B\");
            TestFastStone.Scalar(path, @"SELECT lastAccess FROM FolderList WHERE folderName = 'F:\B\'").Should().Be(1570016947L);
            TestFastStone.Scalar(path, "SELECT quote(itemNO) || quote(isFolder) || quote(XP_rating) || quote(fileTime) || quote(exifTime) || quote(fileSize) || quote(width) || quote(height) || quote(pages) || quote(imageType) || quote(imgSize1) || quote(imgSize2) || quote(img1) || quote(img2) FROM FileList WHERE fileName = 'B.JPG'")
                .Should().Be("000000000000NULLNULL");
            TestFastStone.RowsOf(path, @"F:\B\").Should().Equal(("B.JPG", 1L, 0L));
            TestFastStone.RowsOf(path, @"F:\A\").Should().Equal(("A.JPG", 0L, 2L));
            TestFastStone.Scalar(path, "SELECT fileSize FROM FileList WHERE fileName = 'A.JPG'").Should().Be(1234L);
        }

        [Test]
        public void NothingIsWrittenWithoutTheCommit()
        {
            var path = TestFastStone.Create(DatabaseFolder());

            using (var database = FastStoneDatabase.Open(path, true))
            using (database.Begin())
            {
                database.AddRow(database.AddFolder(@"F:\B\", DateTime.Now), "B.JPG", new Marks(true, 0));
            }

            TestFastStone.FolderNames(path).Should().BeEmpty();
        }
    }
}
