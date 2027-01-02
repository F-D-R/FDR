using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using AwesomeAssertions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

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
            var service = new ConfigService(TestPlatform, AppFolderPath, null);

            var config = service.Current;

            config.RenameConfigs.Should().ContainKey("first");
            service.Current.Should().BeSameAs(config);
        }

        [Test]
        public void ReadsTheFileAgainWhenItHasChanged()
        {
            SetConfigurationsFile(PlaceFilePath);
            WriteConfigurations(PlaceFilePath, "first", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            var service = new ConfigService(TestPlatform, AppFolderPath, null);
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

            new ConfigService(TestPlatform, AppFolderPath, null).ConfigPath.Should().Be(PlaceFilePath);
        }

        [Test]
        public void ARelativeConfigurationsFileIsInTheAppFolder()
        {
            // So a portable copy keeps its configurations next to the program
            SetConfigurationsFile("configurations.json");
            new ConfigService(TestPlatform, AppFolderPath, null).ConfigPath.Should().Be(Path.Combine(AppFolderPath, "configurations.json"));

            SetConfigurationsFile("settings/mine.json");
            new ConfigService(TestPlatform, AppFolderPath, null).ConfigPath.Should().Be(Path.Combine(AppFolderPath, "settings", "mine.json"));
        }

        // In the test's own place, the system's answer the test's (see TempFolderTestBase)
        [TestCase("{ }")]
        [TestCase("""{ "ConfigurationsFile": "" }""")]
        [TestCase("""{ "ConfigurationsFile": "  " }""")]
        [TestCase("""{ "ConfigurationsFile": null }""")]
        public void WithoutAConfigurationsFileItsTheOneInTheSystemsPlaceForTheUsersSettings(string settings)
        {
            WriteAppSettings(settings);

            new ConfigService(TestPlatform, AppFolderPath, null).ConfigPath.Should().Be(Path.Combine(TestPlatform.ApplicationDataFolderPath, "FDR", "configurations.json"));
        }

        // From the initial file on a first start, as with a file the setting names, and loaded from there
        [Test]
        public void WithoutAConfigurationsFileItsMadeInTheSystemsPlace()
        {
            WriteAppSettings("{ }");
            WriteConfigurations(InitialFilePath, "initial");
            var path = Path.Combine(TestPlatform.ApplicationDataFolderPath, "FDR", "configurations.json");
            var service = new ConfigService(TestPlatform, AppFolderPath, null);

            service.EnsureConfigFile().Should().Be(path);

            File.ReadAllText(path).Should().Be(File.ReadAllText(InitialFilePath));
            service.Current.RenameConfigs.Should().ContainKey("initial");
        }

        // E.g. a Linux service without a home folder: a file the setting names works all the same
        [Test]
        public void WithoutTheSystemsPlaceTheSettingHasToNameTheConfigurationsFile()
        {
            WriteAppSettings("{ }");
            var withoutThePlace = new Platform(TestPlatform.IsWindows, "", TestPlatform.LocalApplicationDataFolderPath);

            var configPath = () => new ConfigService(withoutThePlace, AppFolderPath, null).ConfigPath;

            configPath.Should().Throw<DirectoryNotFoundException>().WithMessage($"This system has no place for the user's settings, so ConfigurationsFile has to name the configurations file in {AppSettingsPath}.");
            SetConfigurationsFile(PlaceFilePath);
            new ConfigService(withoutThePlace, AppFolderPath, null).ConfigPath.Should().Be(PlaceFilePath);
        }

        [Test]
        public void TheSyncIsOfTheConfigurationsFileInUse()
        {
            SetConfigurationsFile(PlaceFilePath);
            var centralPath = Path.Combine(tempFolderPath, "nas", "configurations.json");
            Directory.CreateDirectory(Path.GetDirectoryName(centralPath)!);
            Directory.CreateDirectory(PlacePath);
            File.WriteAllText(PlaceFilePath, $$"""{ "FormatVersion": 1, "{{ConfigSync.CentralFileSetting}}": {{JsonConvert.ToString(centralPath)}}, "RenameConfigs": { "raw": { "FilenamePattern": "RAW/{name}" } } }""");

            new ConfigService(TestPlatform, AppFolderPath, null).Sync().Type.Should().Be(ConfigSyncType.Created);

            File.Exists(centralPath).Should().BeTrue();
        }

        // Reading the configurations tells it
        [Test]
        public void WithoutAConfigurationsFileThereIsNothingToSync()
        {
            Directory.CreateDirectory(AppFolderPath);

            var outcome = new ConfigService(TestPlatform, AppFolderPath, null).Sync();

            outcome.Type.Should().Be(ConfigSyncType.Failed);
            outcome.Error.Should().Contain(AppSettingsPath);
            ConfigSync.MessagesOf(outcome).Should().BeEmpty();
        }

        [Test]
        public void WithoutTheAppsSettingsFileThereIsNoConfigurationsFile()
        {
            Directory.CreateDirectory(AppFolderPath);
            var service = new ConfigService(TestPlatform, AppFolderPath, null);

            System.Action current = () => _ = service.Current;

            current.Should().Throw<FileNotFoundException>().WithMessage($"*{AppSettingsPath}*");
        }

        [TestCase("""{ "ConfigurationsFile": """)]
        [TestCase("""{ "ConfigurationsFile": { "Path": "x" } }""")]
        public void ABrokenAppSettingsFileNamesItself(string settings)
        {
            WriteAppSettings(settings);
            var service = new ConfigService(TestPlatform, AppFolderPath, null);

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
                var service = new ConfigService(TestPlatform, AppFolderPath, null);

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

            var config = new ConfigService(TestPlatform, AppFolderPath, null).Current;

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

            new ConfigService(TestPlatform, AppFolderPath, null).EnsureConfigFile().Should().Be(PlaceFilePath);

            File.ReadAllText(PlaceFilePath).Should().Be(initial);
        }

        [Test]
        public void AConfigFileIsTheWebsSettingsFileAsItIs()
        {
            SetConfigurationsFile(PlaceFilePath);
            WriteConfigurations(InitialFilePath, "initial");
            var configFile = Path.Combine(tempFolderPath, "typo.json");

            new ConfigService(TestPlatform, AppFolderPath, configFile).EnsureConfigFile().Should().Be(configFile);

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

            var config = new ConfigService(TestPlatform, AppFolderPath, null).Current;

            config.RenameConfigs.Should().ContainKey("mine").And.NotContainKey("initial");
            File.ReadAllText(PlaceFilePath).Should().Be(mine);
        }

        [Test]
        public void WithoutAConfigurationsFileOrAnInitialFileThereAreNoConfigurations()
        {
            SetConfigurationsFile(PlaceFilePath);
            var service = new ConfigService(TestPlatform, AppFolderPath, null);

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

            var service = new ConfigService(TestPlatform, AppFolderPath, configFile);

            service.ConfigPath.Should().Be(configFile);
            service.Current.RenameConfigs.Should().ContainKey("other").And.HaveCount(1);
        }

        [Test]
        public void AConfigFileThatDoesntExistIsAnError()
        {
            SetConfigurationsFile(PlaceFilePath);
            WriteConfigurations(InitialFilePath, "initial");
            var configFile = Path.Combine(tempFolderPath, "typo.json");
            var service = new ConfigService(TestPlatform, AppFolderPath, configFile);

            System.Action current = () => _ = service.Current;

            current.Should().Throw<FileNotFoundException>().WithMessage($"The configurations file {configFile} doesn't exist!");
            File.Exists(configFile).Should().BeFalse();
            Directory.Exists(PlacePath).Should().BeFalse("the setting's file isn't used either");
        }

        private const string Saved = """
            {
              "FormatVersion": 1,
              "Other": { "Unknown": [ 1, 2 ] },
              "RenameConfigs": {
                "first": { "FilenamePattern": "{name}_1", "Future": { "a": 1 } },
                "second": { "FilenamePattern": "{name}_2" }
              },
              "ImportConfigs": {
                "phone": { "DestRoot": "photos", "Actions": [ { "Type": "hash", "Future": "kept" } ] }
              }
            }
            """;

        private ConfigService WithSavedFile(string content)
        {
            SetConfigurationsFile(PlaceFilePath);
            Directory.CreateDirectory(PlacePath);
            File.WriteAllText(PlaceFilePath, content);
            return new ConfigService(TestPlatform, AppFolderPath, null);
        }

        private JObject SavedFile => JObject.Parse(File.ReadAllText(PlaceFilePath));

        [Test]
        public void ASaveReplacesOnlyItsEntryAndKeepsWhatTheProgramDoesntKnow()
        {
            var service = WithSavedFile(Saved);
            var first = service.Current.RenameConfigs["first"];
            var fingerprint = ConfigService.Fingerprint(first);
            first.FilenamePattern = "{name}_changed";

            service.Save(nameof(AppConfig.RenameConfigs), "first", first, fingerprint).Should().Be(ConfigSaveResult.Saved);

            var before = JObject.Parse(Saved);
            var after = SavedFile;
            ((string?)after["RenameConfigs"]!["first"]!["FilenamePattern"]).Should().Be("{name}_changed");
            JToken.DeepEquals(after["RenameConfigs"]!["first"]!["Future"], before["RenameConfigs"]!["first"]!["Future"]).Should().BeTrue();
            JToken.DeepEquals(after["RenameConfigs"]!["second"], before["RenameConfigs"]!["second"]).Should().BeTrue();
            JToken.DeepEquals(after["ImportConfigs"], before["ImportConfigs"]).Should().BeTrue();
            JToken.DeepEquals(after["Other"], before["Other"]).Should().BeTrue();
            service.Current.RenameConfigs["first"].FilenamePattern.Should().Be("{name}_changed");
        }

        [Test]
        public void TheUnknownFieldsOfAConfigurationsPartsAreKept()
        {
            var service = WithSavedFile(Saved);
            var phone = service.Current.ImportConfigs["phone"];
            var fingerprint = ConfigService.Fingerprint(phone);
            phone.DestRoot = "other photos";

            service.Save(nameof(AppConfig.ImportConfigs), "phone", phone, fingerprint).Should().Be(ConfigSaveResult.Saved);

            ((string?)SavedFile["ImportConfigs"]!["phone"]!["Actions"]![0]!["Future"]).Should().Be("kept");
        }

        [Test]
        public void ASettingGoneFromTheProgramIsntWritten()
        {
            var service = WithSavedFile(Saved);
            var first = service.Current.RenameConfigs["first"];

            service.Save(nameof(AppConfig.RenameConfigs), "first", first, ConfigService.Fingerprint(first));

            ((JObject)SavedFile["RenameConfigs"]!["first"]!).ContainsKey("RelativeFolder").Should().BeFalse();
        }

        [Test]
        public void ThePreviousFileIsKeptAsBackupAndNothingElseIsLeft()
        {
            var service = WithSavedFile(Saved);
            var first = service.Current.RenameConfigs["first"];

            service.Save(nameof(AppConfig.RenameConfigs), "first", first, ConfigService.Fingerprint(first));

            File.ReadAllText(PlaceFilePath + ".bak").Should().Be(Saved);
            Directory.GetFiles(PlacePath).Should().BeEquivalentTo(new[] { PlaceFilePath, PlaceFilePath + ".bak" });
        }

        [Test]
        public void AConfigurationChangedMeanwhileIsntOverwritten()
        {
            var service = WithSavedFile(Saved);
            var first = service.Current.RenameConfigs["first"];
            var fingerprint = ConfigService.Fingerprint(first);
            var others = Saved.Replace("{name}_1", "{name}_other");
            File.WriteAllText(PlaceFilePath, others);
            first.FilenamePattern = "{name}_mine";

            service.Save(nameof(AppConfig.RenameConfigs), "first", first, fingerprint).Should().Be(ConfigSaveResult.ChangedMeanwhile);

            File.ReadAllText(PlaceFilePath).Should().Be(others);
        }

        [Test]
        public void ANewNameIsAddedUnlessItsTaken()
        {
            var service = WithSavedFile(Saved);

            service.Save(nameof(AppConfig.RenameConfigs), "third", new RenameConfig() { FilenamePattern = "{name}_3" }, null).Should().Be(ConfigSaveResult.Saved);
            service.Save(nameof(AppConfig.RenameConfigs), "second", new RenameConfig() { FilenamePattern = "{name}_new" }, null).Should().Be(ConfigSaveResult.ChangedMeanwhile);

            service.Current.RenameConfigs["third"].FilenamePattern.Should().Be("{name}_3");
            service.Current.RenameConfigs["second"].FilenamePattern.Should().Be("{name}_2");
        }

        private const string Rename = nameof(AppConfig.RenameConfigs);

        private const string Import = nameof(AppConfig.ImportConfigs);

        private static ConfigChange Delete(string section, string name, ConfigPartBase loaded) => new(section, name, null, ConfigService.Fingerprint(loaded));

        private static string Without(string content, string section, string name)
        {
            var file = JObject.Parse(content);
            ((JObject)file[section]!).Remove(name);
            return file.ToString();
        }

        // An import configuration whose action names the rename configuration "first"
        private static readonly string UsingFirst = Saved.Replace("""{ "Type": "hash", "Future": "kept" }""", """{ "Type": "rename", "Config": "first" }""");

        [Test]
        public void SeveralChangesAreSavedTogetherInOneWrite()
        {
            var service = WithSavedFile(Saved);
            var loaded = service.Current;
            var first = loaded.RenameConfigs["first"];
            var fingerprint = ConfigService.Fingerprint(first);
            first.FilenamePattern = "{name}_changed";

            service.Save([new(Rename, "first", first, fingerprint), Delete(Rename, "second", loaded.RenameConfigs["second"]), new(Rename, "third", new RenameConfig() { FilenamePattern = "{name}_3" }, null)]).Should().BeEmpty();

            var before = JObject.Parse(Saved);
            var after = SavedFile;
            ((JObject)after[Rename]!).Properties().Select(entry => entry.Name).Should().Equal("first", "third");
            ((string?)after[Rename]!["first"]!["FilenamePattern"]).Should().Be("{name}_changed");
            JToken.DeepEquals(after[Rename]!["first"]!["Future"], before[Rename]!["first"]!["Future"]).Should().BeTrue();
            ((string?)after[Rename]!["third"]!["FilenamePattern"]).Should().Be("{name}_3");
            JToken.DeepEquals(after[Import], before[Import]).Should().BeTrue();
            JToken.DeepEquals(after["Other"], before["Other"]).Should().BeTrue();
            File.ReadAllText(PlaceFilePath + ".bak").Should().Be(Saved, "one write keeps the file as it was before all of them");
        }

        [Test]
        public void AnEntryChangedMeanwhileStopsAllTheChanges()
        {
            var service = WithSavedFile(Saved);
            var loaded = service.Current;
            var first = loaded.RenameConfigs["first"];
            var fingerprint = ConfigService.Fingerprint(first);
            var others = Saved.Replace("{name}_2", "{name}_other");
            File.WriteAllText(PlaceFilePath, others);
            first.FilenamePattern = "{name}_mine";
            var deleteSecond = Delete(Rename, "second", loaded.RenameConfigs["second"]);

            service.Save([new(Rename, "first", first, fingerprint), deleteSecond]).Should().Equal(deleteSecond);

            File.ReadAllText(PlaceFilePath).Should().Be(others);
            File.Exists(PlaceFilePath + ".bak").Should().BeFalse();
        }

        [Test]
        public void ANewNameTakenMeanwhileStopsAllTheChanges()
        {
            var service = WithSavedFile(Saved);
            var loaded = service.Current;
            var file = JObject.Parse(Saved);
            file[Rename]!["third"] = new JObject() { ["FilenamePattern"] = "{name}_other" };
            var others = file.ToString();
            File.WriteAllText(PlaceFilePath, others);
            var addThird = new ConfigChange(Rename, "third", new RenameConfig() { FilenamePattern = "{name}_3" }, null);

            service.Save([Delete(Rename, "second", loaded.RenameConfigs["second"]), addThird]).Should().Equal(addThird);

            File.ReadAllText(PlaceFilePath).Should().Be(others);
        }

        [Test]
        public void AnEntryDeletedMeanwhileNeedsNoDelete()
        {
            var service = WithSavedFile(Saved);
            var loaded = service.Current;
            File.WriteAllText(PlaceFilePath, Without(Saved, Rename, "second"));
            var first = loaded.RenameConfigs["first"];
            var fingerprint = ConfigService.Fingerprint(first);
            first.FilenamePattern = "{name}_changed";

            service.Save([Delete(Rename, "second", loaded.RenameConfigs["second"]), new(Rename, "first", first, fingerprint)]).Should().BeEmpty();

            ((JObject)SavedFile[Rename]!).Properties().Select(entry => entry.Name).Should().Equal("first");
            ((string?)SavedFile[Rename]!["first"]!["FilenamePattern"]).Should().Be("{name}_changed");
        }

        [Test]
        public void NothingIsWrittenWhenTheChangesAreDoneAlready()
        {
            var service = WithSavedFile(Saved);
            var loaded = service.Current;
            var others = Without(Saved, Rename, "second");
            File.WriteAllText(PlaceFilePath, others);

            service.Save([Delete(Rename, "second", loaded.RenameConfigs["second"])]).Should().BeEmpty();

            File.ReadAllText(PlaceFilePath).Should().Be(others);
            File.Exists(PlaceFilePath + ".bak").Should().BeFalse();
        }

        [Test]
        public void AConfigurationAnImportUsesIsntDeleted()
        {
            var service = WithSavedFile(UsingFirst);

            System.Action delete = () => service.Save([Delete(Rename, "first", service.Current.RenameConfigs["first"])]);

            delete.Should().Throw<InvalidOperationException>().WithMessage("The rename configuration \"first\" can't be deleted, as the import configuration \"phone\" uses it.");
            File.ReadAllText(PlaceFilePath).Should().Be(UsingFirst);
        }

        [Test]
        public void AConfigurationIsDeletedTogetherWithTheImportsThatUseIt()
        {
            var service = WithSavedFile(UsingFirst);
            var loaded = service.Current;

            service.Save([Delete(Rename, "first", loaded.RenameConfigs["first"]), Delete(Import, "phone", loaded.ImportConfigs["phone"])]).Should().BeEmpty();

            ((JObject)SavedFile[Rename]!).Properties().Select(entry => entry.Name).Should().Equal("second");
            ((JObject)SavedFile[Import]!).Properties().Should().BeEmpty();
        }

        [Test]
        public void AConfigurationANewImportUsesIsntDeleted()
        {
            var service = WithSavedFile(Saved);
            var loaded = service.Current;
            var copy = new ImportConfig() { DestRoot = "photos" };
            copy.Actions.Add(new FDR.Tools.Library.Action() { Type = ActionType.rename, Config = "first" });

            System.Action delete = () => service.Save([Delete(Rename, "first", loaded.RenameConfigs["first"]), new(Import, "copy", copy, null)]);

            delete.Should().Throw<InvalidOperationException>().WithMessage("The rename configuration \"first\" can't be deleted, as the import configuration \"copy\" uses it.");
            File.ReadAllText(PlaceFilePath).Should().Be(Saved);
        }

        [Test]
        public void AChangeNeedsWhatItsSavingAndAnEntryOnlyOnce()
        {
            var service = WithSavedFile(Saved);
            var loaded = service.Current;
            var deleteFirst = Delete(Rename, "first", loaded.RenameConfigs["first"]);

            System.Action withoutFingerprint = () => service.Save([new(Rename, "second", null, null)]);
            System.Action twice = () => service.Save([deleteFirst, deleteFirst with { Configuration = loaded.RenameConfigs["first"] }]);
            System.Action otherType = () => service.Save([deleteFirst, new(Rename, "third", new ConvertConfig(), null)]);

            withoutFingerprint.Should().Throw<ArgumentException>();
            twice.Should().Throw<ArgumentException>();
            otherType.Should().Throw<ArgumentException>();
            File.ReadAllText(PlaceFilePath).Should().Be(Saved);
        }

        private static readonly string SavedWithThird = Saved.Replace("\"second\": { \"FilenamePattern\": \"{name}_2\" }", "\"second\": { \"FilenamePattern\": \"{name}_2\" }, \"third\": { \"FilenamePattern\": \"{name}_3\" }");

        private IEnumerable<string> SavedRenames => ((JObject)SavedFile[Rename]!).Properties().Select(entry => entry.Name);

        // The order set by hand on the Settings page
        [Test]
        public void AnOrderIsSavedWithTheChangesInOneWrite()
        {
            var service = WithSavedFile(Saved);

            var outcome = service.Save([new(Rename, "third", new RenameConfig() { FilenamePattern = "{name}_3" }, null)], null, [], null, [new ConfigOrderChange(Rename, ["third", "second", "first"], ["first", "second"])]);

            outcome.OrdersChangedMeanwhile.Should().BeEmpty();
            SavedRenames.Should().Equal("third", "second", "first");
            JToken.DeepEquals(SavedFile[Rename]!["first"], JObject.Parse(Saved)[Rename]!["first"]).Should().BeTrue("a move keeps what the program doesn't know");
            JToken.DeepEquals(SavedFile[Import], JObject.Parse(Saved)[Import]).Should().BeTrue();
            File.ReadAllText(PlaceFilePath + ".bak").Should().Be(Saved, "the file was written once");
            service.Current.RenameConfigs.Keys.Should().Equal("third", "second", "first");
        }

        [Test]
        public void AnOrderChangedMeanwhileStopsAllTheChanges()
        {
            var service = WithSavedFile(SavedWithThird);
            var file = JObject.Parse(SavedWithThird);
            var renames = (JObject)file[Rename]!;
            var first = renames.Property("first")!;
            first.Remove();
            renames.Add(first);
            var others = file.ToString();
            File.WriteAllText(PlaceFilePath, others);
            var order = new ConfigOrderChange(Rename, ["third", "first", "second"], ["first", "second", "third"]);

            var outcome = service.Save([new(Rename, "fourth", new RenameConfig() { FilenamePattern = "{name}_4" }, null)], null, [], null, [order]);

            outcome.OrdersChangedMeanwhile.Should().Equal(order);
            outcome.ChangedMeanwhile.Should().BeEmpty();
            File.ReadAllText(PlaceFilePath).Should().Be(others);
        }

        // Only the order of the ones both know counts: one deleted meanwhile is gone, one added meanwhile comes after the others
        [Test]
        public void AConfigurationAddedOrDeletedMeanwhileDoesntChangeTheOrder()
        {
            var service = WithSavedFile(SavedWithThird);
            var file = JObject.Parse(SavedWithThird);
            var renames = (JObject)file[Rename]!;
            renames.Remove("second");
            renames.Add("fourth", new JObject() { ["FilenamePattern"] = "{name}_4" });
            File.WriteAllText(PlaceFilePath, file.ToString());

            var outcome = service.Save([], null, [], null, [new ConfigOrderChange(Rename, ["third", "second", "first"], ["first", "second", "third"])]);

            outcome.OrdersChangedMeanwhile.Should().BeEmpty();
            SavedRenames.Should().Equal("third", "first", "fourth");
        }

        [Test]
        public void TheSameOrderWritesNothing()
        {
            var service = WithSavedFile(Saved);

            service.Save([], null, [], null, [new ConfigOrderChange(Rename, ["first", "second"], ["first", "second"])]).OrdersChangedMeanwhile.Should().BeEmpty();

            File.ReadAllText(PlaceFilePath).Should().Be(Saved);
            File.Exists(PlaceFilePath + ".bak").Should().BeFalse();
        }

        [Test]
        public void AnOrderNeedsConfigurationsOrTheVariablesAndEachNameOnce()
        {
            var service = WithSavedFile(Saved);

            System.Action notASection = () => service.Save([], null, [], null, [new ConfigOrderChange("Kestrel", ["first"], ["first"])]);
            System.Action nameTwice = () => service.Save([], null, [], null, [new ConfigOrderChange(Rename, ["second", "first", "second"], ["first", "second"])]);
            System.Action variableTwice = () => service.Save([], null, [], null, [new ConfigOrderChange(nameof(AppConfig.Variables), ["year", "YEAR"], ["year"])]);
            System.Action sectionTwice = () => service.Save([], null, [], null, [new ConfigOrderChange(Rename, ["second", "first"], ["first", "second"]), new ConfigOrderChange(Rename, ["first", "second"], ["first", "second"])]);

            notASection.Should().Throw<ArgumentException>();
            nameTwice.Should().Throw<ArgumentException>();
            variableTwice.Should().Throw<ArgumentException>();
            sectionTwice.Should().Throw<ArgumentException>();
            File.ReadAllText(PlaceFilePath).Should().Be(Saved);
        }

        private static readonly string SavedWithAddress = Saved.Replace("\"FormatVersion\": 1,", "\"FormatVersion\": 1, \"Kestrel\": { \"Endpoints\": { \"Http\": { \"Url\": \"http://localhost:5200\" } } },");

        [Test]
        public void TheWebAddressIsSavedWithTheChangesInOneWrite()
        {
            var service = WithSavedFile(Saved);
            var loaded = service.Current;

            var outcome = service.Save([Delete(Rename, "second", loaded.RenameConfigs["second"])], new WebAddressChange("http://mypc:5100", null));

            outcome.ChangedMeanwhile.Should().BeEmpty();
            outcome.WebAddressChangedMeanwhile.Should().BeFalse();
            var file = SavedFile;
            ((string?)file["Kestrel"]!["Endpoints"]!["Http"]!["Url"]).Should().Be("http://mypc:5100");
            ((string?)file["AllowedHosts"]).Should().Be("mypc;localhost");
            ((JObject)file["RenameConfigs"]!).ContainsKey("second").Should().BeFalse();
            File.ReadAllText(PlaceFilePath + ".bak").Should().Be(Saved, "the file was written once");
            service.WebAddress.Should().Be("http://mypc:5100");
        }

        [Test]
        public void AWebAddressChangedMeanwhileStopsAllTheChanges()
        {
            var service = WithSavedFile(Saved);
            var loaded = service.Current;
            File.WriteAllText(PlaceFilePath, SavedWithAddress);

            var outcome = service.Save([Delete(Rename, "second", loaded.RenameConfigs["second"])], new WebAddressChange("http://localhost:5100", null));

            outcome.WebAddressChangedMeanwhile.Should().BeTrue();
            outcome.ChangedMeanwhile.Should().BeEmpty();
            File.ReadAllText(PlaceFilePath).Should().Be(SavedWithAddress);
        }

        [Test]
        public void TheSameWebAddressWritesNothing()
        {
            var service = WithSavedFile(SavedWithAddress);

            var outcome = service.Save([], new WebAddressChange("http://localhost:5200", "http://localhost:5200"));

            outcome.WebAddressChangedMeanwhile.Should().BeFalse();
            File.ReadAllText(PlaceFilePath).Should().Be(SavedWithAddress);
            File.Exists(PlaceFilePath + ".bak").Should().BeFalse();
        }

        [Test]
        public void AWebAddressThatCantBeSavedIsRefused()
        {
            var service = WithSavedFile(Saved);

            System.Action save = () => service.Save([], new WebAddressChange("http://0.0.0.0:5000", null));

            save.Should().Throw<ArgumentException>();
            File.ReadAllText(PlaceFilePath).Should().Be(Saved);
        }

        private static FolderSettingChange JpgFolder(string value, string loadedValue) => new(nameof(AppConfig.JpgFolder), value, loadedValue);

        private static FolderSettingChange RawFolder(string value, string loadedValue) => new(nameof(AppConfig.RawFolder), value, loadedValue);

        private ConfigSaveOutcome SaveFolders(ConfigService service, params FolderSettingChange[] folderSettings) => service.Save([], null, [], null, [], folderSettings);

        // An empty one too, which isn't the default; format 3, as an older program's Cleanup would go on with the RAWs in RAW
        [Test]
        public void TheFolderSettingsAreSavedWithTheChangesInOneWrite()
        {
            var service = WithSavedFile(Saved);
            var loaded = service.Current;

            var outcome = service.Save([Delete(Rename, "second", loaded.RenameConfigs["second"])], null, [], null, [], [RawFolder("", "RAW"), JpgFolder("JPG", "")]);

            outcome.FolderSettingsChangedMeanwhile.Should().BeEmpty();
            var file = SavedFile;
            ((string?)file[nameof(AppConfig.RawFolder)]).Should().BeEmpty();
            ((string?)file[nameof(AppConfig.JpgFolder)]).Should().Be("JPG");
            ((int?)file["FormatVersion"]).Should().Be(3);
            ((JObject)file["RenameConfigs"]!).ContainsKey("second").Should().BeFalse();
            File.ReadAllText(PlaceFilePath + ".bak").Should().Be(Saved, "the file was written once");
            service.Current.RawFolder.Should().BeEmpty();
            service.Current.JpgFolder.Should().Be("JPG");
        }

        // So the file keeps having the RAWs in RAW without the setting
        [Test]
        public void TheSameFolderSettingsWriteNothing()
        {
            var service = WithSavedFile(Saved);

            var outcome = SaveFolders(service, RawFolder("RAW", "RAW"), JpgFolder("", ""));

            outcome.FolderSettingsChangedMeanwhile.Should().BeEmpty();
            File.ReadAllText(PlaceFilePath).Should().Be(Saved);
            File.Exists(PlaceFilePath + ".bak").Should().BeFalse();
        }

        [Test]
        public void AFolderSettingChangedMeanwhileStopsAllTheChanges()
        {
            var service = WithSavedFile(Saved);
            var loaded = service.Current;
            var meanwhile = Saved.Replace("\"FormatVersion\": 1,", "\"FormatVersion\": 1, \"RawFolder\": \"\",");
            File.WriteAllText(PlaceFilePath, meanwhile);

            var outcome = service.Save([Delete(Rename, "second", loaded.RenameConfigs["second"])], null, [], null, [], [RawFolder("RAWs", "RAW"), JpgFolder("JPG", "")]);

            outcome.FolderSettingsChangedMeanwhile.Should().Equal(RawFolder("RAWs", "RAW"));
            outcome.ChangedMeanwhile.Should().BeEmpty();
            File.ReadAllText(PlaceFilePath).Should().Be(meanwhile);
        }

        // As the file is read, in any letter case
        [Test]
        public void AFolderSettingIsSavedOverTheOneInTheFile()
        {
            var service = WithSavedFile(Saved.Replace("\"FormatVersion\": 1,", "\"FormatVersion\": 1, \"rawfolder\": \"Raws\",", StringComparison.Ordinal));

            SaveFolders(service, RawFolder("RAW", "Raws")).FolderSettingsChangedMeanwhile.Should().BeEmpty();

            SavedFile.Properties().Where(property => string.Equals(property.Name, nameof(AppConfig.RawFolder), StringComparison.OrdinalIgnoreCase)).Select(property => (property.Name, (string?)property.Value))
                .Should().Equal(("rawfolder", "RAW"));
            ((int?)SavedFile["FormatVersion"]).Should().Be(1, "RAW is the default, so an older program reads the file");
            service.Current.RawFolder.Should().Be("RAW");
        }

        [Test]
        public void AFolderSettingThatCantBeSavedIsRefused()
        {
            var service = WithSavedFile(Saved);

            System.Action notAFoldersName = () => SaveFolders(service, RawFolder("RAW/2024", "RAW"));
            System.Action notAFolderSetting = () => SaveFolders(service, new FolderSettingChange("WebAddress", "RAW", ""));
            System.Action twice = () => SaveFolders(service, RawFolder("RAWs", "RAW"), RawFolder("Raws", "RAW"));

            notAFoldersName.Should().Throw<ArgumentException>().WithMessage("The RAW folder has to be one folder's name*");
            notAFolderSetting.Should().Throw<ArgumentException>();
            twice.Should().Throw<ArgumentException>();
            File.ReadAllText(PlaceFilePath).Should().Be(Saved);
        }

        private ConfigSaveOutcome SaveRateSettings(ConfigService service, params RateSettingChange[] rateSettings) => service.Save([], null, [], null, [], [], rateSettings);

        // Only the ones changed, a setting set back to its default too, so it stays so when the default changes; an empty one as
        // null, e.g. a level's rating left alone and Trash below for never
        [Test]
        public void MeasuresSettingsAreSavedWithTheChangesInOneWrite()
        {
            var service = WithSavedFile(Saved.Replace("\"FormatVersion\": 1,", "\"FormatVersion\": 1, \"RateSettings\": { \"Poses\": { \"LikenessPercent\": 80 } },", StringComparison.Ordinal));
            var loaded = service.Current;

            var outcome = service.Save([Delete(Rename, "second", loaded.RenameConfigs["second"])], null, [], null, [], [], [
                new RateSettingChange("Poses.LikenessPercent", 90, 80),
                new RateSettingChange("Movements.ShortestSeconds", 2.5, 1.5),
                new RateSettingChange("SharpnessLimits.Eye.TrashBelow", null, 230),
                new RateSettingChange("XmpSidecars.Ratings.Trash", null, -1),
                new RateSettingChange("FastStoneMarks.Files", MarkedFiles.Raws, MarkedFiles.Jpgs),
                new RateSettingChange("ExcelList.Write", true, false),
                new RateSettingChange("ExcelList.Name", "list.xlsx", "{pfolder}_measurements.xlsx")]);

            outcome.RateSettingsChangedMeanwhile.Should().BeEmpty();
            SavedFile["RateSettings"]!.ToString(Formatting.None).Should().Be(
                """{"Poses":{"LikenessPercent":90},"Movements":{"ShortestSeconds":2.5},"SharpnessLimits":{"Eye":{"TrashBelow":null}},"XmpSidecars":{"Ratings":{"Trash":null}},"FastStoneMarks":{"Files":"Raws"},"ExcelList":{"Write":true,"Name":"list.xlsx"}}""");
            ((JObject)SavedFile["RenameConfigs"]!).ContainsKey("second").Should().BeFalse();
            File.Exists(PlaceFilePath + ".bak").Should().BeTrue("the file was written once");
            var settings = service.Current.RateSettings;
            (settings.Poses.LikenessPercent, settings.Movements.ShortestSeconds, settings.SharpnessLimits.Eye.TrashBelow, settings.XmpSidecars.Ratings.Trash).Should().Be((90, 2.5, null, null));
            (settings.FastStoneMarks.Files, settings.ExcelList.Write, settings.ExcelList.Name).Should().Be((MarkedFiles.Raws, true, "list.xlsx"));
        }

        [Test]
        public void TheSameRateSettingsWriteNothing()
        {
            var service = WithSavedFile(Saved);

            var outcome = SaveRateSettings(service, new RateSettingChange("Poses.LikenessPercent", 90, 90), new RateSettingChange("SharpnessLimits.AutofocusPointsInFocus.TrashBelow", null, null));

            outcome.RateSettingsChangedMeanwhile.Should().BeEmpty();
            File.ReadAllText(PlaceFilePath).Should().Be(Saved);
            File.Exists(PlaceFilePath + ".bak").Should().BeFalse();
        }

        // As the program reads it, so one written by hand as 80.0 is the 80 loaded, and one that can't be read is changed
        [TestCase("80.0", false)]
        [TestCase("70", true)]
        [TestCase("\"many\"", true)]
        public void ARateSettingChangedMeanwhileStopsAllTheChanges(string likeness, bool changedMeanwhile)
        {
            var service = WithSavedFile(Saved.Replace("\"FormatVersion\": 1,", "\"FormatVersion\": 1, \"RateSettings\": { \"Poses\": { \"LikenessPercent\": 80 } },", StringComparison.Ordinal));
            var loaded = service.Current;
            var meanwhile = Saved.Replace("\"FormatVersion\": 1,", $"\"FormatVersion\": 1, \"RateSettings\": {{ \"Poses\": {{ \"LikenessPercent\": {likeness} }} }},", StringComparison.Ordinal);
            File.WriteAllText(PlaceFilePath, meanwhile);

            System.Func<ConfigSaveOutcome> save = () => service.Save([Delete(Rename, "second", loaded.RenameConfigs["second"])], null, [], null, [], [], [new RateSettingChange("Poses.LikenessPercent", 90, 80), new RateSettingChange("Poses.FrameShiftPercent", 20, 10)]);

            if (!changedMeanwhile)
            {
                save().RateSettingsChangedMeanwhile.Should().BeEmpty();
                service.Current.RateSettings.Poses.LikenessPercent.Should().Be(90);
                return;
            }
            var outcome = save();
            outcome.RateSettingsChangedMeanwhile.Should().Equal(new RateSettingChange("Poses.LikenessPercent", 90, 80));
            outcome.ChangedMeanwhile.Should().BeEmpty();
            File.ReadAllText(PlaceFilePath).Should().Be(meanwhile);
        }

        // As the file is read, in any letter case, keeping what's each computer's own beside it
        [Test]
        public void ARateSettingIsSavedOverTheOneInTheFile()
        {
            var service = WithSavedFile(Saved.Replace("\"FormatVersion\": 1,", "\"FormatVersion\": 1, \"ratesettings\": { \"excellist\": { \"write\": true, \"name\": \"list.xlsx\" } },", StringComparison.Ordinal));

            SaveRateSettings(service, new RateSettingChange("ExcelList.Name", "other.xlsx", "list.xlsx")).RateSettingsChangedMeanwhile.Should().BeEmpty();

            SavedFile["ratesettings"]!.ToString(Formatting.None).Should().Be("""{"excellist":{"write":true,"name":"other.xlsx"}}""");
            service.Current.RateSettings.ExcelList.Name.Should().Be("other.xlsx");
        }

        // The configurations file's own checks, as the save checks the whole file before writing it
        [Test]
        public void ARateSettingThatCantBeSavedIsRefused()
        {
            var service = WithSavedFile(Saved);

            System.Action outOfRange = () => SaveRateSettings(service, new RateSettingChange("Poses.LikenessPercent", 120, 90));
            System.Action notASetting = () => SaveRateSettings(service, new RateSettingChange("Poses.Likeness", 80, 90));
            System.Action aGroup = () => SaveRateSettings(service, new RateSettingChange("Poses", 80, 90));
            System.Action notItsType = () => SaveRateSettings(service, new RateSettingChange("Poses.LikenessPercent", 80.0, 90));
            System.Action loadedNotItsType = () => SaveRateSettings(service, new RateSettingChange("Poses.LikenessPercent", 80, "90"));
            System.Action notEmpty = () => SaveRateSettings(service, new RateSettingChange("Poses.LikenessPercent", null, 90));
            System.Action twice = () => SaveRateSettings(service, new RateSettingChange("Poses.LikenessPercent", 80, 90), new RateSettingChange("Poses.LikenessPercent", 70, 90));

            outOfRange.Should().Throw<InvalidDataException>().WithMessage("*RateSettings.Poses.LikenessPercent: It has to be from 0 to 100, not 120.");
            notASetting.Should().Throw<ArgumentException>().WithMessage("Poses.Likeness isn't a setting of Measure's.*");
            aGroup.Should().Throw<ArgumentException>().WithMessage("Poses isn't a setting of Measure's.*");
            notItsType.Should().Throw<ArgumentException>().WithMessage("A value given for Poses.LikenessPercent isn't of its type.*");
            loadedNotItsType.Should().Throw<ArgumentException>();
            notEmpty.Should().Throw<ArgumentException>();
            twice.Should().Throw<ArgumentException>().WithMessage("A save can change a setting of Measure's only once.*");
            File.ReadAllText(PlaceFilePath).Should().Be(Saved);
        }

        private string CentralFilePath => Path.Combine(tempFolderPath, "nas", "configurations.json");

        private static string SavedWithCentralFile(string path) => Saved.Replace("\"FormatVersion\": 1,", $"\"FormatVersion\": 1, \"{ConfigSync.CentralFileSetting}\": {JsonConvert.ToString(path)},");

        private string LastSyncedPath => ConfigSync.LastSyncedPathOf(PlaceFilePath);

        private string UnreachablePath => ConfigSync.UnreachablePathOf(PlaceFilePath);

        [Test]
        public void TheCentralConfigurationsFileIsSavedWithTheChangesInOneWrite()
        {
            var service = WithSavedFile(Saved);
            var loaded = service.Current;

            var outcome = service.Save([Delete(Rename, "second", loaded.RenameConfigs["second"])], null, [], new CentralConfigurationsFileChange(CentralFilePath, null));

            outcome.ChangedMeanwhile.Should().BeEmpty();
            outcome.CentralConfigurationsFileChangedMeanwhile.Should().BeFalse();
            ((string?)SavedFile[ConfigSync.CentralFileSetting]).Should().Be(CentralFilePath);
            ((JObject)SavedFile["RenameConfigs"]!).ContainsKey("second").Should().BeFalse();
            File.ReadAllText(PlaceFilePath + ".bak").Should().Be(Saved, "the file was written once");
            service.CentralConfigurationsFile.Should().Be(CentralFilePath);
        }

        [Test]
        public void ACentralConfigurationsFileChangedMeanwhileStopsAllTheChanges()
        {
            var service = WithSavedFile(Saved);
            var loaded = service.Current;
            var changed = SavedWithCentralFile(Path.Combine(tempFolderPath, "other", "configurations.json"));
            File.WriteAllText(PlaceFilePath, changed);

            var outcome = service.Save([Delete(Rename, "second", loaded.RenameConfigs["second"])], null, [], new CentralConfigurationsFileChange(CentralFilePath, null));

            outcome.CentralConfigurationsFileChangedMeanwhile.Should().BeTrue();
            outcome.ChangedMeanwhile.Should().BeEmpty();
            File.ReadAllText(PlaceFilePath).Should().Be(changed);
        }

        [Test]
        public void TheSameCentralConfigurationsFileWritesNothing()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CentralFilePath)!);
            var content = SavedWithCentralFile(CentralFilePath);
            var service = WithSavedFile(content);
            service.Sync().Type.Should().Be(ConfigSyncType.Created);

            var outcome = service.Save([], null, [], new CentralConfigurationsFileChange(" " + CentralFilePath + " ", CentralFilePath));

            outcome.CentralConfigurationsFileChangedMeanwhile.Should().BeFalse();
            File.ReadAllText(PlaceFilePath).Should().Be(content);
            File.Exists(PlaceFilePath + ".bak").Should().BeFalse();
            File.Exists(LastSyncedPath).Should().BeTrue("the sync goes on as it was");
        }

        [TestCase("relative")]
        [TestCase("folder")]
        [TestCase("this computer's own file")]
        public void ACentralConfigurationsFileThatCantBeOneIsRefused(string setting)
        {
            var service = WithSavedFile(Saved);
            var path = setting switch
            {
                "relative" => Path.Combine("nas", "configurations.json"),
                "folder" => Path.Combine(tempFolderPath, "nas") + Path.DirectorySeparatorChar,
                _ => PlaceFilePath
            };

            System.Action save = () => service.Save([], null, [], new CentralConfigurationsFileChange(path, null));

            save.Should().Throw<ArgumentException>();
            File.ReadAllText(PlaceFilePath).Should().Be(Saved);
        }

        // Always joined, as a merge with the central file as of an earlier sync with it would take everything changed here since
        // for this computer's changes, e.g. a fresh file's missing configurations for deletes (the user's call)
        [Test]
        public void NamingTheCentralConfigurationsFileAgainJoinsIt()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CentralFilePath)!);
            var service = WithSavedFile(SavedWithCentralFile(CentralFilePath));
            service.Sync().Type.Should().Be(ConfigSyncType.Created);
            File.WriteAllText(UnreachablePath, "{}");
            var central = File.ReadAllText(CentralFilePath);

            service.Save([], null, [], new CentralConfigurationsFileChange(null, CentralFilePath)).CentralConfigurationsFileChangedMeanwhile.Should().BeFalse();
            SavedFile.ContainsKey(ConfigSync.CentralFileSetting).Should().BeFalse();
            File.Exists(LastSyncedPath).Should().BeFalse();
            File.Exists(UnreachablePath).Should().BeFalse();
            service.Save([Delete(Rename, "second", service.Current.RenameConfigs["second"])]).Should().BeEmpty();
            File.WriteAllText(UnreachablePath, "{}");
            service.Save([], null, [], new CentralConfigurationsFileChange(CentralFilePath, null));
            File.Exists(UnreachablePath).Should().BeFalse();
            var outcome = service.Sync();

            outcome.Type.Should().Be(ConfigSyncType.Joined);
            File.ReadAllText(CentralFilePath).Should().Be(central, "the delete made meanwhile isn't taken for one to sync");
            service.Current.RenameConfigs.Keys.Should().BeEquivalentTo(new[] { "first", "second" });
            outcome.OwnCopyPath.Should().NotBeNull();
        }

        [Test]
        public void AnotherCentralConfigurationsFileDropsTheLastSync()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CentralFilePath)!);
            var service = WithSavedFile(SavedWithCentralFile(CentralFilePath));
            service.Sync().Type.Should().Be(ConfigSyncType.Created);
            File.WriteAllText(UnreachablePath, "{}");
            var other = Path.Combine(tempFolderPath, "other", "configurations.json");

            service.Save([], null, [], new CentralConfigurationsFileChange(other, CentralFilePath));

            service.CentralConfigurationsFile.Should().Be(other);
            File.Exists(LastSyncedPath).Should().BeFalse();
            File.Exists(UnreachablePath).Should().BeFalse();
        }

        private static readonly string SavedWithVariables = Saved.Replace("\"FormatVersion\": 1,", "\"FormatVersion\": 1, \"Variables\": { \"library\": \"F:/photos\", \"year\": \"2024\" },");

        private JObject SavedVariables => (JObject)SavedFile["Variables"]!;

        private IEnumerable<string> SavedVariablesText => SavedVariables.Properties().Select(entry => $"{entry.Name}={entry.Value}");

        [Test]
        public void AVariableIsSavedWithTheChangesInOneWrite()
        {
            var service = WithSavedFile(Saved);
            var loaded = service.Current;

            var outcome = service.Save([Delete(Rename, "second", loaded.RenameConfigs["second"])], null, [new VariableChange("library", "F:/photos", null)]);

            outcome.VariablesChangedMeanwhile.Should().BeEmpty();
            var file = SavedFile;
            file.Properties().Select(entry => entry.Name).Should().StartWith(new[] { "FormatVersion", "Variables" }, "the other settings use them");
            SavedVariablesText.Should().Equal("library=F:/photos");
            ((JObject)file[Rename]!).ContainsKey("second").Should().BeFalse();
            File.ReadAllText(PlaceFilePath + ".bak").Should().Be(Saved, "the file was written once");
            service.Current.Variables["library"].Should().Be("F:/photos");
        }

        [Test]
        public void AVariableIsChangedOrDeletedWhereItIs()
        {
            var service = WithSavedFile(SavedWithVariables);

            service.Save([], null, [new VariableChange("year", null, "2024"), new VariableChange("library", "G:/photos", "F:/photos"), new VariableChange("month", "03", null)]).VariablesChangedMeanwhile.Should().BeEmpty();

            SavedVariablesText.Should().Equal("library=G:/photos", "month=03");
            JToken.DeepEquals(SavedFile[Import], JObject.Parse(Saved)[Import]).Should().BeTrue();
        }

        [Test]
        public void AVariableChangedMeanwhileStopsAllTheChanges()
        {
            var service = WithSavedFile(SavedWithVariables);
            var loaded = service.Current;
            var others = SavedWithVariables.Replace("F:/photos", "H:/photos");
            File.WriteAllText(PlaceFilePath, others);
            var changeLibrary = new VariableChange("library", "G:/photos", "F:/photos");

            var outcome = service.Save([Delete(Rename, "second", loaded.RenameConfigs["second"])], null, [new VariableChange("year", "2025", "2024"), changeLibrary]);

            outcome.VariablesChangedMeanwhile.Should().Equal(changeLibrary);
            outcome.ChangedMeanwhile.Should().BeEmpty();
            File.ReadAllText(PlaceFilePath).Should().Be(others);
            File.Exists(PlaceFilePath + ".bak").Should().BeFalse();
        }

        private const string Variables = nameof(AppConfig.Variables);

        // The variables' order set by hand, their names in any letter case, as everywhere
        [Test]
        public void TheVariablesOrderIsSavedWithTheirChanges()
        {
            var service = WithSavedFile(SavedWithVariables);

            var outcome = service.Save([], null, [new VariableChange("month", "03", null)], null, [new ConfigOrderChange(Variables, ["month", "YEAR", "library"], ["Library", "year"])]);

            outcome.OrdersChangedMeanwhile.Should().BeEmpty();
            SavedVariablesText.Should().Equal("month=03", "year=2024", "library=F:/photos");
        }

        [Test]
        public void AVariablesOrderChangedMeanwhileStopsAllTheChanges()
        {
            var service = WithSavedFile(SavedWithVariables);
            var others = SavedWithVariables.Replace("\"library\": \"F:/photos\", \"year\": \"2024\"", "\"year\": \"2024\", \"library\": \"F:/photos\"");
            File.WriteAllText(PlaceFilePath, others);
            var order = new ConfigOrderChange(Variables, ["month", "library", "Year"], ["library", "year"]);

            var outcome = service.Save([], null, [new VariableChange("month", "03", null)], null, [order]);

            outcome.OrdersChangedMeanwhile.Should().Equal(order);
            File.ReadAllText(PlaceFilePath).Should().Be(others);
        }

        [TestCase("month")]
        [TestCase("Month")]
        public void ANewVariableTakenMeanwhileStopsAllTheChanges(string taken)
        {
            var service = WithSavedFile(SavedWithVariables);
            var others = SavedWithVariables.Replace("\"year\": \"2024\"", $"\"year\": \"2024\", \"{taken}\": \"04\"");
            File.WriteAllText(PlaceFilePath, others);
            var addMonth = new VariableChange("month", "03", null);

            service.Save([], null, [new VariableChange("year", "2025", "2024"), addMonth]).VariablesChangedMeanwhile.Should().Equal(addMonth);

            File.ReadAllText(PlaceFilePath).Should().Be(others);
        }

        [Test]
        public void AVariableDeletedMeanwhileNeedsNoDelete()
        {
            var service = WithSavedFile(SavedWithVariables);
            File.WriteAllText(PlaceFilePath, SavedWithVariables.Replace(", \"year\": \"2024\"", ""));

            service.Save([], null, [new VariableChange("year", null, "2024"), new VariableChange("library", "G:/photos", "F:/photos")]).VariablesChangedMeanwhile.Should().BeEmpty();

            SavedVariablesText.Should().Equal("library=G:/photos");
        }

        [Test]
        public void TheSameValueWritesNothing()
        {
            var service = WithSavedFile(SavedWithVariables);

            service.Save([], null, [new VariableChange("library", "F:/photos", "F:/photos")]).VariablesChangedMeanwhile.Should().BeEmpty();

            File.Exists(PlaceFilePath + ".bak").Should().BeFalse();
        }

        [TestCase("<library>/phone")]
        [TestCase("<LIBRARY>/phone")]
        [TestCase("F:/<year>/<library>")]
        public void AVariableAnImportUsesIsntDeleted(string destinationRoot)
        {
            var usingLibrary = SavedWithVariables.Replace("\"DestRoot\": \"photos\"", $"\"DestRoot\": \"{destinationRoot}\"");
            var service = WithSavedFile(usingLibrary);

            System.Action delete = () => service.Save([], null, [new VariableChange("library", null, "F:/photos")]);

            delete.Should().Throw<InvalidOperationException>().WithMessage("The variable \"library\" can't be deleted, as the import configuration \"phone\" uses it.");
            File.ReadAllText(PlaceFilePath).Should().Be(usingLibrary);
        }

        [Test]
        public void AVariableIsDeletedTogetherWithTheImportsThatUseIt()
        {
            var service = WithSavedFile(SavedWithVariables.Replace("\"DestRoot\": \"photos\"", "\"DestRoot\": \"<library>/phone\""));
            var loaded = service.Current;

            service.Save([Delete(Import, "phone", loaded.ImportConfigs["phone"])], null, [new VariableChange("library", null, "F:/photos")]).VariablesChangedMeanwhile.Should().BeEmpty();

            SavedVariablesText.Should().Equal("year=2024");
            ((JObject)SavedFile[Import]!).Properties().Should().BeEmpty();
        }

        [Test]
        public void AVariableANewImportUsesIsntDeleted()
        {
            var service = WithSavedFile(SavedWithVariables);

            System.Action delete = () => service.Save([new(Import, "copy", new ImportConfig() { DestRoot = "<library>" }, null)], null, [new VariableChange("library", null, "F:/photos")]);

            delete.Should().Throw<InvalidOperationException>().WithMessage("The variable \"library\" can't be deleted, as the import configuration \"copy\" uses it.");
            File.ReadAllText(PlaceFilePath).Should().Be(SavedWithVariables);
        }

        private static readonly string SavedWithAVariableWithoutAValue = Saved.Replace("\"FormatVersion\": 1,", "\"FormatVersion\": 2, \"Variables\": { \"library\": null, \"year\": \"2024\" },");

        // E.g. one a sync brought: it was loaded without a value
        [Test]
        public void AVariableWithoutAValueGetsOneOrIsDeleted()
        {
            var service = WithSavedFile(SavedWithAVariableWithoutAValue);
            service.Save([], null, [new VariableChange("library", "F:/photos", null)]).VariablesChangedMeanwhile.Should().BeEmpty();
            SavedVariablesText.Should().Equal("library=F:/photos", "year=2024");

            service = WithSavedFile(SavedWithAVariableWithoutAValue);
            service.Save([], null, [new VariableChange("library", null, null)]).VariablesChangedMeanwhile.Should().BeEmpty();
            SavedVariablesText.Should().Equal("year=2024");

            var meanwhile = new VariableChange("library", null, null);
            service = WithSavedFile(SavedWithAVariableWithoutAValue.Replace("\"library\": null", "\"library\": \"G:/photos\""));
            service.Save([], null, [meanwhile]).VariablesChangedMeanwhile.Should().Equal(meanwhile);
        }

        // An older version would take one with a variable without a value for a broken file, and offer its previous version
        [Test]
        public void AFileWithAVariableWithoutAValueIsSavedInFormat2()
        {
            var withoutFormat = Saved.Replace("\"FormatVersion\": 1,", "");
            var service = WithSavedFile(withoutFormat.Replace("\"Other\":", "\"Variables\": { \"library\": null }, \"Other\":"));
            service.Save([], null, [new VariableChange("year", "2024", null)]);
            ((int?)SavedFile["FormatVersion"]).Should().Be(2);
            SavedFile.Properties().First().Name.Should().Be("FormatVersion");
        }

        // As the Settings page sends a value emptied, or a new variable's left empty, as none is a delete
        [TestCase("")]
        [TestCase("  ")]
        public void AnEmptyValueIsSavedAsNoValue(string value)
        {
            var service = WithSavedFile(SavedWithVariables);

            service.Save([], null, [new VariableChange("library", value, "F:/photos"), new VariableChange("month", value, null)]).VariablesChangedMeanwhile.Should().BeEmpty();

            SavedVariables.Properties().Select(entry => (entry.Name, entry.Value.Type)).Should().Equal(("library", JTokenType.Null), ("year", JTokenType.String), ("month", JTokenType.Null));
            ((int?)SavedFile["FormatVersion"]).Should().Be(2);
            service.Current.Variables["library"].Should().BeNull();
        }

        // E.g. one saved so before: loaded without a value, which the page then sends as the value it loaded
        [TestCase("")]
        [TestCase("  ")]
        public void AnEmptyValueInTheFileIsTakenAsNoValue(string value)
        {
            var service = WithSavedFile(SavedWithVariables.Replace("\"library\": \"F:/photos\"", $"\"library\": \"{value}\""));
            service.Current.Variables["library"].Should().BeNull();

            service.Save([], null, [new VariableChange("library", "G:/photos", null)]).VariablesChangedMeanwhile.Should().BeEmpty();

            SavedVariablesText.Should().Equal("library=G:/photos", "year=2024");
        }

        [Test]
        public void ANewImportIsSavedWithTheVariableItUses()
        {
            var service = WithSavedFile(Saved);

            service.Save([new(Import, "copy", new ImportConfig() { DestRoot = "<library>/copy" }, null)], null, [new VariableChange("library", "F:/photos", null)]).VariablesChangedMeanwhile.Should().BeEmpty();

            service.Current.ImportConfigsForRun()["copy"].DestRoot.Should().Be(OperatingSystem.IsWindows() ? @"F:\photos\copy" : "F:/photos/copy");
        }

        [Test]
        public void AVariableWithAWrongNameIsntSaved()
        {
            var service = WithSavedFile(Saved);

            System.Action save = () => service.Save([], null, [new VariableChange("my library", "F:/photos", null)]);

            save.Should().Throw<InvalidDataException>().WithMessage($"With the changes, the configurations file {PlaceFilePath} would have an error in Variables \"my library\": *");
            File.ReadAllText(PlaceFilePath).Should().Be(Saved);
        }

        [Test]
        public void AVariableIsChangedOnlyOnceInASave()
        {
            var service = WithSavedFile(SavedWithVariables);

            System.Action twice = () => service.Save([], null, [new VariableChange("year", "2025", "2024"), new VariableChange("year", null, "2024")]);
            System.Action otherCapitals = () => service.Save([], null, [new VariableChange("year", null, "2024"), new VariableChange("Year", "2025", null)]);

            twice.Should().Throw<ArgumentException>();
            otherCapitals.Should().Throw<ArgumentException>();
            File.ReadAllText(PlaceFilePath).Should().Be(SavedWithVariables);
        }

        [Test]
        public void TheWebAddressIsTheConfigurationsFilesOwnElseTheAppsSettingsOrASPNETCores()
        {
            WithSavedFile(Saved).WebAddress.Should().BeNull();
            WithSavedFile(SavedWithAddress).WebAddress.Should().Be("http://localhost:5200");

            WithSavedFile(Saved).DefaultWebAddress.Should().Be("http://localhost:5000");
            WriteAppSettings($$"""{ "Kestrel": { "Endpoints": { "Http": { "Url": "http://localhost:5300" } } }, "ConfigurationsFile": {{JsonConvert.ToString(PlaceFilePath)}} }""");
            new ConfigService(TestPlatform, AppFolderPath, null).DefaultWebAddress.Should().Be("http://localhost:5300");
        }

        [Test]
        public void TheConfigurationsFileSettingIsAsWritten()
        {
            SetConfigurationsFile("settings/mine.json");
            new ConfigService(TestPlatform, AppFolderPath, null).FileSettingValue.Should().Be("settings/mine.json");

            WriteAppSettings("{ }");
            new ConfigService(TestPlatform, AppFolderPath, null).FileSettingValue.Should().BeNull();
        }

        private ConfigService ServiceWithTheLibrary(string? setting)
        {
            SetConfigurationsFile(PlaceFilePath);
            Directory.CreateDirectory(PlacePath);
            File.WriteAllText(PlaceFilePath, setting == null ? "{ }" : $$"""{ "librarydatabasefile": {{setting}} }""");
            return new ConfigService(TestPlatform, AppFolderPath, null);
        }

        [TestCase(null)]
        [TestCase("null")]
        [TestCase("\"\"")]
        [TestCase("\" \"")]
        public void TheLibraryIsInTheComputersOwnPlaceUnlessSet(string? setting)
        {
            ServiceWithTheLibrary(setting).LibraryPath.Should().Be(Path.Combine(TestPlatform.LocalApplicationDataFolderPath, "FDR", "library.db"));
        }

        [Test]
        public void TheLibrarysPlaceIsTheConfigurationsFiles()
        {
            var path = Path.Combine(PlacePath, "mine.db");
            var service = ServiceWithTheLibrary(JsonConvert.ToString($" {path} "));
            service.LibraryPath.Should().Be(path);

            // Changed by another program while the web runs
            File.WriteAllText(PlaceFilePath, $$"""{ "LibraryDatabaseFile": {{JsonConvert.ToString(path + "2")}} }""");
            service.LibraryPath.Should().Be(path + "2");
        }

        [Test]
        public void ALibrarysPlaceThatCantBeOneIsAnErrorOfTheConfigurationsFile()
        {
            string ErrorWith(string setting) => FluentActions.Invoking(() => ServiceWithTheLibrary(JsonConvert.ToString(setting)).LibraryPath).Should().Throw<InvalidDataException>().Which.Message;

            var start = $"The configurations file {PlaceFilePath} has an error in LibraryDatabaseFile: ";
            ErrorWith("data/mine.db").Should().Be(start + "The library database \"data/mine.db\" isn't a full path: write it with its drive.");
            foreach (var folder in new[] { PlacePath, PlacePath + Path.DirectorySeparatorChar })
                ErrorWith(folder).Should().Be(start + $"{PlacePath} is a folder, but it has to be the library database itself, e.g. {Path.Combine(PlacePath, "library.db")}.");
        }

        [Test]
        public void WithoutAPlaceForItTheLibraryHasToBeSet()
        {
            SetConfigurationsFile(PlaceFilePath);
            WriteConfigurations(PlaceFilePath, "first");
            var withoutThePlace = new Platform(TestPlatform.IsWindows, TestPlatform.ApplicationDataFolderPath, "");

            FluentActions.Invoking(() => new ConfigService(withoutThePlace, AppFolderPath, null).LibraryPath).Should().Throw<DirectoryNotFoundException>()
                .WithMessage("This system has no place for the library database: choose one on the Settings page's General tab.");
        }

        [Test]
        public void TheConfigurationsFileSettingIsFoundInAnyLetterCase()
        {
            WriteAppSettings("""{ "configurationsfile": "settings/mine.json" }""");
            var service = new ConfigService(TestPlatform, AppFolderPath, null);

            service.FileSettingValue.Should().Be("settings/mine.json");
            service.ChangeFileSetting("settings/other.json");

            var settings = JObject.Parse(File.ReadAllText(AppSettingsPath));
            settings.Properties().Should().ContainSingle().Which.Value.ToString().Should().Be("settings/other.json");
        }

        [Test]
        public void ASettingsPathIsAsTheProgramTakesIt()
        {
            // Only the path for an empty one: it's the user's real configurations
            SetConfigurationsFile(PlaceFilePath);
            var service = new ConfigService(TestPlatform, AppFolderPath, null);

            service.PathOfSetting("").Should().Be(Path.Combine(TestPlatform.ApplicationDataFolderPath, "FDR", "configurations.json"));
            service.PathOfSetting(null).Should().Be(service.PathOfSetting(""));
            service.PathOfSetting("settings/other.json").Should().Be(Path.Combine(AppFolderPath, "settings", "other.json"));
            service.PathOfSetting(PlaceFilePath).Should().Be(PlaceFilePath);
            Directory.CreateDirectory(PlacePath);
            ((System.Action)(() => service.PathOfSetting(PlacePath))).Should().Throw<ArgumentException>().WithMessage("*folder*");
        }

        [Test]
        public void AChangedPlaceGetsACopyOfTheConfigurations()
        {
            var service = WithSavedFile(Saved);
            var otherPath = Path.Combine(tempFolderPath, "other", "configurations.json");

            service.ChangeFileSetting(otherPath);

            File.ReadAllText(otherPath).Should().Be(Saved);
            File.ReadAllText(PlaceFilePath).Should().Be(Saved, "the old file stays");
            Directory.GetFiles(Path.GetDirectoryName(otherPath)!).Should().Equal(otherPath);
            var settings = JObject.Parse(File.ReadAllText(AppSettingsPath));
            ((string?)settings["ConfigurationsFile"]).Should().Be(otherPath);
            ((string?)settings["Logging"]!["LogLevel"]!["Default"]).Should().Be("Information");
            service.ConfigPath.Should().Be(otherPath);
            new ConfigService(TestPlatform, AppFolderPath, null).ConfigPath.Should().Be(otherPath);
        }

        [Test]
        public void AChangedPlaceWithAFileThereUsesItAsItIs()
        {
            var service = WithSavedFile(Saved);
            _ = service.Current;
            var otherPath = Path.Combine(tempFolderPath, "other", "theirs.json");
            WriteConfigurations(otherPath, "theirs");
            var theirs = File.ReadAllText(otherPath);

            service.ChangeFileSetting(otherPath);

            File.ReadAllText(otherPath).Should().Be(theirs);
            service.Current.RenameConfigs.Should().ContainKey("theirs").And.NotContainKey("first");
        }

        [Test]
        public void ARelativePlaceIsSavedAsWritten()
        {
            var service = WithSavedFile(Saved);

            service.ChangeFileSetting("settings/other.json");

            ((string?)JObject.Parse(File.ReadAllText(AppSettingsPath))["ConfigurationsFile"]).Should().Be("settings/other.json");
            File.ReadAllText(Path.Combine(AppFolderPath, "settings", "other.json")).Should().Be(Saved);
        }

        [Test]
        public void APlaceThatsAFolderIsRefused()
        {
            var service = WithSavedFile(Saved);
            var before = File.ReadAllText(AppSettingsPath);

            System.Action change = () => service.ChangeFileSetting(PlacePath);

            change.Should().Throw<ArgumentException>();
            File.ReadAllText(AppSettingsPath).Should().Be(before);
        }

        [Test]
        public void WithoutAFileAtTheOldPlaceNothingIsCopied()
        {
            SetConfigurationsFile(PlaceFilePath);
            var service = new ConfigService(TestPlatform, AppFolderPath, null);
            var otherPath = Path.Combine(tempFolderPath, "other", "configurations.json");

            service.ChangeFileSetting(otherPath);

            File.Exists(otherPath).Should().BeFalse();
            ((string?)JObject.Parse(File.ReadAllText(AppSettingsPath))["ConfigurationsFile"]).Should().Be(otherPath);
        }

        [Test]
        public void AConfigurationsFileGivenToTheProgramStaysWhenThePlaceChanges()
        {
            WithSavedFile(Saved);
            var given = Path.Combine(tempFolderPath, "given.json");
            WriteConfigurations(given, "given");
            var service = new ConfigService(TestPlatform, AppFolderPath, given);
            var otherPath = Path.Combine(tempFolderPath, "other", "configurations.json");

            service.ChangeFileSetting(otherPath);

            service.GivenFilePath.Should().Be(given);
            service.ConfigPath.Should().Be(given);
            File.ReadAllText(otherPath).Should().Be(Saved, "the copy is of the setting's file");
        }

        // Windows doesn't write a file over one another program has open, e.g. a virus scanner for a moment after it was written
        [Test]
        public void ChangingThePlaceWaitsForAReaderOfTheSettingsFile()
        {
            var service = WithSavedFile(Saved);
            var otherPath = Path.Combine(tempFolderPath, "other", "configurations.json");
            using var reading = new FileStream(AppSettingsPath, FileMode.Open, FileAccess.Read, FileShare.Read);

            var changing = Task.Run(() => service.ChangeFileSetting(otherPath));

            changing.Wait(TimeSpan.FromMilliseconds(500)).Should().BeFalse();
            reading.Dispose();
            changing.Wait(TimeSpan.FromSeconds(5)).Should().BeTrue();
            service.ConfigPath.Should().Be(otherPath);
        }

        [Test]
        public void ASaveWaitsForAnotherSavesLock()
        {
            var service = WithSavedFile(Saved);
            var other = ConfigLock.Take(PlaceFilePath, TimeSpan.FromSeconds(30));

            var saving = Task.Run(() => service.Save(nameof(AppConfig.RenameConfigs), "third", new RenameConfig() { FilenamePattern = "{name}_3" }, null));

            saving.Wait(TimeSpan.FromMilliseconds(500)).Should().BeFalse();
            other.Dispose();
            saving.Wait(TimeSpan.FromSeconds(5)).Should().BeTrue();
            saving.Result.Should().Be(ConfigSaveResult.Saved);
        }

        [Test]
        public void ASaveWaitsForAReaderOfTheFile()
        {
            var service = WithSavedFile(Saved);
            using var reading = new FileStream(PlaceFilePath, FileMode.Open, FileAccess.Read, FileShare.Read);

            var saving = Task.Run(() => service.Save(nameof(AppConfig.RenameConfigs), "third", new RenameConfig() { FilenamePattern = "{name}_3" }, null));
            Thread.Sleep(200);
            reading.Dispose();

            saving.Wait(TimeSpan.FromSeconds(5)).Should().BeTrue();
            saving.Result.Should().Be(ConfigSaveResult.Saved);
            service.Current.RenameConfigs.Should().ContainKey("third");
        }

        [Test]
        public void OnlyAConfigurationOfItsSectionsTypeIsSaved()
        {
            var service = WithSavedFile(Saved);

            System.Action unknownSection = () => service.Save("Other", "third", new RenameConfig(), null);
            System.Action otherType = () => service.Save(nameof(AppConfig.RenameConfigs), "third", new ConvertConfig(), null);

            unknownSection.Should().Throw<ArgumentException>();
            otherType.Should().Throw<ArgumentException>();
            File.ReadAllText(PlaceFilePath).Should().Be(Saved);
        }

        [Test]
        public void ASaveThatLostItsLockMeanwhileGivesUp()
        {
            // A reader holds the save at the swap while another save takes the lock over
            var service = WithSavedFile(Saved);
            using var reading = new FileStream(PlaceFilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var saving = Task.Run(() => service.Save(nameof(AppConfig.RenameConfigs), "third", new RenameConfig() { FilenamePattern = "{name}_3" }, null));
            Thread.Sleep(300);
            var other = """{ "Computer": "another computer", "ProcessId": 1, "Id": "other" }""";
            ConfigLockTest.WriteLockOfAnotherSave(PlaceFilePath + ".lock", other);

            var failure = Assert.Throws<AggregateException>(() => saving.Wait(TimeSpan.FromSeconds(5)))!;

            reading.Dispose();
            failure.InnerException.Should().BeOfType<IOException>().Which.Message.Should().Contain("took over");
            File.ReadAllText(PlaceFilePath).Should().Be(Saved);
            File.ReadAllText(PlaceFilePath + ".lock").Should().Be(other);
            Directory.GetFiles(PlacePath).Should().BeEquivalentTo(new[] { PlaceFilePath, PlaceFilePath + ".lock" });
        }

        [Test]
        public void AFileThatCantBeOpenedWithoutASaveIsAnErrorAtOnce()
        {
            var service = WithSavedFile(Saved);
            using var busy = new FileStream(PlaceFilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var watch = Stopwatch.StartNew();

            System.Action reading = () => _ = service.Current;

            reading.Should().Throw<IOException>();
            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1));
        }

        [Test]
        public void ABrokenFileIsntSavedInto()
        {
            var broken = """{ "RenameConfigs": { """;
            var service = WithSavedFile(broken);

            System.Action save = () => service.Save(nameof(AppConfig.RenameConfigs), "third", new RenameConfig() { FilenamePattern = "{name}_3" }, null);

            save.Should().Throw<InvalidDataException>().WithMessage($"The configurations file {PlaceFilePath} has an error: *");
            File.ReadAllText(PlaceFilePath).Should().Be(broken);
        }

        [Test]
        public void AFileInANewerFormatIsntSavedInto()
        {
            var newer = $$"""{ "FormatVersion": {{AppConfig.CurrentFormatVersion + 1}}, "RenameConfigs": { } }""";
            var service = WithSavedFile(newer);

            System.Action save = () => service.Save(nameof(AppConfig.RenameConfigs), "third", new RenameConfig() { FilenamePattern = "{name}_3" }, null);

            save.Should().Throw<InvalidDataException>().WithMessage("*newer version*");
            File.ReadAllText(PlaceFilePath).Should().Be(newer);
        }

        // Another program changed an entry meanwhile, e.g. by hand: written, the file couldn't be loaded, and a later save would
        // make it the backup too
        [TestCase("""{ "FilenamePattern": "" }""", " in RenameConfigs \"second\": *")]
        [TestCase("""{ "FilenamePattern": "{name}_2", "FilenameCase": "sideways" }""", ": *sideways*")]
        public void ASaveThatWouldLeaveAnErrorInTheFileSavesNothing(string second, string error)
        {
            var service = WithSavedFile(Saved);
            var first = service.Current.RenameConfigs["first"];
            var fingerprint = ConfigService.Fingerprint(first);
            var changed = Saved.Replace("""{ "FilenamePattern": "{name}_2" }""", second);
            File.WriteAllText(PlaceFilePath, changed);
            first.FilenamePattern = "{name}_mine";

            System.Action save = () => service.Save(Rename, "first", first, fingerprint);

            save.Should().Throw<InvalidDataException>().WithMessage($"With the changes, the configurations file {PlaceFilePath} would have an error{error}");
            File.ReadAllText(PlaceFilePath).Should().Be(changed);
            File.Exists(PlaceFilePath + ".bak").Should().BeFalse();
        }

        [Test]
        public void AConfigurationWithAnErrorIsntSaved()
        {
            var service = WithSavedFile(Saved);

            System.Action save = () => service.Save(Rename, "third", new RenameConfig() { FilenamePattern = " " }, null);

            save.Should().Throw<InvalidDataException>().WithMessage($"With the changes, the configurations file {PlaceFilePath} would have an error in RenameConfigs \"third\": *");
            File.ReadAllText(PlaceFilePath).Should().Be(Saved);
        }

        [Test]
        public void AWebAddressIsntSavedIntoAFileThatWouldHaveAnError()
        {
            var service = WithSavedFile(Saved);
            var changed = Saved.Replace("{name}_2", "");
            File.WriteAllText(PlaceFilePath, changed);

            System.Action save = () => service.Save([], new WebAddressChange("http://localhost:5200", null));

            save.Should().Throw<InvalidDataException>().WithMessage($"With the changes, the configurations file {PlaceFilePath} would have an error in RenameConfigs \"second\": *");
            File.ReadAllText(PlaceFilePath).Should().Be(changed);
        }

        [Test]
        public void ConfigurationsWithAnErrorArentCopiedToANewPlace()
        {
            var service = WithSavedFile(Saved.Replace("{name}_2", ""));
            var before = File.ReadAllText(AppSettingsPath);
            var otherPath = Path.Combine(tempFolderPath, "other", "configurations.json");

            System.Action change = () => service.ChangeFileSetting(otherPath);

            change.Should().Throw<InvalidDataException>().WithMessage($"The configurations can't be copied to {otherPath}: The configurations file {PlaceFilePath} has an error in RenameConfigs \"second\": *");
            File.Exists(otherPath).Should().BeFalse();
            File.ReadAllText(AppSettingsPath).Should().Be(before);
        }

        [Test]
        public void ConfigurationsWithAnErrorCanStillGoToAPlaceWithAFile()
        {
            var service = WithSavedFile(Broken);
            var otherPath = Path.Combine(tempFolderPath, "other", "theirs.json");
            WriteConfigurations(otherPath, "theirs");

            service.ChangeFileSetting(otherPath);

            service.Current.RenameConfigs.Should().ContainKey("theirs");
        }

        private const string Broken = """{ "FormatVersion": 1, "RenameConfigs": { """;

        // Broken by hand after a save, which kept the file before it
        private ConfigService WithBrokenFile(string previous)
        {
            var service = WithSavedFile(Broken);
            File.WriteAllText(PlaceFilePath + ".bak", previous);
            return service;
        }

        [Test]
        public void ThePreviousVersionIsFoundAsItLoads()
        {
            var service = WithBrokenFile(Saved);
            var savedTime = new DateTime(2026, 1, 2, 3, 4, 0, DateTimeKind.Local);
            File.SetLastWriteTime(PlaceFilePath + ".bak", savedTime);

            var previous = service.FindPreviousVersion()!;

            previous.Should().NotBeNull();
            previous.Path.Should().Be(PlaceFilePath + ".bak");
            previous.SavedTime.Should().Be(savedTime);
            previous.Error.Should().BeNull();
            previous.Configurations!.RenameConfigs.Keys.Should().BeEquivalentTo("first", "second");
            service.NoteOnPreviousVersion().Should().Be("The web's Settings page can bring back the previous version, from 2026-01-02 03:04.");
        }

        [Test]
        public void APreviousVersionWithAnErrorIsFoundWithIt()
        {
            var service = WithBrokenFile(Saved.Replace("{name}_2", ""));

            var previous = service.FindPreviousVersion()!;

            previous.Should().NotBeNull();
            previous.Configurations.Should().BeNull();
            previous.Error.Should().Match($"The configurations file {PlaceFilePath}.bak has an error in RenameConfigs \"second\": *");
            service.NoteOnPreviousVersion().Should().BeNull();
        }

        [Test]
        public void WithoutABackupThereIsNoPreviousVersion()
        {
            var service = WithSavedFile(Broken);

            service.FindPreviousVersion().Should().BeNull();
            service.NoteOnPreviousVersion().Should().BeNull();
        }

        // Only a file with an error points to it: a newer version's file is read by a newer program
        [TestCase(Saved)]
        [TestCase("""{ "FormatVersion": {newer} }""")]
        public void AFileWithoutAnErrorDoesntPointToItsPreviousVersion(string content)
        {
            var service = WithSavedFile(content.Replace("{newer}", (AppConfig.CurrentFormatVersion + 1).ToString()));
            File.WriteAllText(PlaceFilePath + ".bak", Saved);

            service.NoteOnPreviousVersion().Should().BeNull();
        }

        [Test]
        public void BringingBackThePreviousVersionKeepsTheFileWithTheErrorAsTheBackup()
        {
            var service = WithBrokenFile(Saved);
            var previous = service.FindPreviousVersion()!;

            service.BringBackPreviousVersion(previous.FileFingerprint, previous.Fingerprint).Should().Be(ConfigSaveResult.Saved);

            File.ReadAllText(PlaceFilePath).Should().Be(Saved);
            File.ReadAllText(PlaceFilePath + ".bak").Should().Be(Broken);
            Directory.GetFiles(PlacePath).Should().BeEquivalentTo(new[] { PlaceFilePath, PlaceFilePath + ".bak" });
            service.Current.RenameConfigs.Should().ContainKey("first");
        }

        [TestCase("the file changed")]
        [TestCase("the backup changed")]
        [TestCase("the backup deleted")]
        public void ThePreviousVersionIsntBroughtBackWhenAnotherProgramChangedTheFilesMeanwhile(string meanwhile)
        {
            var service = WithBrokenFile(Saved);
            var previous = service.FindPreviousVersion()!;
            if (meanwhile == "the file changed") File.WriteAllText(PlaceFilePath, Broken + " ");
            if (meanwhile == "the backup changed") File.WriteAllText(PlaceFilePath + ".bak", Saved.Replace("{name}_2", "{name}_other"));
            if (meanwhile == "the backup deleted") File.Delete(PlaceFilePath + ".bak");
            var file = File.ReadAllText(PlaceFilePath);

            service.BringBackPreviousVersion(previous.FileFingerprint, previous.Fingerprint).Should().Be(ConfigSaveResult.ChangedMeanwhile);

            File.ReadAllText(PlaceFilePath).Should().Be(file);
        }

        [Test]
        public void APreviousVersionWithAnErrorIsntBroughtBack()
        {
            var previousWithError = Saved.Replace("{name}_2", "");
            var service = WithBrokenFile(previousWithError);
            var previous = service.FindPreviousVersion()!;

            System.Action bringBack = () => service.BringBackPreviousVersion(previous.FileFingerprint, previous.Fingerprint);

            bringBack.Should().Throw<InvalidDataException>().WithMessage($"The configurations file {PlaceFilePath}.bak has an error in RenameConfigs \"second\": *");
            File.ReadAllText(PlaceFilePath).Should().Be(Broken);
            File.ReadAllText(PlaceFilePath + ".bak").Should().Be(previousWithError);
        }

        [Test]
        public void BringingBackThePreviousVersionWaitsForASavesLock()
        {
            var service = WithBrokenFile(Saved);
            var previous = service.FindPreviousVersion()!;
            var other = ConfigLock.Take(PlaceFilePath, TimeSpan.FromSeconds(30));

            var bringing = Task.Run(() => service.BringBackPreviousVersion(previous.FileFingerprint, previous.Fingerprint));

            bringing.Wait(TimeSpan.FromMilliseconds(500)).Should().BeFalse();
            File.ReadAllText(PlaceFilePath).Should().Be(Broken);
            other.Dispose();
            bringing.Wait(TimeSpan.FromSeconds(5)).Should().BeTrue();
            bringing.Result.Should().Be(ConfigSaveResult.Saved);
        }

        // The previous version may be the file before a sync that brought another computer's changes, which the next sync would
        // otherwise undo on the NAS (the user's call)
        [Test]
        public void BringingBackThePreviousVersionJoinsTheCentralFileAgain()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CentralFilePath)!);
            var service = WithSavedFile(SavedWithCentralFile(CentralFilePath));
            service.Sync().Type.Should().Be(ConfigSyncType.Created);
            var fromAnother = JObject.Parse(File.ReadAllText(CentralFilePath));
            fromAnother["RenameConfigs"]!["third"] = new JObject() { ["FilenamePattern"] = "{name}_3" };
            File.WriteAllText(CentralFilePath, fromAnother.ToString());
            service.Sync().Type.Should().Be(ConfigSyncType.Synced);
            File.WriteAllText(PlaceFilePath, Broken);
            var previous = service.FindPreviousVersion()!;
            var central = File.ReadAllText(CentralFilePath);

            service.BringBackPreviousVersion(previous.FileFingerprint, previous.Fingerprint).Should().Be(ConfigSaveResult.Saved);
            var outcome = service.Sync();

            outcome.Type.Should().Be(ConfigSyncType.Joined);
            File.ReadAllText(CentralFilePath).Should().Be(central, "nothing changes on the NAS");
            service.Current.RenameConfigs.Keys.Should().BeEquivalentTo(new[] { "first", "second", "third" });
            ((JObject)JObject.Parse(File.ReadAllText(outcome.OwnCopyPath!))["RenameConfigs"]!).ContainsKey("third").Should().BeFalse("it's the brought-back file");
            File.ReadAllText(PlaceFilePath + ".bak").Should().Be(Broken, "the file with the error is still kept");
        }

        [Test]
        public void ASaveWritesTheFormatVersion()
        {
            var service = WithSavedFile("""{ "RenameConfigs": { } }""");

            service.Save(nameof(AppConfig.RenameConfigs), "third", new RenameConfig() { FilenamePattern = "{name}_3" }, null);

            ((int?)SavedFile["FormatVersion"]).Should().Be(1, "the lowest format that has what the file holds");
        }

        [Test]
        public void TheFirstSaveStartsFromTheInitialFile()
        {
            SetConfigurationsFile(PlaceFilePath);
            WriteConfigurations(InitialFilePath, "initial");
            var service = new ConfigService(TestPlatform, AppFolderPath, null);

            service.Save(nameof(AppConfig.RenameConfigs), "third", new RenameConfig() { FilenamePattern = "{name}_3" }, null).Should().Be(ConfigSaveResult.Saved);

            service.Current.RenameConfigs.Keys.Should().BeEquivalentTo(new[] { "initial", "third" });
        }

        [Test]
        public void AReaderWaitsForAFileBeingSwapped()
        {
            var service = WithSavedFile(Saved);
            using var other = ConfigLock.Take(PlaceFilePath, TimeSpan.FromSeconds(30));
            using var busy = new FileStream(PlaceFilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

            var reading = Task.Run(() => service.Current);
            Thread.Sleep(300);
            busy.Dispose();

            reading.Wait(TimeSpan.FromSeconds(5)).Should().BeTrue();
            reading.Result.RenameConfigs.Should().ContainKey("first");
        }

        [Test]
        public void AReadThatFindsTheNameFreeTriesAgainOnceTheFileIsBack()
        {
            // Another save's swap left the name free for a moment, and gave its lock back before the reader looked
            WithSavedFile(Saved);
            var reads = 0;

            var read = ConfigService.ReadWhenNotBusy(PlaceFilePath, path => ++reads == 1 ? throw new FileNotFoundException("The swap left the name free.", path) : AppConfig.Load(path));

            read.RenameConfigs.Should().ContainKey("first");
            reads.Should().Be(2);
        }

        [Test]
        public void AReadOfAFileThatIsntThereIsAnErrorAtOnce()
        {
            var watch = Stopwatch.StartNew();

            var reading = () => ConfigService.ReadWhenNotBusy(Path.Combine(PlacePath, "missing.json"), AppConfig.Load);

            reading.Should().Throw<FileNotFoundException>();
            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1));
        }

        [Test]
        public void TheInitialFileIsCopiedOnlyUnderTheLockAfterLookingAgain()
        {
            // Another save's swap can leave the name free for a moment: that's no first start
            SetConfigurationsFile(PlaceFilePath);
            WriteConfigurations(InitialFilePath, "initial");
            var other = ConfigLock.Take(PlaceFilePath, TimeSpan.FromSeconds(30));
            var service = new ConfigService(TestPlatform, AppFolderPath, null);

            var reading = Task.Run(() => service.Current);
            reading.Wait(TimeSpan.FromMilliseconds(500)).Should().BeFalse("another save holds the lock");
            WriteConfigurations(PlaceFilePath, "saved");
            other.Dispose();

            reading.Wait(TimeSpan.FromSeconds(5)).Should().BeTrue();
            reading.Result.RenameConfigs.Keys.Should().Equal("saved");
        }
    }
}
