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
        private string filePath;
        private string md5Path;
        private string errPath;
        private const string fileContent = "1234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890";
        private const string hash = "Scs2COKzP61rZd+MuPSWaA==";

        [OneTimeSetUp]
        public override void OneTimeSetUp()
        {
            base.OneTimeSetUp();

            filePath = Path.Combine(tempFolderPath, "test.mov");
            md5Path = Path.Combine(tempFolderPath, ".test.mov.md5");
            errPath = Path.Combine(tempFolderPath, "test.mov.error");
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
        public void ARawWhoseContentChangedIsRefused()
        {
            // Newer than its hash file, but more changed than DPP's recipe: the change isn't accepted, and the old hash file stays
            var path = HashedPhoto("photo.cr3", CameraCr3);
            var hashFile = Verify.GetMd5FileName(new FileInfo(path));
            var hashedText = File.ReadAllText(hashFile);
            SaveEdited(path, WithRecipe(TestFile.WholeFileWithText(".cr3", "the camera's sensor dat@"), 500));

            new Verify(reporter).VerifyFolder(tempFolder);

            reporter.Of(MessageType.Error).Should().ContainSingle().Which.Should().EndWith(" folder resulted in 1 errors!");
            File.ReadAllText(Verify.GetErrorFileName(new FileInfo(path))).Should().EndWith("\tChanged since it was hashed, but its content has changed too, not only DPP's recipe. " + Verify.IntendedChangeHint);
            File.ReadAllText(hashFile).Should().Be(hashedText);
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
        public void AJpgTurnedIntoRubbishIsRefused()
        {
            // As ransomware leaves it, with a new date: it isn't whole, so the change isn't accepted
            var path = HashedPhoto("photo.jpg", Jpeg(100));
            var hashFile = Verify.GetMd5FileName(new FileInfo(path));
            var hashedText = File.ReadAllText(hashFile);
            var rubbish = new byte[5000];
            new Random(1).NextBytes(rubbish);
            SaveEdited(path, rubbish);

            new Verify(reporter).VerifyFolder(tempFolder);

            File.ReadAllText(Verify.GetErrorFileName(new FileInfo(path))).Should().EndWith("\tChanged since it was hashed, but it isn't whole: It doesn't start like a JPEG image. " + Verify.IntendedChangeHint);
            File.ReadAllText(hashFile).Should().Be(hashedText);
        }

        [Test]
        public void AChangeOfAFormatFdrCantCheckIsRefused()
        {
            var path = HashedPhoto("clip.mp4", Encoding.ASCII.GetBytes("a video"));
            SaveEdited(path, Encoding.ASCII.GetBytes("another video"));

            new Verify(reporter).VerifyFolder(tempFolder);

            File.ReadAllText(Verify.GetErrorFileName(new FileInfo(path))).Should().EndWith("\tChanged since it was hashed, but a change of this format can't be checked: check it by hand. " + Verify.IntendedChangeHint);
        }

        [Test]
        public void AFileFoundInvalidTakesItsErrorFileAlong()
        {
            // A refused change that isn't whole, its hash file deleted anyway: Hash marks the photo, and its error file goes with
            // it and tells the new reason, so none is left behind under the old name
            var path = HashedPhoto("photo.jpg", Jpeg(100));
            SaveEdited(path, Jpeg(80)[..^2]);
            new Verify(reporter).VerifyFolder(tempFolder);
            File.SetAttributes(Verify.GetMd5FileName(new FileInfo(path)), FileAttributes.Normal);
            File.Delete(Verify.GetMd5FileName(new FileInfo(path)));

            new Verify(reporter).HashFolder(tempFolder);

            File.Exists(Path.Combine(tempFolderPath, "photo.jpg.error")).Should().BeFalse();
            File.ReadAllText(Path.Combine(tempFolderPath, "photo_invalid.jpg.error")).Should().Contain("\tInvalid file! ");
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

            File.ReadAllText(Verify.GetErrorFileName(new FileInfo(path))).Should().Contain("\tInvalid hash! It has changed from ");
            reporter.Of(MessageType.Warning).Should().NotContain(m => m.Contains(" is accepted"));
        }

        [Test]
        public void ADamagedPhotoRestoredFromTheBackupLosesItsErrorFile()
        {
            // Damaged at rest, so Verify writes an error file; once the photo is restored as it was, with its date, the next
            // Verify finds it intact and deletes the error file, saying so in a detail
            File.WriteAllText(filePath, fileContent.Replace('1', 'x'));
            File.SetLastWriteTime(filePath, new DateTime(2000, 12, 31));
            new Verify(reporter).VerifyFolder(tempFolder);
            File.ReadAllText(errPath).Should().Contain("\tInvalid hash! ");

            File.WriteAllText(filePath, fileContent);
            File.SetLastWriteTime(filePath, new DateTime(2000, 12, 31));
            var again = new RecordingReporter();
            new Verify(again).VerifyFolder(tempFolder);

            File.Exists(errPath).Should().BeFalse();
            again.Of(MessageType.Detail).Should().Contain("1 error files were deleted, as their photos are fine now.");
            again.Of(MessageType.Verbose).Should().Contain(errPath + " - Deleted, as the photo is fine now");
            again.Of(MessageType.Success).Should().ContainSingle();
        }

        [Test]
        public void AnAcceptedChangeDeletesTheErrorFileOfAnEarlierRefusal()
        {
            // An editor's save broke off before the end, so the change was refused; the next save is whole, so it's accepted
            // and the error file goes
            var path = HashedPhoto("photo.jpg", Jpeg(100));
            var errorFile = Verify.GetErrorFileName(new FileInfo(path));
            SaveEdited(path, Jpeg(80)[..^2]);
            new Verify(reporter).VerifyFolder(tempFolder);
            File.ReadAllText(errorFile).Should().Contain("\tChanged since it was hashed, but it isn't whole: ");

            SaveEdited(path, Jpeg(80));
            var again = new RecordingReporter();
            new Verify(again).VerifyFolder(tempFolder);

            again.Of(MessageType.Warning).Should().Contain(m => m.StartsWith($"{path} has changed since it was hashed, and the change is accepted"));
            File.Exists(errorFile).Should().BeFalse();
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

        // The hash of the whole file in a hash file of any version
        private static string FileHashIn(string hashFile)
        {
            return HashFile.Parse(File.ReadAllText(hashFile)).FileHash;
        }
    }
}