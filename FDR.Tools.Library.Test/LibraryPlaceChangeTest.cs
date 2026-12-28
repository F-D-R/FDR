using System;
using System.IO;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    [Platform("Win")]
    public class LibraryPlaceChangeTest : LibraryTestBase
    {
        private ConfigService service = null!;

        private string ConfigurationsPath => Path.Combine(tempFolderPath, "configurations.json");

        private string NewPath => Path.Combine(tempFolderPath, "new", "photos.db");

        private string DefaultPath => Path.Combine(TestPlatform.LocalApplicationDataFolderPath, "FDR", "library.db");

        private string? Setting => (string?)JObject.Parse(File.ReadAllText(ConfigurationsPath))["LibraryDatabaseFile"];

        public override void SetUp()
        {
            base.SetUp();
            Add("240517_001", "10:11:12.34", "240517_001.jpg");
            TestFastStone.Execute(LibraryPath, "update picture set title_en = 'Heron'");
            database.Dispose();
            File.WriteAllText(ConfigurationsPath, $$"""{ "FormatVersion": 1, "LibraryDatabaseFile": {{JsonConvert.ToString(LibraryPath)}}, "ConvertConfigs": { "jpg": { "FilenamePattern": "{name}" } } }""");
            service = new ConfigService(TestPlatform, tempFolderPath, ConfigurationsPath);
        }

        private ConfigSaveOutcome Save(string? path, string? loadedPath) => service.Save([], null, [], null, [], [], [], new LibraryDatabaseFileChange(path, loadedPath), null);

        private ConfigSaveOutcome Save(string? path) => Save(path, LibraryPath);

        private static string TitlesIn(string path) => (string)TestFastStone.Scalar(path, "select group_concat(id || ' ' || coalesce(title_en, '-')) from picture")!;

        private void MakeAnotherLibrary(string path)
        {
            using var other = LibraryDatabase.Open(path);
            other.InTransaction(() => other.Save(new LibraryPicture("250101_007")));
        }

        private void ShouldBeAsBefore()
        {
            Setting.Should().Be(LibraryPath);
            service.LibraryPath.Should().Be(LibraryPath);
            TitlesIn(LibraryPath).Should().Be("240517_001 Heron");
            LibraryLock.IsTaken(LibraryPath).Should().BeFalse();
        }

        [Test]
        public void ANewPlaceGetsACopyOfTheLibrary()
        {
            Save($" {NewPath} ").LibraryPlaceChange.Should().Be(LibraryPlaceChangeType.CopiesTheLibrary);

            Setting.Should().Be(NewPath);
            service.LibraryPath.Should().Be(NewPath);
            TitlesIn(NewPath).Should().Be("240517_001 Heron");
            TestFastStone.Scalar(NewPath, "select name || user_version from file, pragma_user_version").Should().Be($"240517_001.jpg{LibraryDatabase.Version}");
            Directory.GetFileSystemEntries(Path.GetDirectoryName(NewPath)!).Should().Equal(NewPath);
            TitlesIn(LibraryPath).Should().Be("240517_001 Heron", "the old one stays");
            LibraryLock.IsTaken(LibraryPath).Should().BeFalse();
        }

        [Test]
        public void TheLibraryThereIsUsedAsItIs()
        {
            MakeAnotherLibrary(NewPath);
            var before = File.ReadAllBytes(NewPath);

            Save(NewPath).LibraryPlaceChange.Should().Be(LibraryPlaceChangeType.UsesTheLibraryThere);

            service.LibraryPath.Should().Be(NewPath);
            File.ReadAllBytes(NewPath).Should().Equal(before);
            TitlesIn(LibraryPath).Should().Be("240517_001 Heron");
        }

        [TestCase("text", "*photos.db isn't a photo library, or it's damaged. It's left as it is.")]
        [TestCase("empty", "*photos.db isn't a photo library. It's left as it is.")]
        [TestCase("another database", "*photos.db isn't a photo library. It's left as it is.")]
        [TestCase("newer", "*photos.db was made by a newer version of the program*")]
        public void AFileThereThatCantBeUsedIsRefused(string content, string error)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(NewPath)!);
            if (content is "text" or "empty") File.WriteAllText(NewPath, content == "text" ? new string('a', 5000) : "");
            else if (content == "newer")
            {
                MakeAnotherLibrary(NewPath);
                TestFastStone.Execute(NewPath, "pragma user_version = 1000");
            }
            else TestFastStone.Execute(NewPath, "create table something (id integer)");
            var before = File.ReadAllBytes(NewPath);

            FluentActions.Invoking(() => Save(NewPath)).Should().Throw<InvalidDataException>().WithMessage(error);

            File.ReadAllBytes(NewPath).Should().Equal(before);
            ShouldBeAsBefore();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void WithoutALibraryOnlyThePlaceChanges(bool isEmptyFile)
        {
            File.Delete(LibraryPath);
            if (isEmptyFile) File.WriteAllText(LibraryPath, "");

            Save(NewPath).LibraryPlaceChange.Should().Be(LibraryPlaceChangeType.NoLibraryYet);

            service.LibraryPath.Should().Be(NewPath);
            File.Exists(NewPath).Should().BeFalse();
        }

        [Test]
        public void TheSamePlaceInOtherLettersCopiesNothing()
        {
            Save(LibraryPath.ToUpperInvariant()).LibraryPlaceChange.Should().Be(LibraryPlaceChangeType.SamePlace);

            Setting.Should().Be(LibraryPath.ToUpperInvariant());
            TitlesIn(LibraryPath).Should().Be("240517_001 Heron");
        }

        [Test]
        public void NoneIsTheComputersOwnPlace()
        {
            Save(" ").LibraryPlaceChange.Should().Be(LibraryPlaceChangeType.CopiesTheLibrary);

            JObject.Parse(File.ReadAllText(ConfigurationsPath)).Properties().Select(setting => setting.Name).Should().Equal("FormatVersion", "ConvertConfigs");
            service.LibraryPath.Should().Be(DefaultPath);
            TitlesIn(DefaultPath).Should().Be("240517_001 Heron");
        }

        [Test]
        public void ASettingThatCouldntBeReadHasNothingToCopy()
        {
            File.WriteAllText(ConfigurationsPath, """{ "LibraryDatabaseFile": "library.db" }""");

            Save(NewPath, "library.db").LibraryPlaceChange.Should().Be(LibraryPlaceChangeType.NoLibraryYet);

            service.LibraryPath.Should().Be(NewPath);
        }

        [Test]
        public void ACopyIsTakenBackWhenAnotherProgramChangedThePlaceMeanwhile()
        {
            var outcome = Save(NewPath, null);

            outcome.LibraryDatabaseFileChangedMeanwhile.Should().BeTrue();
            outcome.LibraryPlaceChange.Should().BeNull();
            File.Exists(NewPath).Should().BeFalse();

            Directory.CreateDirectory(Path.GetDirectoryName(DefaultPath)!);
            File.Copy(LibraryPath, DefaultPath);
            Save(NewPath, null).LibraryDatabaseFileChangedMeanwhile.Should().BeTrue("the library of the page's place was copied first");
            File.Exists(NewPath).Should().BeFalse();
            ShouldBeAsBefore();
        }

        [Test]
        public void NothingElseIsSavedWhenAnotherProgramChangedThePlaceMeanwhile()
        {
            var before = File.ReadAllText(ConfigurationsPath);

            service.Save([new ConfigChange("ConvertConfigs", "small", new ConvertConfig(), null)], null, [], null, [], [], [], new LibraryDatabaseFileChange(NewPath, null), null).LibraryDatabaseFileChangedMeanwhile.Should().BeTrue();

            File.ReadAllText(ConfigurationsPath).Should().Be(before);
        }

        [Test]
        public void ACopyIsTakenBackWhenAnotherChangeOfTheSaveIsRefused()
        {
            var outcome = service.Save([new ConfigChange("ConvertConfigs", "jpg", new ConvertConfig(), "another")], null, [], null, [], [], [], new LibraryDatabaseFileChange(NewPath, LibraryPath), null);

            outcome.ChangedMeanwhile.Should().ContainSingle();
            outcome.LibraryDatabaseFileChangedMeanwhile.Should().BeFalse();
            File.Exists(NewPath).Should().BeFalse();
            ShouldBeAsBefore();
        }

        [Test]
        public void TheLibraryThereStaysWhenTheSaveIsRefused()
        {
            MakeAnotherLibrary(NewPath);

            Save(NewPath, null).LibraryDatabaseFileChangedMeanwhile.Should().BeTrue();

            TitlesIn(NewPath).Should().Be("250101_007 -");
            ShouldBeAsBefore();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ALibraryBeingUpdatedKeepsItsPlace(bool isAnotherThere)
        {
            if (isAnotherThere) MakeAnotherLibrary(NewPath);

            using (LibraryLock.Take(LibraryPath, ""))
                FluentActions.Invoking(() => Save(NewPath)).Should().Throw<IOException>().WithMessage("The library is being updated. Try it again when that's done.");

            File.Exists(NewPath).Should().Be(isAnotherThere);
            ShouldBeAsBefore();
        }

        [Test]
        public void ADamagedLibraryIsntCopied()
        {
            // The file's name is in its row and in an index, which don't agree anymore; it still opens
            var content = File.ReadAllBytes(LibraryPath);
            content[content.AsSpan().LastIndexOf(Encoding.UTF8.GetBytes("240517_001.jpg")) + 9] = (byte)'2';
            File.WriteAllBytes(LibraryPath, content);

            FluentActions.Invoking(() => Save(NewPath)).Should().Throw<DamagedLibraryException>().WithMessage($"The library {LibraryPath} is damaged, so it wasn't copied.");

            Directory.GetFileSystemEntries(Path.GetDirectoryName(NewPath)!).Should().BeEmpty();
            Setting.Should().Be(LibraryPath);
        }

        [Test]
        public void APlaceThatCantBeWrittenIsAnError()
        {
            File.WriteAllText(Path.Combine(tempFolderPath, "new"), "a file, not a folder");

            FluentActions.Invoking(() => Save(NewPath)).Should().Throw<IOException>();

            ShouldBeAsBefore();
        }

        [Test]
        public void APlaceThatCantBeOneIsRefused()
        {
            foreach (var path in new[] { "library.db", tempFolderPath })
                FluentActions.Invoking(() => Save(path)).Should().Throw<ArgumentException>();

            ShouldBeAsBefore();
        }

        [Test]
        public void ThePageKnowsWhatASaveWouldDo()
        {
            service.LibraryPlaceChangeTo(NewPath, LibraryPath).Should().Be(LibraryPlaceChangeType.CopiesTheLibrary);
            service.LibraryPlaceChangeTo(LibraryPath, LibraryPath).Should().Be(LibraryPlaceChangeType.SamePlace);
            service.LibraryPlaceChangeTo(DefaultPath, "").Should().Be(LibraryPlaceChangeType.SamePlace);
            service.LibraryPlaceChangeTo(NewPath, "").Should().Be(LibraryPlaceChangeType.NoLibraryYet);
            service.LibraryPlaceChangeTo(NewPath, "library.db").Should().Be(LibraryPlaceChangeType.NoLibraryYet);
            MakeAnotherLibrary(NewPath);
            service.LibraryPlaceChangeTo(NewPath, LibraryPath).Should().Be(LibraryPlaceChangeType.UsesTheLibraryThere);
            FluentActions.Invoking(() => service.LibraryPlaceChangeTo("library.db", LibraryPath)).Should().Throw<ArgumentException>();
        }
    }
}
