using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace FDR.Tools.Library
{
    // Shows what the library reports on the console, as FDR always did: in colours, with the progress overwriting its own line
    // and a timed step's end message on the line of its start. Writes from parallel threads don't mix their colours.
    public sealed class ConsoleReporter : IReporter
    {
        // One lock for every reporter, because there's only one console
        private static readonly object consoleLock = new();

        private int lastTotal = -1;
        private int lastPercent = -1;
        private int lastDone;
        private long lastWritten;

        // How long the progress waits for the percent to grow before it shows the counts anyway, so a slow card or large files
        // still show them going on
        public static readonly TimeSpan ProgressEvery = TimeSpan.FromSeconds(1);

        // The length of the progress line on the console; it's overwritten by what comes next, which has to cover it all
        private int progressLength;

        // The clock of the progress's writes; a test gives its own
        private readonly TimeProvider time;

        public ConsoleReporter(TimeProvider? time = null)
        {
            this.time = time ?? TimeProvider.System;
        }

        // Whether the Verbose details are shown (-verbose)
        public bool ShowVerbose { get; set; }

        // Whether the progress is shown, and the steps' lines padded to cover what they overwrite: not when the output goes to a
        // file (> list.txt), where nothing is overwritten, so they would land between the lines
        public bool ShowProgress { get; set; } = true;

        private int errors;

        // The number of errors reported so far, as the web counts them: a run that finished with any ends with its own exit code
        public int Errors => Volatile.Read(ref errors);

        public static ConsoleColor ColorOf(MessageType type)
        {
            return type switch
            {
                MessageType.Status => ConsoleColor.Gray,
                MessageType.Detail => ConsoleColor.DarkGray,
                MessageType.Success => ConsoleColor.Green,
                MessageType.Warning => ConsoleColor.Yellow,
                MessageType.Error => ConsoleColor.Red,
                MessageType.Verbose => ConsoleColor.Gray,
                _ => ConsoleColor.White
            };
        }

        public void Report(string message, MessageType type, TimeSpan? duration = null)
        {
            if (duration != null) message += $" ({Common.GetTimeString(duration.Value)})";
            if (type == MessageType.Error) Interlocked.Increment(ref errors);
            if (type == MessageType.Verbose)
            {
                // Indented, so the details stand apart from the messages they belong to
                if (ShowVerbose) Write(CoverProgress("    " + message), ColorOf(type), true);
                return;
            }
            Write(CoverProgress(message), ColorOf(type), true);
        }

        // The counts and the percent, as on the web: "56 / 300 = 18%". Written when the percent grows, or when more is done
        // and the line is ProgressEvery old, so a loop over many files writes about a hundred lines, and at most one a second
        // more while files go slowly, but not one for every file; a thread that reports late doesn't move it back, and a new
        // loop (nothing done yet, or another total) starts again. The line is overwritten by the next one, so it covers the previous one, which
        // may be longer.
        public void Progress(int done, int total)
        {
            if (!ShowProgress) return;
            var percent = ProgressPercent.Of(done, total);
            lock (consoleLock)
            {
                var newLoop = done == 0 || total != lastTotal;
                var showCounts = done > lastDone && time.GetElapsedTime(lastWritten) >= ProgressEvery;
                if (!newLoop && percent <= lastPercent && !showCounts) return;
                lastTotal = total;
                lastPercent = percent;
                lastDone = done;
                lastWritten = time.GetTimestamp();
                var text = $"    {done} / {total} = {percent}%";
                Write(text.PadRight(progressLength) + "\r", ColorOf(MessageType.Status), false);
                progressLength = text.Length;
            }
        }

        public IDisposable Step(string start, Func<string> end, MessageType type = MessageType.Detail)
        {
            return new ConsoleStep(CoverProgress(start), end, ColorOf(type), ShowProgress);
        }

        // A line written after a progress line starts on it, so it's padded to cover it all
        private string CoverProgress(string text)
        {
            lock (consoleLock)
            {
                var covering = text.PadRight(progressLength);
                progressLength = 0;
                return covering;
            }
        }

        public void NameChanges(IReadOnlyList<NameChange> changes)
        {
            ArgumentNullException.ThrowIfNull(changes);
            var width = changes.Select(change => change.From.Length).DefaultIfEmpty(0).Max();
            lock (consoleLock)
                foreach (var change in changes)
                    Write(CoverProgress(change.From.PadRight(width) + " -> " + change.To), ColorOf(MessageType.Info), true);
        }

        public int? Choose(string question, IReadOnlyList<string> options)
        {
            ArgumentNullException.ThrowIfNull(options);
            // Without a keyboard (the input is redirected, e.g. from a script) nobody can answer, so it doesn't wait
            if (Console.IsInputRedirected || options.Count == 0) return null;

            this.Info(question);
            for (int i = 0; i < options.Count; i++)
                this.Info($"    {i + 1}. {options[i]}");
            Write($"Enter the number (1..{options.Count}) or ESC to abort: ", ColorOf(MessageType.Info), false);

            while (true)
            {
                var key = Console.ReadKey(true);
                if (key.Key == ConsoleKey.Escape)
                {
                    this.Info("");
                    return null;
                }
                if (int.TryParse(key.KeyChar.ToString(), out int selection) && selection > 0 && selection <= options.Count)
                {
                    this.Info($"{key.KeyChar}");
                    return selection - 1;
                }
            }
        }

        // The lines written so far (the progress, which overwrites its own line, isn't one), so a step can tell whether anything
        // came after its start
        private static long linesWritten;

        // The one place that writes to the console
        private static void Write(string text, ConsoleColor color, bool newline)
        {
            lock (consoleLock)
            {
                Console.BackgroundColor = ConsoleColor.Black;
                Console.ForegroundColor = color;
                if (newline)
                {
                    Console.WriteLine(text);
                    linesWritten++;
                }
                else
                    Console.Write(text);
                Console.ResetColor();
            }
        }

        // The row of a step's start line to write its end over, or null to write the end on a new line. Only when no line came
        // after the start (the progress may have), the cursor is still where the start left it, and the start took one row:
        // then the start is the row right above the cursor. That also holds at the bottom of the window, where each line
        // scrolls the window up and the cursor's row stays the same, so the row the start was written on tells nothing.
        internal static int? StartLineRow(long linesAfterStart, long linesNow, int rowAfterStart, int rowNow, int startColumn, int startLength, int width)
        {
            if (linesNow != linesAfterStart || rowNow != rowAfterStart || rowAfterStart < 1) return null;
            var rows = width > 0 ? 1 + (startColumn + Math.Max(startLength, 1) - 1) / width : 1;
            return rows == 1 ? rowAfterStart - 1 : null;
        }

        // A timed step. If nothing else was written meanwhile, the end message goes on the line of the start message.
        private sealed class ConsoleStep : IDisposable
        {
            private readonly Stopwatch stopwatch = Stopwatch.StartNew();
            private readonly Func<string> end;
            private readonly ConsoleColor color;
            private readonly int startColumn;
            private readonly int startLength;
            private readonly int rowAfterStart;
            private readonly long linesAfterStart;
            private readonly bool cover;

            internal ConsoleStep(string start, Func<string> end, ConsoleColor color, bool cover)
            {
                this.end = end;
                this.color = color;
                this.cover = cover;
                lock (consoleLock)
                {
                    if (!Console.IsOutputRedirected) startColumn = Console.CursorLeft;
                    Write(start, color, true);
                    startLength = start.Length;
                    linesAfterStart = linesWritten;
                    if (!Console.IsOutputRedirected) rowAfterStart = Console.CursorTop;
                }
            }

            public void Dispose()
            {
                var time = Common.GetTimeString(stopwatch);
                var message = end();
                message = StepMessage.WithTimeInPlace(message, time) ?? $"{message} ({time})";

                lock (consoleLock)
                {
                    if (!Console.IsOutputRedirected && StartLineRow(linesAfterStart, linesWritten, rowAfterStart, Console.CursorTop, startColumn, startLength, Console.BufferWidth) is int row)
                        Console.SetCursorPosition(startColumn, row);
                    if (!cover)
                    {
                        Write(message, color, true);
                        return;
                    }
                    Write(message + "                ", color, true);
                    Write("                                                        \r", color, false);
                }
            }
        }
    }
}
