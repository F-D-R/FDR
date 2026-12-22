using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using FDR.Tools.Library;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class LibraryFilesTest : TuningTestBase
    {
        private void Make(params string[] files)
        {
            foreach (var file in files)
            {
                var path = Path.Combine([tempFolderPath, .. file.Split('/')]);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, file);
            }
        }

        private IReadOnlyList<ListedFolder> FoldersOf(string jpgFolder = "", string rawFolder = "RAW") =>
            LibraryFiles.FoldersOf(new[] { new DirectoryInfo(tempFolderPath) }.Concat(new DirectoryInfo(tempFolderPath).EnumerateDirectories("*", SearchOption.AllDirectories)).Select(folder => (folder, LibraryFiles.In(folder).Photos)), new JpgAndRawFolders(jpgFolder, rawFolder));

        // Each photo with its JPG after it
        private string[] PhotosIn(string folder, string jpgFolder = "", string rawFolder = "RAW")
        {
            var folderPath = Path.Combine(tempFolderPath, folder);
            return FoldersOf(jpgFolder, rawFolder).Single(one => one.Path == folderPath).Photos
                .Select(photo => photo.Photo.Name + (photo.JpgPath == null ? "" : " + " + Path.GetRelativePath(folderPath, photo.JpgPath).Replace('\\', '/'))).ToArray();
        }

        [Test]
        public void ARawAndItsJpgsAreOnePhoto()
        {
            Make("day/1.jpg", "day/1c.jpg", "day/2_bw.JPEG", "day/3.jpg", "day/12.jpg", "day/RAW/1.CR3", "day/RAW/2.cr2", "day/RAW/4.CRW");

            PhotosIn("day").Should().Equal("12.jpg", "3.jpg", "RAW/1.CR3 + 1.jpg", "RAW/2.cr2 + 2_bw.JPEG", "RAW/4.CRW");
        }

        [Test]
        public void TheJpgOfTheRawsNameIsItsJpgBeforeAVersionOfIt()
        {
            Make("day/1-a.jpg", "day/1.jpg", "day/RAW/1.CR3");

            PhotosIn("day").Should().Equal("RAW/1.CR3 + 1.jpg");
        }

        [Test]
        public void AJpgIsTheRawsWithTheLongestNameThatFits()
        {
            Make("day/1_2.jpg", "day/RAW/1.CR3", "day/RAW/1_2.CR3");

            PhotosIn("day").Should().Equal("RAW/1.CR3", "RAW/1_2.CR3 + 1_2.jpg");
        }

        [Test]
        public void TwoFilesOfOneNameAreOnePhoto()
        {
            Make("day/1.jpg", "day/RAW/1.CR2", "day/RAW/1.dng", "day/2.jpeg", "day/2.jpg");

            PhotosIn("day").Should().Equal("2.jpeg", "RAW/1.CR2 + 1.jpg");
        }

        [Test]
        public void AVersionWithAMarkIsThePhotoBesideIt()
        {
            Make("day/240517_001.jpg", "day/240517_001c.jpg", "day/240517_001_bw.jpg", "day/240517_002m.jpg", "day/240517.jpg", "day/scan.jpg", "day/scan b.jpg", "day/240517_001c2.jpg");

            PhotosIn("day").Should().Equal("240517.jpg", "240517_001.jpg", "240517_001c2.jpg", "240517_002m.jpg", "scan b.jpg", "scan.jpg");
        }

        // The JPG and the RAW folder's settings in all four ways
        [TestCase("", "RAW", "1.jpg", "RAW/1.CR3")]
        [TestCase("JPG", "", "JPG/1.jpg", "1.CR3")]
        [TestCase("JPG", "RAW", "JPG/1.jpg", "RAW/1.CR3")]
        [TestCase("", "", "1.jpg", "1.CR3")]
        public void TheRawAndTheJpgFolderAreTheSettings(string jpgFolder, string rawFolder, string jpg, string raw)
        {
            Make("day/" + jpg, "day/" + raw, "day/other/2.jpg");

            PhotosIn("day", jpgFolder, rawFolder).Should().Equal($"{raw} + {jpg}");
            PhotosIn("day/other".Replace('/', Path.DirectorySeparatorChar), jpgFolder, rawFolder).Should().Equal("2.jpg");
            FoldersOf(jpgFolder, rawFolder).Should().HaveCount(2);
        }

        [Test]
        public void TheNewestDayIsFirst()
        {
            Make("CF/1.jpg", "1998/980510_a/1.jpg", "2024/240517_a/1.jpg", "2024/240517_a/RAW/2.CR3", "2024/240517_a/more/1.jpg", "2024/240518/1.jpg", "2023/231224-26_b/1.jpg", "iPhone/1.jpg", "2024/1.jpg");

            FoldersOf().Select(folder => Path.GetRelativePath(tempFolderPath, folder.Path).Replace('\\', '/')).Should()
                .Equal("2024/240518", "2024/240517_a/more", "2024/240517_a", "2023/231224-26_b", "1998/980510_a", "iPhone", "CF", "2024");
        }

        [Test]
        public void APhotoIsListedWithItsLengthAndTimeAndNothingElse()
        {
            Make("day/1.jpg", "day/RAW/1.CR3");
            var raw = new FileInfo(Path.Combine(tempFolderPath, "day", "RAW", "1.CR3"));

            var photo = FoldersOf().Single().Photos.Single();

            photo.Path.Should().Be(raw.FullName);
            photo.Photo.Should().Be(new LibraryPhoto("RAW/1.CR3", raw.Length, raw.LastWriteTimeUtc, true, null, null, null, null, null, null, null, null, null, null, null));
        }

        [Test]
        public void OnlyPhotosAndFoldersOfTheUsersAreFound()
        {
            Make("1.jpg", "2.CR3", ".3.jpg", "4.txt", "5.tif", "6.jpg.xmp", ".hidden/1.jpg", "@eaDir/1.jpg", "#recycle/1.jpg", "day/1.jpg", "hidden by its mark/1.jpg", "7.jpg");
            if (OperatingSystem.IsWindows())
            {
                File.SetAttributes(Path.Combine(tempFolderPath, "7.jpg"), FileAttributes.Hidden);
                new DirectoryInfo(Path.Combine(tempFolderPath, "hidden by its mark")).Attributes |= FileAttributes.Hidden;
            }

            var (photos, subfolders) = LibraryFiles.In(new DirectoryInfo(tempFolderPath));

            photos.Select(photo => photo.Name).Should().BeEquivalentTo(OperatingSystem.IsWindows() ? ["1.jpg", "2.CR3"] : ["1.jpg", "2.CR3", "7.jpg"]);
            subfolders.Select(folder => folder.Name).Should().BeEquivalentTo(OperatingSystem.IsWindows() ? ["day"] : ["day", "hidden by its mark"]);
        }

        [TestCase("<library>/2024/240517_a", "2024-05-17")]
        [TestCase("<library>/2024/240517", "2024-05-17")]
        [TestCase("<library>/2024/240517_a/RAW", "2024-05-17")]
        [TestCase("<library>/2024/240517_a/240518_b", "2024-05-18")]
        [TestCase("<library>/1998/980510_a", "1998-05-10")]
        [TestCase("<library>/2011/20110517", null)]
        [TestCase("<library>/2024/241317_a", null)]
        [TestCase("<library>/2024", null)]
        public void AFoldersDayIsInItsNameOrInOneAbove(string folder, string? day)
        {
            new LibraryFolder(folder, default, []).Day.Should().Be(day == null ? null : DateOnly.Parse(day));
        }
    }
}
