using System;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using FDR.Tools.Library;
using NUnit.Framework;

namespace FDR.Web.Test
{
    // Closing the web with a run going: the run stops as with its Stop button, after the file in progress, and the web waits
    // for it, so no half-written file is left behind; no run can start after that. A web of its own, which the test closes.
    public class ShutdownTest : WebTestBase
    {
        [Test]
        public async Task ClosingTheWebStopsItsRunsAfterTheFileInProgress()
        {
            var fileFinished = false;
            var run = RunsOfTheWeb.Start(Operation.Hash, [NewFolder("photos")], false, (reporter, token) =>
            {
                token.WaitHandle.WaitOne();
                // The file in progress takes a moment to finish
                Thread.Sleep(500);
                fileFinished = true;
                token.ThrowIfCancellationRequested();
            });

            await ShutDownTheWeb();

            fileFinished.Should().BeTrue("the web should wait for the file in progress");
            run.Reporter.Result.Should().Be(RunResult.Stopped);
            var another = () => RunsOfTheWeb.Start(Operation.Hash, [NewFolder("more")], false, (reporter, token) => { });
            another.Should().Throw<InvalidOperationException>().WithMessage("The web is shutting down, so no new run can start.");
        }
    }
}
