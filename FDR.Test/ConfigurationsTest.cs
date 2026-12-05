using System.IO;
using System.Linq;
using NUnit.Framework;
using AwesomeAssertions;
using FDR.Tools.Library;
using Newtonsoft.Json.Linq;

namespace FDR.Test
{
    // Where FDR.exe takes its configurations from: the configurations.json in the place its appsettings.json names, started from
    // the initial file that comes with the program, or a -configfile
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
            // The web's address is in the configurations file, so -web reads it, starting it from the initial file as any
            // command; the test copy has no web, so -web stops there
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
            // Its address can't be read, and the web couldn't read its settings either; a mistake in a configuration doesn't
            // matter to it, as the web shows that on its pages
            var copy = Path.Combine(tempFolderPath, "fdr-broken");
            CopyFdr(copy, """{ "FormatVersion": 1, "RenameConfigs": """);
            var file = ConfigurationsFileOf(copy);

            var run = RunFdr(copy, "-web");

            run.ExitCode.Should().Be(2);
            run.Lines.Should().Contain(line => line.Contains($"The configurations file {file} has an error: "));

            File.WriteAllText(file, """{ "FormatVersion": 1, "RenameConfigs": [ "not a configuration" ] }""");
            RunFdr(copy, "-web").Lines.Where(line => line != "").Last().Should().Be("The web (FDR.Web) isn't in " + copy + "!");
        }

        [Test]
        public void AConfigFileThatDoesntExistStopsWithExitCode2()
        {
            // Not a file to copy the initial file to: a mistyped name stops the run, naming the file, and creates nothing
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
            // -web takes -configfile, to hand it to the web; one that doesn't exist stops it before the web starts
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
            // Which copy runs and which configurations it reads, right after the title: the setting's file, or the -configfile.
            // The test copy has no web, so -web stops without starting one.
            var configFile = Path.Combine(tempFolderPath, "other.json");
            File.WriteAllText(configFile, "{}");
            var program = "Program: " + Path.Combine(fdrFolderPath, "FDR.exe");

            Run("-hash", workFolderPath, "-verbose").Lines.Skip(1).Take(3).Should().Equal(program, "Configurations: " + ConfigurationsFileOf(fdrFolderPath), "");
            Run("-web", "-verbose").Lines.Skip(1).Take(3).Should().Equal(program, "Configurations: " + ConfigurationsFileOf(fdrFolderPath), "");
            Run("-rename", workFolderPath, "-config", "x", "-configfile", configFile, "-verbose").Lines.Skip(1).Take(3).Should().Equal(program, "Configurations: " + configFile, "");
            Run("-web", "-configfile", configFile, "-verbose").Lines.Skip(1).Take(3).Should().Equal(program, "Configurations: " + configFile, "");
            // Without it, only the help shows them, and the help only once
            Run("-hash", workFolderPath).Lines.Should().NotContain(line => line.StartsWith("Program: ") || line.StartsWith("Configurations: "));
            Run("-help", "-verbose").Lines.Where(line => line.StartsWith("Program: ")).Should().ContainSingle();
        }

        [Test]
        public void AConfigFileTheCommandIgnoresIsntShownAsItsConfigurations()
        {
            // The help ignores -configfile, with a warning, so it names the setting's file it would read
            var help = Run("-help", "-configfile", Path.Combine(tempFolderPath, "other.json"));

            help.ExitCode.Should().Be(0);
            help.Lines.Should().Contain("-configfile has no effect with -help, it's ignored.");
            help.Lines.Should().Contain("Configurations: " + ConfigurationsFileOf(fdrFolderPath));
        }

        [Test]
        public void TheProgramComesWithTheConfigurationsAsItsInitialFile()
        {
            // The initial file is in the current format and valid; appsettings.json keeps only the install's own settings, with
            // the configurations file empty, which means configurations.json in the system's place. The web's address (Kestrel) is
            // the user's, so it's in the initial file, where the user finds it in their configurations file; the web answers only
            // to localhost unless the user's file says otherwise. Only names are compared, so a failure shows no configuration.
            var initial = Path.Combine(BuildFolderPath, "configurations.initial.json");
            File.Exists(initial).Should().BeTrue();
            System.Action load = () => AppConfig.Load(initial);
            load.Should().NotThrow();
            var initialFile = JObject.Parse(File.ReadAllText(initial));
            ((int?)initialFile["FormatVersion"]).Should().Be(AppConfig.CurrentFormatVersion);
            initialFile.Properties().Select(property => property.Name).Should().Contain("Kestrel");

            var settings = JObject.Parse(File.ReadAllText(Path.Combine(BuildFolderPath, "appsettings.json")));
            settings.Properties().Select(property => property.Name).Should().NotContain(new[] { "RenameConfigs", "ResizeConfigs", "ConvertConfigs", "ImportConfigs", "PublishConfigs", "Kestrel" });
            ((string?)settings["ConfigurationsFile"]).Should().Be("");
            ((string?)settings["AllowedHosts"]).Should().Be("localhost");
        }
    }
}
