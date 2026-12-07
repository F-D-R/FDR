using System.IO;
using NUnit.Framework;
using AwesomeAssertions;
using NUnit.Framework.Internal;

namespace FDR.Tools.Library.Test
{
    // A rename with a folder in front of the name moves the files there, relative to their folder
    [TestFixture]
    public class RenameIntoAnotherFolderTest : TempFolderTestBase
    {
        private string parentFolderPath = null!;
        private string sourceFolderPath = null!;
        private string childFolderPath = null!;
        private string grandChildFolderPath = null!;
        private string parallelFolderPath = null!;
        private DirectoryInfo sourceFolder = null!;

        public override void OneTimeSetUp()
        {
            base.OneTimeSetUp();
            parentFolderPath = Path.Combine(tempFolderPath, "parent");
            sourceFolderPath = Path.Combine(parentFolderPath, "source");
            childFolderPath = Path.Combine(sourceFolderPath, "child");
            grandChildFolderPath = Path.Combine(childFolderPath, "grandchild");
            parallelFolderPath = Path.Combine(parentFolderPath, "parallel");
            sourceFolder = new DirectoryInfo(sourceFolderPath);
        }

        [Test]
        public void MoveFilesToChildFolder()
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();
            config.FileFilter = "*.CR3|*.CR2";
            config.FilenamePattern = "child/{name}";

            files.Add(sourceFolderPath, "aaa.cr3", childFolderPath, "aaa.cr3");
            files.Add(sourceFolderPath, "bbb.cr2", childFolderPath, "bbb.cr2");
            files.Add(sourceFolderPath, "ccc.jpg", sourceFolderPath, "ccc.jpg");
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(sourceFolder, config);

            files.Validate();
        }

        [Test]
        public void MoveFilesToGrandChildFolder()
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();
            config.FileFilter = "*.CR3|*.CR2";
            config.FilenamePattern = "child/grandchild/{name}";

            files.Add(sourceFolderPath, "aaa.cr3", grandChildFolderPath, "aaa.cr3");
            files.Add(sourceFolderPath, "bbb.cr2", grandChildFolderPath, "bbb.cr2");
            files.Add(sourceFolderPath, "ccc.jpg", sourceFolderPath, "ccc.jpg");
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(sourceFolder, config);

            files.Validate();
        }

        [Test]
        public void MoveFilesToParentFolder()
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();
            config.FileFilter = "*.CR3|*.CR2";
            config.FilenamePattern = "../{name}";

            files.Add(sourceFolderPath, "aaa.cr3", parentFolderPath, "aaa.cr3");
            files.Add(sourceFolderPath, "bbb.cr2", parentFolderPath, "bbb.cr2");
            files.Add(sourceFolderPath, "ccc.jpg", sourceFolderPath, "ccc.jpg");
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(sourceFolder, config);

            files.Validate();
        }

        [Test]
        public void MoveFilesToParallelFolder()
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();
            config.FileFilter = "*.CR3|*.CR2";
            config.FilenamePattern = "../parallel/{name}";

            files.Add(sourceFolderPath, "aaa.cr3", parallelFolderPath, "aaa.cr3");
            files.Add(sourceFolderPath, "bbb.cr2", parallelFolderPath, "bbb.cr2");
            files.Add(sourceFolderPath, "ccc.jpg", sourceFolderPath, "ccc.jpg");
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(sourceFolder, config);

            files.Validate();
        }

        [Test]
        public void RenameFilesToGrandChildFolder()
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();
            config.FileFilter = "*.CR3|*.CR2";
            config.FilenamePattern = "child/grandchild/{name}_{name}";

            files.Add(sourceFolderPath, "aaa.cr3", grandChildFolderPath, "aaa_aaa.cr3");
            files.Add(sourceFolderPath, "bbb.cr2", grandChildFolderPath, "bbb_bbb.cr2");
            files.Add(sourceFolderPath, "ccc.jpg", sourceFolderPath, "ccc.jpg");
            files.CreateFiles();

            new Rename(reporter).RenameFilesInFolder(sourceFolder, config);

            files.Validate();
        }
    }
}