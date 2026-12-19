using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using NUnit.Framework;
using AwesomeAssertions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class VerifyTest : TempFolderTestBase
    {
        private string filePath = null!;
        private string md5Path = null!;
        private string errPath = null!;
        // Where a damaged test.mov goes, with its hash and error files
        private string markedPath = null!;
        private string markedMd5Path = null!;
        private string markedErrPath = null!;
        private const string fileContent = "1234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890";
        private const string hash = "Scs2COKzP61rZd+MuPSWaA==";

        [OneTimeSetUp]
        public override void OneTimeSetUp()
        {
            base.OneTimeSetUp();

            filePath = Path.Combine(tempFolderPath, "test.mov");
            md5Path = Path.Combine(tempFolderPath, ".test.mov.md5");
            errPath = Path.Combine(tempFolderPath, "test.mov.error");
            markedPath = Path.Combine(tempFolderPath, "test_invalid.mov");
            markedMd5Path = Path.Combine(tempFolderPath, ".test_invalid.mov.md5");
            markedErrPath = Path.Combine(tempFolderPath, "test_invalid.mov.error");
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
            File.Exists(markedErrPath).Should().BeTrue("a damaged file is marked, and its error file is under the marked name");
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
        public void AFileReadWholeHoldsItsBytesInMemoryAndAStreamedOneNothing()
        {
            var jpg = Path.Combine(tempFolderPath, "memory.jpg");
            File.WriteAllBytes(jpg, Jpeg(50));
            var mov = Path.Combine(tempFolderPath, "memory.mov");
            File.WriteAllText(mov, fileContent);

            Verify.MemoryToCheck(new FileInfo(jpg)).Should().Be(new FileInfo(jpg).Length).And.BePositive();
            Verify.MemoryToCheck(new FileInfo(mov)).Should().Be(0);
        }

        [Test]
        public void HashTakesEveryRawFormatConvertReads()
        {
            // One list of the RAW formats (RawContent.Extensions), so Hash and Verify take, check and hash every RAW that Convert
            // reads: before, their filter left out the NEF, though Convert and the structure check took it. Each one has its
            // structure (RawContent.FormatOf), or Hash would take it unchecked.
            foreach (var extension in RawContent.Extensions)
                files.Add(tempFolderPath, "photo" + extension.ToLowerInvariant());
            files.CreateFiles();

            new Verify(reporter).HashFolder(tempFolder);

            foreach (var extension in RawContent.Extensions)
            {
                RawContent.FormatOf("photo" + extension).Should().NotBeNull(extension);
                FileStructure.IsChecked("photo" + extension).Should().BeTrue(extension);
                File.Exists(Path.Combine(tempFolderPath, ".photo" + extension.ToLowerInvariant() + ".md5")).Should().BeTrue(extension);
            }
        }

        [TestCase("phone.heic")]
        [TestCase("phone.HEIC")]
        [TestCase("phone.heif")]
        public void HashTakesAPhonesHeic(string name)
        {
            // A phone's photos (an iPhone's are HEICs) were left out, so the phone's backup on the NAS had no hash files. Their
            // structure isn't checked, so they're hashed as they stream, as a video is.
            var path = Path.Combine(tempFolderPath, name);
            File.WriteAllText(path, "a phone's photo");

            new Verify(reporter).HashFolder(tempFolder);

            FileHashIn(Verify.GetMd5FileName(new FileInfo(path))).Should().Be(Md5(File.ReadAllBytes(path)));
            Verify.MemoryToCheck(new FileInfo(path)).Should().Be(0);
            reporter.Of(MessageType.Error).Should().BeEmpty();
        }

        [TestCase("phone.heic", "phone_invalid.heic")]
        [TestCase("phone.HEIF", "phone_invalid.HEIF")]
        public void VerifyMarksADamagedHeic(string name, string markedName)
        {
            var path = HashedPhoto(name, Encoding.ASCII.GetBytes("a phone's photo"));
            File.WriteAllBytes(path, Encoding.ASCII.GetBytes("a damaged photo"));
            File.SetLastWriteTimeUtc(path, HashedDate);

            new Verify(reporter).VerifyFolder(tempFolder);

            File.Exists(Path.Combine(tempFolderPath, markedName)).Should().BeTrue();
            File.ReadAllText(Path.Combine(tempFolderPath, markedName + ".error")).Should().Contain("\tInvalid hash! ");
        }

        [Test]
        public void HashGivesAnInvalidFileNoHashButAMarkedName()
        {
            // A JPG whose structure isn't whole gets no hash file: its name is marked, keeping the extension, and an error file
            // tells why. The whole JPG next to it gets its hash. (test.mov has its hash file already.)
            File.WriteAllText(Path.Combine(tempFolderPath, "broken.jpg"), "not a JPEG");
            files.Add(tempFolderPath, "photo.jpg");
            files.CreateFiles();

            new Verify(reporter).HashFolder(tempFolder);

            File.Exists(Path.Combine(tempFolderPath, "broken.jpg")).Should().BeFalse();
            File.Exists(Path.Combine(tempFolderPath, "broken_invalid.jpg")).Should().BeTrue();
            File.Exists(Path.Combine(tempFolderPath, ".broken_invalid.jpg.md5")).Should().BeFalse();
            File.ReadAllText(Path.Combine(tempFolderPath, "broken_invalid.jpg.error")).Should().EndWith("\tInvalid file! It doesn't start like a JPEG image.");
            File.Exists(Path.Combine(tempFolderPath, ".photo.jpg.md5")).Should().BeTrue();
            reporter.Of(MessageType.Error).Should().ContainSingle().Which.Should().StartWith("1 new hash files were created for 3 files in ")
                .And.EndWith(" folder, but 1 files are invalid: they got no hash, and their names are marked _invalid.");

            // The next Hash checks it again, as it still has no hash, but doesn't mark it twice
            var again = new RecordingReporter();
            new Verify(again).HashFolder(tempFolder);
            File.Exists(Path.Combine(tempFolderPath, "broken_invalid.jpg")).Should().BeTrue();
            again.Of(MessageType.Error).Should().ContainSingle().Which.Should().StartWith("0 new hash files were created for 3 files in ");
        }

        [Test]
        public void AMacsDotFilesArentPhotos()
        {
            // A Mac leaves a ._ file next to each file it copies to a drive of another system, its notes on it: Hash took the ones
            // named like photos for photos, marked them _invalid with an error file each (6,799 on the backup drive), and hashed
            // the ones of videos, which aren't checked. A name starting with a dot is hidden, as on Linux and a Mac, and never a
            // photo; a Canon's Adobe RGB photo (_MG_) is a photo as any other. (test.mov has its hash file already.)
            File.WriteAllBytes(Path.Combine(tempFolderPath, "IMG_0001.jpg"), Jpeg(50));
            File.WriteAllBytes(Path.Combine(tempFolderPath, "_MG_0002.jpg"), Jpeg(60));
            foreach (var name in new[] { "._IMG_0001.jpg", ".__MG_0002.jpg", "._test.mov" })
                File.WriteAllBytes(Path.Combine(tempFolderPath, name), AppleDouble());

            new Raw(reporter, new AppConfig()).PrintFolderInfo(tempFolder, default);
            reporter.Of(MessageType.Info).Should().Contain("    Photos and videos: 3 (2 .jpg, 1 .mov)").And.Contain("    Without a hash file: 2 (Hash or Verify would check and hash them)");

            new Verify(reporter).HashFolder(tempFolder);
            reporter.Of(MessageType.Success).Should().ContainSingle().Which.Should().StartWith("2 new hash files were created for 3 files in ");

            new Verify(reporter).VerifyFolder(tempFolder);
            reporter.Of(MessageType.Success).Should().Contain(m => m.StartsWith("Verification of 3 files in ") && m.EndsWith(" folder succeeded..."));
            reporter.Of(MessageType.Error).Should().BeEmpty();
            Directory.GetFiles(tempFolderPath).Select(path => Path.GetFileName(path)).Should().BeEquivalentTo(
                "test.mov", ".test.mov.md5", "IMG_0001.jpg", ".IMG_0001.jpg.md5", "_MG_0002.jpg", "._MG_0002.jpg.md5",
                "._IMG_0001.jpg", ".__MG_0002.jpg", "._test.mov");

            Verify.HashTakesFileNamed("._IMG_0001.jpg").Should().BeFalse("the import hashes only what Hash takes");
            Verify.HashTakesFileNamed("_MG_0002.jpg").Should().BeTrue();
        }

        [Test]
        public void DiffLeavesAMacsDotFileOut()
        {
            // As Hash and Verify, even with the hash file an older Hash gave it (22 of the backup drive's ._ files of videos)
            var referencePath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
            Directory.CreateDirectory(referencePath);
            try
            {
                File.Copy(filePath, Path.Combine(referencePath, Path.GetFileName(filePath)));
                File.Copy(md5Path, Path.Combine(referencePath, Path.GetFileName(md5Path)));
                var dotFile = HashedPhoto("._test.mov", AppleDouble());

                new Verify(reporter).DiffFolder(tempFolder, new DirectoryInfo(referencePath));

                reporter.Of(MessageType.Info).Should().Contain(m => m.StartsWith("1 of 1 files in "));
                reporter.Of(MessageType.Success).Should().Equal("All the checked files match...");
                Directory.Exists(Path.Combine(tempFolderPath, "plus")).Should().BeFalse();
                File.Exists(dotFile).Should().BeTrue();
            }
            finally
            {
                Directory.Delete(referencePath, true);
            }
        }

        // What a Mac writes into a ._ file: the AppleDouble header ("Mac OS X") and its notes, 4 KB in all
        private static byte[] AppleDouble()
        {
            var bytes = new byte[4096];
            new byte[] { 0x00, 0x05, 0x16, 0x07, 0x00, 0x02, 0x00, 0x00 }.CopyTo(bytes, 0);
            Encoding.ASCII.GetBytes("Mac OS X        ").CopyTo(bytes, 8);
            return bytes;
        }

        [TestCase("jpeg", "2 .jpeg, 1 .mov")]
        [TestCase("tiff", "1 .mov, 2 .tiff")]
        public void TheLongExtensionsAreTakenAsTheShortOnes(string extension, string types)
        {
            // .jpeg and .tiff are a JPG's and a TIF's extensions as much as .jpg and .tif, in any letter case: FolderInfo counts
            // them among the photos, Hash checks and hashes them, and Verify finds them damaged. (test.mov has its hash file
            // already.)
            var photoPath = Path.Combine(tempFolderPath, "photo." + extension);
            File.WriteAllBytes(photoPath, ImageOf(extension, 100));
            File.WriteAllText(Path.Combine(tempFolderPath, "broken." + extension.ToUpperInvariant()), "not an image");

            new Raw(reporter, new AppConfig()).PrintFolderInfo(tempFolder, default);
            reporter.Of(MessageType.Info).Should().Contain($"    Photos and videos: 3 ({types})").And.Contain("    Without a hash file: 2 (Hash or Verify would check and hash them)");

            new Verify(reporter).HashFolder(tempFolder);
            File.Exists(Verify.GetMd5FileName(new FileInfo(photoPath))).Should().BeTrue();
            File.Exists(Path.Combine(tempFolderPath, "broken_invalid." + extension.ToUpperInvariant())).Should().BeTrue();

            // Changed with its date kept
            var date = File.GetLastWriteTimeUtc(photoPath);
            File.WriteAllBytes(photoPath, ImageOf(extension, 101));
            File.SetLastWriteTimeUtc(photoPath, date);
            new Verify(reporter).VerifyFolder(tempFolder);
            File.ReadAllText(Path.Combine(tempFolderPath, $"photo_invalid.{extension}.error")).Should().Contain("\tInvalid hash! ");

            static byte[] ImageOf(string extension, int size)
            {
                if (extension == "jpeg") return Jpeg(size);
                using var image = new Image<Rgb24>(size, size);
                using var stream = new MemoryStream();
                image.SaveAsTiff(stream);
                return stream.ToArray();
            }
        }

        [Test]
        public void VerifyChecksAFileWithoutAHashFileToo()
        {
            // As Hash does: a CR3 cut off at its end gets no hash but a marked name, and counts as an error
            var cr3 = files.Add(tempFolderPath, "cut.cr3");
            files.CreateFiles();
            File.WriteAllBytes(cr3.FullName, File.ReadAllBytes(cr3.FullName)[..^5]);

            new Verify(reporter).VerifyFolder(tempFolder);

            File.Exists(Path.Combine(tempFolderPath, "cut_invalid.cr3")).Should().BeTrue();
            File.Exists(Path.Combine(tempFolderPath, ".cut_invalid.cr3.md5")).Should().BeFalse();
            reporter.Of(MessageType.Error).Should().ContainSingle().Which.Should().StartWith("Verification of 2 files in ").And.EndWith(" folder resulted in 1 errors!");
        }

        [Test]
        public void FilesAreTakenInNameOrder()
        {
            // Each JPG next to its RAW, and in the order of the names (which start with the shooting time after a rename), so
            // the small and the large files come mixed; equal names in path order
            var paths = new[] { "RAW/b.cr3", "b.jpg", "a.jpg", "RAW/a.cr3", "c.mov", "other/a.jpg" }.Select(p => Path.Combine(tempFolderPath, p)).ToList();
            paths.ForEach(p => { Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, "x"); });

            var ordered = Verify.InNameOrder(paths.Select(p => new ExifFile(new FileInfo(p))).ToList());

            ordered.Select(f => Path.GetRelativePath(tempFolderPath, f.FullName).Replace('\\', '/')).Should().Equal("RAW/a.cr3", "a.jpg", "other/a.jpg", "RAW/b.cr3", "b.jpg", "c.mov");
        }

        [Test]
        public void HashFolderStopsWhenCancelled()
        {
            // Cancelled when the files are listed, before the hashing starts: no file is hashed and no hash file is written
            File.Delete(md5Path);
            using var tokenSource = new CancellationTokenSource();
            reporter.CancelAt(tokenSource, "Loaded ", 1, MessageType.Detail);

            System.Action hash = () => new Verify(reporter).HashFolder(tempFolder, null, tokenSource.Token);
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
            // merged into it, so the photo isn't listed twice
            File.Delete(md5Path);
            var allFiles = new List<ExifFile>() { new ExifFile(new FileInfo(filePath)) };

            new Verify(reporter).HashFolder(tempFolder, allFiles);

            FileHashIn(md5Path).Should().Be(hash);
            reporter.Of(MessageType.Success).Should().ContainSingle().Which.Should().StartWith("1 new hash files were created for 1 files in ");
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
            // A photo without a hash file gets one, as Hash would make it: hidden, with the photo's date. (A video gets its hash
            // without a check, as test.mov shows.)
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
            File.Exists(errPath).Should().BeFalse();
            reporter.Of(MessageType.Success).Should().ContainSingle().Which.Should().StartWith("Verification of 2 files in ");
        }

        [Test]
        public void VerifyCountsErrorsAndWarningsTogether()
        {
            // test.mov has a wrong hash (an error), photo.jpg the right one but an older date (a warning)
            File.WriteAllText(md5Path, "dummy");
            var photo = files.Add(tempFolderPath, "photo.jpg");
            files.CreateFiles();
            HashFile.Compute(photo).Write(Verify.GetMd5FileName(photo), new DateTime(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc), false);

            new Verify(reporter).VerifyFolder(tempFolder);

            reporter.Of(MessageType.Error).Should().ContainSingle().Which.Should().StartWith("Verification of 2 files in ").And.EndWith(" folder resulted in 1 errors and 1 warnings!");
            File.ReadAllText(markedErrPath).Should().Contain("\tInvalid hash! It has changed from dummy to " + hash);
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
            renewed.ContentHash.Should().Be(hash, "test.mov has no recipe in it");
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
            // Written by a newer FDR: Verify counts it as an error without calling the photo damaged, and leaves it; Hash leaves
            // it too, as it only takes the photos without a hash file
            const string newer = "FDR hash 3\nfile md5 x\n";
            File.WriteAllText(md5Path, newer);

            new Verify(reporter).VerifyFolder(tempFolder);
            File.ReadAllText(md5Path).Should().Be(newer);
            reporter.Of(MessageType.Error).Should().ContainSingle().Which.Should().EndWith(" folder resulted in 1 errors!");
            File.Exists(errPath).Should().BeFalse();

            var hashing = new RecordingReporter();
            new Verify(hashing).HashFolder(tempFolder);
            File.ReadAllText(md5Path).Should().Be(newer);
            hashing.Of(MessageType.Error).Should().BeEmpty();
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
        public void AFileThatCantBeReadIsAnErrorAndVerifyGoesOn()
        {
            // One file's error doesn't end Verify: it's reported with the file's name and the reason, the other files are checked,
            // and the summary counts it. As far as anyone knows it isn't damaged, so it isn't marked, nor gets an error file: the
            // next run checks it again. Here the file is deleted after the listing, as a file that can't be read.
            var other = Path.Combine(tempFolderPath, "other.mov");
            File.WriteAllText(other, fileContent);
            File.WriteAllText(Path.Combine(tempFolderPath, ".other.mov.md5"), hash);
            reporter.WhenReported(MessageType.Detail, "Selected ", () => File.Delete(other));

            new Verify(reporter).VerifyFolder(tempFolder);

            var errors = reporter.Of(MessageType.Error);
            errors.Should().HaveCount(2);
            errors[0].Should().StartWith(other + " - Checking it failed: ");
            errors[1].Should().StartWith("Verification of 2 files in ").And.EndWith(" folder resulted in 1 errors (checking failed for 1 files)!");
            reporter.Of(MessageType.Detail).Should().Contain("1 hash files were renewed to version 2.", "test.mov was checked");
            Directory.GetFiles(tempFolderPath, "*.error").Should().BeEmpty();
            Directory.GetFiles(tempFolderPath, "*" + Verify.InvalidMarker + "*").Should().BeEmpty();
        }

        [Test]
        public void VerifyStopsWhenTheFolderCantBeReachedAnymore()
        {
            // A drive unplugged in the middle of a run: one error saying how far it got, not one for each file left
            var folder = Directory.CreateDirectory(Path.Combine(tempFolderPath, "drive"));
            File.Copy(filePath, Path.Combine(folder.FullName, "test.mov"));
            File.Copy(md5Path, Path.Combine(folder.FullName, ".test.mov.md5"));
            reporter.WhenReported(MessageType.Detail, "Selected ", () => folder.Delete(true));

            System.Action verify = () => new Verify(reporter).VerifyFolder(folder);

            verify.Should().Throw<DirectoryNotFoundException>().Which.Message.Should().Be($"The folder {folder.FullName} can't be reached anymore: stopped after 0 of 1 files!");
            reporter.Of(MessageType.Error).Should().BeEmpty();
        }

        [Test]
        public void AnIntactPhotoWhoseHashFileCantBeRenewedIsAWarning()
        {
            // On a backup without the right to write, Verify still checks: the photo is intact, so only a warning says that its old
            // hash file couldn't be renewed, and the next run tries again
            File.SetAttributes(md5Path, FileAttributes.ReadOnly);
            try
            {
                new Verify(reporter).VerifyFolder(tempFolder);
            }
            finally
            {
                File.SetAttributes(md5Path, FileAttributes.Normal);
            }

            var warnings = reporter.Of(MessageType.Warning);
            warnings.Should().HaveCount(2);
            warnings[0].Should().StartWith(filePath + " is intact, but its hash file couldn't be renewed: ");
            warnings[1].Should().StartWith("Verification of 1 files in ").And.EndWith(" folder succeeded with 1 warnings...");
            reporter.Of(MessageType.Error).Should().BeEmpty();
            reporter.Of(MessageType.Detail).Should().NotContain(m => m.Contains(" renewed "));
            HashFile.Parse(File.ReadAllText(md5Path)).IsCurrent.Should().BeFalse();
        }

        [Test]
        public void ADamagedPhotoThatCantBeNotedOnTheDiskIsStillReportedAsDamaged()
        {
            // The damage is the news: when the photo can't be marked or get its error file (here a folder is in the way of the error
            // file), the damage is reported as an error with the reason, as nothing on the disk tells of it, and it's counted once
            File.WriteAllText(md5Path, "AAAAAAAAAAAAAAAAAAAAAA==");
            Directory.CreateDirectory(markedErrPath);

            new Verify(reporter).VerifyFolder(tempFolder);

            var errors = reporter.Of(MessageType.Error);
            errors.Should().HaveCount(2);
            errors[0].Should().StartWith(filePath + " - Invalid hash! It has changed from AAAAAAAAAAAAAAAAAAAAAA== to " + hash + " (its marked name or error file couldn't be written: ").And.EndWith(")");
            errors[1].Should().StartWith("Verification of 1 files in ").And.EndWith(" folder resulted in 1 errors!");
        }

        [Test]
        public void AFileThatCantBeReadIsAnErrorAndHashGoesOn()
        {
            // As in Verify: the file that can't be read is reported and counted, apart from an invalid one, and the others get
            // their hash files
            File.Delete(md5Path);
            var other = Path.Combine(tempFolderPath, "other.mov");
            File.WriteAllText(other, fileContent);
            File.WriteAllText(Path.Combine(tempFolderPath, "broken.jpg"), "not a JPEG");
            reporter.WhenReported(MessageType.Detail, "Selected ", () => File.Delete(other));

            new Verify(reporter).HashFolder(tempFolder);

            var errors = reporter.Of(MessageType.Error);
            errors.Should().HaveCount(2);
            errors[0].Should().StartWith(other + " - Hashing it failed: ");
            errors[1].Should().StartWith("1 new hash files were created for 3 files in ")
                .And.EndWith($" folder, but 1 files are invalid: they got no hash, and their names are marked {Verify.InvalidMarker}, and hashing failed for 1 files.");
            File.Exists(md5Path).Should().BeTrue();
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
                File.Copy(filePath, Path.Combine(referencePath, Path.GetFileName(filePath)));
                File.Copy(md5Path, Path.Combine(referencePath, Path.GetFileName(md5Path)));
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

        private static readonly DateTime HashedDate = new(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        private static readonly DateTime EditedDate = new(2024, 6, 7, 8, 9, 10, DateTimeKind.Utc);

        // A photo of these bytes, hashed as FDR hashes: a hidden hash file with the photo's date, of version 2 or 1
        private string HashedPhoto(string name, byte[] bytes, bool version1 = false)
        {
            var path = Path.Combine(tempFolderPath, name);
            File.WriteAllBytes(path, bytes);
            File.SetLastWriteTimeUtc(path, HashedDate);
            var hashFile = Verify.GetMd5FileName(new FileInfo(path));
            if (version1)
            {
                File.WriteAllText(hashFile, Md5(bytes));
                File.SetLastWriteTimeUtc(hashFile, HashedDate);
                File.SetAttributes(hashFile, FileAttributes.Hidden);
            }
            else
                HashFile.Compute(bytes).Write(hashFile, HashedDate, false);
            return path;
        }

        // Saves a photo as an editor does: new bytes and a newer date
        private static void SaveEdited(string path, byte[] bytes)
        {
            File.WriteAllBytes(path, bytes);
            File.SetLastWriteTimeUtc(path, EditedDate);
        }

        private static string Md5(byte[] bytes)
        {
            return Convert.ToBase64String(MD5.HashData(bytes));
        }

        private static byte[] Jpeg(int size)
        {
            using var image = new Image<Rgb24>(size, size);
            using var stream = new MemoryStream();
            image.SaveAsJpeg(stream);
            return stream.ToArray();
        }

        private static readonly byte[] CameraCr3 = TestFile.WholeFileWithText(".cr3", "the camera's sensor data");

        private static byte[] WithRecipe(byte[] camera, int recipeLength)
        {
            return camera.Concat(HashFileTest.RecipeBox(HashFileTest.RecipeTrailer(recipeLength))).ToArray();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ADppEditOfARawIsAccepted(bool version1)
        {
            // DPP appended its recipe and updated the date: the content is still the camera's, so the change is accepted and named
            // as a warning, and the hash file gets the new file hash and the photo's new date (from a version 1 file too)
            var path = HashedPhoto("photo.cr3", CameraCr3, version1);
            SaveEdited(path, WithRecipe(CameraCr3, 500));

            new Verify(reporter).VerifyFolder(tempFolder);

            reporter.Of(MessageType.Warning).Should().Contain($"{path} has changed since it was hashed, and the change is accepted, as only DPP's recipe has changed.");
            reporter.Of(MessageType.Error).Should().BeEmpty();
            var hashFile = Verify.GetMd5FileName(new FileInfo(path));
            var renewed = HashFile.Parse(File.ReadAllText(hashFile));
            renewed.FileHash.Should().Be(Md5(File.ReadAllBytes(path)));
            renewed.ContentHash.Should().Be(Md5(CameraCr3));
            File.GetLastWriteTimeUtc(hashFile).Should().Be(EditedDate);
            File.Exists(Verify.GetErrorFileName(new FileInfo(path))).Should().BeFalse();

            // DPP rewrites its recipe on the next edit: still accepted, against the same content hash
            SaveEdited(path, WithRecipe(CameraCr3, 700));
            File.SetLastWriteTimeUtc(path, EditedDate.AddDays(1));
            var again = new RecordingReporter();
            new Verify(again).VerifyFolder(tempFolder);
            again.Of(MessageType.Error).Should().BeEmpty();
            again.Of(MessageType.Warning).Should().Contain(m => m.StartsWith($"{path} has changed since it was hashed, and the change is accepted"));
        }

        [Test]
        public void ARawWhoseContentChangedIsRefusedAndMarked()
        {
            // Newer than its hash file, but more changed than DPP's recipe: nothing changes a RAW's content on purpose, so it's
            // damage, e.g. its sensor data encrypted. It's marked, and its old hash file goes with it, unchanged.
            var path = HashedPhoto("photo.cr3", CameraCr3);
            var hashedText = File.ReadAllText(Verify.GetMd5FileName(new FileInfo(path)));
            SaveEdited(path, WithRecipe(TestFile.WholeFileWithText(".cr3", "the camera's sensor dat@"), 500));

            new Verify(reporter).VerifyFolder(tempFolder);

            reporter.Of(MessageType.Error).Should().ContainSingle().Which.Should().EndWith(" folder resulted in 1 errors!");
            File.ReadAllText(Path.Combine(tempFolderPath, "photo_invalid.cr3.error")).Should().EndWith("\tChanged since it was hashed, but its content has changed too, not only DPP's recipe. " + Verify.IntendedChangeHint);
            File.ReadAllText(Path.Combine(tempFolderPath, ".photo_invalid.cr3.md5")).Should().Be(hashedText);
            File.Exists(path).Should().BeFalse();
        }

        [Test]
        public void ARawWhoseContentChangedAgainstAnOldHashFileIsRefusedButNotMarked()
        {
            // A version 1 hash file of a RAW that had DPP's recipe already when it was hashed: its hash covers the recipe too, so
            // after the next edit FDR can't tell whether the content changed. Refused, but not taken for damage.
            var path = HashedPhoto("photo.cr3", WithRecipe(CameraCr3, 500), true);
            SaveEdited(path, WithRecipe(CameraCr3, 700));

            new Verify(reporter).VerifyFolder(tempFolder);

            File.ReadAllText(Verify.GetErrorFileName(new FileInfo(path))).Should().Contain("\tChanged since it was hashed, but its content has changed too, not only DPP's recipe, unless it had a recipe already when it was hashed");
            reporter.Of(MessageType.Detail).Should().NotContain(m => m.Contains(" marked _invalid"));
        }

        [Test]
        public void AnEditedJpgIsAcceptedWhenWhole()
        {
            var path = HashedPhoto("photo.jpg", Jpeg(100));
            SaveEdited(path, Jpeg(80));

            new Verify(reporter).VerifyFolder(tempFolder);

            reporter.Of(MessageType.Warning).Should().Contain($"{path} has changed since it was hashed, and the change is accepted, as its structure is whole.");
            reporter.Of(MessageType.Error).Should().BeEmpty();
            FileHashIn(Verify.GetMd5FileName(new FileInfo(path))).Should().Be(Md5(File.ReadAllBytes(path)));
        }

        [Test]
        public void AJpgTurnedIntoRubbishIsRefusedAndMarked()
        {
            // As ransomware leaves it, with a new date: it isn't whole, so the change isn't accepted, and the photo is marked
            var path = HashedPhoto("photo.jpg", Jpeg(100));
            var hashedText = File.ReadAllText(Verify.GetMd5FileName(new FileInfo(path)));
            var rubbish = new byte[5000];
            new Random(1).NextBytes(rubbish);
            SaveEdited(path, rubbish);

            new Verify(reporter).VerifyFolder(tempFolder);

            File.ReadAllText(Path.Combine(tempFolderPath, "photo_invalid.jpg.error")).Should().EndWith("\tChanged since it was hashed, but it isn't whole: It doesn't start like a JPEG image. " + Verify.IntendedChangeHint);
            File.ReadAllText(Path.Combine(tempFolderPath, ".photo_invalid.jpg.md5")).Should().Be(hashedText);
        }

        [Test]
        public void AChangeOfAFormatFdrCantCheckIsRefused()
        {
            var path = HashedPhoto("clip.mp4", Encoding.ASCII.GetBytes("a video"));
            SaveEdited(path, Encoding.ASCII.GetBytes("another video"));

            new Verify(reporter).VerifyFolder(tempFolder);

            File.ReadAllText(Verify.GetErrorFileName(new FileInfo(path))).Should().EndWith("\tChanged since it was hashed, but a change of this format can't be checked: check it by hand. " + Verify.IntendedChangeHint);
            File.Exists(path).Should().BeTrue("FDR can't tell whether it's damaged, so it isn't marked");
        }

        // As on a computer with little memory, or under a limit given to .NET
        private static void WithMemoryForFiles(long memory, System.Action action)
        {
            var before = Common.MemoryForFilesAtATime;
            Common.MemoryForFilesAtATime = memory;
            try
            {
                action();
            }
            finally
            {
                Common.MemoryForFilesAtATime = before;
            }
        }

        [Test]
        public void AFileLargerThanTheMemoryForFilesIsHashedAsItStreams()
        {
            // On the NAS, under a limit of 896 MB, Verify read a TIF of 546 MB whole beside the listing of half a million files,
            // and ran out of memory. One that doesn't fit in the memory for the files held at once is hashed as it streams, as
            // one over 1 GB is.
            var path = Path.Combine(tempFolderPath, "photo.jpg");
            File.WriteAllBytes(path, Jpeg(50));
            var length = new FileInfo(path).Length;

            WithMemoryForFiles(length, () => Verify.MemoryToCheck(new FileInfo(path)).Should().Be(length));
            WithMemoryForFiles(length - 1, () => Verify.MemoryToCheck(new FileInfo(path)).Should().Be(0));
        }

        [Test]
        public void AChangeOfAPhotoLargerThanTheMemoryForFilesIsRefused()
        {
            var path = HashedPhoto("photo.jpg", Jpeg(100));
            SaveEdited(path, Jpeg(80));

            WithMemoryForFiles(new FileInfo(path).Length - 1, () => new Verify(reporter).VerifyFolder(tempFolder));

            reporter.Of(MessageType.Warning).Should().NotContain(m => m.Contains("the change is accepted"), "it isn't read whole, so it can't be checked");
            File.ReadAllText(Verify.GetErrorFileName(new FileInfo(path))).Should().EndWith("\tChanged since it was hashed, but it's too large to check. " + Verify.IntendedChangeHint);
            File.Exists(path).Should().BeTrue("FDR can't tell whether it's damaged, so it isn't marked");
        }

        [Test]
        public void ANewPhotoLargerThanTheMemoryForFilesIsHashedUnchecked()
        {
            var path = Path.Combine(tempFolderPath, "photo.jpg");
            var rubbish = new byte[5000];
            new Random(1).NextBytes(rubbish);
            File.WriteAllBytes(path, rubbish);

            WithMemoryForFiles(rubbish.Length - 1, () => new Verify(reporter).HashFolder(tempFolder));

            var hashFile = Verify.GetMd5FileName(new FileInfo(path));
            File.Exists(hashFile).Should().BeTrue("it isn't checked, so it isn't found invalid");
            FileHashIn(hashFile).Should().Be(Md5(rubbish));
        }

        // An empty hash file, as a write cut off between the file's making and its text leaves it: 12 on the backup drive, which
        // Verify reported in each run as hash files it couldn't read, leaving their photos unchecked. It tells nothing, so it
        // counts as none.
        private string PhotoWithEmptyHashFile(string name, byte[] bytes)
        {
            var path = Path.Combine(tempFolderPath, name);
            File.WriteAllBytes(path, bytes);
            File.SetLastWriteTimeUtc(path, HashedDate);
            File.WriteAllBytes(Verify.GetMd5FileName(new FileInfo(path)), []);
            return path;
        }

        [Test]
        public void VerifyHashesAPhotoWithAnEmptyHashFileAsANewOne()
        {
            var path = PhotoWithEmptyHashFile("photo.jpg", Jpeg(100));
            var errorFile = Verify.GetErrorFileName(new FileInfo(path));
            File.WriteAllText(errorFile, "12/12/2026 10:00:00\tThe hash file can't be read: It isn't a hash file of any known version.");

            new Verify(reporter).VerifyFolder(tempFolder);

            reporter.Of(MessageType.Error).Should().BeEmpty();
            reporter.Of(MessageType.Warning).Should().BeEmpty();
            var hashFile = Verify.GetMd5FileName(new FileInfo(path));
            FileHashIn(hashFile).Should().Be(Md5(File.ReadAllBytes(path)));
            File.GetAttributes(hashFile).HasFlag(FileAttributes.Hidden).Should().BeTrue();
            File.GetLastWriteTimeUtc(hashFile).Should().Be(HashedDate);
            File.Exists(errorFile).Should().BeFalse("the photo is fine, so the error of its empty hash file goes");
            reporter.Of(MessageType.Verbose).Should().Contain($"{hashFile} - Empty, so the photo is hashed as a new one");
        }

        [Test]
        public void HashHashesAPhotoWithAnEmptyHashFileAsANewOne()
        {
            var path = PhotoWithEmptyHashFile("photo.cr3", CameraCr3);

            new Verify(reporter).HashFolder(tempFolder);

            reporter.Of(MessageType.Success).Should().ContainSingle().Which.Should().StartWith("1 new hash files were created for 2 files in ");
            var hashFile = Verify.GetMd5FileName(new FileInfo(path));
            var hashed = HashFile.Parse(File.ReadAllText(hashFile));
            hashed.FileHash.Should().Be(Md5(CameraCr3));
            hashed.ContentHash.Should().Be(Md5(CameraCr3));
            File.GetAttributes(hashFile).HasFlag(FileAttributes.Hidden).Should().BeTrue();
        }

        [Test]
        public void APhotoNotWholeWithAnEmptyHashFileIsMarkedAsANewOne()
        {
            // As a new photo that isn't whole: marked, with an error file, and without a hash file
            var path = PhotoWithEmptyHashFile("photo.jpg", Encoding.ASCII.GetBytes("not a JPEG"));

            new Verify(reporter).VerifyFolder(tempFolder);

            File.Exists(path).Should().BeFalse();
            File.ReadAllText(Path.Combine(tempFolderPath, "photo_invalid.jpg.error")).Should().EndWith("\tInvalid file! It doesn't start like a JPEG image.");
            File.Exists(Path.Combine(tempFolderPath, ".photo_invalid.jpg.md5")).Should().BeFalse();
            File.Exists(Verify.GetMd5FileName(new FileInfo(path))).Should().BeFalse();
        }

        [Test]
        public void FolderInfoCountsAPhotoWithAnEmptyHashFileAsWithoutOne()
        {
            PhotoWithEmptyHashFile("photo.jpg", Jpeg(100));

            new Raw(reporter, new AppConfig()).PrintFolderInfo(tempFolder, default);

            reporter.Of(MessageType.Info).Should().Contain("    Without a hash file: 1 (Hash or Verify would check and hash them)");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DiffTakesAnEmptyHashFileForNone(bool inReference)
        {
            // In the folder, the photo isn't compared, as one without a hash file; in the reference, it counts as not there, as one
            // whose hash file is missing. Before, both were a changed content, with copies into the diff folder.
            var referencePath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
            Directory.CreateDirectory(referencePath);
            try
            {
                File.Copy(filePath, Path.Combine(referencePath, Path.GetFileName(filePath)));
                File.Copy(md5Path, Path.Combine(referencePath, Path.GetFileName(md5Path)));
                var path = inReference ? HashedPhoto("photo.jpg", Jpeg(100)) : PhotoWithEmptyHashFile("photo.jpg", Jpeg(100));
                var hashFile = Verify.GetMd5FileName(new FileInfo(path));
                File.Copy(path, Path.Combine(referencePath, "photo.jpg"));
                if (inReference)
                    File.WriteAllBytes(Path.Combine(referencePath, Path.GetFileName(hashFile)), []);
                else
                    HashFile.Compute(File.ReadAllBytes(path)).Write(Path.Combine(referencePath, Path.GetFileName(hashFile)), HashedDate, false);

                new Verify(reporter).DiffFolder(tempFolder, new DirectoryInfo(referencePath));

                reporter.Of(MessageType.Error).Should().BeEmpty();
                Directory.Exists(Path.Combine(tempFolderPath, "diff")).Should().BeFalse();
                if (inReference)
                {
                    reporter.Of(MessageType.Info).Should().Contain(m => m.StartsWith("2 of 2 files in "));
                    reporter.Of(MessageType.Warning).Should().Contain("1 files don't exist in " + referencePath + " folder.");
                }
                else
                {
                    reporter.Of(MessageType.Info).Should().Contain(m => m.StartsWith("1 of 2 files in "));
                    reporter.Of(MessageType.Success).Should().Equal("All the checked files match...");
                }
            }
            finally
            {
                Directory.Delete(referencePath, true);
            }
        }

        private string MarkedPath(string path)
        {
            return Path.Combine(tempFolderPath, Path.GetFileNameWithoutExtension(path) + Verify.InvalidMarker + Path.GetExtension(path));
        }

        [TestCase("empty.jpg")]
        [TestCase("empty.mp4")]
        public void HashMarksAnEmptyFileOfAnyFormat(string name)
        {
            // An empty video got the empty file's hash, as videos aren't checked
            var path = Path.Combine(tempFolderPath, name);
            File.WriteAllBytes(path, []);

            new Verify(reporter).HashFolder(tempFolder);

            File.Exists(path).Should().BeFalse();
            File.ReadAllText(MarkedPath(path) + ".error").Should().EndWith("\tInvalid file! It's empty.");
            File.Exists(Verify.GetMd5FileName(new FileInfo(MarkedPath(path)))).Should().BeFalse();
            File.Exists(Verify.GetMd5FileName(new FileInfo(path))).Should().BeFalse();
        }

        [TestCase("empty.jpg")]
        [TestCase("empty.mp4")]
        public void VerifyMarksAnEmptyPhotoWhoseHashMatches(string name)
        {
            // Hashed when it was empty already, it matches its hash. The next Verify doesn't give it its name back as a photo
            // whose hash matches, nor marks it twice.
            var path = HashedPhoto(name, []);

            new Verify(reporter).VerifyFolder(tempFolder);

            File.Exists(path).Should().BeFalse();
            File.ReadAllText(MarkedPath(path) + ".error").Should().EndWith("\tInvalid file! It's empty.");
            File.Exists(Verify.GetMd5FileName(new FileInfo(MarkedPath(path)))).Should().BeTrue("its hash file goes with it");
            reporter.Of(MessageType.Error).Should().ContainSingle().Which.Should().EndWith(" folder resulted in 1 errors!");
            reporter.Of(MessageType.Verbose).Should().Contain($"{path} - Invalid file! It's empty.");

            var again = new RecordingReporter();
            new Verify(again).VerifyFolder(tempFolder);
            File.Exists(MarkedPath(path)).Should().BeTrue();
            File.Exists(path).Should().BeFalse();
            again.Of(MessageType.Error).Should().ContainSingle().Which.Should().EndWith(" folder resulted in 1 errors!");
        }

        [Test]
        public void VerifyMarksAnEmptyVideoChangedWithANewerDate()
        {
            // A change of a format that isn't checked is refused without a mark, but an empty file is damaged in any format
            var path = HashedPhoto("clip.mp4", Encoding.ASCII.GetBytes("the video"));
            SaveEdited(path, []);

            new Verify(reporter).VerifyFolder(tempFolder);

            File.Exists(path).Should().BeFalse();
            File.ReadAllText(MarkedPath(path) + ".error").Should().EndWith("\tInvalid file! It's empty.");
        }

        [Test]
        public void ADamagedPhotoIsMarkedWithItsHashAndErrorFiles()
        {
            // Changed with its date kept: marked, with its hidden hash file unchanged (the record of what it was) and its error
            // file from before, which now tells the new problem; nothing is left under the old name. The next Verify finds it
            // damaged again, but doesn't mark it twice.
            File.SetAttributes(md5Path, FileAttributes.Hidden);
            var hashedText = File.ReadAllText(md5Path);
            File.WriteAllText(errPath, "earlier");
            File.WriteAllText(filePath, fileContent.Replace('1', 'x'));
            File.SetLastWriteTime(filePath, new DateTime(2000, 12, 31));

            new Verify(reporter).VerifyFolder(tempFolder);

            Directory.GetFiles(tempFolderPath).Select(f => Path.GetFileName(f)).Should().BeEquivalentTo("test_invalid.mov", ".test_invalid.mov.md5", "test_invalid.mov.error");
            File.ReadAllText(markedMd5Path).Should().Be(hashedText);
            File.GetAttributes(markedMd5Path).HasFlag(FileAttributes.Hidden).Should().BeTrue();
            File.ReadAllText(markedErrPath).Should().Contain("\tInvalid hash! ");
            reporter.Of(MessageType.Detail).Should().Contain("1 files were marked _invalid in their names.");
            reporter.Of(MessageType.Verbose).Should().Contain($"{filePath} - Marked as test_invalid.mov");

            var again = new RecordingReporter();
            new Verify(again).VerifyFolder(tempFolder);
            File.Exists(markedPath).Should().BeTrue();
            again.Of(MessageType.Error).Should().ContainSingle().Which.Should().EndWith(" folder resulted in 1 errors!");
            again.Of(MessageType.Detail).Should().NotContain(m => m.Contains(" marked _invalid"));
        }

        [Test]
        public void AMarkedPhotoFineAgainKeepsItsMarkWhenItsNameIsTaken()
        {
            // Restored both over the marked file and under its old name: the marked one is fine, but can't have its name back, so
            // it keeps the marked one, with a warning, and the person deletes the one not needed
            File.WriteAllText(filePath, fileContent.Replace('1', 'x'));
            File.SetLastWriteTime(filePath, new DateTime(2000, 12, 31));
            new Verify(reporter).VerifyFolder(tempFolder);
            File.WriteAllText(markedPath, fileContent);
            File.SetLastWriteTime(markedPath, new DateTime(2000, 12, 31));
            File.WriteAllText(filePath, fileContent);

            var again = new RecordingReporter();
            new Verify(again).VerifyFolder(tempFolder);

            File.Exists(markedPath).Should().BeTrue();
            again.Of(MessageType.Warning).Should().Contain($"{markedPath} is fine now, but keeps its marked name, as test.mov is taken.");
            again.Of(MessageType.Warning).Should().Contain(m => m.EndsWith(" folder succeeded with 1 warnings..."));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ANewFileMarkedInvalidGetsItsNameBackOnceWhole(bool byVerify)
        {
            // Marked by Hash, then replaced with an intact copy under the marked name: Hash (or Verify) hashes it, and it gets its
            // name back, with its new hash file, while its error file goes
            File.WriteAllText(Path.Combine(tempFolderPath, "broken.jpg"), "not a JPEG");
            new Verify(reporter).HashFolder(tempFolder);
            var marked = Path.Combine(tempFolderPath, "broken_invalid.jpg");
            File.WriteAllBytes(marked, Jpeg(50));

            var again = new RecordingReporter();
            if (byVerify)
                new Verify(again).VerifyFolder(tempFolder);
            else
                new Verify(again).HashFolder(tempFolder);

            var restored = Path.Combine(tempFolderPath, "broken.jpg");
            FileHashIn(Path.Combine(tempFolderPath, ".broken.jpg.md5")).Should().Be(Md5(File.ReadAllBytes(restored)));
            File.GetAttributes(Path.Combine(tempFolderPath, ".broken.jpg.md5")).HasFlag(FileAttributes.Hidden).Should().BeTrue();
            Directory.GetFiles(tempFolderPath, "broken*").Should().Equal(restored);
            again.Of(MessageType.Detail).Should().Contain("1 files marked _invalid are fine now, and got their names back.");
            again.Of(MessageType.Error).Should().BeEmpty();
        }

        [Test]
        public void HashChecksAPhotoWithTheWrongEndingAsWhatItHolds()
        {
            // Found on the backup drive: a scanned document, a TIFF saved as .jpg, was marked as damaged. Whole as a TIFF, it gets
            // its hash with a warning and keeps its name; one marked before gets its name back. A damaged one is marked, and its
            // error file tells what it is.
            var tiff = TestFile.WholeFileWithText(".tif", "a scanned document");
            var path = Path.Combine(tempFolderPath, "scan.jpg");
            File.WriteAllBytes(path, tiff);
            var marked = Path.Combine(tempFolderPath, "page_invalid.jpg");
            File.WriteAllBytes(marked, tiff);
            File.WriteAllText(Verify.GetErrorFileName(new FileInfo(marked)), "Invalid file! It doesn't start like a JPEG image.");
            var damaged = Path.Combine(tempFolderPath, "cut.jpg");
            File.WriteAllBytes(damaged, tiff[..10]);

            new Verify(reporter).HashFolder(tempFolder);

            File.Exists(path).Should().BeTrue();
            FileHashIn(Verify.GetMd5FileName(new FileInfo(path))).Should().Be(Md5(tiff));
            reporter.Of(MessageType.Warning).Should().BeEquivalentTo($"{path} - It's a TIFF file, though its name ends in .jpg.", $"{marked} - It's a TIFF file, though its name ends in .jpg.");
            var unmarked = Path.Combine(tempFolderPath, "page.jpg");
            Directory.GetFiles(tempFolderPath, "page*").Should().Equal(unmarked);
            File.Exists(Path.Combine(tempFolderPath, ".page.jpg.md5")).Should().BeTrue();
            File.ReadAllText(MarkedPath(damaged) + ".error").Should().EndWith("\tInvalid file! It's a TIFF file, though its name ends in .jpg. A directory runs past the end (at byte 8).");
            reporter.Of(MessageType.Error).Should().ContainSingle().Which.Should().Contain(", but 1 files are invalid");
        }

        [Test]
        public void VerifyAcceptsAChangedPhotoWithTheWrongEndingAsWhatItHolds()
        {
            var path = HashedPhoto("scan.jpg", Jpeg(50));
            SaveEdited(path, TestFile.WholeFileWithText(".tif", "a scanned document"));

            new Verify(reporter).VerifyFolder(tempFolder);

            reporter.Of(MessageType.Warning).Should().Contain($"{path} has changed since it was hashed, and the change is accepted, as its structure is whole. It's a TIFF file, though its name ends in .jpg.");
            File.Exists(path).Should().BeTrue();
        }

        [Test]
        public void HashChecksAPhotoshopFileByItsParts()
        {
            // Many and large on the backup drive (the largest PSD 524 MB, PSBs of gigabytes), so never read whole: checked by their
            // parts, and hashed as they stream. A whole one gets its hash, a damaged one is marked.
            var psd = TestPhotoshop.Psd();
            var whole = Path.Combine(tempFolderPath, "edit.psd");
            File.WriteAllBytes(whole, psd);
            var psb = TestPhotoshop.Psd(true, 16);
            var large = Path.Combine(tempFolderPath, "panorama.PSB");
            File.WriteAllBytes(large, psb);
            var cut = Path.Combine(tempFolderPath, "cut.psd");
            File.WriteAllBytes(cut, psd[..^10]);

            Verify.MemoryToCheck(new FileInfo(whole)).Should().Be(0);
            Verify.HashTakesFileNamed("edit.psd").Should().BeTrue("the import hashes what Hash takes");
            new Raw(reporter, new AppConfig()).PrintFolderInfo(tempFolder, default);
            reporter.Of(MessageType.Info).Should().Contain("    Without a hash file: 3 (Hash or Verify would check and hash them)");

            new Verify(reporter).HashFolder(tempFolder);

            FileHashIn(Verify.GetMd5FileName(new FileInfo(whole))).Should().Be(Md5(psd));
            FileHashIn(Verify.GetMd5FileName(new FileInfo(large))).Should().Be(Md5(psb));
            File.ReadAllText(MarkedPath(cut) + ".error").Should().Contain("\tInvalid file! The rows of its merged image don't add up to the rest of the file: ");
            File.Exists(Verify.GetMd5FileName(new FileInfo(MarkedPath(cut)))).Should().BeFalse("a file that isn't whole gets no hash");
            reporter.Of(MessageType.Error).Should().ContainSingle().Which.Should().StartWith("2 new hash files were created for 4 files in ");
        }

        [Test]
        public void VerifyChecksAChangedPhotoshopFileByItsParts()
        {
            // Changed with a newer date, as an editor saves it: accepted when it's whole, marked when it isn't
            var edited = HashedPhoto("edit.psd", TestPhotoshop.Psd());
            SaveEdited(edited, TestPhotoshop.Psd(false, 16));
            var broken = HashedPhoto("broken.psb", TestPhotoshop.Psd(true));
            SaveEdited(broken, TestPhotoshop.Psd(true)[..^10]);

            new Verify(reporter).VerifyFolder(tempFolder);

            reporter.Of(MessageType.Warning).Should().Contain($"{edited} has changed since it was hashed, and the change is accepted, as its structure is whole.");
            FileHashIn(Verify.GetMd5FileName(new FileInfo(edited))).Should().Be(Md5(TestPhotoshop.Psd(false, 16)));
            File.ReadAllText(MarkedPath(broken) + ".error").Should().Contain("\tChanged since it was hashed, but it isn't whole: The rows of its merged image don't add up ");
        }

        [Test]
        public void APhotoshopFileHoldingAnotherFormatIsntChecked()
        {
            // Another format's checks need the whole file in memory, which isn't read for a Photoshop file: it's hashed without a
            // check, with a warning, and a change of it is left to a person
            var tiff = TestFile.WholeFileWithText(".tif", "a scanned document");
            var path = Path.Combine(tempFolderPath, "scan.psd");
            File.WriteAllBytes(path, tiff);

            new Verify(reporter).HashFolder(tempFolder);

            File.Exists(Verify.GetMd5FileName(new FileInfo(path))).Should().BeTrue();
            FileHashIn(Verify.GetMd5FileName(new FileInfo(path))).Should().Be(Md5(tiff));
            reporter.Of(MessageType.Warning).Should().Contain($"{path} - It's a TIFF file, though its name ends in .psd. So it was hashed without a check.");

            var changed = HashedPhoto("page.psd", tiff);
            SaveEdited(changed, TestFile.WholeFileWithText(".tif", "another page"));
            new Verify(reporter).VerifyFolder(tempFolder);
            File.ReadAllText(Verify.GetErrorFileName(new FileInfo(changed))).Should().EndWith("\tChanged since it was hashed, but it can't be checked: It's a TIFF file, though its name ends in .psd. Check it by hand. " + Verify.IntendedChangeHint);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ARefusedChangeIsAcceptedByDeletingItsHashFile(bool byVerify)
        {
            // What the error file tells: once the hash file is deleted, Hash (or Verify) takes the photo as a new one, checks it,
            // gives it the hash of its changed content and deletes its error file
            var path = HashedPhoto("clip.mp4", Encoding.ASCII.GetBytes("a video"));
            SaveEdited(path, Encoding.ASCII.GetBytes("another video"));
            new Verify(reporter).VerifyFolder(tempFolder);
            var errorFile = Verify.GetErrorFileName(new FileInfo(path));
            File.Exists(errorFile).Should().BeTrue();

            var hashFile = Verify.GetMd5FileName(new FileInfo(path));
            File.SetAttributes(hashFile, FileAttributes.Normal);
            File.Delete(hashFile);
            var again = new RecordingReporter();
            if (byVerify)
                new Verify(again).VerifyFolder(tempFolder);
            else
                new Verify(again).HashFolder(tempFolder);

            FileHashIn(hashFile).Should().Be(Md5(Encoding.ASCII.GetBytes("another video")));
            File.Exists(errorFile).Should().BeFalse();
            again.Of(MessageType.Error).Should().BeEmpty();
        }

        [Test]
        public void ARecipeChangedWithoutANewDateIsDamage()
        {
            // Only the recipe differs, but the date is the one hashed: it changed at rest, so it's damage, not an edit
            var path = HashedPhoto("photo.cr3", WithRecipe(CameraCr3, 500));
            File.WriteAllBytes(path, WithRecipe(CameraCr3, 600));
            File.SetLastWriteTimeUtc(path, HashedDate);

            new Verify(reporter).VerifyFolder(tempFolder);

            File.ReadAllText(Path.Combine(tempFolderPath, "photo_invalid.cr3.error")).Should().Contain("\tInvalid hash! It has changed from ");
            reporter.Of(MessageType.Warning).Should().NotContain(m => m.Contains(" is accepted"));
        }

        [Test]
        public void ADamagedPhotoRestoredFromTheBackupGetsItsNameBack()
        {
            // Damaged at rest, so Verify marks it and writes an error file; once the photo is restored as it was, with its date,
            // over the marked file, the next Verify finds it intact: it gets its name back with its hash file, and the error file
            // is deleted, each said in a detail
            File.WriteAllText(filePath, fileContent.Replace('1', 'x'));
            File.SetLastWriteTime(filePath, new DateTime(2000, 12, 31));
            new Verify(reporter).VerifyFolder(tempFolder);
            File.ReadAllText(markedErrPath).Should().Contain("\tInvalid hash! ");

            File.WriteAllText(markedPath, fileContent);
            File.SetLastWriteTime(markedPath, new DateTime(2000, 12, 31));
            var again = new RecordingReporter();
            new Verify(again).VerifyFolder(tempFolder);

            Directory.GetFiles(tempFolderPath).Select(f => Path.GetFileName(f)).Should().BeEquivalentTo("test.mov", ".test.mov.md5");
            FileHashIn(md5Path).Should().Be(hash);
            again.Of(MessageType.Detail).Should().Contain("1 files marked _invalid are fine now, and got their names back.");
            again.Of(MessageType.Detail).Should().Contain("1 error files were deleted, as their photos are fine now.");
            again.Of(MessageType.Verbose).Should().Contain(markedErrPath + " - Deleted, as the photo is fine now");
            again.Of(MessageType.Verbose).Should().Contain($"{markedPath} - Fine now, so it's test.mov again");
            again.Of(MessageType.Success).Should().ContainSingle();
        }

        [Test]
        public void AnAcceptedChangeUnmarksAnEarlierRefusal()
        {
            // An editor's save broke off before the end, so the change was refused and the photo marked; the next save over the
            // marked file is whole, so it's accepted: the photo gets its name back with its new hash, and the error file goes
            var path = HashedPhoto("photo.jpg", Jpeg(100));
            SaveEdited(path, Jpeg(80)[..^2]);
            new Verify(reporter).VerifyFolder(tempFolder);
            var marked = Path.Combine(tempFolderPath, "photo_invalid.jpg");
            File.ReadAllText(marked + ".error").Should().Contain("\tChanged since it was hashed, but it isn't whole: ");

            SaveEdited(marked, Jpeg(80));
            var again = new RecordingReporter();
            new Verify(again).VerifyFolder(tempFolder);

            again.Of(MessageType.Warning).Should().Contain(m => m.StartsWith($"{marked} has changed since it was hashed, and the change is accepted"));
            Directory.GetFiles(tempFolderPath, "photo*").Should().Equal(path);
            FileHashIn(Verify.GetMd5FileName(new FileInfo(path))).Should().Be(Md5(File.ReadAllBytes(path)));
            again.Of(MessageType.Detail).Should().Contain("1 error files were deleted, as their photos are fine now.");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ANewHashDeletesTheErrorFile(bool byVerify)
        {
            // The hash file couldn't be read, so Verify wrote an error file; once the broken hash file is deleted, Hash (or
            // Verify) gives the photo a new hash, and the error file goes
            File.WriteAllText(md5Path, "FDR hash 2\nfile sha1 x\n");
            new Verify(reporter).VerifyFolder(tempFolder);
            File.ReadAllText(errPath).Should().Contain("\tThe hash file can't be read: ");

            File.Delete(md5Path);
            var again = new RecordingReporter();
            if (byVerify)
                new Verify(again).VerifyFolder(tempFolder);
            else
                new Verify(again).HashFolder(tempFolder);

            FileHashIn(md5Path).Should().Be(hash);
            File.Exists(errPath).Should().BeFalse();
            again.Of(MessageType.Detail).Should().Contain("1 error files were deleted, as their photos are fine now.");
        }

        [Test]
        public void AnErrorFileStaysWhileThePhotoIsUnchecked()
        {
            // A hash file of a newer FDR leaves the photo unchecked, so the error file from before stays as it is
            File.WriteAllText(md5Path, "FDR hash 3\nfile md5 x\n");
            File.WriteAllText(errPath, "earlier");

            new Verify(reporter).VerifyFolder(tempFolder);

            File.ReadAllText(errPath).Should().Be("earlier");
            reporter.Of(MessageType.Detail).Should().NotContain(m => m.Contains(" error files were deleted"));
        }

        // On a case-sensitive file system (Linux; the test folder is made case-sensitive on Windows too) a photo's hash or error
        // file can be named in other letter case than the photo, e.g. after the photo was renamed on Windows in letter case only.
        // The listing finds it as the photo's, so it's read, written, moved and deleted as it's named on the disk.
        private string OtherCaseMd5Path => Path.Combine(tempFolderPath, ".TEST.mov.md5");
        private string OtherCaseErrPath => Path.Combine(tempFolderPath, "TEST.mov.error");

        private void IgnoreUnlessCaseSensitive(string madeName)
        {
            if (File.Exists(madeName)) Assert.Ignore("The test folder isn't case-sensitive.");
        }

        [Test]
        public void VerifyChecksAPhotoWhoseHashFileIsNamedInOtherLetterCase()
        {
            // Intact, so its version 1 hash file is renewed where it is, under its own name
            File.Move(md5Path, OtherCaseMd5Path);
            IgnoreUnlessCaseSensitive(md5Path);

            new Verify(reporter).VerifyFolder(tempFolder);

            reporter.Of(MessageType.Error).Should().BeEmpty();
            reporter.Of(MessageType.Success).Should().ContainSingle();
            HashFile.Parse(File.ReadAllText(OtherCaseMd5Path)).IsCurrent.Should().BeTrue();
            Directory.GetFiles(tempFolderPath).Select(f => Path.GetFileName(f)).Should().BeEquivalentTo("test.mov", ".TEST.mov.md5");
        }

        [Test]
        public void ADamagedPhotoTakesItsHashFileNamedInOtherLetterCaseAlong()
        {
            // Marked, it takes its hash file along under the marked name, in the photo's letter case
            File.Move(md5Path, OtherCaseMd5Path);
            IgnoreUnlessCaseSensitive(md5Path);
            var hashedText = File.ReadAllText(OtherCaseMd5Path);
            File.WriteAllText(filePath, fileContent.Replace('1', 'x'));
            File.SetLastWriteTime(filePath, new DateTime(2000, 12, 31));

            new Verify(reporter).VerifyFolder(tempFolder);

            Directory.GetFiles(tempFolderPath).Select(f => Path.GetFileName(f)).Should().BeEquivalentTo("test_invalid.mov", ".test_invalid.mov.md5", "test_invalid.mov.error");
            File.ReadAllText(markedMd5Path).Should().Be(hashedText);
        }

        [Test]
        public void HashHidesAHashFileNamedInOtherLetterCase()
        {
            // Taken as the photo's hash file, as it is, and hidden like one in the photo's letter case
            File.Move(md5Path, OtherCaseMd5Path);
            IgnoreUnlessCaseSensitive(md5Path);

            new Verify(reporter).HashFolder(tempFolder);

            reporter.Of(MessageType.Error).Should().BeEmpty();
            File.GetAttributes(OtherCaseMd5Path).HasFlag(FileAttributes.Hidden).Should().BeTrue();
            Directory.GetFiles(tempFolderPath).Select(f => Path.GetFileName(f)).Should().BeEquivalentTo("test.mov", ".TEST.mov.md5");
        }

        [Test]
        public void AnErrorFileNamedInOtherLetterCaseGoesOnceThePhotoIsFine()
        {
            File.WriteAllText(OtherCaseErrPath, "earlier");
            IgnoreUnlessCaseSensitive(errPath);

            new Verify(reporter).VerifyFolder(tempFolder);

            Directory.GetFiles(tempFolderPath).Select(f => Path.GetFileName(f)).Should().BeEquivalentTo("test.mov", ".test.mov.md5");
            reporter.Of(MessageType.Detail).Should().Contain("1 error files were deleted, as their photos are fine now.");
        }

        [Test]
        public void AProblemIsNotedInTheErrorFileNamedInOtherLetterCase()
        {
            // The hash file can't be read, which isn't marked: the problem goes into the error file there is, not a second one
            File.WriteAllText(md5Path, "FDR hash 2\nfile sha1 x\n");
            File.WriteAllText(OtherCaseErrPath, "earlier");
            IgnoreUnlessCaseSensitive(errPath);

            new Verify(reporter).VerifyFolder(tempFolder);

            Directory.GetFiles(tempFolderPath).Select(f => Path.GetFileName(f)).Should().BeEquivalentTo("test.mov", ".test.mov.md5", "TEST.mov.error");
            File.ReadAllText(OtherCaseErrPath).Should().Contain("\tThe hash file can't be read: ");
        }

        // The hash of the whole file in a hash file of any version
        private static string FileHashIn(string hashFile)
        {
            return HashFile.Parse(File.ReadAllText(hashFile)).FileHash;
        }
    }
}