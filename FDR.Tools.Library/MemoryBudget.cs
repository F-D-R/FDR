using System.Threading;

namespace FDR.Tools.Library
{
    // The memory the items of a parallel loop hold at once (see Common.ParallelForEachWithinMemory). An item waits until its bytes
    // fit beside the ones running, and in the order the items asked, so small ones don't overtake a large one for the whole run.
    // One larger than the whole memory runs alone, as it can't run any other way. A stop ends the waiting, and the item doesn't
    // run.
    internal sealed class MemoryBudget
    {
        private readonly object gate = new();
        private readonly long memory;
        private long held;
        private long nextTurn;
        private long turnNow;

        public MemoryBudget(long memory)
        {
            this.memory = memory;
        }

        public void Take(long bytes, CancellationToken token)
        {
            lock (gate)
            {
                var turn = nextTurn++;
                while (true)
                {
                    // Before each look, so an item asking after a stop doesn't wait for the turn of one that stopped waiting
                    token.ThrowIfCancellationRequested();
                    if (turn == turnNow && (held == 0 || held + bytes <= memory)) break;
                    Monitor.Wait(gate);
                }
                turnNow++;
                held += bytes;
                Monitor.PulseAll(gate);
            }
        }

        public void Give(long bytes)
        {
            lock (gate)
            {
                held -= bytes;
                Monitor.PulseAll(gate);
            }
        }
    }
}
