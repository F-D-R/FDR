using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using AwesomeAssertions;
using System.Threading;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class CleanupFolderTest : TempFolderTestBase
    {
        private string folderPath = null!;
        private DirectoryInfo folder = null!;
        private string rawFolderPath = null!;
        private string panoramaFolderPath = null!;
        private CancellationToken token = new();

        [OneTimeSetUp]
        public override void OneTimeSetUp()
        {
            base.OneTimeSetUp();

            folderPath = Path.Combine(tempFolderPath, "folder");
            folder = new DirectoryInfo(folderPath);
            rawFolderPath = Path.Combine(folderPath, "RAW");
            panoramaFolderPath = Path.Combine(folderPath, "panorama");
        }

        [SetUp]
        public override void SetUp()
        {
            base.SetUp();

            // TearDown deletes the folders after each test
            Directory.CreateDirectory(folderPath);
            Directory.CreateDirectory(rawFolderPath);
            Directory.CreateDirectory(panoramaFolderPath);
        }

        [Test]
        public void CleanupFolderTests()
        {
            files.Add(folderPath, "keep1m.jpg", true);
            files.Add(folderPath, "keep2m.jpg", true);
            files.Add(folderPath, "keep3m.jpg", true);
            files.Add(folderPath, "keep4m.jpg", true);

            files.Add(folderPath, ".keep1m.jpg.md5", true);
            files.Add(folderPath, ".keep2m.jpg.md5", true);
            files.Add(folderPath, ".keep3m.jpg.md5", true);
            files.Add(folderPath, ".keep4m.jpg.md5", true);
            files.Add(folderPath, ".missing1.jpg.md5", false);
            files.Add(folderPath, ".missing2.jpg.md5", false);
            files.Add(folderPath, ".missing3.jpg.md5", false);
            files.Add(folderPath, ".missing4.jpg.md5", false);

            files.Add(folderPath, "keep1m.jpg.error", true);
            files.Add(folderPath, "keep2m.jpg.error", true);
            files.Add(folderPath, "keep3m.jpg.error", true);
            files.Add(folderPath, "keep4m.jpg.error", true);
            files.Add(folderPath, "missing1.jpg.error", false);
            files.Add(folderPath, "missing2.jpg.error", false);
            files.Add(folderPath, "missing3.jpg.error", false);
            files.Add(folderPath, "missing4.jpg.error", false);

            files.Add(rawFolderPath, "keep1.crw", true);
            files.Add(rawFolderPath, "keep2.cr2", true);
            files.Add(rawFolderPath, "keep3.cr3", true);
            files.Add(rawFolderPath, "keep4.dng", true);
            files.Add(rawFolderPath, "delete1.crw", false);
            files.Add(rawFolderPath, "delete2.cr2", false);
            files.Add(rawFolderPath, "delete3.cr3", false);
            files.Add(rawFolderPath, "delete4.dng", false);

            files.Add(rawFolderPath, ".keep1.crw.md5", true);
            files.Add(rawFolderPath, ".keep2.cr2.md5", true);
            files.Add(rawFolderPath, ".keep3.cr3.md5", true);
            files.Add(rawFolderPath, ".keep4.dng.md5", true);
            files.Add(rawFolderPath, ".delete1.crw.md5", false);
            files.Add(rawFolderPath, ".delete2.cr2.md5", false);
            files.Add(rawFolderPath, ".delete3.cr3.md5", false);
            files.Add(rawFolderPath, ".delete4.dng.md5", false);
            files.Add(rawFolderPath, ".missing1.crw.md5", false);
            files.Add(rawFolderPath, ".missing2.cr2.md5", false);
            files.Add(rawFolderPath, ".missing3.cr3.md5", false);
            files.Add(rawFolderPath, ".missing4.dng.md5", false);

            files.Add(rawFolderPath, "keep1.crw.error", true);
            files.Add(rawFolderPath, "keep2.cr2.error", true);
            files.Add(rawFolderPath, "keep3.cr3.error", true);
            files.Add(rawFolderPath, "keep4.dng.error", true);
            files.Add(rawFolderPath, "delete1.crw.error", false);
            files.Add(rawFolderPath, "delete2.cr2.error", false);
            files.Add(rawFolderPath, "delete3.cr3.error", false);
            files.Add(rawFolderPath, "delete4.dng.error", false);
            files.Add(rawFolderPath, "missing1.crw.error", false);
            files.Add(rawFolderPath, "missing2.cr2.error", false);
            files.Add(rawFolderPath, "missing3.cr3.error", false);
            files.Add(rawFolderPath, "missing4.dng.error", false);

            files.Add(panoramaFolderPath, "panorama1.crw", true);
            files.Add(panoramaFolderPath, "panorama2.cr2", true);
            files.Add(panoramaFolderPath, "panorama3.cr3", true);
            files.Add(panoramaFolderPath, "panorama4.dng", true);
            files.Add(panoramaFolderPath, "panorama1m.jpg", true);
            files.Add(panoramaFolderPath, "panorama2m.jpg", true);

            files.Add(panoramaFolderPath, ".panorama1.crw.md5", true);
            files.Add(panoramaFolderPath, ".panorama2.cr2.md5", true);
            files.Add(panoramaFolderPath, ".panorama3.cr3.md5", true);
            files.Add(panoramaFolderPath, ".panorama4.dng.md5", true);
            files.Add(panoramaFolderPath, ".panorama1m.jpg.md5", true);
            files.Add(panoramaFolderPath, ".panorama2m.jpg.md5", true);
            files.Add(panoramaFolderPath, ".missing1.crw.md5", false);
            files.Add(panoramaFolderPath, ".missing2.cr2.md5", false);
            files.Add(panoramaFolderPath, ".missing3.cr3.md5", false);
            files.Add(panoramaFolderPath, ".missing4.dng.md5", false);
            files.Add(panoramaFolderPath, ".missing1.jpg.md5", false);
            files.Add(panoramaFolderPath, ".missing2.jpg.md5", false);
            files.Add(panoramaFolderPath, ".missing3.jpg.md5", false);
            files.Add(panoramaFolderPath, ".missing4.jpg.md5", false);

            files.Add(panoramaFolderPath, "panorama1.crw.error", true);
            files.Add(panoramaFolderPath, "panorama2.cr2.error", true);
            files.Add(panoramaFolderPath, "panorama3.cr3.error", true);
            files.Add(panoramaFolderPath, "panorama4.dng.error", true);
            files.Add(panoramaFolderPath, "panorama1m.jpg.error", true);
            files.Add(panoramaFolderPath, "panorama2m.jpg.error", true);
            files.Add(panoramaFolderPath, "missing1.crw.error", false);
            files.Add(panoramaFolderPath, "missing2.cr2.error", false);
            files.Add(panoramaFolderPath, "missing3.cr3.error", false);
            files.Add(panoramaFolderPath, "missing4.dng.error", false);
            files.Add(panoramaFolderPath, "missing1.jpg.error", false);
            files.Add(panoramaFolderPath, "missing2.jpg.error", false);
            files.Add(panoramaFolderPath, "missing3.jpg.error", false);
            files.Add(panoramaFolderPath, "missing4.jpg.error", false);

            files.CreateFiles();

            files.ForEach(f =>
            {
                if (string.Compare(Path.GetExtension(f.Name), ".md5", true) == 0)
                    File.SetAttributes(f.GetSourcePath(), File.GetAttributes(f.GetSourcePath()) | FileAttributes.Hidden);
            });

            new Raw(reporter, new AppConfig()).CleanupFolder(folder, false, token);

            files.ValidateExistance();

            // A step for each file type with its counts; the summary also counts the hash and error files of the deleted RAW files
            reporter.Of(MessageType.Status).Should().Contain(new[] { "Checked 34 error files: 16 deleted.", "Checked 34 hash files: 16 deleted.", "Checked 12 raw files: 4 deleted." });
            reporter.Of(MessageType.Success).Should().ContainSingle().Which.Should().EndWith(" folder succeeded: 4 raw, 20 hash, 20 error and 0 XMP sidecar files were deleted.", "the time comes as data, not in the text");
        }

        [Test]
        public void ASimulationDeletesNothingAndSaysWhatCleanupWouldDelete()
        {
            // -simulate: the same decisions as a cleanup, from the same listing, but nothing is deleted, and every line says what
            // Cleanup would do, so its log can't be taken for a run that deleted files. A cleanup then deletes exactly the files
            // the simulation named: the culled RAW with its hash and error files, and the orphans.
            files.Add(folderPath, "keep.jpg", true);
            files.Add(folderPath, ".keep.jpg.md5", true);
            files.Add(folderPath, ".gone.jpg.md5", false);
            files.Add(folderPath, "gone.jpg.error", false);
            files.Add(rawFolderPath, "keep.cr3", true);
            files.Add(rawFolderPath, "culled.cr3", false);
            files.Add(rawFolderPath, ".culled.cr3.md5", false);
            files.Add(rawFolderPath, "culled.cr3.error", false);
            files.Add(rawFolderPath, "culled.xmp", false);
            files.Add(rawFolderPath, "gone.xmp", false);
            files.Add(rawFolderPath, "photo_invalid.cr3", true);
            files.Add(rawFolderPath, "unconverted.dng", true);
            files.CreateFiles();
            var before = Directory.GetFiles(folderPath, "*", SearchOption.AllDirectories).Order().ToList();

            new Raw(reporter, new AppConfig()).CleanupFolder(folder, true, token);

            Directory.GetFiles(folderPath, "*", SearchOption.AllDirectories).Order().Should().Equal(before, "a simulation deletes nothing");
            reporter.Of(MessageType.Info).Should().Contain($"Simulating the cleanup of folder {folder} (nothing is deleted)");
            reporter.Of(MessageType.Status).Should().Contain(new[] { "Checked 2 error files: 1 would be deleted.", "Checked 3 hash files: 1 would be deleted.", "Checked 2 XMP sidecar files: 1 would be deleted.", "Checked 4 raw files: 1 would be deleted." });
            reporter.Of(MessageType.Warning).Should().Equal("Would keep 1 raw files whose type has no JPG.");
            reporter.Of(MessageType.Success).Should().Equal($"Cleanup simulation of {folder} finished: 1 raw, 2 hash, 2 error and 2 XMP sidecar files would be deleted.");
            var wouldDelete = new[]
            {
                $"error file: {Path.Combine(folderPath, "gone.jpg.error")}",
                $"hash file: {Path.Combine(folderPath, ".gone.jpg.md5")}",
                $"XMP sidecar: {Path.Combine(rawFolderPath, "gone.xmp")}",
                $"raw file: {Path.Combine(rawFolderPath, "culled.cr3")}",
                $"raw hash file: {Path.Combine(rawFolderPath, ".culled.cr3.md5")}",
                $"raw error file: {Path.Combine(rawFolderPath, "culled.cr3.error")}",
                $"XMP sidecar: {Path.Combine(rawFolderPath, "culled.xmp")}"
            };
            var details = reporter.Of(MessageType.Verbose);
            details.Where(line => line.StartsWith("Would delete ")).Should().BeEquivalentTo(wouldDelete.Select(file => "Would delete " + file));
            details.Should().Contain(new[] { $"Would keep raw file marked invalid: {Path.Combine(rawFolderPath, "photo_invalid.cr3")}", $"Would keep raw file whose type has no JPG: {Path.Combine(rawFolderPath, "unconverted.dng")}" });
            reporter.Messages.Select(m => m.Message).Should().NotContain(line => line.Contains("Cleaning up") || line.Contains("Deleting") || line.Contains("Keeping") || line.Contains("Kept") || line.Contains("were deleted") || (line.EndsWith(" deleted.") && !line.EndsWith(" would be deleted.")), "every line says what Cleanup would do");

            var cleanup = new RecordingReporter();
            new Raw(cleanup, new AppConfig()).CleanupFolder(folder, false, token);

            files.ValidateExistance();
            cleanup.Of(MessageType.Verbose).Where(line => line.StartsWith("Deleting ")).Should().BeEquivalentTo(wouldDelete.Select(file => "Deleting " + file), "the cleanup deletes what the simulation named");
            cleanup.Of(MessageType.Success).Should().ContainSingle().Which.Should().EndWith(" folder succeeded: 1 raw, 2 hash, 2 error and 2 XMP sidecar files were deleted.");
        }

        // A culled RAW takes its XMP sidecars with it, as Lightroom names them and as darktable does, in any letter case, a hidden
        // one too, each named in the details right after the RAW's hash file; a RAW that stays keeps its own
        [Test]
        public void ACulledRawTakesItsSidecarsWithIt()
        {
            files.Add(folderPath, "keep.jpg", true);
            files.Add(rawFolderPath, "keep.cr3", true);
            files.Add(rawFolderPath, "keep.xmp", true);
            files.Add(rawFolderPath, "keep.CR3.xmp", true);
            files.Add(rawFolderPath, "culled.cr3", false);
            files.Add(rawFolderPath, ".culled.cr3.md5", false);
            files.Add(rawFolderPath, "culled.xmp", false);
            files.Add(rawFolderPath, "CULLED.XMP", false);
            files.Add(rawFolderPath, "culled.CR3.xmp", false);
            files.CreateFiles();
            File.SetAttributes(Path.Combine(rawFolderPath, "culled.xmp"), FileAttributes.Hidden);

            new Raw(reporter, new AppConfig()).CleanupFolder(folder, false, token);

            files.ValidateExistance();
            reporter.Of(MessageType.Status).Should().Contain("Checked 5 XMP sidecar files: 0 deleted.");
            reporter.Of(MessageType.Success).Should().ContainSingle().Which.Should().EndWith(" folder succeeded: 1 raw, 1 hash, 0 error and 3 XMP sidecar files were deleted.");
            var deleting = reporter.Of(MessageType.Verbose).Where(line => line.StartsWith("Deleting ", StringComparison.Ordinal)).ToList();
            deleting.Take(2).Should().Equal($"Deleting raw file: {Path.Combine(rawFolderPath, "culled.cr3")}", $"Deleting raw hash file: {Path.Combine(rawFolderPath, ".culled.cr3.md5")}");
            deleting.Skip(2).Should().BeEquivalentTo(new[] { "CULLED.XMP", "culled.CR3.xmp", "culled.xmp" }.Select(name => $"Deleting XMP sidecar: {Path.Combine(rawFolderPath, name)}"));
        }

        // In the RAW folders the sidecars whose files are gone go first, as the hash and error files whose files are gone: no file
        // of their name is beside them, an error file or another sidecar being none; a video's or a JPG's stays, as does a file
        // hidden by name, and an .xmp outside the RAW folders, which may be something else
        [Test]
        public void TheSidecarsWhoseFilesAreGoneGoFirst()
        {
            files.Add(folderPath, "preset.xmp", true);
            files.Add(rawFolderPath, "gone.xmp", false);
            files.Add(rawFolderPath, "GONE.XMP", false);
            files.Add(rawFolderPath, "gone.CR3.xmp", false);
            files.Add(rawFolderPath, "lost.cr3.xmp", false);
            files.Add(rawFolderPath, "lost.cr3.error", false);
            files.Add(rawFolderPath, "clip.MOV", true);
            files.Add(rawFolderPath, "clip.xmp", true);
            files.Add(rawFolderPath, "photo.jpg", true);
            files.Add(rawFolderPath, "photo.jpg.xmp", true);
            files.Add(rawFolderPath, ".hidden.xmp", true);
            files.CreateFiles();

            new Raw(reporter, new AppConfig()).CleanupFolder(folder, false, token);

            files.ValidateExistance();
            var status = reporter.Of(MessageType.Status).ToList();
            status.Should().Contain("Checked 6 XMP sidecar files: 4 deleted.");
            status.IndexOf("Checked 6 XMP sidecar files: 4 deleted.").Should().BeGreaterThan(status.IndexOf("Checked 0 hash files: 0 deleted.")).And.BeLessThan(status.IndexOf("Checked 0 raw files: 0 deleted."));
            reporter.Of(MessageType.Verbose).Should().Contain($"Deleting XMP sidecar: {Path.Combine(rawFolderPath, "gone.CR3.xmp")}");
            reporter.Of(MessageType.Success).Should().ContainSingle().Which.Should().EndWith(" folder succeeded: 0 raw, 0 hash, 1 error and 4 XMP sidecar files were deleted.");
        }

        // A culled RAW's sidecar stays while another file of its name stays, which uses it too, also one listed before it: the only
        // DNG among CR3s, kept for its type, or the only CR3 among DNGs, named in the details; darktable's of the culled one goes,
        // as it's that one's alone. Two RAWs of the name culled take their sidecar once.
        [TestCase(false, "cr3", "dng")]
        [TestCase(true, "cr3", "dng")]
        [TestCase(false, "dng", "cr3")]
        public void ASidecarStaysWhileAnotherFileOfItsNameStays(bool simulate, string culled, string kept)
        {
            files.Add(folderPath, "a.jpg", true);
            files.Add(folderPath, "b.jpg", true);
            files.Add(rawFolderPath, "a." + culled, true);
            files.Add(rawFolderPath, "b." + culled, true);
            files.Add(rawFolderPath, "c." + culled, simulate);
            files.Add(rawFolderPath, "c." + kept, true);
            files.Add(rawFolderPath, "c.xmp", true);
            files.Add(rawFolderPath, $"c.{culled}.xmp", simulate);
            files.CreateFiles();

            new Raw(reporter, new AppConfig()).PrintFolderInfo(folder, token);
            reporter.Of(MessageType.Info).Should().Contain("    RAW files whose JPG is gone: 1 (Cleanup would delete them, and 1 XMP sidecar with them)");

            reporter = new RecordingReporter();
            new Raw(reporter, new AppConfig()).CleanupFolder(folder, simulate, token);

            files.ValidateExistance();
            reporter.Of(MessageType.Verbose).Should().Contain($"{(simulate ? "Would keep" : "Keeping")} XMP sidecar, as c.{kept} stays: {Path.Combine(rawFolderPath, "c.xmp")}");
            reporter.Of(MessageType.Success).Should().ContainSingle().Which.Should().Contain(": 1 raw, 0 hash, 0 error and 1 XMP sidecar files ");
        }

        [Test]
        public void TwoCulledRawsOfANameTakeTheirSidecarOnce()
        {
            files.Add(folderPath, "b.jpg", true);
            files.Add(rawFolderPath, "a.cr3", false);
            files.Add(rawFolderPath, "a.dng", false);
            files.Add(rawFolderPath, "a.xmp", false);
            files.Add(rawFolderPath, "b.cr3", true);
            files.Add(rawFolderPath, "b.dng", true);
            files.CreateFiles();

            new Raw(reporter, new AppConfig()).CleanupFolder(folder, false, token);

            files.ValidateExistance();
            reporter.Of(MessageType.Verbose).Should().ContainSingle(line => line.Contains("XMP sidecar", StringComparison.Ordinal));
            reporter.Of(MessageType.Success).Should().ContainSingle().Which.Should().EndWith(": 2 raw, 0 hash, 0 error and 1 XMP sidecar files were deleted.");
        }

        [TestCase(false, "Cleanup cancelled! 0 raw, 0 hash, 0 error and 0 XMP sidecar files were deleted so far.")]
        [TestCase(true, "Cleanup simulation cancelled! 0 raw, 0 hash, 0 error and 0 XMP sidecar files would have been deleted so far.")]
        public void CleanupReportsAStopInsteadOfSuccess(bool simulate, string message)
        {
            // The RAW file has no JPG, while the other RAW's tells their type converted, so a cleanup would delete it, but it's
            // cancelled when it starts checking the files; a simulation's stop says what it would have deleted
            files.Add(folderPath, "keep1m.jpg", true);
            files.Add(rawFolderPath, "keep1.crw", true);
            files.Add(rawFolderPath, "delete1.crw", true);
            files.CreateFiles();
            using var tokenSource = new CancellationTokenSource();
            reporter.CancelAt(tokenSource, "Checking ", 1, MessageType.Status);

            System.Action cleanup = () => new Raw(reporter, new AppConfig()).CleanupFolder(folder, simulate, tokenSource.Token);
            cleanup.Should().Throw<System.OperationCanceledException>().Which.Message.Should().Be(message);

            files.ValidateExistance();
            reporter.Of(MessageType.Success).Should().BeEmpty();
            reporter.Of(MessageType.Status).Should().NotContain(m => m.StartsWith("Checked"), "a stopped step doesn't say it's done");
        }

        [Test]
        public void CleanupDecidesFromTheListing()
        {
            // What Cleanup deletes is decided from the listing, as FolderInfo's status decides it, without asking the disk for
            // each file: a photo deleted after the listing (here as the checks start) still keeps its hash and error files, which
            // the next cleanup deletes. Before, the photo of each hash and error file was looked for on the disk, a network round
            // trip each on the NAS.
            files.Add(folderPath, "photo.jpg", false);
            files.Add(folderPath, ".photo.jpg.md5", true);
            files.Add(folderPath, "photo.jpg.error", true);
            files.CreateFiles();
            reporter.WhenReported(MessageType.Status, "Checking ", () => File.Delete(Path.Combine(folderPath, "photo.jpg")));

            new Raw(reporter, new AppConfig()).CleanupFolder(folder, false, token);

            files.ValidateExistance();
        }

        [Test]
        public void AHashFileFindsItsPhotoInAnyLetterCase()
        {
            // The paths are compared in any letter case, as everywhere, also in a folder marked case-sensitive (as the test's is)
            files.Add(folderPath, "photo.jpg", true);
            files.Add(folderPath, ".photo.JPG.md5", true);
            files.CreateFiles();

            new Raw(reporter, new AppConfig()).CleanupFolder(folder, false, token);

            files.ValidateExistance();
        }

        [Test]
        public void CleanupKeepsARawMarkedInvalid()
        {
            // An invalid RAW stays, though without a JPG of its marked name it would look culled: its name is what leads to its
            // intact copy on the backup. The culled RAW next to it goes, as the other RAW's JPG tells their type converted.
            files.Add(folderPath, "photo.jpg", true);
            files.Add(folderPath, "other.jpg", true);
            files.Add(rawFolderPath, "photo_invalid.cr3", true);
            files.Add(rawFolderPath, "other.cr3", true);
            files.Add(rawFolderPath, "gone.cr3", false);
            files.CreateFiles();

            new Raw(reporter, new AppConfig()).CleanupFolder(folder, false, token);

            files.ValidateExistance();
        }

        [Test]
        public void CleanupLeavesAMacsDotFilesAlone()
        {
            // A Mac's ._ files (its notes on the files it copied) aren't RAWs, whatever their extension: the one of a culled RAW
            // stays when the RAW goes, though no ._ JPG is there for it, and FolderInfo's status doesn't count it
            files.Add(folderPath, "photo.jpg", true);
            files.Add(folderPath, "._photo.jpg", true);
            files.Add(rawFolderPath, "photo.cr3", true);
            files.Add(rawFolderPath, "._photo.cr3", true);
            files.Add(rawFolderPath, "gone.cr3", false);
            files.Add(rawFolderPath, "._gone.cr3", true);
            files.CreateFiles();

            new Raw(reporter, new AppConfig()).PrintFolderInfo(folder, token);
            reporter.Of(MessageType.Info).Should().Contain("    RAW files whose JPG is gone: 1 (Cleanup would delete them)");

            new Raw(reporter, new AppConfig()).CleanupFolder(folder, false, token);

            files.ValidateExistance();
            reporter.Of(MessageType.Success).Should().ContainSingle().Which.Should().EndWith(": 1 raw, 0 hash, 0 error and 0 XMP sidecar files were deleted.");
        }

        [Test]
        public void AJpgMarkedInvalidKeepsItsRaw()
        {
            // The RAW is what the JPG can be extracted from again; the marker after the name reads as an edit's mark
            files.Add(folderPath, "photo_invalid.jpg", true);
            files.Add(rawFolderPath, "photo.cr3", true);
            files.CreateFiles();

            new Raw(reporter, new AppConfig()).CleanupFolder(folder, false, token);

            files.ValidateExistance();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AJpegKeepsItsRawAsAJpgDoes(bool withJpgs)
        {
            // A .jpeg is a JPG as much as a .jpg (Convert takes one for a RAW's JPG, and makes none then): it keeps its RAW, an
            // edit's too, and it tells that the RAWs have been converted, with or without .jpg files next to it. FolderInfo's
            // status says the same.
            files.Add(folderPath, "photo.jpeg", true);
            files.Add(folderPath, "edited crop.JPEG", true);
            files.Add(rawFolderPath, "photo.cr3", true);
            files.Add(rawFolderPath, "edited.cr3", true);
            files.Add(rawFolderPath, "gone.cr3", false);
            if (withJpgs)
            {
                files.Add(folderPath, "other.jpg", true);
                files.Add(rawFolderPath, "other.cr3", true);
            }
            files.CreateFiles();

            new Raw(reporter, new AppConfig()).PrintFolderInfo(folder, token);
            reporter.Of(MessageType.Info).Should().Contain("    RAW files whose JPG is gone: 1 (Cleanup would delete them)");

            new Raw(reporter, new AppConfig()).CleanupFolder(folder, false, token);
            files.ValidateExistance();
        }

        [Test]
        public void ARawTypeWithoutJpgsHasntBeenConverted()
        {
            // The JPGs above tell a RAW folder's RAWs converted by their type: a drone's DNGs with their JPGs and a phone's JPG
            // don't make the camera's CR3s next to them culled ones, until a CR3 there has its JPG, and a day whose CR3s were
            // converted doesn't make another day's so. The culled DNG goes, as does the converted day's culled CR3. FolderInfo's
            // status says the same.
            var firstDayPath = Path.Combine(folderPath, "day1");
            var secondDayPath = Path.Combine(folderPath, "day2");
            files.Add(firstDayPath, "dji_0001.jpg", true);
            files.Add(firstDayPath, "phone.jpg", true);
            files.Add(firstDayPath, Path.Combine("RAW", "dji_0001.dng"), true);
            files.Add(firstDayPath, Path.Combine("RAW", "dji_0002.dng"), false);
            files.Add(firstDayPath, Path.Combine("RAW", "img_0001.cr3"), true);
            files.Add(firstDayPath, Path.Combine("RAW", "img_0002.cr3"), true);
            files.Add(secondDayPath, "img_0003.jpg", true);
            files.Add(secondDayPath, Path.Combine("RAW", "img_0003.cr3"), true);
            files.Add(secondDayPath, Path.Combine("RAW", "img_0004.cr3"), false);
            files.CreateFiles();

            new Raw(reporter, new AppConfig()).PrintFolderInfo(folder, token);
            reporter.Of(MessageType.Info).Should().Contain("    RAW files whose JPG is gone: 2 (Cleanup would delete them)");

            new Raw(reporter, new AppConfig()).CleanupFolder(folder, false, token);
            files.ValidateExistance();
        }

        [Test]
        public void CleanupWarnsOfTheRawsItKeepsAsTheirTypeHasNoJpg()
        {
            // A type whose JPGs were all deleted looks unconverted, so its RAWs stay (here a day's CR3s next to a phone's JPG, and
            // another day's CR2): one warning line for the whole tree, each file named in the details. A RAW marked invalid stays
            // for its own reason, and one outside a RAW folder isn't Cleanup's, so neither is counted. FolderInfo's status says
            // the same.
            var firstDayPath = Path.Combine(folderPath, "day1");
            var secondDayPath = Path.Combine(folderPath, "day2");
            files.Add(firstDayPath, "phone.jpg", true);
            files.Add(firstDayPath, Path.Combine("RAW", "img_0001.cr3"), true);
            files.Add(firstDayPath, Path.Combine("RAW", "img_0002.cr3"), true);
            files.Add(firstDayPath, Path.Combine("RAW", "img_0003_invalid.cr3"), true);
            files.Add(secondDayPath, Path.Combine("RAW", "img_0004.cr2"), true);
            files.Add(folderPath, "loose.cr3", true);
            files.CreateFiles();

            new Raw(reporter, new AppConfig()).PrintFolderInfo(folder, token);
            reporter.Of(MessageType.Info).Should().Contain("    RAW files whose type has no JPG: 3 (Cleanup would keep them)");
            reporter.Of(MessageType.Warning).Should().BeEmpty("FolderInfo only tells");

            new Raw(reporter, new AppConfig()).CleanupFolder(folder, false, token);
            files.ValidateExistance();
            reporter.Of(MessageType.Warning).Should().Equal("Kept 3 raw files whose type has no JPG.");
            var kept = new[] { Path.Combine(firstDayPath, "RAW", "img_0001.cr3"), Path.Combine(firstDayPath, "RAW", "img_0002.cr3"), Path.Combine(secondDayPath, "RAW", "img_0004.cr2") };
            var details = reporter.Of(MessageType.Verbose);
            details.Where(line => line.EndsWith(" - RAW files whose type has no JPG")).Should().BeEquivalentTo(kept.Select(path => $"{path} - RAW files whose type has no JPG"));
            details.Where(line => line.StartsWith("Keeping raw file whose type has no JPG: ")).Should().BeEquivalentTo(kept.Select(path => $"Keeping raw file whose type has no JPG: {path}"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CleanupWorksOnARawFolderItself(bool withTrailingSeparator)
        {
            // A RAW folder's JPGs are in the folder above, outside its listing: they're looked at too, so Cleanup of the RAW folder
            // decides as Cleanup of the folder above, without a warning. A culling leaves files there too, so the hash and error
            // files of the folder above whose photos are gone go as well; not those of its other subfolders, nor a photo's whose
            // photo is there. A RAW in the folder above isn't the RAW folder's, so it isn't checked. FolderInfo's status says the
            // same. Also given with a separator at the end.
            files.Add(folderPath, "photo.jpg", true);
            files.Add(folderPath, "beside.cr3", true);
            files.Add(folderPath, ".photo.jpg.md5", true);
            files.Add(folderPath, ".gone.jpg.md5", false);
            files.Add(folderPath, "gone.jpg.error", false);
            files.Add(panoramaFolderPath, ".gone.jpg.md5", true);
            files.Add(folderPath, "notes.xmp", true);
            files.Add(rawFolderPath, "photo.cr3", true);
            files.Add(rawFolderPath, "photo.xmp", true);
            files.Add(rawFolderPath, "gone.cr3", false);
            files.Add(rawFolderPath, "gone.xmp", false);
            files.Add(rawFolderPath, "lost.xmp", false);
            files.CreateFiles();
            var rawFolder = new DirectoryInfo(withTrailingSeparator ? rawFolderPath + Path.DirectorySeparatorChar : rawFolderPath);

            new Raw(reporter, new AppConfig()).PrintFolderInfo(rawFolder, token);
            reporter.Of(MessageType.Info).Should().Contain("    RAW files whose JPG is gone: 1 (Cleanup would delete them, and 1 XMP sidecar with them)");
            reporter.Of(MessageType.Info).Should().Contain("    RAW files whose type has no JPG: 0");
            reporter.Of(MessageType.Info).Should().Contain("    Hash and error files whose files are gone: 2 (Cleanup would delete them)");
            reporter.Of(MessageType.Info).Should().Contain("    XMP sidecars whose files are gone: 1 (Cleanup would delete them)");

            new Raw(reporter, new AppConfig()).CleanupFolder(rawFolder, false, token);
            files.ValidateExistance();
            reporter.Of(MessageType.Warning).Should().BeEmpty();
            reporter.Of(MessageType.Status).Should().Contain("Checked 2 raw files: 1 deleted.");
        }

        // As the camera or a rename named it
        [Test]
        public void ARawFolderIsFoundByItsNameInAnyLetterCase()
        {
            var dayPath = Path.Combine(folderPath, "day");
            var rawsPath = Path.Combine(dayPath, "raw");
            Directory.CreateDirectory(rawsPath);
            files.Add(dayPath, "kept.jpg", true);
            files.Add(rawsPath, "kept.cr3", true);
            files.Add(rawsPath, "culled.cr3", false);
            files.CreateFiles();

            new Raw(reporter, new AppConfig()).CleanupFolder(folder, false, token);

            files.ValidateExistance();
        }

        // Only a JPG in the folder above keeps a RAW of the RAW folder, as Convert makes it there
        [Test]
        public void AJpgInTheRawFolderDoesntKeepItsRaw()
        {
            files.Add(folderPath, "kept.jpg", true);
            files.Add(rawFolderPath, "kept.cr3", true);
            files.Add(rawFolderPath, "beside.jpg", true);
            files.Add(rawFolderPath, "beside.cr3", false);
            files.CreateFiles();

            new Raw(reporter, new AppConfig()).CleanupFolder(folder, false, token);

            files.ValidateExistance();
        }

        private static AppConfig WithFolders(string jpgFolder, string rawFolder) => new() { JpgFolder = jpgFolder, RawFolder = rawFolder };

        // Every folder is a RAW folder then, also one named RAW, whose RAWs stay, as none of them has its JPG there
        [Test]
        public void WithTheRawFolderEmptyARawWithoutItsJpgBesideItIsCulledInEveryFolder()
        {
            files.Add(folderPath, "kept.jpg", true);
            files.Add(folderPath, "kept.cr3", true);
            files.Add(folderPath, "culled.cr3", false);
            files.Add(panoramaFolderPath, "panorama.jpg", true);
            files.Add(panoramaFolderPath, "panorama.cr3", true);
            files.Add(panoramaFolderPath, "single.cr3", false);
            files.Add(rawFolderPath, "old.cr3", true);
            files.CreateFiles();

            new Raw(reporter, WithFolders("", "")).PrintFolderInfo(folder, token);
            reporter.Of(MessageType.Info).Should().Contain("    RAW files whose JPG is gone: 2 (Cleanup would delete them)");
            reporter.Of(MessageType.Info).Should().Contain("    RAW files whose type has no JPG: 1 (Cleanup would keep them)");

            new Raw(reporter, WithFolders("", "")).CleanupFolder(folder, false, token);
            files.ValidateExistance();
        }

        // In any letter case; a JPG in the folder itself is none of the RAWs'
        [Test]
        public void TheJpgsOfTheRawFolderAreInTheJpgFolder()
        {
            var jpgFolderPath = Path.Combine(folderPath, "jpg");
            Directory.CreateDirectory(jpgFolderPath);
            files.Add(jpgFolderPath, "kept.jpg", true);
            files.Add(rawFolderPath, "kept.cr3", true);
            files.Add(rawFolderPath, "culled.cr3", false);
            files.Add(folderPath, "beside.jpg", true);
            files.Add(rawFolderPath, "beside.cr3", false);
            files.CreateFiles();

            new Raw(reporter, WithFolders("JPG", "RAW")).CleanupFolder(folder, false, token);

            files.ValidateExistance();
        }

        // A folder named RAW is just a folder then, whose RAWs have no JPG folder
        [Test]
        public void WithTheRawFolderEmptyTheJpgFolderIsInTheRawsFolder()
        {
            var jpgFolderPath = Path.Combine(folderPath, "JPG");
            Directory.CreateDirectory(jpgFolderPath);
            files.Add(jpgFolderPath, "kept.jpg", true);
            files.Add(folderPath, "kept.cr3", true);
            files.Add(folderPath, "culled.cr3", false);
            files.Add(rawFolderPath, "old.cr3", true);
            files.CreateFiles();

            new Raw(reporter, WithFolders("JPG", "")).CleanupFolder(folder, false, token);

            files.ValidateExistance();
            reporter.Of(MessageType.Warning).Should().Equal("Kept 1 raw files whose type has no JPG.");
        }

        // Its RAWs aren't in a RAW folder, so they're left alone without a warning
        [Test]
        public void AFolderNamedRawIsNoRawFolderWithAnotherRawFolder()
        {
            var cr3FolderPath = Path.Combine(folderPath, "CR3");
            Directory.CreateDirectory(cr3FolderPath);
            files.Add(folderPath, "kept.jpg", true);
            files.Add(cr3FolderPath, "kept.cr3", true);
            files.Add(cr3FolderPath, "culled.cr3", false);
            files.Add(rawFolderPath, "old.cr3", true);
            files.CreateFiles();

            new Raw(reporter, WithFolders("", "CR3")).CleanupFolder(folder, false, token);

            files.ValidateExistance();
            reporter.Of(MessageType.Warning).Should().BeEmpty();
        }

        // As for the folder above, as with the JPGs in the folder above (see CleanupWorksOnARawFolderItself), but with the JPG
        // folder's files: its hash and error files whose files are gone go, the folder above's stay
        [Test]
        public void CleanupOfARawFolderItselfTakesTheJpgFolder()
        {
            var jpgFolderPath = Path.Combine(folderPath, "jpg");
            Directory.CreateDirectory(jpgFolderPath);
            files.Add(jpgFolderPath, "kept.jpg", true);
            files.Add(jpgFolderPath, ".gone.jpg.md5", false);
            files.Add(folderPath, ".gone.jpg.md5", true);
            files.Add(rawFolderPath, "kept.cr3", true);
            files.Add(rawFolderPath, "culled.cr3", false);
            files.CreateFiles();
            var rawFolder = new DirectoryInfo(rawFolderPath);

            new Raw(reporter, WithFolders("JPG", "RAW")).PrintFolderInfo(rawFolder, token);
            reporter.Of(MessageType.Info).Should().Contain("    RAW files whose JPG is gone: 1 (Cleanup would delete them)");
            reporter.Of(MessageType.Info).Should().Contain("    Hash and error files whose files are gone: 1 (Cleanup would delete them)");

            new Raw(reporter, WithFolders("JPG", "RAW")).CleanupFolder(rawFolder, false, token);
            files.ValidateExistance();
            reporter.Of(MessageType.Warning).Should().BeEmpty();
        }

        // Both in one folder: the RAW folder is its own JPG folder, and its files are checked once
        [Test]
        public void TheJpgFolderCanBeTheRawFolder()
        {
            var photosPath = Path.Combine(folderPath, "Photos");
            Directory.CreateDirectory(photosPath);
            files.Add(photosPath, "kept.jpg", true);
            files.Add(photosPath, "kept.cr3", true);
            files.Add(photosPath, "culled.cr3", false);
            files.Add(photosPath, ".gone.jpg.md5", false);
            files.CreateFiles();

            new Raw(reporter, WithFolders("Photos", "Photos")).CleanupFolder(new DirectoryInfo(photosPath), false, token);

            files.ValidateExistance();
            reporter.Of(MessageType.Status).Should().Contain(new[] { "Checked 1 hash files: 1 deleted.", "Checked 2 raw files: 1 deleted." });
        }

        [TestCase("")]
        [TestCase("JPG")]
        public void CleanupOfAnotherFolderLeavesTheFolderAboveAlone(string jpgFolder)
        {
            // Only a RAW or a JPG folder takes the other folder with it: Cleanup of another folder cleans that folder alone
            files.Add(folderPath, ".gone.jpg.md5", true);
            files.Add(rawFolderPath, ".gone.cr3.md5", true);
            files.Add(panoramaFolderPath, ".gone.jpg.md5", false);
            files.CreateFiles();

            new Raw(reporter, WithFolders(jpgFolder, "RAW")).CleanupFolder(new DirectoryInfo(panoramaFolderPath), false, token);

            files.ValidateExistance();
        }

        // As for the folder of photos, with the RAW folder's RAWs, in any letter case, and its hash and error files whose files
        // are gone; the folder above's stay
        [Test]
        public void CleanupOfAJpgFolderItselfTakesTheRawFolder()
        {
            var jpgFolderPath = Path.Combine(folderPath, "JPG");
            var rawsPath = Path.Combine(folderPath, "raw");
            Directory.Delete(rawFolderPath);
            Directory.CreateDirectory(jpgFolderPath);
            Directory.CreateDirectory(rawsPath);
            files.Add(jpgFolderPath, "kept.jpg", true);
            files.Add(rawsPath, "kept.cr3", true);
            files.Add(rawsPath, "culled.cr3", false);
            files.Add(rawsPath, ".culled.cr3.md5", false);
            files.Add(rawsPath, ".gone.cr3.md5", false);
            files.Add(rawsPath, "kept.xmp", true);
            files.Add(rawsPath, "culled.xmp", false);
            files.Add(rawsPath, "lost.CR3.xmp", false);
            files.Add(folderPath, ".gone.jpg.md5", true);
            files.Add(panoramaFolderPath, "single.cr3", true);
            files.CreateFiles();
            var jpgFolder = new DirectoryInfo(jpgFolderPath);

            new Raw(reporter, WithFolders("JPG", "RAW")).PrintFolderInfo(jpgFolder, token);
            reporter.Of(MessageType.Info).Should().Contain("    RAW files whose JPG is gone: 1 (Cleanup would delete them, and 1 XMP sidecar with them)");
            reporter.Of(MessageType.Info).Should().Contain("    Hash and error files whose files are gone: 1 (Cleanup would delete them)");
            reporter.Of(MessageType.Info).Should().Contain("    XMP sidecars whose files are gone: 1 (Cleanup would delete them)");

            new Raw(reporter, WithFolders("JPG", "RAW")).CleanupFolder(jpgFolder, false, token);
            files.ValidateExistance();
            reporter.Of(MessageType.Warning).Should().BeEmpty();
        }

        // The RAWs right in the folder above then, not in its other folders
        [Test]
        public void CleanupOfAJpgFolderItselfTakesTheRawsOfTheFolderAboveWithTheRawFolderEmpty()
        {
            var jpgFolderPath = Path.Combine(folderPath, "JPG");
            Directory.CreateDirectory(jpgFolderPath);
            files.Add(jpgFolderPath, "kept.jpg", true);
            files.Add(folderPath, "kept.cr3", true);
            files.Add(folderPath, "culled.cr3", false);
            files.Add(panoramaFolderPath, "single.cr3", true);
            files.Add(rawFolderPath, "old.cr3", true);
            files.CreateFiles();

            new Raw(reporter, WithFolders("JPG", "")).CleanupFolder(new DirectoryInfo(jpgFolderPath), false, token);

            files.ValidateExistance();
        }

        [Test]
        public void CleanupTakesTheRawTypesConvertTakes()
        {
            // The RAWs whose JPGs Convert makes (RawContent.Extensions): of each type a RAW with its JPG stays and a culled one goes.
            // A Canon RAW movie (CRM) isn't a RAW Convert takes, so Cleanup leaves it alone, without a warning. FolderInfo's status
            // says the same.
            var types = RawContent.Extensions;
            for (int n = 0; n < types.Length; n++)
            {
                files.Add(folderPath, $"kept{n}.jpg", true);
                files.Add(rawFolderPath, $"kept{n}{types[n]}", true);
                files.Add(rawFolderPath, $"culled{n}{types[n]}", false);
            }
            files.Add(rawFolderPath, "clip.CRM", true);
            files.CreateFiles();

            new Raw(reporter, new AppConfig()).PrintFolderInfo(folder, token);
            reporter.Of(MessageType.Info).Should().Contain($"    RAW files whose JPG is gone: {types.Length} (Cleanup would delete them)");
            reporter.Of(MessageType.Info).Should().Contain("    RAW files whose type has no JPG: 0");

            new Raw(reporter, new AppConfig()).CleanupFolder(folder, false, token);
            files.ValidateExistance();
            reporter.Of(MessageType.Warning).Should().BeEmpty();
        }

        [Test]
        public void CleanupTakesOnlyTheHiddenHashFiles()
        {
            // Hash and Verify write only hidden hash files (.<photo>.md5), so an .md5 of another program isn't one, though no file
            // has its name: a checksums.md5 and a visible IMG_9.CR3.md5 stay, the hidden hash file of a deleted photo goes.
            // FolderInfo's status says the same.
            files.Add(folderPath, "photo.jpg", true);
            files.Add(folderPath, ".photo.jpg.md5", true);
            files.Add(folderPath, ".gone.jpg.md5", false);
            files.Add(folderPath, "checksums.md5", true);
            files.Add(folderPath, "IMG_9.CR3.md5", true);
            files.CreateFiles();

            new Raw(reporter, new AppConfig()).PrintFolderInfo(folder, token);
            reporter.Of(MessageType.Info).Should().Contain("    Hash and error files whose files are gone: 1 (Cleanup would delete them)");

            new Raw(reporter, new AppConfig()).CleanupFolder(folder, false, token);
            files.ValidateExistance();
        }

        [Test]
        public void ARawTypeIsItsExtensionInAnyLetterCase()
        {
            // .CR3 and .cr3 are one type, so the JPG of one tells the other converted
            files.Add(folderPath, "photo.jpg", true);
            files.Add(rawFolderPath, "photo.CR3", true);
            files.Add(rawFolderPath, "gone.cr3", false);
            files.CreateFiles();

            new Raw(reporter, new AppConfig()).CleanupFolder(folder, false, token);

            files.ValidateExistance();
        }

        [Test]
        public void FolderInfoTellsTheDaysAnImportWaitsFor()
        {
            // An import waits in its destination root (here the folder) for another card or its actions: of the days whose import
            // didn't finish, the one it waits for is told apart, as Import continues it. FolderInfo of a day folder alone says the
            // same, from its marker next to it and the waiting file in the root above.
            var waitingDay = Path.Combine(folderPath, "2022", "20220421");
            var brokenDay = Path.Combine(folderPath, "2022", "20220422");
            foreach (var day in new[] { waitingDay, brokenDay })
            {
                Directory.CreateDirectory(day);
                File.WriteAllText(Path.Combine(day, "a.cr3"), "x");
                File.WriteAllText(Import.GetImportMarker(day), "");
            }
            var photo = new WaitingImportFile.WaitingPhoto(Path.Combine("2022", "20220421", "a.cr3"), 1, DateTime.UtcNow, new DateTime(2022, 4, 21, 10, 0, 0), TimeSpan.Zero);
            WaitingImportFile.Save(folderPath, new WaitingImportFile.WaitingImport(new DateTimeOffset(new DateTime(2022, 4, 21, 20, 0, 0)), "camera", 1, [new DateOnly(2022, 4, 21)], [photo]));

            new Raw(reporter, new AppConfig()).PrintFolderInfo(folder, token);

            reporter.Of(MessageType.Info).Should().Contain("    Unfinished imports: 2 (1 waiting, which Import continues)");
            reporter.Of(MessageType.Verbose).Should().Contain($"{waitingDay} - The import into it waits (started 2022-04-21 20:00: 1 card(s) copied into 1 day(s) (2022-04-21) with the configuration camera), which Import continues")
                .And.Contain($"{brokenDay} - The import into it didn't finish");

            var ofTheWaitingDay = new RecordingReporter();
            new Raw(ofTheWaitingDay, new AppConfig()).PrintFolderInfo(new DirectoryInfo(waitingDay), token);
            ofTheWaitingDay.Of(MessageType.Info).Should().Contain("    Unfinished imports: 1 (1 waiting, which Import continues)");

            var ofTheBrokenDay = new RecordingReporter();
            new Raw(ofTheBrokenDay, new AppConfig()).PrintFolderInfo(new DirectoryInfo(brokenDay), token);
            ofTheBrokenDay.Of(MessageType.Info).Should().Contain("    Unfinished imports: 1");
        }

        [Test]
        public void FolderInfoWarnsOfAWaitingFileItCantRead()
        {
            // FolderInfo only tells, so a broken file of the waiting imports is a warning, and its days are told as unfinished
            var day = Path.Combine(folderPath, "2022", "20220421");
            Directory.CreateDirectory(day);
            File.WriteAllText(Import.GetImportMarker(day), "");
            File.WriteAllText(WaitingImportFile.PathIn(folderPath), "{ broken");

            new Raw(reporter, new AppConfig()).PrintFolderInfo(folder, token);

            reporter.Of(MessageType.Warning).Should().ContainSingle().Which.Should().StartWith($"The file of the waiting imports ({WaitingImportFile.PathIn(folderPath)}) can't be read!");
            reporter.Of(MessageType.Info).Should().Contain("    Unfinished imports: 1");
            reporter.Of(MessageType.Verbose).Should().Contain($"{day} - The import into it didn't finish");
        }

        [Test]
        public void FolderInfoStopsWhileListing()
        {
            files.Add(folderPath, "keep1m.jpg", true);
            files.CreateFiles();
            using var tokenSource = new CancellationTokenSource();
            tokenSource.Cancel();

            System.Action info = () => new Raw(reporter, new AppConfig()).PrintFolderInfo(folder, tokenSource.Token);
            info.Should().Throw<System.OperationCanceledException>().WithMessage($"Cancelled while loading the files from {folder}!");
            reporter.Of(MessageType.Info).Should().NotContain(m => m.Contains("Sum:"), "nothing is counted after a stop");
        }

        [Test]
        [SetCulture("en-US")]
        public void FolderInfoCountsTheFilesOfEachFolderAndType()
        {
            // Each folder with files gets its sum and its file types (the empty panorama folder isn't listed), then the whole
            // tree; the sizes are in B, kB or MB, with at most three decimals in the culture's format
            File.WriteAllBytes(Path.Combine(folderPath, "a.JPG"), new byte[1024]);
            File.WriteAllBytes(Path.Combine(folderPath, "b.JPG"), new byte[2048]);
            File.WriteAllBytes(Path.Combine(folderPath, "e.jpg"), new byte[512]);
            File.WriteAllBytes(Path.Combine(folderPath, "c.CR3"), new byte[500]);
            File.WriteAllBytes(Path.Combine(folderPath, ".a.JPG.md5"), new byte[24]);
            File.WriteAllBytes(Path.Combine(rawFolderPath, "d.CR3"), new byte[1024 * 1024]);

            new Raw(reporter, new AppConfig()).PrintFolderInfo(folder, token);

            var lines = reporter.Of(MessageType.Info);
            lines.Should().ContainInOrder($"Printing folder info for {folder}",
                $"    {folderPath}", "        Sum: 5 files 4.012kB",
                $"    {rawFolderPath}", "        Sum: 1 files 1MB",
                $"{folder}", "    Sum: 6 files 1.004MB");
            lines.Should().NotContain(m => m.Contains("panorama"));

            // The types follow their sum: the letter case doesn't split them (.JPG and .jpg are one), they're in lowercase, in order
            TypesAfter("        Sum: 5 files 4.012kB", 3).Should().Equal("        .cr3: 1 files 500B", "        .jpg: 3 files 3.5kB", "        .md5: 1 files 24B");
            TypesAfter("        Sum: 1 files 1MB", 1).Should().Equal("        .cr3: 1 files 1MB");
            TypesAfter("    Sum: 6 files 1.004MB", 3).Should().Equal("    .cr3: 2 files 1MB", "    .jpg: 3 files 3.5kB", "    .md5: 1 files 24B");

            IEnumerable<string> TypesAfter(string sumLine, int count) => lines.Skip(lines.IndexOf(sumLine) + 1).Take(count);
        }

        [Test]
        public void FolderInfoEndsWithTheStatus()
        {
            // What the commands would find, from the listing; with -verbose each file is named. A hashed JPG and video, a JPG
            // without a hash, a new JPG marked invalid with its error file, a hash and an error file whose files are gone; in
            // RAW a hashed RAW with its JPG, a culled one and one marked invalid; an import into "sub" that didn't finish, and a
            // rename of the folder that didn't.
            foreach (var name in new[] { "a.jpg", ".a.jpg.md5", "b.jpg", "c_invalid.jpg", "c_invalid.jpg.error", "clip.MOV", ".clip.MOV.md5", ".gone.jpg.md5", "gone2.jpg.error", ".sub.importing", RenamePlanFile.FileName })
                File.WriteAllText(Path.Combine(folderPath, name), "x");
            foreach (var name in new[] { "a.cr3", ".a.cr3.md5", "x.cr3", "x.xmp", "x.cr3.xmp", "y_invalid.cr3", "gone3.xmp" })
                File.WriteAllText(Path.Combine(rawFolderPath, name), "x");

            new Raw(reporter, new AppConfig()).PrintFolderInfo(folder, token);

            reporter.Of(MessageType.Info).SkipWhile(line => line != "Status:").Should().Equal("Status:",
                "    Photos and videos: 7 (3 .cr3, 3 .jpg, 1 .mov)",
                "    Without a hash file: 4 (Hash or Verify would check and hash them)",
                "    Marked _invalid: 2",
                "    Error files: 2",
                "    RAW files whose JPG is gone: 1 (Cleanup would delete them, and 2 XMP sidecars with them)",
                "    RAW files whose type has no JPG: 0",
                "    Hash and error files whose files are gone: 2 (Cleanup would delete them)",
                "    XMP sidecars whose files are gone: 1 (Cleanup would delete them)",
                "    Unfinished imports: 1",
                "    Unfinished renames: 1 (the next rename of the folder finishes it)");
            var details = reporter.Of(MessageType.Verbose);
            details.Should().Contain($"{Path.Combine(rawFolderPath, "x.cr3")} - RAW files whose JPG is gone");
            details.Should().Contain($"{Path.Combine(rawFolderPath, "x.xmp")} - XMP sidecars of the RAW files whose JPG is gone");
            details.Should().Contain($"{Path.Combine(rawFolderPath, "x.cr3.xmp")} - XMP sidecars of the RAW files whose JPG is gone");
            details.Should().Contain($"{Path.Combine(rawFolderPath, "gone3.xmp")} - XMP sidecars whose files are gone");
            details.Should().Contain($"{Path.Combine(folderPath, "b.jpg")} - Without a hash file");
            details.Should().Contain($"{Path.Combine(folderPath, "sub")} - The import into it didn't finish");
            details.Should().Contain($"{folderPath} - The rename of it didn't finish");

            // What the status says Cleanup would delete is what it deletes
            new Raw(reporter, new AppConfig()).CleanupFolder(folder, false, token);
            File.Exists(Path.Combine(rawFolderPath, "x.cr3")).Should().BeFalse();
            File.Exists(Path.Combine(folderPath, ".gone.jpg.md5")).Should().BeFalse();
            File.Exists(Path.Combine(folderPath, "gone2.jpg.error")).Should().BeFalse();
            Directory.GetFiles(rawFolderPath).Select(f => Path.GetFileName(f)).Should().BeEquivalentTo("a.cr3", ".a.cr3.md5", "y_invalid.cr3");
            reporter.Of(MessageType.Warning).Should().BeEmpty("the RAWs' type has a JPG");
        }

        [Test]
        public void FolderInfoOfAFolderWithoutPhotos()
        {
            File.WriteAllText(Path.Combine(folderPath, "notes.txt"), "x");

            new Raw(reporter, new AppConfig()).PrintFolderInfo(folder, token);

            reporter.Of(MessageType.Info).Should().Contain("    Photos and videos: 0").And.Contain("    Without a hash file: 0").And.Contain("    .txt: 1 files 1B");
        }

        [Test]
        public void CleanupUnconvertedTests()
        {
            files.Add(rawFolderPath, "keep1.crw", true);
            files.Add(rawFolderPath, "keep2.cr2", true);
            files.Add(rawFolderPath, "keep3.cr3", true);
            files.Add(rawFolderPath, "keep4.dng", true);

            files.Add(rawFolderPath, ".keep1.crw.md5", true);
            files.Add(rawFolderPath, ".keep2.cr2.md5", true);
            files.Add(rawFolderPath, ".keep3.cr3.md5", true);
            files.Add(rawFolderPath, ".keep4.dng.md5", true);
            files.Add(rawFolderPath, ".missing1.crw.md5", false);
            files.Add(rawFolderPath, ".missing2.cr2.md5", false);
            files.Add(rawFolderPath, ".missing3.cr3.md5", false);
            files.Add(rawFolderPath, ".missing4.dng.md5", false);

            files.Add(rawFolderPath, "keep1.crw.error", true);
            files.Add(rawFolderPath, "keep2.cr2.error", true);
            files.Add(rawFolderPath, "keep3.cr3.error", true);
            files.Add(rawFolderPath, "keep4.dng.error", true);
            files.Add(rawFolderPath, "missing1.crw.error", false);
            files.Add(rawFolderPath, "missing2.cr2.error", false);
            files.Add(rawFolderPath, "missing3.cr3.error", false);
            files.Add(rawFolderPath, "missing4.dng.error", false);

            files.Add(panoramaFolderPath, "panorama1.crw", true);
            files.Add(panoramaFolderPath, "panorama2.cr2", true);
            files.Add(panoramaFolderPath, "panorama3.cr3", true);
            files.Add(panoramaFolderPath, "panorama4.dng", true);
            files.Add(panoramaFolderPath, "panorama1m.jpg", true);
            files.Add(panoramaFolderPath, "panorama2m.jpg", true);

            files.Add(panoramaFolderPath, ".panorama1.crw.md5", true);
            files.Add(panoramaFolderPath, ".panorama2.cr2.md5", true);
            files.Add(panoramaFolderPath, ".panorama3.cr3.md5", true);
            files.Add(panoramaFolderPath, ".panorama4.dng.md5", true);
            files.Add(panoramaFolderPath, ".panorama1m.jpg.md5", true);
            files.Add(panoramaFolderPath, ".panorama2m.jpg.md5", true);
            files.Add(panoramaFolderPath, ".missing1.crw.md5", false);
            files.Add(panoramaFolderPath, ".missing2.cr2.md5", false);
            files.Add(panoramaFolderPath, ".missing3.cr3.md5", false);
            files.Add(panoramaFolderPath, ".missing4.dng.md5", false);
            files.Add(panoramaFolderPath, ".missing1.jpg.md5", false);
            files.Add(panoramaFolderPath, ".missing2.jpg.md5", false);
            files.Add(panoramaFolderPath, ".missing3.jpg.md5", false);
            files.Add(panoramaFolderPath, ".missing4.jpg.md5", false);

            files.Add(panoramaFolderPath, "panorama1.crw.error", true);
            files.Add(panoramaFolderPath, "panorama2.cr2.error", true);
            files.Add(panoramaFolderPath, "panorama3.cr3.error", true);
            files.Add(panoramaFolderPath, "panorama4.dng.error", true);
            files.Add(panoramaFolderPath, "panorama1m.jpg.error", true);
            files.Add(panoramaFolderPath, "panorama2m.jpg.error", true);
            files.Add(panoramaFolderPath, "missing1.crw.error", false);
            files.Add(panoramaFolderPath, "missing2.cr2.error", false);
            files.Add(panoramaFolderPath, "missing3.cr3.error", false);
            files.Add(panoramaFolderPath, "missing4.cdngr3.error", false);
            files.Add(panoramaFolderPath, "missing1.jpg.error", false);
            files.Add(panoramaFolderPath, "missing2.jpg.error", false);
            files.Add(panoramaFolderPath, "missing3.jpg.error", false);
            files.Add(panoramaFolderPath, "missing4.jpg.error", false);

            files.CreateFiles();

            files.ForEach(f => { 
                if (string.Compare(Path.GetExtension(f.Name), ".md5", true) == 0)
                    File.SetAttributes(f.GetSourcePath(), File.GetAttributes(f.GetSourcePath()) | FileAttributes.Hidden);
            });

            new Raw(reporter, new AppConfig()).CleanupFolder(folder, false, token);

            files.ValidateExistance();
        }

        [Test]
        public void CleanupRawWhoseNameStartsAnotherPicture()
        {
            // Issue #23: xxxxxx_10 has no JPG of its own, xxxxxx_100.jpg belongs to xxxxxx_100.
            // Edits with a mark after the name (xxxxxx_11m, xxxxxx_12 crop) still keep their RAW.
            files.Add(folderPath, "xxxxxx_100.jpg", true);
            files.Add(folderPath, "xxxxxx_11m.jpg", true);
            files.Add(folderPath, "xxxxxx_12 crop.jpg", true);

            files.Add(rawFolderPath, "xxxxxx_10.cr3", false);
            files.Add(rawFolderPath, "xxxxxx_100.cr3", true);
            files.Add(rawFolderPath, "xxxxxx_11.cr3", true);
            files.Add(rawFolderPath, "xxxxxx_12.cr3", true);

            files.CreateFiles();

            new Raw(reporter, new AppConfig()).CleanupFolder(folder, false, token);

            files.ValidateExistance();
        }
    }
}