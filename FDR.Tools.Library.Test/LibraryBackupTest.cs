using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using AwesomeAssertions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    [Platform("Win")]
    public class LibraryBackupTest : LibraryTestBase
    {
        private const string Heron = "240517_001 Heron";

        private sealed class TestClock : TimeProvider
        {
            public DateTime Now { get; set; } = new(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc);

            public override DateTimeOffset GetUtcNow() => Now;
        }

        private readonly LibraryLanguage[] english = [new("en", "English")];
        private TestClock clock = null!;
        private int looks;

        private string Folder => Path.Combine(tempFolderPath, "backup");

        private string BackupPath => Path.Combine(Folder, "library.backup.db");

        public override void SetUp()
        {
            base.SetUp();
            Add("240517_001", "10:11:12.34", "240517_001.jpg");
            TestFastStone.Execute(LibraryPath, "update picture set title_en = 'Heron'");
            database.Dispose();
            Directory.CreateDirectory(Folder);
            clock = new TestClock();
            looks = 0;
        }

        private LibraryBackup BackupOf(string libraryPath, string computer = "notebook", Func<string, bool>? folderExists = null, System.Action<string>? written = null, string? folder = null) => new(libraryPath, folder ?? Folder)
        {
            Computer = computer, Clock = clock, Written = written, TimeLimit = TimeSpan.FromMilliseconds(folderExists == null ? 5000 : 200),
            FolderExists = path =>
            {
                looks++;
                return (folderExists ?? Directory.Exists)(path);
            }
        };

        private LibraryBackupState Make(LibraryBackup backup, bool withReplacingAnother = false)
        {
            backup.Make(_ => true, withReplacingAnother, CancellationToken.None);
            return backup.State()!;
        }

        private LibraryBackupState Make() => Make(BackupOf(LibraryPath));

        // As the user would do on the page Languages
        private void ChangeTheLibrary(string path) => new LibraryChanges().SaveLanguages(path, LibraryLanguage.Read(path)!, english);

        private void ChangeTheLibrary() => ChangeTheLibrary(LibraryPath);

        private static void SetTitle(string path, string title) => TestFastStone.Execute(path, "update picture set title_en = $title", ("title", title));

        private static string TitlesIn(string path) => (string)TestFastStone.Scalar(path, "select group_concat(id || ' ' || coalesce(title_en, '-')) from picture")!;

        private static string? InfoIn(string path, string name) => TestFastStone.Scalar(path, "select value from info where name = $name", ("name", name)) as string;

        private void ShouldHaveNoLeftovers()
        {
            Directory.GetFiles(Folder).Should().BeSubsetOf([BackupPath]);
            Directory.GetFiles(tempFolderPath).Select(Path.GetFileName).Should().BeSubsetOf(["library.db", "library.db.backup.json", "copy.db", "copy.db.backup.json", "second.db", "second.db.backup.json"]);
        }

        [Test]
        public void TheFirstOneIsMadeWithEverythingInTheLibrary()
        {
            var before = BackupOf(LibraryPath).State()!;
            before.Should().Be(new LibraryBackupState(BackupPath) { IsNeeded = true });

            var state = Make();

            state.Should().Be(new LibraryBackupState(BackupPath) { LastBackup = clock.Now });
            TitlesIn(BackupPath).Should().Be(Heron);
            TestFastStone.Scalar(BackupPath, "select name from file").Should().Be("240517_001.jpg");
            InfoIn(BackupPath, "backup_computer").Should().Be("notebook");
            InfoIn(BackupPath, "backup_time").Should().Be("2026-12-28T10:00:00");
            InfoIn(BackupPath, "library_id").Should().Be(InfoIn(LibraryPath, "library_id")).And.HaveLength(32);
            InfoIn(LibraryPath, "backup_computer").Should().BeNull();
            ShouldHaveNoLeftovers();
        }

        [Test]
        public void ItsMadeAgainOnlyWhenTheUserChangedSomething()
        {
            Make();
            var first = File.ReadAllBytes(BackupPath);
            clock.Now = clock.Now.AddHours(1);
            // Not counted, as an update's
            SetTitle(LibraryPath, "Grey heron");

            Make().IsNeeded.Should().BeFalse();
            File.ReadAllBytes(BackupPath).Should().Equal(first);

            ChangeTheLibrary();
            BackupOf(LibraryPath).State()!.Should().Be(new LibraryBackupState(BackupPath) { LastBackup = clock.Now.AddHours(-1), IsNeeded = true });

            Make().Should().Be(new LibraryBackupState(BackupPath) { LastBackup = clock.Now });
            TitlesIn(BackupPath).Should().Be("240517_001 Grey heron");
            ShouldHaveNoLeftovers();
        }

        private const string Version2 = "drop table keyword; pragma user_version = 2";
        private const string Version1 = "drop table keyword; drop table language; create table language (code text primary key, position integer not null); insert into language values ('en', 1); pragma user_version = 1";

        private static object? VersionOf(string path) => TestFastStone.Scalar(path, "pragma user_version");

        // An older program can still open the backup then
        [TestCase(Version1, 1L)]
        [TestCase(Version2, 2L)]
        public void AnEarlierVersionsIsMadeBeforeItsStructureChanges(string conversion, long version)
        {
            Make();
            ChangeTheLibrary();
            SetTitle(LibraryPath, "Grebe");
            TestFastStone.Execute(LibraryPath, conversion);

            BackupOf(LibraryPath).MakeBeforeTheStructureChanges(_ => true, CancellationToken.None);

            TitlesIn(BackupPath).Should().Be("240517_001 Grebe");
            (VersionOf(BackupPath), VersionOf(LibraryPath)).Should().Be((version, version));
            ShouldHaveNoLeftovers();

            // Everything is in it already
            var made = File.GetLastWriteTimeUtc(BackupPath);
            BackupOf(LibraryPath).MakeBeforeTheStructureChanges(_ => true, CancellationToken.None);
            File.GetLastWriteTimeUtc(BackupPath).Should().Be(made);

            BackupOf(LibraryPath).State()!.IsNeeded.Should().BeFalse();
            VersionOf(LibraryPath).Should().Be(3L);
        }

        [TestCase("select 1")]
        [TestCase("delete from file; delete from picture; " + Version2)]
        public void NoneIsMadeWithoutAChangeOfTheStructureOrWithoutPictures(string change)
        {
            TestFastStone.Execute(LibraryPath, change);
            BackupOf(LibraryPath).MakeBeforeTheStructureChanges(_ => true, CancellationToken.None);
            File.Exists(BackupPath).Should().BeFalse();
        }

        // E.g. of a library at the place the user has just chosen
        [Test]
        public void AnyOtherBackupDoesntChangeTheStructureEither()
        {
            TestFastStone.Execute(LibraryPath, Version2);

            BackupOf(LibraryPath).Make(_ => true, false, CancellationToken.None);

            (VersionOf(BackupPath), VersionOf(LibraryPath)).Should().Be((2L, 2L));
            TitlesIn(BackupPath).Should().Be(Heron);
        }

        [Test]
        public void ItWaitsUntilItsDue()
        {
            var asked = 0;
            BackupOf(LibraryPath).Make(state =>
            {
                asked++;
                state.IsNeeded.Should().BeTrue();
                return false;
            }, false, CancellationToken.None);

            asked.Should().Be(1);
            (File.Exists(BackupPath), looks).Should().Be((false, 0));

            Make();
            BackupOf(LibraryPath).Make(_ => throw new InvalidOperationException("It isn't needed."), false, CancellationToken.None);
        }

        [TestCase(null, true)]
        [TestCase(23, false)]
        [TestCase(25, true)]
        public void ASaveMakesOneIfTheLastIsOlderThanADay(int? hours, bool isDue)
        {
            LibraryBackup.IsDueAfterASave(new LibraryBackupState(BackupPath) { LastBackup = hours is { } old ? clock.Now.AddHours(-old) : null }, clock.Now).Should().Be(isDue);
        }

        [Test]
        public void OnlyChangesOfTheUserAreCountedAndTold()
        {
            var changes = new LibraryChanges();
            var told = 0;
            changes.Changed += () => told++;
            TestFastStone.Execute(LibraryPath, "update file set missing_since = '2024-06-01T10:00:00'");

            changes.RemoveMissing(LibraryPath, 1, false).Should().Equal("240517_001");
            (told, InfoIn(LibraryPath, "user_changes")).Should().Be((0, null), "nothing was removed, as a text would be lost");
            FluentActions.Invoking(() => changes.RemoveMissing(LibraryPath, 2, false)).Should().Throw<InvalidDataException>();
            (told, InfoIn(LibraryPath, "user_changes")).Should().Be((0, null));

            changes.SaveLanguages(LibraryPath, english, english);
            changes.RemoveMissing(LibraryPath, 1, true);
            (told, InfoIn(LibraryPath, "user_changes")).Should().Be((2, "2"));
        }

        [Test]
        public void AFolderThatIsntThereIsLookedAtAgainAfterAPause()
        {
            Make();
            ChangeTheLibrary();
            Directory.Move(Folder, Folder + "-away");
            looks = 0;

            var state = Make();
            state.Should().Be(new LibraryBackupState(BackupPath) { LastBackup = clock.Now, IsNeeded = true, Error = $"The backup folder couldn't be reached: the folder {Folder} isn't there." });

            Directory.Move(Folder + "-away", Folder);
            clock.Now = clock.Now.AddMinutes(4);
            Make().Should().Be(state);
            looks.Should().Be(1);

            clock.Now = clock.Now.AddMinutes(2);
            Make().Should().Be(new LibraryBackupState(BackupPath) { LastBackup = clock.Now });
            looks.Should().Be(2);
        }

        [Test]
        public void ThePauseDoesntHoldUpWhatTheUserAsksFor()
        {
            Directory.Move(Folder, Folder + "-away");
            Make().Error.Should().NotBeNull();
            Directory.Move(Folder + "-away", Folder);

            Make(BackupOf(LibraryPath), true).Should().Be(new LibraryBackupState(BackupPath) { LastBackup = clock.Now });

            ChangeTheLibrary();
            Make().IsNeeded.Should().BeFalse("the folder was reached since");
        }

        [Test]
        public void AFolderThatDoesntAnswerIsGivenUp()
        {
            using var answered = new ManualResetEventSlim();
            try
            {
                Make(BackupOf(LibraryPath, "notebook", _ =>
                {
                    answered.Wait();
                    return true;
                })).Error.Should().Be("The backup folder couldn't be reached: it didn't answer within 0.2 s.");
            }
            finally
            {
                answered.Set();
            }
        }

        [Test]
        public void AnotherFolderIsTriedAtOnceAndGetsItsFirstOne()
        {
            Make();
            var other = Path.Combine(tempFolderPath, "other");
            Make(BackupOf(LibraryPath, "notebook", null, null, other)).Error.Should().NotBeNull();
            Directory.CreateDirectory(other);

            var state = Make(BackupOf(LibraryPath, "notebook", null, null, Folder));
            state.LastBackup.Should().Be(clock.Now, "the note is of the other folder now, so it's made again");
            Make(BackupOf(LibraryPath, "notebook", null, null, other)).LastBackup.Should().Be(clock.Now);
            TitlesIn(Path.Combine(other, "library.backup.db")).Should().Be(Heron);
        }

        private string MakeAnotherLibrary(string name)
        {
            var path = Path.Combine(tempFolderPath, name);
            using var other = LibraryDatabase.Open(path);
            other.InTransaction(() => other.Save(new LibraryPicture("250101_007")));
            return path;
        }

        [Test]
        public void ABackupOfAnotherLibraryIsReplacedOnlyIfTheUserWantsThat()
        {
            var other = MakeAnotherLibrary("second.db");
            Make(BackupOf(other, "desktop"));
            var made = clock.Now;
            clock.Now = clock.Now.AddHours(1);

            var state = Make();
            state.Should().Be(new LibraryBackupState(BackupPath) { IsNeeded = true, IsOfAnother = true, OtherComputer = "desktop", OtherMade = made });
            TitlesIn(BackupPath).Should().Be("250101_007 -");

            Make(BackupOf(LibraryPath), true).Should().Be(new LibraryBackupState(BackupPath) { LastBackup = clock.Now });
            TitlesIn(BackupPath).Should().Be(Heron);
        }

        [TestCase("text")]
        [TestCase("database")]
        [TestCase("without its ID")]
        public void AnyOtherFileIsReplacedOnlyIfTheUserWantsThat(string content)
        {
            if (content == "text") File.WriteAllText(BackupPath, new string('a', 5000));
            else if (content == "database") TestFastStone.Execute(BackupPath, "create table something (id integer)");
            else
            {
                Make();
                TestFastStone.Execute(BackupPath, "delete from info");
                TestFastStone.Execute(LibraryPath, "delete from info");
            }
            var before = File.ReadAllBytes(BackupPath);

            Make().Should().Be(new LibraryBackupState(BackupPath) { IsNeeded = true, IsOfAnother = true });
            File.ReadAllBytes(BackupPath).Should().Equal(before);

            Make(BackupOf(LibraryPath), true).LastBackup.Should().Be(clock.Now);
            TitlesIn(BackupPath).Should().Be(Heron);
        }

        // E.g. a library copied to another computer by hand
        [Test]
        public void TheSameLibraryOnAnotherComputerDoesntReplaceIt()
        {
            Make();
            File.Copy(LibraryPath, Path.Combine(tempFolderPath, "second.db"));

            var state = Make(BackupOf(Path.Combine(tempFolderPath, "second.db"), "desktop"));

            (state.IsOfAnother, state.OtherComputer, state.OtherMade).Should().Be((true, "notebook", clock.Now));
            ChangeTheLibrary();
            Make(BackupOf(LibraryPath, "NOTEBOOK")).IsNeeded.Should().BeFalse("a computer's name is the same in any letter case");
        }

        [Test]
        public void OnlyTheFirstCopyOfALibraryGoesOnWithItsBackup()
        {
            Make();
            var (copy, second) = (Path.Combine(tempFolderPath, "copy.db"), Path.Combine(tempFolderPath, "second.db"));
            foreach (var path in new[] { copy, second }) LibraryCopy.Make(BackupPath, path).Should().BeTrue();
            InfoIn(copy, "came_from").Should().Be(InfoIn(LibraryPath, "library_id"));
            new[] { LibraryPath, copy, second }.Select(path => InfoIn(path, "library_id")).Should().OnlyHaveUniqueItems().And.NotContainNulls();
            SetTitle(copy, "In the copy");

            Make(BackupOf(copy, "desktop")).Should().Be(new LibraryBackupState(BackupPath) { LastBackup = clock.Now });
            TitlesIn(BackupPath).Should().Be("240517_001 In the copy");

            ChangeTheLibrary();
            Make().IsOfAnother.Should().BeTrue();
            Make(BackupOf(second, "desktop")).IsOfAnother.Should().BeTrue();
            ChangeTheLibrary(copy);
            Make(BackupOf(copy, "desktop")).IsNeeded.Should().BeFalse();
        }

        [Test]
        public void ALibraryKeepsTheIDOfItsFirstBackup()
        {
            InfoIn(LibraryPath, "library_id").Should().BeNull();
            Make();
            var id = InfoIn(LibraryPath, "library_id");

            ChangeTheLibrary();
            Make().IsNeeded.Should().BeFalse();

            InfoIn(LibraryPath, "library_id").Should().Be(id).And.NotBeNull();
        }

        [Test]
        public void ADamagedLibraryDoesntReplaceIt()
        {
            Make();
            ChangeTheLibrary();
            // The file's name is in its row and in an index, which don't agree anymore; it still opens
            var content = File.ReadAllBytes(LibraryPath);
            content[content.AsSpan().LastIndexOf(Encoding.UTF8.GetBytes("240517_001.jpg")) + 9] = (byte)'2';
            File.WriteAllBytes(LibraryPath, content);
            var before = File.ReadAllBytes(BackupPath);

            var state = Make();

            state.Should().Be(new LibraryBackupState(BackupPath) { LastBackup = clock.Now, IsNeeded = true, Error = "The backup couldn't be made: the library is damaged.", IsLibraryDamaged = true });
            File.ReadAllBytes(BackupPath).Should().Equal(before);
            ShouldHaveNoLeftovers();
        }

        [TestCase(0)]
        [TestCase(2_000_000)]
        public void OneThatCantBeReadBackTheSameDoesntReplaceIt(int at)
        {
            Make();
            var before = File.ReadAllBytes(BackupPath);
            // Several parts long
            SetTitle(LibraryPath, new string('é', 1_500_000));
            ChangeTheLibrary();

            var state = Make(BackupOf(LibraryPath, "notebook", null, path =>
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite);
                file.Position = at;
                var written = file.ReadByte();
                file.Position = at;
                file.WriteByte((byte)(written ^ 1));
            }));

            state.Error.Should().Be("The backup couldn't be made: what was written into the folder can't be read back the same.");
            state.IsNeeded.Should().BeTrue();
            File.ReadAllBytes(BackupPath).Should().Equal(before);
            ShouldHaveNoLeftovers();

            Make().Should().Be(new LibraryBackupState(BackupPath) { LastBackup = clock.Now });
            TitlesIn(BackupPath).Should().HaveLength(1_500_000 + "240517_001 ".Length);
        }

        [Test]
        public void AStoppedOneLeavesTheOldOne()
        {
            Make();
            ChangeTheLibrary();
            var before = File.ReadAllBytes(BackupPath);
            using var stopping = new CancellationTokenSource();

            FluentActions.Invoking(() => BackupOf(LibraryPath, "notebook", null, _ => stopping.Cancel()).Make(_ => true, false, stopping.Token)).Should().Throw<OperationCanceledException>();

            File.ReadAllBytes(BackupPath).Should().Equal(before);
            BackupOf(LibraryPath).State()!.Should().Be(new LibraryBackupState(BackupPath) { LastBackup = clock.Now, IsNeeded = true });
            ShouldHaveNoLeftovers();
        }

        [Test]
        public void ALibraryWithoutPicturesHasNothingToBackUp()
        {
            Make();
            var empty = Path.Combine(tempFolderPath, "second.db");
            LibraryDatabase.Open(empty).Dispose();

            foreach (var path in new[] { empty, Path.Combine(tempFolderPath, "none.db") })
            {
                BackupOf(path).State().Should().BeNull();
                BackupOf(path).Make(_ => true, true, CancellationToken.None);
            }

            TitlesIn(BackupPath).Should().Be(Heron);
            File.Exists(Path.Combine(tempFolderPath, "none.db")).Should().BeFalse();
        }

        [Test]
        public void OnlyOneProgramMakesItAtATime()
        {
            using (LibraryLock.Take(LibraryPath + ".backup", ""))
                Make().Should().Be(new LibraryBackupState(BackupPath) { IsNeeded = true });

            // An update goes on meanwhile, as the backup is of one moment
            using (LibraryLock.Take(LibraryPath, ""))
                Make().LastBackup.Should().Be(clock.Now);
        }

        [Test]
        public void TheLibraryIsntItsOwnBackup()
        {
            var path = Path.Combine(Folder, "library.backup.db");
            File.Copy(LibraryPath, path);

            Make(BackupOf(path)).Error.Should().Be("The backup couldn't be made: it's the library itself.");

            TitlesIn(path).Should().Be(Heron);
        }

        [Test]
        public void ThePageKnowsWhatsWrongWithAFolder()
        {
            BackupOf(LibraryPath).Place().Should().Be(new LibraryBackupPlace(null, true));
            var folder = Path.Combine(tempFolderPath, "none");
            BackupOf(LibraryPath, "notebook", null, null, folder).Place().Should().Be(new LibraryBackupPlace($"the folder {folder} isn't there", true));
            BackupOf(LibraryPath, "notebook", _ => true, null, @"\\server\share\backup").Place().Should().Be(new LibraryBackupPlace(null, false));
        }

        private ConfigService ServiceWith(string? folder)
        {
            var path = Path.Combine(tempFolderPath, "service", "configurations.json");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, $$"""{ "LibraryDatabaseFile": {{JsonConvert.ToString(LibraryPath)}}, "LibraryBackupFolder": {{JsonConvert.ToString(folder)}} }""");
            return new ConfigService(TestPlatform, tempFolderPath, path);
        }

        private static string? SettingOf(ConfigService service) => (string?)JObject.Parse(File.ReadAllText(service.ConfigPath))["LibraryBackupFolder"];

        [Test]
        public void TheFolderIsTheConfigurationsFiles()
        {
            foreach (var none in new[] { null, "", " " }) ServiceWith(none).LibraryBackup.Should().BeNull();
            Make().IsNeeded.Should().BeFalse();
            var typedOtherwise = ServiceWith($" {Folder}{Path.DirectorySeparatorChar} ").LibraryBackup!;
            typedOtherwise.State().Should().Be(new LibraryBackupState(BackupPath) { LastBackup = clock.Now }, "it's the same folder, so it isn't made again");
            var service = ServiceWith("backup");
            FluentActions.Invoking(() => service.LibraryBackup).Should().Throw<InvalidDataException>()
                .WithMessage($"The configurations file {service.ConfigPath} has an error in LibraryBackupFolder: The database backup folder \"backup\" isn't a full path: write it with its drive or share.");
            service.LibraryPath.Should().Be(LibraryPath);
        }

        [Test]
        public void TheFolderIsSavedUnlessItWasChangedMeanwhile()
        {
            var service = ServiceWith(null);
            ConfigSaveOutcome Save(string? path, string? loadedPath) => service.Save([], null, [], null, [], [], [], null, new LibraryBackupFolderChange(path, loadedPath));

            Save($" {Folder} ", " ").LibraryBackupFolderChangedMeanwhile.Should().BeFalse();
            SettingOf(service).Should().Be(Folder);

            var before = File.ReadAllText(service.ConfigPath);
            service.Save([new ConfigChange("ConvertConfigs", "small", new ConvertConfig(), null)], null, [], null, [], [], [], null, new LibraryBackupFolderChange(tempFolderPath, null)).LibraryBackupFolderChangedMeanwhile.Should().BeTrue();
            File.ReadAllText(service.ConfigPath).Should().Be(before, "nothing else is saved either");
            FluentActions.Invoking(() => Save("backup", Folder)).Should().Throw<ArgumentException>();
            SettingOf(service).Should().Be(Folder);

            Save(null, Folder).LibraryBackupFolderChangedMeanwhile.Should().BeFalse();
            SettingOf(service).Should().BeNull();
        }
    }
}
