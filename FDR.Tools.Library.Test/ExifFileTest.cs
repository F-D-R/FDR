using System;
using System.IO;
using NUnit.Framework;
using AwesomeAssertions;
using NUnit.Framework.Internal;
using static System.Runtime.InteropServices.JavaScript.JSType;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class ExifFileTest : TempFolderTestBase
    {

        [Test]
        public void ExifFileConstructor()
        {
            DateTime date = new DateTime(2001, 2, 3, 4, 5, 6);
            DateTime defaultDate = new DateTime(1601, 1, 1, 1, 0, 0);
            string fileName = "1.jpg";
            string fileFullName = Path.Combine(tempFolderPath, fileName);

            var fi = files.Add(tempFolderPath, fileName, tempFolderPath, fileName, date, date, date);
            fi.Should().NotBeNull();
            fi.CreationTime.Should().Be(defaultDate);
            fi.DirectoryName.Should().Be(tempFolderPath);
            fi.Exists.Should().BeFalse();
            fi.Extension.Should().Be(".jpg");
            fi.FullName.Should().Be(fileFullName);
            fi.LastWriteTime.Should().Be(defaultDate);
            fi.Name.Should().Be(fileName);

            var ef = new ExifFile(fi);
            ef.Should().NotBeNull();
            ef.CreationTime.Should().Be(defaultDate);
            ef.DirectoryName.Should().Be(tempFolderPath);
            ef.IsExifLoaded.Should().BeFalse();     //Has to be before .ExifTime
            ef.ExifTime.Should().Be(defaultDate);
            ef.IsExifLoaded.Should().BeTrue();      //Has to be after .ExifTime
            ef.Exists.Should().BeFalse();
            ef.Extension.Should().Be(".jpg");
            ef.FullName.Should().Be(fileFullName);
            ef.LastWriteTime.Should().Be(defaultDate);
            ef.Name.Should().Be(fileName);
            ef.OriginalFullName.Should().Be(fileFullName);
            ef.OriginalName.Should().Be(fileName);

            files.CreateFiles();

            fi.Refresh();
            fi.Should().NotBeNull();
            fi.CreationTime.Should().Be(date);
            fi.DirectoryName.Should().Be(tempFolderPath);
            fi.Exists.Should().BeTrue();
            fi.Extension.Should().Be(".jpg");
            fi.FullName.Should().Be(fileFullName);
            fi.LastWriteTime.Should().Be(date);
            fi.Name.Should().Be(fileName);

            ef = new ExifFile(fi);
            ef.Should().NotBeNull();
            ef.CreationTime.Should().Be(date);
            ef.DirectoryName.Should().Be(tempFolderPath);
            ef.IsExifLoaded.Should().BeFalse();     //Has to be before .ExifTime
            ef.ExifTime.Should().Be(date);
            ef.IsExifLoaded.Should().BeTrue();      //Has to be after .ExifTime
            ef.Exists.Should().BeTrue();
            ef.Extension.Should().Be(".jpg");
            ef.FullName.Should().Be(fileFullName);
            ef.LastWriteTime.Should().Be(date);
            ef.Name.Should().Be(fileName);
            ef.OriginalFullName.Should().Be(fileFullName);
            ef.OriginalName.Should().Be(fileName);
        }

        [Test]
        public void CopyAndSwitchTo()
        {
            string fileName = "1.jpg";
            string fileFullName = Path.Combine(tempFolderPath, fileName);
            string fileNewName = "2.jpg";
            string fileNewLocation = Path.Combine(tempFolderPath, fileNewName);

            var fi = files.Add(tempFolderPath, fileName, true);
            files.CreateFiles();
            fi.Refresh();
            files.Add(tempFolderPath, fileNewName, true);

            var ef = new ExifFile(fi);
            ef.Should().NotBeNull();

            ef.CopyAndSwitchTo(fileNewLocation);
            ef.FullName.Should().Be(fileNewLocation);
            ef.Name.Should().Be(fileNewName);
            ef.OriginalFullName.Should().Be(fileFullName);
            ef.OriginalName.Should().Be(fileName);

            files.Validate();
        }

        [Test]
        public void ACopyNeverTakesThePlaceOfAFile()
        {
            // The import's copies, streamed or written from the bytes read already, never overwrite a file that's there: the copy
            // stops instead, and the file is still the original
            var fi = files.Add(tempFolderPath, "1.cr3", true);
            files.CreateFiles();
            fi.Refresh();
            var there = Path.Combine(tempFolderPath, "2.cr3");
            File.WriteAllText(there, "a photo that's there");
            var ef = new ExifFile(fi);

            System.Action streamed = () => ef.CopyAndSwitchTo(there);
            System.Action fromBytes = () => ef.WriteAndSwitchTo(there, [1, 2, 3]);

            streamed.Should().Throw<IOException>();
            fromBytes.Should().Throw<IOException>();
            File.ReadAllText(there).Should().Be("a photo that's there");
            ef.FullName.Should().Be(fi.FullName);
        }

        [Test]
        public void MoveTo()
        {
            // The file follows its move, while the original name stays known
            string fileName = "1.jpg";
            string fileFullName = Path.Combine(tempFolderPath, fileName);
            string fileNewName = "2.jpg";
            string fileNewLocation = Path.Combine(tempFolderPath, fileNewName);

            var fi = files.Add(tempFolderPath, fileName, tempFolderPath, fileNewName);
            files.CreateFiles();
            fi.Refresh();

            var ef = new ExifFile(fi);
            ef.MoveTo(fileNewLocation);

            ef.FullName.Should().Be(fileNewLocation);
            ef.Name.Should().Be(fileNewName);
            ef.OriginalFullName.Should().Be(fileFullName);
            ef.OriginalName.Should().Be(fileName);
            files.Validate();
        }

    }
}