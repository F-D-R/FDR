using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    [Platform("Win")]
    public class LibraryFoldersTest : TempFolderTestBase
    {
        private AppConfig configurations = null!;

        public override void SetUp()
        {
            base.SetUp();
            configurations = new AppConfig();
            configurations.Variables["library"] = tempFolderPath;
        }

        private string LibraryPath => Path.Combine(tempFolderPath, "place", "library.db");

        private DirectoryInfo NewFolder(params string[] names) => Directory.CreateDirectory(Path.Combine([tempFolderPath, .. names]));

        private void AddToTheLibrary(params string[] paths)
        {
            using var database = LibraryDatabase.Open(LibraryPath);
            database.InTransaction(() =>
            {
                foreach (var path in paths) database.AddRoot(path);
            });
        }

        private string[]? PartsOfNew(DirectoryInfo folder) => new LibraryFolders(configurations) { MappedDrives = () => [] }.PartsOfNew(LibraryPath, folder)?.ToArray();

        [Test]
        public void TheFoldersAreReadWithTheirLastFullUpdate()
        {
            var started = new DateTime(2026, 12, 27, 20, 40, 5);
            using (var database = LibraryDatabase.Open(LibraryPath))
                database.InTransaction(() =>
                {
                    database.SaveFullUpdate(database.AddRoot("<library>/Photos"), started);
                    database.AddRoot("<library>/Others");
                });

            LibraryFolders.Read(LibraryPath).Should().Equal(new LibraryFolder("<library>/Others", null), new LibraryFolder("<library>/Photos", started));
        }

        [Test]
        public void WithoutALibraryThereAreNoFoldersAndNoneIsMade()
        {
            LibraryFolders.Read(LibraryPath).Should().BeEmpty();
            PartsOfNew(NewFolder("Photos")).Should().BeEmpty();
            new LibraryFolders(configurations).ReachableIn(LibraryPath).Should().BeEmpty();

            File.Exists(LibraryPath).Should().BeFalse();
        }

        [Test]
        public void AFolderAwayOrWithAnUnknownVariableIsntReachable()
        {
            AddToTheLibrary("<library>/Photos", "<library>/Away", "<nas>/Photos");
            var photos = NewFolder("Photos");

            new LibraryFolders(configurations).ReachableIn(LibraryPath).Should().Equal(photos.FullName);
        }

        [Test]
        public void AFolderHasItsPathOnThisComputer()
        {
            string? PathOf(string root, string folder) => new LibraryFolders(configurations).PathOf(new PictureFolder(root, folder));

            PathOf("<library>/Photos", "2024/Lake").Should().Be(Path.Combine(tempFolderPath, "Photos", "2024", "Lake"));
            PathOf("<library>/Photos", "").Should().Be(Path.Combine(tempFolderPath, "Photos"));
            PathOf("<unknown>/Photos", "2024").Should().BeNull();
        }

        [Test]
        public void AFolderOfTheLibraryAndTheOnesInItArentNew()
        {
            AddToTheLibrary("<library>/Photos");

            PartsOfNew(NewFolder("Photos")).Should().BeNull();
            PartsOfNew(NewFolder("Photos", "2024", "240517")).Should().BeNull();
        }

        [Test]
        public void AFolderBesideTheOnesOfTheLibraryIsNew()
        {
            AddToTheLibrary("<library>/Photos");

            PartsOfNew(NewFolder("Photos of others")).Should().BeEmpty();
        }

        [Test]
        public void TheFoldersInANewOneBecomePartOfIt()
        {
            NewFolder("Photos", "2023");
            NewFolder("Photos", "2024");
            AddToTheLibrary("<library>/Photos/2023", "<library>/Photos/2024", "<library>/Others");

            PartsOfNew(NewFolder("Photos")).Should().Equal("<library>/Photos/2023", "<library>/Photos/2024");
        }

        // Whichever of them the library has and the folder is given with. No share of this computer, so nothing is reached through it.
        [TestCase(true)]
        [TestCase(false)]
        public void ADriveAndItsShareAreTheSameFolder(bool isShareInTheLibrary)
        {
            const string share = @"\\localhost\no-such-share";
            var onShare = share + tempFolderPath[2..];
            AddToTheLibrary(isShareInTheLibrary ? onShare : tempFolderPath);
            var folder = new DirectoryInfo(Path.Combine(isShareInTheLibrary ? tempFolderPath : onShare, "Photos"));

            new LibraryFolders(configurations) { MappedDrives = () => [(tempFolderPath[..2], share)] }.PartsOfNew(LibraryPath, folder).Should().BeNull();
        }
    }
}
