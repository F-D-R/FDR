using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace FDR.Tools.Library.Test
{
    // Records what an operation reports, so a test can check it, and shows it on the console too (the verbose details
    // included), so the test output stays readable
    public sealed class RecordingReporter : IReporter
    {
        private readonly object sync = new();
        private readonly ConsoleReporter console = new() { ShowVerbose = true };
        private readonly List<(MessageType Type, string Message)> messages = new();
        private readonly List<(int Done, int Total)> progress = new();
        private readonly List<NameChange> nameChanges = new();

        private CancellationTokenSource? cancelSource;
        private string cancelStart = "";
        private int cancelOccurrence;
        private MessageType cancelType;
        private int cancelCount;
        private CancellationTokenSource? progressCancelSource;
        private int progressCancelDone;
        private (MessageType Type, string Start, System.Action Action)? hook;

        // Cancels the token when a message of the given type starting with the given text is reported for the given time, so a
        // test can stop an operation in the middle. By default it's a verbose detail, e.g. the second "Copying " of an import,
        // which comes before each file. The start and end of a step count too, e.g. "Checking " (Status) or "Loaded " (Detail).
        public void CancelAt(CancellationTokenSource tokenSource, string start, int occurrence, MessageType type = MessageType.Verbose)
        {
            cancelSource = tokenSource;
            cancelStart = start;
            cancelOccurrence = occurrence;
            cancelType = type;
            cancelCount = 0;
        }

        // Runs an action on the reporting thread the first time a message of the given type starting with the given text is
        // reported, before the operation goes on, so a test can hold it up at that point, e.g. at the first "Copying " of an import.
        // The start and end of a step count too, as for CancelAt.
        public void WhenReported(MessageType type, string start, System.Action action)
        {
            lock (sync) hook = (type, start, action);
        }

        private void RunHookIfAt(string message, MessageType type)
        {
            System.Action? action = null;
            lock (sync)
            {
                if (hook is var (hookType, start, hookAction) && type == hookType && message.StartsWith(start))
                {
                    action = hookAction;
                    hook = null;
                }
            }
            action?.Invoke();
        }

        // The answers Choose gives, in order; when there are none left, it answers "aborted"
        public Queue<int?> Answers { get; } = new();

        // How many requests kept the computer awake at each question (see KeepAwake)
        public List<int> HeldWhenAsked { get; } = new();

        // Every message so far, including the start and end of the steps (without the time)
        public List<(MessageType Type, string Message)> Messages
        {
            get { lock (sync) return messages.ToList(); }
        }

        // Every progress so far, in the order reported
        public List<(int Done, int Total)> ReportedProgress
        {
            get { lock (sync) return progress.ToList(); }
        }

        // The messages of one type, e.g. the warnings
        public List<string> Of(MessageType type)
        {
            lock (sync) return messages.Where(m => m.Type == type).Select(m => m.Message).ToList();
        }

        // A duration is shown on the console but not recorded, so a test can compare the text without the time
        public void Report(string message, MessageType type, TimeSpan? duration = null)
        {
            lock (sync) messages.Add((type, message));
            console.Report(message, type, duration);
            CancelIfAt(message, type);
            RunHookIfAt(message, type);
        }

        private void CancelIfAt(string message, MessageType type)
        {
            // Parallel operations report from several threads at once
            if (cancelSource != null && type == cancelType && message.StartsWith(cancelStart) && Interlocked.Increment(ref cancelCount) == cancelOccurrence)
                cancelSource.Cancel();
        }

        public void Progress(int done, int total)
        {
            lock (sync) progress.Add((done, total));
            console.Progress(done, total);
            if (progressCancelSource != null && done == progressCancelDone) progressCancelSource.Cancel();
        }

        // Cancels when the progress reaches the count done, e.g. once the first file is done
        public void CancelAtProgress(CancellationTokenSource tokenSource, int done)
        {
            progressCancelSource = tokenSource;
            progressCancelDone = done;
        }

        public IDisposable Step(string start, Func<string> end, MessageType type = MessageType.Detail)
        {
            lock (sync) messages.Add((type, start));
            var step = new StepEnd(console.Step(start, end, type), () =>
            {
                var text = end();
                lock (sync) messages.Add((type, text));
                CancelIfAt(text, type);
                RunHookIfAt(text, type);
            });
            CancelIfAt(start, type);
            RunHookIfAt(start, type);
            return step;
        }

        // Every name change listed so far, in the order listed
        public List<NameChange> ListedNameChanges
        {
            get { lock (sync) return nameChanges.ToList(); }
        }

        public void NameChanges(IReadOnlyList<NameChange> changes)
        {
            lock (sync) nameChanges.AddRange(changes);
            console.NameChanges(changes);
        }

        public int? Choose(string question, IReadOnlyList<string> options)
        {
            lock (sync)
            {
                messages.Add((MessageType.Info, question));
                HeldWhenAsked.Add(KeepAwake.Held);
                return Answers.Count > 0 ? Answers.Dequeue() : null;
            }
        }

        private sealed class StepEnd : IDisposable
        {
            private readonly IDisposable consoleStep;
            private readonly System.Action record;

            public StepEnd(IDisposable consoleStep, System.Action record)
            {
                this.consoleStep = consoleStep;
                this.record = record;
            }

            public void Dispose()
            {
                consoleStep.Dispose();
                record();
            }
        }
    }
}
