using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using FDR.Tools.Library;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    // Samples whose photos were renamed or moved since
    public class SamplePlacesTest : TuningTestBase
    {
        private static readonly DateTime Morning = new(2024, 5, 17, 6, 12, 34, 200);

        private ConfigService configService = null!;
        private WorkFolder workFolder = null!;
        private LibrarySource library = null!;

        [SetUp]
        public void NewLibrary()
        {
            WriteConfigurations($$"""{ "FormatVersion": 1, "Variables": { "library": {{Quoted(tempFolderPath)}} }, "Tuning": { "WorkFolder": "<library>/work" } }""");
            NewSource();
        }

        private void NewSource()
        {
            configService = NewConfigService();
            var settingsFile = new TuningSettingsFile(configService);
            workFolder = new WorkFolder(configService, settingsFile);
            library = new LibrarySource(configService, settingsFile, workFolder);
        }

        private static LibraryPhoto Photo(string name, DateTime? taken, string camera = "a camera") => new(name, "a.jpg", taken, camera, null, 1200, 800, null, null, null, null, null, null);

        // A photo's file, of a picture of its own by its number
        private void NewFile(string folder, string name, byte number) => NewRaw(Path.Combine("photos", folder), name, number);

        // A sample of the photo with this number, as it was in this folder under this name
        private SamplePhoto NewSample(string folder, string name, byte number, DateTime? taken, string camera = "a camera")
        {
            var sample = new SamplePhoto(SmallCopy.Of(NewRaw("elsewhere", "sample.CR3", number)).Id, null, name, "<library>/photos/" + folder, camera, taken, new DateTime(2026, 12, 22), number + ".small.jpg", new PhotoData(1200, 800, null, null, null, null, null, null, null));
            workFolder.Open()!.Save(sample, [number]);
            return sample;
        }

        private string PlaceOf(SamplePhoto sample) => new SampleStore(Path.Combine(tempFolderPath, "work")).Load().Photos[sample.Id] is var now ? $"{now.Folder!["<library>/photos/".Length..]}/{now.Name}" : "";

        private int Lines => File.ReadAllLines(workFolder.Open()!.FilePath).Length;

        [Test]
        public void ARenamedPhotosSampleGetsItsNewNameAndNothingElse()
        {
            NewFile("240517_a", "2.CR3", 1);
            var sample = NewSample("240517_a", "1.CR3", 1, Morning);
            workFolder.Open()!.Add(new CategoryGiven(sample.Id, CategoryAnswer.Bird, default));
            SaveToLibrary("240517_a", Photo("2.CR3", Morning));

            library.Load();

            library.SamplesMoved.Should().Be(1);
            var samples = new SampleStore(workFolder.Open()!.WorkFolderPath).Load();
            samples.Photos[sample.Id].Should().Be(sample with { Name = "2.CR3" });
            samples.Categories[sample.Id].Should().Be(CategoryAnswer.Bird);
            File.ReadAllBytes(workFolder.Open()!.CopyPathOf(sample)!).Should().Equal(1);
        }

        [Test]
        public void AMovedOneGetsItsNewFolder()
        {
            NewFile(Path.Combine("240517_b", "RAW"), "1.CR3", 1);
            var sample = NewSample("240517_a", "1.CR3", 1, Morning);
            SaveToLibrary("240517_b", Photo("RAW/1.CR3", Morning));

            library.Load();

            PlaceOf(sample).Should().Be("240517_b/RAW/1.CR3");
        }

        // The earlier samples have no fractions of a second
        [Test]
        public void InABurstThePictureTellsWhichOneItIs()
        {
            for (byte number = 1; number <= 4; number++) NewFile("240517_a", $"new {number}.CR3", number);
            var third = NewSample("240517_a", "old 3.CR3", 3, Morning.AddMilliseconds(-200));
            var fourth = NewSample("240517_a", "old 4.CR3", 4, Morning.AddMilliseconds(600));
            SaveToLibrary("240517_a", [.. Enumerable.Range(0, 4).Select(number => Photo($"new {number + 1}.CR3", Morning.AddMilliseconds(number * 200)))]);

            library.Load();

            (PlaceOf(third), PlaceOf(fourth), library.SamplesMoved).Should().Be(("240517_a/new 3.CR3", "240517_a/new 4.CR3", 2));
        }

        // Of a shoot renamed so that some names are another photo's now
        [Test]
        public void APhotoThatGotAnothersNameIsntTakenForIt()
        {
            NewFile("240517_a", "1.CR3", 2);
            NewFile("240517_a", "2.CR3", 1);
            var one = NewSample("240517_a", "1.CR3", 1, Morning);
            var two = NewSample("240517_a", "2.CR3", 2, Morning.AddMinutes(1));
            SaveToLibrary("240517_a", Photo("1.CR3", Morning.AddMinutes(1)), Photo("2.CR3", Morning));

            library.Load();

            (PlaceOf(one), PlaceOf(two)).Should().Be(("240517_a/2.CR3", "240517_a/1.CR3"));
        }

        [Test]
        public void TheOnesThatAreInTheirPlaceOrCantBeFoundStayAsTheyAre()
        {
            NewFile("240517_a", "in place.CR3", 1);
            NewFile("240517_a", "beside the deleted.CR3", 2);
            NewFile("240517_a", "of another camera.CR3", 3);
            File.WriteAllText(Path.Combine(tempFolderPath, "photos", "240517_a", "damaged.CR3"), "not a RAW");
            var samples = new[]
            {
                NewSample("240517_a", "in place.CR3", 1, Morning), NewSample("240517_a", "deleted.CR3", 20, Morning.AddMinutes(1)), NewSample("240517_a", "3.CR3", 3, Morning.AddMinutes(2)),
                NewSample("240517_a", "4.CR3", 4, Morning.AddMinutes(3)), NewSample("240517_a", "5.CR3", 5, Morning.AddMinutes(4)), NewSample("240517_a", "6.CR3", 6, null), NewSample("240517_a", "7.jpg", 7, Morning)
            };
            var before = samples.Select(PlaceOf).ToArray();
            var lines = Lines;
            SaveToLibrary("240517_a", Photo("in place.CR3", Morning), Photo("beside the deleted.CR3", Morning.AddMinutes(1)), Photo("of another camera.CR3", Morning.AddMinutes(2), "another"),
                Photo("damaged.CR3", Morning.AddMinutes(3)), Photo("not on the disk.CR3", Morning.AddMinutes(4)));

            library.Load().Should().NotBeNull();

            samples.Select(PlaceOf).Should().Equal(before);
            (Lines, library.SamplesMoved).Should().Be((lines, 0));
        }

        [Test]
        public void OnlyTheOnesThatMovedAreLookedFor()
        {
            var sample = NewSample("240517_a", "1.CR3", 1, Morning.AddMilliseconds(-200));
            NewSample("240517_a", "of a photo without a time.CR3", 2, Morning);
            NewSample("240517_a", "old.CR3", 3, Morning);
            NewSample("240517_a", "a.jpg", 4, Morning);
            NewSample("240517_a", "old of another camera.CR3", 5, Morning, "another");
            SaveToLibrary("240517_a", Photo("1.CR3", Morning), Photo("of a photo without a time.CR3", null), Photo("new.CR3", Morning), Photo("later.CR3", Morning.AddSeconds(1)), Photo("new of another camera.CR3", Morning, "another"));

            var moved = SamplePlaces.FindMoved(workFolder.Open()!.Load(), library.Load()!);

            moved.Select(one => (one.Sample.Name, string.Join(' ', one.Photos.Select(photo => photo.FileName)))).Should().BeEquivalentTo([("old.CR3", "new.CR3"), ("old of another camera.CR3", "new of another camera.CR3")], "{0} is a sample already", sample.Name);
        }

        // The library is read again only when it, or a setting its photos' places depend on, changed
        [Test]
        public void TheSamplesFollowEachChangeOfTheLibrary()
        {
            NewFile("240517_a", "2.CR3", 1);
            var sample = NewSample("240517_a", "1.CR3", 1, Morning);
            library.Load().Should().BeNull("there's no library yet");
            SaveToLibrary("240517_a", Photo("1.CR3", Morning));
            var first = library.Load();
            library.Load().Should().BeSameAs(first);
            library.SamplesMoved.Should().Be(0);

            SaveToLibrary("240517_a", Photo("2.CR3", Morning));
            library.Load();
            library.SamplesMoved.Should().Be(1);
            NewFile("240517_a", "3.CR3", 1);
            SaveToLibrary("240517_a", Photo("3.CR3", Morning));
            var last = library.Load()!;

            library.SamplesMoved.Should().Be(2);
            PlaceOf(sample).Should().Be("240517_a/3.CR3");
            WriteConfigurations($$"""{ "FormatVersion": 1, "Variables": { "library": {{Quoted(tempFolderPath)}}, "photos": {{Quoted(Path.Combine(tempFolderPath, "photos"))}} }, "Tuning": { "WorkFolder": "<library>/work" } }""");
            last.Folders.Keys.Should().Equal("<library>/photos/240517_a");
            library.Load()!.Folders.Keys.Should().Equal("<photos>/240517_a");
            WriteConfigurations($$"""{ "FormatVersion": 1, "Variables": { "library": {{Quoted(tempFolderPath)}}, "photos": null }, "Tuning": { "WorkFolder": "<library>/work" } }""");
            library.Load()!.Folders.Keys.Should().Equal("<library>/photos/240517_a");
        }

        [Test]
        public void TheGroupsFollowTheSettingsKeywords()
        {
            SaveToLibrary("240517_a", Photo("1.CR3", Morning) with { Group = PhotoGroup.Animals });
            library.Load()!.Photos.Single().Photo.Group.Should().Be(PhotoGroup.Animals);

            WriteConfigurations($$"""{ "FormatVersion": 1, "Variables": { "library": {{Quoted(tempFolderPath)}} }, "Tuning": { "WorkFolder": "<library>/work", "AnimalKeyword": "beast", "PeopleKeyword": "Bird" } }""");

            library.Load()!.Photos.Single().Photo.Group.Should().Be(PhotoGroup.People);
        }

        // As each look costs the reading of photos
        [Test]
        public void TheSameLibraryIsntLookedThroughAgain()
        {
            var sample = NewSample("240517_a", "1.CR3", 1, Morning);
            SaveToLibrary("240517_a", Photo("2.CR3", Morning));
            library.Load();
            NewFile("240517_a", "2.CR3", 1);

            library.Load();
            library.SamplesMoved.Should().Be(0);

            SaveToLibrary("240517_a", Photo("2.CR3", Morning));
            library.Load();
            (library.SamplesMoved, PlaceOf(sample)).Should().Be((1, "240517_a/2.CR3"));
        }

        [Test]
        public void WithoutAWorkFolderTheLibraryIsReadAllTheSame()
        {
            WriteConfigurations($$"""{ "FormatVersion": 1, "Variables": { "library": {{Quoted(tempFolderPath)}} } }""");
            NewSource();
            SaveToLibrary("240517_a", Photo("1.CR3", Morning));

            library.Load()!.Photos.Should().ContainSingle();
        }
    }
}
