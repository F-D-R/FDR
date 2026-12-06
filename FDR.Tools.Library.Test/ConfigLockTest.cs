using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using AwesomeAssertions;
using Newtonsoft.Json.Linq;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class ConfigLockTest : TempFolderTestBase
    {
        private string ConfigPath => Path.Combine(tempFolderPath, "configurations.json");

        private string LockPath => ConfigPath + ".lock";

        private static readonly TimeSpan Long = TimeSpan.FromSeconds(30);

        // Another save's lock, written over the one there while a save or a waiting one reads it now and then: on Windows a read
        // keeps the write out for a moment, so it's tried again, as the saves do
        internal static void WriteLockOfAnotherSave(string lockPath, string content)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    File.WriteAllText(lockPath, content);
                    return;
                }
                catch (IOException) when (attempt < 40)
                {
                    Thread.Sleep(50);
                }
            }
        }

        [Test]
        public void TheLockIsAFileNamedAfterTheConfigurationsFileSayingWhoTookIt()
        {
            using (var configLock = ConfigLock.Take(ConfigPath, Long))
            {
                var content = JObject.Parse(File.ReadAllText(LockPath));
                ((string)content["Computer"]).Should().Be(Environment.MachineName);
                ((int?)content["ProcessId"]).Should().Be(Environment.ProcessId);
                content["Taken"].Should().NotBeNull();
                configLock.IsStillOwn().Should().BeTrue();
            }

            File.Exists(LockPath).Should().BeFalse();
        }

        [Test]
        public void ASecondSaveWaitsForTheFirst()
        {
            var first = ConfigLock.Take(ConfigPath, Long);
            var second = Task.Run(() => ConfigLock.Take(ConfigPath, Long));

            second.Wait(TimeSpan.FromMilliseconds(500)).Should().BeFalse("the first one holds the lock");
            first.Dispose();
            second.Wait(TimeSpan.FromSeconds(5)).Should().BeTrue();
            second.Result.IsStillOwn().Should().BeTrue();
            second.Result.Dispose();
        }

        [Test]
        public void TheLockIsGivenBackWhileAWaitingSaveReadsIt()
        {
            var configLock = ConfigLock.Take(ConfigPath, Long);
            using var reading = new FileStream(LockPath, FileMode.Open, FileAccess.Read, FileShare.Read);

            var givingBack = Task.Run(configLock.Dispose);
            Thread.Sleep(200);
            reading.Dispose();

            givingBack.Wait(TimeSpan.FromSeconds(5)).Should().BeTrue();
            File.Exists(LockPath).Should().BeFalse();
        }

        [Test]
        public void ALeftoverOfAProcessGoneOnThisComputerIsTakenOverAtOnce()
        {
            using var gone = Process.Start(new ProcessStartInfo("dotnet", "--version") { RedirectStandardOutput = true })!;
            var started = gone.StartTime.ToUniversalTime();
            gone.WaitForExit();
            File.WriteAllText(LockPath, new JObject() { ["Computer"] = Environment.MachineName, ["ProcessId"] = gone.Id, ["ProcessStarted"] = started, ["Id"] = "leftover" }.ToString());
            var watch = Stopwatch.StartNew();

            using var configLock = ConfigLock.Take(ConfigPath, Long);

            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
            configLock.IsStillOwn().Should().BeTrue();
        }

        [Test]
        public void ALeftoverWhoseProcessIdIsUsedAgainIsTakenOverAtOnce()
        {
            // The id is this process's now, but the lock's process started long before
            File.WriteAllText(LockPath, new JObject() { ["Computer"] = Environment.MachineName, ["ProcessId"] = Environment.ProcessId, ["ProcessStarted"] = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc), ["Id"] = "leftover" }.ToString());
            var watch = Stopwatch.StartNew();

            using var configLock = ConfigLock.Take(ConfigPath, Long);

            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
        }

        [Test]
        public void ALockOfAnotherComputerIsTakenOverOnceItHasStoodForTheLeftoverAge()
        {
            // Its process can't be looked at, and its clock needn't agree: the waiting save's own stopwatch counts
            File.WriteAllText(LockPath, """{ "Computer": "another computer", "ProcessId": 1, "ProcessStarted": "2000-01-01T00:00:00Z", "Taken": "2000-01-01T00:00:00Z", "Id": "other" }""");
            var watch = Stopwatch.StartNew();

            using var configLock = ConfigLock.Take(ConfigPath, TimeSpan.FromSeconds(1));

            watch.Elapsed.Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(1)).And.BeLessThan(TimeSpan.FromSeconds(5));
            configLock.IsStillOwn().Should().BeTrue();
        }

        [Test]
        public void ALockThatChangedIsWaitedForAgain()
        {
            // Another save took it over meanwhile: that's a new lock, not the leftover
            File.WriteAllText(LockPath, """{ "Computer": "another computer", "ProcessId": 1, "Id": "first" }""");
            var watch = Stopwatch.StartNew();
            var replacing = Task.Run(() =>
            {
                Thread.Sleep(700);
                WriteLockOfAnotherSave(LockPath, """{ "Computer": "another computer", "ProcessId": 2, "Id": "second" }""");
            });

            using var configLock = ConfigLock.Take(ConfigPath, TimeSpan.FromSeconds(1));

            replacing.Wait();
            watch.Elapsed.Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(1.6));
        }

        [Test]
        public void ALockTakenOverByAnotherSaveIsntOwnAnyMoreAndIsLeftToIt()
        {
            var configLock = ConfigLock.Take(ConfigPath, Long);
            File.WriteAllText(LockPath, """{ "Computer": "another computer", "ProcessId": 1, "Id": "other" }""");

            configLock.IsStillOwn().Should().BeFalse();
            configLock.Dispose();
            File.Exists(LockPath).Should().BeTrue();
        }

        [Test]
        public void TheFolderIsCreatedForTheLock()
        {
            var configPath = Path.Combine(tempFolderPath, "new", "configurations.json");

            using var configLock = ConfigLock.Take(configPath, Long);

            File.Exists(configPath + ".lock").Should().BeTrue();
        }
    }
}
