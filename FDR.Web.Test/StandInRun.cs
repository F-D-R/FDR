using System;
using System.Threading;
using System.Threading.Tasks;
using FDR.Tools.Library;
using NUnit.Framework;

namespace FDR.Web.Test
{
    // A run in the web's list that the test controls, as a real run's timing can't be foreseen: it writes what the test gives
    // it, then works until it's stopped, ending as stopped, or released, ending with what it wrote
    internal sealed class StandInRun
    {
        private readonly ManualResetEventSlim written = new();
        private readonly ManualResetEventSlim released = new();

        public Run Run { get; }

        public StandInRun(Runs runs, Operation command, string folder, Action<IReporter> write)
        {
            Run = runs.Start(command, [folder], false, (reporter, token) =>
            {
                write(reporter);
                written.Set();
                WaitHandle.WaitAny([token.WaitHandle, released.WaitHandle]);
                token.ThrowIfCancellationRequested();
            });
            written.Wait(TimeSpan.FromMinutes(1));
        }

        public StandInRun(Runs runs, Operation command, string folder) : this(runs, command, folder, reporter => reporter.Info($"{command} works"))
        {
        }

        public async Task<StandInRun> Release()
        {
            released.Set();
            await Ended();
            return this;
        }

        // A stand-in ends at once when it's stopped or released
        public async Task Ended()
        {
            try { await Run.Task.WaitAsync(TimeSpan.FromSeconds(10)); }
            catch (TimeoutException) { Assert.Fail($"The {Run.Operation} run #{Run.Id} didn't end."); }
        }
    }
}
