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

        // As the central configurations file brings a variable to a computer that hasn't it: a folder's full path, as any system
        // writes it, is each computer's own
        [TestCase("2024", "2024")]
        [TestCase("photos/2024", "photos/2024")]
        [TestCase("D:\\Photos", null)]
        [TestCase("F:", null)]
        [TestCase("\\\\nas\\photo", null)]
        [TestCase("/volume1/photo", null)]
        public void AVariableMissingHereComesWithItsValueButAFoldersFullPath(string value, string? comesWith)
        {
            var file = ConfigurationsOf($$"""{ "Variables": { "library": {{JsonConvert.ToString(value)}} }, "ImportConfigs": { "card": { "DestRoot": "<library>/phone" } } }""");

            var offer = ConfigCopy.Compare(file, new AppConfig()).Offers.Should().ContainSingle().Subject;

            offer.MissingVariables.Should().Equal(new MissingVariable("library", comesWith, comesWith == null));
        }

        [Test]
        public void AVariableWithoutAValueInTheFileComesWithout()
        {
            var file = ConfigurationsOf("""{ "Variables": { "library": null }, "ImportConfigs": { "card": { "DestRoot": "<library>/phone" } } }""");

            var offer = ConfigCopy.Compare(file, new AppConfig()).Offers.Should().ContainSingle().Subject;

            offer.MissingVariables.Should().Equal(new MissingVariable("library", null, false));
        }

        // Written as the file's Variables have it, the name the Variables tab shows; the comparison doesn't check the file, which
        // its loading does, so one it hasn't either comes as the import writes it
        [Test]
        public void AMissingVariableIsWrittenAsTheFileHasIt()
        {
            var file = ConfigurationsOf("""{ "Variables": { "Library": "2024" }, "ImportConfigs": { "card": { "DestRoot": "<LIBRARY>/<Year>" } } }""");

            var offer = ConfigCopy.Compare(file, new AppConfig()).Offers.Should().ContainSingle().Subject;

            offer.MissingVariables.Should().Equal(new MissingVariable("Library", "2024", false), new MissingVariable("Year", null, false));
        }

        // In any letter case, as a run fills it in; it keeps its value here
        [Test]
        public void AVariableHereIsntMissing()
        {
            var here = ConfigurationsOf("""{ "Variables": { "LIBRARY": "E:\\Photos" } }""");
            var file = ConfigurationsOf("""{ "Variables": { "library": "D:\\Photos" }, "ImportConfigs": { "card": { "DestRoot": "<library>/phone" } } }""");

            var offer = ConfigCopy.Compare(file, here).Offers.Should().ContainSingle().Subject;

            offer.MissingVariables.Should().BeEmpty();
        }

        [Test]
        public void AChangedImportConfigurationNamesTheVariablesMissingHere()
        {
            var here = ConfigurationsOf("""{ "ImportConfigs": { "card": { "DestRoot": "C:\\Photos" } } }""");
            var file = ConfigurationsOf("""{ "Variables": { "library": "2024" }, "ImportConfigs": { "card": { "DestRoot": "<library>/phone" } } }""");

            var offer = ConfigCopy.Compare(file, here).Offers.Should().ContainSingle().Subject;

            offer.Type.Should().Be(ConfigOfferType.Changed);
            offer.MissingVariables.Should().Equal(new MissingVariable("library", "2024", false));
        }

        [Test]
        public void AConfigurationWithoutVariablesHasNoneMissing()
        {
            var file = ConfigurationsOf("""{ "Variables": { "library": "2024" }, "RenameConfigs": { "web": { "FilenamePattern": "{name}" } }, "ImportConfigs": { "card": { "DestRoot": "C:\\Photos" } } }""");

            var offers = ConfigCopy.Compare(file, new AppConfig()).Offers;

            offers.Should().HaveCount(2).And.OnlyContain(offer => offer.MissingVariables.Count == 0);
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
