using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using FDR.Tools.Library.Test;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace FDR.Tuning.Test
{
    // Samples of photos the list had lying, after a run that reads them as standing
    public class SampleTurnerTest : TuningTestBase
    {
        private SampleStore store = null!;

        [SetUp]
        public void NewLibrary()
        {
            WriteConfigurations($$"""
                { "FormatVersion": 1, "Variables": { "library": {{Quoted(tempFolderPath)}} }, "Tuning": { "WorkFolder": "<library>/work", "SampleFolders": [{ "Folder": "<library>/photos" }] } }
                """);
            store = new SampleStore(Path.Combine(tempFolderPath, "work"));
        }

        private string PathOf(string name) => Path.Combine(tempFolderPath, "photos", "050328_a", "RAW", name);

        private void NewCrw(string name, byte red)
        {
            NewFolder("photos", "050328_a", "RAW");
            File.WriteAllBytes(PathOf(name), TestRaws.Crw(TestRaws.Jpeg(120, 80, new Rgb24(red, 80, 60)), 0, new DateTime(2005, 3, 28, 8, 18, 54)));
        }

        // Answered while the list had the photo lying
        private SamplePhoto NewSample(string name, byte red, CategoryAnswer answer)
        {
            NewCrw(name, red);
            var listed = new LibraryPhoto("RAW/" + name, 1, default, true, new DateTime(2005, 3, 28, 8, 18, 54), "a camera", "a lens", 3072, 2048, 1, 400, 4, 0.004, 50, null);
            var prepared = PreparedPhoto.Of(new LibraryCandidate("<library>/photos/050328_a", listed), PathOf(name), null)!;
            var (copyName, copy) = answer == CategoryAnswer.Skip ? (null, null) : ((string?, byte[]?))prepared.CopyFor(answer);
            var sample = new SamplePhoto(prepared.Id, null, prepared.Name, prepared.Folder, prepared.Camera, prepared.Taken, new DateTime(2026, 12, 22), copyName, prepared.Data);
            store.Save(sample, copy);
            store.Add(new CategoryGiven(sample.Id, answer, new DateTime(2026, 12, 22)));
            return sample;
        }

        private SamplePhoto NowOf(SamplePhoto sample) => new SampleStore(store.WorkFolderPath).Load().Photos[sample.Id];

        private int[] SizeOfCopyOf(SamplePhoto sample) => Image.Identify(store.CopyPathOf(sample)!).Size is var size ? [size.Width, size.Height] : [];

        // The list's run, which reads all photos as turned so
        private CollectorStatus Run(int? orientation = 8)
        {
            var configService = NewConfigService();
            var settingsFile = new TuningSettingsFile(configService);
            var collector = new LibraryCollector(configService, settingsFile, new WorkFolder(configService, settingsFile),
                (photo, _, _) => photo.Name.EndsWith("unreadable.CRW") ? throw new InvalidDataException("It's damaged.") : photo with { Taken = new DateTime(2005, 3, 28, 8, 18, 54), Camera = "a camera", Lens = "a lens", Width = 3072, Height = 2048, Orientation = orientation, Iso = 400, Aperture = 4, Shutter = 0.004, FocalLength = 50 });
            collector.Start();
            collector.Running.Wait(TimeSpan.FromSeconds(30)).Should().BeTrue();
            collector.Status.State.Should().Be(CollectorState.Done, "{0}", collector.Status.Error);
            return collector.Status;
        }

        [Test]
        public void ASampleIsTurnedAsItsPhotoIs()
        {
            var landscape = NewSample("1.CRW", 10, CategoryAnswer.Landscape);
            SizeOfCopyOf(landscape).Should().Equal(120, 80);

            Run().SamplesTurned.Should().Be(1);

            NowOf(landscape).Should().Be(landscape with { Data = landscape.Data! with { Orientation = 8 } });
            SizeOfCopyOf(landscape).Should().Equal(80, 120);
            store.Load().Categories.Should().ContainSingle().Which.Value.Should().Be(CategoryAnswer.Landscape);
            Directory.GetFiles(store.CopiesFolderPath).Should().ContainSingle();
            var lines = File.ReadAllLines(store.FilePath).Length;
            Run().SamplesTurned.Should().Be(0, "it's as its photo now");
            File.ReadAllLines(store.FilePath).Should().HaveCount(lines);
        }

        [Test]
        public void AnAnimalsCopyStaysAsTheCameraMadeIt()
        {
            var bird = NewSample("1.CRW", 10, CategoryAnswer.Bird);
            var copy = File.ReadAllBytes(store.CopyPathOf(bird)!);

            Run().SamplesTurned.Should().Be(1);

            NowOf(bird).Data!.Orientation.Should().Be(8);
            File.ReadAllBytes(store.CopyPathOf(bird)!).Should().Equal(copy, "the sample's line tells how it's turned");
        }

        [Test]
        public void AnAnswerGivenMeanwhileKeepsItsCopy()
        {
            var bird = NewSample("1.CRW", 10, CategoryAnswer.Bird);
            var landscape = bird with { Copy = CopyNames.SmallPictureOf(bird.Id) };
            var photo = new LibraryPhoto("RAW/1.CRW", 1, default, true, bird.Taken, "a camera", "a lens", 3072, 2048, 8, 400, 4, 0.004, 50, null);

            SampleTurner.Turn(store, landscape, new LibraryCandidate("<library>/photos/050328_a", photo), PathOf("1.CRW")).Should().BeTrue();

            NowOf(bird).Should().Be(bird with { Data = bird.Data! with { Orientation = 8 } });
            Directory.GetFiles(store.CopiesFolderPath).Should().Equal(store.CopyPathOf(bird));
        }

        [Test]
        public void ASkippedOneStaysWithoutACopy()
        {
            var skipped = NewSample("1.CRW", 10, CategoryAnswer.Skip);

            Run().SamplesTurned.Should().Be(1);

            NowOf(skipped).Should().Be(skipped with { Data = skipped.Data! with { Orientation = 8 } });
            Directory.Exists(store.CopiesFolderPath).Should().BeFalse();
        }

        [Test]
        public void TheOnesThatNeedntOrCantBeTurnedStayAsTheyAre()
        {
            var gone = NewSample("gone.CRW", 10, CategoryAnswer.Landscape);
            var another = NewSample("another.CRW", 20, CategoryAnswer.Landscape);
            var damaged = NewSample("damaged.CRW", 30, CategoryAnswer.Landscape);
            var unreadable = NewSample("unreadable.CRW", 40, CategoryAnswer.Landscape);
            var turned = NewSample("turned.CRW", 50, CategoryAnswer.Landscape);
            File.Delete(PathOf("gone.CRW"));
            NewCrw("another.CRW", 200);
            File.WriteAllText(PathOf("damaged.CRW"), "not a RAW");
            store.Save(damaged with { Id = "from before the tool", Data = null, Copy = null }, null);

            Run().SamplesTurned.Should().Be(1);

            foreach (var sample in new[] { gone, another, damaged, unreadable })
            {
                NowOf(sample).Should().Be(sample);
                SizeOfCopyOf(sample).Should().Equal(120, 80);
            }
            SizeOfCopyOf(turned).Should().Equal(80, 120);
            store.Load().Photos["from before the tool"].Data.Should().BeNull();
        }

        [Test]
        public void OnlyTheFileItWasTakenFromCounts()
        {
            var sample = NewSample("1.CRW", 10, CategoryAnswer.Landscape);
            store.Save(sample with { Folder = "<library>/photos/050329_b/RAW" }, null);

            Run().SamplesTurned.Should().Be(0);
        }

        // Its EXIF can be filled in later
        [Test]
        public void AJpgsSampleIsTurnedToo()
        {
            var picture = TestRaws.Jpeg(120, 80);
            File.WriteAllBytes(Path.Combine(NewFolder("photos", "050328_a"), "1.jpg"), picture);
            var id = PhotoPicture.IdOfJpg(picture);
            var jpg = new SamplePhoto(id, null, "1.jpg", "<library>/photos/050328_a", "a camera", null, default, CopyNames.SmallPictureOf(id), new PhotoData(120, 80, null, null, null, null, null, null, null));
            store.Save(jpg, picture);

            Run().SamplesTurned.Should().Be(1);

            NowOf(jpg).Data!.Orientation.Should().Be(8);
            SizeOfCopyOf(jpg).Should().Equal(80, 120);
        }
    }
}
