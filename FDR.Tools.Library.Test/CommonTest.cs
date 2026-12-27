using System;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using NUnit.Framework;
using AwesomeAssertions;
using System.Linq;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class CommonTest : TempFolderTestBase
    {
        [Test]
        public void ANetworkPlaceIsToldFromThisComputersOwn()
        {
            Common.IsOnNetworkDrive(@"\\server\share\library.db").Should().BeTrue();
            Common.IsOnNetworkDrive(Path.Combine(tempFolderPath, "library.db")).Should().BeFalse();
            Common.IsOnNetworkDrive(Path.Combine(tempFolderPath, "none", "library.db")).Should().BeFalse("it needn't be there");
        }

        [Test]
        public void IsFolderValidTests()
        {
            string folder = Path.GetTempPath();
            folder.Should().NotBeNullOrWhiteSpace();
            Common.IsFolderValid(folder, reporter).Should().BeTrue();
            Common.IsFolderValid(Path.Combine(folder, Guid.NewGuid().ToString()), reporter).Should().BeFalse();
            Common.IsFolderValid(null, reporter).Should().BeFalse();
            Common.IsFolderValid("  ", reporter).Should().BeFalse();
            reporter.Of(MessageType.Error).Should().Equal("Folder doesn't exist!", "Folder name is missing!", "Folder name is missing!");
        }

        [Test]
        public void ATimeIsShownInHoursMinutesAndSecondsOrUnderASecondInMilliseconds()
        {
            Common.GetTimeString(TimeSpan.Zero).Should().Be("0ms");
            Common.GetTimeString(TimeSpan.FromMilliseconds(43)).Should().Be("43ms");
            Common.GetTimeString(TimeSpan.FromMilliseconds(999.4)).Should().Be("999ms");
            Common.GetTimeString(TimeSpan.FromMilliseconds(999.6)).Should().Be("1s", "it rounds to a second, so it isn't shown in milliseconds");
            Common.GetTimeString(TimeSpan.FromSeconds(1.9)).Should().Be("2s", "it's rounded, not cut");
            Common.GetTimeString(TimeSpan.FromSeconds(59.5)).Should().Be("1m", "the parts that are 0 are left out");
            Common.GetTimeString(TimeSpan.FromSeconds(754)).Should().Be("12m 34s");
            Common.GetTimeString(TimeSpan.FromSeconds(3605)).Should().Be("1h 5s");
            Common.GetTimeString(TimeSpan.FromSeconds(6015.4)).Should().Be("1h 40m 15s");
            Common.GetTimeString(TimeSpan.FromHours(26)).Should().Be("26h", "there are no days");
        }

        [Test]
        public void AMergeAddsTheListedFilesThatArentInTheListYet()
        {
            // An import's list gets each action's listing of the folder: a file in it already stays as it is, with what's known of
            // it, and a name that differs only in the letter case is another file (as on Linux)
            var folder = Path.Combine(tempFolderPath, "merge");
            ExifFile Listed(string name) => new(new FileInfo(Path.Combine(folder, name)));
            var list = new List<ExifFile>() { Listed("a.cr3"), Listed("b.cr3") };
            var known = list[1];

            list.Merge([Listed("b.cr3"), Listed("c.cr3"), Listed("B.cr3")]);

            list.Select(f => f.Name).Should().Equal("a.cr3", "b.cr3", "c.cr3", "B.cr3");
            list[1].Should().BeSameAs(known);
        }

        [Test]
        public void AMergeIntoAnImportsLongListIsQuick()
        {
            // An import's list holds every file of the run (18,000-35,000 in the user's import of 8,788 files): a merge that
            // went through the whole list for each listed file took up to 78 s
            var folder = Path.Combine(tempFolderPath, "long");
            ExifFile Listed(int number) => new(new FileInfo(Path.Combine(folder, $"{number:00000}.cr3")));
            var list = Enumerable.Range(0, 8000).Select(Listed).ToList();
            var listing = Enumerable.Range(4000, 8000).Select(Listed).ToList();

            var watch = System.Diagnostics.Stopwatch.StartNew();
            list.Merge(listing);
            watch.Stop();

            list.Should().HaveCount(12000);
            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1));
        }

        [Test]
        public void TheNearestExistingFolderOfAFolderThatExistsIsTheFolder()
        {
            var folder = Directory.CreateDirectory(Path.Combine(tempFolderPath, "nearest", "day")).FullName;

            Common.NearestExistingFolder(folder).Should().Be(folder);
        }

        [Test]
        public void AFolderThatIsGoneGivesTheFirstFolderAboveItThatExists()
        {
            // A day folder renamed with a subject, a level or more down: the folder the web's folder selector starts at
            var year = Directory.CreateDirectory(Path.Combine(tempFolderPath, "gone", "2026")).FullName;
            File.WriteAllText(Path.Combine(year, "file.txt"), "");

            Common.NearestExistingFolder(Path.Combine(year, "260401")).Should().Be(year);
            Common.NearestExistingFolder(Path.Combine(year, "260401", "RAW", "deeper")).Should().Be(year);
            Common.NearestExistingFolder(Path.Combine(year, "file.txt", "sub")).Should().Be(year, "a file isn't a folder");
            // Either separator, as a path kept or typed elsewhere may have the other one: on Windows both are separators, on Linux
            // the backslashes are taken for separators once the path as it is isn't there
            var other = Path.DirectorySeparatorChar == '/' ? '\\' : '/';
            Common.NearestExistingFolder(year + other + "260401" + other + "RAW").Should().Be(year);
            Common.NearestExistingFolder(year + other).Should().Be(year);
            // At worst the drive, which keeps its separator
            var root = Path.GetPathRoot(year)!;
            Common.NearestExistingFolder(Path.Combine(root, Guid.NewGuid().ToString(), "2026")).Should().Be(root);
        }

        [Test]
        public void AFolderOnADriveThatIsGoneGivesNone()
        {
            // A card taken out: not even its drive is there. (On Linux every full path is on /, which is always there.)
            if (!OperatingSystem.IsWindows()) Assert.Ignore("Windows drive letters only");
            var used = DriveInfo.GetDrives().Select(drive => char.ToUpperInvariant(drive.Name[0])).ToHashSet();
            var free = Enumerable.Range('D', 'Z' - 'D' + 1).Select(letter => (char)letter).First(letter => !used.Contains(letter));

            Common.NearestExistingFolder($@"{free}:\DCIM\100CANON").Should().BeNull();
        }

        [Test]
        public void APathWithACharacterNoFolderCanHaveGivesNone()
        {
            Common.NearestExistingFolder(Path.Combine(tempFolderPath, "a\0b")).Should().BeNull();
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   ")]
        [TestCase("2026")]              // relative: it would go by the program's own folder
        public void ATextThatIsntAFullPathGivesNone(string text)
        {
            Common.NearestExistingFolder(text).Should().BeNull();
        }

        [Test]
        public void ShowAttributeHelpWithRedirectedOutput()
        {
            // The test runner redirects the output, like "FDR.exe -help > help.txt", so there's no console window to ask for its width
            Console.IsOutputRedirected.Should().BeTrue("the test needs a redirected output");

            Common.ShowAttributeHelp(reporter, CommandLine.GetHelpList<Operation>(), false);

            var lines = reporter.Of(MessageType.Info);
            lines.Should().Contain(line => line.Contains(CommandLine.NameOf(Operation.Help)));
            lines.Should().OnlyContain(line => line.Length <= 80, "the text is wrapped to 80 characters");
        }

        [Test]
        public void GetExifDateOnly()
        {
            const string txtFile = "no_exif.txt";
            const string jpgFile = "exif.jpg";
            var exif = new DateTime(2001, 1, 1, 1, 1, 1);

            // TXT, because a JPG is always created with EXIF date
            var txt = files.Add(tempFolderPath, txtFile, tempFolderPath, txtFile);
            var jpg = files.Add(tempFolderPath, jpgFile, tempFolderPath, jpgFile, null, null, exif);
            files.CreateFiles();

            txt.GetExifDateOnly().Should().BeNull();
            jpg.GetExifDateOnly().Should().Be(exif);
        }

        [Test]
        public void GetExifDateWithDefault()
        {
            const string txtFile = "no_exif.txt";
            const string jpgFile = "exif.jpg";
            var exif = new DateTime(2001, 1, 1, 1, 1, 1);
            var defaultDate = new DateTime(2002, 2, 2, 2, 2, 2);

            // TXT, because a JPG is always created with EXIF date
            var txt = files.Add(tempFolderPath, txtFile, tempFolderPath, txtFile);
            var jpg = files.Add(tempFolderPath, jpgFile, tempFolderPath, jpgFile, null, null, exif);
            files.CreateFiles();

            txt.GetExifDate(defaultDate).Should().Be(defaultDate);
            jpg.GetExifDate(defaultDate).Should().Be(exif);
        }

        [Test]
        public void GetExifDate()
        {
            const string txtFileCreated = "created.txt";
            const string txtFileModified = "modified.txt";
            const string jpgFile = "exif.jpg";
            var first = new DateTime(2001, 1, 1, 1, 1, 1);
            var second = new DateTime(2002, 2, 2, 2, 2, 2);
            var exif = new DateTime(2003, 3, 3, 3, 3, 3);

            // TXT, because a JPG is always created with EXIF date
            var txtCreated = files.Add(tempFolderPath, txtFileCreated, tempFolderPath, txtFileCreated, first, second, null);
            var txtModified = files.Add(tempFolderPath, txtFileModified, tempFolderPath, txtFileModified, second, first, null);
            var jpg = files.Add(tempFolderPath, jpgFile, tempFolderPath, jpgFile, null, null, exif);
            files.CreateFiles();

            txtCreated.GetExifDate().Should().Be(first);
            txtModified.GetExifDate().Should().Be(first);
            jpg.GetExifDate().Should().Be(exif);
        }

        // DateTimeOriginal is when the photo was shot, and IFD0 DateTime when the file was last saved: the same for a camera's
        // original, later for a photo a phone saved again (an edit, a copy), by up to a month in the user's phone JPGs. The
        // shooting time comes from DateTimeOriginal, then DateTimeDigitized, and only without both from DateTime.
        [TestCase(true, true, "2024:05:01 10:00:00")]
        [TestCase(false, true, "2024:05:01 10:00:01")]
        [TestCase(false, false, "2024:05:03 22:00:00")]
        public void TheShootingTimeComesFromDateTimeOriginalBeforeTheSavedDate(bool original, bool digitized, string shot)
        {
            var path = Path.Combine(tempFolderPath, "saved.jpg");
            using (var image = new Image<Rgb24>(10, 10))
            {
                var exif = new ExifProfile();
                exif.SetValue(ExifTag.DateTime, "2024:05:03 22:00:00");
                if (original) exif.SetValue(ExifTag.DateTimeOriginal, "2024:05:01 10:00:00");
                if (digitized) exif.SetValue(ExifTag.DateTimeDigitized, "2024:05:01 10:00:01");
                image.Metadata.ExifProfile = exif;
                image.SaveAsJpeg(path);
            }

            new FileInfo(path).GetExifDateOnly().Should().Be(DateTime.ParseExact(shot, "yyyy:MM:dd HH:mm:ss", null));
            new ExifFile(new FileInfo(path)).ExifTime.Should().Be(DateTime.ParseExact(shot, "yyyy:MM:dd HH:mm:ss", null));
        }

        [Test]
        public void FileDateComparerNonExif()
        {
            const string file1 = "c.txt";
            const string file2 = "b.txt";
            const string file3 = "a.txt";
            var first = new DateTime(2001, 1, 1, 1, 1, 1);
            var second = new DateTime(2002, 2, 2, 2, 2, 2);
            var third = new DateTime(2003, 3, 3, 3, 3, 3);

            var files = new List<FileInfo>();
            files.Add(base.files.Add(tempFolderPath, file3, tempFolderPath, file3, third, third, null));
            files.Add(base.files.Add(tempFolderPath, file2, tempFolderPath, file2, second, second, null));
            files.Add(base.files.Add(tempFolderPath, file1, tempFolderPath, file1, first, first, null));
            base.files.CreateFiles();
            files.ForEach(f => f.Refresh());

            var exifFiles = new List<ExifFile>();
            exifFiles.Add(new ExifFile(files[0]));
            exifFiles.Add(new ExifFile(files[1]));
            exifFiles.Add(new ExifFile(files[2]));

            exifFiles[0].Name.Should().Be(file3);
            exifFiles[1].Name.Should().Be(file2);
            exifFiles[2].Name.Should().Be(file1);

            exifFiles = exifFiles.OrderBy(f => f.ExifTime).ToList();

            exifFiles[0].Name.Should().Be(file1);
            exifFiles[1].Name.Should().Be(file2);
            exifFiles[2].Name.Should().Be(file3);
        }

        [Test]
        public void FileDateComparerExif()
        {
            const string file1 = "c.jpg";
            const string file2 = "b.jpg";
            const string file3 = "a.jpg";
            var first = new DateTime(2001, 1, 1, 1, 1, 1);
            var second = new DateTime(2002, 2, 2, 2, 2, 2);
            var third = new DateTime(2003, 3, 3, 3, 3, 3);

            var files = new List<ExifFile>();
            files.Add(new ExifFile(base.files.Add(tempFolderPath, file3, tempFolderPath, file3, null, null, third)));
            files.Add(new ExifFile(base.files.Add(tempFolderPath, file2, tempFolderPath, file2, null, null, second)));
            files.Add(new ExifFile(base.files.Add(tempFolderPath, file1, tempFolderPath, file1, null, null, first)));
            base.files.CreateFiles();

            files[0].Name.Should().Be(file3);
            files[1].Name.Should().Be(file2);
            files[2].Name.Should().Be(file1);

            files = files.OrderBy(f => f.ExifTime).ToList();

            files[0].Name.Should().Be(file1);
            files[1].Name.Should().Be(file2);
            files[2].Name.Should().Be(file3);
        }

        [TestCase("b.txt", "20010101", "20010101", "20010101", "a.txt", "20020202", "20020202", "20020202")]
        [TestCase("b.txt", "20010101", "20010101", "20000303", "a.txt", "20020202", "20020202", "20000101")]
        [TestCase("b.txt", "20010101", "20040404", "20000303", "a.txt", "20020202", "20030303", "20000101")]
        [TestCase("b.txt", "20040404", "20010101", "20000303", "a.txt", "20030303", "20020202", "20000101")]

        [TestCase("b.txt", "20010101", "20010101", null, "a.txt", "20020202", "20020202", null)]
        [TestCase("b.txt", "20010101", "20040404", null, "a.txt", "20020202", "20030303", null)]
        [TestCase("b.txt", "20040404", "20010101", null, "a.txt", "20030303", "20020202", null)]

        [TestCase("b.txt", "20010101", null, null, "a.txt", "20020202", null, null)]
        [TestCase("b.txt", null, "20010101", null, "a.txt", null, "20020202", null)]
        [TestCase("b.txt", "20010101", null, null, "a.txt", null, "20020202", null)]
        [TestCase("b.txt", null, "20010101", null, "a.txt", "20020202", null, null)]

        [TestCase("b.jpg", "20010101", "20010101", "20010101", "a.jpg", "20020202", "20020202", "20020202")]
        [TestCase("b.jpg", "20040404", "20040404", "20010101", "a.jpg", "20000101", "20000101", "20020202")]
        [TestCase("b.jpg", null, "20040404", "20010101", "a.jpg", null, "20000101", "20020202")]
        [TestCase("b.jpg", "20040404", null, "20010101", "a.jpg", "20000101", null, "20020202")]
        [TestCase("b.jpg", null, "20040404", "20010101", "a.jpg", "20000101", null, "20020202")]
        [TestCase("b.jpg", "20040404", null, "20010101", "a.jpg", null, "20000101", "20020202")]
        [TestCase("b.jpg", null, null, "20010101", "a.jpg", null, null, "20020202")]

        [TestCase("b.jpg", "20010101", "20010101", "20010101", "a.txt", "20020202", "20020202", "20020202")]
        [TestCase("b.jpg", "20040404", "20040404", "20010101", "a.txt", "20020202", "20020202", "20020202")]
        [TestCase("b.jpg", "20040404", "20040404", "20010101", "a.txt", "20020202", "20020202", null)]
        [TestCase("b.jpg", "20040404", "20040404", "20010101", "a.txt", "20020202", null, null)]
        [TestCase("b.jpg", "20040404", null, "20010101", "a.txt", "20020202", null, null)]
        [TestCase("b.jpg", null, "20040404", "20010101", "a.txt", "20020202", null, null)]
        [TestCase("b.jpg", null, null, "20010101", "a.txt", "20020202", null, null)]
        [TestCase("b.jpg", "20040404", "20040404", "20010101", "a.txt", null, "20020202", null)]
        [TestCase("b.jpg", "20040404", null, "20010101", "a.txt", null, "20020202", null)]
        [TestCase("b.jpg", null, "20040404", "20010101", "a.txt", null, "20020202", null)]
        [TestCase("b.jpg", null, null, "20010101", "a.txt", null, "20020202", null)]

        [TestCase("b.txt", "20010101", "20010101", "20010101", "a.jpg", "20020202", "20020202", "20020202")]
        [TestCase("b.txt", "20010101", "20010101", "20010101", "a.jpg", "20000101", "20000101", "20020202")]
        [TestCase("b.txt", "20010101", "20010101", null, "a.jpg", "20000101", "20000101", "20020202")]
        [TestCase("b.txt", "20010101", "20010101", null, "a.jpg", "20000101", null, "20020202")]
        [TestCase("b.txt", "20010101", "20010101", null, "a.jpg", null, "20000101", "20020202")]
        [TestCase("b.txt", "20010101", "20010101", null, "a.jpg", null, null, "20020202")]
        [TestCase("b.txt", "20010101", null, null, "a.jpg", "20000101", "20000101", "20020202")]
        [TestCase("b.txt", "20010101", null, null, "a.jpg", "20000101", null, "20020202")]
        [TestCase("b.txt", "20010101", null, null, "a.jpg", null, "20000101", "20020202")]
        [TestCase("b.txt", "20010101", null, null, "a.jpg", null, null, "20020202")]
        [TestCase("b.txt", null, "20010101", null, "a.jpg", "20000101", "20000101", "20020202")]
        [TestCase("b.txt", null, "20010101", null, "a.jpg", "20000101", null, "20020202")]
        [TestCase("b.txt", null, "20010101", null, "a.jpg", null, "20000101", "20020202")]
        [TestCase("b.txt", null, "20010101", null, "a.jpg", null, null, "20020202")]
        public void FileDateComparerGeneric(string file1, string created1, string modified1, string exif1, string file2, string created2, string modified2, string exif2)
        {
            const string format = "yyyyMMdd";
            DateTime? createdDate1 = created1 != null ? DateTime.ParseExact(created1, format, null) : null;
            DateTime? modifiedDate1 = modified1 != null ? DateTime.ParseExact(modified1, format, null) : null;
            DateTime? exifDate1 = exif1 != null ? DateTime.ParseExact(exif1, format, null) : null;
            DateTime? createdDate2 = created2 != null ? DateTime.ParseExact(created2, format, null) : null;
            DateTime? modifiedDate2 = modified2 != null ? DateTime.ParseExact(modified2, format, null) : null;
            DateTime? exifDate2 = exif2 != null ? DateTime.ParseExact(exif2, format, null) : null;

            var files = new List<FileInfo>();
            files.Add(base.files.Add(tempFolderPath, file2, tempFolderPath, file2, createdDate2, modifiedDate2, exifDate2));
            files.Add(base.files.Add(tempFolderPath, file1, tempFolderPath, file1, createdDate1, modifiedDate1, exifDate1));
            base.files.CreateFiles();
            files.ForEach(f => f.Refresh());

            var exifFiles = new List<ExifFile>();
            exifFiles.Add(new ExifFile(files[0]));
            exifFiles.Add(new ExifFile(files[1]));

            exifFiles[0].Name.Should().Be(file2);
            exifFiles[1].Name.Should().Be(file1);

            exifFiles = exifFiles.OrderBy(f => f.ExifTime).ToList();

            exifFiles[0].Name.Should().Be(file1);
            exifFiles[1].Name.Should().Be(file2);
        }

        [TestCase(".", "*.xxx")]
        [TestCase(".", null, typeof(ArgumentNullException))]
        [TestCase(".", "  ", typeof(ArgumentException))]
        [TestCase(null, "*.*", typeof(ArgumentNullException))]
        [TestCase("xxxxxxxxxxxx", "*.*", typeof(DirectoryNotFoundException))]
        public void GetFilesValidationTests(string? folder, string? filter, Type? ex = null)
        {
            DirectoryInfo? di = null;
            if (!string.IsNullOrWhiteSpace(folder))
                di = new DirectoryInfo(folder);

            if (ex != null)
                Assert.Throws(ex, delegate { Common.GetFiles(di!, filter!, false); });
            else
                Assert.That(Common.GetFiles(di!, filter!, false), Is.Not.Null);
        }

        [TestCase(".", true)]
        [TestCase(".", null, typeof(ArgumentNullException))]
        [TestCase(".", false, typeof(InvalidDataException))]
        [TestCase(null, true, typeof(ArgumentNullException))]
        [TestCase("xxxxxxxxxxxx", true, typeof(DirectoryNotFoundException))]
        public void GetFilesWithImportConfigValidationTests(string? folder, bool? validConfig, Type? ex = null)
        {
            DirectoryInfo? di = null;
            if (!string.IsNullOrWhiteSpace(folder))
                di = new DirectoryInfo(folder);

            ImportConfig? config = new ImportConfig();
            if (validConfig == null)
                config = null;
            else if (validConfig == true)
                config.DestRoot = ".";
            else if (validConfig == false)
                config.DestRoot = null;

            if (ex != null)
                Assert.Throws(ex, delegate { Common.GetFiles(di!, config!); });
            else
                Assert.That(Common.GetFiles(di!, config!), Is.Not.Null);
        }

        [Test]
        public void GetFilesWithOutputCancelled()
        {
            // A stopped listing ends with the stop, not with "Loaded N files"
            files.Add(tempFolderPath, "1.jpg", true);
            files.CreateFiles();
            using var tokenSource = new CancellationTokenSource();
            tokenSource.Cancel();

            System.Action list = () => Common.GetFilesWithOutput(reporter, tempFolder, "*.*", true, tokenSource.Token);
            list.Should().Throw<OperationCanceledException>().WithMessage($"Cancelled while loading the files from {tempFolder}!");
            reporter.Messages.Select(m => m.Message).Should().Equal($"Loading files from {tempFolder}...");
        }

        // The fraction of the shooting second is the digits after the decimal point: "05" is 0.05 seconds (a Canon writes
        // hundredths), "5" is 0.5; without digits it's 0
        [TestCase("05", 500_000)]
        [TestCase("5", 5_000_000)]
        [TestCase("123", 1_230_000)]
        [TestCase(" 19 ", 1_900_000)]
        [TestCase("", 0)]
        [TestCase("ab", 0)]
        public void TheFractionOfTheShootingSecond(string value, long ticks)
        {
            var subIfd = new MetadataExtractor.Formats.Exif.ExifSubIfdDirectory();
            subIfd.Set(MetadataExtractor.Formats.Exif.ExifDirectoryBase.TagSubsecondTimeOriginal, value);

            Common.GetExifSubSecond(new MetadataExtractor.Directory[] { subIfd }).Should().Be(TimeSpan.FromTicks(ticks));
            Common.GetExifSubSecond(new MetadataExtractor.Directory[] { new MetadataExtractor.Formats.Exif.ExifSubIfdDirectory() }).Should().Be(TimeSpan.Zero, "no fraction without the tag");
        }

        [Test]
        public void SelectingFromAListingSaysWhatWasTakenOfIt()
        {
            // The listing line counts every file; the selection says how many of them the command takes, by which filter. FDR's
            // own files and the hidden ones (a Mac's ._ files) are never taken, not even with *.*, and then the line says so. The
            // files of other folders in a shared list (an import's) don't count.
            var sub = Path.Combine(tempFolderPath, "sub");
            Directory.CreateDirectory(sub);
            foreach (var name in new[] { "a.jpg", ".a.jpg.md5", "b.CR3", "a.jpg.error", ".day.importing", "notes.txt", "._a.jpg" })
                File.WriteAllText(Path.Combine(tempFolderPath, name), "x");
            File.WriteAllText(Path.Combine(sub, "c.jpg"), "x");
            var listing = Common.GetFiles(tempFolder, "*.*", true);
            listing.Add(new ExifFile(new FileInfo(Path.Combine(Path.GetTempPath(), "elsewhere.jpg"))));

            Common.GetFilesWithOutput(reporter, listing, tempFolder, "*.JPG|*.CR3", true).Select(f => f.Name).Should().BeEquivalentTo("a.jpg", "b.CR3", "c.jpg");
            Common.GetFilesWithOutput(reporter, listing, tempFolder, "*.*", false).Select(f => f.Name).Should().BeEquivalentTo("a.jpg", "b.CR3", "notes.txt");

            reporter.Messages.Select(m => m.Message).Should().Equal(
                "Selecting *.JPG|*.CR3 files...", "Selected 3 of the 8 files: *.JPG|*.CR3 (without the 1 hash, error, marker and hidden files)",
                "Selecting *.* files...", "Selected 3 of the 7 files: *.* (without the 4 hash, error, marker and hidden files)");
            reporter.Messages.Should().OnlyContain(m => m.Type == MessageType.Detail);
        }

        [Test]
        public void GetFilesFindAll()
        {
            files.Add(tempFolderPath, "1.aaa");
            files.Add(tempFolderPath, "2.bbb");
            files.Add(tempFolderPath, "3.ccc");
            files.CreateFiles();

            var getFiles = Common.GetFiles(tempFolder, "*.*", false);

            Console.WriteLine("files:");
            files.ForEach(f => Console.WriteLine(f.GetSourcePath()));
            Console.WriteLine("GetFiles:");
            getFiles.ForEach(f => Console.WriteLine(f.FullName));

            getFiles.Where(gf => !files.Select(f => f.GetSourcePath()).Contains(gf.FullName)).Any().Should().BeFalse("'GetFiles has more results'");
            files.Where(f => !getFiles.Select(gf => gf.FullName).Contains(f.GetSourcePath())).Any().Should().BeFalse("'There are files missing from GetFiles result'");
        }

        [Test]
        public void GetFilesWithImportConfigFindAll()
        {
            files.Add(tempFolderPath, "1.aaa");
            files.Add(tempFolderPath, "2.bbb");
            files.Add(tempFolderPath, "3.ccc");
            files.CreateFiles();

            var config = new ImportConfig();
            config.DestRoot = tempFolderPath;
            config.FileFilter = "*.*";

            var getFiles = Common.GetFiles(tempFolder, config);

            Console.WriteLine("files:");
            files.ForEach(f => Console.WriteLine(f.GetSourcePath()));
            Console.WriteLine("GetFiles:");
            getFiles.ForEach(f => Console.WriteLine(f.FullName));

            getFiles.Where(gf => !files.Select(f => f.GetSourcePath()).Contains(gf.FullName)).Any().Should().BeFalse("'GetFiles has more results'");
            files.Where(f => !getFiles.Select(gf => gf.FullName).Contains(f.GetSourcePath())).Any().Should().BeFalse("'There are files missing from GetFiles result'");
        }

        [Test]
        public void GetFilesFindSome()
        {
            files.Add(tempFolderPath, "1.aaa");
            files.Add(tempFolderPath, "2.bbb");
            files.Add(tempFolderPath, "3.aaa");
            files.CreateFiles();

            var getFiles = Common.GetFiles(tempFolder, "*.AAA", false);

            Console.WriteLine("files:");
            files.ForEach(f => Console.WriteLine(f.GetSourcePath()));
            Console.WriteLine("GetFiles:");
            getFiles.ForEach(f => Console.WriteLine(f.FullName));

            getFiles.Where(gf => !files.Where(f => f.Name.EndsWith(".AAA", StringComparison.InvariantCultureIgnoreCase)).Select(f => f.GetSourcePath()).Contains(gf.FullName)).Any().Should().BeFalse("'GetFiles has more results'");
            files.Where(f => f.Name.EndsWith(".AAA", StringComparison.InvariantCultureIgnoreCase) && !getFiles.Select(gf => gf.FullName).Contains(f.GetSourcePath())).Any().Should().BeFalse("'There are files missing from GetFiles result'");
        }

        [Test]
        public void GetFilesWithImportConfigFindSome()
        {
            files.Add(tempFolderPath, "1.aaa");
            files.Add(tempFolderPath, "2.bbb");
            files.Add(tempFolderPath, "3.aaa");
            files.CreateFiles();

            var config = new ImportConfig();
            config.DestRoot = tempFolderPath;
            config.FileFilter = "*.AAA";

            var getFiles = Common.GetFiles(tempFolder, config);

            Console.WriteLine("files:");
            files.ForEach(f => Console.WriteLine(f.GetSourcePath()));
            Console.WriteLine("GetFiles:");
            getFiles.ForEach(f => Console.WriteLine(f.FullName));

            getFiles.Where(gf => !files.Where(f => f.Name.EndsWith(".AAA", StringComparison.InvariantCultureIgnoreCase)).Select(f => f.GetSourcePath()).Contains(gf.FullName)).Any().Should().BeFalse("'GetFiles has more results'");
            files.Where(f => f.Name.EndsWith(".AAA", StringComparison.InvariantCultureIgnoreCase) && !getFiles.Select(gf => gf.FullName).Contains(f.GetSourcePath())).Any().Should().BeFalse("'There are files missing from GetFiles result'");
        }

        [Test]
        public void GetFilesFindAllNonRecursive()
        {
            var sep = Path.DirectorySeparatorChar;
            files.Add(tempFolderPath, "1.aaa");
            files.Add(tempFolderPath, "2.bbb");
            files.Add(tempFolderPath, "3.ccc");
            files.Add(tempFolderPath, $"subfolder{sep}4.ddd");
            files.Add(tempFolderPath, $"subfolder{sep}5.eee");
            files.CreateFiles();
            files.RemoveAt(3);
            files.RemoveAt(3);

            var getFiles = Common.GetFiles(tempFolder, "*.*", false);

            Console.WriteLine("files:");
            files.ForEach(f => Console.WriteLine(f.GetSourcePath()));
            Console.WriteLine("GetFiles:");
            getFiles.ForEach(f => Console.WriteLine(f.FullName));

            getFiles.Where(gf => !files.Select(f => f.GetSourcePath()).Contains(gf.FullName)).Any().Should().BeFalse("'GetFiles has more results'");
            files.Where(f => !getFiles.Select(gf => gf.FullName).Contains(f.GetSourcePath())).Any().Should().BeFalse("'There are files missing from GetFiles result'");
        }

        [Test]
        public void GetFilesFindAllRecursive()
        {
            var sep = Path.DirectorySeparatorChar;
            files.Add(tempFolderPath, "1.aaa");
            files.Add(tempFolderPath, "2.bbb");
            files.Add(tempFolderPath, "3.ccc");
            files.Add(tempFolderPath, $"subfolder{sep}4.ddd");
            files.Add(tempFolderPath, $"subfolder{sep}5.eee");
            files.CreateFiles();

            var getFiles = Common.GetFiles(tempFolder, "*.*", true);

            Console.WriteLine("files:");
            files.ForEach(f => Console.WriteLine(f.GetSourcePath()));
            Console.WriteLine("GetFiles:");
            getFiles.ForEach(f => Console.WriteLine(f.FullName));

            getFiles.Where(gf => !files.Select(f => f.GetSourcePath()).Contains(gf.FullName)).Any().Should().BeFalse("'GetFiles has more results'");
            files.Where(f => !getFiles.Select(gf => gf.FullName).Contains(f.GetSourcePath())).Any().Should().BeFalse("'There are files missing from GetFiles result'");
        }

        [Test]
        public void TheListingLeavesOutTheFoldersASystemKeepsForItself()
        {
            // Run on the NAS, the listing sees the folders Synology keeps next to the photos, which Windows doesn't see over the
            // network: Synology Photos' thumbnails (@eaDir, about 5 for each photo), the recycle bin and the snapshots; on an NTFS
            // drive read on Linux (the backup drive on the NAS), also Windows' recycle bin and System Volume Information, which
            // Windows marks as system folders. Their files aren't photos to hash, verify or back up, so they aren't even listed.
            // The names are compared in any letter case; a folder whose name only contains such a name is the user's.
            var photo = Path.Combine(tempFolderPath, "a.jpg");
            var dayPhoto = Path.Combine(tempFolderPath, "day", "b.jpg");
            var usersOwn = Path.Combine(tempFolderPath, "@eaDir notes", "c.jpg");
            var paths = new[]
            {
                photo, dayPhoto, usersOwn,
                Path.Combine(tempFolderPath, "@eaDir", "a.jpg", "SYNOPHOTO_THUMB_M.jpg"),
                Path.Combine(tempFolderPath, "day", "@eaDir", "b.jpg", "SYNOPHOTO_THUMB_XL.jpg"),
                Path.Combine(tempFolderPath, "#recycle", "deleted.jpg"),
                Path.Combine(tempFolderPath, "day", "#Recycle", "deleted.jpg"),
                Path.Combine(tempFolderPath, "#snapshot", "snapshot1", "a.jpg"),
                Path.Combine(tempFolderPath, "$RECYCLE.BIN", "S-1-5-21", "$R1.jpg"),
                Path.Combine(tempFolderPath, "System Volume Information", "x.jpg")
            };
            foreach (var path in paths)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, "");
            }

            Common.GetFiles(tempFolder, "*.jpg", true).Select(f => f.FullName).Should().BeEquivalentTo(photo, dayPhoto, usersOwn);
        }

        [Test]
        public void GetFilesWithImportConfigFindAllRecursive()
        {
            var sep = Path.DirectorySeparatorChar;
            files.Add(tempFolderPath, "1.aaa");
            files.Add(tempFolderPath, "2.bbb");
            files.Add(tempFolderPath, "3.ccc");
            files.Add(tempFolderPath, $"subfolder{sep}4.ddd");
            files.Add(tempFolderPath, $"subfolder{sep}5.eee");
            files.CreateFiles();

            var config = new ImportConfig();
            config.DestRoot = tempFolderPath;
            config.FileFilter = "*.*";

            var getFiles = Common.GetFiles(tempFolder, config);

            Console.WriteLine("files:");
            files.ForEach(f => Console.WriteLine(f.GetSourcePath()));
            Console.WriteLine("GetFiles:");
            getFiles.ForEach(f => Console.WriteLine(f.FullName));

            getFiles.Where(gf => !files.Select(f => f.GetSourcePath()).Contains(gf.FullName)).Any().Should().BeFalse("'GetFiles has more results'");
            files.Where(f => !getFiles.Select(gf => gf.FullName).Contains(f.GetSourcePath())).Any().Should().BeFalse("'There are files missing from GetFiles result'");
        }

        [Test]
        public void GetFilesFindSomeRecursive()
        {
            var sep = Path.DirectorySeparatorChar;
            files.Add(tempFolderPath, "1.aaa");
            files.Add(tempFolderPath, "2.bbb");
            files.Add(tempFolderPath, "3.aaa");
            files.Add(tempFolderPath, $"subfolder{sep}4.ddd");
            files.Add(tempFolderPath, $"subfolder{sep}5.aaa");
            files.CreateFiles();

            var getFiles = Common.GetFiles(tempFolder, "*.AAA", true);

            Console.WriteLine("files:");
            files.ForEach(f => Console.WriteLine(f.GetSourcePath()));
            Console.WriteLine("GetFiles:");
            getFiles.ForEach(f => Console.WriteLine(f.FullName));

            getFiles.Where(gf => !files.Where(f => f.Name.EndsWith(".AAA", StringComparison.InvariantCultureIgnoreCase)).Select(f => f.GetSourcePath()).Contains(gf.FullName)).Any().Should().BeFalse("'GetFiles has more results'");
            files.Where(f => f.Name.EndsWith(".AAA", StringComparison.InvariantCultureIgnoreCase) && !getFiles.Select(gf => gf.FullName).Contains(f.GetSourcePath())).Any().Should().BeFalse("'There are files missing from GetFiles result'");
        }

        [Test]
        public void GetFilesWithImportConfigFindSomeRecursive()
        {
            var sep = Path.DirectorySeparatorChar;
            files.Add(tempFolderPath, "1.aaa");
            files.Add(tempFolderPath, "2.bbb");
            files.Add(tempFolderPath, "3.aaa");
            files.Add(tempFolderPath, $"subfolder{sep}4.ddd");
            files.Add(tempFolderPath, $"subfolder{sep}5.aaa");
            files.CreateFiles();

            var config = new ImportConfig();
            config.DestRoot = tempFolderPath;
            config.FileFilter = "*.AAA";

            var getFiles = Common.GetFiles(tempFolder, config);

            Console.WriteLine("files:");
            files.ForEach(f => Console.WriteLine(f.GetSourcePath()));
            Console.WriteLine("GetFiles:");
            getFiles.ForEach(f => Console.WriteLine(f.FullName));

            getFiles.Where(gf => !files.Where(f => f.Name.EndsWith(".AAA", StringComparison.InvariantCultureIgnoreCase)).Select(f => f.GetSourcePath()).Contains(gf.FullName)).Any().Should().BeFalse("'GetFiles has more results'");
            files.Where(f => f.Name.EndsWith(".AAA", StringComparison.InvariantCultureIgnoreCase) && !getFiles.Select(gf => gf.FullName).Contains(f.GetSourcePath())).Any().Should().BeFalse("'There are files missing from GetFiles result'");
        }

        // The list version selects as the folder version lists (item 19): a pattern matches a file's name, in any letter case,
        // the file in the folder or, when recursive, below it; a file that matches several patterns is selected once. Before, a
        // recursive pattern that starts with a name took any text in front of it (xIMG_2.JPG for IMG*.JPG), and a file of two
        // patterns was selected twice, so Resize or Hash would have worked on it twice at the same time.
        [TestCase("IMG*.JPG", true, "IMG_1.JPG|sub/IMG_3.JPG")]
        [TestCase("IMG*.JPG", false, "IMG_1.JPG")]
        [TestCase("*.JPG|IMG*", true, "IMG_1.JPG|xIMG_2.JPG|sub/IMG_3.JPG|sub/xIMG_4.JPG")]
        [TestCase("*.jpg", false, "IMG_1.JPG|xIMG_2.JPG")]
        public void TheListIsSelectedFromAsTheFolderIsListed(string filter, bool recursive, string expected)
        {
            foreach (var name in new[] { "IMG_1.JPG", "xIMG_2.JPG", Path.Combine("sub", "IMG_3.JPG"), Path.Combine("sub", "xIMG_4.JPG"), "other.txt" })
                files.Add(tempFolderPath, name);
            files.CreateFiles();
            var allFiles = Common.GetFiles(tempFolder, "*.*", true);
            string Relative(ExifFile file) => Path.GetRelativePath(tempFolderPath, file.FullName).Replace(Path.DirectorySeparatorChar, '/');

            var selected = Common.GetFiles(allFiles, tempFolder, filter, recursive);

            selected.Select(Relative).Should().BeEquivalentTo(expected.Split('|'));
            Common.GetFiles(tempFolder, filter, recursive).Select(Relative).Should().BeEquivalentTo(expected.Split('|'), "the folder version lists the same");
        }

        // A whole path, as Cleanup looks up a RAW's hash and error files, selects that file of the folder only
        [Test]
        public void AWholePathSelectsThatFile()
        {
            files.Add(tempFolderPath, "a.cr3");
            files.Add(tempFolderPath, ".a.cr3.md5");
            files.Add(tempFolderPath, Path.Combine("sub", ".a.cr3.md5"));
            files.CreateFiles();
            var allFiles = Common.GetFiles(tempFolder, "*.*", true);
            var hashFile = Path.Combine(tempFolderPath, ".a.cr3.md5");

            Common.GetFiles(allFiles, tempFolder, hashFile, false).Select(f => f.FullName).Should().Equal(hashFile);
            Common.GetFiles(allFiles, tempFolder, Path.Combine(tempFolderPath, ".b.cr3.md5"), false).Should().BeEmpty();
        }

        // The list version answers from the listing alone, without asking the disk: a folder deleted since the listing still has
        // its listed files, and a folder that never was has none. Before, it checked the folder on the disk first and threw for
        // a missing one, which cost a network round trip on the NAS for each of Cleanup's lookups of a RAW's hash file.
        [Test]
        public void TheListIsSelectedFromWithoutTheDisk()
        {
            files.Add(tempFolderPath, "1.aaa");
            files.Add(tempFolderPath, Path.Combine("sub", "2.aaa"));
            files.CreateFiles();
            var allFiles = Common.GetFiles(tempFolder, "*.*", true);
            var subfolderPath = Path.Combine(tempFolderPath, "sub");
            Directory.Delete(subfolderPath, true);

            Common.GetFiles(allFiles, new DirectoryInfo(subfolderPath), "*.aaa", false).Select(f => f.FullName).Should().Equal(Path.Combine(subfolderPath, "2.aaa"));
            Common.GetFiles(allFiles, new DirectoryInfo(Path.Combine(tempFolderPath, "never")), "*.aaa", true).Should().BeEmpty();
        }

        [Test]
        public void GetFilesOfAListFindSomeRecursive()
        {
            var sep = Path.DirectorySeparatorChar;
            files.Add(tempFolderPath, "1.aaa");
            files.Add(tempFolderPath, "2.bbb");
            files.Add(tempFolderPath, "3.aaa");
            files.Add(tempFolderPath, $"subfolder{sep}4.ddd");
            files.Add(tempFolderPath, $"subfolder{sep}5.aaa");
            files.CreateFiles();

            var allFiles = Common.GetFiles(tempFolder, "*.*", true);

            var getFiles = Common.GetFiles(allFiles, tempFolder, "*.AAA", true);

            Console.WriteLine("files:");
            files.ForEach(f => Console.WriteLine(f.GetSourcePath()));
            Console.WriteLine("GetFiles:");
            getFiles.ForEach(f => Console.WriteLine(f.FullName));

            getFiles.Where(gf => !files.Where(f => f.Name.EndsWith(".AAA", StringComparison.InvariantCultureIgnoreCase)).Select(f => f.GetSourcePath()).Contains(gf.FullName)).Any().Should().BeFalse("'GetFiles has more results'");
            files.Where(f => f.Name.EndsWith(".AAA", StringComparison.InvariantCultureIgnoreCase) && !getFiles.Select(gf => gf.FullName).Contains(f.GetSourcePath())).Any().Should().BeFalse("'There are files missing from GetFiles result'");
        }

        [Test]
        public void GetFilesOfAListFindSomeNonRecursive()
        {
            var sep = Path.DirectorySeparatorChar;
            files.Add(tempFolderPath, "1.aaa");
            files.Add(tempFolderPath, "2.bbb");
            files.Add(tempFolderPath, "3.AAA");
            files.Add(tempFolderPath, $"subfolder{sep}4.ddd");
            files.Add(tempFolderPath, $"subfolder{sep}5.aaa");
            files.CreateFiles();

            var allFiles = Common.GetFiles(tempFolder, "*.*", true);

            var getFiles = Common.GetFiles(allFiles, tempFolder, "*.AAA", false);

            Console.WriteLine("files:");
            files.ForEach(f => Console.WriteLine(f.GetSourcePath()));
            Console.WriteLine("GetFiles:");
            getFiles.ForEach(f => Console.WriteLine(f.FullName));

            getFiles.Count.Should().Be(2);
            var validFiles = new List<string>() { files[0].GetSourcePath(), files[2].GetSourcePath() };
            getFiles.Where(gf => !validFiles.Contains(gf.FullName)).Any().Should().BeFalse("'GetFiles has more results'");
            validFiles.Where(f => !getFiles.Select(gf => gf.FullName).Contains(f)).Any().Should().BeFalse("'There are files missing from GetFiles result'");
        }

        [Test]
        public void GetFilesOfAListFindSomeNonRecursiveInSubfolder()
        {
            var sep = Path.DirectorySeparatorChar;
            files.Add(tempFolderPath, "1.aaa");
            files.Add(tempFolderPath, "2.bbb");
            files.Add(tempFolderPath, "3.AAA");
            files.Add(tempFolderPath, $"subfolder{sep}4.ddd");
            files.Add(tempFolderPath, $"subfolder{sep}5.aaa");
            files.CreateFiles();

            var allFiles = Common.GetFiles(tempFolder, "*.*", true);

            var getFiles = Common.GetFiles(allFiles, new DirectoryInfo(Path.Combine(tempFolderPath, "subfolder")), "*.AAA", false);

            Console.WriteLine("files:");
            files.ForEach(f => Console.WriteLine(f.GetSourcePath()));
            Console.WriteLine("GetFiles:");
            getFiles.ForEach(f => Console.WriteLine(f.FullName));

            getFiles.Count.Should().Be(1);
            var validFiles = new List<string>() { files[4].GetSourcePath() };
            getFiles.Where(gf => !validFiles.Contains(gf.FullName)).Any().Should().BeFalse("'GetFiles has more results'");
            validFiles.Where(f => !getFiles.Select(gf => gf.FullName).Contains(f)).Any().Should().BeFalse("'There are files missing from GetFiles result'");
        }

        [Test]
        public void GetFilesOfAListFindSomeRecursiveInSubfolder()
        {
            var sep = Path.DirectorySeparatorChar;
            files.Add(tempFolderPath, "1.aaa");
            files.Add(tempFolderPath, "2.bbb");
            files.Add(tempFolderPath, "3.AAA");
            files.Add(tempFolderPath, $"subfolder{sep}4.ddd");
            files.Add(tempFolderPath, $"subfolder{sep}5.aaa");
            files.Add(tempFolderPath, $"subfolder{sep}subsubfolder{sep}6.fff");
            files.Add(tempFolderPath, $"subfolder{sep}subsubfolder{sep}7.aaa");
            files.CreateFiles();

            var allFiles = Common.GetFiles(tempFolder, "*.*", true);

            var getFiles = Common.GetFiles(allFiles, new DirectoryInfo(Path.Combine(tempFolderPath, "subfolder")), "*.AAA", true);

            Console.WriteLine("files:");
            files.ForEach(f => Console.WriteLine(f.GetSourcePath()));
            Console.WriteLine("GetFiles:");
            getFiles.ForEach(f => Console.WriteLine(f.FullName));

            getFiles.Count.Should().Be(2);
            var validFiles = new List<string>() { files[4].GetSourcePath(), files[6].GetSourcePath() };
            getFiles.Where(gf => !validFiles.Contains(gf.FullName)).Any().Should().BeFalse("'GetFiles has more results'");
            validFiles.Where(f => !getFiles.Select(gf => gf.FullName).Contains(f)).Any().Should().BeFalse("'There are files missing from GetFiles result'");
        }

    }
}