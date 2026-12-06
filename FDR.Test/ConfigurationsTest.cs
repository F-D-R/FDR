using System.IO;
using System.Linq;
using NUnit.Framework;
using AwesomeAssertions;
using FDR.Tools.Library;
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

            Run("-hash", workFolderPath, "-verbose").Lines.Skip(1).Take(3).Should().Equal(program, "Configurations: " + ConfigurationsFileOf(fdrFolderPath), "");
            Run("-web", "-verbose").Lines.Skip(1).Take(3).Should().Equal(program, "Configurations: " + ConfigurationsFileOf(fdrFolderPath), "");
            Run("-rename", workFolderPath, "-config", "x", "-configfile", configFile, "-verbose").Lines.Skip(1).Take(3).Should().Equal(program, "Configurations: " + configFile, "");
            Run("-web", "-configfile", configFile, "-verbose").Lines.Skip(1).Take(3).Should().Equal(program, "Configurations: " + configFile, "");
            Run("-hash", workFolderPath).Lines.Should().NotContain(line => line.StartsWith("Program: ") || line.StartsWith("Configurations: "));
            Run("-help", "-verbose").Lines.Where(line => line.StartsWith("Program: ")).Should().ContainSingle();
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
            ((int?)initialFile["FormatVersion"]).Should().Be(AppConfig.CurrentFormatVersion);
            // The web at ASP.NET Core's default address until one is set on the Settings page
            initialFile.Properties().Select(property => property.Name).Should().NotContain(new[] { "Kestrel", "AllowedHosts" });

            var settings = JObject.Parse(File.ReadAllText(Path.Combine(BuildFolderPath, "appsettings.json")));
            settings.Properties().Select(property => property.Name).Should().NotContain(new[] { "RenameConfigs", "ResizeConfigs", "ConvertConfigs", "ImportConfigs", "PublishConfigs", "Kestrel" });
            ((string?)settings["ConfigurationsFile"]).Should().Be("");
            ((string?)settings["AllowedHosts"]).Should().Be("localhost");
        }
    }
}
