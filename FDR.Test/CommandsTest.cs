using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using NUnit.Framework;
using AwesomeAssertions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace FDR.Test
{
    // Each command runs, with the options that matter for it. What the operations do in detail is the library tests' part.
    [TestFixture]
    public class CommandsTest : FdrExeTestBase
    {
        [Test]
        public void ACommandKeepsTheComputerAwakeUntilItEnds()
        {
            // As the request ends with the program, only its verbose details tell (see KeepAwake)
            if (!OperatingSystem.IsWindows()) Assert.Ignore("Only Windows is kept awake; elsewhere there's nothing to hold");
            File.WriteAllText(Path.Combine(workFolderPath, "clip.mov"), "clip");

            var hash = Run("-hash", workFolderPath, "-verbose");
            hash.ExitCode.Should().Be(0);
            hash.Lines.Should().Contain(AwakeLine);
            Run("-hash", workFolderPath).Lines.Should().NotContain(AwakeLine, "it's a verbose detail");
            Run("-help").Lines.Should().NotContain(AwakeLine, "the help does no work");
        }

        [Test]
        public void HashOnlyAddsTheMissingHashFiles()
        {
            // An existing hash file is Verify's, even a wrong one, with -force too; a hash file is rewritten only by hand, by
            // deleting it. -rehash is gone.
            var hashFile = Path.Combine(workFolderPath, ".clip.mov.md5");
            File.WriteAllText(Path.Combine(workFolderPath, "clip.mov"), "clip");
            Run("-hash", workFolderPath).ExitCode.Should().Be(0);
            File.Exists(hashFile).Should().BeTrue();

            File.SetAttributes(hashFile, FileAttributes.Normal);
            File.WriteAllText(hashFile, "wrong");
            Run("-hash", workFolderPath).ExitCode.Should().Be(0);
            File.ReadAllText(hashFile).Should().Be("wrong", "-hash keeps an existing hash file");
            Run("-hash", workFolderPath, "-force").ExitCode.Should().Be(0);
            File.ReadAllText(hashFile).Should().Be("wrong", "-force doesn't make -hash a rehash any more");

            var rehash = Run("-rehash", workFolderPath);
            rehash.ExitCode.Should().Be(1);
            rehash.Lines.Should().Contain("Unknown parameter: -rehash!");
            File.ReadAllText(hashFile).Should().Be("wrong");
        }

        [Test]
        public void HashRefusesAnInvalidPhoto()
        {
            // A RAW that isn't whole (here not a CR3 at all) gets no hash but a marked name and an error file, and the summary
            // says so
            File.WriteAllText(Path.Combine(workFolderPath, "photo.cr3"), "photo");

            var run = Run("-hash", workFolderPath);

            Directory.GetFiles(workFolderPath).Select(file => Path.GetFileName(file)).Should().BeEquivalentTo("photo_invalid.cr3", "photo_invalid.cr3.error");
            run.Lines.Should().Contain(line => line.Contains(" files are invalid: they got no hash, and their names are marked _invalid."));
            run.ExitCode.Should().Be(3, "the run finished, but with errors");
        }

        [Test]
        public void Verify()
        {
            File.WriteAllText(Path.Combine(workFolderPath, "clip.mov"), "clip");
            Run("-hash", workFolderPath);

            var run = Run("-verify", workFolderPath);

            run.ExitCode.Should().Be(0);
            run.Lines.Should().Contain(line => line.StartsWith($"Loaded 2 files from {workFolderPath}"), "the video and its hash file");
            run.Lines.Should().Contain(line => line.StartsWith("Selected 1 of the 2 files: *.CR3|"), "what Verify takes of them, and by which filter");
            run.Lines.Should().Contain(line => line.StartsWith($"Verification of 1 files in {workFolderPath} folder succeeded..."));
        }

        [Test]
        public void AVerifyThatFindsDamageEndsWithExitCode3()
        {
            // What a scheduled Verify is for: a warning alone (here a date that changed) keeps exit code 0, while damage (a
            // change with the date kept) is an error, so the run that finished ends with 2
            var clip = Path.Combine(workFolderPath, "clip.mov");
            var date = new DateTime(2022, 3, 1, 10, 0, 0);
            File.WriteAllText(clip, "clip");
            File.SetLastWriteTime(clip, date);
            Run("-hash", workFolderPath).ExitCode.Should().Be(0);

            File.SetLastWriteTime(clip, date.AddDays(1));
            var warned = Run("-verify", workFolderPath);
            warned.ExitCode.Should().Be(0, "a warning isn't an error");
            warned.Lines.Should().Contain(line => line.Contains(" folder succeeded with 1 warnings..."));

            File.WriteAllText(clip, "clap");
            File.SetLastWriteTime(clip, date);
            var damaged = Run("-verify", workFolderPath);
            damaged.ExitCode.Should().Be(3);
            damaged.Lines.Should().Contain(line => line.Contains(" folder resulted in 1 errors!"));
        }

        [Test]
        public void Cleanup()
        {
            // A RAW file whose JPG is gone goes, as the other RAW's JPG tells their type converted
            var gone = Path.Combine(workFolderPath, "RAW", "gone.cr3");
            var other = Path.Combine(workFolderPath, "RAW", "other.cr3");
            CreateFile(gone, new DateTime(2022, 3, 1));
            CreateFile(other, new DateTime(2022, 3, 1));
            CreateFile(Path.Combine(workFolderPath, "other.jpg"), new DateTime(2022, 3, 1));

            Run("-cleanup", workFolderPath).ExitCode.Should().Be(0);

            File.Exists(gone).Should().BeFalse();
            File.Exists(other).Should().BeTrue();
            File.Exists(Path.Combine(workFolderPath, "other.jpg")).Should().BeTrue();
        }

        // With the JPG and RAW folders of the configurations file given: here the RAWs beside their JPGs
        [Test]
        public void FolderInfoAndCleanupTakeTheFoldersOfTheConfigurationsFile()
        {
            var configFile = Path.Combine(tempFolderPath, "beside.json");
            File.WriteAllText(configFile, """{ "FormatVersion": 3, "RawFolder": "" }""");
            var gone = Path.Combine(workFolderPath, "gone.cr3");
            var other = Path.Combine(workFolderPath, "other.cr3");
            CreateFile(gone, new DateTime(2022, 3, 1));
            CreateFile(other, new DateTime(2022, 3, 1));
            CreateFile(Path.Combine(workFolderPath, "other.jpg"), new DateTime(2022, 3, 1));

            var info = Run("-folderinfo", workFolderPath, "-configfile", configFile);
            info.ExitCode.Should().Be(0);
            info.Lines.Should().Contain("    RAW files whose JPG is gone: 1 (Cleanup would delete them)");
            info.Lines.Should().NotContain(line => line.Contains(" has no effect with "));

            var cleanup = Run("-cleanup", workFolderPath, "-configfile", configFile);
            cleanup.ExitCode.Should().Be(0);
            cleanup.Lines.Should().NotContain(line => line.Contains(" has no effect with "));
            File.Exists(gone).Should().BeFalse();
            File.Exists(other).Should().BeTrue();
        }

        [Test]
        public void CleanupSimulation()
        {
            // -simulate: the same RAW file would go, but nothing is deleted, and the output says what a cleanup would delete
            var gone = Path.Combine(workFolderPath, "RAW", "gone.cr3");
            CreateFile(gone, new DateTime(2022, 3, 1));
            CreateFile(Path.Combine(workFolderPath, "RAW", "other.cr3"), new DateTime(2022, 3, 1));
            CreateFile(Path.Combine(workFolderPath, "other.jpg"), new DateTime(2022, 3, 1));

            var run = Run("-cleanup", workFolderPath, "-simulate", "-verbose");

            run.ExitCode.Should().Be(0);
            File.Exists(gone).Should().BeTrue();
            run.Lines.Should().Contain(line => line.Contains($"Would delete raw file: {gone}"));
            run.Lines.Should().Contain(line => line.Contains(" finished: 1 raw, 0 hash, 0 error and 0 XMP sidecar files would be deleted."));
            run.Lines.Should().NotContain(line => line.Contains(" has no effect with "), "Cleanup takes -simulate");
        }

        [Test]
        public void LibraryAddsAFolderAndThenUpdatesIt()
        {
            // A program of its own, as the library stays beside its configurations
            var copy = Path.Combine(tempFolderPath, "fdr-with-a-library");
            CopyFdr(copy, $$"""{ "FormatVersion": 1, {{LibrarySettingOf(copy)}}, "RateSettings": {{TestRateSettings}} }""");
            CreateJpg(Path.Combine(workFolderPath, "240517_001.jpg"), 60, 40);
            CreateJpg(Path.Combine(workFolderPath, "240517_001c.jpg"), 30, 20);

            var empty = RunFdr(copy, "-library");
            empty.ExitCode.Should().Be(2);
            empty.Lines.Should().Contain("Error: The library has no folders yet. Update a folder first, which adds it to the library.");
            RunFdr(copy, "-library", Path.Combine(workFolderPath, "nothing")).ExitCode.Should().Be(2);

            var added = RunFdr(copy, "-library", workFolderPath);
            added.ExitCode.Should().Be(0);
            added.Lines.Should().Contain(["Added to the library: " + workFolderPath, "Photo files: 2 new", "The library has 2 photo files of 1 pictures"]);
            File.Exists(LibraryOf(copy)).Should().BeTrue();

            File.Delete(Path.Combine(workFolderPath, "240517_001c.jpg"));
            var updated = RunFdr(copy, "-library");
            updated.ExitCode.Should().Be(0);
            updated.Lines.Should().Contain(["Photo files: 1 missing now", "The library has 2 photo files of 1 pictures, 1 of the files missing"]);
        }

        [Test]
        public void LibraryDoesntStartAnEmptyOneWhileThereIsABackup()
        {
            var copy = Path.Combine(tempFolderPath, "fdr-with-a-backup");
            var backup = Path.Combine(copy, "library.backup.db");
            CopyFdr(copy, $$"""{ "FormatVersion": 1, {{LibrarySettingOf(copy)}}, "LibraryBackupFolder": {{JsonConvert.ToString(copy)}}, "RateSettings": {{TestRateSettings}} }""");
            CreateJpg(Path.Combine(workFolderPath, "240517_001.jpg"), 60, 40);
            RunFdr(copy, "-library", workFolderPath).ExitCode.Should().Be(0, "there's no backup yet");
            File.Move(LibraryOf(copy), backup);

            var run = RunFdr(copy, "-library", workFolderPath);

            run.ExitCode.Should().Be(2);
            run.Lines.Should().Contain($"Error: There's no library at {LibraryOf(copy)}, but there's a backup of one: {backup}. The web's Library page can start the library from it, or start an empty one.");
            File.Exists(LibraryOf(copy)).Should().BeFalse();
        }

        [Test]
        public void FolderInfo()
        {
            File.WriteAllBytes(Path.Combine(workFolderPath, "a.cr3"), new byte[100]);

            var run = Run("-folderinfo", workFolderPath);

            run.ExitCode.Should().Be(0);
            run.Lines.Should().Contain("    Sum: 1 files 100B");
        }

        [Test]
        public void RenameWithItsConfig()
        {
            File.WriteAllText(Path.Combine(workFolderPath, "a.cr3"), "a");
            File.WriteAllText(Path.Combine(workFolderPath, "b.cr3"), "b");

            var run = Run("-rename", workFolderPath, "-config", "x", "-verbose");

            run.ExitCode.Should().Be(0);
            Directory.GetFiles(workFolderPath).Select(file => Path.GetFileName(file)).Should().BeEquivalentTo("a_x.cr3", "b_x.cr3");
            run.Lines.Should().Contain(line => line.TrimStart().StartsWith("Moving file "), "-verbose shows the details");
        }

        [Test]
        public void RenameSimulation()
        {
            // -simulate: each file with the name it would get, without -verbose, and nothing renamed. Its output goes to a file
            // here, which holds only the lines: no progress, which nothing would overwrite there.
            File.WriteAllText(Path.Combine(workFolderPath, "a.cr3"), "a");
            File.WriteAllText(Path.Combine(workFolderPath, "b.cr3"), "b");

            var run = Run("-rename", workFolderPath, "-config", "x", "-simulate");

            run.ExitCode.Should().Be(0);
            Directory.GetFiles(workFolderPath).Select(file => Path.GetFileName(file)).Should().BeEquivalentTo("a.cr3", "b.cr3");
            run.Lines.Should().Contain("a.cr3 -> a_x.cr3").And.Contain("b.cr3 -> b_x.cr3");
            run.Lines.Should().Contain(line => line.Contains(" finished: 2 files would be renamed, 0 keep their names."));
            run.Lines.Should().NotContain(line => line.Contains(" has no effect with "), "Rename takes -simulate");
            run.Output.Should().NotMatchRegex(@"\d+ / \d+ = \d+%");
            run.Output.Replace(Environment.NewLine, "\n").Should().NotContain("\r", "nothing overwrites a line in a file").And.NotContain(" \n");
        }

        [Test]
        public void AFailedRunEndsWithExitCode2AndTheStackTraceOnlyWithVerbose()
        {
            // Two files can't both be named "same": with StopOnError, the default, the check before the moves stops the rename with
            // an error, and both keep their names
            File.WriteAllText(Path.Combine(workFolderPath, "a.cr3"), "a");
            File.WriteAllText(Path.Combine(workFolderPath, "b.cr3"), "b");

            var run = Run("-rename", workFolderPath, "-config", "same");
            run.ExitCode.Should().Be(2);
            run.Lines.Should().Contain(line => line.StartsWith("Error: Failed to rename "));
            run.Lines.Should().NotContain(line => line.TrimStart().StartsWith("at "));

            // So the next run finds the same clash
            var verbose = Run("-rename", workFolderPath, "-config", "same", "-verbose");
            verbose.ExitCode.Should().Be(2);
            verbose.Lines.Should().Contain(line => line.TrimStart().StartsWith("at FDR."));
        }

        [Test]
        public void ARenameThatLeavesFilesBehindEndsWithExitCode3()
        {
            // The same clash without StopOnError: the run finishes, but the two files keep their old names, which a script has to
            // learn from the exit code
            var configFile = Path.Combine(tempFolderPath, "go-on.json");
            File.WriteAllText(configFile, """{ "RenameConfigs": { "same": { "FilenamePattern": "same", "StopOnError": false } } }""");
            File.WriteAllText(Path.Combine(workFolderPath, "a.cr3"), "a");
            File.WriteAllText(Path.Combine(workFolderPath, "b.cr3"), "b");

            var run = Run("-rename", workFolderPath, "-config", "same", "-configfile", configFile);

            run.ExitCode.Should().Be(3);
            run.Lines.Should().Contain(line => line.Contains(" folder resulted in 2 errors: 0 files were renamed."));
            Directory.GetFiles(workFolderPath).Select(file => Path.GetFileName(file)).Should().BeEquivalentTo("a.cr3", "b.cr3");
        }

        [Test]
        public void ResizeWithItsConfigAndForce()
        {
            CreateJpg(Path.Combine(workFolderPath, "photo.jpg"), 200, 100);
            var resized = Path.Combine(workFolderPath, "small", "photo.jpg");

            Run("-resize", workFolderPath, "-config", "small").ExitCode.Should().Be(0);
            Image.Identify(resized).Height.Should().Be(50);

            // The resized photo is there now: without -force that's an error naming the option, with -force it's overwritten
            var again = Run("-resize", workFolderPath, "-config", "small");
            again.ExitCode.Should().Be(2);
            again.Lines.Should().Contain(line => line.Contains("Destination file already exists, use -force to overwrite it"));

            File.Delete(resized);
            CreateJpg(resized, 10, 10);
            Run("-resize", workFolderPath, "-config", "small", "-force").ExitCode.Should().Be(0);
            Image.Identify(resized).Height.Should().Be(50);
        }

        [Test]
        public void ConvertWithItsConfig()
        {
            // The RAW gets its JPG, with the configuration's extension case, and the JPG its hash file; run again, the RAW has its
            // JPG, which is no error
            File.WriteAllBytes(Path.Combine(workFolderPath, "photo.CRW"), Crw(64, 48));

            Run("-convert", workFolderPath, "-config", "jpg").ExitCode.Should().Be(0);
            Directory.GetFiles(workFolderPath).Select(file => Path.GetFileName(file)).Should().BeEquivalentTo("photo.CRW", "photo.JPG", ".photo.JPG.md5");
            Image.Identify(Path.Combine(workFolderPath, "photo.JPG")).Width.Should().Be(64);

            var again = Run("-convert", workFolderPath, "-config", "jpg");
            again.ExitCode.Should().Be(0);
            again.Lines.Should().Contain(line => line.Contains(" folder succeeded: 0 files were converted, 1 skipped as they have a JPG."));
        }

        // A CRW: its header, then one heap holding the JPEG from the raw data and its table, whose place the last 4 bytes give
        private static byte[] Crw(int width, int height)
        {
            byte[] jpeg;
            using (var image = new Image<Rgba32>(width, height))
            using (var stream = new MemoryStream())
            {
                image.SaveAsJpeg(stream);
                jpeg = stream.ToArray();
            }
            var header = new byte[26];
            header[0] = (byte)'I';
            header[1] = (byte)'I';
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(2, 4), 26);
            Encoding.ASCII.GetBytes("HEAPCCDR").CopyTo(header, 6);
            var table = new byte[2 + 10 + 4];
            BinaryPrimitives.WriteUInt16LittleEndian(table.AsSpan(0, 2), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(table.AsSpan(2, 2), 0x2007);
            BinaryPrimitives.WriteUInt32LittleEndian(table.AsSpan(4, 4), (uint)jpeg.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(table.AsSpan(8, 4), 0);
            BinaryPrimitives.WriteUInt32LittleEndian(table.AsSpan(12, 4), (uint)jpeg.Length);
            return header.Concat(jpeg).Concat(table).ToArray();
        }

        [Test]
        public void ImportWithAndWithoutItsActions()
        {
            // -auto takes the only import configuration, whose rename action names the photos {name}_x; -noactions leaves it out
            var dcim = Path.Combine(workFolderPath, "DCIM");
            CreateFile(Path.Combine(dcim, "100CANON", "01.cr3"), new DateTime(2022, 3, 1, 10, 0, 0));
            var day = Path.Combine(destinationFolderPath, "20220301");

            Run("-import", dcim, "-auto", "-noactions").ExitCode.Should().Be(0);
            Directory.GetFiles(day).Select(file => Path.GetFileName(file)).Should().Equal("100CANON_01.cr3");

            Directory.Delete(day, true);
            Run("-import", dcim, "-auto").ExitCode.Should().Be(0);
            Directory.GetFiles(day).Select(file => Path.GetFileName(file)).Should().Equal("100CANON_01_x.cr3");
        }

        [Test]
        public void ImportWithAVariable()
        {
            // The destination root has a variable, whose value the configurations file gives
            var configFile = Path.Combine(tempFolderPath, "variables.json");
            File.WriteAllText(configFile, $$"""{ "Variables": { "temp": {{JsonConvert.ToString(tempFolderPath)}} }, "ImportConfigs": { "import": { "Name": "import", "DestRoot": "<temp>/destination", "DestStructure": "date", "DateFormat": "yyyyMMdd" } } }""");
            var dcim = Path.Combine(workFolderPath, "DCIM");
            CreateFile(Path.Combine(dcim, "100CANON", "01.cr3"), new DateTime(2022, 3, 1, 10, 0, 0));

            Run("-import", dcim, "-auto", "-configfile", configFile).ExitCode.Should().Be(0);
            Directory.GetFiles(Path.Combine(destinationFolderPath, "20220301")).Select(file => Path.GetFileName(file)).Should().Equal("100CANON_01.cr3");
        }

        [Test]
        public void ImportWithoutAutoAndWithoutAKeyboardIsAborted()
        {
            // Without -auto the import asks which source; with no keyboard (e.g. a script) that counts as aborted
            var dcim = Path.Combine(workFolderPath, "DCIM");
            CreateFile(Path.Combine(dcim, "100CANON", "01.cr3"), new DateTime(2022, 3, 1, 10, 0, 0));

            var run = Run("-import", dcim);

            run.ExitCode.Should().Be(2);
            run.Lines.Should().Contain("Import aborted...");
            Directory.GetDirectories(destinationFolderPath).Should().BeEmpty();
        }
    }
}
