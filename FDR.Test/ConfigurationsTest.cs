using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using AwesomeAssertions;
using FDR.Tools.Library;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FDR.Test
{
    [TestFixture]
    public class ConfigurationsTest : FdrExeTestBase
    {
        [Test]
        public void TheFirstRunStartsFromTheInitialFile()
        {
            var copy = Path.Combine(tempFolderPath, "fdr-first-run");
            CopyFdr(copy, null);
            var initial = """{ "FormatVersion": 1, "RenameConfigs": { "initial": { "FilenamePattern": "{name}_initial" } } }""";
            File.WriteAllText(Path.Combine(copy, "configurations.initial.json"), initial);
            File.WriteAllText(Path.Combine(workFolderPath, "a.cr3"), "a");

            var run = RunFdr(copy, "-rename", workFolderPath, "-config", "initial");

            run.ExitCode.Should().Be(0);
            Directory.GetFiles(workFolderPath).Select(file => Path.GetFileName(file)).Should().Equal("a_initial.cr3");
            File.ReadAllText(ConfigurationsFileOf(copy)).Should().Be(initial, "the configurations file is there now");
        }

        [Test]
        public void TheWebsFirstRunStartsFromTheInitialFileToo()
        {
            // The test copy has no web, so -web stops there
            var copy = Path.Combine(tempFolderPath, "fdr-first-web");
            CopyFdr(copy, null);
            var initial = """{ "FormatVersion": 1, "Kestrel": { "Endpoints": { "Http": { "Url": "http://localhost:5100" } } } }""";
            File.WriteAllText(Path.Combine(copy, "configurations.initial.json"), initial);

            var run = RunFdr(copy, "-web");

            run.ExitCode.Should().Be(2);
            run.Lines.Where(line => line != "").Last().Should().Be("The web (FDR.Web) isn't in " + copy + "!");
            File.ReadAllText(ConfigurationsFileOf(copy)).Should().Be(initial);
        }

        [Test]
        public void WebStopsWithExitCode2OnAConfigurationsFileThatIsntJson()
        {
            var copy = Path.Combine(tempFolderPath, "fdr-broken");
            CopyFdr(copy, """{ "FormatVersion": 1, "RenameConfigs": """);
            var file = ConfigurationsFileOf(copy);

            var run = RunFdr(copy, "-web");

            run.ExitCode.Should().Be(2);
            run.Lines.Should().Contain(line => line.Contains($"The configurations file {file} has an error: "));

            File.WriteAllText(file, """{ "FormatVersion": 1, "RenameConfigs": [ "not a configuration" ] }""");
            RunFdr(copy, "-web").Lines.Where(line => line != "").Last().Should().Be("The web (FDR.Web) isn't in " + copy + "!");
        }

        // Never used in its place: only the web's Settings page brings it back
        [Test]
        public void AConfigurationsFileWithAnErrorPointsToItsPreviousVersion()
        {
            var copy = Path.Combine(tempFolderPath, "fdr-previous");
            CopyFdr(copy, """{ "FormatVersion": 1, "RenameConfigs": """);
            var file = ConfigurationsFileOf(copy);
            File.WriteAllText(file + ".bak", """{ "FormatVersion": 1, "RenameConfigs": { "x": { "FilenamePattern": "{name}_x" } } }""");
            File.SetLastWriteTime(file + ".bak", new System.DateTime(2026, 1, 2, 3, 4, 0, System.DateTimeKind.Local));
            File.WriteAllText(Path.Combine(workFolderPath, "a.cr3"), "a");

            var run = RunFdr(copy, "-rename", workFolderPath, "-config", "x");

            run.ExitCode.Should().Be(2);
            run.Lines.Should().Contain(line => line.Contains($"The configurations file {file} has an error: ") && line.EndsWith(" The web's Settings page can bring back the previous version, from 2026-01-02 03:04."));
            Directory.GetFiles(workFolderPath).Select(path => Path.GetFileName(path)).Should().Equal("a.cr3");
        }

        [Test]
        public void AConfigFileThatDoesntExistStopsWithExitCode2()
        {
            var configFile = Path.Combine(tempFolderPath, "typo.json");
            File.WriteAllText(Path.Combine(workFolderPath, "a.cr3"), "a");

            var run = Run("-rename", workFolderPath, "-config", "x", "-configfile", configFile);

            run.ExitCode.Should().Be(2);
            run.Lines.Should().Contain($"Error: The configurations file {configFile} doesn't exist!");
            File.Exists(configFile).Should().BeFalse();
            Directory.GetFiles(workFolderPath).Select(file => Path.GetFileName(file)).Should().Equal("a.cr3");
        }

        [Test]
        public void WebStopsWithExitCode2OnAConfigFileThatDoesntExist()
        {
            var configFile = Path.Combine(tempFolderPath, "typo.json");

            var run = Run("-web", "-configfile", configFile);

            run.ExitCode.Should().Be(2);
            run.Lines.Should().Contain($"The configurations file {configFile} doesn't exist!");
            run.Lines.Should().NotContain(line => line.Contains(" has no effect with "));
            File.Exists(configFile).Should().BeFalse();
        }

        [Test]
        public void WithVerboseACommandShowsTheProgramAndItsConfigurationsFileAsTheHelpDoes()
        {
            // The test copy has no web, so -web stops without starting one
            var configFile = Path.Combine(tempFolderPath, "other.json");
            File.WriteAllText(configFile, "{}");
            var program = "Program: " + Path.Combine(fdrFolderPath, "FDR.exe");

            string[] hashHeader = [program, "Configurations: " + ConfigurationsFileOf(fdrFolderPath), .. AwakeLines, ""];
            Run("-hash", workFolderPath, "-verbose").Lines.Skip(1).Take(hashHeader.Length).Should().Equal(hashHeader);
            Run("-web", "-verbose").Lines.Skip(1).Take(3).Should().Equal(program, "Configurations: " + ConfigurationsFileOf(fdrFolderPath), "");
            string[] renameHeader = [program, "Configurations: " + configFile, .. AwakeLines, ""];
            Run("-rename", workFolderPath, "-config", "x", "-configfile", configFile, "-verbose").Lines.Skip(1).Take(renameHeader.Length).Should().Equal(renameHeader);
            Run("-web", "-configfile", configFile, "-verbose").Lines.Skip(1).Take(3).Should().Equal(program, "Configurations: " + configFile, "");
            Run("-hash", workFolderPath).Lines.Should().NotContain(line => line.StartsWith("Program: ") || line.StartsWith("Configurations: "));
            Run("-help", "-verbose").Lines.Where(line => line.StartsWith("Program: ")).Should().ContainSingle();
        }

        private string CopyWithACentralFile(string name, string centralPath)
        {
            var copy = Path.Combine(tempFolderPath, name);
            CopyFdr(copy, $$"""{ "FormatVersion": 1, "{{ConfigSync.CentralFileSetting}}": {{JsonConvert.ToString(centralPath)}}, "RateSettings": {{TestRateSettings}}, "RenameConfigs": { "x": { "FilenamePattern": "{name}_x" } } }""");
            return copy;
        }

        // Only the runs that use the configurations, so the others never wait for the NAS
        [Test]
        public void ARunThatUsesTheConfigurationsSyncsThemFirst()
        {
            var central = Path.Combine(tempFolderPath, "nas-sync", "configurations.json");
            Directory.CreateDirectory(Path.GetDirectoryName(central)!);
            var copy = CopyWithACentralFile("fdr-sync", central);
            File.WriteAllText(Path.Combine(workFolderPath, "a.cr3"), "a");

            var empty = Path.Combine(tempFolderPath, "empty");
            Directory.CreateDirectory(empty);
            RunFdr(copy, "-hash", empty).ExitCode.Should().Be(0);
            File.Exists(central).Should().BeFalse();
            RunFdr(copy, "-web");
            File.Exists(central).Should().BeFalse("the web syncs on its pages, and the copy has no web, so it stops at once");

            var making = RunFdr(copy, "-rename", workFolderPath, "-config", "x");
            making.ExitCode.Should().Be(0);
            making.Lines.Should().Contain($"Made the central configurations file {central} of this computer's configurations.");

            // Another computer's new configuration
            var file = JObject.Parse(File.ReadAllText(central));
            file["RenameConfigs"]!["y"] = new JObject() { ["FilenamePattern"] = "{name}_y" };
            File.WriteAllText(central, file.ToString());

            var taking = RunFdr(copy, "-rename", workFolderPath, "-config", "y", "-verbose");
            taking.ExitCode.Should().Be(0);
            string[] header = ["Program: " + Path.Combine(copy, "FDR.exe"), "Configurations: " + ConfigurationsFileOf(copy), $"Central configurations: {central}, synced", .. AwakeLines, ""];
            taking.Lines.Skip(1).Take(header.Length).Should().Equal(header);
            Directory.GetFiles(workFolderPath).Select(path => Path.GetFileName(path)).Should().Equal("a_x_y.cr3");

            RunFdr(copy, "-rename", workFolderPath, "-config", "x", "-verbose").Lines.Should().Contain($"Central configurations: {central}, up to date");
        }

        // As the JPG and RAW folders, which decide what Cleanup deletes and what Rate rates, are shared through the central file
        [TestCase("-folderinfo")]
        [TestCase("-cleanup")]
        [TestCase("-rate")]
        public void TheCommandsThatTakeTheFoldersSyncFirst(string command)
        {
            var central = Path.Combine(tempFolderPath, "nas" + command, "configurations.json");
            Directory.CreateDirectory(Path.GetDirectoryName(central)!);
            File.WriteAllText(central, """{ "FormatVersion": 3, "RawFolder": "", "RenameConfigs": { "x": { "FilenamePattern": "{name}_x" } } }""");
            var copy = CopyWithACentralFile("fdr" + command, central);
            var culled = Path.Combine(workFolderPath, "culled.cr3");
            File.WriteAllText(culled, "c");
            File.WriteAllText(Path.Combine(workFolderPath, "kept.cr3"), "k");
            File.WriteAllText(Path.Combine(workFolderPath, "kept.jpg"), "k");

            var run = RunFdr(copy, command, workFolderPath);

            run.ExitCode.Should().Be(0);
            run.Lines.Should().Contain("The RAW folder is now empty, as in the central configurations file, in place of this computer's \"RAW\".");
            if (command == "-folderinfo")
                run.Lines.Should().Contain("    RAW files whose JPG is gone: 1 (Cleanup would delete them)");
            else if (command == "-cleanup")
                File.Exists(culled).Should().BeFalse();
            else
            {
                // With the RAWs in RAW, the folder would have JPGs only, with no RAWs to warn of
                run.Lines.Should().Contain("Photos to rate: 1, in 1 folder");
                run.Lines.Should().Contain($"RAWs without their JPG, not rated until they're converted: 1 in {workFolderPath}");
                // The model's folder is this computer's own, which the sync keeps
                run.Lines.Should().Contain(line => line.StartsWith($"AI model: not installed in {TestModelFolderPath}, ", StringComparison.Ordinal));
            }
        }

        // The run goes on with this computer's configurations
        [Test]
        public void ACentralFileThatCantBeReachedOrSyncedIsWarnedAbout()
        {
            var central = Path.Combine(tempFolderPath, "nas-away", "configurations.json");
            var copy = CopyWithACentralFile("fdr-away", central);
            File.WriteAllText(Path.Combine(workFolderPath, "a.cr3"), "a");

            var away = RunFdr(copy, "-rename", workFolderPath, "-config", "x");
            away.ExitCode.Should().Be(0);
            away.Lines.Should().Contain($"The central configurations file {central} couldn't be reached: the folder {Path.GetDirectoryName(central)} isn't there. This computer's configurations are used.");

            Directory.CreateDirectory(Path.GetDirectoryName(central)!);
            File.WriteAllText(central, "{ broken");
            File.Delete(ConfigSync.UnreachablePathOf(ConfigurationsFileOf(copy)));
            var broken = RunFdr(copy, "-rename", workFolderPath, "-config", "x");
            broken.ExitCode.Should().Be(0);
            broken.Lines.Should().Contain(line => line.StartsWith($"The central configurations file {central} has an error: ") && line.EndsWith(" So the configurations weren't synced, and this computer's are used."));

            Directory.GetFiles(workFolderPath).Select(path => Path.GetFileName(path)).Should().Equal("a_x_x.cr3");
        }

        [Test]
        public void AConfigFileTheCommandIgnoresIsntShownAsItsConfigurations()
        {
            var help = Run("-help", "-configfile", Path.Combine(tempFolderPath, "other.json"));

            help.ExitCode.Should().Be(0);
            help.Lines.Should().Contain("-configfile has no effect with -help, it's ignored.");
            help.Lines.Should().Contain("Configurations: " + ConfigurationsFileOf(fdrFolderPath));
        }

        [Test]
        public void TheProgramComesWithTheConfigurationsAsItsInitialFile()
        {
            // Only names are compared, so a failure shows no configuration
            var initial = Path.Combine(BuildFolderPath, "configurations.initial.json");
            File.Exists(initial).Should().BeTrue();
            System.Action load = () => AppConfig.Load(initial);
            load.Should().NotThrow();
            var initialFile = JObject.Parse(File.ReadAllText(initial));
            ((int?)initialFile["FormatVersion"]).Should().Be(1, "the lowest format that has what it holds, so older versions read it too");
            // The web at ASP.NET Core's default address until one is set on the Settings page
            initialFile.Properties().Select(property => property.Name).Should().NotContain(new[] { "Kestrel", "AllowedHosts" });

            var settings = JObject.Parse(File.ReadAllText(Path.Combine(BuildFolderPath, "appsettings.json")));
            settings.Properties().Select(property => property.Name).Should().NotContain(new[] { "RenameConfigs", "ResizeConfigs", "ConvertConfigs", "ImportConfigs", "PublishConfigs", "Kestrel" });
            ((string?)settings["ConfigurationsFile"]).Should().Be("");
            ((string?)settings["LibraryFile"]).Should().Be("");
            ((string?)settings["AllowedHosts"]).Should().Be("localhost");
        }
    }
}
