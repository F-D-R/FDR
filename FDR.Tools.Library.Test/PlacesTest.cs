using System;
using System.IO;
using NUnit.Framework;
using AwesomeAssertions;
using Newtonsoft.Json;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class PlacesTest
    {
        private string tempFolderPath = "";
        private string library = "";

        [SetUp]
        public void CreateTheFolder()
        {
            tempFolderPath = Path.Combine(Path.GetTempPath(), "PlacesTest_" + Guid.NewGuid());
            library = Path.Combine(tempFolderPath, "library");
            Directory.CreateDirectory(tempFolderPath);
        }

        [TearDown]
        public void DeleteTheFolder()
        {
            Directory.Delete(tempFolderPath, true);
        }

        private AppConfig WithLibrary()
        {
            var appConfig = new AppConfig();
            appConfig.Places.Add("library", library);
            return appConfig;
        }

        private string FileWith(string json)
        {
            var file = Path.Combine(tempFolderPath, "configurations.json");
            File.WriteAllText(file, json);
            return file;
        }

        [Test]
        public void APlaceIsTheFolderItNames()
        {
            WithLibrary().FolderOf("{library}").Should().Be(library);
        }

        // The configurations are the same on every computer, so both separators are taken after the place on Windows and Linux
        [TestCase("{library}/phone", new[] { "phone" })]
        [TestCase("{library}\\phone", new[] { "phone" })]
        [TestCase("{library}/phone\\2024/", new[] { "phone", "2024" })]
        public void ASubfolderOfAPlaceIsInThePlacesFolder(string path, string[] subfolders)
        {
            var expected = library;
            foreach (var subfolder in subfolders) expected = Path.Combine(expected, subfolder);
            WithLibrary().FolderOf(path).Should().Be(expected);
        }

        [Test]
        public void APlaceIsFoundInAnyLetterCase()
        {
            WithLibrary().FolderOf("{Library}/phone").Should().Be(Path.Combine(library, "phone"));
        }

        [TestCase("dummy")]
        [TestCase("photos/{library}")]
        public void APathWithoutAPlaceIsUsedAsItIs(string path)
        {
            WithLibrary().FolderOf(path).Should().Be(path);
            WithLibrary().FolderOf(tempFolderPath).Should().Be(tempFolderPath);
        }

        [Test]
        public void AnUnknownPlaceIsAnError()
        {
            System.Action folder = () => WithLibrary().FolderOf("{librry}/phone");
            folder.Should().Throw<InvalidDataException>().WithMessage("\"{librry}/phone\" names the place \"librry\", which isn't one of the Places! Add it there, or correct the name.");
        }

        [TestCase("{library")]
        [TestCase("{library}phone")]
        [TestCase("{}")]
        [TestCase("{lib rary}/phone")]
        public void APathStartingLikeAPlaceButNotWrittenAsOneIsAnError(string path)
        {
            System.Action folder = () => WithLibrary().FolderOf(path);
            folder.Should().Throw<InvalidDataException>().WithMessage($"\"{path}\" starts like a place, but a place is written as {{place}} or {{place}}/subfolder.");
        }

        [Test]
        public void AnImportConfigurationNamingAnUnknownPlaceIsAnErrorOfTheFile()
        {
            var file = FileWith($$"""{ "Places": { "library": {{JsonConvert.ToString(library)}} }, "ImportConfigs": { "camera": { "DestRoot": "{librry}/phone" } } }""");
            System.Action load = () => AppConfig.Load(file);
            load.Should().Throw<InvalidDataException>().WithMessage($"The configurations file {file} has an error in ImportConfigs \"camera\": The destination root folder \"{{librry}}/phone\" names the place \"librry\", which isn't one of the Places! Add it there, or correct the name.");
        }

        [Test]
        public void AFileWithPlacesIsLoaded()
        {
            var file = FileWith($$"""{ "Places": { "library": {{JsonConvert.ToString(library)}} }, "ImportConfigs": { "camera": { "DestRoot": "{library}/phone" } } }""");
            var appConfig = AppConfig.Load(file);
            appConfig.Places.Should().ContainKey("library").WhoseValue.Should().Be(library);
            appConfig.ImportConfigs["camera"].DestRoot.Should().Be("{library}/phone");
        }

        // Another computer would take a relative folder from its own current folder
        [TestCase("\"photos\"", "The folder \"photos\" isn't a full path.")]
        [TestCase("\" \"", "The folder is empty.")]
        [TestCase("null", "The folder is empty.")]
        public void APlacesFolderIsAFullPath(string folder, string error)
        {
            var file = FileWith($$"""{ "Places": { "library": {{folder}} } }""");
            System.Action load = () => AppConfig.Load(file);
            load.Should().Throw<InvalidDataException>().WithMessage($"The configurations file {file} has an error in Places \"library\": {error}");
        }

        [TestCase("lib rary")]
        [TestCase("lib/rary")]
        [TestCase("{library}")]
        [TestCase("")]
        public void APlacesNameHasOnlyLettersDigitsHyphensAndUnderscores(string name)
        {
            var file = FileWith($$"""{ "Places": { {{JsonConvert.ToString(name)}}: {{JsonConvert.ToString(library)}}, "photo_2-b": {{JsonConvert.ToString(library)}} } }""");
            System.Action load = () => AppConfig.Load(file);
            load.Should().Throw<InvalidDataException>().WithMessage($"The configurations file {file} has an error in Places \"{name}\": A place's name has only letters, digits, \"-\" and \"_\".");
        }

        [Test]
        public void TwoPlacesWithTheSameNameInOtherCapitalsAreAnError()
        {
            var file = FileWith($$"""{ "Places": { "library": {{JsonConvert.ToString(library)}}, "Library": {{JsonConvert.ToString(tempFolderPath)}} } }""");
            System.Action load = () => AppConfig.Load(file);
            load.Should().Throw<InvalidDataException>().WithMessage($"The configurations file {file} has an error in Places \"Library\": It's the place \"library\" in other capitals.");
        }

        [Test]
        public void ARunsImportConfigurationsHaveTheirPlacesFolders()
        {
            var appConfig = WithLibrary();
            var camera = new ImportConfig() { DestRoot = "{library}/phone" };
            camera.Actions.Add(new Action() { Type = ActionType.hash });
            appConfig.ImportConfigs.Add("camera", camera);
            appConfig.ImportConfigs.Add("other", new ImportConfig() { DestRoot = tempFolderPath });

            var forRun = appConfig.ImportConfigsForRun();

            forRun.Keys.Should().Equal("camera", "other");
            forRun["camera"].DestRoot.Should().Be(Path.Combine(library, "phone"));
            forRun["camera"].Actions.Should().ContainSingle().Which.Type.Should().Be(ActionType.hash);
            forRun["other"].DestRoot.Should().Be(tempFolderPath);
            camera.DestRoot.Should().Be("{library}/phone", "the configuration keeps its place, e.g. to be saved");
        }

        [Test]
        public void AnImportConfigurationOfAPageGetsItsPlacesFolderForARun()
        {
            var page = new ImportConfig() { DestRoot = "{library}" };
            page.CopyForRun(WithLibrary()).DestRoot.Should().Be(library);
            page.DestRoot.Should().Be("{library}");
        }

        [Test]
        public void AnImportConfigurationOfAPageNamingAnUnknownPlaceDoesntRun()
        {
            System.Action copy = () => new ImportConfig() { DestRoot = "{librry}" }.CopyForRun(WithLibrary());
            copy.Should().Throw<InvalidDataException>().WithMessage("The destination root folder \"{librry}\" names the place \"librry\", which isn't one of the Places! Add it there, or correct the name.");
        }
    }
}
