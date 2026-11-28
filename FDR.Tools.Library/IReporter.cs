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
    // the web will keep it for each run and show it on the page.
    public interface IReporter
    {
        // One line. Callers use Info, Warning and the rest (see ReporterExtensions), and Report itself only when the type
        // depends on a result; a reporter implements just this one method for all types.
        void Report(string message, MessageType type);

        // Progress of the current step in percent; on the console it overwrites its own line
        void Progress(int percent);

        // A timed step: the start message now, the end message (built when the step ends, so it can contain counts) with the
        // time taken when it's disposed. "{time}" in the end message is replaced by the time, otherwise it's added at the end.
        IDisposable Step(string start, Func<string> end, MessageType type = MessageType.Detail);

        // Asks the user to choose one of the options, and returns its index, or null if the user aborted or can't be asked
        int? Choose(string question, IReadOnlyList<string> options);
    }

    // A method for each message type, e.g. reporter.Warning("..."), so the call says what the message is
    public static class ReporterExtensions
    {
        public static void Title(this IReporter reporter, string message) => reporter.Report(message, MessageType.Title);

        public static void Info(this IReporter reporter, string message) => reporter.Report(message, MessageType.Info);

        public static void Status(this IReporter reporter, string message) => reporter.Report(message, MessageType.Status);

        public static void Detail(this IReporter reporter, string message) => reporter.Report(message, MessageType.Detail);

        public static void Success(this IReporter reporter, string message) => reporter.Report(message, MessageType.Success);

        public static void Warning(this IReporter reporter, string message) => reporter.Report(message, MessageType.Warning);

        public static void Error(this IReporter reporter, string message) => reporter.Report(message, MessageType.Error);

        public static void Verbose(this IReporter reporter, string message) => reporter.Report(message, MessageType.Verbose);
    }
}
