using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using AwesomeAssertions;
using FDR.Tools.Library;

namespace FDR.Test
{
    // What FDR.exe does with its command line before any work: the help, the parsing, the settings file and the early errors
    [TestFixture]
    public class CommandLineTest : FdrExeTestBase
    {
        [Test]
        public void WithoutArgumentsItShowsTheHelp()
        {
            var help = Run();

            help.ExitCode.Should().Be(0);
            help.Lines.Should().ContainInOrder("Usage:", "  FDR.exe <command> [options]", "Commands (exactly one):", "Options:", "Exit codes:");
            foreach (var command in Enum.GetValues<Operation>())
                help.Lines.Should().Contain(line => line.StartsWith("  " + string.Join(", ", CommandLine.NamesOf(command)) + " "), command.ToString());
            foreach (var option in Enum.GetValues<CommandLineOption>())
                help.Lines.Should().Contain(line => line.StartsWith("  " + string.Join(", ", CommandLine.NamesOf(option)) + " "), option.ToString());
            help.Lines.SkipWhile(line => line != "Exit codes:").Skip(1).Where(line => line.Length > 0 && !line.StartsWith("     ")).Select(line => line.Trim().Split(' ')[0])
                .Should().Equal(new[] { "0", "1", "2", "3" }, "the codes scripts get, as the tests of the runs check them");
            help.Lines.Where(line => !line.StartsWith("Program: ") && !line.StartsWith("Configurations: ")).Should().OnlyContain(line => line.Length <= 80, "written to a file, the help is wrapped to 80 characters");
            help.ErrorOutput.Should().BeEmpty();

            Run("-help").Lines.Should().Equal(help.Lines, "-help shows the same");
        }

        [Test]
        public void TheHelpNamesTheProgram()
        {
            // So it's known which of several copies runs, and which configurations file it reads, to edit it by hand; also in a
            // command's help
            foreach (var help in new[] { Run("-help"), Run("-help", "rename") })
            {
                help.Lines.Skip(1).Take(3).Should().Equal("Program: " + Path.Combine(fdrFolderPath, "FDR.exe"), "Configurations: " + ConfigurationsFileOf(fdrFolderPath), "");
                help.Lines[4].Should().StartWith("Usage:", "right after the title, then the usage");
            }
        }

        [Test]
        public void StartedByDotnetTheHelpNamesTheProgramsDll()
        {
            // Not dotnet itself, which started it; and the usage, its hint and a command's usage say how it was started, as
            // on Linux without a build of its own
            var help = RunFdrWithDotnet(fdrFolderPath, "-help");

            help.ExitCode.Should().Be(0);
            help.Lines.Should().Contain("Program: " + Path.Combine(fdrFolderPath, "FDR.dll"));
            help.Lines.Should().Contain("  dotnet FDR.dll <command> [options]");
            RunFdrWithDotnet(fdrFolderPath, "-help", "rename").Lines.Should().Contain("Usage: dotnet FDR.dll " + CommandLine.UsageOf(Operation.Rename));
            RunFdrWithDotnet(fdrFolderPath, "-forse").Lines.Should().Contain("See help for details: dotnet FDR.dll -help");
        }

        [Test]
        public void TheHelpNamesTheProgramAsItWasStarted()
        {
            // By the name of the file started, as the single-file build on Linux is started as FDR, not as dotnet FDR.dll; on
            // Windows a copy under another name stands for it
            var copy = Path.Combine(fdrFolderPath, "photos.exe");
            File.Copy(Path.Combine(fdrFolderPath, "FDR.exe"), copy);

            var help = RunProgram(copy, "-help");

            help.ExitCode.Should().Be(0);
            help.Lines.Should().ContainInOrder("Program: " + copy, "Usage:", "  photos.exe <command> [options]");
            RunProgram(copy, "-help", "rename").Lines.Should().Contain("Usage: photos.exe " + CommandLine.UsageOf(Operation.Rename));
            RunProgram(copy, "-forse").Lines.Should().Contain("See help for details: photos.exe -help");
        }

        [Test]
        public void HelpOfACommand()
        {
            var help = Run("-help", "rename");

            help.ExitCode.Should().Be(0);
            help.Lines.Should().Contain("Usage: FDR.exe " + CommandLine.UsageOf(Operation.Rename), "the whole command line comes first");
            // Then its options with their texts, as the main help lists them, and only its
            help.Lines.SkipWhile(line => line != "Options:").Skip(1).TakeWhile(line => line.Length > 0).Where(line => !line.StartsWith("     ")).Select(line => line.Trim().Split(' ')[0])
                .Should().Equal("-config", "-configfile", "-verbose");
            help.Lines.Should().Contain(line => line.Contains(nameof(RenameConfig.FilenamePattern)));
        }

        [TestCase("web")]
        [TestCase("ui")]
        [TestCase("help")]
        public void EveryCommandHasItsHelp(string command)
        {
            // Even the ones without a text of their own get their usage and their line of the list
            var help = Run("-help", command);

            help.ExitCode.Should().Be(0);
            help.Lines.Should().Contain(line => line.StartsWith("Usage: FDR.exe -"));
        }

        [TestCase("hash")]
        [TestCase("verify")]
        [TestCase("cleanup")]
        [TestCase("folderinfo")]
        public void HelpOfTheCommandsThatMarkInvalidFiles(string command)
        {
            // Hash and Verify mark invalid files in their names, Cleanup keeps a marked RAW, and FolderInfo counts the marked files: each help names the marker
            var help = Run("-help", command);

            help.ExitCode.Should().Be(0);
            help.Lines.Should().Contain(line => line.Contains(Verify.InvalidMarker));
        }

        [Test]
        public void AnOptionTheCommandDoesntUseIsIgnoredWithAWarning()
        {
            // -force changes nothing for -hash: the run goes on and ends as it would, with a warning after the title and the
            // program and its configurations file -verbose shows; -verbose is used by every command, so it gets none
            var run = Run("-hash", workFolderPath, "-force", "-verbose");

            run.ExitCode.Should().Be(0);
            run.Lines.SkipWhile(line => !line.StartsWith("FDR Tools ")).Skip(1).Take(4).Should().Equal("Program: " + Path.Combine(fdrFolderPath, "FDR.exe"), "Configurations: " + ConfigurationsFileOf(fdrFolderPath), "-force has no effect with -hash, it's ignored.", "");
            run.Lines.Should().ContainSingle(line => line.Contains(" has no effect with "));
        }

        [Test]
        public void HelpOfAnUnknownCommand()
        {
            var help = Run("-help", "nothing");

            help.ExitCode.Should().Be(1);
            help.Lines.Should().Contain("Invalid command: nothing");
        }

        // A command line that can't be run stops before anything is done, with the reason, a hint to the help and exit code 1.
        // <work> stands for the work folder, which has a photo, so a hash would leave a trace.
        [TestCase(new[] { "-hash", "<work>", "-forse" }, "Unknown parameter: -forse!")]
        [TestCase(new[] { "-hash", "<work>", "stray" }, "Unknown parameter: stray!")]
        [TestCase(new[] { "-hash", "<work>", "-file", "x" }, "Unknown parameter: -file!")]
        [TestCase(new[] { "-hash" }, "Missing <folder> after -hash!")]
        [TestCase(new[] { "-hash", "-verbose" }, "Missing <folder> after -hash!")]
        [TestCase(new[] { "-diff", "<work>", "-reference" }, "Missing <folder> after -reference!")]
        [TestCase(new[] { "-diff", "<work>" }, "-diff needs -reference <folder>!")]
        [TestCase(new[] { "-rename", "<work>" }, "-rename needs -config <config>!")]
        [TestCase(new[] { "-resize", "<work>", "-force" }, "-resize needs -config <config>!")]
        [TestCase(new[] { "-convert", "<work>" }, "-convert needs -config <config>!")]
        [TestCase(new[] { "-hash", "<work>", "-configfile" }, "Missing <file> after -configfile!")]
        [TestCase(new[] { "-hash", "<work>", "-verify", "<work>" }, "Only one command can be given: -hash and -verify!")]
        [TestCase(new[] { "-ui", "-help" }, "Only one command can be given: -ui and -help!")]
        public void AWrongCommandLineStopsWithAHint(string[] arguments, string error)
        {
            File.WriteAllText(Path.Combine(workFolderPath, "photo.cr3"), "photo");

            var run = Run(arguments.Select(argument => argument == "<work>" ? workFolderPath : argument).ToArray());

            run.ExitCode.Should().Be(1);
            run.Lines.Should().ContainInOrder(error, "See help for details: FDR.exe -help");
            run.Lines.Should().Contain(line => line.StartsWith("FDR Tools ") && line.EndsWith(" - ERROR"));
            Directory.GetFiles(workFolderPath).Should().ContainSingle("nothing ran, so there's no hash file");
        }

        [Test]
        public void OptionsWithoutACommandGetTheUsage()
        {
            var run = Run("-verbose", "-force");

            run.ExitCode.Should().Be(1);
            run.Lines.Should().ContainInOrder("Missing command!", "Usage:", "Commands (exactly one):", "Options:");
        }

        [Test]
        public void CommandsAndOptionsInAnyLetterCase()
        {
            File.WriteAllText(Path.Combine(workFolderPath, "clip.mov"), "clip");

            Run("-HASH", workFolderPath, "-Verbose").ExitCode.Should().Be(0);

            File.Exists(Path.Combine(workFolderPath, ".clip.mov.md5")).Should().BeTrue();
        }

        [Test]
        public void AMissingSettingsFileStopsEverything()
        {
            // Even the help: the reason goes to the standard output, which the web shows too, and the exit code is 2
            var withoutSettings = Path.Combine(tempFolderPath, "fdr-without-settings");
            CopyFdrBuild(withoutSettings);

            var run = RunFdr(withoutSettings, "-help");

            run.ExitCode.Should().Be(2);
            run.Lines.Should().Contain(line => line.StartsWith("Error: the settings file doesn't exist: ") && line.EndsWith("appsettings.json"));
            run.ErrorOutput.Should().BeEmpty();
        }

        [Test]
        public void WithoutTheWebInItsFolderWebStopsWithExitCode2()
        {
            // FDR.exe's build alone, without the web's, with a web address in its settings; the web is looked for in the program's
            // folder, not in the work folder it's started in, and nothing is started
            var withoutWeb = Path.Combine(tempFolderPath, "fdr-without-web");
            CopyFdr(withoutWeb, null, """ "Kestrel": { "Endpoints": { "Https": { "Url": "https://localhost:5001" } } } """);

            var run = RunFdr(withoutWeb, "-web");

            run.ExitCode.Should().Be(2);
            run.Lines.Where(line => line != "").Last().Should().Be("The web (FDR.Web) isn't in " + withoutWeb + "!", "it stops there, without trying to start anything");
        }

        [Test]
        public void ABrokenSettingsFileStopsEverything()
        {
            var brokenSettings = Path.Combine(tempFolderPath, "fdr-with-broken-settings");
            CopyFdrBuild(brokenSettings);
            File.WriteAllText(Path.Combine(brokenSettings, "appsettings.json"), """{ "ConfigurationsFile": "x" """);

            var run = RunFdr(brokenSettings, "-help");

            run.ExitCode.Should().Be(2);
            run.Lines.Should().Contain(line => line.StartsWith("Error: the settings file ") && line.Contains(" isn't valid JSON: "));
            run.ErrorOutput.Should().BeEmpty();
        }

        [Test]
        public void AConfigFileTakesTheSettingsFile()
        {
            // -configfile names the file to take the configurations from, here with a rename that the setting's configurations
            // don't have, and without their own
            var configFile = Path.Combine(tempFolderPath, "other.json");
            File.WriteAllText(configFile, """{ "RenameConfigs": { "y": { "FilenamePattern": "{name}_y" } } }""");
            File.WriteAllText(Path.Combine(workFolderPath, "a.cr3"), "a");

            Run("-rename", workFolderPath, "-config", "y", "-configfile", configFile).ExitCode.Should().Be(0);
            Directory.GetFiles(workFolderPath).Select(file => Path.GetFileName(file)).Should().Equal("a_y.cr3");

            var withoutX = Run("-rename", workFolderPath, "-config", "x", "-configfile", configFile);
            withoutX.ExitCode.Should().Be(2);
            withoutX.Lines.Should().Contain("Given rename configuration does not exist!");
        }

        // Errors found before the work starts: the reason and exit code 2. <work> stands for the work folder, which has a photo,
        // <nowhere> for a folder that doesn't exist.
        [TestCase(new[] { "-hash", "<nowhere>" }, "Folder doesn't exist!")]
        [TestCase(new[] { "-diff", "<work>", "-reference", "<nowhere>" }, "Folder doesn't exist!")]
        [TestCase(new[] { "-rename", "<work>", "-config", "nope" }, "Given rename configuration does not exist!")]
        [TestCase(new[] { "-resize", "<work>", "-config", "nope" }, "Given resize configuration does not exist!")]
        [TestCase(new[] { "-convert", "<work>", "-config", "nope" }, "Given convert configuration does not exist!")]
        [TestCase(new[] { "-import", "<work>", "-auto" }, "Error: The given import folder is not a DCIM folder!")]
        [TestCase(new[] { "-import", "<work>", "-config", "nope" }, "Given import configuration does not exist!")]
        [TestCase(new[] { "-web" }, "Missing URL configuration!")]
        public void AnErrorBeforeTheWorkEndsWithExitCode2(string[] arguments, string error)
        {
            File.WriteAllText(Path.Combine(workFolderPath, "photo.cr3"), "photo");
            var nowhere = Path.Combine(tempFolderPath, "nowhere");

            var run = Run(arguments.Select(argument => argument == "<work>" ? workFolderPath : argument == "<nowhere>" ? nowhere : argument).ToArray());

            run.ExitCode.Should().Be(2);
            run.Lines.Should().Contain(error);
            Directory.GetFiles(workFolderPath).Select(file => Path.GetFileName(file)).Should().Equal("photo.cr3");
        }
    }
}
