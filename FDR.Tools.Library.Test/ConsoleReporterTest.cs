using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using AwesomeAssertions;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class ConsoleReporterTest
    {
        private StringWriter output = null!;
        private TextWriter originalOutput = null!;

        [SetUp]
        public void SetUp()
        {
            output = new StringWriter();
            originalOutput = Console.Out;
            Console.SetOut(output);
        }

        [TearDown]
        public void TearDown()
        {
            Console.SetOut(originalOutput);
        }

        [Test]
        public void ColorsAreTheOnesFdrAlwaysUsed()
        {
            ConsoleReporter.ColorOf(MessageType.Title).Should().Be(ConsoleColor.White);
            ConsoleReporter.ColorOf(MessageType.Info).Should().Be(ConsoleColor.White);
            ConsoleReporter.ColorOf(MessageType.Status).Should().Be(ConsoleColor.Gray);
            ConsoleReporter.ColorOf(MessageType.Detail).Should().Be(ConsoleColor.DarkGray);
            ConsoleReporter.ColorOf(MessageType.Success).Should().Be(ConsoleColor.Green);
            ConsoleReporter.ColorOf(MessageType.Warning).Should().Be(ConsoleColor.Yellow);
            ConsoleReporter.ColorOf(MessageType.Error).Should().Be(ConsoleColor.Red);
            ConsoleReporter.ColorOf(MessageType.Verbose).Should().Be(ConsoleColor.Gray);
        }

        [Test]
        public void VerboseDetailsOnlyWithVerbose()
        {
            var reporter = new ConsoleReporter();
            reporter.Verbose("hidden");
            output.ToString().Should().BeEmpty("without -verbose the details aren't shown");

            reporter.ShowVerbose = true;
            reporter.Verbose("Copying a to b");
            output.ToString().Should().Be("    Copying a to b" + Environment.NewLine, "indented, so they stand apart");
        }

        [Test]
        public void ReportWritesALine()
        {
            new ConsoleReporter().Error("Something went wrong");

            output.ToString().Should().Be("Something went wrong" + Environment.NewLine);
        }

        [Test]
        public void ErrorsAreCountedForTheExitCode()
        {
            // Only the errors, as the web counts them; a warning or a verbose detail isn't one
            var reporter = new ConsoleReporter();
            reporter.Warning("warning");
            reporter.Verbose("detail");
            reporter.Errors.Should().Be(0);

            reporter.Error("first");
            reporter.Error("second", TimeSpan.FromSeconds(1));
            reporter.Errors.Should().Be(2);
        }

        [Test]
        public void ReportWritesTheDurationAfterTheText()
        {
            // As the operations' summary lines always looked on the console
            var reporter = new ConsoleReporter();
            reporter.Success("Cleanup succeeded.", TimeSpan.FromMilliseconds(65));
            reporter.Warning("Renaming succeeded with 1 warnings.", TimeSpan.FromSeconds(754.4));

            output.ToString().Should().Be("Cleanup succeeded. (65ms)" + Environment.NewLine + "Renaming succeeded with 1 warnings. (12m 34s)" + Environment.NewLine);
        }

        [Test]
        public void EachNamedMethodReportsItsType()
        {
            var reporter = new RecordingReporter();
            reporter.Title("title");
            reporter.Info("info");
            reporter.Status("status");
            reporter.Detail("detail");
            reporter.Success("success");
            reporter.Warning("warning");
            reporter.Error("error");
            reporter.Verbose("verbose");

            reporter.Messages.Should().Equal(
                (MessageType.Title, "title"), (MessageType.Info, "info"), (MessageType.Status, "status"), (MessageType.Detail, "detail"),
                (MessageType.Success, "success"), (MessageType.Warning, "warning"), (MessageType.Error, "error"), (MessageType.Verbose, "verbose"));
        }

        [Test]
        public void ProgressWritesTheCountsWhenThePercentGrows()
        {
            var reporter = new ConsoleReporter();
            reporter.Progress(0, 300);
            reporter.Progress(3, 300);
            reporter.Progress(4, 300);      // still 1%
            reporter.Progress(30, 300);
            reporter.Progress(29, 300);     // a thread reporting late
            reporter.Progress(0, 5);        // a new loop

            var text = output.ToString();
            text.Split('\r', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).Should().Equal("0 / 300 = 0%", "3 / 300 = 1%", "30 / 300 = 10%", "0 / 5 = 0%");
            text.Should().NotContain(Environment.NewLine, "the progress overwrites its own line");
        }

        [Test]
        public void ProgressIsWrittenEverySecondWhileThePercentStays()
        {
            // 4 files a second, of 1000: a percent takes 2.5 seconds, so the counts are written every second in between,
            // but not for every file
            var clock = new ManualClock();
            var reporter = new ConsoleReporter(clock);
            for (int done = 0; done <= 30; done++)
            {
                reporter.Progress(done, 1000);
                clock.Advance(0.25);
            }

            output.ToString().Split('\r', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).Should().Equal(
                "0 / 1000 = 0%", "4 / 1000 = 0%", "8 / 1000 = 0%", "10 / 1000 = 1%", "14 / 1000 = 1%", "18 / 1000 = 1%", "20 / 1000 = 2%",
                "24 / 1000 = 2%", "28 / 1000 = 2%", "30 / 1000 = 3%");
        }

        [Test]
        public void ProgressIsWrittenAgainOnlyWithMoreDone()
        {
            // A large file keeps the counts still, so the same line isn't written again, and a thread that reports late
            // doesn't move it back
            var clock = new ManualClock();
            var reporter = new ConsoleReporter(clock);
            reporter.Progress(0, 1000);
            clock.Advance(60);
            reporter.Progress(4, 1000);
            clock.Advance(60);
            reporter.Progress(4, 1000);
            reporter.Progress(3, 1000);
            reporter.Progress(5, 1000);

            output.ToString().Split('\r', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).Should().Equal("0 / 1000 = 0%", "4 / 1000 = 0%", "5 / 1000 = 0%");
        }

        [Test]
        public void WhatComesAfterTheProgressCoversIt()
        {
            // The next progress line and a message after it start on the line, and both are shorter than what they overwrite
            var reporter = new ConsoleReporter();
            reporter.Progress(30, 300);
            reporter.Progress(0, 5);
            reporter.Info("Done");

            output.ToString().Should().Be("    30 / 300 = 10%\r" + "    0 / 5 = 0%    \r" + "Done          " + Environment.NewLine);
        }

        [Test]
        public void NameChangesAreLinesWithTheNewNamesInAColumn()
        {
            // At the normal level, without -verbose; the first line covers the longer progress line it's written over
            var reporter = new ConsoleReporter();
            reporter.Progress(30, 300);
            reporter.NameChanges(new[] { new NameChange("a.pri", "1.pri"), new NameChange("bb.pri", "2.pri") });

            output.ToString().Should().Be("    30 / 300 = 10%\r"
                + "a.pri  -> 1.pri   " + Environment.NewLine
                + "bb.pri -> 2.pri" + Environment.NewLine);
        }

        [Test]
        public void NoProgressWhenTheOutputGoesToAFile()
        {
            // Sent to a file (> list.txt), the progress would land between the lines, as nothing overwrites it there
            var reporter = new ConsoleReporter() { ShowProgress = false };
            reporter.Progress(0, 300);
            reporter.Progress(30, 300);
            reporter.Info("Done");

            output.ToString().Should().Be("Done" + Environment.NewLine);
        }

        [Test]
        public void ProgressPercentIsRoundedDown()
        {
            // As the operations computed it before they reported the counts
            ProgressPercent.Of(0, 300).Should().Be(0);
            ProgressPercent.Of(2, 300).Should().Be(0);
            ProgressPercent.Of(120, 300).Should().Be(40);
            ProgressPercent.Of(299, 300).Should().Be(99);
            ProgressPercent.Of(300, 300).Should().Be(100);
            ProgressPercent.Of(0, 0).Should().Be(0, "nothing to do");
        }

        [Test]
        public void StepEndsWithItsResultAndTheTime()
        {
            var reporter = new ConsoleReporter();
            int copied = 0;
            using (reporter.Step("Copying 2 files", () => $"Copied {copied} files"))
                copied = 2;
            using (reporter.Step("Ordering", () => "Ordered in {time}"))
            {
            }

            var lines = output.ToString().Split(Environment.NewLine).Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            lines.Should().HaveCount(4);
            lines[0].Should().Be("Copying 2 files");
            lines[1].Should().MatchRegex(@"^Copied 2 files \(\d+ms\)$");
            lines[2].Should().Be("Ordering");
            lines[3].Should().MatchRegex(@"^Ordered in \d+ms$");
        }

        [Test]
        public void StepsInAFileAreOnlyTheirLines()
        {
            // Without the progress (output into a file) nothing is overwritten, so no spaces to cover a line, and no line breaks
            // without a new line, which an editor shows as empty lines
            var reporter = new ConsoleReporter() { ShowProgress = false };
            using (reporter.Step("Ordering", () => "Ordered in {time}"))
            {
            }
            reporter.Info("Done");

            output.ToString().Should().MatchRegex(@"^Ordering\r?\nOrdered in \d+ms\r?\nDone\r?\n$");
        }

        [Test]
        public void AStepsEndGoesOnItsStartLineOnlyWhenNothingCameBetween()
        {
            // The start took the row above the cursor (row 10 after it): the end goes there
            ConsoleReporter.StartLineRow(5, 5, 10, 10, 0, 40, 120).Should().Be(9);
            // At the bottom of the window the cursor's row stays the same however many lines come: the line count tells
            ConsoleReporter.StartLineRow(5, 5, 29, 29, 0, 40, 120).Should().Be(28, "nothing came after the start at the bottom row");
            ConsoleReporter.StartLineRow(5, 6, 29, 29, 0, 40, 120).Should().BeNull("a line came after the start, though the row is the same");
            ConsoleReporter.StartLineRow(5, 5, 10, 11, 0, 40, 120).Should().BeNull("the cursor moved, by something else than the reporter");
            // Only a start of one row is overwritten
            ConsoleReporter.StartLineRow(5, 5, 10, 10, 0, 120, 120).Should().Be(9, "exactly the width is still one row");
            ConsoleReporter.StartLineRow(5, 5, 10, 10, 0, 121, 120).Should().BeNull("it wrapped to a second row");
            ConsoleReporter.StartLineRow(5, 5, 10, 10, 100, 30, 120).Should().BeNull("started late in a row, it wrapped");
        }

        [Test]
        public void ChooseDoesntWaitWithoutAKeyboard()
        {
            Assume.That(Console.IsInputRedirected, "the test runner gives no keyboard");

            new ConsoleReporter().Choose("Select source:", new[] { "E:\\DCIM", "F:\\DCIM" }).Should().BeNull();
            output.ToString().Should().BeEmpty();
        }
    }
}
