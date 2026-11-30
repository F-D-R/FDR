using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Linq;

namespace FDR.Tools.Library
{
    // The settings that go with a command on the command line. The order is the help's order.
    public enum CommandLineOption
    {
        [CommandLineValue("<folder>")]
        [Display(Description = "Reference folder for the diff command")]
        Reference,

        [CommandLineValue("<file>")]
        [Display(Description = "Path of the configuration file to use instead of appsettings.json")]
        ConfigFile,

        [CommandLineValue("<config>")]
        [Display(Description = "Named configuration for some commands like renaming and resizing")]
        Config,

        [Display(Description = "Start the import automatically")]
        Auto,

        [Display(Description = "Skip the actions during import to enable importing from multiple sources")]
        NoActions,

        [Display(Description = "Force importing existing folders, or overwriting existing files when resizing")]
        Force,

        [Display(Description = "More detailed output")]
        Verbose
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
    // Display description. So the parser and the help use the same list, and a new member is in both.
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

        // A value in brackets can be left out
        public static bool IsOptional(string value)
        {
            return value.StartsWith('[');
        }

        public static string DescriptionOf<T>(T member) where T : struct, Enum
        {
            return member.GetAttribute<DisplayAttribute>()?.Description ?? "";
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

        // The help's list of the commands or of the options: the names with the value, e.g. "-hash <folder>", and the text
        public static Dictionary<string, string> GetHelpList<T>() where T : struct, Enum
        {
            return Enum.GetValues<T>().ToDictionary(
                member => string.Join(", ", NamesOf(member)) + (ValueOf(member) is string value ? " " + value : ""),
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
