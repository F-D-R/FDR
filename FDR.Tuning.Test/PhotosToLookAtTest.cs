using System;
using System.Linq;
using AwesomeAssertions;
using FDR.Tools.Library;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class PhotosToLookAtTest : TuningTestBase
    {
        private static readonly DateTime Taken = new(2024, 5, 17, 6, 12, 34);

        [SetUp]
        public void NewConfigurations() => WriteConfigurations("""{ "FormatVersion": 1 }""");

        private static LibraryFile FileOf(string folder, string name, bool isMissing = false) => new() { PictureID = "", RootID = 1, Folder = folder, Name = name, MissingSince = isMissing ? Taken : null };

        private void Add(string id, string? camera, params LibraryFile[] files)
        {
            using var database = LibraryDatabase.Open(LibraryPath);
            database.InTransaction(() =>
            {
                if (database.Roots().Count == 0) database.AddRoot("<library>/photos");
                database.Save(new LibraryPicture(id) { Info = new PhotoInfo() { Captured = Taken, Camera = camera, Iso = 400 } });
                foreach (var file in files)
                {
                    file.PictureID = id;
                    database.Save(file);
                }
            });
        }

        [Test]
        public void OnlyTheRawsOfCamerasWhoseFocusPlaceIsRead()
        {
            Add("240517_001", "Canon EOS R5m2", FileOf("2024/RAW", "240517_001.CR3"), FileOf("2024", "240517_001.jpg"));
            Add("240517_002", "Canon EOS R5", FileOf("2024/RAW", "240517_002.CR3"));
            Add("240517_003", "Canon EOS R5", FileOf("2024", "240517_003.jpg"));
            Add("240517_004", "Canon EOS R50", FileOf("2024/RAW", "240517_004.CR3"));
            Add("240517_005", null, FileOf("2024/RAW", "240517_005.CR3"));
            Add("240517_006", "Canon EOS R5", FileOf("2024/RAW", "240517_006.CR3", true), FileOf("2024", "240517_006.jpg"));

            PhotosToLookAt.Among(LibraryPictures.Read(LibraryPath)!).All.Select(picture => picture.ID).Should().Equal("240517_001", "240517_002");
            PhotosToLookAt.CameraNames.Should().Equal("Canon EOS R5 Mark II", "Canon EOS R5");
        }

        [Test]
        public void ThePicturesToChooseFromAreTheOnesToLookAt()
        {
            Add("240517_001", "Canon EOS R5m2", FileOf("2024/RAW", "240517_001.CR3"));
            Add("240517_004", "Canon EOS R50", FileOf("2024/RAW", "240517_004.CR3"));

            var pictures = PhotosToLookAt.Among(LibraryPictures.Read(LibraryPath)!);

            pictures.Pictures.Should().ContainSingle();
            pictures.Roots.Should().Equal("<library>/photos");
        }

        [Test]
        public void EachWithItsRawInTheGivenOrder()
        {
            Add("240517_001", "Canon EOS R5m2", FileOf("2024", "240517_001.jpg"), FileOf("2024/RAW", "240517_001_c.CR3"), FileOf("2024/RAW", "240517_001.CR3"));
            Add("240517_002", "Canon EOS R5", FileOf("2024/RAW", "240517_002.CR3"));
            Add("240517_003", "Canon EOS R5", FileOf("2024", "240517_003.jpg"), FileOf("2024/RAW", "240517_003.CR3", true));

            var photos = PhotosToLookAt.Read(LibraryPath, ["240517_002", "240517_003", "240517_001", "240517_009"]);

            photos.Select(photo => (photo.Name, photo.Raw.Name, photo.Raw.Folder)).Should().Equal(
                ("240517_002", "240517_002.CR3", new PictureFolder("<library>/photos", "2024/RAW")), ("240517_001", "240517_001.CR3", new PictureFolder("<library>/photos", "2024/RAW")));
            photos.Should().AllSatisfy(photo => photo.Taken.Should().Be(Taken));
            photos[0].Raw.ID.Should().BePositive();
        }

        [Test]
        public void WithoutALibraryThereAreNone() => PhotosToLookAt.Read(LibraryPath, ["240517_001"]).Should().BeEmpty();
    }
}
