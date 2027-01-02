using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Linq;

namespace FDR.Tools.Library
{
    // The settings that go with a command on the command line. The order is the help's order. Which command takes which (see
    // CommandLine.IsUsedBy): a command names its own, the mandatory ones (rather its second value, written as an option to keep
    // the command line simple, e.g. -rename's -config) and the optional ones (MandatoryOptions and OptionalOptions on the
    // Operation). An option no command names is shared: valid for the commands it names (ValidForCommands), or for every one
    // (-verbose). A command ignores the others, with a warning.
    public enum CommandLineOption
    {
        [CommandLineValue("<folder>")]
        [Display(Description = "Reference folder for the diff command")]
        Reference,

        [CommandLineValue("<file>")]
        [ValidForCommands(Operation.Import, Operation.Convert, Operation.Rename, Operation.Resize, Operation.Measure, Operation.Cleanup, Operation.FolderInfo, Operation.Library, Operation.Web)]
        [Display(Description = "Path of the configurations file to use instead of configurations.json")]
        ConfigFile,

        [CommandLineValue("<config>")]
        [Display(Description = "Named configuration of the command from the configurations file (optional for the import, which otherwise asks, or with -auto takes the card's)")]
        [DescriptionForCommands("Named configuration of the command from the configurations file", Operation.Rename, Operation.Resize, Operation.Convert)]
        Config,

        [Display(Description = "Import one card without questions: the card found, if it's the only one, with the configuration whose rules fit it")]
        Auto,

        [Display(Description = "Import the files without running the configuration's actions")]
        NoActions,

        [Display(Description = "Import also into the days that already have a folder, overwrite the resized files that already exist, or measure again the photos measured with an older AI model")]
        [DescriptionForCommands("Import also into the days that already have a folder; the files already imported are skipped", Operation.Import)]
        [DescriptionForCommands("Overwrite the resized files that already exist", Operation.Resize)]
        [DescriptionForCommands("Measure again the photos measured with an older AI model than the installed one; the others would get the same measurements, so they're left alone", Operation.Measure)]
        Force,

        [Display(Description = "Show what the command would do, and change nothing")]
        [DescriptionForCommands("Show what would be deleted, and delete nothing", Operation.Cleanup)]
        [DescriptionForCommands("Show how the files would be renamed, and rename nothing", Operation.Rename)]
        Simulate,

        [Display(Description = "More detailed output")]
        Verbose
    }

    // The options a command can't run without, on the Operation: rather the command's second value, written as an option to keep
    // the command line simple (e.g. -rename <folder> -config <config>). A command line without one can't be run.
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class MandatoryOptionsAttribute : Attribute
    {
        public MandatoryOptionsAttribute(params CommandLineOption[] options)
        {
            Options = options;
        }

        public IReadOnlyList<CommandLineOption> Options { get; }
    }

    // The options of its own a command may take, on the Operation (e.g. -import's -auto)
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class OptionalOptionsAttribute : Attribute
    {
        public OptionalOptionsAttribute(params CommandLineOption[] options)
        {
            Options = options;
        }

        public IReadOnlyList<CommandLineOption> Options { get; }
    }

    // The commands a shared option (one no command names as its own) is valid for, when not every command (e.g. -configfile,
    // as only some commands read the settings); without it, a shared option is valid for every command (-verbose)
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class ValidForCommandsAttribute : Attribute
    {
        public ValidForCommandsAttribute(params Operation[] commands)
        {
            Commands = commands;
        }

        public IReadOnlyList<Operation> Commands { get; }
    }

    // An option's text in the help of the commands it names, where it means something of their own (e.g. -force, which the import
    // and the resize take in two senses); the main help's list, for every command, keeps the Display description
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = true)]
    public sealed class DescriptionForCommandsAttribute : Attribute
    {
        public DescriptionForCommandsAttribute(string description, params Operation[] commands)
        {
            Description = description;
            Commands = commands;
        }

        public string Description { get; }

        public IReadOnlyList<Operation> Commands { get; }
    }

    // How a run of FDR.exe ends, for scripts and scheduled tasks, numbered by the phase it ends in: the command line, the
    // run, the result. All of them fit the 0 to 255 that Linux keeps of an exit code, so a script sees the same number on
    // Windows and Linux. The help lists them in this order. They follow the web's results: finished with errors isn't the
    // same as failed.
    public enum ExitCode
    {
        [Display(Description = "Succeeded, with warnings at most")]
        Succeeded = 0,

        [Display(Description = "The command line can't be run, e.g. an unknown option or a missing command")]
        InvalidCommandLine = 1,

        [Display(Description = "Didn't run or didn't finish: an error before the work or one that stopped it, a stop with Ctrl+C, or an aborted import")]
        NotFinished = 2,

        [Display(Description = "Finished, but with errors, e.g. damaged or invalid photos, or files that failed")]
        FinishedWithErrors = 3
    }

    // The value a command or an option takes, as the help shows it: "<folder>" when it must be given, "[<folder>]" when it
    // can be left out
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class CommandLineValueAttribute : Attribute
    {
        public CommandLineValueAttribute(string value)
        {
            Value = value;
        }

        public string Value { get; }
    }

    // Another name a command or an option can be given by, without the dash, e.g. "ui" for -web
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = true)]
    public sealed class CommandLineAliasAttribute : Attribute
    {
        public CommandLineAliasAttribute(string alias)
        {
            Alias = alias;
        }

        public string Alias { get; }
    }

    // The commands (the operations) and the options come from their enums: the name is a dash and the lowercased member,
    // e.g. -hash or -noactions, the value and the aliases come from the member's attributes, and the help text from its
    // Display description, or an option's text for a command (DescriptionForCommands). So the parser and the help use the same
    // list, and a new member is in both.
    public static class CommandLine
    {
        public static string NameOf<T>(T member) where T : struct, Enum
        {
            return "-" + member.ToString().ToLowerInvariant();
        }

        // The name and the aliases, as the help lists them, e.g. "-web, -ui"
        public static IEnumerable<string> NamesOf<T>(T member) where T : struct, Enum
        {
            yield return NameOf(member);
            foreach (var alias in AttributesOf<T, CommandLineAliasAttribute>(member))
                yield return "-" + alias.Alias;
        }

        // The value it takes, e.g. "<folder>", or null if it takes none
        public static string? ValueOf<T>(T member) where T : struct, Enum
        {
            return member.GetAttribute<CommandLineValueAttribute>()?.Value;
        }

        // The options a command can't run without (MandatoryOptions), none for most
        public static IReadOnlyList<CommandLineOption> MandatoryOptionsOf(Operation command)
        {
            return command.GetAttribute<MandatoryOptionsAttribute>()?.Options ?? Array.Empty<CommandLineOption>();
        }

        // The options of its own a command may take (OptionalOptions)
        public static IReadOnlyList<CommandLineOption> OptionalOptionsOf(Operation command)
        {
            return command.GetAttribute<OptionalOptionsAttribute>()?.Options ?? Array.Empty<CommandLineOption>();
        }

        // Whether a command uses an option: it names it as its own, mandatory or optional; an option that some command names
        // belongs to those only; one that no command names is shared, valid for the commands it names (ValidForCommands), or for
        // every command (-verbose)
        public static bool IsUsedBy(CommandLineOption option, Operation command)
        {
            if (MandatoryOptionsOf(command).Contains(option) || OptionalOptionsOf(command).Contains(option)) return true;
            if (Enum.GetValues<Operation>().Any(other => MandatoryOptionsOf(other).Contains(option) || OptionalOptionsOf(other).Contains(option))) return false;
            var commands = option.GetAttribute<ValidForCommandsAttribute>()?.Commands;
            return commands == null || commands.Contains(command);
        }

        // A value in brackets can be left out
        public static bool IsOptional(string value)
        {
            return value.StartsWith('[');
        }

        public static string DescriptionOf<T>(T member) where T : struct, Enum
        {
            return member.GetAttribute<DisplayAttribute>()?.Description ?? "";
        }

        // What an option means for a command: its text for that command (DescriptionForCommands), else the main help's
        public static string DescriptionOf(CommandLineOption option, Operation command)
        {
            return AttributesOf<CommandLineOption, DescriptionForCommandsAttribute>(option).FirstOrDefault(text => text.Commands.Contains(command))?.Description
                ?? DescriptionOf(option);
        }

        // Finds the command or option an argument names, by its name or an alias, in any letter case
        public static bool TryFind<T>(string argument, out T member) where T : struct, Enum
        {
            foreach (var value in Enum.GetValues<T>())
                if (NamesOf(value).Any(name => string.Equals(name, argument, StringComparison.OrdinalIgnoreCase)))
                {
                    member = value;
                    return true;
                }

            member = default;
            return false;
        }

        // The options a command takes, in the order its help shows them: its mandatory ones, its optional ones (both as the command
        // names them), then the shared ones valid for it (in the Options list's order)
        public static IReadOnlyList<CommandLineOption> OptionsOf(Operation command)
        {
            var own = MandatoryOptionsOf(command).Concat(OptionalOptionsOf(command)).ToList();
            return own.Concat(Enum.GetValues<CommandLineOption>().Where(option => !own.Contains(option) && IsUsedBy(option, command))).ToList();
        }

        // The whole command line of a command, for its own help: its value, its mandatory options, then in brackets the others it
        // takes, in that order (see OptionsOf), e.g. "-resize <folder> -config <config> [-force] [-configfile <file>] [-verbose]"
        public static string UsageOf(Operation command)
        {
            var mandatory = MandatoryOptionsOf(command);
            return NameOf(command) + (ValueOf(command) is string value ? " " + value : "")
                + string.Concat(OptionsOf(command).Select(option => mandatory.Contains(option) ? " " + HelpKeyOf(option) : " [" + HelpKeyOf(option) + "]"));
        }

        // The options a command takes, for its own help, in the usage line's order, with their texts for the command
        public static Dictionary<string, string> GetOptionHelpList(Operation command)
        {
            return OptionsOf(command).ToDictionary(option => HelpKeyOf(option), option => DescriptionOf(option, command));
        }

        // A command's or an option's names with its value, as the help's lists show it, e.g. "-hash <folder>" or "-web, -ui"
        private static string HelpKeyOf<T>(T member) where T : struct, Enum
        {
            return string.Join(", ", NamesOf(member)) + (ValueOf(member) is string value ? " " + value : "");
        }

        // The help's list of the commands or of the options: the names with the value, e.g. "-hash <folder>", and the text. A
        // command's whole command line, with the options it takes, is in its own help (see UsageOf), so the list stays short.
        public static Dictionary<string, string> GetHelpList<T>() where T : struct, Enum
        {
            return Enum.GetValues<T>().ToDictionary(
                member => HelpKeyOf(member),
                member => DescriptionOf(member));
        }

        // The help's list of the exit codes: the number and what it means
        public static Dictionary<string, string> GetExitCodeHelpList()
        {
            return Enum.GetValues<ExitCode>().ToDictionary(code => ((int)code).ToString(CultureInfo.InvariantCulture), code => DescriptionOf(code));
        }

        private static IEnumerable<TAttribute> AttributesOf<T, TAttribute>(T member) where T : struct, Enum where TAttribute : Attribute
        {
            return typeof(T).GetField(member.ToString())!.GetCustomAttributes(typeof(TAttribute), false).Cast<TAttribute>();
        }
    }
}
