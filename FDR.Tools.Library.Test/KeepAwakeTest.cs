using System;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    // The requests are real ones of this process, so the counts are taken relative to the ones held before
    [TestFixture]
    public class KeepAwakeTest
    {
        [SetUp]
        public void OnWindowsOnly()
        {
            if (!OperatingSystem.IsWindows()) Assert.Ignore("Only Windows is kept awake; elsewhere there's nothing to hold");
        }

        [Test]
        public void AWorkKeepsTheComputerAwakeUntilItEnds()
        {
            var before = KeepAwake.Held;
            using (var request = KeepAwake.While("A test is running"))
            {
                KeepAwake.Held.Should().Be(before + 1);
                request.Description.Should().Be("The computer won't go to sleep on its own until the run ends; on battery only 5 minutes later than usual.");
            }
            KeepAwake.Held.Should().Be(before);
        }

        [Test]
        public void TwoWorksKeepItAwakeEachUntilItsOwnEnd()
        {
            var before = KeepAwake.Held;
            var first = KeepAwake.While("The first test is running");
            var second = KeepAwake.While("The second test is running");
            KeepAwake.Held.Should().Be(before + 2);

            first.Dispose();
            KeepAwake.Held.Should().Be(before + 1);
            first.Dispose();
            KeepAwake.Held.Should().Be(before + 1, "ending a work twice ends only its own request");
            second.Dispose();
            KeepAwake.Held.Should().Be(before);
        }

        [Test]
        public void WhileWaitingForAnAnswerTheComputerMaySleep()
        {
            var before = KeepAwake.Held;
            using var request = KeepAwake.While("A test is running");
            KeepAwake.Request started;
            using (KeepAwake.Paused())
            {
                KeepAwake.Held.Should().Be(0, "nothing of this process keeps it awake while it waits");
                using (KeepAwake.Paused())
                    KeepAwake.Held.Should().Be(0);
                KeepAwake.Held.Should().Be(0, "the outer wait goes on");

                started = KeepAwake.While("A test started while waiting");
                KeepAwake.Held.Should().Be(0, "a work started meanwhile holds it only after the wait");
            }
            KeepAwake.Held.Should().Be(before + 2);
            started.Dispose();
            KeepAwake.Held.Should().Be(before + 1);
        }
    }
}
