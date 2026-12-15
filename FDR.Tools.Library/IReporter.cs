using System;
using System.Collections.Generic;

namespace FDR.Tools.Library
{
    // What a message is, so each way of showing it (the console, later the web) can show it in its own way.
    // On the console: Title and Info white, Status gray, Detail dark gray, Success green, Warning yellow, Error red,
    // and Verbose gray and indented, only with -verbose.
    public enum MessageType
    {
        Title,      // the program's title line, e.g. "FDR Tools 10.0.0.0 - Hash"
        Info,       // normal messages, e.g. "Verifying folder ..."
        Status,     // counts and progress of the main work, e.g. "Raw files to process: 12", "Renamed 40 files."
        Detail,     // preparation steps, e.g. "Loaded 40 files from ...", "Ordered 40 files."
        Success,
        Warning,
        Error,
        Verbose     // details for -verbose, e.g. "Copying ... to ..."; shown only when asked for
    }

    // How the library tells the user what it does. The command line shows it on the console (ConsoleReporter);
    // the web keeps it for each run (MemoryReporter) and shows it on the page.
    public interface IReporter
    {
        // One line. Callers use Info, Warning and the rest (see ReporterExtensions), and Report itself only when the type
        // depends on a result; a reporter implements just this one method for all types. A duration, e.g. of the whole
        // operation in its summary line, is given as data, so each reporter shows it its own way: the console after the
        // text, as "(65ms)", the web on the right, like the time of a step.
        void Report(string message, MessageType type, TimeSpan? duration = null);

        // Progress of the current step: done of total (files, usually). The reporters show the counts and the percent of
        // them; the console overwrites its own line.
        void Progress(int done, int total);

        // A timed step: the start message now, the end message (built when the step ends, so it can contain counts) with the
        // time taken when it's disposed. "{time}" in the end message is replaced by the time, otherwise it's added at the end.
        IDisposable Step(string start, Func<string> end, MessageType type = MessageType.Detail);

        // Asks the user to choose one of the options, and returns its index, or null if the user aborted or can't be asked
        int? Choose(string question, IReadOnlyList<string> options);

        // A list of files' names and what they would become, e.g. a rename's simulation: given as data, so each reporter shows it
        // its own way, the console as "old -> new" with the new names in a column, the web as a table. Shown without -verbose.
        void NameChanges(IReadOnlyList<NameChange> changes);
    }

    // A file's name, or its path relative to a folder, and the one it would get
    public sealed record NameChange(string From, string To);

    // A method for each message type, e.g. reporter.Warning("..."), so the call says what the message is
    public static class ReporterExtensions
    {
        public static void Title(this IReporter reporter, string message) => reporter.Report(message, MessageType.Title);

        public static void Info(this IReporter reporter, string message, TimeSpan? duration = null) => reporter.Report(message, MessageType.Info, duration);

        public static void Status(this IReporter reporter, string message, TimeSpan? duration = null) => reporter.Report(message, MessageType.Status, duration);

        public static void Detail(this IReporter reporter, string message, TimeSpan? duration = null) => reporter.Report(message, MessageType.Detail, duration);

        public static void Success(this IReporter reporter, string message, TimeSpan? duration = null) => reporter.Report(message, MessageType.Success, duration);

        public static void Warning(this IReporter reporter, string message, TimeSpan? duration = null) => reporter.Report(message, MessageType.Warning, duration);

        public static void Error(this IReporter reporter, string message, TimeSpan? duration = null) => reporter.Report(message, MessageType.Error, duration);

        public static void Verbose(this IReporter reporter, string message) => reporter.Report(message, MessageType.Verbose);

        // How a run that ended with an exception is reported: a stop (cancellation) as a warning with its message, any other
        // exception as an error, each exception of a parallel loop on its own line. The stack trace is left to the caller.
        public static void ReportException(this IReporter reporter, Exception exception)
        {
            ArgumentNullException.ThrowIfNull(exception);
            switch (exception)
            {
                case OperationCanceledException:
                    reporter.Warning(exception.Message);
                    break;
                case AggregateException aggregate:
                    foreach (var inner in aggregate.Flatten().InnerExceptions)
                        reporter.Error($"Error: {inner.Message}");
                    break;
                default:
                    reporter.Error($"Error: {exception.Message}");
                    break;
            }
        }
    }

    // A step's end message with the time it took
    internal static class StepMessage
    {
        // The time goes in place of "{time}", or, if there's none, after the message (where each reporter shows it its own way).
        // Returns null when there's no "{time}".
        internal static string? WithTimeInPlace(string message, string time)
        {
            if (message.IndexOf("{time}", StringComparison.InvariantCultureIgnoreCase) < 0) return null;
            return message.Replace("{time}", time, StringComparison.InvariantCultureIgnoreCase);
        }
    }

    public static class ProgressPercent
    {
        // The percent of the progress, rounded down, as the operations computed it before they reported the counts;
        // 0 while there's nothing to do
        public static int Of(int done, int total)
        {
            return total > 0 ? (int)(100L * done / total) : 0;
        }
    }
}
