using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using AwesomeAssertions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class ConfigSyncTest : TempFolderTestBase
    {
        private const string Computer = "NOTEBOOK";
        private const string Renames = nameof(AppConfig.RenameConfigs);

        private const string Raw = """{ "raw": { "FilenamePattern": "RAW/{name}" } }""";
        private const string Plain = """{ "plain": { "FilenamePattern": "{name}" } }""";
        private const string RawAndPlain = """{ "raw": { "FilenamePattern": "RAW/{name}" }, "plain": { "FilenamePattern": "{name}" } }""";
        private const string PlainAndRaw = """{ "plain": { "FilenamePattern": "{name}" }, "raw": { "FilenamePattern": "RAW/{name}" } }""";

        // Each test's own computer and NAS
        private string folder = null!;
        private int looks;

        private string LocalPath => Path.Combine(folder, "configurations.json");
        private string NasPath => Path.Combine(folder, "nas");
        private string CentralPath => Path.Combine(NasPath, "configurations.json");
        private string LastSyncedPath => ConfigSync.LastSyncedPathOf(LocalPath);
        private string UnreachablePath => ConfigSync.UnreachablePathOf(LocalPath);

        public override void SetUp()
        {
            base.SetUp();
            folder = Path.Combine(tempFolderPath, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(NasPath);
            looks = 0;
        }

        // This computer's file: its configurations, its own settings and the central file's place
        private static string Local(string renames, string centralPath, string imports = "{}")
        {
            return $$"""{ "FormatVersion": 1, "Kestrel": { "Endpoints": { "Http": { "Url": "http://notebook:5000" } } }, "AllowedHosts": "notebook;localhost", "Variables": { "library": "F:" }, "{{ConfigSync.CentralFileSetting}}": {{JsonConvert.ToString(centralPath)}}, "RenameConfigs": {{renames}}, "ImportConfigs": {{imports}} }""";
        }

        private void WriteLocal(string renames, string imports = "{}") => File.WriteAllText(LocalPath, Local(renames, CentralPath, imports));

        // The variable's name only, as a folder's value isn't shared
        private static string Central(string renames, string imports = "{}") => $$"""{ "FormatVersion": 2, "Variables": { "library": null }, "RenameConfigs": {{renames}}, "ImportConfigs": {{imports}} }""";

        // Each as name=value, or its name alone without a value
        private static List<string> VariablesIn(string path) => ((JObject?)Read(path)[nameof(AppConfig.Variables)])?.Properties().Select(entry => entry.Value.Type == JTokenType.Null ? entry.Name : $"{entry.Name}={entry.Value}").ToList() ?? [];

        private ConfigSyncOutcome Sync() => ConfigSync.Run(LocalPath, Computer, TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(5), path => { looks++; return ConfigSync.LookAt(path); });

        private static JObject Read(string path) => JObject.Parse(File.ReadAllText(path));

        private static List<string> RenamesIn(string path) => ((JObject)Read(path)[Renames]!).Properties().Select(entry => entry.Name).ToList();

        // A computer that has synced with the central file, which it made
        private void Joined(string renames, string imports = "{}")
        {
            WriteLocal(renames, imports);
            Sync().Type.Should().Be(ConfigSyncType.Created);
            looks = 0;
        }

        [Test]
        public void NothingHappensWithoutACentralFile()
        {
            File.WriteAllText(LocalPath, Central(Raw));
            Sync().Type.Should().Be(ConfigSyncType.NotSet);
            File.WriteAllText(LocalPath, Local(Raw, " "));
            Sync().Type.Should().Be(ConfigSyncType.NotSet);

            looks.Should().Be(0);
            Directory.GetFiles(folder).Should().Equal(LocalPath);
        }

        [Test]
        public void AMissingCentralFileIsMadeOfThisComputersConfigurations()
        {
            WriteLocal(Raw);
            var before = File.ReadAllBytes(LocalPath);

            var outcome = Sync();

            outcome.Type.Should().Be(ConfigSyncType.Created);
            outcome.CentralPath.Should().Be(CentralPath);
            Read(CentralPath).Properties().Select(setting => setting.Name).Should().Equal("FormatVersion", nameof(AppConfig.Variables), Renames, nameof(AppConfig.ImportConfigs));
            ((int?)Read(CentralPath)["FormatVersion"]).Should().Be(2, "an older version would take a file with a variable without a value for a broken one");
            VariablesIn(CentralPath).Should().Equal(["library"], "a folder's value isn't shared");
            RenamesIn(CentralPath).Should().Equal("raw");
            File.ReadAllBytes(LocalPath).Should().Equal(before);
            RenamesIn(LastSyncedPath).Should().Equal("raw");
        }

        // So a new computer gets its configurations from the NAS, and a new install's initial configurations don't come back to
        // the NAS where they were deleted
        [Test]
        public void AnExistingCentralFileIsTakenAsItIsAndThisComputersOwnKeptInACopy()
        {
            File.WriteAllText(CentralPath, Central(Plain));
            var central = File.ReadAllBytes(CentralPath);
            WriteLocal(Raw);
            var own = File.ReadAllBytes(LocalPath);
            File.WriteAllText(ConfigService.BackupPathOf(LocalPath), Local(RawAndPlain, CentralPath));

            var outcome = Sync();

            outcome.Type.Should().Be(ConfigSyncType.Joined);
            outcome.OwnCopyPath.Should().Be(Path.Combine(folder, "configurations.own.json"));
            File.ReadAllBytes(outcome.OwnCopyPath!).Should().Equal(own);
            RenamesIn(LocalPath).Should().Equal("plain");
            var local = Read(LocalPath);
            foreach (var setting in new[] { "Kestrel", "AllowedHosts", "Variables", ConfigSync.CentralFileSetting })
                JToken.DeepEquals(local[setting], JObject.Parse(Local(Raw, CentralPath))[setting]).Should().BeTrue(setting + " stays this computer's own");
            File.ReadAllBytes(CentralPath).Should().Equal(central);
            // Brought back, it would take every central configuration it hasn't for one deleted here
            File.Exists(ConfigService.BackupPathOf(LocalPath)).Should().BeFalse();
            RenamesIn(LastSyncedPath).Should().Equal("plain");
        }

        [Test]
        public void ACopyFromAnEarlierJoiningIsKept()
        {
            File.WriteAllText(CentralPath, Central(Plain));
            WriteLocal(Raw);
            var earlier = Path.Combine(folder, "configurations.own.json");
            File.WriteAllText(earlier, "earlier");

            var outcome = Sync();

            outcome.OwnCopyPath.Should().Be(Path.Combine(folder, "configurations.own 2.json"));
            File.ReadAllText(earlier).Should().Be("earlier");
        }

        [Test]
        public void JoiningWithTheSameConfigurationsKeepsNoCopy()
        {
            File.WriteAllText(CentralPath, Central(Raw));
            WriteLocal(Raw);

            var outcome = Sync();

            outcome.Type.Should().Be(ConfigSyncType.Joined);
            outcome.OwnCopyPath.Should().BeNull();
            File.Exists(Path.Combine(folder, "configurations.own.json")).Should().BeFalse();
        }

        // A first sync takes the central file as it is, its order too (the user's call)
        [Test]
        public void JoiningTakesTheCentralFilesOrder()
        {
            File.WriteAllText(CentralPath, Central(PlainAndRaw));
            WriteLocal(RawAndPlain);

            var outcome = Sync();

            outcome.Type.Should().Be(ConfigSyncType.Joined);
            outcome.OwnCopyPath.Should().BeNull("only the order was different");
            RenamesIn(LocalPath).Should().Equal("plain", "raw");
        }

        [Test]
        public void AnotherCentralFileIsJoined()
        {
            Joined(Raw);
            var other = Path.Combine(folder, "other", "configurations.json");
            Directory.CreateDirectory(Path.GetDirectoryName(other)!);
            File.WriteAllText(other, Central(Plain));
            File.WriteAllText(LocalPath, Local(Raw, other));

            var outcome = Sync();

            outcome.Type.Should().Be(ConfigSyncType.Joined);
            RenamesIn(LocalPath).Should().Equal("plain");
            RenamesIn(CentralPath).Should().Equal(["raw"], "the first central file is left as it was");
        }

        [Test]
        public void NothingIsWrittenWhenNeitherSideChanged()
        {
            Joined(Raw);
            var paths = new[] { LocalPath, CentralPath, LastSyncedPath };
            var times = paths.Select(File.GetLastWriteTimeUtc).ToList();

            var outcome = Sync();

            outcome.Type.Should().Be(ConfigSyncType.UpToDate);
            looks.Should().Be(1);
            paths.Select(File.GetLastWriteTimeUtc).Should().Equal(times);
        }

        [Test]
        public void AChangeHereReachesTheCentralFile()
        {
            Joined(Raw);
            WriteLocal(RawAndPlain);

            var outcome = Sync();

            outcome.Type.Should().Be(ConfigSyncType.Synced);
            RenamesIn(CentralPath).Should().Equal("raw", "plain");
            Read(CentralPath).Properties().Select(setting => setting.Name).Should().Equal("FormatVersion", nameof(AppConfig.Variables), Renames, nameof(AppConfig.ImportConfigs));
            File.Exists(ConfigService.BackupPathOf(CentralPath)).Should().BeTrue("any change keeps the file before it");
            RenamesIn(LastSyncedPath).Should().Equal("raw", "plain");
            Sync().Type.Should().Be(ConfigSyncType.UpToDate);
        }

        [Test]
        public void AChangeThereReachesThisComputer()
        {
            Joined(Raw);
            File.WriteAllText(CentralPath, Central(RawAndPlain));

            var outcome = Sync();

            outcome.Type.Should().Be(ConfigSyncType.Synced);
            RenamesIn(LocalPath).Should().Equal("raw", "plain");
            ((string?)Read(LocalPath)["AllowedHosts"]).Should().Be("notebook;localhost");
            File.Exists(ConfigService.BackupPathOf(LocalPath)).Should().BeTrue("any change keeps the file before it");
            RenamesIn(LastSyncedPath).Should().Equal("raw", "plain");
            Sync().Type.Should().Be(ConfigSyncType.UpToDate);
        }

        // Each file keeps its own order (the user's call), so a change of it here isn't synced, and a new configuration from
        // there comes at the end
        [Test]
        public void ThisComputersOrderStaysHere()
        {
            Joined(RawAndPlain);
            WriteLocal(PlainAndRaw);

            Sync().Type.Should().Be(ConfigSyncType.UpToDate);
            File.WriteAllText(CentralPath, Central("""{ "raw": { "FilenamePattern": "RAW/{name}" }, "plain": { "FilenamePattern": "{name}" }, "big": { "FilenamePattern": "{name}_big" } }"""));
            var outcome = Sync();

            outcome.Type.Should().Be(ConfigSyncType.Synced);
            RenamesIn(LocalPath).Should().Equal("plain", "raw", "big");
            RenamesIn(CentralPath).Should().Equal("raw", "plain", "big");
        }

        // e.g. another program's sync, which reads it before it takes the locks
        [Test]
        public void ASyncWaitsForAReaderOfTheLastSyncedFile()
        {
            Joined(Raw);
            WriteLocal(RawAndPlain);
            using var reading = new FileStream(LastSyncedPath, FileMode.Open, FileAccess.Read, FileShare.Read);

            var syncing = System.Threading.Tasks.Task.Run(Sync);

            syncing.Wait(TimeSpan.FromMilliseconds(500)).Should().BeFalse();
            reading.Dispose();
            syncing.Wait(TimeSpan.FromSeconds(5)).Should().BeTrue();
            syncing.Result.Type.Should().Be(ConfigSyncType.Synced);
            RenamesIn(LastSyncedPath).Should().Equal("raw", "plain");
        }

        [Test]
        public void AChangeOfThisComputersOwnSettingsStaysHere()
        {
            Joined(Raw);
            var central = File.ReadAllBytes(CentralPath);
            File.WriteAllText(LocalPath, Local(Raw, CentralPath).Replace("notebook;localhost", "laptop;localhost").Replace("\"F:\"", "\"G:\""));

            Sync().Type.Should().Be(ConfigSyncType.UpToDate);
            File.ReadAllBytes(CentralPath).Should().Equal(central);
        }

        [Test]
        public void TheLibrarysPlaceStaysHere()
        {
            WriteLocal(Raw);
            var local = Read(LocalPath);
            local["LibraryDatabaseFile"] = Path.Combine(folder, "library.db");
            local["LibraryBackupFolder"] = folder;
            File.WriteAllText(LocalPath, local.ToString());

            Sync().Type.Should().Be(ConfigSyncType.Created);
            File.ReadAllText(CentralPath).Should().NotContain("LibraryDatabaseFile").And.NotContain("LibraryBackupFolder");

            // Another computer's in the central file, e.g. written into it by hand
            var central = Read(CentralPath);
            central["LibraryDatabaseFile"] = Path.Combine(folder, "other.db");
            central["JpgFolder"] = "JPG";
            File.WriteAllText(CentralPath, central.ToString());

            Sync().Type.Should().Be(ConfigSyncType.Synced);
            ((string?)Read(LocalPath)["JpgFolder"]).Should().Be("JPG");
            ((string?)Read(LocalPath)["LibraryDatabaseFile"]).Should().Be(Path.Combine(folder, "library.db"));
        }

        [Test]
        public void AVariableAddedHereReachesTheCentralFile()
        {
            Joined(Raw);
            File.WriteAllText(LocalPath, Local(Raw, CentralPath).Replace("\"library\": \"F:\"", $"\"library\": \"F:\", \"phone\": {JsonConvert.ToString(folder)}, \"year\": \"2024\""));

            var outcome = Sync();

            outcome.Type.Should().Be(ConfigSyncType.Synced);
            VariablesIn(CentralPath).Should().Equal(["library", "phone", "year=2024"], "a folder's value isn't shared");
            VariablesIn(LastSyncedPath).Should().Equal("library", "phone", "year=2024");
        }

        // A file with one has format 2, as an older version would take it for a broken file
        [Test]
        public void AVariableWithoutAValueFromTheCentralFileIsTold()
        {
            WriteLocal(Raw);
            File.WriteAllText(CentralPath, Central(Raw).Replace("\"FormatVersion\": 2, \"Variables\": { \"library\": null }", "\"FormatVersion\": 1, \"Variables\": { \"library\": \"F:\" }"));
            Sync().Type.Should().Be(ConfigSyncType.Joined);
            ((int?)Read(LocalPath)["FormatVersion"]).Should().Be(1);
            File.WriteAllText(CentralPath, Central(Raw).Replace("\"library\": null", "\"library\": \"F:\", \"nas\": null"));

            var outcome = Sync();

            outcome.VariablesWithoutValue.Should().Equal("nas");
            VariablesIn(LocalPath).Should().Equal("library=F:", "nas");
            ((int?)Read(LocalPath)["FormatVersion"]).Should().Be(2);
        }

        // As its configurations: this computer's own variables it hasn't are kept in the copy
        [Test]
        public void JoiningTakesTheCentralFilesVariables()
        {
            File.WriteAllText(CentralPath, Central(Raw).Replace("\"library\": null", "\"library\": null, \"nas\": null, \"year\": \"2024\""));
            File.WriteAllText(LocalPath, Local(Raw, CentralPath).Replace("\"library\": \"F:\"", "\"library\": \"F:\", \"own\": \"x\""));
            var central = File.ReadAllBytes(CentralPath);

            var outcome = Sync();

            outcome.Type.Should().Be(ConfigSyncType.Joined);
            VariablesIn(LocalPath).Should().Equal("library=F:", "nas", "year=2024");
            outcome.VariablesWithoutValue.Should().Equal("nas");
            outcome.OwnCopyPath.Should().NotBeNull();
            VariablesIn(outcome.OwnCopyPath!).Should().Equal("library=F:", "own=x");
            File.ReadAllBytes(CentralPath).Should().Equal(central);
        }

        // E.g. one made before the variables were synced
        [Test]
        public void JoiningGivesTheCentralFileTheVariablesItsImportConfigurationsHave()
        {
            const string card = """{ "card": { "Name": "Card", "DestRoot": "<library>/card" } }""";
            File.WriteAllText(CentralPath, $$"""{ "FormatVersion": 1, "RenameConfigs": {{Raw}}, "ImportConfigs": {{card}} }""");
            File.WriteAllText(LocalPath, Local(Raw, CentralPath, card).Replace("\"F:\"", JsonConvert.ToString(folder)));

            var outcome = Sync();

            outcome.Type.Should().Be(ConfigSyncType.Joined);
            outcome.DeletesDropped.Should().BeEmpty();
            outcome.OwnCopyPath.Should().BeNull();
            VariablesIn(CentralPath).Should().Equal("library");
            Read(CentralPath).Properties().Select(setting => setting.Name).Should().Equal(["FormatVersion", nameof(AppConfig.Variables), Renames, nameof(AppConfig.ImportConfigs)], "the settings that use them come after");
            ((int?)Read(CentralPath)["FormatVersion"]).Should().Be(2);
            VariablesIn(LastSyncedPath).Should().Equal("library");
            VariablesIn(LocalPath).Should().Equal($"library={folder}");
        }

        [Test]
        public void ACentralFileThatsGoneIsMadeAgain()
        {
            Joined(Raw);
            File.Delete(CentralPath);

            Sync().Type.Should().Be(ConfigSyncType.Created);
            RenamesIn(CentralPath).Should().Equal("raw");
        }

        [Test]
        public void WhatTheMergeKeptTwiceIsTold()
        {
            Joined(Raw);
            WriteLocal("""{ "raw": { "FilenamePattern": "RAW/{name}_x" } }""");
            File.WriteAllText(CentralPath, Central("""{ "raw": { "FilenamePattern": "{name}_raw" } }"""));

            var outcome = Sync();

            outcome.KeptBoth.Should().Equal(new KeptBoth(Renames, "raw", "raw (NOTEBOOK)"));
            RenamesIn(LocalPath).Should().Equal("raw", "raw (NOTEBOOK)");
            RenamesIn(CentralPath).Should().Equal("raw", "raw (NOTEBOOK)");
        }

        [Test]
        public void ADeleteDroppedIsTold()
        {
            string Card(string destRoot) => $$"""{ "card": { "Name": "Card", "DestRoot": {{JsonConvert.ToString(destRoot)}}, "Actions": [ { "Type": "rename", "Config": "raw" } ] } }""";
            Joined(Raw, Card(folder));
            WriteLocal(Raw, Card(NasPath));
            File.WriteAllText(CentralPath, Central("{}"));

            var outcome = Sync();

            outcome.DeletesDropped.Should().ContainSingle().Which.Should().BeEquivalentTo(new DeleteDropped(Renames, "raw", ["card"]));
            RenamesIn(CentralPath).Should().Equal("raw");
        }

        // A network path that can't be reached can keep Windows waiting for tens of seconds
        [Test]
        public void ALookThatDoesntAnswerIsGivenUpAndNotMadeAgainForAWhile()
        {
            Joined(Raw);
            var before = File.ReadAllBytes(LocalPath);
            var watch = Stopwatch.StartNew();

            var outcome = ConfigSync.Run(LocalPath, Computer, TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(1), path => { Thread.Sleep(5000); return ConfigSync.LookAt(path); });

            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(3));
            outcome.Type.Should().Be(ConfigSyncType.Unreachable);
            File.Exists(UnreachablePath).Should().BeTrue();
            File.ReadAllBytes(LocalPath).Should().Equal(before);

            Sync().Type.Should().Be(ConfigSyncType.Unreachable);
            looks.Should().Be(0, "no look is made while the pause lasts");

            Thread.Sleep(1100);
            Sync().Type.Should().Be(ConfigSyncType.UpToDate);
            looks.Should().Be(1);
            File.Exists(UnreachablePath).Should().BeFalse();
        }

        [Test]
        public void ALookThatFailsCantReachIt()
        {
            WriteLocal(Raw);

            var outcome = ConfigSync.Run(LocalPath, Computer, TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(5), path => throw new IOException("The network path was not found."));

            outcome.Type.Should().Be(ConfigSyncType.Unreachable);
            outcome.Error.Should().Contain("The network path was not found.");
            File.Exists(UnreachablePath).Should().BeTrue();
        }

        // Away from home: the drive or the share isn't there
        [Test]
        public void AFolderThatIsntThereCantBeReached()
        {
            var away = Path.Combine(folder, "away");
            File.WriteAllText(LocalPath, Local(Raw, Path.Combine(away, "configurations.json")));
            var before = File.ReadAllBytes(LocalPath);

            var outcome = Sync();

            outcome.Type.Should().Be(ConfigSyncType.Unreachable);
            outcome.Error.Should().Contain(away);
            Directory.Exists(away).Should().BeFalse();
            File.ReadAllBytes(LocalPath).Should().Equal(before);
            File.Exists(UnreachablePath).Should().BeTrue();
        }

        [Test]
        public void ANoteOnAnotherCentralFileDoesntKeepTheLookAway()
        {
            File.WriteAllText(LocalPath, Local(Raw, Path.Combine(folder, "away", "configurations.json")));
            Sync().Type.Should().Be(ConfigSyncType.Unreachable);
            WriteLocal(Raw);

            Sync().Type.Should().Be(ConfigSyncType.Created);
            File.Exists(UnreachablePath).Should().BeFalse();
        }

        // A note no sync could write, e.g. edited by hand
        [Test]
        public void ANoteThatCantBeReadDoesntKeepTheLookAway()
        {
            Joined(Raw);
            foreach (var note in new[] { "{ broken", """{ "CentralConfigurationsFile": "", "LookAgain": "soon" }""".Replace("\"\"", JsonConvert.ToString(CentralPath)) })
            {
                File.WriteAllText(UnreachablePath, note);
                looks = 0;

                Sync().Type.Should().Be(ConfigSyncType.UpToDate);

                looks.Should().Be(1);
                File.Exists(UnreachablePath).Should().BeFalse();
            }
        }

        // Runs and pages tell it rather than stopping on it
        [Test]
        public void ALocalFileThatIsntThereFails()
        {
            var outcome = Sync();

            outcome.Type.Should().Be(ConfigSyncType.Failed);
            outcome.Error.Should().Contain(LocalPath);
            looks.Should().Be(0);
        }

        [Test]
        public void ASettingThatCantBeTheCentralFileIsRefused()
        {
            File.WriteAllText(LocalPath, Local(Raw, Path.Combine("nas", "configurations.json")));
            var relative = Sync();
            File.WriteAllText(LocalPath, Local(Raw, LocalPath));
            var itself = Sync();

            relative.Type.Should().Be(ConfigSyncType.Failed);
            relative.Error.Should().Contain("full path");
            itself.Type.Should().Be(ConfigSyncType.Failed);
            looks.Should().Be(0);
        }

        // E.g. written by hand
        [Test]
        public void SpacesAroundTheSettingArentPartOfIt()
        {
            File.WriteAllText(LocalPath, Local(Raw, " " + CentralPath + " "));

            var outcome = Sync();

            outcome.Type.Should().Be(ConfigSyncType.Created);
            outcome.CentralPath.Should().Be(CentralPath);
            RenamesIn(CentralPath).Should().Equal("raw");
        }

        [Test]
        public void AFolderCantBeTheCentralFile()
        {
            File.WriteAllText(LocalPath, Local(Raw, NasPath + Path.DirectorySeparatorChar));
            var writtenAsOne = Sync();
            File.WriteAllText(LocalPath, Local(Raw, NasPath));
            var there = Sync();

            writtenAsOne.Type.Should().Be(ConfigSyncType.Failed);
            writtenAsOne.Error.Should().Be($"{NasPath} is a folder, but it has to be the central configurations file itself, e.g. {CentralPath}.");
            there.Type.Should().Be(ConfigSyncType.Failed);
            there.Error.Should().Be(writtenAsOne.Error);
            looks.Should().Be(1, "only a folder written as one is told without a look");
            Directory.GetFileSystemEntries(NasPath).Should().BeEmpty();
            File.Exists(UnreachablePath).Should().BeFalse();
        }

        // Brought back, a previous version that loads would take configurations from the NAS; one that can't be loaded can't, e.g.
        // the file with the error that bringing back kept
        [Test]
        public void AJoiningKeepsAPreviousVersionThatCantBeLoaded()
        {
            File.WriteAllText(CentralPath, Central(Plain));
            WriteLocal(Raw);
            var backupPath = ConfigService.BackupPathOf(LocalPath);
            File.WriteAllText(backupPath, "{ broken");

            Sync().Type.Should().Be(ConfigSyncType.Joined);

            File.ReadAllText(backupPath).Should().Be("{ broken");
        }

        private CentralPlace PlaceOf(string? setting) => ConfigSync.PlaceOf(setting, LocalPath, TimeSpan.FromSeconds(10), path => { looks++; return ConfigSync.LookAt(path); });

        // For the General tab while it's typed
        [Test]
        public void ThePlaceOfACentralFileIsTold()
        {
            PlaceOf(null).Should().Be(new CentralPlace(CentralPlaceType.NotSet, null));
            PlaceOf(" ").Should().Be(new CentralPlace(CentralPlaceType.NotSet, null));
            var relative = Path.Combine("nas", "configurations.json");
            PlaceOf(relative).Should().Be(new CentralPlace(CentralPlaceType.Error, $"The central configurations file \"{relative}\" isn't a full path: write it with its drive or share."));
            PlaceOf(LocalPath).Should().Be(new CentralPlace(CentralPlaceType.Error, $"The central configurations file can't be this computer's own configurations file, {LocalPath}."));
            var folderError = new CentralPlace(CentralPlaceType.Error, $"{NasPath} is a folder, but it has to be the central configurations file itself, e.g. {CentralPath}.");
            PlaceOf(NasPath + Path.DirectorySeparatorChar).Should().Be(folderError);
            looks.Should().Be(0);

            PlaceOf(NasPath).Should().Be(folderError);
            PlaceOf(" " + CentralPath + " ").Should().Be(new CentralPlace(CentralPlaceType.Missing, null));
            File.WriteAllText(CentralPath, Central(Plain));
            PlaceOf(CentralPath).Should().Be(new CentralPlace(CentralPlaceType.Existing, null));
            var away = Path.Combine(folder, "away");
            var unreachable = PlaceOf(Path.Combine(away, "configurations.json"));
            unreachable.Type.Should().Be(CentralPlaceType.Unreachable);
            unreachable.Text.Should().Be($"the folder {away} isn't there");
            looks.Should().Be(4);

            // Only looked at: nothing written, no note that would keep the sync's looks away
            Directory.GetFiles(folder).Should().BeEmpty();
            Directory.GetFiles(NasPath).Should().Equal(CentralPath);
        }

        [Test]
        public void ALookAtAPlaceThatDoesntAnswerIsGivenUp()
        {
            var watch = Stopwatch.StartNew();

            var place = ConfigSync.PlaceOf(CentralPath, LocalPath, TimeSpan.FromMilliseconds(200), path => { Thread.Sleep(5000); return ConfigSync.LookAt(path); });

            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(3));
            place.Type.Should().Be(CentralPlaceType.Unreachable);
            place.Text.Should().StartWith("it didn't answer within");
            File.Exists(UnreachablePath).Should().BeFalse();
        }

        [Test]
        public void ACentralFileOfANewerVersionIsLeftAlone()
        {
            File.WriteAllText(CentralPath, $$"""{ "FormatVersion": {{AppConfig.CurrentFormatVersion + 1}}, "RenameConfigs": {} }""");
            WriteLocal(Raw);
            var local = File.ReadAllBytes(LocalPath);
            var joining = Sync();
            joining.Type.Should().Be(ConfigSyncType.Failed);
            joining.Error.Should().Contain("newer version");
            File.ReadAllBytes(LocalPath).Should().Equal(local);
            Directory.GetFiles(folder).Should().Equal(LocalPath);

            File.Delete(CentralPath);
            Joined(Raw);
            File.WriteAllText(CentralPath, $$"""{ "FormatVersion": {{AppConfig.CurrentFormatVersion + 1}}, "RenameConfigs": {} }""");
            WriteLocal(RawAndPlain);
            var before = new[] { LocalPath, CentralPath, LastSyncedPath }.Select(File.ReadAllBytes).ToList();

            var syncing = Sync();

            syncing.Type.Should().Be(ConfigSyncType.Failed);
            syncing.Error.Should().Contain("newer version");
            new[] { LocalPath, CentralPath, LastSyncedPath }.Select(File.ReadAllBytes).Should().BeEquivalentTo(before, options => options.WithStrictOrdering());
        }

        // A newer version's configurations may mean something else to the other computers' versions
        [Test]
        public void ALocalFileOfANewerVersionIsntSynced()
        {
            var newer = Local(Raw, CentralPath).Replace("\"FormatVersion\": 1", $"\"FormatVersion\": {AppConfig.CurrentFormatVersion + 1}");
            File.WriteAllText(LocalPath, newer);
            var creating = Sync();
            creating.Type.Should().Be(ConfigSyncType.Failed);
            creating.Error.Should().Contain(LocalPath).And.Contain("newer version");
            Directory.GetFiles(NasPath).Should().BeEmpty();

            File.WriteAllText(CentralPath, Central(Plain));
            var joining = Sync();
            joining.Type.Should().Be(ConfigSyncType.Failed);
            joining.Error.Should().Contain(LocalPath).And.Contain("newer version");
            File.ReadAllText(LocalPath).Should().Be(newer);
            Directory.GetFiles(folder).Should().Equal(LocalPath);

            File.Delete(CentralPath);
            Joined(Raw);
            File.WriteAllText(LocalPath, newer.Replace(Raw, RawAndPlain));
            var before = new[] { LocalPath, CentralPath, LastSyncedPath }.Select(File.ReadAllBytes).ToList();
            var syncing = Sync();
            syncing.Type.Should().Be(ConfigSyncType.Failed);
            syncing.Error.Should().Contain(LocalPath).And.Contain("newer version");
            new[] { LocalPath, CentralPath, LastSyncedPath }.Select(File.ReadAllBytes).Should().BeEquivalentTo(before, options => options.WithStrictOrdering());
        }

        [Test]
        public void ALocalFileWithAnErrorMakesNoCentralFile()
        {
            WriteLocal(Raw, """{ "card": { "Name": "Card", "DestRoot": "<nowhere>/photos" } }""");
            var outcome = Sync();
            outcome.Type.Should().Be(ConfigSyncType.Failed);
            outcome.Error.Should().Contain("nowhere");
            Directory.GetFiles(NasPath).Should().BeEmpty();
            Directory.GetFiles(folder).Should().Equal(LocalPath);

            File.WriteAllText(LocalPath, Local(Raw, CentralPath).Replace("\"FormatVersion\": 1", "\"FormatVersion\": \"first\""));
            outcome = Sync();
            outcome.Type.Should().Be(ConfigSyncType.Failed);
            outcome.Error.Should().Contain(LocalPath).And.Contain("first");
            Directory.GetFiles(NasPath).Should().BeEmpty();
        }

        [Test]
        public void ABrokenCentralFileIsLeftAlone()
        {
            WriteLocal(Raw);
            var before = File.ReadAllBytes(LocalPath);
            foreach (var broken in new[] { "{ broken", """{ "FormatVersion": 1, "RenameConfigs": [ "not a configuration" ] }""" })
            {
                File.WriteAllText(CentralPath, broken);

                var outcome = Sync();

                outcome.Type.Should().Be(ConfigSyncType.Failed);
                outcome.Error.Should().StartWith($"The central configurations file {CentralPath} has an error");
                File.ReadAllBytes(LocalPath).Should().Equal(before);
                File.ReadAllText(CentralPath).Should().Be(broken);
                Directory.GetFiles(folder).Should().Equal(LocalPath);
            }
        }

        // With this computer's values, else the central file's, which this computer gets with the variable
        [Test]
        public void TheCentralFileIsCheckedWithTheValuesThisComputerFillsIn()
        {
            File.WriteAllText(CentralPath, Central(Raw, """{ "card": { "Name": "Card", "DestRoot": "<library>/photos" }, "phone": { "Name": "Phone", "DestRoot": "<nas>/phone" } }""").Replace("\"library\": null", "\"library\": null, \"nas\": null"));
            File.WriteAllText(LocalPath, Local(Raw, CentralPath).Replace("\"F:\"", JsonConvert.ToString(folder)));

            var outcome = Sync();

            outcome.Type.Should().Be(ConfigSyncType.Joined);
            ((string?)Read(LocalPath)[nameof(AppConfig.ImportConfigs)]!["card"]!["DestRoot"]).Should().Be("<library>/photos");
            VariablesIn(LocalPath).Should().Equal($"library={folder}", "nas");
        }

        // E.g. an import configuration with a variable this computer hasn't
        [Test]
        public void AMergedFileWithAnErrorIsntWritten()
        {
            Joined(Raw);
            File.WriteAllText(CentralPath, Central(Raw, """{ "card": { "Name": "Card", "DestRoot": "<nowhere>/photos" } }"""));
            var before = new[] { LocalPath, LastSyncedPath }.Select(File.ReadAllBytes).ToList();

            var outcome = Sync();

            outcome.Type.Should().Be(ConfigSyncType.Failed);
            outcome.Error.Should().Contain("nowhere");
            new[] { LocalPath, LastSyncedPath }.Select(File.ReadAllBytes).Should().BeEquivalentTo(before, options => options.WithStrictOrdering());
        }

        // This computer's file with the folder settings given, each as written
        private string LocalWithFolders(string folders) => Local(Raw, CentralPath).Replace("\"FormatVersion\": 1,", $"\"FormatVersion\": 1, {folders},");

        private static string? FolderSettingIn(string path, string setting) => (string?)Read(path)[setting];

        // The settings needn't change for the quick look, which compares the configurations and the variables with the last sync
        [Test]
        public void AFolderSettingChangedHereReachesTheCentralFile()
        {
            Joined(Raw);
            File.WriteAllText(LocalPath, LocalWithFolders("\"RawFolder\": \"\""));

            var outcome = Sync();

            outcome.Type.Should().Be(ConfigSyncType.Synced);
            FolderSettingIn(CentralPath, nameof(AppConfig.RawFolder)).Should().BeEmpty();
            ((int?)Read(CentralPath)["FormatVersion"]).Should().Be(3, "an older program's Cleanup would go on with the RAWs in RAW");
            Sync().Type.Should().Be(ConfigSyncType.UpToDate);
        }

        [Test]
        public void AFolderSettingChangedThereReachesThisComputer()
        {
            Joined(Raw);
            File.WriteAllText(CentralPath, Central(Raw).Replace("\"FormatVersion\": 2,", "\"FormatVersion\": 2, \"JpgFolder\": \"JPG\","));

            Sync().Type.Should().Be(ConfigSyncType.Synced);

            FolderSettingIn(LocalPath, nameof(AppConfig.JpgFolder)).Should().Be("JPG");
            ((int?)Read(LocalPath)["FormatVersion"]).Should().Be(3, "the central file came from a program that didn't raise it");
            Sync().Type.Should().Be(ConfigSyncType.UpToDate);
        }

        // A default needn't be written, as a file without the setting has it
        [Test]
        public void AMissingCentralFileGetsTheFolderSettingsThatArentTheirDefaults()
        {
            File.WriteAllText(LocalPath, LocalWithFolders("\"JpgFolder\": \"\", \"RawFolder\": \"\""));

            Sync().Type.Should().Be(ConfigSyncType.Created);

            Read(CentralPath).Properties().Select(setting => setting.Name).Should().Equal("FormatVersion", nameof(AppConfig.Variables), Renames, nameof(AppConfig.ImportConfigs), nameof(AppConfig.RawFolder));
            FolderSettingIn(CentralPath, nameof(AppConfig.RawFolder)).Should().BeEmpty();
            ((int?)Read(CentralPath)["FormatVersion"]).Should().Be(3);
        }

        [Test]
        public void AFolderSettingReplacedHereIsTold()
        {
            Joined(Raw);
            File.WriteAllText(LocalPath, LocalWithFolders("\"RawFolder\": \"Raws\""));
            File.WriteAllText(CentralPath, Central(Raw).Replace("\"FormatVersion\": 2,", "\"FormatVersion\": 2, \"RawFolder\": \"\","));

            var outcome = Sync();

            outcome.SettingsReplaced.Should().Equal(new SettingReplaced(nameof(AppConfig.RawFolder), "", "Raws"));
            FolderSettingIn(LocalPath, nameof(AppConfig.RawFolder)).Should().BeEmpty();
            FolderSettingIn(CentralPath, nameof(AppConfig.RawFolder)).Should().BeEmpty();
        }

        [Test]
        public void JoiningTellsAFolderSettingReplacedHere()
        {
            File.WriteAllText(CentralPath, Central(Raw));
            File.WriteAllText(LocalPath, LocalWithFolders("\"RawFolder\": \"\""));

            var outcome = Sync();

            outcome.Type.Should().Be(ConfigSyncType.Joined);
            outcome.SettingsReplaced.Should().Equal(new SettingReplaced(nameof(AppConfig.RawFolder), "RAW", ""));
            FolderSettingIn(LocalPath, nameof(AppConfig.RawFolder)).Should().Be("RAW");
        }

        // This computer's file with Measure's settings given, as written
        private string LocalWithRate(string rate) => Local(Raw, CentralPath).Replace("\"FormatVersion\": 1,", $"\"FormatVersion\": 1, \"RateSettings\": {rate},");

        private string CentralWithRate(string rate) => Central(Raw).Replace("\"FormatVersion\": 2,", $"\"FormatVersion\": 2, \"RateSettings\": {rate},");

        private static JToken? RateSettingIn(string path, string group, string setting) => Read(path)[nameof(AppConfig.RateSettings)]?[group]?[setting];

        // The settings needn't change for the quick look, which compares the configurations, the variables and the folder settings
        // with the last sync; an older program reads the file without them, so its format stays
        [Test]
        public void ARateSettingChangedHereReachesTheCentralFile()
        {
            Joined(Raw);
            var format = (int?)Read(CentralPath)["FormatVersion"];
            File.WriteAllText(LocalPath, LocalWithRate("""{ "Poses": { "LikenessPercent": 85 } }"""));

            Sync().Type.Should().Be(ConfigSyncType.Synced);

            ((int?)RateSettingIn(CentralPath, "Poses", "LikenessPercent")).Should().Be(85);
            ((int?)Read(CentralPath)["FormatVersion"]).Should().Be(format);
            Sync().Type.Should().Be(ConfigSyncType.UpToDate);
        }

        [Test]
        public void ARateSettingChangedThereReachesThisComputer()
        {
            Joined(Raw);
            File.WriteAllText(CentralPath, CentralWithRate("""{ "Movements": { "BestPerMovement": 2 } }"""));

            Sync().Type.Should().Be(ConfigSyncType.Synced);

            ((int?)RateSettingIn(LocalPath, "Movements", "BestPerMovement")).Should().Be(2);
            Sync().Type.Should().Be(ConfigSyncType.UpToDate);
        }

        // A default needn't be written, as a file without the setting has it
        [Test]
        public void AMissingCentralFileGetsTheRateSettingsThatArentTheirDefaults()
        {
            File.WriteAllText(LocalPath, LocalWithRate("""{ "Poses": { "LikenessPercent": 90 }, "Movements": { "BestPerMovement": 2 }, "SharpnessLimits": { "Eye": { "SharpFrom": 300 } } }"""));

            Sync().Type.Should().Be(ConfigSyncType.Created);

            Read(CentralPath)[nameof(AppConfig.RateSettings)]!.ToString(Formatting.None).Should().Be("""{"Movements":{"BestPerMovement":2}}""");
        }

        // Turned on or off here alone, there's nothing to sync, and a new central file never gets it, nor its name at its default
        [Test]
        public void TheExcelListsOnOffIsntSynced()
        {
            File.WriteAllText(LocalPath, LocalWithRate("""{ "ExcelList": { "Write": true, "Name": "list.xlsx" } }"""));

            Sync().Type.Should().Be(ConfigSyncType.Created);

            Read(CentralPath)[nameof(AppConfig.RateSettings)]!.ToString(Formatting.None).Should().Be("""{"ExcelList":{"Name":"list.xlsx"}}""");
            File.WriteAllText(LocalPath, LocalWithRate("""{ "ExcelList": { "Write": false, "Name": "list.xlsx" } }"""));
            Sync().Type.Should().Be(ConfigSyncType.UpToDate);
            File.WriteAllText(LocalPath, LocalWithRate("""{ "ExcelList": { "Write": true } }"""));
            File.Delete(CentralPath);
            Sync().Type.Should().Be(ConfigSyncType.Created);
            Read(CentralPath)[nameof(AppConfig.RateSettings)].Should().BeNull();
        }

        // The name from there, the on/off kept here
        [Test]
        public void AnExcelListsNameChangedThereKeepsItsOnOffHere()
        {
            Joined(Raw);
            File.WriteAllText(LocalPath, LocalWithRate("""{ "ExcelList": { "Write": true } }"""));
            File.WriteAllText(CentralPath, CentralWithRate("""{ "ExcelList": { "Name": "list.xlsx" } }"""));

            Sync().Type.Should().Be(ConfigSyncType.Synced);

            Read(LocalPath)[nameof(AppConfig.RateSettings)]!.ToString(Formatting.None).Should().Be("""{"ExcelList":{"Write":true,"Name":"list.xlsx"}}""");
            Read(CentralPath)[nameof(AppConfig.RateSettings)]!.ToString(Formatting.None).Should().Be("""{"ExcelList":{"Name":"list.xlsx"}}""");
            Sync().Type.Should().Be(ConfigSyncType.UpToDate);
        }

        // The sidecars' settings shared as one, an empty rating too, which leaves its level alone, the on/off kept here
        [Test]
        public void TheXmpSidecarsRatingsChangedThereKeepTheirOnOffHere()
        {
            Joined(Raw);
            File.WriteAllText(LocalPath, LocalWithRate("""{ "XmpSidecars": { "Write": true } }"""));
            File.WriteAllText(CentralPath, CentralWithRate("""{ "XmpSidecars": { "Write": false, "Ratings": { "Soft": null }, "ReplaceRatings": true, "PoseKeywords": true } }"""));

            Sync().Type.Should().Be(ConfigSyncType.Synced);

            Read(LocalPath)[nameof(AppConfig.RateSettings)]!.ToString(Formatting.None).Should().Be("""{"XmpSidecars":{"Write":true,"Ratings":{"Trash":-1,"Soft":null,"Sharp":2,"Best":3},"ReplaceRatings":true,"PoseKeywords":true}}""");
            Sync().Type.Should().Be(ConfigSyncType.UpToDate);
            File.WriteAllText(LocalPath, LocalWithRate("""{ "XmpSidecars": { "Write": true } }"""));
            File.Delete(CentralPath);
            Sync().Type.Should().Be(ConfigSyncType.Created);
            Read(CentralPath)[nameof(AppConfig.RateSettings)].Should().BeNull();
        }

        // FastStone's marks shared as one, an empty mark too, the on/off and where the database is kept here, as FastStone is
        // installed on each computer
        [Test]
        public void FastStonesMarksChangedThereKeepTheirOnOffAndFolderHere()
        {
            Joined(Raw);
            File.WriteAllText(LocalPath, LocalWithRate("""{ "FastStoneMarks": { "Write": true, "DatabaseFolder": "D:\\FastStone" } }"""));
            File.WriteAllText(CentralPath, CentralWithRate("""{ "FastStoneMarks": { "Write": false, "DatabaseFolder": "E:\\Elsewhere", "Marks": { "Soft": null }, "Files": "Raws", "ReplaceMarks": true } }"""));

            Sync().Type.Should().Be(ConfigSyncType.Synced);

            Read(LocalPath)[nameof(AppConfig.RateSettings)]!.ToString(Formatting.None).Should().Be("""{"FastStoneMarks":{"Write":true,"DatabaseFolder":"D:\\FastStone","Files":"Raws","Marks":{"Trash":-1,"Soft":null,"Sharp":2,"Best":3},"ReplaceMarks":true}}""");
            Sync().Type.Should().Be(ConfigSyncType.UpToDate);
            File.WriteAllText(LocalPath, LocalWithRate("""{ "FastStoneMarks": { "Write": true, "DatabaseFolder": "D:\\FastStone" } }"""));
            File.Delete(CentralPath);
            Sync().Type.Should().Be(ConfigSyncType.Created);
            Read(CentralPath)[nameof(AppConfig.RateSettings)].Should().BeNull();
        }

        [Test]
        public void ARateSettingReplacedHereIsTold()
        {
            Joined(Raw);
            File.WriteAllText(LocalPath, LocalWithRate("""{ "Poses": { "LikenessPercent": 85 } }"""));
            File.WriteAllText(CentralPath, CentralWithRate("""{ "Poses": { "LikenessPercent": 80 } }"""));

            var outcome = Sync();

            outcome.SettingsReplaced.Should().Equal(new SettingReplaced("RateSettings.Poses.LikenessPercent", "80", "85"));
            ((int?)RateSettingIn(LocalPath, "Poses", "LikenessPercent")).Should().Be(80);
            ((int?)RateSettingIn(CentralPath, "Poses", "LikenessPercent")).Should().Be(80);
        }

        [Test]
        public void JoiningTellsARateSettingReplacedHere()
        {
            File.WriteAllText(CentralPath, Central(Raw));
            File.WriteAllText(LocalPath, LocalWithRate("""{ "Poses": { "LikenessPercent": 85 } }"""));

            var outcome = Sync();

            outcome.Type.Should().Be(ConfigSyncType.Joined);
            outcome.SettingsReplaced.Should().Equal(new SettingReplaced("RateSettings.Poses.LikenessPercent", "90", "85"));
            ((int?)RateSettingIn(LocalPath, "Poses", "LikenessPercent")).Should().Be(90);
        }

        // Its error named as any other setting's, and nothing written
        [Test]
        public void ARateSettingThatCantBeReadIsntSynced()
        {
            Joined(Raw);
            File.WriteAllText(LocalPath, LocalWithRate("""{ "Poses": { "LikenessPercent": "most" } }"""));
            var before = new[] { LocalPath, CentralPath, LastSyncedPath }.Select(File.ReadAllBytes).ToList();

            var outcome = Sync();

            outcome.Type.Should().Be(ConfigSyncType.Failed);
            outcome.Error.Should().StartWith($"With the central configurations, the configurations file {LocalPath} would have an error").And.Contain("most");
            new[] { LocalPath, CentralPath, LastSyncedPath }.Select(File.ReadAllBytes).Should().BeEquivalentTo(before, options => options.WithStrictOrdering());
        }

        private ConfigSyncOutcome Outcome(ConfigSyncType type, string? error = null) => new(type, CentralPath, [], [], null, error);

        // Nothing when there was nothing to tell, or when reading this computer's file tells it
        [Test]
        public void TheMessagesTellWhatASyncDid()
        {
            var own = ConfigSync.OwnCopyPathOf(LocalPath);
            var unreachable = $"The central configurations file {CentralPath} couldn't be reached: the folder {NasPath} isn't there.";
            var broken = $"The configurations file {CentralPath} has an error: it isn't JSON.";

            ConfigSync.MessagesOf(new ConfigSyncOutcome(ConfigSyncType.NotSet, null, [], [], null, null)).Should().BeEmpty();
            ConfigSync.MessagesOf(Outcome(ConfigSyncType.UpToDate)).Should().BeEmpty();
            ConfigSync.MessagesOf(Outcome(ConfigSyncType.Synced)).Should().BeEmpty();
            ConfigSync.MessagesOf(Outcome(ConfigSyncType.Created)).Should().Equal(new ConfigSyncMessage(MessageType.Info, $"Made the central configurations file {CentralPath} of this computer's configurations."));
            ConfigSync.MessagesOf(Outcome(ConfigSyncType.Joined)).Should().Equal(new ConfigSyncMessage(MessageType.Info, $"This computer now uses the configurations of the central configurations file {CentralPath}, the same as its own."));
            ConfigSync.MessagesOf(Outcome(ConfigSyncType.Joined) with { OwnCopyPath = own }).Should().Equal(
                new ConfigSyncMessage(MessageType.Info, $"This computer now uses the configurations of the central configurations file {CentralPath}. Its own are kept in {own}, from which \"Copy from a file…\" on the web's Settings page brings any back."));
            ConfigSync.MessagesOf(Outcome(ConfigSyncType.Unreachable, unreachable)).Should().Equal(new ConfigSyncMessage(MessageType.Warning, $"{unreachable} This computer's configurations are used."));
            ConfigSync.MessagesOf(Outcome(ConfigSyncType.Failed, broken)).Should().Equal(new ConfigSyncMessage(MessageType.Warning, $"{broken} So the configurations weren't synced, and this computer's are used."));
            ConfigSync.MessagesOf(new ConfigSyncOutcome(ConfigSyncType.Failed, null, [], [], null, $"Could not find file '{LocalPath}'.")).Should().BeEmpty();
        }

        [Test]
        public void TheMessagesTellWhatTheMergeKeptTwiceAndTheDeletesItDropped()
        {
            var synced = Outcome(ConfigSyncType.Synced) with
            {
                KeptBoth = [new KeptBoth(Renames, "raw", "raw (NOTEBOOK)")],
                DeletesDropped = [new DeleteDropped(Renames, "plain", ["card"]), new DeleteDropped(nameof(AppConfig.ConvertConfigs), "jpg", ["card", "phone"]), new DeleteDropped(nameof(AppConfig.Variables), "year", ["card"])],
                VariablesWithoutValue = ["library", "nas"]
            };

            ConfigSync.MessagesOf(synced).Should().Equal(
                new ConfigSyncMessage(MessageType.Warning, "The rename configuration \"raw\" was changed both on this computer and in the central configurations file: the central one is kept as \"raw\", this computer's as \"raw (NOTEBOOK)\"."),
                new ConfigSyncMessage(MessageType.Warning, "The rename configuration \"plain\" was deleted, but it's kept, as the import configuration \"card\" uses it."),
                new ConfigSyncMessage(MessageType.Warning, "The convert configuration \"jpg\" was deleted, but it's kept, as the import configurations \"card\" and \"phone\" use it."),
                new ConfigSyncMessage(MessageType.Warning, "The variable \"year\" was deleted, but it's kept, as the import configuration \"card\" uses it."),
                new ConfigSyncMessage(MessageType.Warning, "The variable \"library\" came from the central configurations file without a value: set this computer's value on the Settings page's Variables tab."),
                new ConfigSyncMessage(MessageType.Warning, "The variable \"nas\" came from the central configurations file without a value: set this computer's value on the Settings page's Variables tab."));
        }

        [Test]
        public void TheMessagesTellTheFolderSettingsReplacedHere()
        {
            var synced = Outcome(ConfigSyncType.Synced) with
            {
                SettingsReplaced = [new SettingReplaced(nameof(AppConfig.RawFolder), "", "Raws"), new SettingReplaced(nameof(AppConfig.JpgFolder), "JPG", "")]
            };

            ConfigSync.MessagesOf(synced).Should().Equal(
                new ConfigSyncMessage(MessageType.Warning, "The RAW folder is now empty, as in the central configurations file, in place of this computer's \"Raws\"."),
                new ConfigSyncMessage(MessageType.Warning, "The JPG folder is now \"JPG\", as in the central configurations file, in place of this computer's empty one."));
        }

        // A limit set in words, any other as the file has it, even one that looks like a limit set
        [Test]
        public void TheMessagesTellTheRateSettingsReplacedHere()
        {
            var synced = Outcome(ConfigSyncType.Synced) with
            {
                SettingsReplaced = [new SettingReplaced("RateSettings.Poses.LikenessPercent", "80", "85"),
                    new SettingReplaced("RateSettings.Poses.FrameShiftPercent", "10", """{"SharpFrom":330}"""),
                    new SettingReplaced("RateSettings.SharpnessLimits.Eye", """{"TrashBelow":null,"SharpFrom":330,"VerySharpFrom":380}""", """{"TrashBelow":250,"SharpFrom":340,"VerySharpFrom":380}"""),
                    new SettingReplaced("RateSettings.SharpnessLimits.AutofocusPointsInFocus", """{"TrashBelow":null,"SharpFrom":330,"VerySharpFrom":380}""", """{"SharpFrom":"high"}"""),
                    new SettingReplaced("RateSettings.Movements.ShortestSeconds", "2.0", "\"long\"")]
            };

            ConfigSync.MessagesOf(synced).Should().Equal(
                new ConfigSyncMessage(MessageType.Warning, "RateSettings.Poses.LikenessPercent is now 80, as in the central configurations file, in place of this computer's 85."),
                new ConfigSyncMessage(MessageType.Warning, "RateSettings.Poses.FrameShiftPercent is now 10, as in the central configurations file, in place of this computer's {\"SharpFrom\":330}."),
                new ConfigSyncMessage(MessageType.Warning, "RateSettings.SharpnessLimits.Eye is now never Trash, sharp from 330, very sharp from 380, as in the central configurations file, in place of this computer's Trash below 250, sharp from 340, very sharp from 380."),
                new ConfigSyncMessage(MessageType.Warning, "RateSettings.SharpnessLimits.AutofocusPointsInFocus is now never Trash, sharp from 330, very sharp from 380, as in the central configurations file, in place of this computer's {\"SharpFrom\":\"high\"}."),
                new ConfigSyncMessage(MessageType.Warning, "RateSettings.Movements.ShortestSeconds is now 2.0, as in the central configurations file, in place of this computer's \"long\"."));
        }

        // For a run's heading with -verbose: whether it used the central configurations
        [Test]
        public void TheStateTellsWhetherTheCentralConfigurationsWereUsed()
        {
            ConfigSync.StateOf(new ConfigSyncOutcome(ConfigSyncType.NotSet, null, [], [], null, null)).Should().BeNull();
            ConfigSync.StateOf(Outcome(ConfigSyncType.UpToDate)).Should().Be($"Central configurations: {CentralPath}, up to date");
            ConfigSync.StateOf(Outcome(ConfigSyncType.Synced)).Should().Be($"Central configurations: {CentralPath}, synced");
            ConfigSync.StateOf(Outcome(ConfigSyncType.Created)).Should().Be($"Central configurations: {CentralPath}, made now");
            ConfigSync.StateOf(Outcome(ConfigSyncType.Joined)).Should().Be($"Central configurations: {CentralPath}, joined now");
            ConfigSync.StateOf(Outcome(ConfigSyncType.Unreachable, "x")).Should().Be($"Central configurations: {CentralPath}, not reached");
            ConfigSync.StateOf(Outcome(ConfigSyncType.Failed, "x")).Should().Be($"Central configurations: {CentralPath}, not synced");
            ConfigSync.StateOf(new ConfigSyncOutcome(ConfigSyncType.Failed, null, [], [], null, "x")).Should().Be("Central configurations: not synced");
        }
    }
}
