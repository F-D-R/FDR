using System.Diagnostics;
using System.Threading;

namespace FDR.Tools.Library.Test
{
    // Cancels a token when a trace line starting with the given text appears for the given time,
    // e.g. the second "Copying " line of an import. The operations trace such a line before each file.
    public sealed class CancelAtTrace : TraceListener
    {
        private readonly CancellationTokenSource tokenSource;
        private readonly string start;
        private readonly int occurrence;
        private int count = 0;

        public CancelAtTrace(CancellationTokenSource tokenSource, string start, int occurrence)
        {
            this.tokenSource = tokenSource;
            this.start = start;
            this.occurrence = occurrence;
        }

        public override void Write(string message) { }

        public override void WriteLine(string message)
        {
            // Parallel operations trace from several threads at once
            if (message.StartsWith(start) && Interlocked.Increment(ref count) == occurrence) tokenSource.Cancel();
        }
    }
}
