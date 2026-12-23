using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using FDR.Tools.Library;
using Microsoft.Extensions.Hosting;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    // The runs on made-up files, which a reader of the test's own reads, but in the first test
    public class LibraryCollectorTest : TuningTestBase
    {
        private readonly ConcurrentQueue<string> reads = new();
        private WorkFolder workFolder = null!;
        private Func<LibraryPhoto, LibraryPhoto> answer = null!;

        [SetUp]
        public void NewLibrary()
        {
            reads.Clear();
            answer = photo => photo with { Camera = "a camera" };
            WriteSettings("<library>/work", "<library>/photos");
            NewFolder("photos");
        }

        private void WriteSettings(string? work, params string[] sampleFolders) => WriteConfigurations($$"""
            { "FormatVersion": 1, "Variables": { "library": {{Quoted(tempFolderPath)}} }, "Tuning": { "WorkFolder": {{(work == null ? "null" : Quoted(work))}}, "SampleFolders": [{{string.Join(", ", sampleFolders.Select(folder => $$"""{ "Folder": {{Quoted(folder)}} }"""))}}] } }
            """);

        private string PathOf(string file) => Path.Combine([tempFolderPath, "photos", .. file.Split('/')]);

        private void Make(params string[] files)
        {
            foreach (var file in files)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(PathOf(file))!);
                File.WriteAllText(PathOf(file), file);
            }
        }

        private LibraryCollector NewCollector(Func<LibraryPhoto, string, string?, LibraryPhoto>? read = null, TimeProvider? clock = null)
        {
            var configService = NewConfigService();
            var settingsFile = new TuningSettingsFile(configService);
            workFolder = new WorkFolder(configService, settingsFile);
            return new LibraryCollector(configService, settingsFile, workFolder, read ?? ((photo, path, _) =>
            {
                reads.Enqueue(Path.GetRelativePath(PathOf(""), path).Replace('\\', '/'));
                return answer(photo);
            }))
            {
                Pauses = [TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1)], AwayPause = TimeSpan.FromMilliseconds(10), LongestAway = TimeSpan.FromMilliseconds(300), Clock = clock ?? TimeProvider.System
            };
        }

        private static CollectorStatus EndOf(LibraryCollector collector)
        {
            collector.Running.Wait(TimeSpan.FromSeconds(30)).Should().BeTrue();
            return collector.Status;
        }

        private CollectorStatus Run(CollectorState end = CollectorState.Done)
        {
            var collector = NewCollector();
            collector.Start();
            var status = EndOf(collector);
            status.State.Should().Be(end, "{0}", status.Error);
            return status;
        }

        private string[] ReadsOf(System.Action run)
        {
            reads.Clear();
            run();
            return reads.ToArray();
        }

        // As a new start of the tool reads it
        private string[] TheList => new LibraryList(Path.Combine(tempFolderPath, "work")).Load().Folders.Values.SelectMany(folder => folder.Photos.Select(photo => $"{folder.Folder}/{photo.Name}{(photo.Camera == null ? "" : ": " + photo.Camera)}{(photo.Error == null ? "" : " " + photo.Error)}"))
            .Order(StringComparer.Ordinal).ToArray();

        [Test]
        public void ThePhotosAreReadAndNothingIsWrittenBesideThem()
        {
            var raw = NewRaw(Path.Combine("photos", "240517_a", "RAW"), "1.CR3");
            var configService = NewConfigService();
            var settingsFile = new TuningSettingsFile(configService);
            var collector = new LibraryCollector(configService, settingsFile, new WorkFolder(configService, settingsFile));
            collector.Status.State.Should().Be(CollectorState.NotStarted);

            collector.Start();

            EndOf(collector).Should().BeEquivalentTo(new { State = CollectorState.Done, IsRunning = false, Folders = 1, Photos = 1, ToRead = 1, Read = 1, Unreadable = 0, Error = (string?)null, Folder = (string?)null });
            TheList.Should().Equal($"<library>/photos/240517_a/RAW/1.CR3: {FDR.Tools.Library.Test.TestCanonAutofocus.R5MarkII}");
            Directory.GetFiles(PathOf(""), "*", SearchOption.AllDirectories).Should().Equal(raw.FullName);
        }

        [Test]
        public void TheNewestDayIsReadFirstAndEachFolderSaved()
        {
            Make("230101_a/1.jpg", "240517_a/1.jpg", "240517_a/RAW/2.CR3", "250101_a/1.jpg", "other/1.jpg");
            var savedAtEach = new List<int>();
            answer = photo =>
            {
                lock (savedAtEach) savedAtEach.Add(TheList.Length);
                return photo;
            };

            ReadsOf(() => Run()).Should().BeEquivalentTo("250101_a/1.jpg", "240517_a/1.jpg", "240517_a/RAW/2.CR3", "230101_a/1.jpg", "other/1.jpg").And.HaveElementAt(0, "250101_a/1.jpg").And.HaveElementAt(3, "230101_a/1.jpg");

            savedAtEach.Should().Equal(0, 1, 1, 3, 4);
        }

        [Test]
        public void ARunReadsOnlyWhatsNewOrChanged()
        {
            Make("240517_a/1.jpg", "240517_a/2.jpg", "240517_a/3.jpg", "240517_a/RAW/4.CR3", "240517_a/RAW/5.CR3", "240518_b/1.jpg");
            Run();
            var written = File.GetLastWriteTimeUtc(PathOf("240517_a/2.jpg"));
            File.WriteAllText(PathOf("240517_a/2.jpg"), "another content, longer");
            File.SetLastWriteTimeUtc(PathOf("240517_a/2.jpg"), written);
            File.SetLastWriteTimeUtc(PathOf("240517_a/3.jpg"), new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            Make("240517_a/4.jpg", "240519_c/1.jpg");
            answer = photo => photo with { Camera = "read again" };

            ReadsOf(() => Run().Should().BeEquivalentTo(new { Photos = 7, ToRead = 4, Read = 4 })).Should().BeEquivalentTo("240517_a/2.jpg", "240517_a/3.jpg", "240517_a/RAW/4.CR3", "240519_c/1.jpg");

            TheList.Should().Equal("<library>/photos/240517_a/1.jpg: a camera", "<library>/photos/240517_a/2.jpg: read again", "<library>/photos/240517_a/3.jpg: read again", "<library>/photos/240517_a/RAW/4.CR3: read again",
                "<library>/photos/240517_a/RAW/5.CR3: a camera", "<library>/photos/240518_b/1.jpg: a camera", "<library>/photos/240519_c/1.jpg: read again");
        }

        // A CRW's turning comes from its JPG since the first version, a NEF's size from its own picture since the second
        [TestCase("", "240517_a/RAW/1.CRW", "240517_a/RAW/4.nef", "240517_a/RAW/5.NEF")]
        [TestCase(",\"version\":1", "240517_a/RAW/4.nef", "240517_a/RAW/5.NEF")]
        public void WhatAnEarlierVersionReadWrongIsReadAgainOnce(string version, params string[] readAgain)
        {
            Make("240517_a/1.jpg", "240517_a/RAW/1.CRW", "240517_a/RAW/2.CRW", "240517_a/3.jpg", "240517_a/RAW/3.CR3", "240517_a/4.jpg", "240517_a/RAW/4.nef", "240517_a/RAW/5.NEF", "240518_b/1.jpg", "240518_b/RAW/1.CR2");
            Run();
            var listPath = Path.Combine(tempFolderPath, "work", "library.jsonl");
            var text = File.ReadAllText(listPath);
            text.Should().Contain(",\"version\":2}");
            File.WriteAllText(listPath, text.Replace(",\"version\":2}", version + "}"));
            answer = photo => photo with { Camera = "read again" };

            ReadsOf(() => Run().ToRead.Should().Be(readAgain.Length)).Should().BeEquivalentTo(readAgain);

            TheList.Should().Equal(new[] { "240517_a/RAW/1.CRW", "240517_a/RAW/2.CRW", "240517_a/RAW/3.CR3", "240517_a/RAW/4.nef", "240517_a/RAW/5.NEF", "240518_b/RAW/1.CR2" }
                .Select(name => $"<library>/photos/{name}: {(readAgain.Contains(name) ? "read again" : "a camera")}"));
            ReadsOf(() => Run()).Should().BeEmpty();
        }

        [Test]
        public void WithNothingNewTheListIsLeftAsItIs()
        {
            Make("240517_a/1.jpg", "240518_b/1.jpg");
            Run();
            var listPath = Path.Combine(tempFolderPath, "work", "library.jsonl");
            var written = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(listPath, written);

            ReadsOf(() => Run().ToRead.Should().Be(0)).Should().BeEmpty();

            File.GetLastWriteTimeUtc(listPath).Should().Be(written);
        }

        [Test]
        public void WhatsGoneIsTakenOut()
        {
            Make("240517_a/1.jpg", "240517_a/2.jpg", "240518_b/1.jpg", "240519_c/1.jpg");
            Run();
            File.Delete(PathOf("240517_a/2.jpg"));
            Directory.Delete(PathOf("240518_b"), true);

            ReadsOf(() => Run()).Should().BeEmpty();

            TheList.Should().Equal("<library>/photos/240517_a/1.jpg: a camera", "<library>/photos/240519_c/1.jpg: a camera");
            File.ReadAllLines(Path.Combine(tempFolderPath, "work", "library.jsonl")).Should().HaveCount(2);
        }

        [Test]
        public void NothingIsTakenOutWhenNoPhotoIsFound()
        {
            Make("240517_a/1.jpg");
            Run();
            Directory.Delete(PathOf("240517_a"), true);

            Run();

            TheList.Should().HaveCount(1);
        }

        [Test]
        public void StoppedInAFolderTheNextRunGoesOnFromThere()
        {
            Make(Enumerable.Range(1, 40).Select(number => $"240518_b/{number}.jpg").Append("240517_a/1.jpg").ToArray());
            LibraryCollector collector = null!;
            answer = photo =>
            {
                if (reads.Count >= 10) collector.Stop();
                return photo with { Camera = "a camera" };
            };
            collector = NewCollector();

            collector.Start();
            var status = EndOf(collector);

            status.State.Should().Be(CollectorState.Stopped);
            status.Read.Should().BeInRange(10, 39);
            status.Error.Should().BeNull();
            TheList.Should().HaveCount(status.Read);
            answer = photo => photo with { Camera = "a camera" };
            ReadsOf(() => Run().ToRead.Should().Be(41 - status.Read)).Should().HaveCount(41 - status.Read);
            TheList.Should().HaveCount(41);
        }

        [Test]
        public void ClosingTheToolSavesWhatsRead()
        {
            Make("240517_a/1.jpg", "240516_a/1.jpg");
            using var started = new ManualResetEventSlim();
            using var goOn = new ManualResetEventSlim();
            answer = photo =>
            {
                started.Set();
                goOn.Wait(TimeSpan.FromSeconds(30));
                return photo;
            };
            var collector = NewCollector();
            collector.Start();
            started.Wait(TimeSpan.FromSeconds(30)).Should().BeTrue();

            var closing = ((IHostedService)collector).StopAsync(CancellationToken.None);
            closing.IsCompleted.Should().BeFalse();
            goOn.Set();

            closing.Wait(TimeSpan.FromSeconds(30)).Should().BeTrue();
            collector.Status.State.Should().Be(CollectorState.Stopped);
            TheList.Should().Equal("<library>/photos/240517_a/1.jpg");
        }

        [Test]
        [Platform("Win")]
        public void TheComputerIsKeptAwakeUntilTheRunEnds()
        {
            Make("240517_a/1.jpg", "240517_a/2.jpg");
            var before = KeepAwake.Held;
            var whileReading = new ConcurrentBag<int>();
            answer = photo =>
            {
                whileReading.Add(KeepAwake.Held);
                return photo.Name == "1.jpg" ? photo : throw new InvalidDataException("It's damaged.");
            };

            Run();

            whileReading.Should().Equal(before + 1, before + 1);
            KeepAwake.Held.Should().Be(before);
            WriteSettings("<library>/work", "<library>/missing");
            Run(CollectorState.Failed);
            KeepAwake.Held.Should().Be(before);
        }

        [Test]
        public void OneRunIsOnAtATime()
        {
            Make("240517_a/1.jpg");
            using var started = new ManualResetEventSlim();
            using var goOn = new ManualResetEventSlim();
            answer = photo =>
            {
                started.Set();
                goOn.Wait(TimeSpan.FromSeconds(30));
                return photo;
            };
            var collector = NewCollector();
            collector.Start();
            started.Wait(TimeSpan.FromSeconds(30)).Should().BeTrue();
            var running = collector.Running;
            collector.Status.Should().BeEquivalentTo(new { State = CollectorState.Reading, IsRunning = true, Photos = 1, ToRead = 1, Read = 0, Folder = "<library>/photos/240517_a" });

            collector.Start();

            collector.Running.Should().BeSameAs(running);
            goOn.Set();
            EndOf(collector).State.Should().Be(CollectorState.Done);
            collector.Start();
            EndOf(collector).Should().BeEquivalentTo(new { State = CollectorState.Done, ToRead = 0, Read = 0 });
        }

        [Test]
        public void APhotoThatCantBeReadIsKeptWithItsErrorAndTriedAgain()
        {
            Make("240517_a/1.jpg", "240517_a/2.jpg", "240517_a/3.jpg");
            answer = photo => photo.Name switch { "1.jpg" => throw new InvalidDataException("It's damaged."), "2.jpg" => throw new IndexOutOfRangeException("Too far."), _ => photo };

            Run().Should().BeEquivalentTo(new { Read = 3, Unreadable = 2 });

            TheList.Should().Equal("<library>/photos/240517_a/1.jpg It's damaged.", "<library>/photos/240517_a/2.jpg Too far.", "<library>/photos/240517_a/3.jpg");
            answer = photo => photo;
            ReadsOf(() => Run().Unreadable.Should().Be(0)).Should().BeEquivalentTo("240517_a/1.jpg", "240517_a/2.jpg");
            TheList.Should().Equal("<library>/photos/240517_a/1.jpg", "<library>/photos/240517_a/2.jpg", "<library>/photos/240517_a/3.jpg");
        }

        [Test]
        public void ANetworkErrorIsTriedAgainAFewTimes()
        {
            Make("240517_a/1.jpg", "240517_a/2.jpg");
            answer = photo => photo.Name == "1.jpg" && reads.Count(read => read == "240517_a/1.jpg") <= 3 || photo.Name == "2.jpg" ? throw new IOException("An unexpected network error occurred.") : photo;

            ReadsOf(() => Run().Should().BeEquivalentTo(new { Read = 2, Unreadable = 1 })).Should().HaveCount(8);

            TheList.Should().Equal("<library>/photos/240517_a/1.jpg", "<library>/photos/240517_a/2.jpg An unexpected network error occurred.");
        }

        [Test]
        public void APhotoDeletedMeanwhileIsLeftOut()
        {
            Make("240517_a/1.jpg", "240517_a/2.jpg");
            answer = photo =>
            {
                if (photo.Name == "2.jpg") return photo;
                File.Delete(PathOf("240517_a/1.jpg"));
                throw new FileNotFoundException("It isn't there.");
            };

            ReadsOf(() => Run().Should().BeEquivalentTo(new { Read = 2, Unreadable = 0 })).Should().HaveCount(2);

            TheList.Should().Equal("<library>/photos/240517_a/2.jpg");
        }

        [Test]
        public void ASampleFolderOutOfReachIsWaitedFor()
        {
            Make("240517_a/1.jpg");
            var away = Path.Combine(tempFolderPath, "away");
            var collector = NewCollector();
            answer = photo =>
            {
                if (reads.Count > 1) return photo;
                Directory.Move(PathOf(""), away);
                Task.Run(() =>
                {
                    SpinWait.SpinUntil(() => collector.Status.Away != null, TimeSpan.FromSeconds(30));
                    Directory.Move(away, PathOf(""));
                });
                throw new DirectoryNotFoundException("The network path wasn't found.");
            };

            collector.Start();

            EndOf(collector).Should().BeEquivalentTo(new { State = CollectorState.Done, Read = 1, Unreadable = 0, Away = (string?)null });
            reads.Should().HaveCount(2);
            TheList.Should().Equal("<library>/photos/240517_a/1.jpg");
        }

        [Test]
        public void OneOutOfReachForTooLongEndsTheRunAndKeepsWhatsRead()
        {
            Make("240518_a/1.jpg", "240517_a/1.jpg", "240516_a/1.jpg");
            answer = photo =>
            {
                if (reads.Count == 1) return photo;
                Directory.Move(PathOf(""), Path.Combine(tempFolderPath, "away"));
                throw new IOException("The network path wasn't found.");
            };

            var status = Run(CollectorState.Failed);

            status.Error.Should().StartWith(PathOf("240517_a") + " couldn't be reached for ").And.EndWith("start it again when the folder is there.");
            reads.Should().HaveCount(2);
            Directory.Move(Path.Combine(tempFolderPath, "away"), PathOf(""));
            TheList.Should().Equal("<library>/photos/240518_a/1.jpg");
            answer = photo => photo;
            ReadsOf(() => Run()).Should().Equal("240517_a/1.jpg", "240516_a/1.jpg");
        }

        [Test]
        [Platform("Win")]
        [SupportedOSPlatform("windows")]
        public void AFolderThatCantBeOpenedIsToldAndNothingIsTakenOutThen()
        {
            Make("240518_b/1.jpg", "240517_a/1.jpg", "240516_c/1.jpg");
            Run();
            Directory.Delete(PathOf("240516_c"), true);
            var folder = new DirectoryInfo(PathOf("240518_b"));
            var security = folder.GetAccessControl();
            var rule = new System.Security.AccessControl.FileSystemAccessRule(System.Security.Principal.WindowsIdentity.GetCurrent().User!, System.Security.AccessControl.FileSystemRights.ListDirectory, System.Security.AccessControl.AccessControlType.Deny);
            security.AddAccessRule(rule);
            folder.SetAccessControl(security);
            try
            {
                Run().FoldersNotListed.Should().ContainSingle().Which.Should().StartWith(folder.FullName + ": ");
            }
            finally
            {
                security.RemoveAccessRule(rule);
                folder.SetAccessControl(security);
            }

            TheList.Should().HaveCount(3);
            Run();
            TheList.Should().HaveCount(2);
        }

        [Test]
        public void AFolderInTwoSampleFoldersIsReadOnce()
        {
            WriteSettings("<library>/work", "<library>/photos", "<library>/photos/2024");
            Make("2024/240517_a/1.jpg", "2023/230517_a/1.jpg");

            ReadsOf(() => Run().Photos.Should().Be(2)).Should().Equal("2024/240517_a/1.jpg", "2023/230517_a/1.jpg");
        }

        [Test]
        public void SettingsThatCantBeUsedAreTheError()
        {
            WriteSettings(null, "<library>/photos");
            Run(CollectorState.Failed).Error.Should().StartWith("Choose the folder the samples and your answers are kept in.");
            WriteSettings("<library>/work");
            Run(CollectorState.Failed).Error.Should().Be("Choose the sample folders on the Settings page first.");
            WriteSettings("<library>/work", "<library>/missing");
            Run(CollectorState.Failed).Error.Should().EndWith("can't be found.");
            WriteSettings("<library>/photos/work", "<library>/photos");
            Run(CollectorState.Failed).Error.Should().StartWith("The work folder can't be in a sample folder");
            Directory.GetFileSystemEntries(PathOf("")).Should().BeEmpty();
        }

        // Moves only when the test says, but for the listing's 100 seconds, after the start has read it
        private sealed class SlowListingClock : TimeProvider
        {
            private long ticks;
            private bool started;

            public override long TimestampFrequency => TimeSpan.TicksPerSecond;

            public override long GetTimestamp()
            {
                var now = ticks;
                if (!started) Advance(100);
                started = true;
                return now;
            }

            public void Advance(double seconds) => ticks += TimeSpan.FromSeconds(seconds).Ticks;
        }

        [Test]
        public void TheTimeLeftFollowsTheSpeedOfTheLastMinute()
        {
            // One photo a day, so one is read at a time: 100 at 10 a second, then 130 at one a second
            var firstDay = new DateOnly(2024, 1, 1);
            var files = Enumerable.Range(0, 230).Select(day => $"{firstDay.AddDays(day):yyMMdd}/1.jpg").ToArray();
            Make(files);
            var clock = new SlowListingClock();
            LibraryCollector collector = null!;
            var before = new List<CollectorStatus>();
            collector = NewCollector((photo, _, _) =>
            {
                before.Add(collector.Status);
                clock.Advance(before.Count <= 100 ? 0.1 : 1);
                return photo;
            }, clock);
            collector.Status.Should().Be(CollectorStatus.NotStarted);

            // The second run reads the changed files with the same collector
            for (var run = 1; run <= 2; run++)
            {
                before.Clear();
                collector.Start();

                var end = EndOf(collector);
                before.Should().HaveCount(230);
                before[0].Elapsed.Should().Be(TimeSpan.Zero, "the listing isn't in the time");
                before[40].Remaining.Should().BeNull("4 seconds tell no speed yet");
                before[100].Remaining.Should().Be(TimeSpan.FromSeconds(13), "130 more at 10 a second");
                before[210].Remaining.Should().Be(TimeSpan.FromSeconds(20), "20 more at one a second");
                before[210].Elapsed.Should().Be(TimeSpan.FromSeconds(120));
                end.Should().BeEquivalentTo(new { State = CollectorState.Done, Read = 230, Elapsed = TimeSpan.FromSeconds(140), Remaining = (TimeSpan?)null });
                clock.Advance(60);
                collector.Status.Elapsed.Should().Be(TimeSpan.FromSeconds(140), "the time stops with the run");
                foreach (var file in files) File.WriteAllText(PathOf(file), "another content, longer");
            }
        }
    }
}
