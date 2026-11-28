using System;
using System.Collections.Generic;
using System.Linq;

namespace FDR.Tools.Library.Test
{
    // Records what an operation reports, so a test can check it, and shows it on the console too, so the test output stays readable
    public sealed class RecordingReporter : IReporter
    {
        private readonly object sync = new();
        private readonly ConsoleReporter console = new();
        private readonly List<(MessageType Type, string Message)> messages = new();

        // The answers Choose gives, in order; when there are none left, it answers "aborted"
        public Queue<int?> Answers { get; } = new();

        // Every message so far, including the start and end of the steps (without the time)
        public List<(MessageType Type, string Message)> Messages
        {
            get { lock (sync) return messages.ToList(); }
        }

        // The messages of one type, e.g. the warnings
        public List<string> Of(MessageType type)
        {
            lock (sync) return messages.Where(m => m.Type == type).Select(m => m.Message).ToList();
        }

        public void Report(string message, MessageType type)
        {
            lock (sync) messages.Add((type, message));
            console.Report(message, type);
        }

        public void Progress(int percent)
        {
            console.Progress(percent);
        }

        public IDisposable Step(string start, Func<string> end, MessageType type = MessageType.Detail)
        {
            lock (sync) messages.Add((type, start));
            return new StepEnd(console.Step(start, end, type), () => { lock (sync) messages.Add((type, end())); });
        }

        public int? Choose(string question, IReadOnlyList<string> options)
        {
            lock (sync)
            {
                messages.Add((MessageType.Info, question));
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
