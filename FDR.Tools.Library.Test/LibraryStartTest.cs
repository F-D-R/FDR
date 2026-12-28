using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using AwesomeAssertions;
using Newtonsoft.Json;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    [Platform("Win")]
    public class LibraryStartTest : LibraryTestBase
    {
        private const string Heron = "240517_001 Heron";

        private sealed class TestClock : TimeProvider
        {
            public override DateTimeOffset GetUtcNow() => new(2026, 12, 28, 10, 11, 12, TimeSpan.Zero);

            public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        }

        private readonly LibraryCache cache = new();

        private string Folder => Path.Combine(tempFolderPath, "backup");

        private string BackupPath => Path.Combine(Folder, "library.backup.db");

        private string KeptPath => LibraryPath + ".replaced-20261228-101112";

        private LibraryBackup Backup => new(LibraryPath, Folder) { Computer = "notebook", Clock = new TestClock() };

        private LibraryStart StartWith(LibraryBackup? backup) => new(LibraryPath, backup) { Clock = new TestClock() };

        private LibraryStart Start => StartWith(Backup);

        // A library with a title and its backup
        public override void SetUp()
        {
            base.SetUp();
            Add("240517_001", "10:11:12.34", "240517_001.jpg");
            TestFastStone.Execute(LibraryPath, "update picture set title_en = 'Heron'");
            database.Dispose();
            Directory.CreateDirectory(Folder);
            Backup.Make(_ => true, false, CancellationToken.None);
        }

        private static string TitlesIn(string path) => (string)TestFastStone.Scalar(path, "select group_concat(id || ' ' || coalesce(title_en, '-')) from picture")!;

        private static string? InfoIn(string path, string name) => TestFastStone.Scalar(path, "select value from info where name = $name", ("name", name)) as string;

        private void Damage(string path)
        {
            // Of the file's rows, which are read only by the pages that show them
            var page = (int)(long)TestFastStone.Scalar(path, "select rootpage from sqlite_master where name = 'file'")!;
            using var file = new FileStream(path, FileMode.Open, FileAccess.Write);
            file.Position = (page - 1) * 4096;
            file.Write(Enumerable.Repeat((byte)0xFF, 4096).ToArray());
        }

        // The file's name is in its row and in an index, which don't agree anymore
        private void DamageAnIndex()
        {
            var content = File.ReadAllBytes(LibraryPath);
            content[content.AsSpan().LastIndexOf(Encoding.UTF8.GetBytes("240517_001.jpg")) + 9] = (byte)'2';
            File.WriteAllBytes(LibraryPath, content);
        }

        private string[] FilesLeft() => Directory.GetFiles(tempFolderPath).Select(path => Path.GetFileName(path)).Where(name => name != "library.db.backup.json").Order().ToArray();

        [Test]
        public void TheConditionTellsWhatTheUserHas()
        {
            Start.ConditionBy(cache).Should().Be(LibraryCondition.Works);
            TestFastStone.Execute(LibraryPath, "delete from file; delete from picture");
            Start.ConditionBy(cache).Should().Be(LibraryCondition.WithoutPictures);
            File.WriteAllText(LibraryPath, "");
            Start.ConditionBy(cache).Should().Be(LibraryCondition.NotThere);
            File.Delete(LibraryPath);
            Start.ConditionBy(cache).Should().Be(LibraryCondition.NotThere);
            File.WriteAllText(LibraryPath, new string('a', 5000));
            Start.ConditionBy(cache).Should().Be(LibraryCondition.Damaged);
        }

        [Test]
        public void AnUnchangedFileIsCheckedOnlyOnce()
        {
            var modified = File.GetLastWriteTimeUtc(LibraryPath);
            Start.ConditionBy(cache).Should().Be(LibraryCondition.Works);
            Damage(LibraryPath);
            File.SetLastWriteTimeUtc(LibraryPath, modified);

            Start.ConditionBy(cache).Should().Be(LibraryCondition.Works);
            File.SetLastWriteTimeUtc(LibraryPath, modified.AddSeconds(1));
            Start.ConditionBy(cache).Should().Be(LibraryCondition.Damaged);
        }

        [Test]
        public void ADamageInsideIsFoundToo()
        {
            Damage(LibraryPath);

            Start.ConditionBy(cache).Should().Be(LibraryCondition.Damaged);
            LibraryFolders.Read(LibraryPath).Should().ContainSingle("it can still be opened");
            var message = $"The library {LibraryPath} is damaged. The web's Library page shows what you can do.";
            FluentActions.Invoking(() => LibraryPictures.Read(LibraryPath)).Should().Throw<DamagedLibraryException>().WithMessage(message);
            FluentActions.Invoking(() => new LibraryChanges().RemoveMissing(LibraryPath, 1, false)).Should().Throw<DamagedLibraryException>().WithMessage(message);
            FluentActions.Invoking(() => new LibraryUpdate(new MemoryReporter(), new AppConfig(), LibraryPath).Update(new DirectoryInfo(tempFolderPath), CancellationToken.None)).Should().Throw<DamagedLibraryException>().WithMessage(message);
        }

        // The backup compares the indexes too, which the page would take too long for
        [Test]
        public void ADamageOnlyTheBackupFindsCounts()
        {
            DamageAnIndex();
            new LibraryChanges().SaveLanguages(LibraryPath, LibraryLanguage.Read(LibraryPath)!, [new("en", "English (UK)")]);
            Start.ConditionBy(cache).Should().Be(LibraryCondition.Works);

            Backup.Make(_ => true, false, CancellationToken.None);

            Start.ConditionBy(cache).Should().Be(LibraryCondition.Damaged);
            StartWith(null).ConditionBy(cache).Should().Be(LibraryCondition.Works);
            Start.FromTheBackup().Should().Be(KeptPath);
            Start.ConditionBy(cache).Should().Be(LibraryCondition.Works);
        }

        [Test]
        public void TheBackupTellsOfADamageUntilItWorksAgain()
        {
            new LibraryChanges().SaveLanguages(LibraryPath, LibraryLanguage.Read(LibraryPath)!, [new("en", "English (UK)")]);
            var before = File.ReadAllBytes(LibraryPath);
            Damage(LibraryPath);
            Backup.Make(_ => true, false, CancellationToken.None);
            var state = Backup.State()!;
            (state.IsLibraryDamaged, state.Error).Should().Be((true, "The backup couldn't be made: the library is damaged."));

            // The user put a good one back
            File.WriteAllBytes(LibraryPath, before);
            Backup.Make(_ => true, false, CancellationToken.None);
            state = Backup.State()!;
            (state.IsLibraryDamaged, state.Error, state.IsNeeded).Should().Be((false, null, false));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AMissingLibraryStartsFromItsBackup(bool isPlaceGone)
        {
            var id = InfoIn(LibraryPath, "library_id");
            File.Delete(LibraryPath);
            var path = isPlaceGone ? Path.Combine(tempFolderPath, "new", "photos.db") : LibraryPath;
            var backup = new LibraryBackup(path, Folder) { Computer = "desktop", Clock = new TestClock() };

            new LibraryStart(path, backup).FromTheBackup().Should().BeNull();

            TitlesIn(path).Should().Be(Heron);
            InfoIn(path, "came_from").Should().Be(id);
            InfoIn(path, "library_id").Should().HaveLength(32).And.NotBe(id);
            (InfoIn(path, "backup_computer"), InfoIn(path, "backup_time")).Should().Be((null, null));
            InfoIn(BackupPath, "library_id").Should().Be(id, "the backup isn't changed by it");
            Directory.GetFiles(Path.GetDirectoryName(path)!).Should().BeSubsetOf([path, LibraryPath + ".backup.json"]);

            // It goes on with the backup
            backup.Make(_ => true, false, CancellationToken.None);
            backup.State()!.IsNeeded.Should().BeFalse();
            InfoIn(BackupPath, "library_id").Should().Be(InfoIn(path, "library_id"));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ADamagedLibraryIsKeptUnderAnotherName(bool isFromTheBackup)
        {
            Damage(LibraryPath);
            var damaged = File.ReadAllBytes(LibraryPath);

            (isFromTheBackup ? Start.FromTheBackup() : Start.Empty()).Should().Be(KeptPath);

            File.ReadAllBytes(KeptPath).Should().Equal(damaged);
            FilesLeft().Should().Equal("library.db", "library.db.replaced-20261228-101112");
            if (isFromTheBackup) TitlesIn(LibraryPath).Should().Be(Heron);
            else Start.ConditionBy(cache).Should().Be(LibraryCondition.WithoutPictures);
        }

        // Marked as finished, so SQLite leaves it when it only opens the library
        private const string FinishedJournal = "\0changes";

        // SQLite would write what's in it into the new library
        [Test]
        public void AJournalLeftBehindGoesWithTheOldFile()
        {
            File.WriteAllText(LibraryPath, new string('a', 5000));
            File.WriteAllText(LibraryPath + "-journal", FinishedJournal);
            Start.FromTheBackup();
            File.ReadAllText(KeptPath + "-journal").Should().Be(FinishedJournal);
            FilesLeft().Should().Equal("library.db", "library.db.replaced-20261228-101112", "library.db.replaced-20261228-101112-journal");

            foreach (var path in FilesLeft()) File.Delete(Path.Combine(tempFolderPath, path));
            File.WriteAllText(LibraryPath + "-journal", "changes");
            Start.FromTheBackup().Should().BeNull();
            FilesLeft().Should().Equal("library.db", "library.db.replaced-20261228-101112-journal");
        }

        [Test]
        public void AnEmptyOneCanStillStartFromTheBackup()
        {
            File.Delete(LibraryPath);
            Start.Empty().Should().BeNull();
            Start.CheckBeforeAnUpdate();
            LibraryLanguage.Read(LibraryPath).Should().Equal(new LibraryLanguage("en", "English"));

            Start.FromTheBackup().Should().Be(KeptPath);

            TitlesIn(LibraryPath).Should().Be(Heron);
        }

        [Test]
        public void AWorkingLibraryIsntReplaced()
        {
            var before = File.ReadAllBytes(LibraryPath);

            foreach (var start in new System.Action[] { () => Start.FromTheBackup(), () => Start.Empty() })
                start.Should().Throw<InvalidDataException>().WithMessage("The library works, so it isn't replaced. Reload the page.");

            File.ReadAllBytes(LibraryPath).Should().Equal(before);
            FilesLeft().Should().Equal("library.db");
        }

        [Test]
        public void ANewerVersionsLibraryIsntReplaced()
        {
            TestFastStone.Execute(LibraryPath, "pragma user_version = 1000");

            FluentActions.Invoking(() => Start.Empty()).Should().Throw<InvalidDataException>().WithMessage("*made by a newer version of the program*");
            FluentActions.Invoking(() => Start.ConditionBy(cache)).Should().Throw<InvalidDataException>();

            FilesLeft().Should().Equal("library.db");
        }

        [TestCase("text", "*library.backup.db isn't a photo library, or it's damaged.")]
        [TestCase("newer", "*library.backup.db was made by a newer version of the program, which this one can't open.")]
        [TestCase("damaged", "The backup *library.backup.db is damaged, so the library can't be started from it.")]
        [TestCase("another database", "*library.backup.db isn't a photo library, or it's damaged.")]
        [TestCase("gone", "*library.backup.db isn't there anymore.")]
        [TestCase("folder gone", "The backup folder couldn't be reached: the folder * isn't there.")]
        public void ABackupThatCantBeUsedLeavesEverything(string backup, string error)
        {
            File.WriteAllText(LibraryPath, new string('a', 5000));
            if (backup == "text") File.WriteAllText(BackupPath, new string('b', 5000));
            else if (backup == "newer") TestFastStone.Execute(BackupPath, "pragma user_version = 1000");
            else if (backup == "damaged") Damage(BackupPath);
            else if (backup == "another database")
            {
                File.Delete(BackupPath);
                TestFastStone.Execute(BackupPath, "create table something (id integer)");
            }
            else if (backup == "gone") File.Delete(BackupPath);
            else Directory.Delete(Folder, true);

            FluentActions.Invoking(() => Start.FromTheBackup()).Should().Throw<Exception>().WithMessage(error);

            File.ReadAllText(LibraryPath).Should().Be(new string('a', 5000));
            FilesLeft().Should().Equal("library.db");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void WhatCantBeMovedStaysWhereItIs(bool isInUse)
        {
            File.WriteAllText(LibraryPath, new string('a', 5000));
            File.WriteAllText(LibraryPath + "-journal", FinishedJournal);
            // The library is moved before its journal can't be
            if (!isInUse) File.WriteAllText(KeptPath + "-journal", "another");

            using (isInUse ? new FileStream(LibraryPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite) : null)
                FluentActions.Invoking(() => Start.FromTheBackup()).Should().Throw<IOException>();

            File.ReadAllText(LibraryPath).Should().Be(new string('a', 5000));
            File.ReadAllText(LibraryPath + "-journal").Should().Be(FinishedJournal);
            FilesLeft().Should().Equal(isInUse ? ["library.db", "library.db-journal"] : ["library.db", "library.db-journal", "library.db.replaced-20261228-101112-journal"]);
        }

        [Test]
        public void ItWaitsForAnUpdateAndForTheBackup()
        {
            File.Delete(LibraryPath);
            using (LibraryLock.Take(LibraryPath, "")) FluentActions.Invoking(() => Start.Empty()).Should().Throw<IOException>().WithMessage("The library is being updated. Try it again when that's done.");
            using (LibraryBackup.TakeLock(LibraryPath, "")) FluentActions.Invoking(() => Start.Empty()).Should().Throw<IOException>().WithMessage("The backup of the library is being made. Try it again when that's done.");
            File.Exists(LibraryPath).Should().BeFalse();
        }

        [Test]
        public void ABackupOfAnEarlierVersionIsConvertedOnlyInTheLibrary()
        {
            TestFastStone.Execute(BackupPath, """
                drop table keyword; alter table language rename to before; create table language (code text primary key, position integer not null);
                insert into language select code, position from before; drop table before; pragma user_version = 1
                """);
            var before = File.ReadAllBytes(BackupPath);
            File.Delete(LibraryPath);

            Start.FromTheBackup();

            LibraryLanguage.Read(LibraryPath).Should().Equal(new LibraryLanguage("en", "English"));
            TitlesIn(LibraryPath).Should().Be(Heron);
            File.ReadAllBytes(BackupPath).Should().Equal(before);
        }

        [Test]
        public void TheFolderTellsOfItsBackup()
        {
            Backup.Find().Should().Be(new LibraryBackupFile(BackupPath) { Computer = "notebook", Made = new DateTime(2026, 12, 28, 10, 11, 12) });
            // A copy made by hand
            File.Copy(LibraryPath, BackupPath, true);
            Backup.Find().Should().Be(new LibraryBackupFile(BackupPath));
            File.Delete(BackupPath);
            Backup.Find().Should().BeNull();
        }

        [Test]
        public void AnUpdateOfAnEarlierVersionsLibraryRenewsTheBackupFirst()
        {
            File.Delete(BackupPath);
            File.Delete(LibraryPath + ".backup.json");
            TestFastStone.Execute(LibraryPath, "drop table keyword; pragma user_version = 2");

            Start.CheckBeforeAnUpdate();

            TestFastStone.Scalar(BackupPath, "pragma user_version").Should().Be(2L);
            TestFastStone.Scalar(LibraryPath, "pragma user_version").Should().Be(3L);
            TitlesIn(BackupPath).Should().Be(Heron);
        }

        [Test]
        public void AnUpdateMakesALibraryOnlyIfThereIsNoBackup()
        {
            Start.CheckBeforeAnUpdate();
            File.Delete(LibraryPath);
            var made = new DateTime(2026, 12, 28, 10, 11, 12, DateTimeKind.Utc).ToLocalTime();
            FluentActions.Invoking(() => Start.CheckBeforeAnUpdate()).Should().Throw<InvalidDataException>()
                .WithMessage($"There's no library at {LibraryPath}, but there's a backup of one: {BackupPath}, made on the computer notebook at {made:yyyy-MM-dd HH:mm}. The web's Library page can start the library from it, or start an empty one.");

            StartWith(null).CheckBeforeAnUpdate();
            File.Delete(BackupPath);
            Start.CheckBeforeAnUpdate();
            Directory.Delete(Folder);
            FluentActions.Invoking(() => Start.CheckBeforeAnUpdate()).Should().Throw<InvalidDataException>()
                .WithMessage($"There's no library at {LibraryPath}, and it can't be started from its backup now. The backup folder couldn't be reached: the folder {Folder} isn't there. The web's Library page can start an empty one.");
            File.Exists(LibraryPath).Should().BeFalse();
        }

        [Test]
        public void ItUsesTheConfigurationsFilesPlaces()
        {
            var path = Path.Combine(tempFolderPath, "service", "configurations.json");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, $$"""{ "LibraryDatabaseFile": {{JsonConvert.ToString(LibraryPath)}}, "LibraryBackupFolder": {{JsonConvert.ToString(Folder)}} }""");
            File.Delete(LibraryPath);

            new ConfigService(TestPlatform, tempFolderPath, path).LibraryStart.FromTheBackup();

            TitlesIn(LibraryPath).Should().Be(Heron);
        }
    }
}
