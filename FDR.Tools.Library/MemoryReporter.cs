using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace FDR.Tools.Library
{
    // What a reported line is: a message, the start or the end of a timed step, or a list of names and the ones they would get
    public enum ReportEntryType
    {
        Message,
        StepStart,
        StepEnd,
        NameChanges
    }

    // One reported line. Index is its place in the run's report, from 0. A step's end refers to its start (StepStartIndex is
    // the start's Index) and has the time the step took as its Duration, unless the end message has it in place of "{time}".
    // A message has a Duration when it was reported with one, e.g. an operation's summary line. A step that was stopped
    // has no end. A list of name changes has them as NameChanges, which the web shows as a table, and as the console's lines in
    // its Text.
    public sealed record ReportEntry(int Index, ReportEntryType EntryType, MessageType MessageType, string Text, int? StepStartIndex = null, string? Duration = null, IReadOnlyList<NameChange>? NameChanges = null);

    // How a run ended; the web shows it as a green, yellow or red banner
    public enum RunResult
    {
        Running,
        Succeeded,              // green
        SucceededWithWarnings,  // yellow: finished, with warnings
        Stopped,                // yellow: cancelled; what was done so far stays done
        FinishedWithErrors,     // red: finished, but some files had errors, e.g. invalid images or a resize that failed
        Failed                  // red: ended by an error
    }

    // The progress of the running step: done of total, and the percent of that; the time since the bar started from 0, and once
    // it has run a while, the estimated time left (see ProgressTime)
    public sealed record ReportProgress(int Done, int Total, TimeSpan Elapsed = default, TimeSpan? Remaining = null)
    {
        public int Percent => ProgressPercent.Of(Done, Total);
    }

    // The time left of a loop: the rest at the speed of its last minute, as a run can be ten times as fast where the work is done
    // already. Files that take long are few in a minute, so the speed is of at least the last 100: with fewer, large videos
    // among the photos make it jump.
    public sealed class ProgressTime
    {
        // The estimate shows after this long, when the speed so far says something
        public static readonly TimeSpan EstimateAfter = TimeSpan.FromSeconds(5);

        private static readonly TimeSpan SpeedOver = TimeSpan.FromMinutes(1);
        private const int SpeedOfAtLeast = 100;

        // The counts the speed is taken from, the oldest first, at most one a second
        private readonly Queue<(TimeSpan Elapsed, int Done)> counts = new();
        private (TimeSpan Elapsed, int Done) newest;
        private int done;

        public ProgressTime(int startDone)
        {
            done = startDone;
            newest = (TimeSpan.Zero, startDone);
            counts.Enqueue(newest);
        }

        // elapsed is the loop's time so far
        public void Add(TimeSpan elapsed, int done)
        {
            this.done = done;
            if (elapsed - newest.Elapsed >= TimeSpan.FromSeconds(1))
            {
                newest = (elapsed, done);
                counts.Enqueue(newest);
            }
            while (counts.Count > 1 && counts.ElementAt(1) is var second && elapsed - second.Elapsed >= SpeedOver && done - second.Done >= SpeedOfAtLeast) counts.Dequeue();
        }

        // While the files go steadily, it counts down; while the count waits, the wait counts too, so the estimate grows: if the
        // files in progress take longer and longer, the rest probably will too (so it goes up and down a little as Verify
        // finishes its files 8 at a time). Rounded up to whole seconds, so it doesn't show 0 while something is left. Null while
        // it's too early, or before anything is done.
        public TimeSpan? Remaining(int total, TimeSpan elapsed)
        {
            var (since, doneBefore) = counts.Peek();
            if (elapsed < EstimateAfter || done <= doneBefore) return null;
            return TimeSpan.FromSeconds(Math.Ceiling(Math.Max(0, total - done) * (elapsed - since).TotalSeconds / (done - doneBefore)));
        }
    }

    // What the web shows at one moment: the lines after the ones it already has, the progress of the running step (if it has
    // one), the result, and the number of warnings and errors reported so far in the whole run
    public sealed record ReportSnapshot(IReadOnlyList<ReportEntry> Entries, ReportProgress? Progress, RunResult Result, int Warnings, int Errors);

    // Keeps what one run reports in memory for the web: every line in order (the verbose details too, which the web shows on
    // request), the progress and the result. The web reads it from another thread while the run goes on, and asks only for
    // the lines it doesn't have yet. Nobody can answer a question here, so Choose takes it as aborted.
    public sealed class MemoryReporter : IReporter
    {
        private readonly object sync = new();
        private readonly List<ReportEntry> entries = new();
        private ReportProgress? progress;
        private int warnings;
        private int errors;
        private RunResult result = RunResult.Running;

        // The clock of the progress bar's times; a test gives its own
        private readonly TimeProvider time;

        // The loop the bar counts: when it started, and its time left. A new loop starts as the console's does, when the bar
        // starts from 0 or counts another total; a step in between doesn't end it (an import counts its copies of every day's
        // folder in one bar).
        private int loopTotal = -1;
        private long loopStart;
        private ProgressTime loopTime = new(0);

        public MemoryReporter(TimeProvider? time = null)
        {
            this.time = time ?? TimeProvider.System;
        }

        public void Report(string message, MessageType type, TimeSpan? duration = null)
        {
            lock (sync)
            {
                Add(ReportEntryType.Message, type, message, null, duration == null ? null : Common.GetTimeString(duration.Value));
                if (type == MessageType.Warning) warnings++;
                else if (type == MessageType.Error) errors++;
            }
        }

        public void Progress(int done, int total)
        {
            lock (sync)
            {
                if (done == 0 || total != loopTotal)
                {
                    loopTotal = total;
                    loopStart = time.GetTimestamp();
                    loopTime = new ProgressTime(done);
                }
                else loopTime.Add(time.GetElapsedTime(loopStart), done);
                progress = new ReportProgress(done, total);
            }
        }

        public IDisposable Step(string start, Func<string> end, MessageType type = MessageType.Detail)
        {
            ArgumentNullException.ThrowIfNull(end);
            lock (sync)
            {
                // The progress belongs to the step that runs, so a new step starts without the previous one's
                progress = null;
                return new MemoryStep(this, Add(ReportEntryType.StepStart, type, start).Index, end, type);
            }
        }

        public int? Choose(string question, IReadOnlyList<string> options)
        {
            this.Info(question);
            return null;
        }

        public void NameChanges(IReadOnlyList<NameChange> changes)
        {
            ArgumentNullException.ThrowIfNull(changes);
            if (changes.Count == 0) return;
            var text = string.Join(Environment.NewLine, changes.Select(change => $"{change.From} -> {change.To}"));
            lock (sync)
                Add(ReportEntryType.NameChanges, MessageType.Info, text, null, null, changes.ToList());
        }

        // Ends the run: with the exception that ended it (reported as FDR.exe does, and its stack trace as a verbose detail),
        // or without one when the operation finished. The result follows from that and from the warnings and errors reported.
        public void Finish(Exception? exception = null)
        {
            lock (sync)
                if (result != RunResult.Running) throw new InvalidOperationException("The run has already finished!");

            if (exception != null)
            {
                this.ReportException(exception);
                if (exception is not OperationCanceledException) this.Verbose(exception.ToString());
            }

            lock (sync)
            {
                progress = null;
                result = exception switch
                {
                    OperationCanceledException => RunResult.Stopped,
                    not null => RunResult.Failed,
                    _ when errors > 0 => RunResult.FinishedWithErrors,
                    _ when warnings > 0 => RunResult.SucceededWithWarnings,
                    _ => RunResult.Succeeded
                };
            }
        }

        public RunResult Result
        {
            get { lock (sync) return result; }
        }

        // The number of warnings reported so far
        public int Warnings
        {
            get { lock (sync) return warnings; }
        }

        // The number of errors reported so far
        public int Errors
        {
            get { lock (sync) return errors; }
        }

        // The lines from the given index on (all of them from 0), with the progress, the result and the counts at the same moment.
        // The progress's times are taken now, so they go on while a slow file keeps the counts still.
        public ReportSnapshot Read(int from = 0)
        {
            lock (sync)
            {
                from = Math.Clamp(from, 0, entries.Count);
                var timedProgress = progress;
                if (timedProgress != null)
                {
                    var elapsed = time.GetElapsedTime(loopStart);
                    timedProgress = timedProgress with { Elapsed = elapsed, Remaining = loopTime.Remaining(timedProgress.Total, elapsed) };
                }
                return new ReportSnapshot(entries.GetRange(from, entries.Count - from), timedProgress, result, warnings, errors);
            }
        }

        // Called under the lock
        private ReportEntry Add(ReportEntryType entryType, MessageType messageType, string text, int? stepStartIndex = null, string? duration = null, IReadOnlyList<NameChange>? nameChanges = null)
        {
            var entry = new ReportEntry(entries.Count, entryType, messageType, text, stepStartIndex, duration, nameChanges);
            entries.Add(entry);
            return entry;
        }

        private sealed class MemoryStep : IDisposable
        {
            private readonly Stopwatch stopwatch = Stopwatch.StartNew();
            private readonly MemoryReporter reporter;
            private readonly int start;
            private readonly Func<string> end;
            private readonly MessageType type;

            internal MemoryStep(MemoryReporter reporter, int start, Func<string> end, MessageType type)
            {
                this.reporter = reporter;
                this.start = start;
                this.end = end;
                this.type = type;
            }

            public void Dispose()
            {
                var time = Common.GetTimeString(stopwatch);
                var message = end();
                var inPlace = StepMessage.WithTimeInPlace(message, time);
                lock (reporter.sync)
                {
                    reporter.progress = null;
                    reporter.Add(ReportEntryType.StepEnd, type, inPlace ?? message, start, inPlace == null ? time : null);
                }
            }
        }
    }
}
