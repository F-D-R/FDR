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

        private static string Central(string renames, string imports = "{}") => $$"""{ "FormatVersion": 1, "RenameConfigs": {{renames}}, "ImportConfigs": {{imports}} }""";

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
            Read(CentralPath).Properties().Select(setting => setting.Name).Should().Equal("FormatVersion", Renames, nameof(AppConfig.ImportConfigs));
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
            Read(CentralPath).Properties().Select(setting => setting.Name).Should().Equal("FormatVersion", Renames, nameof(AppConfig.ImportConfigs));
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
            File.WriteAllText(LocalPath, Local(Raw, CentralPath).Replace("notebook;localhost", "laptop;localhost"));

            Sync().Type.Should().Be(ConfigSyncType.UpToDate);
            File.ReadAllBytes(CentralPath).Should().Equal(central);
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
            File.WriteAllText(CentralPath, """{ "FormatVersion": 2, "RenameConfigs": {} }""");
            WriteLocal(Raw);
            var local = File.ReadAllBytes(LocalPath);
            var joining = Sync();
            joining.Type.Should().Be(ConfigSyncType.Failed);
            joining.Error.Should().Contain("newer version");
            File.ReadAllBytes(LocalPath).Should().Equal(local);
            Directory.GetFiles(folder).Should().Equal(LocalPath);

            File.Delete(CentralPath);
            Joined(Raw);
            File.WriteAllText(CentralPath, """{ "FormatVersion": 2, "RenameConfigs": {} }""");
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
            var newer = Local(Raw, CentralPath).Replace("\"FormatVersion\": 1", "\"FormatVersion\": 2");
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

        // Until the variables are synced, the central file has none, and this computer's values fill in its import configurations
        [Test]
        public void TheCentralFileIsCheckedWithThisComputersVariables()
        {
            File.WriteAllText(CentralPath, Central(Raw, """{ "card": { "Name": "Card", "DestRoot": "<library>/photos" } }"""));
            File.WriteAllText(LocalPath, Local(Raw, CentralPath).Replace("\"F:\"", JsonConvert.ToString(folder)));

            var outcome = Sync();

            outcome.Type.Should().Be(ConfigSyncType.Joined);
            ((string?)Read(LocalPath)[nameof(AppConfig.ImportConfigs)]!["card"]!["DestRoot"]).Should().Be("<library>/photos");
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
                DeletesDropped = [new DeleteDropped(Renames, "plain", ["card"]), new DeleteDropped(nameof(AppConfig.ConvertConfigs), "jpg", ["card", "phone"])]
            };

            ConfigSync.MessagesOf(synced).Should().Equal(
                new ConfigSyncMessage(MessageType.Warning, "The rename configuration \"raw\" was changed both on this computer and in the central configurations file: the central one is kept as \"raw\", this computer's as \"raw (NOTEBOOK)\"."),
                new ConfigSyncMessage(MessageType.Warning, "The rename configuration \"plain\" was deleted, but it's kept, as the import configuration \"card\" uses it."),
                new ConfigSyncMessage(MessageType.Warning, "The convert configuration \"jpg\" was deleted, but it's kept, as the import configurations \"card\" and \"phone\" use it."));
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
