using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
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
                ((string?)content["Computer"]).Should().Be(Environment.MachineName);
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
        public void TheLockIsGivenBackWhileAnotherProgramReadsIt()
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
        public void TheLockIsGivenBackAtOnceWhileAWaitingSaveReadsIt()
        {
            var configLock = ConfigLock.Take(ConfigPath, Long);
            using var reading = ConfigLock.OpenForReading(LockPath);
            var watch = Stopwatch.StartNew();

            configLock.Dispose();

            watch.Elapsed.Should().BeLessThan(TimeSpan.FromMilliseconds(500));
            File.Exists(LockPath).Should().BeFalse();
        }

        [Test]
        public void ALockBeingDeletedIsTakenOnceItsGone()
        {
            if (!OperatingSystem.IsWindows()) Assert.Ignore("Only Windows refuses to open a file being deleted");
            File.WriteAllText(LockPath, """{ "Computer": "another computer", "ProcessId": 1, "Id": "other" }""");
            using var deleting = BeingDeleted(LockPath);

            var taking = Task.Run(() => ConfigLock.Take(ConfigPath, Long));
            taking.Wait(TimeSpan.FromMilliseconds(300)).Should().BeFalse();
            deleting.Dispose();

            taking.Wait(TimeSpan.FromSeconds(5)).Should().BeTrue();
            taking.Result.IsStillOwn().Should().BeTrue();
            taking.Result.Dispose();
        }

        [Test]
        public void ALockBeingDeletedIsntOwnOnceItsGone()
        {
            // Another save deleting it, e.g. as a leftover
            if (!OperatingSystem.IsWindows()) Assert.Ignore("Only Windows refuses to open a file being deleted");
            var configLock = ConfigLock.Take(ConfigPath, Long);
            using var deleting = BeingDeleted(LockPath);

            var asking = Task.Run(configLock.IsStillOwn);
            asking.Wait(TimeSpan.FromMilliseconds(300)).Should().BeFalse();
            deleting.Dispose();

            asking.Wait(TimeSpan.FromSeconds(5)).Should().BeTrue();
            asking.Result.Should().BeFalse();
        }

        // Asking whether the lock is there can be answered from a share's cache, which can still say "not found"
        [Test]
        public void ALockThatsThereIsToldByTheErrorOfCreatingIt()
        {
            if (!OperatingSystem.IsWindows()) Assert.Ignore("Told by the error on Windows only; elsewhere it's asked");
            File.WriteAllText(LockPath, "another save's");

            var there = Assert.Throws<IOException>(() => new FileStream(LockPath, FileMode.CreateNew).Dispose())!;
            var noFolder = Assert.Throws<DirectoryNotFoundException>(() => new FileStream(Path.Combine(tempFolderPath, "missing", "configurations.json.lock"), FileMode.CreateNew).Dispose())!;

            ConfigLock.IsFileExistsError(there).Should().BeTrue();
            ConfigLock.IsFileExistsError(noFolder).Should().BeFalse();
        }

        [Test]
        public void ALockThatCantBeOpenedForAWhileIsAnError()
        {
            if (!OperatingSystem.IsWindows()) Assert.Ignore("Only Windows refuses to open a file being deleted");
            File.WriteAllText(LockPath, """{ "Computer": "another computer", "ProcessId": 1, "Id": "other" }""");
            using var deleting = BeingDeleted(LockPath);
            var watch = Stopwatch.StartNew();

            var taking = Task.Run(() => ConfigLock.Take(ConfigPath, Long));

            Assert.Throws<AggregateException>(() => taking.Wait(TimeSpan.FromSeconds(10)))!.InnerException.Should().BeOfType<UnauthorizedAccessException>();
            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10));
        }

        // Marks the file for deletion, which Windows does once the handle is closed, saying until then that access is denied
        private static SafeFileHandle BeingDeleted(string path)
        {
            var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.DeleteOnClose);
            byte delete = 1;
            if (!SetFileInformationByHandle(handle, FileDispositionInfo, ref delete, sizeof(byte))) throw new Win32Exception();
            return handle;
        }

        private const int FileDispositionInfo = 4;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle file, int informationClass, ref byte information, int size);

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

        private static void WriteLockOfThisProcess(string lockPath, TimeSpan startedOff)
        {
            using var process = Process.GetCurrentProcess();
            File.WriteAllText(lockPath, new JObject() { ["Computer"] = Environment.MachineName, ["ProcessId"] = Environment.ProcessId, ["ProcessStarted"] = process.StartTime.ToUniversalTime() + startedOff, ["Id"] = "other" }.ToString());
        }

        [TestCase(-1500)]
        [TestCase(1500)]
        [TestCase(-24 * 60 * 60 * 1000)]
        public void ALeftoverWhoseProcessIdIsUsedAgainIsTakenOverAtOnce(int startedOffMilliseconds)
        {
            // The id is this process's now, but the lock's process started more than a second before or after
            WriteLockOfThisProcess(LockPath, TimeSpan.FromMilliseconds(startedOffMilliseconds));
            var watch = Stopwatch.StartNew();

            using var configLock = ConfigLock.Take(ConfigPath, Long);

            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
        }

        [TestCase(-5)]
        [TestCase(5)]
        [TestCase(-900)]
        [TestCase(900)]
        public void ALockOfAProcessStillRunningIsntTakenOverAtOnceThoughItsStartTimeIsReadALittleOff(int startedOffMilliseconds)
        {
            // On Linux another program reads a process's start time a few milliseconds off the one the process itself reads
            WriteLockOfThisProcess(LockPath, TimeSpan.FromMilliseconds(startedOffMilliseconds));
            var watch = Stopwatch.StartNew();

            using var configLock = ConfigLock.Take(ConfigPath, TimeSpan.FromSeconds(1));

            watch.Elapsed.Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(1), "it's taken over only as a leftover that has stood for the leftover age");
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
