using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using AwesomeAssertions;

namespace FDR.Tools.Library.Test
{
    // The loop Hash and Verify check their files in: as many at a time as there are processors, as far as the memory they hold fits
    [TestFixture]
    public class ParallelLoopTest
    {
        // How long a file waits for the others it's meant to run together with
        private static readonly TimeSpan WaitForTheOthers = TimeSpan.FromSeconds(3);

        // Runs a loop on its own thread, so a loop that never ends fails the test instead of hanging it
        private static void RunWithin(System.Action loop)
        {
            Task.Run(loop).Wait(TimeSpan.FromSeconds(30)).Should().BeTrue("the loop has to end");
        }

        private static void RecordMost(ref long most, long now)
        {
            long seen;
            while (now > (seen = Interlocked.Read(ref most)) && Interlocked.CompareExchange(ref most, now, seen) != seen) { }
        }

        [Test]
        public void TheLoopRunsAsManyFilesAtATimeAsThereAreProcessors()
        {
            var processors = Environment.ProcessorCount;
            using var allAtOnce = new Barrier(processors);
            long running = 0;
            long mostAtOnce = 0;
            var met = 0;

            RunWithin(() => Common.ParallelForEachWithinMemory(Enumerable.Range(0, processors * 2), _ => 0, CancellationToken.None, _ => "", _ =>
            {
                RecordMost(ref mostAtOnce, Interlocked.Increment(ref running));
                if (allAtOnce.SignalAndWait(WaitForTheOthers)) Interlocked.Increment(ref met);
                Interlocked.Decrement(ref running);
            }));

            met.Should().Be(processors * 2);
            mostAtOnce.Should().Be(processors);
        }

        [Test]
        public void TheFilesRunTogetherOnlyAsFarAsTheirMemoryFits()
        {
            // 40 bytes each in 100: two at a time, though four could run
            using var twoAtOnce = new Barrier(2);
            long held = 0;
            long mostHeld = 0;
            var met = 0;

            RunWithin(() => Common.ParallelForEachWithinMemory(Enumerable.Repeat(40L, 8), 4, 100, size => size, CancellationToken.None, _ => "", size =>
            {
                RecordMost(ref mostHeld, Interlocked.Add(ref held, size));
                if (twoAtOnce.SignalAndWait(WaitForTheOthers)) Interlocked.Increment(ref met);
                Interlocked.Add(ref held, -size);
            }));

            met.Should().Be(8);
            mostHeld.Should().Be(80);
        }

        [Test]
        public void AFileLargerThanTheWholeMemoryRunsAlone()
        {
            long running = 0;
            long othersBesideTheLarge = -1;
            var finished = 0;

            RunWithin(() => Common.ParallelForEachWithinMemory(new long[] { 30, 30, 150, 30, 30 }, 4, 100, size => size, CancellationToken.None, _ => "", size =>
            {
                var atStart = Interlocked.Increment(ref running);
                Thread.Sleep(size == 150 ? 100 : 50);
                if (size == 150) othersBesideTheLarge = Math.Max(atStart, Interlocked.Read(ref running)) - 1;
                Interlocked.Decrement(ref running);
                Interlocked.Increment(ref finished);
            }));

            finished.Should().Be(5);
            othersBesideTheLarge.Should().Be(0);
        }

        [Test]
        public void SmallFilesDontOvertakeALargeOneWaitingForMemory()
        {
            // The 90 waits for the two 40s; the small ones that ask after it wait for it, so it doesn't wait for all of them
            var sizes = new long[] { 40, 40, 90 }.Concat(Enumerable.Repeat(10L, 30)).ToList();
            var started = new ConcurrentQueue<long>();

            RunWithin(() => Common.ParallelForEachWithinMemory(sizes, 6, 100, size => size, CancellationToken.None, _ => "", size =>
            {
                started.Enqueue(size);
                Thread.Sleep(30);
            }));

            started.Should().HaveCount(sizes.Count);
            started.ToList().IndexOf(90).Should().BeLessThan(12);
        }

        // As the AI model's looks waiting for their turn do
        [Test]
        public void AFileThatGivesUpAtAStopIsntCountedAsDone()
        {
            using var stop = new CancellationTokenSource();

            var loop = () => Common.ParallelForEachWithinMemory(new[] { 1 }, 2, 100, _ => 80, stop.Token, finished => $"Stopped after {finished}", _ =>
            {
                stop.Cancel();
                stop.Token.ThrowIfCancellationRequested();
            });

            loop.Should().Throw<OperationCanceledException>().Which.Message.Should().Be("Stopped after 0");
        }

        [Test]
        public void AStopWhileAFileWaitsForMemoryEndsTheLoopWithoutIt()
        {
            using var stop = new CancellationTokenSource();
            var ran = new ConcurrentQueue<int>();
            var first = 0;

            // 80 bytes each in 100: the file that comes second waits for the first, which stops the loop
            var loop = Task.Run(() => Common.ParallelForEachWithinMemory(new[] { 1, 2, 3 }, 2, 100, _ => 80, stop.Token, finished => $"Stopped after {finished}", item =>
            {
                ran.Enqueue(item);
                if (Interlocked.Exchange(ref first, 1) == 1) return;
                Thread.Sleep(200);
                stop.Cancel();
                Thread.Sleep(100);
            }));

            // Within a time limit, so a file that's never woken fails the test instead of hanging it
            loop.Invoking(task => task.Wait(TimeSpan.FromSeconds(30))).Should().Throw<OperationCanceledException>().Which.Message.Should().Be("Stopped after 1");
            ran.Should().HaveCount(1);
        }

        [Test]
        public void AFileThatFailsGivesItsMemoryBackSoTheLoopEnds()
        {
            // 80 bytes each in 100: the file that comes second waits for the first, which fails, as a read on the NAS can
            var first = 0;
            var loop = Task.Run(() => Common.ParallelForEachWithinMemory(new[] { 1, 2 }, 2, 100, _ => 80, CancellationToken.None, _ => "", _ =>
            {
                if (Interlocked.Exchange(ref first, 1) == 1) return;
                Thread.Sleep(200);
                throw new IOException("The network name is no longer available.");
            }));

            loop.Invoking(task => task.Wait(TimeSpan.FromSeconds(30))).Should().Throw<IOException>();
        }

        [Test]
        public void TheFilesHeldAtOnceMayTakeAQuarterOfTheMemory()
        {
            var memory = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            memory.Should().BePositive();
            Common.MemoryForFilesAtATime.Should().Be(memory / 4);
        }

        // The loop of a folder's files goes on after a file that can't be read or written: one unreadable photo mustn't throw away
        // an hours-long run on the NAS or the backup drive
        [Test]
        public void AFileThatCantBeReadOrWrittenIsReportedAndTheLoopGoesOn()
        {
            var folder = Directory.CreateTempSubdirectory();
            try
            {
                var failed = new ConcurrentDictionary<int, Exception>();
                var done = new ConcurrentBag<int>();

                RunWithin(() => Common.ParallelForEachFileOfFolder(Enumerable.Range(0, 20).ToList(), folder, _ => 0, CancellationToken.None, _ => "", (item, error) => failed[item] = error, item =>
                {
                    if (item == 3) throw new IOException("The file can't be read.");
                    if (item == 7) throw new UnauthorizedAccessException("Access to the path is denied.");
                    done.Add(item);
                }));

                failed.Keys.Should().BeEquivalentTo([3, 7]);
                failed[3].Should().BeOfType<IOException>();
                failed[7].Should().BeOfType<UnauthorizedAccessException>();
                done.Should().HaveCount(18);
            }
            finally
            {
                folder.Delete(true);
            }
        }

        // A drive unplugged or a NAS gone in the middle of a run: every file left would fail, so the loop stops, with one error
        // saying how far it got, instead of an error for each file
        [Test]
        public void TheLoopStopsWithOneErrorWhenTheFolderCantBeReachedAnymore()
        {
            var folder = Directory.CreateTempSubdirectory();
            var failed = 0;
            Exception? thrown = null;

            RunWithin(() =>
            {
                try
                {
                    Common.ParallelForEachFileOfFolder(Enumerable.Range(0, 100).ToList(), folder, _ => 0, CancellationToken.None, _ => "", (_, _) => Interlocked.Increment(ref failed), item =>
                    {
                        if (item == 10) folder.Delete(true);
                        if (!Directory.Exists(folder.FullName)) throw new IOException("The network name is no longer available.");
                        Thread.Sleep(5);
                    });
                }
                catch (Exception ex)
                {
                    thrown = ex;
                }
            });

            thrown.Should().BeOfType<DirectoryNotFoundException>("one error, not one for each file running when the folder went")
                .Which.Message.Should().StartWith($"The folder {folder.FullName} can't be reached anymore: stopped after ").And.EndWith(" of 100 files!");
            int.Parse(thrown.Message.Split(' ')[^4]).Should().BeInRange(10, 99);
            failed.Should().Be(0, "a file isn't the problem when its folder is gone");
        }

        // Only a file that can't be read or written is that file's problem; any other exception is a fault of the program, which
        // mustn't be hidden as a file's error
        [Test]
        public void AnotherErrorStillEndsTheLoop()
        {
            var folder = Directory.CreateTempSubdirectory();
            try
            {
                var failed = 0;
                System.Action loop = () => Common.ParallelForEachFileOfFolder(new[] { 1, 2, 3 }, folder, _ => 0, CancellationToken.None, _ => "", (_, _) => Interlocked.Increment(ref failed), item =>
                {
                    if (item == 2) throw new InvalidOperationException("A fault of the program.");
                });

                loop.Should().Throw<InvalidOperationException>();
                failed.Should().Be(0);
            }
            finally
            {
                folder.Delete(true);
            }
        }
    }
}
