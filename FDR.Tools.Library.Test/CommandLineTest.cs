using System;
using System.Linq;
using NUnit.Framework;
using AwesomeAssertions;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class CommandLineTest
    {
        [Test]
        public void NamesAreADashAndTheLowercasedMember()
        {
            CommandLine.NameOf(Operation.Hash).Should().Be("-hash");
            CommandLine.NameOf(Operation.FolderInfo).Should().Be("-folderinfo");
            CommandLine.NameOf(CommandLineOption.NoActions).Should().Be("-noactions");
            CommandLine.NamesOf(Operation.Web).Should().Equal("-web", "-ui");
        }

        [TestCase("-hash", Operation.Hash)]
        [TestCase("-HASH", Operation.Hash)]
        [TestCase("-folderinfo", Operation.FolderInfo)]
        [TestCase("-web", Operation.Web)]
        [TestCase("-ui", Operation.Web)]
        public void FindsACommandByItsNameOrAlias(string argument, Operation expected)
        {
            CommandLine.TryFind(argument, out Operation command).Should().BeTrue();
            command.Should().Be(expected);
        }

        [TestCase("-forse")]
        [TestCase("-file")]         // it was read and never used, so it's gone
        [TestCase("hash")]          // the dash is part of the name
        [TestCase("-1")]            // a number isn't a member's name
        [TestCase("-verbose")]      // an option, not a command
        public void DoesntFindWhatIsntACommand(string argument)
        {
            CommandLine.TryFind(argument, out Operation _).Should().BeFalse();
        }

        [Test]
        public void FindsTheOptionsApart()
        {
            CommandLine.TryFind("-configfile", out CommandLineOption option).Should().BeTrue();
            option.Should().Be(CommandLineOption.ConfigFile);
            CommandLine.TryFind("-hash", out CommandLineOption _).Should().BeFalse("it's a command, not an option");
        }

        [Test]
        public void EveryCommandAndOptionHasAHelpText()
        {
            // The help lists every member, so each needs its text
            Enum.GetValues<Operation>().Should().OnlyContain(command => CommandLine.DescriptionOf(command).Length > 0);
            Enum.GetValues<CommandLineOption>().Should().OnlyContain(option => CommandLine.DescriptionOf(option).Length > 0);
            Enum.GetValues<ExitCode>().Should().OnlyContain(code => CommandLine.DescriptionOf(code).Length > 0);
        }

        [Test]
        public void TheExitCodesAreListedByTheirNumbers()
        {
            // In the order of the values, the phase each ends in, with the texts of the members
            var exitCodes = CommandLine.GetExitCodeHelpList();
            exitCodes.Keys.Should().Equal("0", "1", "2", "3");
            exitCodes["3"].Should().Be(CommandLine.DescriptionOf(ExitCode.FinishedWithErrors));
        }

        [Test]
        public void TheHelpListsShowTheNamesWithTheirValues()
        {
            var commands = CommandLine.GetHelpList<Operation>();
            commands.Should().HaveCount(Enum.GetValues<Operation>().Length);
            commands.Keys.Should().Contain("-help [<command>]", "-import [<folder>]", "-hash <folder>", "-web, -ui");
            commands["-hash <folder>"].Should().Be(CommandLine.DescriptionOf(Operation.Hash));

            var options = CommandLine.GetHelpList<CommandLineOption>();
            options.Should().HaveCount(Enum.GetValues<CommandLineOption>().Length);
            options.Keys.Should().Contain("-config <config>", "-configfile <file>", "-verbose");
        }

        [Test]
        public void AnOptionIsUsedByTheCommandsThatNameItOrIsShared()
        {
            // A command names its own options, mandatory and optional: those are its, and only its
            CommandLine.MandatoryOptionsOf(Operation.Rename).Should().Equal(CommandLineOption.Config);
            CommandLine.OptionalOptionsOf(Operation.Resize).Should().Equal(CommandLineOption.Force);
            CommandLine.MandatoryOptionsOf(Operation.Hash).Should().BeEmpty();
            UsersOf(CommandLineOption.Config).Should().Equal(Operation.Import, Operation.Rename, Operation.Resize, Operation.Convert);
            UsersOf(CommandLineOption.Reference).Should().Equal(Operation.Diff);
            UsersOf(CommandLineOption.Force).Should().Equal(Operation.Import, Operation.Resize);
            CommandLine.OptionalOptionsOf(Operation.Cleanup).Should().Equal(CommandLineOption.Simulate);
            UsersOf(CommandLineOption.Simulate).Should().Equal(Operation.Cleanup);
            // A shared option (no command names it) is valid for the commands it names, or for every one
            UsersOf(CommandLineOption.ConfigFile).Should().Equal(Operation.Import, Operation.Rename, Operation.Resize, Operation.Convert, Operation.Web);
            UsersOf(CommandLineOption.Verbose).Should().Equal(Enum.GetValues<Operation>());

            static Operation[] UsersOf(CommandLineOption option) => Enum.GetValues<Operation>().Where(command => CommandLine.IsUsedBy(option, command)).ToArray();
        }

        [Test]
        public void AnOptionIsEitherSomeCommandsOwnOrShared()
        {
            // An option a command names as its own has no list of commands of its own (that would say two things), and no command
            // names one both mandatory and optional
            var owned = Enum.GetValues<Operation>().SelectMany(command => CommandLine.MandatoryOptionsOf(command).Concat(CommandLine.OptionalOptionsOf(command))).ToHashSet();
            owned.Should().OnlyContain(option => option.GetAttribute<ValidForCommandsAttribute>() == null);
            Enum.GetValues<Operation>().Should().OnlyContain(command => !CommandLine.MandatoryOptionsOf(command).Intersect(CommandLine.OptionalOptionsOf(command)).Any());
        }

        [Test]
        public void ACommandsOptionsAreListedWithTheirTexts()
        {
            // The options it takes in the usage line's order (mandatory, optional, shared), with the main help's keys and texts
            var options = CommandLine.GetOptionHelpList(Operation.Resize);
            options.Keys.Should().Equal("-config <config>", "-force", "-configfile <file>", "-verbose");
            options["-force"].Should().Be(CommandLine.DescriptionOf(CommandLineOption.Force));
            CommandLine.GetOptionHelpList(Operation.Hash).Keys.Should().Equal("-verbose");
        }

        [Test]
        public void ACommandsUsageHasEveryOptionItTakes()
        {
            // Its value, its mandatory options, then in brackets its optional ones, then the shared ones
            CommandLine.UsageOf(Operation.Rename).Should().Be("-rename <folder> -config <config> [-configfile <file>] [-verbose]");
            CommandLine.UsageOf(Operation.Import).Should().Be("-import [<folder>] [-config <config>] [-auto] [-noactions] [-force] [-configfile <file>] [-verbose]");
            CommandLine.UsageOf(Operation.Resize).Should().Be("-resize <folder> -config <config> [-force] [-configfile <file>] [-verbose]");
            CommandLine.UsageOf(Operation.Convert).Should().Be("-convert <folder> -config <config> [-configfile <file>] [-verbose]");
            CommandLine.UsageOf(Operation.Diff).Should().Be("-diff <folder> -reference <folder> [-verbose]");
            CommandLine.UsageOf(Operation.Web).Should().Be("-web [-configfile <file>] [-verbose]");
        }

        [Test]
        public void TheHelpsListShowsACommandWithItsValueOnly()
        {
            // The options a command takes, the required ones too, are in its own help, so the list stays short
            CommandLine.GetHelpList<Operation>().Keys.Should().Contain("-diff <folder>", "-rename <folder>", "-hash <folder>").And.NotContain(key => key.Contains(" -config") || key.Contains(" -reference"));
        }

        [Test]
        public void AValueInBracketsCanBeLeftOut()
        {
            CommandLine.IsOptional(CommandLine.ValueOf(Operation.Import)!).Should().BeTrue();
            CommandLine.IsOptional(CommandLine.ValueOf(Operation.Hash)!).Should().BeFalse();
            CommandLine.ValueOf(Operation.Web).Should().BeNull("-web takes no value");
        }
    }
}
