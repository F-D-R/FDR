using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using AwesomeAssertions;
using SixLabors.ImageSharp;

namespace FDR.Test
{
    // Each command runs, with the options that matter for it. What the operations do in detail is the library tests' part.
    [TestFixture]
    public class CommandsTest : FdrExeTestBase
    {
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
            // A RAW file whose JPG is gone goes, as the folder above has other JPGs
            var gone = Path.Combine(workFolderPath, "RAW", "gone.cr3");
            CreateFile(gone, new DateTime(2022, 3, 1));
            CreateFile(Path.Combine(workFolderPath, "other.jpg"), new DateTime(2022, 3, 1));

            Run("-cleanup", workFolderPath).ExitCode.Should().Be(0);

            File.Exists(gone).Should().BeFalse();
            File.Exists(Path.Combine(workFolderPath, "other.jpg")).Should().BeTrue();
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
