using System.IO;
using NUnit.Framework;
using AwesomeAssertions;
using Newtonsoft.Json;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class ConfigCopyTest : TempFolderTestBase
    {
        private string FilePath => Path.Combine(tempFolderPath, "other.json");

        private void WriteFile(string text)
        {
            File.WriteAllText(FilePath, text);
        }

        private static AppConfig ConfigurationsOf(string text) => JsonConvert.DeserializeObject<AppConfig>(text)!;

        [Test]
        public void AFileOfANewerVersionIsntCopiedFrom()
        {
            WriteFile($$"""{ "FormatVersion": {{AppConfig.CurrentFormatVersion + 1}}, "RenameConfigs": { "web": { "FilenamePattern": "{name}" } } }""");

            System.Action load = () => ConfigCopy.LoadFile(FilePath);

            load.Should().Throw<InvalidDataException>().WithMessage($"*was saved by a newer version, in format {AppConfig.CurrentFormatVersion + 1}, and this version reads up to format {AppConfig.CurrentFormatVersion}. Update to a newer version to use it.")
                .Where(error => AppConfig.IsNewerFormat(error));
        }

        [Test]
        public void AFileOfAFormatBelowTheFirstIsntCopiedFrom()
        {
            WriteFile("""{ "FormatVersion": 0, "RenameConfigs": { "web": { "FilenamePattern": "{name}" } } }""");

            System.Action load = () => ConfigCopy.LoadFile(FilePath);

            load.Should().Throw<InvalidDataException>().WithMessage("*FormatVersion is 0, but the formats start at 1.");
        }

        [Test]
        public void AFileWithoutAFormatVersionIsReadAsTheFirstFormat()
        {
            WriteFile("""{ "RenameConfigs": { "web": { "FilenamePattern": "{name}" } } }""");

            ConfigCopy.LoadFile(FilePath).RenameConfigs.Should().ContainKey("web");
        }

        // As the configurations file, which every save checks whole: one with an error was edited by hand or damaged
        [Test]
        public void AFileWithAnErrorIsntCopiedFrom()
        {
            WriteFile("""{ "FormatVersion": 1, "RenameConfigs": { "web": { "FilenamePattern": "{name}" } }, "ImportConfigs": { "card": { "DestRoot": "C:\\Photos", "Actions": [ { "Type": "rename", "Config": "missing" } ] } } }""");

            System.Action load = () => ConfigCopy.LoadFile(FilePath);

            load.Should().Throw<InvalidDataException>().WithMessage($"The configurations file {FilePath} has an error*");
        }

        [TestCase("""{ "Logging": { "LogLevel": { "Default": "Information" } } }""")]
        [TestCase("""{ "FormatVersion": 1, "RenameConfigs": { } }""")]
        public void AFileWithoutConfigurationsIsntCopiedFrom(string text)
        {
            WriteFile(text);

            System.Action load = () => ConfigCopy.LoadFile(FilePath);

            load.Should().Throw<InvalidDataException>().WithMessage($"There are no configurations to copy in {FilePath}.");
        }

        [Test]
        public void AConfigurationMissingHereIsOfferedAsNew()
        {
            var file = ConfigurationsOf("""{ "RenameConfigs": { "web": { "FilenamePattern": "{name}" } } }""");

            var comparison = ConfigCopy.Compare(file, new AppConfig());

            comparison.SameCount.Should().Be(0);
            comparison.Offers.Should().ContainSingle().Which.Should().Match<ConfigOffer>(offer => offer.Section == nameof(AppConfig.RenameConfigs) && offer.Name == "web" && offer.Type == ConfigOfferType.New && offer.Differences.Count == 0 && offer.Configuration == file.RenameConfigs["web"]);
        }

        [Test]
        public void AConfigurationTheSameHereIsntOffered()
        {
            const string text = """{ "RenameConfigs": { "web": { "FilenamePattern": "{name}" } } }""";

            var comparison = ConfigCopy.Compare(ConfigurationsOf(text), ConfigurationsOf(text));

            comparison.Offers.Should().BeEmpty();
            comparison.SameCount.Should().Be(1);
        }

        [Test]
        public void AChangedConfigurationIsOfferedWithTheSettingsThatDiffer()
        {
            var here = ConfigurationsOf("""{ "RenameConfigs": { "web": { "FilenamePattern": "{name}", "ExtensionCase": "lower", "StopOnError": true } } }""");
            var file = ConfigurationsOf("""{ "RenameConfigs": { "web": { "FilenamePattern": "{mdate:yyMMdd}_{counter:3}", "ExtensionCase": "upper", "StopOnError": false } } }""");

            var offer = ConfigCopy.Compare(file, here).Offers.Should().ContainSingle().Subject;

            offer.Type.Should().Be(ConfigOfferType.Changed);
            offer.Differences.Should().Equal(
                new SettingDifference("Filename pattern", "{name}", "{mdate:yyMMdd}_{counter:3}", false),
                new SettingDifference("Extension case", "Lower", "Upper", false),
                new SettingDifference("Stop on errors", "yes", "no", false));
        }

        [Test]
        public void AListThatDiffersIsShownWithoutItsValues()
        {
            var here = ConfigurationsOf("""{ "ImportConfigs": { "card": { "DestRoot": "C:\\Photos", "Actions": [ { "Type": "rename", "Config": "web" } ] } } }""");
            var file = ConfigurationsOf("""{ "ImportConfigs": { "card": { "DestRoot": "C:\\Photos", "Actions": [ { "Type": "rename", "Config": "web" }, { "Type": "hash" } ] } } }""");

            var offer = ConfigCopy.Compare(file, here).Offers.Should().ContainSingle().Subject;

            offer.Differences.Should().Equal(new SettingDifference("Actions", null, null, true));
        }

        [Test]
        public void AnImportConfigurationNamesTheConfigurationsItUses()
        {
            var file = ConfigurationsOf("""{ "ImportConfigs": { "card": { "DestRoot": "C:\\Photos", "Actions": [ { "Type": "rename", "Config": "web" }, { "Type": "resize", "Config": "small" }, { "Type": "hash" }, { "Type": "rename", "Config": "web" } ] } } }""");

            var offer = ConfigCopy.Compare(file, new AppConfig()).Offers.Should().ContainSingle().Subject;

            offer.Uses.Should().Equal(new ConfigReference(nameof(AppConfig.RenameConfigs), "web"), new ConfigReference(nameof(AppConfig.ResizeConfigs), "small"));
        }

        // E.g. one a newer version wrote, which a save keeps
        [Test]
        public void ASettingThisVersionDoesntKnowIsComparedToo()
        {
            var here = ConfigurationsOf("""{ "RenameConfigs": { "web": { "FilenamePattern": "{name}", "Later": 3 } } }""");
            var file = ConfigurationsOf("""{ "RenameConfigs": { "web": { "FilenamePattern": "{name}" } } }""");

            var offer = ConfigCopy.Compare(file, here).Offers.Should().ContainSingle().Subject;

            offer.Differences.Should().Equal(new SettingDifference("Later", "3", null, false));
        }
    }
}
