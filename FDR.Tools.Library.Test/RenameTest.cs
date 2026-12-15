using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using AwesomeAssertions;
using NUnit.Framework.Internal;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class RenameTest : TempFolderTestBase
    {
        [Test]
        public void RenameFilesInFolderToSameName()
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();
            config.FilenamePattern = "samename";

            files.Add(tempFolderPath, "aaa.pri", tempFolderPath, "samename.pri", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "bbb.pri", tempFolderPath, "bbb.pri", new DateTime(2000, 1, 2));
            files.CreateFiles();

            // The clash is found before anything moves (item 27): the run stops, and both files keep their names
            System.Action rename = () => new Rename(reporter).RenameFilesInFolder(tempFolder, config);
            rename.Should().Throw<IOException>().WithMessage("Failed to rename ???.pri to samename.pri: 2 files would get that name");
            tempFolder.GetFiles().Select(f => f.Name).Should().BeEquivalentTo("aaa.pri", "bbb.pri");
        }

        [Test]
        public void RenameFilesInFolderToSameNameStopOnErrorFalse()
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();
            config.FilenamePattern = "samename";
            config.StopOnError = false;

            files.Add(tempFolderPath, "aaa.pri", tempFolderPath, "aaa.pri", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "bbb.pri", tempFolderPath, "bbb.pri", new DateTime(2000, 1, 2));
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, config);

            // Two files would get the same name: the check before the moves finds it (item 27), so neither of them gets it
            // (before, either could win, as the files are moved in parallel), and both are reported as errors, as they weren't
            // renamed (so the run ends with exit code 3)
            files.Validate();
            tempFolder.GetFiles().Should().HaveCount(2);
            var errors = reporter.Of(MessageType.Error);
            errors.Should().HaveCount(3);
            errors.Take(2).Should().BeEquivalentTo("Failed to rename aaa.pri to samename.pri: 2 files would get that name", "Failed to rename bbb.pri to samename.pri: 2 files would get that name");
            errors[2].Should().Contain("folder resulted in 2 errors: 0 files were renamed.");
            reporter.Of(MessageType.Warning).Should().BeEmpty();
        }

        [Test]
        public void RenameFilesInFolderWithLowerCaseFileUpperCaseFilter()
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();
            config.FileFilter = "A*.PR*";
            config.FilenamePattern = "{cdate:yyMMdd}_{counter:2}";

            files.Add(tempFolderPath, "aaa.pri", tempFolderPath, "000101_01.pri", new DateTime(2000, 1, 1));
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, config);

            files.Validate();
        }

        [Test]
        public void RenameFilesInFolderWithUpperCaseFileLowerCaseFilter()
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();
            config.FileFilter = "a*.pr*";
            config.FilenamePattern = "{cdate:yyMMdd}_{counter:2}";

            files.Add(tempFolderPath, "AAA.PRI", tempFolderPath, "000101_01.pri", new DateTime(2000, 1, 1));
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, config);

            files.Validate();
        }

        [Test]
        public void RenameFilesInFolderWithLowerCaseFilePlusAdditionalUpperCaseFilter()
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();
            config.FileFilter = "*.PR*";
            config.FilenamePattern = "{cdate:yyMMdd}_{counter:2}";

            files.Add(tempFolderPath, "1.pri", tempFolderPath, "000101_01.pri", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "1.se1", tempFolderPath, "000101_01.se1");
            files.Add(tempFolderPath, "1.se2", tempFolderPath, "000101_01.se2");
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, config);

            files.Validate();
        }

        [Test]
        public void RenameFilesInFolderWithUpperCaseFilePlusAdditionalLowerCaseFilter()
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();
            config.FileFilter = "*.pr*";
            config.FilenamePattern = "{cdate:yyMMdd}_{counter:2}";

            files.Add(tempFolderPath, "1.PRI", tempFolderPath, "000101_01.pri", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "1.SE1", tempFolderPath, "000101_01.se1");
            files.Add(tempFolderPath, "1.SE2", tempFolderPath, "000101_01.se2");
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, config);

            files.Validate();
        }

        [Test]
        public void RenameFilesInFolderWithoutAdditional()
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();
            config.FileFilter = "*.PR*";
            config.FilenamePattern = "{cdate:yyMMdd}_{counter:2}";

            files.Add(tempFolderPath, "4.pr2", tempFolderPath, "020304_02.pr2", new DateTime(2002, 3, 4));
            files.Add(tempFolderPath, "3.pr1", tempFolderPath, "010204_01.pr1", new DateTime(2001, 2, 4));
            files.Add(tempFolderPath, "2.ot1", tempFolderPath, "2.ot1");
            files.Add(tempFolderPath, "1.ot2", tempFolderPath, "1.ot2");
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, config);

            files.Validate();
        }

        [Test]
        public void RenameFilesInFolderWithoutAdditionalToChildFolder()
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();
            config.FileFilter = "*.PR1|*.PR2";
            config.FilenamePattern = "child1/{cdate:yyMMdd}_{counter:2}";
            var childFolderPath = Path.Combine(tempFolderPath, "child1");

            files.Add(tempFolderPath, "4.pr2", childFolderPath, "020304_02.pr2", new DateTime(2002, 3, 4));
            files.Add(tempFolderPath, "3.pr1", childFolderPath, "010204_01.pr1", new DateTime(2001, 2, 4));
            files.Add(tempFolderPath, "2.ot2", tempFolderPath, "2.ot2");
            files.Add(tempFolderPath, "1.ot1", tempFolderPath, "1.ot1");
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, config);

            files.Validate();
        }

        [Test]
        public void RenameFilesInFolderWithAdditional()
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();
            config.FileFilter = "*.PR*";
            config.FilenamePattern = "{cdate:yyMMdd}_{counter:2}";

            files.Add(tempFolderPath, "3.pr3", tempFolderPath, "020304_02.pr3", new DateTime(2002, 3, 4));
            files.Add(tempFolderPath, "2.pr2", tempFolderPath, "010204_01.pr2", new DateTime(2001, 2, 4));
            files.Add(tempFolderPath, "2.se1", tempFolderPath, "010204_01.se1");
            files.Add(tempFolderPath, "2.se2", tempFolderPath, "010204_01.se2");
            files.Add(tempFolderPath, "1.oth", tempFolderPath, "1.oth");
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, config);

            files.Validate();
        }

        [Test]
        public void RenameFilesInFolderWithAdditionalToChildFolder()
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();
            config.FileFilter = "*.PR*";
            config.FilenamePattern = "child2/{cdate:yyMMdd}_{counter:2}";
            var childFolderPath = Path.Combine(tempFolderPath, "child2");

            files.Add(tempFolderPath, "3.pr3", childFolderPath, "020304_02.pr3", new DateTime(2002, 3, 4));
            files.Add(tempFolderPath, "2.pr2", childFolderPath, "010204_01.pr2", new DateTime(2001, 2, 4));
            files.Add(tempFolderPath, "2.se1", childFolderPath, "010204_01.se1");
            files.Add(tempFolderPath, "2.se2", childFolderPath, "010204_01.se2");
            files.Add(tempFolderPath, "1.oth", tempFolderPath, "1.oth");
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, config);

            files.Validate();
        }

        [Test]
        public void RenameFilesInFolderAdditionalFilesTrue()
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();
            config.FileFilter = "*.PR*";
            config.AdditionalFiles = true;
            config.FilenamePattern = "{cdate:yyMMdd}_{counter:2}";

            files.Add(tempFolderPath, "1.pr1", tempFolderPath, "010101_01.pr1", new DateTime(2001, 1, 1));
            files.Add(tempFolderPath, "1.se1", tempFolderPath, "010101_01.se1");
            files.Add(tempFolderPath, "2.pr2", tempFolderPath, "020202_02.pr2", new DateTime(2002, 2, 2));
            files.Add(tempFolderPath, "2.se2", tempFolderPath, "020202_02.se2");
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, config);

            files.Validate();
        }

        [Test]
        public void RenameFilesInFolderAdditionalFilesFalse()
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();
            config.FileFilter = "*.PR*";
            config.AdditionalFiles = false;
            config.FilenamePattern = "{cdate:yyMMdd}_{counter:2}";

            files.Add(tempFolderPath, "1.pr1", tempFolderPath, "010101_01.pr1", new DateTime(2001, 1, 1));
            files.Add(tempFolderPath, "1.se1", tempFolderPath, "1.se1");
            files.Add(tempFolderPath, "2.pr2", tempFolderPath, "020202_02.pr2", new DateTime(2002, 2, 2));
            files.Add(tempFolderPath, "2.se2", tempFolderPath, "2.se2");
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, config);

            files.Validate();
        }

        [Test]
        public void RenameFilesInFolderWithAdditionalMatchingFileFilter()
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();
            config.FileFilter = "*.*";
            config.FilenamePattern = "{cdate:yyMMdd}_{counter:2}";

            files.Add(tempFolderPath, "2.pr2", tempFolderPath, "000304_01.pr2", new DateTime(2000, 3, 4));
            files.Add(tempFolderPath, "1.pr1", tempFolderPath, "010204_02.pr1", new DateTime(2001, 2, 4));
            files.Add(tempFolderPath, "1.se1", tempFolderPath, "010204_02.se1");
            files.Add(tempFolderPath, "1.se2", tempFolderPath, "010204_02.se2");
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, config);

            files.Validate();
        }

        [Test]
        public void RenameFilesInFolderWithAdditionalMatchingFileFilterPlus()
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();
            config.FileFilter = "*.*";
            config.FilenamePattern = "{cdate:yyMMdd}_{counter:2}";

            files.Add(tempFolderPath, "3.pr1", tempFolderPath, "010204_02.pr1", new DateTime(2001, 2, 4));
            files.Add(tempFolderPath, "3.se1", tempFolderPath, "010204_02.se1");
            files.Add(tempFolderPath, "3.se2", tempFolderPath, "010204_02.se2");
            files.Add(tempFolderPath, "2.se1", tempFolderPath, "020405_03.se1", new DateTime(2002, 4, 5));
            files.Add(tempFolderPath, "1.pr2", tempFolderPath, "000304_01.pr2", new DateTime(2000, 3, 4));
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, config);

            files.Validate();
        }

        [Test]
        public void RenameFilesInFolderWithYoungerAdditionalMatchingFileFilter()
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();
            config.FileFilter = "*.*";
            config.FilenamePattern = "{cdate:yyMMdd}_{counter:2}";

            files.Add(tempFolderPath, "2.pr2", tempFolderPath, "000304_01.pr2", new DateTime(2000, 3, 4));
            files.Add(tempFolderPath, "1.pr1", tempFolderPath, "010204_02.pr1", new DateTime(2001, 2, 4));
            files.Add(tempFolderPath, "1.se1", tempFolderPath, "010204_02.se1", new DateTime(2001, 2, 6));
            files.Add(tempFolderPath, "1.se2", tempFolderPath, "010204_02.se2", new DateTime(2001, 2, 5));
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, config);

            files.Validate();
        }

        [Test]
        public void RenameFilesInFolderWithOlderAdditionalMatchingFileFilter()
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();
            config.FileFilter = "*.*";
            config.FilenamePattern = "{cdate:yyMMdd}_{counter:2}";

            files.Add(tempFolderPath, "2.pr2", tempFolderPath, "000304_01.pr2", new DateTime(2000, 3, 4));
            files.Add(tempFolderPath, "1.pr1", tempFolderPath, "010202_02.pr1", new DateTime(2001, 2, 4));
            files.Add(tempFolderPath, "1.se1", tempFolderPath, "010202_02.se1", new DateTime(2001, 2, 3));
            files.Add(tempFolderPath, "1.se2", tempFolderPath, "010202_02.se2", new DateTime(2001, 2, 2));
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, config);

            files.Validate();
        }

        [Test]
        public void RenameFilesInFolderWithOverlappingNames()
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();
            config.FileFilter = "*.*";
            config.AdditionalFiles = true;
            config.FilenamePattern = "{cdate:yyMMdd}_{counter:2}";

            files.Add(tempFolderPath, "1.pr1", tempFolderPath, "010103_03.pr1", new DateTime(2001, 1, 3));
            files.Add(tempFolderPath, "11.pr2", tempFolderPath, "010102_02.pr2", new DateTime(2001, 1, 2));
            files.Add(tempFolderPath, "11 1.pr3", tempFolderPath, "010101_01.pr3", new DateTime(2001, 1, 1));
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, config);

            files.Validate();
        }

        [Test]
        public void RenameFilesInFolderWithAutoCounterLength1()
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();
            config.FileFilter = "*.*";
            config.FilenamePattern = "{cdate:yyMMdd}_{counter:auto}";

            files.Add(tempFolderPath, "4.pri", tempFolderPath, "000101_1.pri", new DateTime(2000, 1, 1, 0, 0, 1));
            files.Add(tempFolderPath, "3.pri", tempFolderPath, "000101_2.pri", new DateTime(2000, 1, 1, 0, 0, 2));
            files.Add(tempFolderPath, "2.pri", tempFolderPath, "000101_3.pri", new DateTime(2000, 1, 1, 0, 0, 3));
            files.Add(tempFolderPath, "1.pri", tempFolderPath, "000101_4.pri", new DateTime(2000, 1, 1, 0, 0, 4));
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, config);

            files.Validate();
        }

        [Test]
        public void RenameCancelledBeforeMovingRenamesNothing()
        {
            // Cancelled while the EXIF dates are loaded (a counter needs them for the order) or while the names are calculated: no file is renamed
            files.Add(tempFolderPath, "1.pri", tempFolderPath, "1.pri", new DateTime(2000, 1, 1, 0, 0, 1));
            files.Add(tempFolderPath, "2.pri", tempFolderPath, "2.pri", new DateTime(2000, 1, 1, 0, 0, 2));
            files.CreateFiles();

            foreach (var (pattern, stepStart, stepEnd) in new[] { ("{cdate:yyMMdd}_{counter:auto}", "Loading EXIF date", "Loaded EXIF"), ("{name}_x", "Calculating new location", "Calculated") })
            {
                using var tokenSource = new CancellationTokenSource();
                reporter.CancelAt(tokenSource, stepStart, 1, MessageType.Detail);
                var config = new RenameConfig() { FilenamePattern = pattern };
                var before = reporter.Messages.Count;
                System.Action rename = () => new Rename(reporter).RenameFilesInFolder(tempFolder, config, null, false, tokenSource.Token);
                rename.Should().Throw<OperationCanceledException>().WithMessage("Rename cancelled! 0 files were renamed so far.");
                reporter.Messages.Skip(before).Select(m => m.Message).Should().NotContain(m => m.StartsWith(stepEnd), "a stopped step doesn't say it's done");
            }

            files.Validate();
            reporter.Of(MessageType.Success).Should().BeEmpty();
        }

        [Test]
        public void TheAdditionalFilesDatesAreLoadedWithTheOthers()
        {
            // A group is named after its oldest file, so the rename needs the EXIF date of the additional files too (e.g. the
            // CR3 of a JPG). They're loaded with the filtered files, 8 at a time, not one by one while the names are
            // calculated: on a NAS each takes about 50 ms. Stopped when the calculation starts, all of them are loaded.
            files.Add(tempFolderPath, "1.jpg", tempFolderPath, "1.jpg", new DateTime(2000, 1, 1, 0, 0, 1));
            files.Add(tempFolderPath, "1.cr3", tempFolderPath, "1.cr3", new DateTime(2000, 1, 1, 0, 0, 1));
            files.Add(tempFolderPath, "2.jpg", tempFolderPath, "2.jpg", new DateTime(2000, 1, 1, 0, 0, 2));
            files.Add(tempFolderPath, "2.cr3", tempFolderPath, "2.cr3", new DateTime(2000, 1, 1, 0, 0, 2));
            files.Add(tempFolderPath, "3.cr3", tempFolderPath, "3.cr3", new DateTime(2000, 1, 1, 0, 0, 3));
            files.CreateFiles();

            var allFiles = new System.Collections.Generic.List<ExifFile>();
            using var tokenSource = new CancellationTokenSource();
            reporter.CancelAt(tokenSource, "Calculating new location", 1, MessageType.Detail);
            var config = new RenameConfig() { FileFilter = "*.jpg", FilenamePattern = "{edate:yyMMdd}_{name}" };
            System.Action rename = () => new Rename(reporter).RenameFilesInFolder(tempFolder, config, allFiles, false, tokenSource.Token);
            rename.Should().Throw<OperationCanceledException>();

            reporter.Messages.Select(m => m.Message).Should().Contain("Loaded EXIF date of 4 files.", "the two JPGs and their CR3s, not the CR3 without a JPG");
            allFiles.Where(f => f.Name != "3.cr3").Should().HaveCount(4).And.OnlyContain(f => f.IsExifLoaded);
            allFiles.Single(f => f.Name == "3.cr3").IsExifLoaded.Should().BeFalse();
            files.Validate();
        }

        [Test]
        public void AMoveWithoutDatesReadsNoExif()
        {
            // The RAWs into RAW: without a date or a counter in the pattern and without the additional files, nothing needs the
            // EXIF, which a NAS would give one file at a time, about 350 ms each for 2,181 RAWs
            var raw = Path.Combine(tempFolderPath, "RAW");
            files.Add(tempFolderPath, "1.jpg", tempFolderPath, "1.jpg", new DateTime(2000, 1, 1, 0, 0, 1));
            files.Add(tempFolderPath, "1.cr3", raw, "1.cr3", new DateTime(2000, 1, 1, 0, 0, 1));
            files.Add(tempFolderPath, "2.cr3", raw, "2.cr3", new DateTime(2000, 1, 1, 0, 0, 2));
            files.CreateFiles();

            var allFiles = new System.Collections.Generic.List<ExifFile>();
            var config = new RenameConfig() { FileFilter = "*.cr3", FilenamePattern = "RAW/{name}", AdditionalFiles = false };
            new Rename(reporter).RenameFilesInFolder(tempFolder, config, allFiles);

            allFiles.Should().HaveCount(3).And.OnlyContain(f => !f.IsExifLoaded);
            files.Validate();
        }

        [Test]
        public void RenameCancelledWhileMovingStopsBetweenFiles()
        {
            // Cancelled when the second file is moved: the files already being moved finish, no new ones start
            for (int n = 1; n <= 24; n++)
                files.Add(tempFolderPath, $"{n:00}.pri", tempFolderPath, $"{n:00}_x.pri", new DateTime(2000, 1, 1, 0, 0, n));
            files.CreateFiles();

            using var tokenSource = new CancellationTokenSource();
            reporter.CancelAt(tokenSource, "Moving file ", 2);
            var config = new RenameConfig() { FilenamePattern = "{name}_x" };
            System.Action rename = () => new Rename(reporter).RenameFilesInFolder(tempFolder, config, null, false, tokenSource.Token);
            var message = rename.Should().Throw<OperationCanceledException>().Which.Message;

            // Each file is either renamed or untouched, and the message counts the renamed ones
            Enumerable.Range(1, 24).Should().OnlyContain(n => File.Exists(Path.Combine(tempFolderPath, $"{n:00}_x.pri")) != File.Exists(Path.Combine(tempFolderPath, $"{n:00}.pri")));
            var renamed = Enumerable.Range(1, 24).Count(n => File.Exists(Path.Combine(tempFolderPath, $"{n:00}_x.pri")));
            renamed.Should().BeInRange(2, 23);
            message.Should().Be($"Rename cancelled! {renamed} files were renamed so far.");
            reporter.Of(MessageType.Status).Should().NotContain(m => m.StartsWith("Renamed"), "a stopped step doesn't say it's done");
            reporter.Of(MessageType.Success).Should().BeEmpty();
        }

        [Test]
        public void RenameFilesInFolderWithAutoCounterKeepsTheConfig()
        {
            // {counter:auto} gets a fixed number of digits for the run, but the configuration (maybe shared) doesn't change
            var config = new RenameConfig() { FilenamePattern = "{cdate:yyMMdd}_{counter:auto}" };
            files.Add(tempFolderPath, "1.pri", tempFolderPath, "000101_1.pri", new DateTime(2000, 1, 1, 0, 0, 1));
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, config);

            files.Validate();
            config.FilenamePattern.Should().Be("{cdate:yyMMdd}_{counter:auto}");

            // Not even when the rename stops with an error ({name:5,5} starts after the end of "2")
            config.FilenamePattern = "{counter:auto}_{name:5,5}";
            File.WriteAllText(Path.Combine(tempFolderPath, "2.pri"), "");
            System.Action rename = () => new Rename(reporter).RenameFilesInFolder(tempFolder, config);
            rename.Should().Throw<IOException>();
            config.FilenamePattern.Should().Be("{counter:auto}_{name:5,5}");
        }

        [TestCase("{COUNTER:auto}")]
        [TestCase("{Counter:AUTO}")]
        public void TheAutoCounterInAnyLetterCase(string counter)
        {
            // The placeholders are found in any letter case, so is auto: 10 files get two digits
            for (int n = 1; n <= 10; n++)
                files.Add(tempFolderPath, $"{n}.pri", tempFolderPath, $"x{n:D2}.pri", new DateTime(2000, 1, 1, 0, 0, n));
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "x" + counter });

            files.Validate();
        }

        [Test]
        public void TheAutoCounterCountsAPhotoWithItsAdditionalFilesOnce()
        {
            // A RAW and its JPG take one number, so 9 pairs need one digit, not the two of their 18 files
            for (int n = 1; n <= 9; n++)
            {
                var date = new DateTime(2000, 1, 1, 0, 0, n);
                files.Add(tempFolderPath, $"img_{n}.cr3", tempFolderPath, $"x{n}.cr3", date);
                files.Add(tempFolderPath, $"img_{n}.jpg", tempFolderPath, $"x{n}.jpg", date);
            }
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "x{counter:auto}", AdditionalFiles = true });

            files.Validate();
        }

        [Test]
        public void WithoutTheAdditionalFilesTheAutoCounterCountsEachFile()
        {
            // Each file takes a number of its own then, so 9 pairs need two digits
            for (int n = 1; n <= 9; n++)
            {
                var date = new DateTime(2000, 1, 1, 0, 0, n);
                files.Add(tempFolderPath, $"img_{n}.cr3", tempFolderPath, $"x{2 * n - 1:D2}.cr3", date);
                files.Add(tempFolderPath, $"img_{n}.jpg", tempFolderPath, $"x{2 * n:D2}.jpg", date);
            }
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "x{counter:auto}", AdditionalFiles = false });

            files.Validate();
        }

        [Test]
        public void RenameFilesInFolderWithAutoCounterLength2()
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();
            config.FileFilter = "*.*";
            config.FilenamePattern = "{cdate:yyMMdd}_{counter:auto}";

            files.Add(tempFolderPath, "12.pri", tempFolderPath, "000101_01.pri", new DateTime(2000, 1, 1, 0, 0, 1));
            files.Add(tempFolderPath, "11.pri", tempFolderPath, "000101_02.pri", new DateTime(2000, 1, 1, 0, 0, 2));
            files.Add(tempFolderPath, "10.pri", tempFolderPath, "000101_03.pri", new DateTime(2000, 1, 1, 0, 0, 3));
            files.Add(tempFolderPath, "09.pri", tempFolderPath, "000101_04.pri", new DateTime(2000, 1, 1, 0, 0, 4));
            files.Add(tempFolderPath, "08.pri", tempFolderPath, "000101_05.pri", new DateTime(2000, 1, 1, 0, 0, 5));
            files.Add(tempFolderPath, "07.pri", tempFolderPath, "000101_06.pri", new DateTime(2000, 1, 1, 0, 0, 6));
            files.Add(tempFolderPath, "06.pri", tempFolderPath, "000101_07.pri", new DateTime(2000, 1, 1, 0, 0, 7));
            files.Add(tempFolderPath, "05.pri", tempFolderPath, "000101_08.pri", new DateTime(2000, 1, 1, 0, 0, 8));
            files.Add(tempFolderPath, "04.pri", tempFolderPath, "000101_09.pri", new DateTime(2000, 1, 1, 0, 0, 9));
            files.Add(tempFolderPath, "03.pri", tempFolderPath, "000101_10.pri", new DateTime(2000, 1, 1, 0, 0, 10));
            files.Add(tempFolderPath, "02.pri", tempFolderPath, "000101_11.pri", new DateTime(2000, 1, 1, 0, 0, 11));
            files.Add(tempFolderPath, "01.pri", tempFolderPath, "000101_12.pri", new DateTime(2000, 1, 1, 0, 0, 12));
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, config);

            files.Validate();
        }

        [Test]
        public void RenameFilesInFolderWithSameDate()
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();
            config.FileFilter = "*.*";
            config.FilenamePattern = "{cdate:yyMMdd}_{counter:auto}";

            var date = new DateTime(2000, 1, 1, 0, 0, 0);
            files.Add(tempFolderPath, "04.pri", tempFolderPath, "000101_04.pri", date, date, date);
            files.Add(tempFolderPath, "11.pri", tempFolderPath, "000101_11.pri", date, date, date);
            files.Add(tempFolderPath, "03.pri", tempFolderPath, "000101_03.pri", date, date, date);
            files.Add(tempFolderPath, "02.pri", tempFolderPath, "000101_02.pri", date, date, date);
            files.Add(tempFolderPath, "01.pri", tempFolderPath, "000101_01.pri", date, date, date);
            files.Add(tempFolderPath, "05.pri", tempFolderPath, "000101_05.pri", date, date, date);
            files.Add(tempFolderPath, "06.pri", tempFolderPath, "000101_06.pri", date, date, date);
            files.Add(tempFolderPath, "07.pri", tempFolderPath, "000101_07.pri", date, date, date);
            files.Add(tempFolderPath, "08.pri", tempFolderPath, "000101_08.pri", date, date, date);
            files.Add(tempFolderPath, "12.pri", tempFolderPath, "000101_12.pri", date, date, date);
            files.Add(tempFolderPath, "09.pri", tempFolderPath, "000101_09.pri", date, date, date);
            files.Add(tempFolderPath, "10.pri", tempFolderPath, "000101_10.pri", date, date, date);
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, config);

            files.Validate();
        }

        [Test]
        public void RenameFilesInFolderWithPlusInRecursiveFolders()
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();
            config.FileFilter = "*.PR*";
            config.FilenamePattern = "{cdate:yyMMdd}_{counter:2}";
            config.AdditionalFiles = false;
            config.Recursive = true;

            files.Add(tempFolderPath, "dir1/1.pr1", tempFolderPath, "dir1/000109_03.pr1", new DateTime(2000, 1, 9));
            files.Add(tempFolderPath, "dir1/1.se1", tempFolderPath, "dir1/1.se1", new DateTime(2000, 1, 7));
            files.Add(tempFolderPath, "dir1/1.se2", tempFolderPath, "dir1/1.se2", new DateTime(2000, 1, 8));
            files.Add(tempFolderPath, "dir2/2.pr2", tempFolderPath, "dir2/000101_01.pr2", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "dir2/2.se1", tempFolderPath, "dir2/2.se1", new DateTime(2000, 1, 2));
            files.Add(tempFolderPath, "dir2/2.se2", tempFolderPath, "dir2/2.se2", new DateTime(2000, 1, 3));
            files.Add(tempFolderPath, "dir1/dir3/3.pr3", tempFolderPath, "dir1/dir3/000106_02.pr3", new DateTime(2000, 1, 6));
            files.Add(tempFolderPath, "dir1/dir3/3.se1", tempFolderPath, "dir1/dir3/3.se1", new DateTime(2000, 1, 5));
            files.Add(tempFolderPath, "dir1/dir3/3.se2", tempFolderPath, "dir1/dir3/3.se2", new DateTime(2000, 1, 4));
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, config);

            files.Validate();
        }

        [Test]
        public void RenameFilesInFolderWithAdditionalInRecursiveFolders()
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();
            config.FileFilter = "*.PR*";
            config.FilenamePattern = "{cdate:yyMMdd}_{counter:2}";
            config.Recursive = true;

            files.Add(tempFolderPath, "dir1/1.pr1", tempFolderPath, "dir1/000107_03.pr1", new DateTime(2000, 1, 9));
            files.Add(tempFolderPath, "dir1/1.se1", tempFolderPath, "dir1/000107_03.se1", new DateTime(2000, 1, 7));
            files.Add(tempFolderPath, "dir1/1.se2", tempFolderPath, "dir1/000107_03.se2", new DateTime(2000, 1, 8));
            files.Add(tempFolderPath, "dir2/2.pr2", tempFolderPath, "dir2/000101_01.pr2", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "dir2/2.se1", tempFolderPath, "dir2/000101_01.se1", new DateTime(2000, 1, 2));
            files.Add(tempFolderPath, "dir2/2.se2", tempFolderPath, "dir2/000101_01.se2", new DateTime(2000, 1, 3));
            files.Add(tempFolderPath, "dir1/dir3/3.pr3", tempFolderPath, "dir1/dir3/000104_02.pr3", new DateTime(2000, 1, 6));
            files.Add(tempFolderPath, "dir1/dir3/3.se1", tempFolderPath, "dir1/dir3/000104_02.se1", new DateTime(2000, 1, 5));
            files.Add(tempFolderPath, "dir1/dir3/3.se2", tempFolderPath, "dir1/dir3/000104_02.se2", new DateTime(2000, 1, 4));
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, config);

            files.Validate();
        }

        [Test]
        public void RenameFilesInFolderWithAdditionalMatchingFileFilterInRecursiveFolders()
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();
            config.FileFilter = "*.*";
            config.FilenamePattern = "{cdate:yyMMdd}_{counter:2}";
            config.Recursive = true;

            files.Add(tempFolderPath, "dir1/1.pr1", tempFolderPath, "dir1/000107_03.pr1", new DateTime(2000, 1, 9));
            files.Add(tempFolderPath, "dir1/1.se1", tempFolderPath, "dir1/000107_03.se1", new DateTime(2000, 1, 7));
            files.Add(tempFolderPath, "dir1/1.se2", tempFolderPath, "dir1/000107_03.se2", new DateTime(2000, 1, 8));
            files.Add(tempFolderPath, "dir2/2.pr2", tempFolderPath, "dir2/000101_01.pr2", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "dir2/2.se1", tempFolderPath, "dir2/000101_01.se1", new DateTime(2000, 1, 2));
            files.Add(tempFolderPath, "dir2/2.se2", tempFolderPath, "dir2/000101_01.se2", new DateTime(2000, 1, 3));
            files.Add(tempFolderPath, "dir1/dir3/3.pr3", tempFolderPath, "dir1/dir3/000104_02.pr3", new DateTime(2000, 1, 6));
            files.Add(tempFolderPath, "dir1/dir3/3.se1", tempFolderPath, "dir1/dir3/000104_02.se1", new DateTime(2000, 1, 5));
            files.Add(tempFolderPath, "dir1/dir3/3.se2", tempFolderPath, "dir1/dir3/000104_02.se2", new DateTime(2000, 1, 4));
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, config);

            files.Validate();
        }

        [Test]
        public void RenameFilesInFolderWithExternalFiles()
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();
            config.FileFilter = "*.*";
            config.FilenamePattern = "{cdate:yyMMdd}_{counter:2}";
            config.Recursive = true;

            files.Add(tempFolderPath, "dir1/1.pr1", tempFolderPath, "dir1/000107_03.pr1", new DateTime(2000, 1, 9));
            files.Add(tempFolderPath, "dir1/1.se1", tempFolderPath, "dir1/000107_03.se1", new DateTime(2000, 1, 7));
            files.Add(tempFolderPath, "dir1/1.se2", tempFolderPath, "dir1/000107_03.se2", new DateTime(2000, 1, 8));
            files.Add(tempFolderPath, "dir2/2.pr2", tempFolderPath, "dir2/000101_01.pr2", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "dir2/2.se1", tempFolderPath, "dir2/000101_01.se1", new DateTime(2000, 1, 2));
            files.Add(tempFolderPath, "dir2/2.se2", tempFolderPath, "dir2/000101_01.se2", new DateTime(2000, 1, 3));
            files.Add(tempFolderPath, "dir1/dir3/3.pr3", tempFolderPath, "dir1/dir3/000104_02.pr3", new DateTime(2000, 1, 6));
            files.Add(tempFolderPath, "dir1/dir3/3.se1", tempFolderPath, "dir1/dir3/000104_02.se1", new DateTime(2000, 1, 5));
            files.Add(tempFolderPath, "dir1/dir3/3.se2", tempFolderPath, "dir1/dir3/000104_02.se2", new DateTime(2000, 1, 4));
            files.CreateFiles();

            var allFiles = Common.GetFiles(tempFolder, "*.*", config.Recursive);

            new Rename(reporter).RenameFilesInFolder(tempFolder, config, allFiles);

            files.Validate();
        }

        [Test]
        public void RenameByTheExifDate()
        {
            // {edate} names the photos by their EXIF date, not by their file dates, and the counter follows that date (it
            // goes on across the days)
            var fileDate = new DateTime(2000, 1, 1);
            files.Add(tempFolderPath, "a.jpg", tempFolderPath, "010203_02.jpg", fileDate, fileDate, new DateTime(2001, 2, 3, 10, 0, 0));
            files.Add(tempFolderPath, "b.jpg", tempFolderPath, "010203_01.jpg", fileDate, fileDate, new DateTime(2001, 2, 3, 9, 0, 0));
            files.Add(tempFolderPath, "c.jpg", tempFolderPath, "010204_03.jpg", fileDate, fileDate, new DateTime(2001, 2, 4, 8, 0, 0));
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "{edate:yyMMdd}_{counter:2}" });

            Directory.GetFiles(tempFolderPath).Select(f => Path.GetFileName(f)).Should().BeEquivalentTo("010203_01.jpg", "010203_02.jpg", "010204_03.jpg");
            new ExifFile(new FileInfo(Path.Combine(tempFolderPath, "010203_01.jpg"))).ExifTime.Should().Be(new DateTime(2001, 2, 3, 9, 0, 0), "b.jpg");
            new ExifFile(new FileInfo(Path.Combine(tempFolderPath, "010203_02.jpg"))).ExifTime.Should().Be(new DateTime(2001, 2, 3, 10, 0, 0), "a.jpg");
            new ExifFile(new FileInfo(Path.Combine(tempFolderPath, "010204_03.jpg"))).ExifTime.Should().Be(new DateTime(2001, 2, 4, 8, 0, 0), "c.jpg");
        }

        [Test]
        public void RenameLeavesTheFilesThatHaveTheirNameAlready()
        {
            // A file whose new name is its name stays as it is: no warning, and it doesn't count as renamed
            files.Add(tempFolderPath, "1.pri", tempFolderPath, "1.pri", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "2.pri", tempFolderPath, "2.pri", new DateTime(2000, 1, 2));
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "{name}" });

            files.Validate();
            reporter.Of(MessageType.Success).Should().ContainSingle().Which.Should().EndWith(" folder succeeded: 0 files were renamed.");
            reporter.Of(MessageType.Verbose).Should().Contain(Path.Combine(tempFolderPath, "1.pri") + " matches the new name...");
            reporter.Of(MessageType.Warning).Should().BeEmpty();
        }

        [Test]
        public void AFileThatHasItsNameAlreadyKeepsItsCounterNumber()
        {
            // Item 25: x1.pri has its new name, so it stays, but it still takes number 1; the newer y.pri gets 2 (it got 1 too
            // and clashed with x1.pri)
            files.Add(tempFolderPath, "x1.pri", tempFolderPath, "x1.pri", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "y.pri", tempFolderPath, "x2.pri", new DateTime(2000, 1, 2));
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "x{counter:1}" });

            files.Validate();
            reporter.Of(MessageType.Success).Should().ContainSingle().Which.Should().EndWith(" folder succeeded: 1 files were renamed.");
        }

        [Test]
        public void ARenameRunAgainOnAHalfRenamedFolderFinishesIt()
        {
            // A counter rename that stopped after its first file: run again, each file gets the number of the first run, so the
            // renamed one stays and the others follow it
            var day = new DateTime(2024, 7, 21, 10, 0, 0);
            files.Add(tempFolderPath, "240721_001.jpg", tempFolderPath, "240721_001.jpg", day);
            files.Add(tempFolderPath, "IMG_0002.jpg", tempFolderPath, "240721_002.jpg", day.AddMinutes(1));
            files.Add(tempFolderPath, "IMG_0003.jpg", tempFolderPath, "240721_003.jpg", day.AddMinutes(2));
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "{edate:yyMMdd}_{counter:3}" });

            files.Validate();
            reporter.Of(MessageType.Warning).Should().BeEmpty();
        }

        [Test]
        public void AGroupThatHasItsNameAlreadyIsNumberedOnce()
        {
            // With the additional files, the group of x1 (its two files have their names already) takes number 1 once, not once
            // for each of its files, so the group of y gets 2
            files.Add(tempFolderPath, "x1.jpg", tempFolderPath, "x1.jpg", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "x1.cr3", tempFolderPath, "x1.cr3", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "y.jpg", tempFolderPath, "x2.jpg", new DateTime(2000, 1, 2));
            files.Add(tempFolderPath, "y.cr3", tempFolderPath, "x2.cr3", new DateTime(2000, 1, 2));
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "x{counter:1}", AdditionalFiles = true });

            files.Validate();
        }

        [Test]
        public void TheFramesOfABurstAreNumberedByTheFractionOfTheirSecond()
        {
            // Three frames in the same second, their names in the other order: the fraction the camera wrote orders them, so a
            // rename gives them the same numbers whatever they're called
            // (The files' own dates are the whole second, so only the EXIF fraction can tell them apart.)
            var second = new DateTime(2026, 1, 10, 14, 13, 33);
            files.Add(tempFolderPath, "a.jpg", tempFolderPath, "x3.jpg", second, second, second.AddMilliseconds(190));
            files.Add(tempFolderPath, "b.jpg", tempFolderPath, "x2.jpg", second, second, second.AddMilliseconds(120));
            files.Add(tempFolderPath, "c.jpg", tempFolderPath, "x1.jpg", second, second, second.AddMilliseconds(50));
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "x{counter:1}" });

            // Which photo became which: each one's own fraction tells
            new[] { "x1.jpg", "x2.jpg", "x3.jpg" }.Select(name => new ExifFile(new FileInfo(Path.Combine(tempFolderPath, name))).ExifSubSecond.TotalMilliseconds)
                .Should().Equal(50, 120, 190);
        }

        [Test]
        public void ABurstOfPairsIsNumberedByTheFractionOneOfTheirFilesHas()
        {
            // Three shots of one second, each a JPG and a RAW, their names the other way round, and only the RAWs carry the
            // fraction (as a camera may write it in one of them only): each JPG sorts with its RAW, so the pairs are numbered in
            // shooting order, and each pair stays together. (The RAWs are JPEG data under .cr3, as EXIF is read by content; the
            // width tells the shots apart.)
            var second = new DateTime(2026, 1, 10, 14, 13, 33);
            foreach (var (name, milliseconds, width) in new[] { ("a", 190, 103), ("b", 120, 102), ("c", 50, 101) })
            {
                SaveJpeg(Path.Combine(tempFolderPath, name + ".jpg"), second, width);
                SaveJpeg(Path.Combine(tempFolderPath, name + ".cr3"), second.AddMilliseconds(milliseconds), width);
            }

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "x{counter:1}", AdditionalFiles = true });

            new[] { "x1", "x2", "x3" }.Select(name => (Image.Identify(Path.Combine(tempFolderPath, name + ".jpg")).Width, Image.Identify(Path.Combine(tempFolderPath, name + ".cr3")).Width))
                .Should().Equal((101, 101), (102, 102), (103, 103));
        }

        [Test]
        public void AMissingFractionDoesntMakeAFileOfAGroupTheOldest()
        {
            // A RAW with the fraction and its JPG without one, written a year later: one shot, so the JPG doesn't count as the
            // older because its fraction is missing, and the group is named after its oldest file by the shooting time, as
            // before the fraction (the first of them listed when they're equal). A pattern with a file's own date shows which.
            var second = new DateTime(2026, 1, 10, 14, 13, 33);
            SaveJpeg(Path.Combine(tempFolderPath, "a.cr3"), second.AddMilliseconds(450), 100);
            SaveJpeg(Path.Combine(tempFolderPath, "a.jpg"), second, 100);
            File.SetLastWriteTime(Path.Combine(tempFolderPath, "a.cr3"), new DateTime(2025, 1, 1));
            File.SetLastWriteTime(Path.Combine(tempFolderPath, "a.jpg"), new DateTime(2026, 1, 1));

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "{mdate:yyyy}_{name}", AdditionalFiles = true });

            Directory.GetFiles(tempFolderPath).Select(f => Path.GetFileName(f)).Should().BeEquivalentTo("2025_a.cr3", "2025_a.jpg");
        }

        [TestCase("{edate:HHmmssf}", "a.jpg", 450, "1413334.jpg")]
        [TestCase("{edate:HHmmssff}", "a.jpg", 450, "14133345.jpg")]
        [TestCase("{edate:HHmmssfff}", "a.jpg", 450, "141333450.jpg")]
        [TestCase("{sdate:HHmmss_ff}", "a.jpg", 450, "141333_45.jpg")]
        [TestCase("{edate:HHmmssff}", "a.jpg", 0, "14133300.jpg")]
        public void TheExifDateHasTheFractionTheCameraWrote(string pattern, string name, int milliseconds, string newName)
        {
            // A Canon writes hundredths of a second (a phone thousandths); a photo without them has none
            SaveJpeg(Path.Combine(tempFolderPath, name), new DateTime(2026, 1, 10, 14, 13, 33).AddMilliseconds(milliseconds), 100);

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = pattern });

            Directory.GetFiles(tempFolderPath).Select(f => Path.GetFileName(f)).Should().Equal(newName);
        }

        [Test]
        public void AGroupIsNamedWithTheFractionOneOfItsFilesHas()
        {
            // One shot, the RAW with the fraction and the JPG without it (as a camera may write it in one of them only), the JPG
            // listed first: both get the fraction, as the shot has it, not the 00 of the file that's missing it
            var second = new DateTime(2026, 1, 10, 14, 13, 33);
            SaveJpeg(Path.Combine(tempFolderPath, "a.jpg"), second, 100);
            SaveJpeg(Path.Combine(tempFolderPath, "a.nef"), second.AddMilliseconds(450), 100);

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "{edate:HHmmssff}", AdditionalFiles = true });

            Directory.GetFiles(tempFolderPath).Select(f => Path.GetFileName(f)).Should().BeEquivalentTo("14133345.jpg", "14133345.nef");
        }

        // A JPEG with the shooting time in its EXIF, and the fraction of the second if the time has one, as a Canon writes it;
        // the file's own dates are the whole second
        private static void SaveJpeg(string path, DateTime shot, int width)
        {
            using (var image = new Image<Rgb24>(width, 10))
            {
                var exif = new ExifProfile();
                exif.SetValue(ExifTag.DateTime, shot.ToString("yyyy:MM:dd HH:mm:ss"));
                exif.SetValue(ExifTag.DateTimeOriginal, shot.ToString("yyyy:MM:dd HH:mm:ss"));
                if (shot.Millisecond != 0) exif.SetValue(ExifTag.SubsecTimeOriginal, (shot.Millisecond / 10).ToString("00"));
                image.Metadata.ExifProfile = exif;
                image.SaveAsJpeg(path);
            }
            var whole = shot.AddMilliseconds(-shot.Millisecond);
            File.SetCreationTime(path, whole);
            File.SetLastWriteTime(path, whole);
        }

        [Test]
        public void RenameGivesTheAdditionalFilesTheExtensionCaseToo()
        {
            // With the additional files, the photo's RAW file (same name, other extension) gets the photo's new name, and the
            // extension case applies to both
            files.Add(tempFolderPath, "img.jpg", tempFolderPath, "img_x.JPG", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "img.cr3", tempFolderPath, "img_x.CR3", new DateTime(2000, 1, 1));
            files.CreateFiles();
            var config = new RenameConfig() { FileFilter = "*.jpg", FilenamePattern = "{name}_x", AdditionalFiles = true, ExtensionCase = CharacterCasing.upper };

            new Rename(reporter).RenameFilesInFolder(tempFolder, config);

            Directory.GetFiles(tempFolderPath).Select(f => Path.GetFileName(f)).Should().BeEquivalentTo("img_x.JPG", "img_x.CR3");
            files.ValidateContent();
        }

        [Test]
        public void ANameRenameCantWorkOutIsAnError()
        {
            // A pattern that doesn't fit a file's name (a part starting after its end) skips that file with an error; without
            // StopOnError the others are renamed
            files.Add(tempFolderPath, "a.pri", tempFolderPath, "a.pri", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "abcdefghijklmnop.pri", tempFolderPath, "fghijklmno.pri", new DateTime(2000, 1, 2));
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "{name:5,10}", StopOnError = false });

            files.Validate();
            var errors = reporter.Of(MessageType.Error);
            errors.Should().HaveCount(2);
            errors[0].Should().Be("Failed to calculate the new name of a.pri: {name:5,10} starts at character 5, counted from 0, but \"a\" has only 1 character");
            errors[1].Should().EndWith(" folder resulted in 1 errors: 1 files were renamed.");
            reporter.Of(MessageType.Warning).Should().BeEmpty();
        }

        // Creates the listed files of the test as hidden, as Hash makes its hash files
        private void HideFiles(params string[] names)
        {
            foreach (var name in names)
                File.SetAttributes(Path.Combine(tempFolderPath, name), FileAttributes.Hidden);
        }

        [Test]
        public void RenameTakesTheHashAndErrorFilesAlong()
        {
            // A photo's hash file (hidden) and error file move with it and keep their kind of name; they aren't renamed or
            // counted as photos themselves
            var date = new DateTime(2000, 1, 1);
            files.Add(tempFolderPath, "a.cr3", tempFolderPath, "a_x.cr3", date);
            files.Add(tempFolderPath, ".a.cr3.md5", tempFolderPath, ".a_x.cr3.md5", date);
            files.Add(tempFolderPath, "a.cr3.error", tempFolderPath, "a_x.cr3.error", date);
            files.Add(tempFolderPath, "b.cr3", tempFolderPath, "b_x.cr3", date.AddSeconds(1));
            files.Add(tempFolderPath, ".b.cr3.md5", tempFolderPath, ".b_x.cr3.md5", date.AddSeconds(1));
            files.CreateFiles();
            HideFiles(".a.cr3.md5", ".b.cr3.md5");

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "{name}_x" });

            files.Validate();
            Directory.GetFiles(tempFolderPath).Should().HaveCount(5, "nothing else is renamed");
            File.GetAttributes(Path.Combine(tempFolderPath, ".a_x.cr3.md5")).HasFlag(FileAttributes.Hidden).Should().BeTrue();
            reporter.Of(MessageType.Success).Should().ContainSingle().Which.Should().StartWith("Renaming of 2 files in ").And.EndWith(" folder succeeded: 2 files were renamed.");
        }

        [Test]
        public void TheStartLineTellsThePattern()
        {
            // The start line names the files, the folder and the pattern, quoted as it may hold spaces, so the output tells which
            // configuration ran, e.g. the RAW move after the rename
            files.Add(tempFolderPath, "a.CR3", Path.Combine(tempFolderPath, "RAW"), "a.cr3");     // a rename's extension is lower by default
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FileFilter = "*.CR3", FilenamePattern = "RAW/{name}", AdditionalFiles = false });

            reporter.Of(MessageType.Info).Should().Contain($"Renaming *.CR3 files in {tempFolderPath} to \"RAW/{{name}}\"");
            files.Validate();
        }

        [Test]
        public void TheHashFilesTakeNoCounterNumbers()
        {
            // Two photos with hash files: the counter has one digit and numbers the photos only
            var date = new DateTime(2000, 1, 1);
            files.Add(tempFolderPath, "a.cr3", tempFolderPath, "p1.cr3", date);
            files.Add(tempFolderPath, ".a.cr3.md5", tempFolderPath, ".p1.cr3.md5", date);
            files.Add(tempFolderPath, "b.cr3", tempFolderPath, "p2.cr3", date.AddSeconds(1));
            files.Add(tempFolderPath, ".b.cr3.md5", tempFolderPath, ".p2.cr3.md5", date.AddSeconds(1));
            files.CreateFiles();
            HideFiles(".a.cr3.md5", ".b.cr3.md5");

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "p{counter:auto}" });

            files.Validate();
            Directory.GetFiles(tempFolderPath).Should().HaveCount(4);
        }

        [Test]
        public void MoveTakesTheHashFilesAlong()
        {
            // The raw move: the CR3 goes into RAW with its hash file, the JPG stays with its own
            var date = new DateTime(2000, 1, 1);
            var raw = Path.Combine(tempFolderPath, "RAW");
            files.Add(tempFolderPath, "a.cr3", raw, "a.cr3", date);
            files.Add(tempFolderPath, ".a.cr3.md5", raw, ".a.cr3.md5", date);
            files.Add(tempFolderPath, "a.jpg", tempFolderPath, "a.jpg", date);
            files.Add(tempFolderPath, ".a.jpg.md5", tempFolderPath, ".a.jpg.md5", date);
            files.CreateFiles();
            HideFiles(".a.cr3.md5", ".a.jpg.md5");

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FileFilter = "*.CR?", FilenamePattern = "RAW/{name}", AdditionalFiles = false });

            files.Validate();
            Directory.GetFiles(tempFolderPath).Select(file => Path.GetFileName(file)).Should().BeEquivalentTo("a.jpg", ".a.jpg.md5");
        }

        [Test]
        public void TheAdditionalFilesTakeTheirHashFilesAlongToo()
        {
            // The photo's RAW file goes with it as an additional file, each with its own hash file. The RAW's error file isn't
            // taken for an additional file of the photo (it used to become img_x.error, losing the .cr3), it follows the RAW.
            var date = new DateTime(2000, 1, 1);
            files.Add(tempFolderPath, "img.jpg", tempFolderPath, "img_x.jpg", date);
            files.Add(tempFolderPath, ".img.jpg.md5", tempFolderPath, ".img_x.jpg.md5", date);
            files.Add(tempFolderPath, "img.cr3", tempFolderPath, "img_x.cr3", date);
            files.Add(tempFolderPath, ".img.cr3.md5", tempFolderPath, ".img_x.cr3.md5", date);
            files.Add(tempFolderPath, "img.cr3.error", tempFolderPath, "img_x.cr3.error", date);
            files.CreateFiles();
            HideFiles(".img.jpg.md5", ".img.cr3.md5");

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FileFilter = "*.jpg", FilenamePattern = "{name}_x", AdditionalFiles = true });

            files.Validate();
            Directory.GetFiles(tempFolderPath).Should().HaveCount(5);
        }

        [Test]
        public void AHashFileThatCantFollowItsPhotoIsAnError()
        {
            // An old hash file already has the photo's new name (its own photo is gone). Nothing is overwritten: the old one is
            // left alone, the photo's hash file stays where it was, and it's an error (one that stops the run with StopOnError).
            var date = new DateTime(2000, 1, 1);
            files.Add(tempFolderPath, "a.cr3", tempFolderPath, "new.cr3", date);
            files.Add(tempFolderPath, ".a.cr3.md5", tempFolderPath, ".a.cr3.md5", date);
            files.Add(tempFolderPath, ".new.cr3.md5", tempFolderPath, ".new.cr3.md5", date);
            files.CreateFiles();
            HideFiles(".a.cr3.md5", ".new.cr3.md5");

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "new", StopOnError = false });

            files.Validate();
            var errors = reporter.Of(MessageType.Error);
            errors.Should().HaveCount(2);
            errors[0].Should().StartWith("Failed to move .a.cr3.md5 along with a.cr3 to .new.cr3.md5: ");
            errors[1].Should().EndWith(" folder resulted in 1 errors: 1 files were renamed.");
            reporter.Of(MessageType.Warning).Should().BeEmpty();
        }

        [Test]
        public void TheListKnowsWhereTheHashFilesWent()
        {
            // An import runs its actions with one list of the files: after the rename, the hash files are in it under their new
            // names only, so the next action finds them
            files.Add(tempFolderPath, "a.cr3", tempFolderPath, "a_x.cr3", new DateTime(2000, 1, 1));
            files.CreateFiles();
            new Verify(reporter).HashFolder(tempFolder);
            var allFiles = Common.GetFiles(tempFolder, "*.*", false);

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "{name}_x" }, allFiles);

            allFiles.Select(file => file.Name).Should().BeEquivalentTo("a_x.cr3", ".a_x.cr3.md5");
            allFiles.Should().OnlyContain(file => File.Exists(file.FullName));
        }

        [Test]
        public void AFailedRenameLeavesNothingForTheNextActionOfAnImport()
        {
            // Item 27's reproduction: a rename that can't name two files the same (without StopOnError, so the import goes on),
            // then the raw move with the same list. Each run plans its own moves, so the move takes both into RAW, as any other.
            var rawFolderPath = Path.Combine(tempFolderPath, "RAW");
            files.Add(tempFolderPath, "a.cr3", rawFolderPath, "a.cr3", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "b.cr3", rawFolderPath, "b.cr3", new DateTime(2000, 1, 2));
            files.CreateFiles();
            var allFiles = Common.GetFiles(tempFolder, "*.*", false);

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "same", StopOnError = false }, allFiles);
            var moving = new RecordingReporter();
            new Rename(moving).RenameFilesInFolder(tempFolder, new RenameConfig() { FileFilter = "*.cr3", FilenamePattern = "RAW/{name}", AdditionalFiles = false }, allFiles);

            files.Validate();
            moving.Of(MessageType.Warning).Should().BeEmpty("the rename's failures stay with the rename");
        }

        [Test]
        public void FilesThatTakeEachOthersNamesAreMovedOutOfTheWayFirst()
        {
            // A counter rename run again after an older photo came into the folder: every number shifts, so each file's new name
            // is another file's name now. The files in the way get the mark in front of their names first, then all go to their
            // places, their hash files with them; nothing clashes, and no mark is left.
            files.Add(tempFolderPath, "new.pri", tempFolderPath, "x1.pri", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "x1.pri", tempFolderPath, "x2.pri", new DateTime(2000, 1, 2));
            files.Add(tempFolderPath, "x2.pri", tempFolderPath, "x3.pri", new DateTime(2000, 1, 3));
            files.CreateFiles();
            File.WriteAllText(Path.Combine(tempFolderPath, ".x1.pri.md5"), "hash of the old x1");
            File.WriteAllText(Path.Combine(tempFolderPath, ".x2.pri.md5"), "hash of the old x2");

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "x{counter:1}" });

            files.Validate();
            File.ReadAllText(Path.Combine(tempFolderPath, ".x2.pri.md5")).Should().Be("hash of the old x1");
            File.ReadAllText(Path.Combine(tempFolderPath, ".x3.pri.md5")).Should().Be("hash of the old x2");
            File.Exists(Path.Combine(tempFolderPath, ".x1.pri.md5")).Should().BeFalse("new.pri had no hash file");
            Directory.GetFiles(tempFolderPath).Should().NotContain(f => Path.GetFileName(f).Contains(Rename.MovingMarker));
            reporter.Of(MessageType.Verbose).Should().Contain(m => m.Contains(" out of the way to ") && m.Contains(Rename.MovingMarker + "x1.pri"));
            reporter.Of(MessageType.Warning).Should().BeEmpty();
        }

        [Test]
        public void TwoFilesSwapTheirNames()
        {
            files.Add(tempFolderPath, "x2.pri", tempFolderPath, "x1.pri", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "x1.pri", tempFolderPath, "x2.pri", new DateTime(2000, 1, 2));
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "x{counter:1}" });

            files.Validate();
            reporter.Of(MessageType.Success).Should().ContainSingle().Which.Should().EndWith(" folder succeeded: 2 files were renamed.");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ANameAFileThatStaysHasIsAClashFoundBeforeMoving(bool stopOnError)
        {
            // x1.pri isn't renamed (the filter leaves it out), so a.pri can't have its name: with StopOnError the run stops before
            // anything moves, without it a.pri keeps its name with an error, and the rest goes on
            files.Add(tempFolderPath, "a.pri", tempFolderPath, stopOnError ? "a.pri" : "a.pri", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "b.pri", tempFolderPath, stopOnError ? "b.pri" : "x2.pri", new DateTime(2000, 1, 2));
            files.Add(tempFolderPath, "x1.pri", tempFolderPath, "x1.pri", new DateTime(2000, 1, 3));
            files.CreateFiles();
            var config = new RenameConfig() { FileFilter = "?.pri", FilenamePattern = "x{counter:1}", StopOnError = stopOnError };

            System.Action rename = () => new Rename(reporter).RenameFilesInFolder(tempFolder, config);

            if (stopOnError)
                rename.Should().Throw<IOException>().WithMessage("Failed to rename a.pri to x1.pri: a file that isn't renamed has that name");
            else
            {
                rename();
                reporter.Of(MessageType.Error).Should().Contain("Failed to rename a.pri to x1.pri: a file that isn't renamed has that name");
            }
            files.Validate();
        }

        [Test]
        public void AGroupKeepsItsNamesWhenOneOfItsFilesClashes()
        {
            // With the additional files, x1.jpg is taken by a file the filter leaves out, so a.jpg can't be x1.jpg: its RAW a.cr3
            // keeps its name with it, so the two don't end up named apart. Each file that isn't renamed is an error, and the count
            // at the end is theirs.
            files.Add(tempFolderPath, "a.cr3", tempFolderPath, "a.cr3", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "a.jpg", tempFolderPath, "a.jpg", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "x1.jpg", tempFolderPath, "x1.jpg", new DateTime(2000, 1, 2));
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FileFilter = "?.cr3", FilenamePattern = "x{counter:1}", StopOnError = false });

            files.Validate();
            var errors = reporter.Of(MessageType.Error);
            errors.Should().HaveCount(3);
            errors.Take(2).Should().BeEquivalentTo("Failed to rename a.jpg to x1.jpg: a file that isn't renamed has that name", "a.cr3 keeps its name too, with a.jpg of its group");
            errors[2].Should().EndWith(" folder resulted in 2 errors: 0 files were renamed.");
            reporter.Of(MessageType.Warning).Should().BeEmpty();
        }

        [Test]
        public void ACaseOnlyRenameIsNoClash()
        {
            files.Add(tempFolderPath, "IMG.PRI", tempFolderPath, "img.pri", new DateTime(2000, 1, 1));
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "{name}", FilenameCase = CharacterCasing.lower, ExtensionCase = CharacterCasing.lower });

            Directory.GetFiles(tempFolderPath).Select(f => Path.GetFileName(f)).Should().Equal("img.pri");
            reporter.Of(MessageType.Warning).Should().BeEmpty();
        }

        [Test]
        public void ARunInterruptedBetweenItsPhasesIsFinishedByTheNextOne()
        {
            // A file left with the mark by an interrupted run is taken as any other, as {name} leaves the mark out, and the report
            // says it was caught mid-rename
            files.Add(tempFolderPath, Rename.MovingMarker + "a.pri", tempFolderPath, "a_x.pri", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "b.pri", tempFolderPath, "b_x.pri", new DateTime(2000, 1, 2));
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "{name}_x" });

            files.Validate();
            reporter.Of(MessageType.Detail).Should().Contain($"1 files were caught mid-rename by an earlier run (their names start with {Rename.MovingMarker}): they get their names now.");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AGroupMovedApartGetsTogetherOnTheNextRun(bool stopOnError)
        {
            // The JPG of a pair can't move (a folder has its new name, as a lost connection would make it fail), while its RAW may
            // have moved already: the run leaves its plan behind, and once the way is clear, the next run gives the JPG the name
            // the plan gave it, next to its RAW. A fresh plan couldn't: a.jpg and x1.cr3 no longer share a name.
            foreach (var (name, day) in new[] { ("a.cr3", 1), ("a.jpg", 1), ("b.cr3", 2), ("b.jpg", 2) })
            {
                File.WriteAllText(Path.Combine(tempFolderPath, name), name);
                File.SetLastWriteTime(Path.Combine(tempFolderPath, name), new DateTime(2000, 1, day));
            }
            var blocker = Directory.CreateDirectory(Path.Combine(tempFolderPath, "x1.jpg"));
            var config = new RenameConfig() { FilenamePattern = "x{counter:1}", StopOnError = stopOnError };

            try
            {
                new Rename(reporter).RenameFilesInFolder(tempFolder, config);
            }
            catch (Exception) when (stopOnError)
            {
                // The moves run in parallel, so the error comes wrapped in an AggregateException
            }
            var planLeft = File.Exists(Path.Combine(tempFolderPath, RenamePlanFile.FileName));
            blocker.Delete();
            new Rename(reporter).RenameFilesInFolder(tempFolder, config);

            Directory.GetFiles(tempFolderPath).Select(f => Path.GetFileName(f)).Should().BeEquivalentTo("x1.cr3", "x1.jpg", "x2.cr3", "x2.jpg");
            File.ReadAllText(Path.Combine(tempFolderPath, "x1.jpg")).Should().Be("a.jpg");
            File.ReadAllText(Path.Combine(tempFolderPath, "x2.jpg")).Should().Be("b.jpg");
            planLeft.Should().BeTrue("the first run couldn't move every file, so it left its plan");
        }

        [TestCase("nothing moved")]
        [TestCase("both out of the way")]
        [TestCase("one moved")]
        [TestCase("both moved")]
        public void AnUnfinishedSwapIsFinished(string state)
        {
            // x1 and x2 swap names, each in the way of the other. The plan was written, then the run stopped: before anything moved,
            // after both moved out of the way, after one of them got its new name, or after both did, before the plan file was
            // deleted. The next run finishes it, telling each file by its size and date where the names alone can't (x1.pri,
            // x2.pri or both may hold the other file).
            var one = Path.Combine(tempFolderPath, "x1.pri");
            var two = Path.Combine(tempFolderPath, "x2.pri");
            File.WriteAllText(one, "one");
            File.WriteAllText(two, "second");
            File.SetLastWriteTimeUtc(one, new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            File.SetLastWriteTimeUtc(two, new DateTime(2000, 1, 2, 0, 0, 0, DateTimeKind.Utc));
            RenamePlanFile.Write(tempFolder, new[] {
                new RenamePlanFile.PlannedMove("x1.pri", Rename.MovingMarker + "x1.pri", "x2.pri", 3, File.GetLastWriteTimeUtc(one)),
                new RenamePlanFile.PlannedMove("x2.pri", Rename.MovingMarker + "x2.pri", "x1.pri", 6, File.GetLastWriteTimeUtc(two)) });
            if (state != "nothing moved")
            {
                File.Move(one, Path.Combine(tempFolderPath, Rename.MovingMarker + "x1.pri"));
                File.Move(two, Path.Combine(tempFolderPath, Rename.MovingMarker + "x2.pri"));
            }
            if (state == "one moved" || state == "both moved")
                File.Move(Path.Combine(tempFolderPath, Rename.MovingMarker + "x1.pri"), two);
            if (state == "both moved")
                File.Move(Path.Combine(tempFolderPath, Rename.MovingMarker + "x2.pri"), one);

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "{name}" });

            File.ReadAllText(one).Should().Be("second");
            File.ReadAllText(two).Should().Be("one");
            Directory.GetFiles(tempFolderPath).Select(f => Path.GetFileName(f)).Should().BeEquivalentTo("x1.pri", "x2.pri");
        }

        [Test]
        public void AnUnfinishedRenameThatCantBeFinishedStopsTheRun()
        {
            // The plan gives a.pri the name x1.pri, but a file that isn't in it has that name now: the run stops before it renames
            // anything (a fresh plan would give a.pri another name than its group got), keeps the plan file, and tells how to go on
            var a = Path.Combine(tempFolderPath, "a.pri");
            File.WriteAllText(a, "a");
            File.WriteAllText(Path.Combine(tempFolderPath, "x1.pri"), "other");
            File.WriteAllText(Path.Combine(tempFolderPath, "b.pri"), "b");
            RenamePlanFile.Write(tempFolder, new[] { new RenamePlanFile.PlannedMove("a.pri", null, "x1.pri", 1, File.GetLastWriteTimeUtc(a)) });

            System.Action rename = () => new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "{name}_y", StopOnError = false });

            rename.Should().Throw<IOException>().WithMessage($"The rename an earlier run left unfinished can't be finished: Failed to rename a.pri to x1.pri: a file that isn't renamed has that name.*delete {RenamePlanFile.FileName}*");
            Directory.GetFiles(tempFolderPath).Select(f => Path.GetFileName(f)).Should().BeEquivalentTo("a.pri", "b.pri", "x1.pri", RenamePlanFile.FileName);
        }

        [Test]
        public void APlanFileCutShortIsDeleted()
        {
            // A plan file that can't be read was cut short while it was written, before anything moved: it's deleted with a
            // warning, and the rename goes on
            File.WriteAllText(Path.Combine(tempFolderPath, RenamePlanFile.FileName), "[ { \"From\": \"a.p");
            File.WriteAllText(Path.Combine(tempFolderPath, "a.pri"), "a");

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "{name}_y" });

            Directory.GetFiles(tempFolderPath).Select(f => Path.GetFileName(f)).Should().Equal("a_y.pri");
            reporter.Of(MessageType.Warning).Should().ContainSingle().Which.Should().StartWith($"The plan file {RenamePlanFile.FileName} of an earlier rename can't be read");
        }

        [Test]
        public void ThePlanFileIsAHelperFile()
        {
            // Like the hash files: no command takes it for a photo (Hash doesn't hash it, Rename doesn't rename it)
            Verify.IsHelperFile(RenamePlanFile.FileName).Should().BeTrue();
        }

        [Test]
        public void AMarkedPhotoKeepsItsMarkerAtTheEndOfItsNewName()
        {
            // {name} leaves the marker of an invalid photo out, and the new name gets it back at its end, where Hash, Verify,
            // Cleanup and FolderInfo look for it; its hash and error files go with it
            var date = new DateTime(2000, 1, 1);
            files.Add(tempFolderPath, "a_invalid.cr3", tempFolderPath, "a_x_invalid.cr3", date);
            files.Add(tempFolderPath, ".a_invalid.cr3.md5", tempFolderPath, ".a_x_invalid.cr3.md5", date);
            files.Add(tempFolderPath, "a_invalid.cr3.error", tempFolderPath, "a_x_invalid.cr3.error", date);
            files.Add(tempFolderPath, "b.cr3", tempFolderPath, "b_x.cr3", date.AddSeconds(1));
            files.CreateFiles();
            HideFiles(".a_invalid.cr3.md5");

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "{name}_x" });

            files.Validate();
            Directory.GetFiles(tempFolderPath).Should().HaveCount(4);
        }

        [Test]
        public void AMacsDotFilesArentRenamed()
        {
            // A Mac's ._ files (its notes on the files it copied) aren't photos: they keep their names and take no number in the
            // row. A Canon's Adobe RGB photo (_MG_) is a photo as any other.
            var date = new DateTime(2000, 1, 1);
            files.Add(tempFolderPath, "IMG_0001.pri", tempFolderPath, "p1.pri", date);
            files.Add(tempFolderPath, "._IMG_0001.pri", tempFolderPath, "._IMG_0001.pri", date.AddSeconds(1));
            files.Add(tempFolderPath, "_MG_0002.pri", tempFolderPath, "p2.pri", date.AddSeconds(2));
            files.Add(tempFolderPath, ".__MG_0002.pri", tempFolderPath, ".__MG_0002.pri", date.AddSeconds(3));
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "p{counter:1}" });

            files.Validate();
            Directory.GetFiles(tempFolderPath).Should().HaveCount(4);
        }

        [Test]
        public void APartOfTheNameIsTakenWithoutTheMarker()
        {
            // {name:1,3} counts in the name without the marker, and the marker isn't cut off with the rest; a part running past
            // the end of that name ends with it, and one starting after it is an error, as for an unmarked photo: neither takes
            // a piece of the marker
            files.Add(tempFolderPath, "abcd_invalid.pri", tempFolderPath, "bcd_invalid.pri", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "efgh.pri", tempFolderPath, "fgh.pri", new DateTime(2000, 1, 2));
            files.Add(tempFolderPath, "ij_invalid.pri", tempFolderPath, "j_invalid.pri", new DateTime(2000, 1, 3));
            files.Add(tempFolderPath, "k_invalid.pri", tempFolderPath, "k_invalid.pri", new DateTime(2000, 1, 4));
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "{name:1,3}", StopOnError = false });

            files.Validate();
            reporter.Of(MessageType.Error).First().Should().StartWith("Failed to calculate the new name of k_invalid.pri: ");
        }

        [Test]
        public void APatternWithoutTheNameKeepsTheMarker()
        {
            // A marked photo stays marked whatever the pattern, and takes its number in the row as any other
            files.Add(tempFolderPath, "a.pri", tempFolderPath, "p1.pri", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "b_invalid.pri", tempFolderPath, "p2_invalid.pri", new DateTime(2000, 1, 2));
            files.Add(tempFolderPath, "c.pri", tempFolderPath, "p3.pri", new DateTime(2000, 1, 3));
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "p{counter:1}" });

            files.Validate();
        }

        [Test]
        public void AGroupIsFoundQuicklyInAnImportsLongList()
        {
            // An import's list holds every file of the run: a rename that went through the whole list for each photo's group
            // took about 2 minutes for the user's import of 8,788 files. Here 200 pairs among 100,000 files of other days.
            for (int n = 1; n <= 200; n++)
            {
                files.Add(tempFolderPath, $"{n:000}.jpg", tempFolderPath, $"{n:000}_x.jpg", new DateTime(2000, 1, 1).AddSeconds(n));
                files.Add(tempFolderPath, $"{n:000}.cr3", tempFolderPath, $"{n:000}_x.cr3", new DateTime(2000, 1, 1).AddSeconds(n));
            }
            files.CreateFiles();
            var otherDays = Path.Combine(tempFolderPath, "other days");
            var allFiles = Enumerable.Range(0, 100000).Select(n => new ExifFile(new FileInfo(Path.Combine(otherDays, $"{n:000000}.cr3")), new DateTime(2000, 1, 2), TimeSpan.Zero)).ToList();

            var watch = System.Diagnostics.Stopwatch.StartNew();
            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FileFilter = "*.jpg", FilenamePattern = "{name}_x" }, allFiles);
            watch.Stop();

            files.Validate();
            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
        }

        [Test]
        public void AFileInASubfolderNamedLikeAPhotoIsntOfItsGroup()
        {
            // A photo's group is the files of its name with any extension in its folder: a subfolder whose name starts so
            // (a.old) holds other files, which keep their folder
            var subfolder = Path.Combine(tempFolderPath, "a.old");
            files.Add(tempFolderPath, "a.cr3", tempFolderPath, "a_x.cr3", new DateTime(2000, 1, 1));
            files.Add(subfolder, "b.jpg", subfolder, "b_x.jpg", new DateTime(2000, 1, 2));
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "{name}_x", Recursive = true });

            files.Validate();
        }

        [Test]
        public void TheGroupsAreFoundByEachStartOfTheirNamesUpToADot()
        {
            // As "the name starts with" finds them: a sidecar with two dots under both starts, a marked photo without its marker,
            // not a hash or error file, nor a name in another letter case or a longer one
            ExifFile Listed(string name) => new(new FileInfo(Path.Combine(tempFolderPath, name)));
            var raw = Listed("IMG_0001.CR3");
            var sidecar = Listed("IMG_0001.CR3.xmp");
            var marked = Listed("IMG_0001_invalid.JPG");
            var groups = Rename.GroupsByNameStart([raw, sidecar, marked, Listed("IMG_0001.CR3.error"), Listed(".IMG_0001.CR3.md5"), Listed("img_0001.jpg"), Listed("IMG_00012.CR3")]);

            groups[Path.Combine(tempFolderPath, "IMG_0001.")].Should().Equal(raw, sidecar, marked);
            groups[Path.Combine(tempFolderPath, "IMG_0001.CR3.")].Should().Equal(sidecar);
        }

        [Test]
        public void AMarkedPhotoStaysInItsGroup()
        {
            // The files of a group are found by their names without the marker, so a marked RAW stays with its JPG and a marked
            // JPG with its RAW, and only the marked one keeps the marker; a photo restored beside its marked copy (Verify gives the
            // marked one its name back only when that's free) is numbered with it
            files.Add(tempFolderPath, "img1.jpg", tempFolderPath, "p1.jpg", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "img1_invalid.cr3", tempFolderPath, "p1_invalid.cr3", new DateTime(2000, 1, 1));
            files.Add(tempFolderPath, "img2_invalid.jpg", tempFolderPath, "p2_invalid.jpg", new DateTime(2000, 1, 2));
            files.Add(tempFolderPath, "img2.cr3", tempFolderPath, "p2.cr3", new DateTime(2000, 1, 2));
            files.Add(tempFolderPath, "img3.cr3", tempFolderPath, "p3.cr3", new DateTime(2000, 1, 3));
            files.Add(tempFolderPath, "img3_invalid.cr3", tempFolderPath, "p3_invalid.cr3", new DateTime(2000, 1, 3));
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(tempFolder, new RenameConfig() { FilenamePattern = "p{counter:1}", AdditionalFiles = true });

            files.Validate();
            Directory.GetFiles(tempFolderPath).Should().HaveCount(6);
        }

        [Test]
        public void AMarkedPhotoIsOrderedAsIfItWasntMarked()
        {
            // Files of the same second are ordered by their names, and a marked photo by its name without the marker, so it gets
            // the number it would get unmarked. The names beside it are chosen so that the marker changes the order whether the
            // names are compared by their characters' codes or by the culture's rules.
            var others = new[] { "x-y.pri", "x!.pri", "xA.pri", "x0.pri", "x~.pri" };
            var unmarked = RenamedInOrder("unmarked", others.Append("x.pri"));
            var marked = RenamedInOrder("marked", others.Append("x_invalid.pri"));

            unmarked.Remove("x.pri", out var newName).Should().BeTrue();
            unmarked["x_invalid.pri"] = Path.GetFileNameWithoutExtension(newName) + "_invalid.pri";
            marked.Should().Equal(unmarked);

            // Renames the files, all of the same date, in a folder of their own, and gives each file's new name by its old one
            Dictionary<string, string> RenamedInOrder(string folderName, IEnumerable<string> names)
            {
                var folder = Path.Combine(tempFolderPath, folderName);
                Directory.CreateDirectory(folder);
                var date = new DateTime(2000, 1, 1);
                foreach (var name in names)
                {
                    var path = Path.Combine(folder, name);
                    File.WriteAllText(path, name);
                    File.SetCreationTime(path, date);
                    File.SetLastWriteTime(path, date);
                }

                new Rename(reporter).RenameFilesInFolder(new DirectoryInfo(folder), new RenameConfig() { FilenamePattern = "p{counter:1}" });

                return Directory.GetFiles(folder).ToDictionary(path => File.ReadAllText(path), path => Path.GetFileName(path));
            }
        }
    }
}