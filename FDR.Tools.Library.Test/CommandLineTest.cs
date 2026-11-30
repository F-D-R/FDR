using System;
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
        [TestCase("-rehash", Operation.Rehash)]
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
            // In the order of the values, -1 last, with the texts of the members
            var exitCodes = CommandLine.GetExitCodeHelpList();
            exitCodes.Keys.Should().Equal("0", "1", "2", "-1");
            exitCodes["2"].Should().Be(CommandLine.DescriptionOf(ExitCode.FinishedWithErrors));
        }

        [Test]
        public void TheHelpListsShowTheNamesWithTheirValues()
        {
            var commands = CommandLine.GetHelpList<Operation>();
            commands.Should().HaveCount(Enum.GetValues<Operation>().Length);
            commands.Keys.Should().Contain("-help [<command>]", "-import [<folder>]", "-hash <folder>", "-web, -ui");
            commands["-hash <folder>"].Should().Be("Create hash of files in a folder");

            var options = CommandLine.GetHelpList<CommandLineOption>();
            options.Should().HaveCount(Enum.GetValues<CommandLineOption>().Length);
            options.Keys.Should().Contain("-config <config>", "-configfile <file>", "-verbose");
        }

        [Test]
        public void AValueInBracketsCanBeLeftOut()
        {
            CommandLine.IsOptional(CommandLine.ValueOf(Operation.Import)).Should().BeTrue();
            CommandLine.IsOptional(CommandLine.ValueOf(Operation.Hash)).Should().BeFalse();
            CommandLine.ValueOf(Operation.Web).Should().BeNull("-web takes no value");
        }
    }
}
