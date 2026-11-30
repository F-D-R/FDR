using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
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
            HashFile.Compute(new FileInfo(filePath)).FileHash.Should().Be(hash);
            HashFile.Compute(new FileInfo(md5Path)).FileHash.Should().NotBe(hash);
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
        public void WriteHashFileTests()
        {
            // A new hash file is hidden and gets the photo's date; an existing one is rewritten in place and stays hidden
            File.Delete(md5Path);
            var date = new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);
            HashFile.Compute(new FileInfo(filePath)).Write(md5Path, date, false);
            FileHashIn(md5Path).Should().Be(hash);
            File.GetAttributes(md5Path).HasFlag(FileAttributes.Hidden).Should().BeTrue();
            File.GetLastWriteTimeUtc(md5Path).Should().Be(date);

            HashFile.Compute(new FileInfo(filePath)).Write(md5Path, date.AddDays(1), true);
            File.GetAttributes(md5Path).HasFlag(FileAttributes.Hidden).Should().BeTrue();
            File.GetLastWriteTimeUtc(md5Path).Should().Be(date.AddDays(1));
            HashFile.Parse(File.ReadAllText(md5Path)).IsCurrent.Should().BeTrue();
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
            FileHashIn(md5Path).Should().Be(hash);
            new Verify(reporter).HashFolder(tempFolder);
            File.Exists(md5Path).Should().BeTrue("after second HashFolder");
            FileHashIn(md5Path).Should().Be(hash);
        }

        [Test]
        public void RehashTests()
        {
            var begin = DateTime.UtcNow.AddMilliseconds(-300);
            File.WriteAllText(md5Path, "dummy");
            new Verify(reporter).HashFolder(tempFolder, true);
            File.Exists(md5Path).Should().BeTrue();
            FileHashIn(md5Path).Should().Be(hash);
            File.GetLastWriteTimeUtc(md5Path).Should().Be(File.GetLastWriteTimeUtc(filePath));
            File.GetCreationTimeUtc(md5Path).Should().BeAfter(begin);
            new Verify(reporter).HashFolder(tempFolder, true);
            File.Exists(md5Path).Should().BeTrue();
            FileHashIn(md5Path).Should().Be(hash);
        }

        [Test]
        public void HashKeepsAnExistingHashFileAndHidesIt()
        {
            // Hash only adds the missing hash files: an existing one keeps its content, even a wrong one (finding that is
            // Verify's job), and its date; the one of SetUp isn't hidden, so Hash hides it
            File.WriteAllText(md5Path, "dummy");
            File.SetLastWriteTime(md5Path, new DateTime(2000, 12, 31));

            new Verify(reporter).HashFolder(tempFolder);

            File.ReadAllText(md5Path).Should().Be("dummy");
            File.GetLastWriteTime(md5Path).Should().Be(new DateTime(2000, 12, 31));
            File.GetAttributes(md5Path).HasFlag(FileAttributes.Hidden).Should().BeTrue();
            reporter.Of(MessageType.Success).Should().ContainSingle().Which.Should().StartWith("0 new hash files were created for 1 files in ");
        }

        [Test]
        public void HashWithTheImportsListHashesEachFileOnce()
        {
            // As an import's action, Hash gets the import's list, which already holds the photo; the folder's own listing is
            // merged into it, so the photo isn't listed twice. (test.jpg isn't a real image, so it's also reported as invalid.)
            File.Delete(md5Path);
            var allFiles = new List<ExifFile>() { new ExifFile(new FileInfo(filePath)) };

            new Verify(reporter).HashFolder(tempFolder, false, allFiles);

            FileHashIn(md5Path).Should().Be(hash);
            reporter.Of(MessageType.Error).Should().ContainSingle().Which.Should().StartWith("1 new hash files were created for 1 files in ").And.EndWith(", but there were 1 invalid images!");
            allFiles.Should().ContainSingle(f => f.FullName == filePath);
        }

        [Test]
        public void VerifyWarnsWhenAPhotosDateHasChanged()
        {
            // Same content, but the photo's date isn't the one its hash file keeps: a warning, with the dates as a detail;
            // the hash file stays as it was, so the next verify warns again
            File.SetLastWriteTime(filePath, new DateTime(2001, 1, 5, 12, 0, 0));

            new Verify(reporter).VerifyFolder(tempFolder);

            reporter.Of(MessageType.Warning).Should().ContainSingle().Which.Should().StartWith("Verification of 1 files in ").And.EndWith(" folder succeeded with 1 warnings...");
            reporter.Of(MessageType.Verbose).Should().ContainSingle(m => m.StartsWith(filePath + " - Date has changed from ")).Which.Should().EndWith($" to {File.GetLastWriteTimeUtc(filePath):yyyy-MM-dd}");
            reporter.Of(MessageType.Error).Should().BeEmpty();
            File.Exists(errPath).Should().BeFalse();
            File.GetLastWriteTime(md5Path).Should().Be(new DateTime(2000, 12, 31));
        }

        [Test]
        public void VerifyHashesThePhotosWithoutAHashFile()
        {
            // A photo without a hash file gets one, as Hash would make it: hidden, with the photo's date. An invalid image
            // gets one too, but also an error file, and counts as an error. (test.jpg isn't a real image.)
            File.Delete(md5Path);
            var photoPath = Path.Combine(tempFolderPath, "photo.jpg");
            files.Add(tempFolderPath, "photo.jpg");
            files.CreateFiles();
            var photoMd5Path = Verify.GetMd5FileName(new FileInfo(photoPath));

            new Verify(reporter).VerifyFolder(tempFolder);

            FileHashIn(photoMd5Path).Should().Be(Convert.ToBase64String(MD5.HashData(File.ReadAllBytes(photoPath))));
            File.GetLastWriteTimeUtc(photoMd5Path).Should().Be(File.GetLastWriteTimeUtc(photoPath));
            File.GetAttributes(photoMd5Path).HasFlag(FileAttributes.Hidden).Should().BeTrue();
            File.Exists(Verify.GetErrorFileName(new FileInfo(photoPath))).Should().BeFalse();

            FileHashIn(md5Path).Should().Be(hash);
            File.ReadAllText(errPath).Should().EndWith("\tInvalid image!");
            reporter.Of(MessageType.Error).Should().ContainSingle().Which.Should().StartWith("Verification of 2 files in ").And.EndWith(" folder resulted in 1 errors!");
        }

        [Test]
        public void VerifyCountsErrorsAndWarningsTogether()
        {
            // test.jpg has a wrong hash (an error), photo.jpg the right one but an older date (a warning)
            File.WriteAllText(md5Path, "dummy");
            var photo = files.Add(tempFolderPath, "photo.jpg");
            files.CreateFiles();
            HashFile.Compute(photo).Write(Verify.GetMd5FileName(photo), new DateTime(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc), false);

            new Verify(reporter).VerifyFolder(tempFolder);

            reporter.Of(MessageType.Error).Should().ContainSingle().Which.Should().StartWith("Verification of 2 files in ").And.EndWith(" folder resulted in 1 errors and 1 warnings!");
            File.ReadAllText(errPath).Should().Contain("\tInvalid hash! It has changed from dummy to " + hash);
            File.Exists(Verify.GetErrorFileName(photo)).Should().BeFalse();
        }

        [Test]
        public void VerifyRenewsTheOldHashFileOfAnIntactPhoto()
        {
            // SetUp writes a version 1 hash file, dated as the photo: as the photo is intact, Verify renews it to the current
            // version with both hashes, keeping its date and its hidden attribute, and the next Verify finds nothing to renew
            File.SetAttributes(md5Path, FileAttributes.Hidden);

            new Verify(reporter).VerifyFolder(tempFolder);

            var renewed = HashFile.Parse(File.ReadAllText(md5Path));
            renewed.Version.Should().Be(HashFile.CurrentVersion);
            renewed.FileHash.Should().Be(hash);
            renewed.ContentHash.Should().Be(hash, "test.jpg has no recipe in it");
            File.GetLastWriteTime(md5Path).Should().Be(new DateTime(2000, 12, 31));
            File.GetAttributes(md5Path).HasFlag(FileAttributes.Hidden).Should().BeTrue();
            reporter.Of(MessageType.Detail).Should().Contain("1 hash files were renewed to version 2.");
            reporter.Of(MessageType.Success).Should().ContainSingle();

            var again = new RecordingReporter();
            new Verify(again).VerifyFolder(tempFolder);
            again.Of(MessageType.Detail).Should().NotContain(m => m.Contains(" renewed "));
            again.Of(MessageType.Success).Should().ContainSingle();
        }

        [Test]
        public void AHashFileOfANewerVersionIsNeverOverwritten()
        {
            // Written by a newer FDR: Verify counts it as an error without calling the photo damaged, and leaves it; not even a
            // rehash overwrites it
            const string newer = "FDR hash 3\nfile md5 x\n";
            File.WriteAllText(md5Path, newer);

            new Verify(reporter).VerifyFolder(tempFolder);
            File.ReadAllText(md5Path).Should().Be(newer);
            reporter.Of(MessageType.Error).Should().ContainSingle().Which.Should().EndWith(" folder resulted in 1 errors!");
            File.Exists(errPath).Should().BeFalse();

            new Verify(reporter).HashFolder(tempFolder, true);
            File.ReadAllText(md5Path).Should().Be(newer);
            reporter.Of(MessageType.Error).Should().Contain("1 hash files were left as they are, as a newer FDR wrote them: update FDR to rehash them.");
        }

        [Test]
        public void AHashFileThatCantBeReadIsAnError()
        {
            File.WriteAllText(md5Path, "FDR hash 2\nfile sha1 x\n");

            new Verify(reporter).VerifyFolder(tempFolder);

            reporter.Of(MessageType.Error).Should().ContainSingle().Which.Should().EndWith(" folder resulted in 1 errors!");
            File.ReadAllText(errPath).Should().Contain("\tThe hash file can't be read: ");
        }

        [Test]
        public void DiffMatchesARenewedHashFileWithAnOldOne()
        {
            // The same photo in two folders, with a renewed hash file in one and a version 1 file in the other: Diff compares the
            // file hashes, not the text
            var referencePath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
            Directory.CreateDirectory(referencePath);
            try
            {
                File.Copy(filePath, Path.Combine(referencePath, "test.jpg"));
                File.Copy(md5Path, Path.Combine(referencePath, ".test.jpg.md5"));
                HashFile.Compute(new FileInfo(filePath)).Write(md5Path, new DateTime(2000, 12, 31).ToUniversalTime(), true);

                new Verify(reporter).DiffFolder(tempFolder, new DirectoryInfo(referencePath));

                reporter.Of(MessageType.Success).Should().Equal("All the checked files match...");
                Directory.Exists(Path.Combine(tempFolderPath, "diff")).Should().BeFalse();
            }
            finally
            {
                Directory.Delete(referencePath, true);
            }
        }

        // The hash of the whole file in a hash file of any version
        private static string FileHashIn(string hashFile)
        {
            return HashFile.Parse(File.ReadAllText(hashFile)).FileHash;
        }
    }
}