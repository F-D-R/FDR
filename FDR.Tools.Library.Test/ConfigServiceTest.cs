using System;
using System.IO;
using NUnit.Framework;
using AwesomeAssertions;
using Newtonsoft.Json;

namespace FDR.Tools.Library.Test
{
    // Where the configurations come from: the configurations file the app folder's appsettings.json names, started from the app
    // folder's initial file, or a -configfile. Every test names its own: an appsettings.json without one means the system's
    // place, the user's real configurations.
    [TestFixture]
    public class ConfigServiceTest : TempFolderTestBase
    {
        private string AppFolderPath => Path.Combine(tempFolderPath, "app");

        private string AppSettingsPath => Path.Combine(AppFolderPath, "appsettings.json");

        private string PlacePath => Path.Combine(tempFolderPath, "place");

        // Any name: the setting names the file itself
        private string PlaceFilePath => Path.Combine(PlacePath, "mine.json");

        private string InitialFilePath => Path.Combine(AppFolderPath, "configurations.initial.json");

        // The app folder's appsettings.json, as given
        private void WriteAppSettings(string settings)
        {
            Directory.CreateDirectory(AppFolderPath);
            File.WriteAllText(AppSettingsPath, settings);
        }

        // The app folder's appsettings.json with the configurations file given
        private void SetConfigurationsFile(string filePath)
        {
            WriteAppSettings($$"""{ "Logging": { "LogLevel": { "Default": "Information" } }, "ConfigurationsFile": {{JsonConvert.ToString(filePath)}} }""");
        }

        // A configurations file with one rename configuration of the given name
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

        // Without one it's configurations.json in the system's place for the user's settings: %APPDATA%\FDR on Windows,
        // ~/.config/FDR on Linux. Only the path is checked: loading it would read, and on a first start create, the user's real
        // configurations.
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
            // Not the system's place: a program without its appsettings.json (or a test that forgot it) mustn't reach the user's
            // real configurations
            Directory.CreateDirectory(AppFolderPath);
            var service = new ConfigService(AppFolderPath, null);

            System.Action current = () => _ = service.Current;

            current.Should().Throw<FileNotFoundException>().WithMessage($"*{AppSettingsPath}*");
        }

        // Broken JSON, or a setting that can't be a text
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
            // An existing folder, or a path that ends like one: the message says to name the file in it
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
            // The web's ASP.NET Core reads its settings (its address) from the configurations file too, so on a first start it
            // gets the initial file first, as the configurations do, but without reading them: a mistake in one doesn't keep the
            // web from its address, as the web shows it on its pages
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
            // Never one to copy the initial file to, even when it doesn't exist (-web stops before)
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
            // For one run, e.g. to try a configuration: neither the setting's file nor the initial file is used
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
            // Not a file to copy the initial file to, so a mistyped name doesn't create a configurations file somewhere unexpected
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
