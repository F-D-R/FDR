using System;
using System.IO;
using System.Linq;
using System.Threading;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class RunsTest : TempFolderTestBase
    {
        private static readonly TimeSpan wait = TimeSpan.FromSeconds(30);

        private string folderA = null!;
        private string folderB = null!;

        public override void SetUp()
        {
            base.SetUp();
            folderA = Path.Combine(tempFolderPath, "A");
            folderB = Path.Combine(tempFolderPath, "B");
            Directory.CreateDirectory(folderA);
            Directory.CreateDirectory(folderB);
        }

        [Test]
        public void TwoRunsAtTheSameTimeStayApart()
        {
            // Two renames in different folders, both running at the same time (each waits for the other before it starts)
            for (int n = 1; n <= 20; n++)
            {
                files.Add(folderA, $"{n:00}.pri", folderA, $"{n:00}_a.pri", new DateTime(2000, 1, 1, 0, 0, n));
                files.Add(folderB, $"{n:00}.pri", folderB, $"{n:00}_b.pri", new DateTime(2000, 1, 1, 0, 0, n));
            }
            files.CreateFiles();

            var runs = new Runs();
            using var bothStarted = new Barrier(2);
            Run RenameRun(string folder, string pattern) => runs.Start(Operation.Rename, new[] { folder }, false, (reporter, token) =>
            {
                bothStarted.SignalAndWait(wait).Should().BeTrue();
                new Rename(reporter).RenameFilesInFolder(new DirectoryInfo(folder), new RenameConfig() { FilenamePattern = pattern }, null, false, token);
            });
            var a = RenameRun(folderA, "{name}_a");
            var b = RenameRun(folderB, "{name}_b");
            a.Task.Wait(wait).Should().BeTrue();
            b.Task.Wait(wait).Should().BeTrue();

            files.Validate();
            a.Id.Should().NotBe(b.Id);
            foreach (var (run, folder, other) in new[] { (a, folderA, folderB), (b, folderB, folderA) })
            {
                var report = run.Reporter.Read();
                report.Result.Should().Be(RunResult.Succeeded);
                report.Entries.Should().Contain(e => e.Text.Contains(folder), "each run reports its own work");
                report.Entries.Should().NotContain(e => e.Text.Contains(other), "and nothing of the other run's");
                run.IsRunning.Should().BeFalse();
                run.FinishedAt.Should().NotBeNull();
            }
        }

        [Test]
        public void ARunKeepsTheComputerAwakeUntilItEnds()
        {
            if (!OperatingSystem.IsWindows()) Assert.Ignore("Only Windows is kept awake; elsewhere there's nothing to hold");
            var runs = new Runs();
            var before = KeepAwake.Held;
            var held = new int[2];

            var finishing = runs.Start(Operation.Hash, new[] { folderA }, false, (reporter, token) => held[0] = KeepAwake.Held);
            finishing.Task.Wait(wait).Should().BeTrue();
            KeepAwake.Held.Should().Be(before);
            var failing = runs.Start(Operation.Verify, new[] { folderB }, false, (reporter, token) =>
            {
                held[1] = KeepAwake.Held;
                throw new IOException("The disk is full.");
            });
            failing.Task.Wait(wait).Should().BeTrue();

            held.Should().Equal(before + 1, before + 1);
            KeepAwake.Held.Should().Be(before, "a failed run lets the computer sleep again too");
        }

        [Test]
        public void AFailedOrStoppedRunDoesntAffectTheOthers()
        {
            var runs = new Runs();
            using var failNow = new ManualResetEventSlim();
            using var finishNow = new ManualResetEventSlim();

            var failing = runs.Start(Operation.Hash, new[] { folderA }, false, (reporter, token) =>
            {
                reporter.Info("Failing");
                failNow.Wait(wait);
                throw new IOException("The disk is full.");
            });
            var stopped = runs.Start(Operation.Verify, new[] { folderB }, false, (reporter, token) =>
            {
                reporter.Info("Waiting to be stopped");
                token.WaitHandle.WaitOne(wait);
                throw new OperationCanceledException("Verification cancelled after 3 of 10 files!");
            });
            var finishing = runs.Start(Operation.Hash, new[] { Path.Combine(tempFolderPath, "C") }, false, (reporter, token) =>
            {
                finishNow.Wait(wait);
                token.IsCancellationRequested.Should().BeFalse("only the stopped run's token is cancelled");
                reporter.Success("Finished");
            });

            failNow.Set();
            failing.Task.Wait(wait).Should().BeTrue();
            stopped.Stop();
            stopped.Task.Wait(wait).Should().BeTrue();
            finishing.IsRunning.Should().BeTrue("the other runs ended, this one goes on");
            finishNow.Set();
            finishing.Task.Wait(wait).Should().BeTrue();

            failing.Reporter.Read().Result.Should().Be(RunResult.Failed);
            failing.Reporter.Read().Entries.Should().Contain(e => e.MessageType == MessageType.Error && e.Text == "Error: The disk is full.");
            stopped.Reporter.Read().Result.Should().Be(RunResult.Stopped);
            stopped.Reporter.Read().Entries.Should().Contain(e => e.MessageType == MessageType.Warning && e.Text == "Verification cancelled after 3 of 10 files!");
            finishing.Reporter.Read().Result.Should().Be(RunResult.Succeeded);
            finishing.Reporter.Read().Entries.Select(e => e.Text).Should().Equal("Finished");
        }

        [Test]
        public void ARunCantStartWhereAnotherOneWorks()
        {
            var runs = new Runs();
            using var finishNow = new ManualResetEventSlim();
            var running = runs.Start(Operation.Rename, new[] { folderA }, false, (reporter, token) => finishNow.Wait(wait));

            // The same folder (also written differently), a folder inside it, and a folder that contains it are refused
            var inside = Path.Combine(folderA, "Sub");
            foreach (var folder in new[] { folderA, folderA + Path.DirectorySeparatorChar, folderA.ToUpperInvariant(), inside, tempFolderPath })
            {
                System.Action start = () => runs.Start(Operation.Hash, new[] { folderB, folder }, false, (reporter, token) => { });
                start.Should().Throw<InvalidOperationException>().WithMessage($"The Rename run #{running.Id} is working on {folderA}. Wait until it finishes, or stop it.", folder);
            }
            runs.GetAll().Should().HaveCount(1, "a refused run isn't kept");

            // A folder next to it is fine, even with a name that starts the same
            var next = runs.Start(Operation.Hash, new[] { folderA + "2" }, false, (reporter, token) => { });
            next.Task.Wait(wait).Should().BeTrue();

            // Once the run has finished, its folder is free again
            finishNow.Set();
            running.Task.Wait(wait).Should().BeTrue();
            var after = runs.Start(Operation.Hash, new[] { inside }, false, (reporter, token) => { });
            after.Task.Wait(wait).Should().BeTrue();
            after.Reporter.Read().Result.Should().Be(RunResult.Succeeded);
        }

        // A run's work that goes on until the run is stopped
        private static readonly System.Action<IReporter, CancellationToken> waitForStop = (reporter, token) =>
        {
            token.WaitHandle.WaitOne(wait);
            token.ThrowIfCancellationRequested();
        };

        [Test]
        public void StopAllStopsTheRunningRunsAndNewOnesCanStart()
        {
            // The running runs stop as with their Stop button, a finished one isn't touched
            var runs = new Runs();
            var finished = runs.Start(Operation.Hash, new[] { Path.Combine(tempFolderPath, "C") }, false, (reporter, token) => reporter.Success("Done"));
            finished.Task.Wait(wait).Should().BeTrue();
            var a = runs.Start(Operation.Resize, new[] { folderA }, false, waitForStop);
            var b = runs.Start(Operation.Verify, new[] { folderB }, false, waitForStop);

            runs.StopAll().Should().BeEquivalentTo(new[] { a, b });
            System.Threading.Tasks.Task.WaitAll(new[] { a.Task, b.Task }, wait).Should().BeTrue();
            a.Reporter.Result.Should().Be(RunResult.Stopped);
            b.Reporter.Result.Should().Be(RunResult.Stopped);
            finished.Reporter.Result.Should().Be(RunResult.Succeeded);

            // Unlike at a shutdown, a new run can start afterwards, even on a stopped run's folder
            var next = runs.Start(Operation.Hash, new[] { folderA }, false, (reporter, token) => reporter.Success("Done"));
            next.Task.Wait(wait).Should().BeTrue();
            next.Reporter.Result.Should().Be(RunResult.Succeeded);
            runs.StopAll().Should().BeEmpty("nothing runs");
            runs.GetAll().Should().HaveCount(4);
        }

        [Test]
        public void StopForShutdownStopsTheRunningRunsAndNoNewOneStarts()
        {
            // When the web shuts down: the running runs stop as with their Stop button, a finished one isn't touched
            var runs = new Runs();
            var finished = runs.Start(Operation.Hash, new[] { Path.Combine(tempFolderPath, "C") }, false, (reporter, token) => reporter.Success("Done"));
            finished.Task.Wait(wait).Should().BeTrue();
            var a = runs.Start(Operation.Resize, new[] { folderA }, false, waitForStop);
            var b = runs.Start(Operation.Verify, new[] { folderB }, false, waitForStop);

            var stopping = runs.StopForShutdown();
            stopping.Should().BeEquivalentTo(new[] { a, b });
            System.Threading.Tasks.Task.WaitAll(new[] { a.Task, b.Task }, wait).Should().BeTrue();
            a.Reporter.Result.Should().Be(RunResult.Stopped);
            b.Reporter.Result.Should().Be(RunResult.Stopped);
            finished.Reporter.Result.Should().Be(RunResult.Succeeded);

            System.Action start = () => runs.Start(Operation.Hash, new[] { Path.Combine(tempFolderPath, "D") }, false, (reporter, token) => { });
            start.Should().Throw<InvalidOperationException>().WithMessage("The web is shutting down, so no new run can start.");
            runs.GetAll().Should().HaveCount(3);
        }

        [Test]
        public void RemoveAllFinishedKeepsTheRunningOnes()
        {
            var runs = new Runs();
            var succeeded = runs.Start(Operation.Hash, new[] { Path.Combine(tempFolderPath, "C") }, false, (reporter, token) => reporter.Success("Done"));
            var failed = runs.Start(Operation.Hash, new[] { Path.Combine(tempFolderPath, "D") }, false, (reporter, token) => throw new IOException("The disk is full."));
            System.Threading.Tasks.Task.WaitAll(new[] { succeeded.Task, failed.Task }, wait).Should().BeTrue();
            var running = runs.Start(Operation.Resize, new[] { folderA }, false, waitForStop);

            runs.RemoveAllFinished().Should().Be(2);
            runs.GetAll().Should().Equal(running);
            runs.RemoveAllFinished().Should().Be(0, "a running run stays");

            running.Stop();
            running.Task.Wait(wait).Should().BeTrue();
            runs.RemoveAllFinished().Should().Be(1);
            runs.GetAll().Should().BeEmpty();
        }

        [Test]
        public void OnlyAFinishedRunCanBeRemoved()
        {
            var runs = new Runs();
            using var finishNow = new ManualResetEventSlim();
            var run = runs.Start(Operation.Cleanup, new[] { folderA }, true, (reporter, token) => finishNow.Wait(wait));
            run.ShowVerbose.Should().BeTrue();
            runs.Get(run.Id).Should().BeSameAs(run);

            runs.Remove(run.Id).Should().BeFalse("it's still running");
            runs.GetAll().Should().Equal(run);

            finishNow.Set();
            run.Task.Wait(wait).Should().BeTrue();
            runs.Remove(run.Id).Should().BeTrue();
            runs.GetAll().Should().BeEmpty();
            runs.Get(run.Id).Should().BeNull();
        }
    }
}
