using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using FDR.Tools.Library;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    // The + on the Samples page
    public class SampleTakerTest : TuningTestBase
    {
        private static readonly DateTime Morning = new(2024, 5, 17, 6, 12, 34, 200);
        private static readonly SampleChoice Animals = new(PhotoGroup.Animals, null, null);

        private WorkFolder workFolder = null!;
        private SampleTaker taker = null!;

        [SetUp]
        public void NewTaker()
        {
            WriteConfigurations($$"""{ "FormatVersion": 1, "Variables": { "library": {{Quoted(tempFolderPath)}} }, "Tuning": { "WorkFolder": "<library>/work" } }""");
            var configService = NewConfigService();
            var settingsFile = new TuningSettingsFile(configService);
            workFolder = new WorkFolder(configService, settingsFile);
            taker = new SampleTaker(configService, workFolder, new LibrarySource(configService, settingsFile, workFolder), new Random(1));
        }

        private Samples Samples => workFolder.Open()!.Load();

        private static LibraryPhoto Photo(string name, DateTime? taken, PhotoGroup? group = PhotoGroup.Animals, string camera = "a camera", int? orientation = null) =>
            new(name, "a.jpg", taken, camera, "a lens", 1200, 800, orientation, 400, 4, 0.004, 600, null) { Group = group };

        // A photo's file, of a picture of its own by its number: with colours closer to each other, some JPGs would be the same
        private void NewFile(string name, int number) => NewRaw(Path.Combine("photos", "240517_a"), name, (byte)(number * 8));

        // Photos of these days, by their numbers
        private void NewLibrary(params int[] days)
        {
            foreach (var number in Enumerable.Range(1, days.Length)) NewFile($"{number}.CR3", number);
            SaveToLibrary("240517_a", days.Select((day, index) => Photo($"{index + 1}.CR3", Morning.AddDays(day).AddMinutes(index))).ToArray());
        }

        private static LibraryCandidate Candidate(string name, int day) => new("a", Photo(name, Morning.AddDays(day)));

        [Test]
        public async Task ASampleHasItsCopyAndWhatTheLibraryTells()
        {
            NewLibrary(0);

            (await taker.Take(Animals)).Should().Be(1);

            var small = SmallCopy.Of(new FileInfo(Path.Combine(tempFolderPath, "photos", "240517_a", "1.CR3")));
            var sample = Samples.Photos.Values.Single();
            sample.Should().Be(new SamplePhoto(small.Id, null, "1.CR3", "<library>/photos/240517_a", "a camera", Morning, sample.Added, small.Id + ".cr3.gz", new PhotoData(1200, 800, null, "a lens", 400, 4, 0.004, 600, "Eye")) { Group = PhotoGroup.Animals });
            sample.Added.Should().BeCloseTo(DateTime.Now, TimeSpan.FromMinutes(1));
            File.ReadAllBytes(workFolder.Open()!.CopyPathOf(sample)!).Should().Equal(small.Zipped);
        }

        [Test]
        public async Task OnlyPhotosOfTheKindAreTaken()
        {
            foreach (var number in Enumerable.Range(1, 6)) NewFile($"{number}.CR3", number);
            SaveToLibrary("240517_a", Photo("1.CR3", Morning), Photo("2.CR3", Morning, PhotoGroup.People), Photo("3.CR3", Morning, null), Photo("4.CR3", Morning, PhotoGroup.Animals, "another"), Photo("5.CR3", Morning, PhotoGroup.Animals, "a camera", 8), Photo("6.CR3", Morning, PhotoGroup.Animals, "another", 8));

            (await taker.Take(new SampleChoice(PhotoGroup.Animals, "a camera", LibraryStatistics.Portrait))).Should().Be(1);
            Samples.Photos.Values.Select(sample => sample.Name).Should().Equal("5.CR3");

            (await taker.Take(new SampleChoice(PhotoGroup.Animals, "another", null))).Should().Be(2);
            Samples.Photos.Values.Select(sample => sample.Name).Should().BeEquivalentTo("4.CR3", "5.CR3", "6.CR3");
        }

        // The photos of one day are much alike
        [Test]
        public async Task TenAreTakenAtOnceEachOfAnotherDay()
        {
            NewLibrary([.. Enumerable.Repeat(0, 12), .. Enumerable.Range(1, 9)]);

            (await taker.Take(Animals)).Should().Be(SampleTaker.MostAtOnce);

            Samples.Photos.Values.Select(sample => sample.Day).Should().HaveCount(10).And.OnlyHaveUniqueItems();
        }

        [Test]
        public async Task EachClickTakesOthersUntilThereAreNone()
        {
            NewLibrary([.. Enumerable.Repeat(0, 15)]);

            var taken = await Task.WhenAll(taker.Take(Animals), taker.Take(Animals), taker.Take(Animals));

            taken.Should().BeEquivalentTo([10, 5, 0]);
            Samples.Photos.Should().HaveCount(15);
        }

        [Test]
        public void TheDaysWithTheFewestSamplesComeFirst()
        {
            var samples = new[] { 0, 0, 1 }.Select(day => new SamplePhoto("", null, "", null, null, Morning.AddDays(day), default, null));
            var photos = new[] { Candidate("a", 0), Candidate("b", 1), Candidate("c", 1), Candidate("d", 2), Candidate("e", 2), Candidate("f", 2), Candidate("g", 3) };

            for (var number = 0; number < 20; number++)
            {
                var days = SampleTaker.InTurnOfDays(photos, samples, new Random(number)).Select(photo => (photo.Day!.Value.DayNumber - DateOnly.FromDateTime(Morning).DayNumber)).ToList();

                days[..2].Should().BeEquivalentTo([2, 3]);
                days[2..4].Should().BeEquivalentTo([1, 2]);
                days[4..].Should().BeEquivalentTo([0, 1, 2]);
            }
        }

        [Test]
        public void TheyAreInAnotherOrderEachTime()
        {
            var photos = Enumerable.Range(0, 40).Select(number => Candidate($"{number}", number / 4)).ToList();
            var random = new Random(1);
            string Next() => string.Join(' ', SampleTaker.InTurnOfDays(photos, [], random).Select(photo => photo.FileName));

            Enumerable.Range(0, 5).Select(_ => Next()).Should().OnlyHaveUniqueItems();
            Enumerable.Range(0, 20).Select(_ => SampleTaker.InTurnOfDays(photos.Take(4), [], random).First().FileName).Distinct().Should().HaveCountGreaterThan(1, "of a day it isn't always the same one");
            Enumerable.Range(0, 20).Select(_ => SampleTaker.InTurnOfDays(photos, [], random).First().Day).Distinct().Should().HaveCountGreaterThan(1, "nor is it always the same day");
        }

        [Test]
        public async Task OthersComeInPlaceOfTheOnesThatCantBeRead()
        {
            // The ones with days of their own come first
            NewLibrary([1, 2, 3, .. Enumerable.Repeat(0, 20)]);
            foreach (var number in new[] { 1, 2 }) File.WriteAllText(Path.Combine(tempFolderPath, "photos", "240517_a", $"{number}.CR3"), "not a RAW");
            File.Delete(Path.Combine(tempFolderPath, "photos", "240517_a", "3.CR3"));

            (await taker.Take(Animals)).Should().Be(10);

            Samples.Photos.Values.Should().HaveCount(10).And.OnlyContain(sample => sample.Day == DateOnly.FromDateTime(Morning));
        }

        // As with the NAS out of reach
        [Test]
        public async Task ItStopsWhenPhotosCantBeRead()
        {
            NewLibrary([.. Enumerable.Range(0, 30)]);
            foreach (var number in Enumerable.Range(1, 30)) File.Delete(Path.Combine(tempFolderPath, "photos", "240517_a", $"{number}.CR3"));

            await FluentActions.Awaiting(() => taker.Take(Animals)).Should().ThrowAsync<InvalidDataException>().WithMessage("<library>/photos/240517_a/*.CR3 can't be read: *");
        }

        // The NAS refuses an opening now and then
        [Test]
        public async Task OneThatsHeldForAMomentIsTakenAllTheSame()
        {
            NewLibrary(0);
            var held = File.Open(Path.Combine(tempFolderPath, "photos", "240517_a", "1.CR3"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var taking = taker.Take(Animals);
            await Task.Delay(300);
            taking.IsCompleted.Should().BeFalse();
            await held.DisposeAsync();

            (await taking).Should().Be(1);
        }

        private string PathOf(string name) => Path.Combine(tempFolderPath, "photos", "240517_a", name);

        [Test]
        public async Task OnePhotoIsTakenWithOrWithoutKeywords()
        {
            foreach (var number in new[] { 1, 2, 3 }) NewFile($"{number}.CR3", number);
            SaveToLibrary("240517_a", Photo("1.CR3", Morning), Photo("2.CR3", Morning, null), Photo("3.CR3", Morning, PhotoGroup.People));

            var id = await taker.Take(PathOf("2.CR3"));
            var idOfAnother = await taker.Take(PathOf("3.CR3"));

            Samples.Photos.Should().HaveCount(2);
            var sample = Samples.Photos[id];
            var small = SmallCopy.Of(new FileInfo(PathOf("2.CR3")));
            sample.Should().Be(new SamplePhoto(small.Id, null, "2.CR3", "<library>/photos/240517_a", "a camera", Morning, sample.Added, small.Id + ".cr3.gz", new PhotoData(1200, 800, null, "a lens", 400, 4, 0.004, 600, "Eye")));
            File.ReadAllBytes(workFolder.Open()!.CopyPathOf(sample)!).Should().Equal(small.Zipped);
            Samples.Photos[idOfAnother].Group.Should().Be(PhotoGroup.People);
        }

        // Not even read, so the next answer about it is saved at once
        [Test]
        public async Task ASampleStaysAsItIs()
        {
            NewLibrary(0);
            await taker.Take(Animals);
            var id = Samples.Photos.Keys.Single();
            var store = workFolder.Open()!;
            store.Add(new CategoryGiven(id, CategoryAnswer.Bird, default));
            var before = File.ReadAllText(store.FilePath);
            File.Delete(PathOf("1.CR3"));

            (await taker.Take(PathOf("1.CR3"))).Should().Be(id);

            File.ReadAllText(store.FilePath).Should().Be(before);
        }

        [Test]
        public async Task OneTakenOutIsPutBack([Values] bool isCopyDeleted, [Values] bool hadAnAnswer)
        {
            NewLibrary(0);
            await taker.Take(Animals);
            var before = Samples.Photos.Values.Single();
            var store = workFolder.Open()!;
            if (hadAnAnswer) store.Add(new CategoryGiven(before.Id, CategoryAnswer.Bird, default));
            store.Add(new CategoryGiven(before.Id, CategoryAnswer.Skip, default));
            if (isCopyDeleted) store.DeleteCopiesOfTakenOut();

            (await taker.Take(PathOf("1.CR3"))).Should().Be(before.Id);

            Samples.Photos.Values.Should().Equal(before);
            Samples.IsUsed(before).Should().BeTrue();
            Samples.Categories.Values.Should().Equal(hadAnAnswer ? [CategoryAnswer.Bird] : []);
            File.Exists(store.CopyPathOf(before)).Should().BeTrue();
        }

        [Test]
        public async Task ThePhotoOfASampleWithAnotherNameIsThatSample()
        {
            NewFile("1.CR3", 1);
            NewFile("2.CR3", 1);
            SaveToLibrary("240517_a", Photo("1.CR3", Morning), Photo("2.CR3", Morning.AddMinutes(1)));
            var id = await taker.Take(PathOf("1.CR3"));
            var before = File.ReadAllText(workFolder.Open()!.FilePath);

            (await taker.Take(PathOf("2.CR3"))).Should().Be(id);

            File.ReadAllText(workFolder.Open()!.FilePath).Should().Be(before);
        }

        [Test]
        public async Task OneThatIsntInTheLibraryCantBeTaken()
        {
            NewLibrary(0);
            NewFile("2.CR3", 2);

            await FluentActions.Awaiting(() => taker.Take(PathOf("2.CR3"))).Should().ThrowAsync<InvalidDataException>().WithMessage("2.CR3 isn't in the photo library any more.");

            Samples.Photos.Should().BeEmpty();
        }

        // As a photo that's twice in the library
        [Test]
        public async Task APictureThatsASampleAlreadyIsntTakenAgain()
        {
            NewFile("1.CR3", 1);
            NewFile("2.CR3", 1);
            SaveToLibrary("240517_a", Photo("1.CR3", Morning));
            await taker.Take(Animals);
            SaveToLibrary("240517_a", Photo("1.CR3", Morning), Photo("2.CR3", Morning.AddMinutes(1)));

            (await taker.Take(Animals)).Should().Be(0);

            Samples.Photos.Values.Select(sample => sample.Name).Should().Equal("1.CR3");
        }

        // Mammals, one a day. As many as this have a file and can be chosen: the rest of the 30 was chosen before, and the 30 there have to be for learning are
        // of days the model has learned from.
        private void NewLibraryToCheckWith(int canChoose)
        {
            foreach (var number in Enumerable.Range(1, canChoose)) NewFile($"{number}.CR3", number);
            SaveToLibrary("240517_a", Enumerable.Range(1, 60).Select(number => Photo($"{number}.CR3", Morning.AddDays(number), PhotoGroup.Animals, "Canon EOS R5m2")).ToArray());
            SaveKeywordList(("A", "Animals", "animal"), ("AB", "Birds", "bird"));
            var store = workFolder.Open()!;
            foreach (var number in Enumerable.Range(canChoose + 1, 60 - canChoose))
            {
                if (number > 30) store.Add(new LearnedShot($"{number}", DateOnly.FromDateTime(Morning.AddDays(number)), null, null));
                else
                {
                    store.Save(new SamplePhoto($"{number}", null, $"{number}.CR3", "<library>/photos/240517_a", "Canon EOS R5m2", Morning.AddDays(number), default, "a.gz"), null);
                    store.Add(new CheckingPhoto($"{number}", default));
                }
            }
        }

        private IReadOnlyList<string> NewlyChosen => Samples.Checking.Values.Where(photo => photo.Chosen != default).Select(photo => Samples.Photos[photo.Sample].Name).ToList();

        [Test]
        public async Task PhotosToCheckTheModelWithAreTakenTenAtATimeUntilThereAreEnough()
        {
            NewLibraryToCheckWith(13);

            (await taker.TakeForChecking()).Should().Be(SampleTaker.MostAtOnce);
            (await taker.TakeForChecking()).Should().Be(3);
            (await taker.TakeForChecking()).Should().Be(0);

            NewlyChosen.Should().BeEquivalentTo(Enumerable.Range(1, 13).Select(number => $"{number}.CR3"));
            var samples = Samples;
            foreach (var photo in samples.Checking.Values.Where(photo => photo.Chosen != default))
            {
                photo.Chosen.Should().BeAfter(DateTime.Now.AddMinutes(-1));
                File.Exists(workFolder.Open()!.CopyPathOf(samples.Photos[photo.Sample])).Should().BeTrue();
            }
        }

        [Test]
        public async Task ASampleAlreadyTakenIsUsedAsItIs()
        {
            NewLibraryToCheckWith(1);
            var id = await taker.Take(PathOf("1.CR3"));
            var before = Samples.Photos[id];
            File.Delete(PathOf("1.CR3"));

            (await taker.TakeForChecking()).Should().Be(1);

            Samples.Photos[id].Should().Be(before);
            NewlyChosen.Should().Equal("1.CR3");
        }

        [Test]
        public async Task OthersComeInPlaceOfTheOnesToCheckWithThatCantBeRead()
        {
            NewLibraryToCheckWith(5);
            foreach (var number in new[] { 1, 2, 3 }) File.WriteAllText(PathOf($"{number}.CR3"), "not a RAW");

            (await taker.TakeForChecking()).Should().Be(2);

            NewlyChosen.Should().BeEquivalentTo("4.CR3", "5.CR3");
        }

        // As with the NAS out of reach halfway: what's been read is kept
        [Test]
        public async Task ItStopsWhenPhotosToCheckWithCantBeRead()
        {
            NewLibraryToCheckWith(5);
            foreach (var number in Enumerable.Range(1, 4)) File.Delete(PathOf($"{number}.CR3"));

            await FluentActions.Awaiting(() => taker.TakeForChecking()).Should().ThrowAsync<InvalidDataException>().WithMessage("<library>/photos/240517_a/*.CR3 can't be read: *");

            NewlyChosen.Should().Equal("5.CR3");
        }

        // As a photo that's twice in the library, or one whose sample was taken out
        [Test]
        public async Task APictureIsChosenOnlyOnce([Values] bool isTakenOut)
        {
            NewLibraryToCheckWith(2);
            File.Copy(PathOf("1.CR3"), PathOf("2.CR3"), true);
            if (isTakenOut)
            {
                var id = await taker.Take(PathOf("1.CR3"));
                workFolder.Open()!.Add(new CategoryGiven(id, CategoryAnswer.Skip, default));
            }

            (await taker.TakeForChecking()).Should().Be(isTakenOut ? 0 : 1);
            (await taker.TakeForChecking()).Should().Be(0);

            NewlyChosen.Should().HaveCount(isTakenOut ? 0 : 1);
        }

        [Test]
        public async Task WithoutALibraryThereAreNoneAndWithoutAWorkFolderItsAnError()
        {
            (await taker.Take(Animals)).Should().Be(0);
            (await taker.TakeForChecking()).Should().Be(0);

            WriteConfigurations($$"""{ "FormatVersion": 1, "Variables": { "library": {{Quoted(tempFolderPath)}} } }""");
            await FluentActions.Awaiting(() => taker.Take(Animals)).Should().ThrowAsync<InvalidDataException>().WithMessage("Choose the work folder*");
        }
    }
}
