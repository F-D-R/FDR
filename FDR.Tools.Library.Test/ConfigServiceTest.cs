using System;
using System.IO;
using NUnit.Framework;
using AwesomeAssertions;
using Newtonsoft.Json;

namespace FDR.Tools.Library.Test
{
    // Every test names its own configurations file: an appsettings.json without one means the user's real configurations
    [TestFixture]
    public class ConfigServiceTest : TempFolderTestBase
    {
        private string AppFolderPath => Path.Combine(tempFolderPath, "app");

        private string AppSettingsPath => Path.Combine(AppFolderPath, "appsettings.json");

        private string PlacePath => Path.Combine(tempFolderPath, "place");

        // Any name: the setting names the file itself
        private string PlaceFilePath => Path.Combine(PlacePath, "mine.json");

        private string InitialFilePath => Path.Combine(AppFolderPath, "configurations.initial.json");

        private void WriteAppSettings(string settings)
        {
            Directory.CreateDirectory(AppFolderPath);
            File.WriteAllText(AppSettingsPath, settings);
        }

        private void SetConfigurationsFile(string filePath)
        {
            WriteAppSettings($$"""{ "Logging": { "LogLevel": { "Default": "Information" } }, "ConfigurationsFile": {{JsonConvert.ToString(filePath)}} }""");
        }

        private static void WriteConfigurations(string path, string renameConfigName)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, $$"""{ "FormatVersion": 1, "RenameConfigs": { "{{renameConfigName}}": { "FilenamePattern": "{name}" } } }""");
        }

        private static void WriteConfigurations(string path, string renameConfigName, DateTime lastWriteUtc)
        {
            WriteConfigurations(path, renameConfigName);
            File.SetLastWriteTimeUtc(path, lastWriteUtc);
        }

        [Test]
        public void HandsOutTheSameConfigurationWhileTheFileIsUnchanged()
        {
            SetConfigurationsFile(PlaceFilePath);
            WriteConfigurations(PlaceFilePath, "first", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            var service = new ConfigService(AppFolderPath, null);

            var config = service.Current;

            config.RenameConfigs.Should().ContainKey("first");
            service.Current.Should().BeSameAs(config);
        }

        [Test]
        public void ReadsTheFileAgainWhenItHasChanged()
        {
            SetConfigurationsFile(PlaceFilePath);
            WriteConfigurations(PlaceFilePath, "first", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            var service = new ConfigService(AppFolderPath, null);
            var first = service.Current;

            // Edited by hand while the web runs
            WriteConfigurations(PlaceFilePath, "second", new DateTime(2026, 1, 1, 0, 0, 1, DateTimeKind.Utc));
            var second = service.Current;

            second.Should().NotBeSameAs(first);
            second.RenameConfigs.Should().ContainKey("second").And.NotContainKey("first");
            first.RenameConfigs.Should().ContainKey("first").And.NotContainKey("second", "a configuration once handed out doesn't change");
        }

        [Test]
        public void TheConfigurationsFileIsTheOneTheAppsSettingsName()
        {
            SetConfigurationsFile(PlaceFilePath);

            new ConfigService(AppFolderPath, null).ConfigPath.Should().Be(PlaceFilePath);
        }

        [Test]
        public void ARelativeConfigurationsFileIsInTheAppFolder()
        {
            // So a portable copy keeps its configurations next to the program
            SetConfigurationsFile("configurations.json");
            new ConfigService(AppFolderPath, null).ConfigPath.Should().Be(Path.Combine(AppFolderPath, "configurations.json"));

            SetConfigurationsFile("settings/mine.json");
            new ConfigService(AppFolderPath, null).ConfigPath.Should().Be(Path.Combine(AppFolderPath, "settings", "mine.json"));
        }

        // Only the path is checked: loading it would read, and on a first start create, the user's real configurations
        [TestCase("{ }")]
        [TestCase("""{ "ConfigurationsFile": "" }""")]
        [TestCase("""{ "ConfigurationsFile": "  " }""")]
        [TestCase("""{ "ConfigurationsFile": null }""")]
        public void WithoutAConfigurationsFileItsTheOneInTheSystemsPlaceForTheUsersSettings(string settings)
        {
            WriteAppSettings(settings);

            new ConfigService(AppFolderPath, null).ConfigPath.Should().Be(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FDR", "configurations.json"));
        }

        [Test]
        public void WithoutTheAppsSettingsFileThereIsNoConfigurationsFile()
        {
            Directory.CreateDirectory(AppFolderPath);
            var service = new ConfigService(AppFolderPath, null);

            System.Action current = () => _ = service.Current;

            current.Should().Throw<FileNotFoundException>().WithMessage($"*{AppSettingsPath}*");
        }

        [TestCase("""{ "ConfigurationsFile": """)]
        [TestCase("""{ "ConfigurationsFile": { "Path": "x" } }""")]
        public void ABrokenAppSettingsFileNamesItself(string settings)
        {
            WriteAppSettings(settings);
            var service = new ConfigService(AppFolderPath, null);

            System.Action current = () => _ = service.Current;

            current.Should().Throw<InvalidDataException>().WithMessage($"*{AppSettingsPath}*");
        }

        [Test]
        public void AFolderIsntAConfigurationsFile()
        {
            Directory.CreateDirectory(PlacePath);
            foreach (var folder in new[] { PlacePath, Path.Combine(tempFolderPath, "new") + Path.DirectorySeparatorChar })
            {
                SetConfigurationsFile(folder);
                var service = new ConfigService(AppFolderPath, null);

                System.Action current = () => _ = service.Current;

                current.Should().Throw<InvalidDataException>().WithMessage($"*{AppSettingsPath}*{Path.Combine(Path.TrimEndingDirectorySeparator(folder), "configurations.json")}*");
            }
            Directory.Exists(Path.Combine(tempFolderPath, "new")).Should().BeFalse("nothing is created");
        }

        [Test]
        public void TheFirstStartCopiesTheInitialFile()
        {
            // The configurations file's folder doesn't exist yet either
            SetConfigurationsFile(PlaceFilePath);
            WriteConfigurations(InitialFilePath, "initial");
            var initial = File.ReadAllText(InitialFilePath);

            var config = new ConfigService(AppFolderPath, null).Current;

            config.RenameConfigs.Should().ContainKey("initial");
            File.ReadAllText(PlaceFilePath).Should().Be(initial);
            File.ReadAllText(InitialFilePath).Should().Be(initial, "the initial file stays as it is, for the next first start");
            Directory.GetFiles(PlacePath).Should().Equal(new[] { PlaceFilePath }, "nothing is left behind from the copy");
        }

        [Test]
        public void TheWebsSettingsGetTheInitialFileToo()
        {
            SetConfigurationsFile(PlaceFilePath);
            Directory.CreateDirectory(AppFolderPath);
            var initial = """{ "FormatVersion": 1, "RenameConfigs": [ "not a configuration" ] }""";
            File.WriteAllText(InitialFilePath, initial);

            new ConfigService(AppFolderPath, null).EnsureConfigFile().Should().Be(PlaceFilePath);

            File.ReadAllText(PlaceFilePath).Should().Be(initial);
        }

        [Test]
        public void AConfigFileIsTheWebsSettingsFileAsItIs()
        {
            SetConfigurationsFile(PlaceFilePath);
            WriteConfigurations(InitialFilePath, "initial");
            var configFile = Path.Combine(tempFolderPath, "typo.json");

            new ConfigService(AppFolderPath, configFile).EnsureConfigFile().Should().Be(configFile);

            File.Exists(configFile).Should().BeFalse();
            Directory.Exists(PlacePath).Should().BeFalse();
        }

        [Test]
        public void TheInitialFileNeverReplacesAConfigurationsFile()
        {
            SetConfigurationsFile(PlaceFilePath);
            WriteConfigurations(InitialFilePath, "initial");
            WriteConfigurations(PlaceFilePath, "mine");
            var mine = File.ReadAllText(PlaceFilePath);

            var config = new ConfigService(AppFolderPath, null).Current;

            config.RenameConfigs.Should().ContainKey("mine").And.NotContainKey("initial");
            File.ReadAllText(PlaceFilePath).Should().Be(mine);
        }

        [Test]
        public void WithoutAConfigurationsFileOrAnInitialFileThereAreNoConfigurations()
        {
            SetConfigurationsFile(PlaceFilePath);
            var service = new ConfigService(AppFolderPath, null);

            System.Action current = () => _ = service.Current;

            current.Should().Throw<FileNotFoundException>().WithMessage($"*{PlaceFilePath}*{InitialFilePath}*");
            Directory.Exists(PlacePath).Should().BeFalse("nothing is created");
        }

        [Test]
        public void AConfigFileTakesTheSettingsFile()
        {
            SetConfigurationsFile(PlaceFilePath);
            WriteConfigurations(InitialFilePath, "initial");
            WriteConfigurations(PlaceFilePath, "mine");
            var configFile = Path.Combine(tempFolderPath, "other.json");
            WriteConfigurations(configFile, "other");

            var service = new ConfigService(AppFolderPath, configFile);

            service.ConfigPath.Should().Be(configFile);
            service.Current.RenameConfigs.Should().ContainKey("other").And.HaveCount(1);
        }

        [Test]
        public void AConfigFileThatDoesntExistIsAnError()
        {
            SetConfigurationsFile(PlaceFilePath);
            WriteConfigurations(InitialFilePath, "initial");
            var configFile = Path.Combine(tempFolderPath, "typo.json");
            var service = new ConfigService(AppFolderPath, configFile);

            System.Action current = () => _ = service.Current;

            current.Should().Throw<FileNotFoundException>().WithMessage($"The configurations file {configFile} doesn't exist!");
            File.Exists(configFile).Should().BeFalse();
            Directory.Exists(PlacePath).Should().BeFalse("the setting's file isn't used either");
        }
    }
}
