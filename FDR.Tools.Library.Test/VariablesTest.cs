using System;
using System.IO;
using NUnit.Framework;
using AwesomeAssertions;
using Newtonsoft.Json;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class VariablesTest
    {
        private string tempFolderPath = "";
        private string library = "";

        [SetUp]
        public void CreateTheFolder()
        {
            tempFolderPath = Path.Combine(Path.GetTempPath(), "VariablesTest_" + Guid.NewGuid());
            library = Path.Combine(tempFolderPath, "library");
            Directory.CreateDirectory(tempFolderPath);
        }

        [TearDown]
        public void DeleteTheFolder()
        {
            Directory.Delete(tempFolderPath, true);
        }

        private AppConfig WithVariables()
        {
            var appConfig = new AppConfig();
            appConfig.Variables.Add("library", library);
            appConfig.Variables.Add("year", "2024");
            return appConfig;
        }

        private string FileWith(string json)
        {
            var file = Path.Combine(tempFolderPath, "configurations.json");
            File.WriteAllText(file, json);
            return file;
        }

        [Test]
        public void AVariableIsFilledInWithItsValue()
        {
            WithVariables().FillInVariables("<library>").Should().Be(library);
        }

        [Test]
        public void VariablesCanBeAnywhere()
        {
            WithVariables().FillInVariables("<library>/phone").Should().Be(library + "/phone");
            WithVariables().FillInVariables("F:/photos/<year>/raw").Should().Be("F:/photos/2024/raw");
            WithVariables().FillInVariables("<library>/<year>").Should().Be(library + "/2024");
        }

        [Test]
        public void TheVariablesOfATextAreFound()
        {
            AppConfig.VariablesIn("<library>/phone/<Year>").Should().Equal("library", "Year");
            AppConfig.VariablesIn("photos/{library} [year]").Should().BeEmpty();
            AppConfig.VariablesIn("<lib rary>/<year").Should().BeEmpty();
        }

        [Test]
        public void AnImportConfigurationNamesTheVariablesItUsesOnce()
        {
            new ImportConfig() { DestRoot = "<library>/<year>/<Library>" }.VariablesUsed().Should().Equal("library", "year");
            new ImportConfig().VariablesUsed().Should().BeEmpty();
        }

        [Test]
        public void TheImportConfigurationsUsingAVariableAreFoundInAnyLetterCase()
        {
            var appConfig = WithVariables();
            appConfig.ImportConfigs.Add("phone", new ImportConfig() { DestRoot = "<Library>/phone" });
            appConfig.ImportConfigs.Add("card", new ImportConfig() { DestRoot = "<year>" });
            appConfig.ImportConfigs.Add("other", new ImportConfig() { DestRoot = "photos" });

            appConfig.ImportConfigsUsingVariable("library").Should().Equal("phone");
        }

        [Test]
        public void AVariableIsFoundInAnyLetterCase()
        {
            WithVariables().FillInVariables("<Library>/phone").Should().Be(library + "/phone");
        }

        // Neither the patterns' placeholders nor brackets, which folder names often have
        [TestCase("dummy")]
        [TestCase("photos/{library}")]
        [TestCase("photos [library]")]
        public void ATextWithoutVariablesIsUsedAsItIs(string text)
        {
            WithVariables().FillInVariables(text).Should().Be(text);
            WithVariables().FillInVariables(tempFolderPath).Should().Be(tempFolderPath);
        }

        [Test]
        public void AnUnknownVariableIsAnError()
        {
            System.Action fillIn = () => WithVariables().FillInVariables("<librry>/phone");
            fillIn.Should().Throw<InvalidDataException>().WithMessage("\"<librry>/phone\" has the variable \"librry\", which isn't one of the Variables! Add it there, or correct the name.");
        }

        // Windows file names can't have them, so they're never a folder's
        [TestCase("<library")]
        [TestCase("library>/phone")]
        [TestCase("<>")]
        [TestCase("<lib rary>/phone")]
        [TestCase("<<library>>")]
        public void AnAngleBracketOutsideAVariableIsAnError(string text)
        {
            System.Action fillIn = () => WithVariables().FillInVariables(text);
            fillIn.Should().Throw<InvalidDataException>().WithMessage($"\"{text}\" has a \"<\" or \">\" that isn't part of a variable, written as <variable>.");
        }

        [Test]
        public void AnImportConfigurationWithAnUnknownVariableIsAnErrorOfTheFile()
        {
            var file = FileWith($$"""{ "Variables": { "library": {{JsonConvert.ToString(library)}} }, "ImportConfigs": { "camera": { "DestRoot": "<librry>/phone" } } }""");
            System.Action load = () => AppConfig.Load(file);
            load.Should().Throw<InvalidDataException>().WithMessage($"The configurations file {file} has an error in ImportConfigs \"camera\": The destination root folder \"<librry>/phone\" has the variable \"librry\", which isn't one of the Variables! Add it there, or correct the name.");
        }

        [Test]
        public void AFileWithVariablesIsLoaded()
        {
            var file = FileWith($$"""{ "Variables": { "library": {{JsonConvert.ToString(library)}}, "sub": "phone", "none": "" }, "ImportConfigs": { "camera": { "DestRoot": "<library>/<sub>" } } }""");
            var appConfig = AppConfig.Load(file);
            appConfig.Variables.Should().ContainKey("library").WhoseValue.Should().Be(library);
            appConfig.Variables.Should().ContainKey("sub").WhoseValue.Should().Be("phone", "a value is checked where it's filled in, not by itself");
            appConfig.ImportConfigs["camera"].DestRoot.Should().Be("<library>/<sub>");
        }

        [Test]
        public void AVariableHasAValue()
        {
            var file = FileWith("""{ "Variables": { "library": null } }""");
            System.Action load = () => AppConfig.Load(file);
            load.Should().Throw<InvalidDataException>().WithMessage($"The configurations file {file} has an error in Variables \"library\": It has no value.");
        }

        [Test]
        public void ADestinationRootIsCheckedWithItsVariablesFilledIn()
        {
            var file = FileWith("""{ "Variables": { "none": "" }, "ImportConfigs": { "camera": { "DestRoot": "<none>" } } }""");
            System.Action load = () => AppConfig.Load(file);
            load.Should().Throw<InvalidDataException>().WithMessage($"The configurations file {file} has an error in ImportConfigs \"camera\": The destination root folder \"<none>\" is empty with its variables filled in.");
        }

        [TestCase("lib rary")]
        [TestCase("lib/rary")]
        [TestCase("<library>")]
        [TestCase("")]
        public void AVariablesNameHasOnlyLettersDigitsHyphensAndUnderscores(string name)
        {
            var file = FileWith($$"""{ "Variables": { {{JsonConvert.ToString(name)}}: "x", "photo_2-b": "x" } }""");
            System.Action load = () => AppConfig.Load(file);
            load.Should().Throw<InvalidDataException>().WithMessage($"The configurations file {file} has an error in Variables \"{name}\": A variable's name has only letters, digits, \"-\" and \"_\".");
        }

        [Test]
        public void TwoVariablesWithTheSameNameInOtherCapitalsAreAnError()
        {
            var file = FileWith("""{ "Variables": { "library": "x", "Library": "y" } }""");
            System.Action load = () => AppConfig.Load(file);
            load.Should().Throw<InvalidDataException>().WithMessage($"The configurations file {file} has an error in Variables \"Library\": It's the variable \"library\" in other capitals.");
        }

        [Test]
        public void ARunsImportConfigurationsHaveTheirVariablesFilledIn()
        {
            var appConfig = WithVariables();
            var camera = new ImportConfig() { DestRoot = "<library>/phone" };
            camera.Actions.Add(new Action() { Type = ActionType.hash });
            appConfig.ImportConfigs.Add("camera", camera);
            appConfig.ImportConfigs.Add("other", new ImportConfig() { DestRoot = tempFolderPath });

            var forRun = appConfig.ImportConfigsForRun();

            forRun.Keys.Should().Equal("camera", "other");
            forRun["camera"].DestRoot.Should().Be(library + "/phone");
            forRun["camera"].Actions.Should().ContainSingle().Which.Type.Should().Be(ActionType.hash);
            forRun["other"].DestRoot.Should().Be(tempFolderPath);
            camera.DestRoot.Should().Be("<library>/phone", "the configuration keeps its variables, e.g. to be saved");
        }

        [Test]
        public void AnImportConfigurationOfAPageGetsItsVariablesFilledInForARun()
        {
            var page = new ImportConfig() { DestRoot = "<library>" };
            page.CopyForRun(WithVariables()).DestRoot.Should().Be(library);
            page.DestRoot.Should().Be("<library>");
        }

        [Test]
        public void AnImportConfigurationOfAPageWithAnUnknownVariableDoesntRun()
        {
            System.Action copy = () => new ImportConfig() { DestRoot = "<librry>" }.CopyForRun(WithVariables());
            copy.Should().Throw<InvalidDataException>().WithMessage("The destination root folder \"<librry>\" has the variable \"librry\", which isn't one of the Variables! Add it there, or correct the name.");
        }
    }
}
