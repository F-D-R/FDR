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
        public void AFolderInAVariablesFolderIsWrittenWithIt()
        {
            var appConfig = WithVariables();
            var folder = Path.Combine(library, "2024", "phone");

            var written = appConfig.FolderWrittenWithVariable(folder, null);

            written.Should().Be("<library>/2024/phone", "\"/\" works on every system");
            Path.GetFullPath(appConfig.FillInVariables(written)).Should().Be(folder);
            appConfig.FolderWrittenWithVariable(library, "").Should().Be("<library>");
            appConfig.FolderWrittenWithVariable(library + Path.DirectorySeparatorChar, null).Should().Be("<library>");
        }

        [Test]
        public void AFolderNoVariableHoldsIsWrittenAsItIs()
        {
            var appConfig = WithVariables();
            var other = Path.Combine(tempFolderPath, "other");

            appConfig.FolderWrittenWithVariable(other, "<library>/phone").Should().Be(other);
            appConfig.FolderWrittenWithVariable(tempFolderPath, null).Should().Be(tempFolderPath);
            appConfig.FolderWrittenWithVariable(library + "2", null).Should().Be(library + "2", "only whole folder names count");
        }

        [Test]
        public void TheVariableTheSettingHadIsKeptElseTheClosestOneIsTaken()
        {
            var phone = Path.Combine(library, "phone");
            var folder = Path.Combine(phone, "2024");
            var libraryFirst = WithVariables();
            libraryFirst.Variables.Add("phone", phone);
            var phoneFirst = new AppConfig();
            phoneFirst.Variables.Add("phone", phone);
            phoneFirst.Variables.Add("library", library);

            libraryFirst.FolderWrittenWithVariable(folder, null).Should().Be("<phone>/2024");
            phoneFirst.FolderWrittenWithVariable(folder, null).Should().Be("<phone>/2024");
            libraryFirst.FolderWrittenWithVariable(folder, "<library>/phone").Should().Be("<library>/phone/2024");
            phoneFirst.FolderWrittenWithVariable(folder, "<LIBRARY>/older").Should().Be("<library>/phone/2024", "the variable is found in any letter case, and written as the Variables name it");
            phoneFirst.FolderWrittenWithVariable(Path.Combine(library, "2024"), "<phone>").Should().Be("<library>/2024", "the setting's variable doesn't hold the folder");
        }

        [Test]
        public void AValueThatIsntAFullFolderPathHoldsNoFolder()
        {
            var appConfig = new AppConfig();
            appConfig.Variables.Add("site", "https://example.com/photos");
            appConfig.Variables.Add("photos", "photos");
            appConfig.Variables.Add("empty", "");
            appConfig.Variables.Add("none", null);
            var share = OperatingSystem.IsWindows() ? @"\\server\photos\2024" : "/mnt/photos/2024";

            appConfig.FolderWrittenWithVariable(share, null).Should().Be(share);
            appConfig.FolderWrittenWithVariable("photos/2024", null).Should().Be("photos/2024");
        }

        [Test]
        public void ADriveOrTheRootHoldsAllItsFolders()
        {
            var root = Path.GetPathRoot(library)!;
            var appConfig = new AppConfig();
            appConfig.Variables.Add("drive", root);

            var written = appConfig.FolderWrittenWithVariable(library, null);

            written.Should().Be("<drive>/" + Path.GetRelativePath(root, library).Replace(Path.DirectorySeparatorChar, '/'));
            Path.GetFullPath(appConfig.FillInVariables(written)).Should().Be(library);
        }

        [Test]
        public void ADriveWrittenWithoutItsSeparatorHoldsItsFolders()
        {
            var appConfig = new AppConfig();
            appConfig.Variables.Add("photo-root", "F:");
            var folder = @"F:\FDR\2026";

            var written = appConfig.FolderWrittenWithVariable(folder, null);

            written.Should().Be(OperatingSystem.IsWindows() ? "<photo-root>/FDR/2026" : folder, "a drive is one on Windows only");
            if (OperatingSystem.IsWindows()) Path.GetFullPath(appConfig.FillInVariables(written)).Should().Be(folder);
            appConfig.FolderWrittenWithVariable(@"F:\", null).Should().Be(OperatingSystem.IsWindows() ? "<photo-root>/" : @"F:\", "F: alone is the drive's current folder, not its root");
        }

        [Test]
        public void AValueWrittenWithSlashesHoldsItsFolders()
        {
            var appConfig = new AppConfig();
            appConfig.Variables.Add("library", library.Replace(Path.DirectorySeparatorChar, '/'));

            appConfig.FolderWrittenWithVariable(Path.Combine(library, "2024"), null).Should().Be("<library>/2024");
        }

        [Test]
        public void FoldersDifferInLetterCaseOnLinuxOnly()
        {
            var folder = Path.Combine(library.ToUpperInvariant(), "Phone");

            var written = WithVariables().FolderWrittenWithVariable(folder, null);

            written.Should().Be(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? "<library>/Phone" : folder);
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

        // E.g. a folder's, which a sync brings without its value: only a run that fills it in stops
        [Test]
        public void AVariableWithoutAValueIsLoaded()
        {
            var file = FileWith("""{ "Variables": { "library": null }, "ImportConfigs": { "camera": { "DestRoot": "<library>/phone" } } }""");
            var appConfig = AppConfig.Load(file);
            appConfig.Variables.Should().ContainKey("library").WhoseValue.Should().BeNull();
            appConfig.ImportConfigs["camera"].DestRoot.Should().Be("<library>/phone");
        }

        [Test]
        public void AVariableWithoutAValueStopsWhatFillsItIn()
        {
            var appConfig = WithVariables();
            appConfig.Variables.Add("phone", null);

            System.Action fillIn = () => appConfig.FillInVariables("<library>/<Phone>");
            System.Action copy = () => new ImportConfig() { DestRoot = "<phone>/2024" }.CopyForRun(appConfig);
            System.Action unknown = () => appConfig.FillInVariables("<librry>");

            AppConfig.IsVariableWithoutValue(fillIn.Should().Throw<InvalidDataException>().WithMessage("\"<library>/<Phone>\" has the variable \"phone\", which has no value on this computer: set it on the Settings page's Variables tab.").Which).Should().BeTrue();
            AppConfig.IsVariableWithoutValue(copy.Should().Throw<InvalidDataException>().WithMessage("The destination root folder \"<phone>/2024\" has the variable \"phone\", which has no value on this computer: set it on the Settings page's Variables tab.").Which).Should().BeTrue();
            AppConfig.IsVariableWithoutValue(unknown.Should().Throw<InvalidDataException>().Which).Should().BeFalse();
        }

        // As one emptied on the Settings page was saved before, with which a run filled <library>/2024 in as /2024
        [TestCase("")]
        [TestCase("   ")]
        public void AnEmptyValueIsLoadedAsNoValue(string value)
        {
            var file = FileWith($$"""{ "Variables": { "library": "{{value}}" }, "ImportConfigs": { "camera": { "DestRoot": "<library>/phone" } } }""");
            var appConfig = AppConfig.Load(file);
            appConfig.Variables.Should().ContainKey("library").WhoseValue.Should().BeNull();
        }

        [TestCase("")]
        [TestCase("   ")]
        public void AnEmptyValueStopsWhatFillsItIn(string value)
        {
            var appConfig = WithVariables();
            appConfig.Variables.Add("phone", value);

            System.Action fillIn = () => appConfig.FillInVariables("<phone>/2024");

            AppConfig.IsVariableWithoutValue(fillIn.Should().Throw<InvalidDataException>().WithMessage("\"<phone>/2024\" has the variable \"phone\", which has no value on this computer: set it on the Settings page's Variables tab.").Which).Should().BeTrue();
        }

        // As the file's check takes a variable without a value for none
        [Test]
        public void ATextsOtherErrorsAreFoundBeforeAVariableWithoutAValue()
        {
            var file = FileWith("""{ "Variables": { "library": null }, "ImportConfigs": { "camera": { "DestRoot": "<library>/<librry>" } } }""");
            System.Action load = () => AppConfig.Load(file);
            load.Should().Throw<InvalidDataException>().WithMessage($"The configurations file {file} has an error in ImportConfigs \"camera\": The destination root folder \"<library>/<librry>\" has the variable \"librry\", which isn't one of the Variables! Add it there, or correct the name.");
        }

        // An empty value is none, so a root of it alone stops a run of the import, not the whole file as it did
        [Test]
        public void ADestinationRootOfAVariableWithAnEmptyValueStopsOnlyARun()
        {
            var file = FileWith("""{ "Variables": { "none": "" }, "ImportConfigs": { "camera": { "DestRoot": "<none>" } } }""");
            var appConfig = AppConfig.Load(file);

            System.Action copy = () => appConfig.ImportConfigs["camera"].CopyForRun(appConfig);

            AppConfig.IsVariableWithoutValue(copy.Should().Throw<InvalidDataException>().WithMessage("The destination root folder \"<none>\" has the variable \"none\", which has no value on this computer: set it on the Settings page's Variables tab.").Which).Should().BeTrue();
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
            forRun["camera"].DestRoot.Should().Be(Path.Combine(library, "phone"));
            forRun["camera"].Actions.Should().ContainSingle().Which.Type.Should().Be(ActionType.hash);
            forRun["other"].DestRoot.Should().Be(tempFolderPath);
            camera.DestRoot.Should().Be("<library>/phone", "the configuration keeps its variables, e.g. to be saved");
        }

        // So only a run with it stops, when it's chosen
        [Test]
        public void ARunsImportConfigurationWithAVariableWithoutAValueKeepsItsVariables()
        {
            var appConfig = WithVariables();
            appConfig.Variables.Add("phone", null);
            appConfig.ImportConfigs.Add("camera", new ImportConfig() { DestRoot = "<library>/camera" });
            appConfig.ImportConfigs.Add("phone", new ImportConfig() { DestRoot = "<phone>/<year>" });

            var forRun = appConfig.ImportConfigsForRun();

            forRun["camera"].DestRoot.Should().Be(Path.Combine(library, "camera"));
            forRun["phone"].DestRoot.Should().Be("<phone>/<year>");
        }

        [Test]
        public void AnImportConfigurationOfAPageGetsItsVariablesFilledInForARun()
        {
            var page = new ImportConfig() { DestRoot = "<library>" };
            page.CopyForRun(WithVariables()).DestRoot.Should().Be(library);
            page.DestRoot.Should().Be("<library>");
        }

        // So the run's messages don't show F:\photos/2024\2022
        [Test]
        public void ARunsDestinationRootIsWrittenAsTheSystemWritesFolders()
        {
            var forRun = new ImportConfig() { DestRoot = "<library>/2024/phone" }.CopyForRun(WithVariables());
            forRun.DestRoot.Should().Be(Path.Combine(library, "2024", "phone"));
            new ImportConfig() { DestRoot = "photos/<year>" }.CopyForRun(WithVariables()).DestRoot.Should().Be("photos/2024", "a folder that isn't a full path isn't made one with the program's folder");
        }

        [Test]
        public void AnImportConfigurationOfAPageWithAnUnknownVariableDoesntRun()
        {
            System.Action copy = () => new ImportConfig() { DestRoot = "<librry>" }.CopyForRun(WithVariables());
            copy.Should().Throw<InvalidDataException>().WithMessage("The destination root folder \"<librry>\" has the variable \"librry\", which isn't one of the Variables! Add it there, or correct the name.");
        }
    }
}
