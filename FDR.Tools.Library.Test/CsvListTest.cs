using System;
using System.IO;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    // The CSV list of a folder's ratings (CsvList): the same bytes from every computer, as the CSV standard has them, with the byte
    // order mark, so Excel opens a name with accents right on a double click
    [TestFixture]
    public class CsvListTest : TempFolderTestBase
    {
        private const string Header = "Photo;Measured at;Size in frame;Sharpness;Pose;Movement;Level;Level text;No level reason\r\n";

        private static string TextOf(byte[] content)
        {
            content.Take(3).Should().Equal((byte)0xEF, (byte)0xBB, (byte)0xBF);
            return Encoding.UTF8.GetString(content, 3, content.Length - 3);
        }

        private static CsvList.Row Named(string photo) => new(photo, "the eye", 380, 1, null, Level.Sharp, null);

        // Whole numbers, CRLF line ends, an empty value where there's none, the size in the frame empty until the model gives it, the
        // level as its number and in words, else why there's none
        [Test]
        public void ARowHoldsThePhotosValues()
        {
            var content = CsvList.ContentOf([
                new CsvList.Row("260823_0101", "the eye", 392, 12, 3, Level.Best, null),
                new CsvList.Row("260823_0104", "the body", null, 12, null, null, WhyNoLevel.BodyTracked),
                new CsvList.Row("260823_0110", null, null, 1000, null, null, WhyNoLevel.NoPlace),
                new CsvList.Row("260823_0111", "the AF points in focus", 0, 13, null, Level.Trash, null)]);

            TextOf(content).Should().Be(Header
                + "260823_0101;the eye;;392;12;3;3;Best;\r\n"
                + "260823_0104;the body;;;12;;;;the body tracked\r\n"
                + "260823_0110;;;;1000;;;;no AF place\r\n"
                + "260823_0111;the AF points in focus;;0;13;;0;Trash;\r\n");
        }

        // A list of no photos is its header alone
        [Test]
        public void AListOfNoPhotosIsItsHeader()
        {
            TextOf(CsvList.ContentOf([])).Should().Be(Header);
        }

        // In the order of the names in any letter case, the same name in other capitals by its characters, so every computer writes
        // the same
        [Test]
        public void TheRowsAreInTheOrderOfTheNames()
        {
            var content = CsvList.ContentOf(new[] { "b", "a", "B", "c", "A", "a2" }.Select(Named));

            TextOf(content).Split("\r\n").Skip(1).Select(row => row.Split(';')[0]).Should().Equal("A", "a", "a2", "B", "b", "c", "");
        }

        // A value with a semicolon, a quote or a line break in quotes, its quotes doubled, as Linux allows them in a file name
        [Test]
        public void AValueWithASeparatorIsQuoted()
        {
            var content = CsvList.ContentOf(new[] { "a;b", "c \"d\"", "e\nf", "g\rh", "i,j" }.Select(Named));

            TextOf(content).Should().Be(Header
                + "\"a;b\";the eye;;380;1;;2;Sharp;\r\n"
                + "\"c \"\"d\"\"\";the eye;;380;1;;2;Sharp;\r\n"
                + "\"e\nf\";the eye;;380;1;;2;Sharp;\r\n"
                + "\"g\rh\";the eye;;380;1;;2;Sharp;\r\n"
                + "i,j;the eye;;380;1;;2;Sharp;\r\n");
        }

        // Only when it differs from the list there, so an unchanged one keeps its date, also while another program has it open, as
        // Excel does; not hidden, though its temporary file was
        [Test]
        public void AListIsWrittenOnlyWhenItChanged()
        {
            var folder = new DirectoryInfo(tempFolderPath);
            var path = Path.Combine(tempFolderPath, "ratings.csv");
            var old = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

            CsvList.Write(folder, "ratings.csv", [1, 2, 3]).Should().BeTrue();
            File.SetLastWriteTimeUtc(path, old);
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
                CsvList.Write(folder, "ratings.csv", [1, 2, 3]).Should().BeFalse();
            File.GetLastWriteTimeUtc(path).Should().Be(old);
            CsvList.Write(folder, "ratings.csv", [1, 2]).Should().BeTrue();

            File.ReadAllBytes(path).Should().Equal((byte)1, (byte)2);
            File.GetAttributes(path).HasFlag(FileAttributes.Hidden).Should().BeFalse();
            Directory.GetFileSystemEntries(tempFolderPath).Select(Path.GetFileName).Should().Equal("ratings.csv");
        }

        // A list that can't be written leaves no temporary file
        [Test]
        public void AListThatCantBeWrittenLeavesNoTemporaryFile()
        {
            Directory.CreateDirectory(Path.Combine(tempFolderPath, "ratings.csv"));

            FluentActions.Invoking(() => CsvList.Write(new DirectoryInfo(tempFolderPath), "ratings.csv", [1, 2, 3]))
                .Should().Throw<Exception>().Where(exception => exception is IOException || exception is UnauthorizedAccessException);

            Directory.GetFileSystemEntries(tempFolderPath).Select(Path.GetFileName).Should().Equal("ratings.csv");
        }
    }
}
