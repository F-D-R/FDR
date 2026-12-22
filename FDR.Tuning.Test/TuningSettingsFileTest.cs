using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using FDR.Tools.Library;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class TuningSettingsFileTest : TuningTestBase
    {
        private const string WithoutTuning = """
            {
              "FormatVersion": 1,
              "Variables": { "library": "C:/photos" },
              "RenameConfigs": { "test-rename": { "FilenamePattern": "test_{name}" } },
              "Kestrel": { "Endpoints": { "Http": { "Url": "http://localhost:5001" } } },
              "SomethingNewer": { "Setting": [ 1, 2 ] }
            }
            """;

        private const string WithTuning = """
            {
              "FormatVersion": 1,
              "Tuning": {
                "WorkFolder": "<library>/work",
                "SampleFolders": [
                  { "Folder": "<library>/2024", "Categories": [ "animal", "something_else" ] },
                  { "Folder": "C:/other" }
                ],
                "SomethingNewer": "kept"
              },
              "RenameConfigs": { "test-rename": { "FilenamePattern": "test_{name}" } }
            }
            """;

        private static TuningSettings SettingsWith(string workFolder, params (string Folder, SampleCategory[] Categories)[] folders) => new()
        {
            WorkFolder = workFolder,
            SampleFolders = folders.Select(folder => new SampleFolder() { Folder = folder.Folder, Categories = folder.Categories.ToList() }).ToList()
        };

        private TuningSettingsFile NewSettingsFile() => new(NewConfigService());

        [Test]
        public void AFileWithoutTheToolsSettingsGivesEmptyOnes()
        {
            WriteConfigurations(WithoutTuning);

            var settings = NewSettingsFile().Load().Settings;

            settings.WorkFolder.Should().BeEmpty();
            settings.SampleFolders.Should().BeEmpty();
        }

        [Test]
        public void TheSettingsAreRead()
        {
            WriteConfigurations(WithTuning);

            NewSettingsFile().Load().Settings.Should().BeEquivalentTo(SettingsWith("<library>/work", ("<library>/2024", [SampleCategory.Animal, SampleCategory.SomethingElse]), ("C:/other", [])));
        }

        [TestCase("""{ "WorkFolder": null, "SampleFolders": null }""")]
        [TestCase("null")]
        public void ANullCountsAsNone(string section)
        {
            WriteConfigurations($$"""{ "FormatVersion": 1, "Tuning": {{section}} }""");

            var settings = NewSettingsFile().Load().Settings;

            settings.WorkFolder.Should().BeEmpty();
            settings.SampleFolders.Should().BeEmpty();
        }

        [Test]
        public void AnErrorInTheSettingsNamesTheFileAndTheSection()
        {
            WriteConfigurations("""{ "FormatVersion": 1, "Tuning": { "SampleFolders": [ { "Folder": "C:/photos", "Categories": [ "dragon" ] } ] } }""");

            FluentActions.Invoking(() => NewSettingsFile().Load()).Should().Throw<InvalidDataException>()
                .Which.Message.Should().Contain(ConfigurationsFilePath).And.Contain(TuningSettingsFile.Section).And.Contain("dragon");
        }

        [Test]
        public void ASaveAddsOnlyTheToolsSection()
        {
            WriteConfigurations(WithoutTuning);
            var before = TheConfigurationsFile;
            var file = NewSettingsFile();
            var settings = SettingsWith("<library>/work", ("<library>/2024", [SampleCategory.Landscape, SampleCategory.SomethingElse]));

            file.Save(settings, file.Load().Fingerprint).Should().BeTrue();

            var after = TheConfigurationsFile;
            JToken.DeepEquals(after["Tuning"], JObject.Parse("""
                { "WorkFolder": "<library>/work", "SampleFolders": [ { "Folder": "<library>/2024", "Categories": [ "landscape", "something_else" ] } ] }
                """)).Should().BeTrue($"the section should be as expected, not {after["Tuning"]}");
            after.Remove("Tuning");
            JToken.DeepEquals(after, before).Should().BeTrue("the rest of the file should stay as it was");
            file.Load().Settings.Should().BeEquivalentTo(settings);
        }

        [Test]
        public void ASaveKeepsWhatItDoesntKnowOfTheSection()
        {
            WriteConfigurations(WithTuning);
            var file = NewSettingsFile();

            file.Save(SettingsWith("D:/work"), file.Load().Fingerprint).Should().BeTrue();

            var section = (JObject)TheConfigurationsFile["Tuning"]!;
            ((string)section["WorkFolder"]!).Should().Be("D:/work");
            section["SampleFolders"].Should().BeEmpty();
            ((string)section["SomethingNewer"]!).Should().Be("kept");
        }

        [Test]
        public void ASectionInAnotherLetterCaseIsTheSame()
        {
            WriteConfigurations(WithTuning.Replace("\"Tuning\"", "\"tuning\""));
            var file = NewSettingsFile();
            var loaded = file.Load();
            loaded.Settings.WorkFolder.Should().Be("<library>/work");

            file.Save(SettingsWith("D:/work"), loaded.Fingerprint).Should().BeTrue();

            TheConfigurationsFile.Properties().Where(section => string.Equals(section.Name, "Tuning", StringComparison.OrdinalIgnoreCase)).Should().ContainSingle();
            file.Load().Settings.WorkFolder.Should().Be("D:/work");
        }

        [Test]
        public void SettingsChangedMeanwhileArentOverwritten()
        {
            WriteConfigurations(WithTuning);
            var file = NewSettingsFile();
            var fingerprint = file.Load().Fingerprint;
            NewSettingsFile().Save(SettingsWith("E:/other"), fingerprint).Should().BeTrue();
            var before = File.ReadAllText(ConfigurationsFilePath);

            file.Save(SettingsWith("D:/work"), fingerprint).Should().BeFalse();

            File.ReadAllText(ConfigurationsFilePath).Should().Be(before);
        }

        // The web's settings can change while the tool's are open
        [Test]
        public void AnotherSectionChangedMeanwhileStaysAndDoesntStopTheSave()
        {
            WriteConfigurations(WithTuning);
            var file = NewSettingsFile();
            var fingerprint = file.Load().Fingerprint;
            WriteConfigurations(WithTuning.Replace("test_{name}", "changed_{name}"));

            file.Save(SettingsWith("D:/work"), fingerprint).Should().BeTrue();

            ((string)TheConfigurationsFile["RenameConfigs"]!["test-rename"]!["FilenamePattern"]!).Should().Be("changed_{name}");
        }

        [Test]
        public void SettingsNotChangedArentWritten()
        {
            WriteConfigurations(WithTuning.Replace("""{ "Folder": "C:/other" }""", """{ "Folder": "C:/other", "Categories": [] }"""));
            var before = File.ReadAllText(ConfigurationsFilePath);
            var file = NewSettingsFile();
            var loaded = file.Load();

            file.Save(loaded.Settings, loaded.Fingerprint).Should().BeTrue();

            File.ReadAllText(ConfigurationsFilePath).Should().Be(before);
            File.Exists(ConfigService.BackupPathOf(ConfigurationsFilePath)).Should().BeFalse();
        }

        // Else the programs would lose their previous version to a file they can't load
        [TestCase("""{ "FormatVersion": 1, "RenameConfigs": { "test-rename": { "FilenameCase": "sideways" } } }""")]
        [TestCase("""{ "FormatVersion": 99 }""")]
        public void AFileTheProgramsCantLoadIsntWritten(string broken)
        {
            WriteConfigurations(broken);
            var file = NewSettingsFile();
            var fingerprint = file.Load().Fingerprint;

            FluentActions.Invoking(() => file.Save(SettingsWith("D:/work"), fingerprint)).Should().Throw<InvalidDataException>();

            File.ReadAllText(ConfigurationsFilePath).Should().Be(broken);
        }

        [Test]
        public void ASaveKeepsThePreviousVersionAndGivesItsLockBack()
        {
            WriteConfigurations(WithTuning);
            var file = NewSettingsFile();

            file.Save(SettingsWith("D:/work"), file.Load().Fingerprint);

            File.ReadAllText(ConfigService.BackupPathOf(ConfigurationsFilePath)).Should().Be(WithTuning);
            Directory.GetFiles(tempFolderPath).Select(Path.GetFileName).Should().BeEquivalentTo(ConfigService.FileName, ConfigService.FileName + ".bak");
        }

        // The web's own save leaves the tool's settings as they are
        [Test]
        public void ASaveOfTheProgramsKeepsTheToolsSettings()
        {
            WriteConfigurations(WithTuning);
            var fingerprint = NewSettingsFile().Load().Fingerprint;

            NewConfigService().Save([], null, [new VariableChange("library", "C:/photos", null)]);

            ((string)TheConfigurationsFile["Variables"]!["library"]!).Should().Be("C:/photos");
            NewSettingsFile().Load().Fingerprint.Should().Be(fingerprint);
        }

        [Test]
        public void EveryCategoryHasAName()
        {
            SampleCategories.All.Select(SampleCategories.NameOf).Should().Equal("Animal", "Landscape", "People", "Buildings", "Vehicles", "Plants", "Something else");
        }
    }
}
