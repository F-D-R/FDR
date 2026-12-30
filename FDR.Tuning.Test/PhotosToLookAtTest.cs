using System;
using System.Collections.Generic;
using System.IO;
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

            var pictures = LibraryPictures.Read(LibraryPath)!;
            PhotosToLookAt.Among(pictures, new HashSet<string>()).All.Select(picture => picture.ID).Should().Equal("240517_001", "240517_002");
            PhotosToLookAt.Among(pictures, new HashSet<string>() { "240517_001" }).All.Select(picture => picture.ID).Should().Equal("240517_002");
            PhotosToLookAt.CameraNames.Should().Equal("Canon EOS R5 Mark II", "Canon EOS R5");
        }

        [Test]
        public void ThePicturesToChooseFromAreTheOnesToLookAt()
        {
            Add("240517_001", "Canon EOS R5m2", FileOf("2024/RAW", "240517_001.CR3"));
            Add("240517_004", "Canon EOS R50", FileOf("2024/RAW", "240517_004.CR3"));

            var pictures = PhotosToLookAt.Among(LibraryPictures.Read(LibraryPath)!, new HashSet<string>());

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

        private static LibraryPhoto PhotoOf(string name, string picture) => new(name, null, Taken, null, null, null, null, null, null, null, null, null, null) { PictureID = picture };

        private static PhotoLibrary LibraryOf(params LibraryPhoto[] photos) => new([new LibraryFolder("<library>/photos/2024", photos)]);

        private SampleStore NewStore() => new(Path.Combine(tempFolderPath, "work"));

        private static void Give(SampleStore store, string sample, string? name, bool? hasOtherAnimals, int minute)
        {
            if (name != null) store.Save(new SamplePhoto(sample, null, name, "<library>/photos/2024", null, Taken, Taken, null), null);
            store.Add(new PhotoFeedback(sample, null, null, hasOtherAnimals, null, new FoundByModel(1, new FoundHead(1, 2, 3, 4, true), [], true), Taken.AddMinutes(minute)));
        }

        // By the picture's name in the library, whatever the file's name is, and not if the photo isn't where its sample says
        [Test]
        public void TheFeedbackIsOfTheSamplesPicture()
        {
            var store = NewStore();
            Give(store, "a", "1.CR3", true, 0);
            Give(store, "b", "2.CR3", false, 0);
            Give(store, "gone", "3.CR3", true, 0);
            Give(store, "taken back", "4.CR3", null, 0);
            Give(store, "without a photo", null, true, 0);

            var feedback = PhotosToLookAt.FeedbackOf(store.Load(), LibraryOf(PhotoOf("1.CR3", "one"), PhotoOf("2.CR3", "two"), PhotoOf("4.CR3", "four"), PhotoOf("5.CR3", "five")));

            feedback.ToDictionary(one => one.Key, one => one.Value.Sample).Should().BeEquivalentTo(new Dictionary<string, string>() { ["one"] = "a", ["two"] = "b" });
        }

        // As of a CR3 and a DNG made of it
        [Test]
        public void TheLastFeedbackOfAPictureWithMoreRawsCounts()
        {
            var store = NewStore();
            foreach (var picture in Enumerable.Range(0, 5))
                foreach (var minute in Enumerable.Range(0, 4)) Give(store, $"{picture} at {minute}", $"{picture}_{minute}.CR3", true, minute);

            var feedback = PhotosToLookAt.FeedbackOf(store.Load(), LibraryOf([.. store.Load().Photos.Values.Select(sample => PhotoOf(sample.Name, sample.Name[..1]))]));

            feedback.ToDictionary(one => one.Key, one => one.Value.Sample).Should().BeEquivalentTo(Enumerable.Range(0, 5).ToDictionary(picture => $"{picture}", picture => $"{picture} at 3"));
        }

        [Test]
        public void ThePicturesToCheckTheModelWithAreTheirSamples()
        {
            var store = NewStore();
            foreach (var (sample, name) in new[] { ("a", "1.CR3"), ("b", "2.CR3"), ("gone", "3.CR3") }) store.Save(new SamplePhoto(sample, null, name, "<library>/photos/2024", null, Taken, Taken, sample + ".gz"), null);
            foreach (var sample in new[] { "a", "gone" }) store.Add(new CheckingPhoto(sample, Taken));

            var pictures = PhotosToLookAt.ForCheckingOf(store.Load(), LibraryOf(PhotoOf("1.CR3", "One"), PhotoOf("2.CR3", "Two")));

            pictures.Should().Equal("One");
            pictures.Contains("one").Should().BeTrue("the library doesn't tell them apart by the case");
        }

        [Test]
        public void WithoutALibraryThereAreNone() => PhotosToLookAt.Read(LibraryPath, ["240517_001"]).Should().BeEmpty();
    }
}
