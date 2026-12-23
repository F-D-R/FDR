using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class MemoryReporterTest : TempFolderTestBase
    {
        [Test]
        public void KeepsMessagesAndStepsInOrder()
        {
            var memory = new MemoryReporter();
            memory.Info("Renaming files");
            using (memory.Step("Loading files...", () => "Loaded 2 files"))
            {
                memory.Verbose("A detail");
                using (memory.Step("Ordering...", () => "Ordered in {time}.", MessageType.Status)) { }
            }
            memory.Success("Done");

            var entries = memory.Read().Entries;
            entries.Select(e => e.Index).Should().Equal(Enumerable.Range(0, 7));
            entries.Select(e => e.EntryType).Should().Equal(ReportEntryType.Message, ReportEntryType.StepStart, ReportEntryType.Message, ReportEntryType.StepStart, ReportEntryType.StepEnd, ReportEntryType.StepEnd, ReportEntryType.Message);
            entries.Select(e => e.MessageType).Should().Equal(MessageType.Info, MessageType.Detail, MessageType.Verbose, MessageType.Status, MessageType.Status, MessageType.Detail, MessageType.Success);

            // A step's end refers to its start, and has the time either in its text (in place of "{time}") or on its own
            entries[4].StepStartIndex.Should().Be(3);
            entries[4].Text.Should().MatchRegex(@"^Ordered in \d+\w+\.$");
            entries[4].Duration.Should().BeNull();
            entries[5].StepStartIndex.Should().Be(1);
            entries[5].Text.Should().Be("Loaded 2 files");
            entries[5].Duration.Should().MatchRegex(@"^\d+\w+$");
            entries.Where(e => e.EntryType != ReportEntryType.StepEnd).Should().OnlyContain(e => e.StepStartIndex == null && e.Duration == null);
        }

        [Test]
        public void KeepsNameChangesAsOneEntryForATable()
        {
            var memory = new MemoryReporter();
            var changes = new[] { new NameChange("a.pri", "000101_01.pri"), new NameChange("bb.pri", "000101_02.pri") };
            memory.NameChanges(changes);
            memory.NameChanges(Array.Empty<NameChange>());

            var entry = memory.Read().Entries.Should().ContainSingle("an empty list has no entry").Subject;
            (entry.EntryType, entry.MessageType).Should().Be((ReportEntryType.NameChanges, MessageType.Info));
            entry.NameChanges.Should().Equal(changes);
            entry.Text.Should().Be("a.pri -> 000101_01.pri" + Environment.NewLine + "bb.pri -> 000101_02.pri");
        }

        [Test]
        public void KeepsAMessagesDurationApartFromItsText()
        {
            // An operation's summary line: the web shows the time on the right, like a step's
            var memory = new MemoryReporter();
            memory.Success("Cleanup succeeded.", TimeSpan.FromMilliseconds(65));

            memory.Read().Entries.Should().ContainSingle().Which.Should().Match<ReportEntry>(e => e.Text == "Cleanup succeeded." && e.Duration == "65ms" && e.StepStartIndex == null);
        }

        [Test]
        public void ReadsOnlyTheNewLines()
        {
            var memory = new MemoryReporter();
            memory.Info("First");
            var first = memory.Read();
            first.Entries.Select(e => e.Text).Should().Equal("First");
            first.Result.Should().Be(RunResult.Running);

            memory.Info("Second");
            memory.Read(first.Entries.Count).Entries.Select(e => e.Text).Should().Equal("Second");
            memory.Read(10).Entries.Should().BeEmpty();
            memory.Read(-1).Entries.Should().HaveCount(2);

            // A snapshot doesn't change when more is reported
            first.Entries.Should().HaveCount(1);
        }

        [Test]
        public void ProgressBelongsToTheRunningStep()
        {
            // The clock stands still here, so the times are 0 and there's no estimate
            var memory = new MemoryReporter(new ManualClock());
            memory.Read().Progress.Should().BeNull();
            memory.Progress(120, 300);
            memory.Read().Progress.Should().Be(new ReportProgress(120, 300), "the counts and the percent of them");
            memory.Read().Progress!.Percent.Should().Be(40);

            var step = memory.Step("Copying...", () => "Copied");
            memory.Read().Progress.Should().BeNull("a new step starts without the previous progress");
            memory.Progress(7, 10);
            memory.Read().Progress.Should().Be(new ReportProgress(7, 10));
            step.Dispose();
            memory.Read().Progress.Should().BeNull("the finished step's progress is over");

            memory.Progress(1, 10);
            memory.Finish();
            memory.Read().Progress.Should().BeNull();
        }

        [Test]
        public void ProgressTimesItsLoopAndEstimatesTheRest()
        {
            var clock = new ManualClock();
            var memory = new MemoryReporter(clock);

            // The time runs from the bar's start from 0; no estimate before 5 seconds
            memory.Progress(0, 100);
            clock.Advance(4);
            memory.Progress(10, 100);
            memory.Read().Progress.Should().Be(new ReportProgress(10, 100, TimeSpan.FromSeconds(4), null));

            // Then the rest at the speed so far: 20 in 6 seconds, so 80 more take 24
            clock.Advance(2);
            memory.Progress(20, 100);
            memory.Read().Progress.Should().Be(new ReportProgress(20, 100, TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(24)));

            // While the count waits (e.g. for the next batch of files), the time goes on, and the wait counts in the speed, so the
            // estimate grows: 20 in 8 seconds, so 80 more take 32
            clock.Advance(2);
            memory.Read().Progress.Should().Be(new ReportProgress(20, 100, TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(32)));

            // While the files go steadily, it counts down: 25 in 10 seconds, so 75 more take 30
            clock.Advance(2);
            memory.Progress(25, 100);
            memory.Read().Progress.Should().Be(new ReportProgress(25, 100, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30)));

            // A step in between doesn't end the loop, as an import counts every day's copies in one bar: 30 in 12 seconds, so
            // 70 more take 28
            using (memory.Step("Copying...", () => "Copied"))
            {
                clock.Advance(2);
                memory.Progress(30, 100);
                memory.Read().Progress.Should().Be(new ReportProgress(30, 100, TimeSpan.FromSeconds(12), TimeSpan.FromSeconds(28)));
            }

            // A new loop starts from 0, or with another total, from the count it starts with
            memory.Progress(0, 100);
            memory.Read().Progress!.Elapsed.Should().Be(TimeSpan.Zero);
            clock.Advance(10);
            memory.Progress(5, 50);
            clock.Advance(10);
            memory.Progress(10, 50);
            memory.Read().Progress.Should().Be(new ReportProgress(10, 50, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(80)), "5 in 10 seconds since the 50 started, so 40 more take 80");
        }

        // Counts the files a second for so many seconds
        private static void Go(MemoryReporter memory, ManualClock clock, int total, ref int done, int seconds, int files)
        {
            for (var second = 0; second < seconds; second++)
            {
                clock.Advance(1);
                memory.Progress(done += files, total);
            }
        }

        [Test]
        public void TheEstimateFollowsTheSpeedOfTheLastMinute()
        {
            // As in a run that goes on after a stop: what's done already is only looked at, then the slow work starts
            var clock = new ManualClock();
            var memory = new MemoryReporter(clock);
            var done = 0;
            memory.Progress(0, 20_000);

            Go(memory, clock, 20_000, ref done, 600, 30);
            memory.Read().Progress!.Remaining.Should().Be(TimeSpan.FromSeconds(67), "2,000 more at 30 a second");

            Go(memory, clock, 20_000, ref done, 35, 3);
            memory.Read().Progress!.Remaining.Should().Be(TimeSpan.FromSeconds(133), "1,895 more at 14.25 a second, 25 seconds at 30 and 35 at 3");

            Go(memory, clock, 20_000, ref done, 25, 3);
            memory.Read().Progress!.Remaining.Should().Be(TimeSpan.FromSeconds(607), "1,820 more at 3 a second");
            memory.Read().Progress!.Elapsed.Should().Be(TimeSpan.FromSeconds(660), "the time is still the whole bar's");
        }

        [Test]
        public void TheEstimateOfSlowFilesFollowsTheLastHundred()
        {
            // Two videos in the last minute wouldn't tell the speed
            var clock = new ManualClock();
            var memory = new MemoryReporter(clock);
            memory.Progress(0, 300);
            for (var done = 1; done <= 175; done++)
            {
                clock.Advance(done <= 150 ? 10 : 30);
                memory.Progress(done, 300);
            }

            memory.Read().Progress!.Remaining.Should().Be(TimeSpan.FromSeconds(1875), "75 files of 10 seconds and 25 of 30 are 15 seconds a file, for 125 more");
        }

        [Test]
        public void AWaitCountsInTheEstimateLaterToo()
        {
            var clock = new ManualClock();
            var memory = new MemoryReporter(clock);
            var done = 0;
            memory.Progress(0, 10_000);
            Go(memory, clock, 10_000, ref done, 600, 10);
            memory.Read().Progress!.Remaining.Should().Be(TimeSpan.FromSeconds(400));

            clock.Advance(30);
            memory.Read().Progress!.Remaining.Should().Be(TimeSpan.FromSeconds(600), "600 files in the minute before the wait and its half minute, for 4,000 more");
            clock.Advance(30);
            memory.Read().Progress!.Remaining.Should().Be(TimeSpan.FromSeconds(800), "it grows as long as the wait lasts");

            // A minute after it the wait is forgotten
            Go(memory, clock, 10_000, ref done, 62, 10);
            memory.Read().Progress!.Remaining.Should().Be(TimeSpan.FromSeconds(338));
        }

        [Test]
        public void ANewLoopForgetsTheSpeedOfTheOneBefore()
        {
            var clock = new ManualClock();
            var memory = new MemoryReporter(clock);
            var done = 0;
            memory.Progress(0, 1000);
            Go(memory, clock, 1000, ref done, 90, 10);

            done = 0;
            memory.Progress(0, 1000);
            Go(memory, clock, 1000, ref done, 10, 2);

            memory.Read().Progress!.Remaining.Should().Be(TimeSpan.FromSeconds(490), "980 more at 2 a second");
        }

        [Test]
        public void TheEstimateIsRoundedUpAndNeedsSomethingDone()
        {
            static TimeSpan? Remaining(int done, int total, int startDone, double seconds)
            {
                var time = new ProgressTime(startDone);
                time.Add(TimeSpan.FromSeconds(seconds), done);
                return time.Remaining(total, TimeSpan.FromSeconds(seconds));
            }
            Remaining(3, 10, 0, 10).Should().Be(TimeSpan.FromSeconds(24), "7 more at 3 in 10 seconds take 23.3, shown as 24, so it never shows 0 while some are left");
            Remaining(8, 10, 3, 10).Should().Be(TimeSpan.FromSeconds(4), "5 since the bar started from 3, so 2 more take 4");
            Remaining(0, 10, 0, 60).Should().BeNull("nothing done yet tells no speed");
            Remaining(5, 10, 0, 4.9).Should().BeNull("too early");
            Remaining(10, 10, 0, 30).Should().Be(TimeSpan.Zero);
        }

        [Test]
        public void ResultFollowsTheWarningsAndErrors()
        {
            static RunResult Finished(System.Action<MemoryReporter> report)
            {
                var memory = new MemoryReporter();
                report(memory);
                memory.Finish();
                return memory.Read().Result;
            }

            Finished(r => r.Info("Fine")).Should().Be(RunResult.Succeeded);
            Finished(r => r.Warning("Skipped a file")).Should().Be(RunResult.SucceededWithWarnings);
            Finished(r => { r.Warning("Skipped a file"); r.Error("Invalid image"); }).Should().Be(RunResult.FinishedWithErrors);
        }

        [Test]
        public void CountsTheWarningsAndErrorsWhileItRuns()
        {
            // The web shows them on a running run's row
            var memory = new MemoryReporter();
            memory.Warning("Skipped a file");
            memory.Info("Fine");
            memory.Error("Invalid image");
            memory.Warning("Skipped another file");

            memory.Warnings.Should().Be(2);
            memory.Errors.Should().Be(1);
            var report = memory.Read();
            report.Result.Should().Be(RunResult.Running);
            (report.Warnings, report.Errors).Should().Be((2, 1));
            var newLines = memory.Read(4);
            newLines.Entries.Should().BeEmpty();
            (newLines.Warnings, newLines.Errors).Should().Be((2, 1), "the counts are the whole run's, not only the new lines'");
        }

        [Test]
        public void StoppedRunEndsWithAWarning()
        {
            // The step that was running when the run stopped has no end
            var memory = new MemoryReporter();
            memory.Step("Renaming 10 files...", () => "Renamed 10 files.");
            memory.Finish(new OperationCanceledException("Rename cancelled! 4 files were renamed so far."));

            var report = memory.Read();
            report.Result.Should().Be(RunResult.Stopped);
            report.Entries.Select(e => (e.EntryType, e.MessageType, e.Text)).Should().Equal(
                (ReportEntryType.StepStart, MessageType.Detail, "Renaming 10 files..."),
                (ReportEntryType.Message, MessageType.Warning, "Rename cancelled! 4 files were renamed so far."));
        }

        [Test]
        public void FailedRunReportsTheErrorsAndTheStackTrace()
        {
            var memory = new MemoryReporter();
            memory.Finish(new IOException("The disk is full."));
            var report = memory.Read();
            report.Result.Should().Be(RunResult.Failed);
            report.Entries.Should().HaveCount(2);
            report.Entries[0].Should().Match<ReportEntry>(e => e.MessageType == MessageType.Error && e.Text == "Error: The disk is full.");
            report.Entries[1].Should().Match<ReportEntry>(e => e.MessageType == MessageType.Verbose && e.Text.StartsWith("System.IO.IOException: The disk is full."));

            // Each exception of a parallel loop on its own line
            memory = new MemoryReporter();
            memory.Finish(new AggregateException(new IOException("First"), new IOException("Second")));
            memory.Read().Result.Should().Be(RunResult.Failed);
            memory.Read().Entries.Where(e => e.MessageType == MessageType.Error).Select(e => e.Text).Should().Equal("Error: First", "Error: Second");
        }

        [Test]
        public void FinishesOnlyOnce()
        {
            var memory = new MemoryReporter();
            memory.Finish();
            System.Action again = () => memory.Finish(new IOException("Too late"));
            again.Should().Throw<InvalidOperationException>();
            memory.Read().Entries.Should().BeEmpty("nothing is reported by the second call");
            memory.Read().Result.Should().Be(RunResult.Succeeded);
        }

        [Test]
        public void QuestionsCantBeAnswered()
        {
            var memory = new MemoryReporter();
            memory.Choose("Which import configuration?", new[] { "First", "Second" }).Should().BeNull();
            memory.Read().Entries.Select(e => e.Text).Should().Equal("Which import configuration?");
        }

        [Test]
        public void KeepsWhatParallelThreadsReport()
        {
            var memory = new MemoryReporter();
            Parallel.For(0, 1000, i => memory.Verbose(i.ToString()));

            var entries = memory.Read().Entries;
            entries.Select(e => e.Index).Should().Equal(Enumerable.Range(0, 1000));
            entries.Select(e => int.Parse(e.Text)).Should().BeEquivalentTo(Enumerable.Range(0, 1000));
        }

        [Test]
        public void KeepsARealRun()
        {
            files.Add(tempFolderPath, "1.pri", tempFolderPath, "1_x.pri", new DateTime(2000, 1, 1, 0, 0, 1));
            files.Add(tempFolderPath, "2.pri", tempFolderPath, "2_x.pri", new DateTime(2000, 1, 1, 0, 0, 2));
            files.CreateFiles();

            var memory = new MemoryReporter();
            new Rename(memory).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "{name}_x" }, null, false, CancellationToken.None);
            memory.Finish();

            files.Validate();
            var report = memory.Read();
            report.Result.Should().Be(RunResult.Succeeded);
            var starts = report.Entries.Where(e => e.EntryType == ReportEntryType.StepStart).Select(e => e.Index);
            report.Entries.Where(e => e.EntryType == ReportEntryType.StepEnd).Select(e => e.StepStartIndex!.Value).Should().BeEquivalentTo(starts, "every step ended");
            report.Entries.Should().Contain(e => e.MessageType == MessageType.Verbose && e.Text.StartsWith("Moving file "), "the verbose details are kept");
            report.Entries.Last().Should().Match<ReportEntry>(e => e.MessageType == MessageType.Success && e.Text.StartsWith("Renaming of 2 files"));
        }
    }
}
