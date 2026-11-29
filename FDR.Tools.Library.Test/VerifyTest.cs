using System;
using System.IO;
using System.Threading;
using NUnit.Framework;
using AwesomeAssertions;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class VerifyTest : TempFolderTestBase
    {
        private string filePath;
        private string md5Path;
        private string errPath;
        private string missingPath;
        private const string fileContent = "1234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890";
        private const string hash = "Scs2COKzP61rZd+MuPSWaA==";

        [OneTimeSetUp]
        public override void OneTimeSetUp()
        {
            base.OneTimeSetUp();

            filePath = Path.Combine(tempFolderPath, "test.jpg");
            md5Path = Path.Combine(tempFolderPath, ".test.jpg.md5");
            errPath = Path.Combine(tempFolderPath, "test.jpg.error");
            missingPath = Path.Combine(tempFolderPath, "missing.jpg");
        }

        [SetUp]
        public override void SetUp()
        {
            base.SetUp();

            File.WriteAllText(filePath, fileContent);
            File.SetLastWriteTime(filePath, new DateTime(2000, 12, 31));

            File.WriteAllText(md5Path, hash);
            File.SetLastWriteTime(md5Path, new DateTime(2000, 12, 31));
        }

        [Test]
        public void FileNamingTests()
        {
            Verify.GetMd5FileName(new FileInfo(filePath)).Should().Be(md5Path, "Invalid MD5 filename was calculated");
            Verify.GetFileNameFromMD5(new FileInfo(md5Path)).Should().Be(filePath, "Invalid filename was calculated from MD5 filename");
            Verify.GetErrorFileName(new FileInfo(filePath)).Should().Be(errPath, "Invalid error filename was calculated");
            Verify.GetFileNameFromError(new FileInfo(errPath)).Should().Be(filePath, "Invalid filename was calculated from error filename");
        }

        [Test]
        public void ComputeHashTests()
        {
            Verify.ComputeHash(new FileInfo(filePath)).Should().Be(hash);
            Verify.ComputeHash(new FileInfo(md5Path)).Should().NotBe(hash);
        }

        [Test]
        public void VerifyTests()
        {
            new Verify(reporter).VerifyFolder(tempFolder);
            File.Exists(errPath).Should().BeFalse();
            reporter.Of(MessageType.Success).Should().ContainSingle().Which.Should().StartWith("Verification of 1 files in ").And.Contain(" folder succeeded...");
            reporter.Of(MessageType.Error).Should().BeEmpty();

            File.WriteAllText(md5Path, "dummy");
            new Verify(reporter).VerifyFolder(tempFolder);
            File.Exists(errPath).Should().BeTrue();
            reporter.Of(MessageType.Error).Should().ContainSingle().Which.Should().Contain(" folder resulted in 1 errors!");
        }

        [Test]
        public void CreateHashFileTests()
        {
            File.Delete(md5Path);
            File.Exists(md5Path).Should().BeFalse();
            Verify.CreateHashFile(md5Path, hash, DateTime.UtcNow);
            File.Exists(md5Path).Should().BeTrue();
            File.ReadAllText(md5Path).Should().Be(hash);
        }

        [Test]
        public void IsValidImageTests()
        {
            Verify.IsValidImage((string)null).Should().BeFalse();
            Verify.IsValidImage((FileInfo)null).Should().BeFalse();

            Verify.IsValidImage("dummy").Should().BeFalse();

            Verify.IsValidImage(missingPath).Should().BeFalse();
            Verify.IsValidImage(new FileInfo(missingPath)).Should().BeFalse();

            Verify.IsValidImage(filePath).Should().BeFalse();
            Verify.IsValidImage(new FileInfo(filePath)).Should().BeFalse();

            string name = Guid.NewGuid().ToString() + ".jpg";
            var jpgPath = Path.Combine(tempFolderPath, name);
            files.Add(tempFolderPath, name, true);
            files.CreateFiles();
            files.ValidateSource();

            Verify.IsValidImage(jpgPath).Should().BeTrue();
            Verify.IsValidImage(new FileInfo(jpgPath)).Should().BeTrue();
        }

        [Test]
        public void ValidateImageTests()
        {
            new Verify(reporter).ValidateImage(new FileInfo(missingPath)).Should().BeFalse();

            new Verify(reporter).ValidateImage(new FileInfo(filePath)).Should().BeFalse();

            string name = Guid.NewGuid().ToString() + ".jpg";
            var jpgPath = Path.Combine(tempFolderPath, name);
            files.Add(tempFolderPath, name, true);
            files.CreateFiles();
            files.ValidateSource();

            new Verify(reporter).ValidateImage(new FileInfo(jpgPath)).Should().BeTrue();
        }

        [Test]
        public void HashFolderStopsWhenCancelled()
        {
            // Cancelled when the files are listed, before the hashing starts: no file is hashed and no hash file is written
            File.Delete(md5Path);
            using var tokenSource = new CancellationTokenSource();
            reporter.CancelAt(tokenSource, "Loaded ", 1, MessageType.Detail);

            System.Action hash = () => new Verify(reporter).HashFolder(tempFolder, false, null, tokenSource.Token);
            hash.Should().Throw<OperationCanceledException>().WithMessage("Hashing cancelled after 0 of 1 files!*");

            File.Exists(md5Path).Should().BeFalse();
        }

        [Test]
        public void VerifyFolderStopsWhenCancelled()
        {
            // Cancelled when the files are listed, before the verification starts
            using var tokenSource = new CancellationTokenSource();
            reporter.CancelAt(tokenSource, "Loaded ", 1, MessageType.Detail);

            System.Action verify = () => new Verify(reporter).VerifyFolder(tempFolder, tokenSource.Token);
            verify.Should().Throw<OperationCanceledException>().WithMessage("Verification cancelled after 0 of 1 files!*");

            File.Exists(errPath).Should().BeFalse();
        }

        [Test]
        public void HashTests()
        {
            File.Delete(md5Path);
            File.Exists(md5Path).Should().BeFalse("after deleted");
            new Verify(reporter).HashFolder(tempFolder);
            File.Exists(md5Path).Should().BeTrue("after HashFolder");
            File.ReadAllText(md5Path).Should().Be(hash);
            new Verify(reporter).HashFolder(tempFolder);
            File.Exists(md5Path).Should().BeTrue("after second HashFolder");
            File.ReadAllText(md5Path).Should().Be(hash);
        }

        [Test]
        public void RehashTests()
        {
            var begin = DateTime.UtcNow.AddMilliseconds(-300);
            File.WriteAllText(md5Path, "dummy");
            new Verify(reporter).HashFolder(tempFolder, true);
            File.Exists(md5Path).Should().BeTrue();
            File.ReadAllText(md5Path).Should().Be(hash);
            File.GetLastWriteTimeUtc(md5Path).Should().Be(File.GetLastWriteTimeUtc(filePath));
            File.GetCreationTimeUtc(md5Path).Should().BeAfter(begin);
            new Verify(reporter).HashFolder(tempFolder, true);
            File.Exists(md5Path).Should().BeTrue();
            File.ReadAllText(md5Path).Should().Be(hash);
        }
    }
}