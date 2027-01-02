using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    // The Excel list of a folder's measurements (MeasurementsWorkbook). What a workbook is made of is checked by KeywordsWorkbookTest.
    [TestFixture]
    public class MeasurementsWorkbookTest : TempFolderTestBase
    {
        private const string Header = "Photo;Measured at;Size in frame;Sharpness;Pose;Movement;Level;Level text;No level reason";

        // Each row's cells with a semicolon between them, the empty ones too
        internal static List<string> RowsOf(byte[] content) =>
            Workbook.Read(new MemoryStream(content)).Select(row => string.Join(';', MeasurementsWorkbook.Columns.Select((_, column) => row.GetValueOrDefault(column, "")))).ToList();

        private static MeasurementsWorkbook.Row Named(string photo, int sharpness = 380) => new(photo, "the eye", sharpness, 1, null, Level.Sharp, null);

        // An empty value where there's none, the size in the frame empty until the model gives it, the level as its number and in
        // words, else why there's none
        [Test]
        public void ARowHoldsThePhotosValues()
        {
            var content = MeasurementsWorkbook.ContentOf([
                new MeasurementsWorkbook.Row("260823_0101", "the eye", 392, 12, 3, Level.Best, null),
                new MeasurementsWorkbook.Row("260823_0104", "the body", null, 12, null, null, WhyNoLevel.BodyTracked),
                new MeasurementsWorkbook.Row("260823_0110", null, null, 1000, null, null, WhyNoLevel.NoPlace),
                new MeasurementsWorkbook.Row("260823_0111", "the AF points in focus", 0, 13, null, Level.Trash, null)]);

            RowsOf(content).Should().Equal(Header,
                "260823_0101;the eye;;392;12;3;3;Best;",
                "260823_0104;the body;;;12;;;;the body tracked",
                "260823_0110;;;;1000;;;;no AF place",
                "260823_0111;the AF points in focus;;0;13;;0;Trash;");
        }

        // So Excel sorts and filters them as numbers, and a photo named by numbers alone keeps its zeros
        [Test]
        public void TheNumbersAreNumbersAndTheNamesTexts()
        {
            var content = MeasurementsWorkbook.ContentOf([new MeasurementsWorkbook.Row("0012", "the eye", 392, 12, 5, Level.Best, null)]);

            using var zip = new ZipArchive(new MemoryStream(content));
            using var reader = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
            reader.ReadToEnd().Should().Contain("<c r=\"D2\"><v>392</v></c><c r=\"E2\"><v>12</v></c><c r=\"F2\"><v>5</v></c><c r=\"G2\"><v>3</v></c>")
                .And.Contain("<c r=\"A2\" s=\"1\" t=\"inlineStr\"><is><t>0012</t></is></c>");
        }

        // A list of no photos is its header alone
        [Test]
        public void AListOfNoPhotosIsItsHeader()
        {
            RowsOf(MeasurementsWorkbook.ContentOf([])).Should().Equal(Header);
        }

        // In the order of the names in any letter case, the same name in other capitals by its characters, so every computer writes
        // the same
        [Test]
        public void TheRowsAreInTheOrderOfTheNames()
        {
            var content = MeasurementsWorkbook.ContentOf(new[] { "b", "a", "B", "c", "A", "a2" }.Select(name => Named(name)));

            RowsOf(content).Skip(1).Select(row => row.Split(';')[0]).Should().Equal("A", "a", "a2", "B", "b", "c");
        }

        // Only when it differs from the list there, so an unchanged one keeps its date, also while another program has it open, as
        // Excel does; not hidden, though its temporary file was
        [Test]
        public void AListIsWrittenOnlyWhenItChanged()
        {
            var folder = new DirectoryInfo(tempFolderPath);
            var path = Path.Combine(tempFolderPath, "measurements.xlsx");
            var old = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

            MeasurementsWorkbook.Write(folder, "measurements.xlsx", MeasurementsWorkbook.ContentOf([Named("a")])).Should().BeTrue();
            File.SetLastWriteTimeUtc(path, old);
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
                MeasurementsWorkbook.Write(folder, "measurements.xlsx", MeasurementsWorkbook.ContentOf([Named("a")])).Should().BeFalse();
            File.GetLastWriteTimeUtc(path).Should().Be(old);
            MeasurementsWorkbook.Write(folder, "measurements.xlsx", MeasurementsWorkbook.ContentOf([Named("a", 381)])).Should().BeTrue();

            RowsOf(File.ReadAllBytes(path))[1].Should().Be("a;the eye;;381;1;;2;Sharp;");
            File.GetAttributes(path).HasFlag(FileAttributes.Hidden).Should().BeFalse();
            Directory.GetFileSystemEntries(tempFolderPath).Select(Path.GetFileName).Should().Equal("measurements.xlsx");
        }

        // The zip file around the same list differs by the time it was made, and between Windows and Linux, which pack it in another way
        [Test]
        public void TheSameListMadeLaterOrElsewhereIsUnchanged()
        {
            var path = Path.Combine(tempFolderPath, "measurements.xlsx");
            var content = MeasurementsWorkbook.ContentOf([Named("a")]);
            using (var zip = new ZipArchive(new MemoryStream(content)))
            using (var other = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                foreach (var entry in zip.Entries)
                {
                    var copy = other.CreateEntry(entry.FullName, CompressionLevel.NoCompression);
                    copy.LastWriteTime = new DateTimeOffset(2026, 1, 2, 3, 4, 6, TimeSpan.Zero);
                    using var from = entry.Open();
                    using var to = copy.Open();
                    from.CopyTo(to);
                }
            }
            var written = File.ReadAllBytes(path);
            written.Should().NotEqual(content);

            MeasurementsWorkbook.Write(new DirectoryInfo(tempFolderPath), "measurements.xlsx", content).Should().BeFalse();

            File.ReadAllBytes(path).Should().Equal(written);
        }

        // Such as an empty file, or a text under the list's name
        [TestCase("")]
        [TestCase("a;the eye;;380;1;;2;Sharp;")]
        public void AFileThatIsntAWorkbookIsReplaced(string text)
        {
            var path = Path.Combine(tempFolderPath, "measurements.xlsx");
            File.WriteAllBytes(path, Encoding.UTF8.GetBytes(text));

            MeasurementsWorkbook.Write(new DirectoryInfo(tempFolderPath), "measurements.xlsx", MeasurementsWorkbook.ContentOf([Named("a")])).Should().BeTrue();

            RowsOf(File.ReadAllBytes(path)).Should().HaveCount(2);
        }

        // A list that can't be written leaves no temporary file
        [Test]
        public void AListThatCantBeWrittenLeavesNoTemporaryFile()
        {
            Directory.CreateDirectory(Path.Combine(tempFolderPath, "measurements.xlsx"));

            FluentActions.Invoking(() => MeasurementsWorkbook.Write(new DirectoryInfo(tempFolderPath), "measurements.xlsx", MeasurementsWorkbook.ContentOf([Named("a")])))
                .Should().Throw<Exception>().Where(exception => exception is IOException || exception is UnauthorizedAccessException);

            Directory.GetFileSystemEntries(tempFolderPath).Select(Path.GetFileName).Should().Equal("measurements.xlsx");
        }
    }
}
