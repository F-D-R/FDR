using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using FDR.Tools.Library;
using FDR.Tools.Library.Test;
using NUnit.Framework;
using SixLabors.ImageSharp.PixelFormats;

namespace FDR.Tuning.Test
{
    // On made-up photos and a list of them in the work folder
    public class CategoryWizardTest : TuningTestBase
    {
        private static readonly DateTime Morning = new(2024, 5, 17, 6, 0, 0);
        private static readonly CategoryChoices New = new(PhotoSource.Library, null, null, null, null, null, null, default, PhotoStep.OneMinute, null);
        private static readonly CategoryChoices NotChecked = New with { Source = PhotoSource.NotChecked };
        private static readonly CategoryChoices Checked = New with { Source = PhotoSource.Checked };

        private byte pictures;
        private WorkFolder workFolder = null!;
        private CategoryWizard wizard = null!;

        [SetUp]
        public void NewLibrary()
        {
            pictures = 0;
            WriteConfigurations($$"""
                { "FormatVersion": 1, "Variables": { "library": {{Quoted(tempFolderPath)}} },
                  "Tuning": { "WorkFolder": "<library>/work", "SampleFolders": [{ "Folder": "<library>/photos" }, { "Folder": "<library>/photos/240518_b", "Categories": ["buildings"] }] } }
                """);
            NewFolder("photos");
            wizard = NewWizard();
        }

        private CategoryWizard NewWizard()
        {
            var configService = NewConfigService();
            var settingsFile = new TuningSettingsFile(configService);
            workFolder = new WorkFolder(configService, settingsFile);
            return new CategoryWizard(configService, settingsFile, workFolder, new Random(1));
        }

        private Samples TheSamples => new SampleStore(Path.Combine(tempFolderPath, "work")).Load();

        private string[] Copies => Directory.Exists(Path.Combine(tempFolderPath, "work", "copies")) ? Directory.GetFiles(Path.Combine(tempFolderPath, "work", "copies")).Select(path => Path.GetFileName(path)!).Order().ToArray() : [];

        private int Lines => File.ReadAllLines(Path.Combine(tempFolderPath, "work", SampleStore.FileName)).Length;

        // Each photo of its own colour, and a minute after the one before
        private LibraryPhoto NewPhoto(string folder, string name, DateTime? taken, string camera = "a camera")
        {
            var path = Path.Combine([NewFolder("photos", folder), .. name.Split('/')]);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var red = (byte)(pictures * 5);
            var blue = (byte)(pictures++ / 50 * 50);
            var picture = TestRaws.Jpeg(120, 80, new Rgb24(red, 80, blue));
            File.WriteAllBytes(path, Path.GetExtension(name) switch
            {
                ".CR3" => TestCanonAutofocus.Cr3(picture, TestCanonAutofocus.MakerNote(), TestCanonAutofocus.TimedMetadata(TestCanonAutofocus.Animal, TestCanonAutofocus.Eye, 5000, 3000, 200, 200)),
                ".CR2" => TestRaws.Cr2(picture, TestRaws.Jpeg(16, 12), TestRaws.LosslessJpeg(120, 80)),
                _ => picture
            });
            return new LibraryPhoto(name, 1, default, RawContent.CanRead(name), taken, camera, null, 120, 80, null, null, null, null, null, null);
        }

        private LibraryFolder NewPhotos(string folder, DateTime from, int count, string extension = ".CR2") =>
            Listed(folder, Enumerable.Range(0, count).Select(number => NewPhoto(folder, number.ToString("00") + extension, from.AddMinutes(number))).ToArray());

        private LibraryFolder Listed(string folder, params LibraryPhoto[] photos)
        {
            var listed = new LibraryFolder("<library>/photos/" + folder, default, photos);
            workFolder.OpenLibrary()!.Save(listed);
            return listed;
        }

        private string FileOf(string folder, string name) => Path.Combine([tempFolderPath, "photos", folder, .. name.Split('/')]);

        private static async Task<List<PreparedPhoto?>> PhotosOf(CategoryPage page) => [.. await Task.WhenAll(page.Photos.Select(photo => photo.Prepared))];

        private static async Task<string[]> NamesOf(CategoryPage page) => (await PhotosOf(page)).Select(photo => photo?.Name ?? "none").ToArray();

        private Dictionary<string, (long, DateTime)> ThePhotosFiles => new DirectoryInfo(Path.Combine(tempFolderPath, "photos")).GetFiles("*", SearchOption.AllDirectories).ToDictionary(file => file.FullName, file => (file.Length, file.LastWriteTimeUtc));

        [Test]
        public async Task PagesOfNewPhotosNeverShowOneTwiceAndEndWithTheLibrary([Values] PhotoOrder order)
        {
            var choices = New with { Order = order };
            NewPhotos("240517_a", Morning, 10);
            NewPhotos("240518_b", Morning.AddDays(1), 4);

            var first = wizard.Open(choices);
            var firstPhotos = await PhotosOf(first);
            foreach (var photo in first.Photos) await wizard.Answer(photo, CategoryAnswer.Landscape);
            var second = await wizard.GoOn(choices);
            var secondPhotos = await PhotosOf(second);
            foreach (var photo in second.Photos) await wizard.Answer(photo, CategoryAnswer.Skip);
            var third = await wizard.GoOn(choices);
            var thirdPhotos = await PhotosOf(third);

            (firstPhotos.Count, secondPhotos.Count, thirdPhotos.Count).Should().Be((6, 6, 2));
            firstPhotos.Concat(secondPhotos).Concat(thirdPhotos).Select(photo => photo!.Id).Should().OnlyHaveUniqueItems();
            foreach (var photo in third.Photos) await wizard.Answer(photo, CategoryAnswer.Plants);
            var end = await wizard.GoOn(choices);
            (end.Photos.Count, end.IsEnd).Should().Be((0, false), "nothing is left to start again with");
            TheSamples.Categories.Values.CountBy(category => category).Should().BeEquivalentTo(new Dictionary<CategoryAnswer, int>() { [CategoryAnswer.Landscape] = 6, [CategoryAnswer.Skip] = 6, [CategoryAnswer.Plants] = 2 });
        }

        [Test]
        public async Task AShorterTimeBetweenPhotosFindsMoreOfAShoot()
        {
            Listed("240517_a", Enumerable.Range(0, 4).Select(number => NewPhoto("240517_a", $"{number}.CR2", Morning.AddSeconds(number * 10))).ToArray());
            async Task<string[]> NamesOf(CategoryPage page) => (await PhotosOf(page)).Select(photo => photo!.Name).ToArray();

            var first = wizard.Open(New);
            (await NamesOf(first)).Should().Equal("0.CR2");
            await wizard.Answer(first.Photos[0], CategoryAnswer.Landscape);

            wizard.Open(New with { Step = PhotoStep.FiveMinutes }).Photos.Should().BeEmpty();
            (await NamesOf(wizard.Open(New with { Step = PhotoStep.ThirtySeconds }))).Should().Equal("3.CR2");
            (await NamesOf(wizard.Open(New with { Step = PhotoStep.EachPhoto }))).Should().Equal("1.CR2", "2.CR2", "3.CR2");
        }

        [Test]
        public async Task NewPhotosComeInTheOrderTheyWereTakenAndTheOnesLeftAtTheEnd()
        {
            NewPhotos("240517_a", Morning, 5);
            NewPhotos("240518_b", Morning.AddDays(1), 8);
            async Task<string[]> DaysAndNamesOf(CategoryPage page) => (await PhotosOf(page)).Select(photo => $"{photo!.Taken:dd} {photo.Name[..2]}").ToArray();

            var first = wizard.Open(New);
            (await DaysAndNamesOf(first)).Should().Equal("18 00", "18 01", "18 02", "18 03", "18 04", "18 05");
            foreach (var photo in first.Photos.Skip(2)) await wizard.Answer(photo, CategoryAnswer.Landscape);
            var second = await wizard.GoOn(New);
            (await DaysAndNamesOf(second)).Should().Equal("18 06", "18 07", "17 00", "17 01", "17 02", "17 03");
            foreach (var photo in second.Photos) await wizard.Answer(photo, CategoryAnswer.Landscape);

            (await DaysAndNamesOf(await wizard.GoOn(New))).Should().Equal("18 00", "18 01", "17 04");
            (await DaysAndNamesOf(wizard.Open(New with { Order = PhotoOrder.OldestFirst }))).Should().Equal("17 04", "18 00", "18 01");
        }

        [Test]
        public async Task ThePhotosLeftWithoutAnAnswerComeAgain()
        {
            NewPhotos("240517_a", Morning, 3);

            var first = wizard.Open(New);
            await PhotosOf(first);
            await wizard.Answer(first.Photos[0], CategoryAnswer.Landscape);
            var second = await wizard.GoOn(New);

            second.Should().NotBe(first);
            (await PhotosOf(second)).Select(photo => photo!.Id).Should().BeEquivalentTo((await PhotosOf(first)).Skip(1).Select(photo => photo!.Id));
        }

        [Test]
        public async Task TheSamePageIsShownUntilTheUserGoesOnOrChoosesAnother()
        {
            NewPhotos("240517_a", Morning, 30);

            var first = wizard.Open(New);
            wizard.Open(New with { }).Should().Be(first, "as after a reload");
            wizard.Find(first.Id, 3).Should().Be(first.Photos[3]);
            var other = wizard.Open(New with { Orientation = "Landscape" });
            other.Should().NotBe(first);
            wizard.Find(first.Id, 3).Should().Be(first.Photos[3], "an answer can still be on its way");
            var next = await wizard.GoOn(New with { Orientation = "Landscape" });
            next.Should().NotBe(other);
            wizard.Find(first.Id, 3).Should().BeNull();
            wizard.Find(next.Id, 6).Should().BeNull();
            wizard.Find(next.Id, -1).Should().BeNull();
        }

        [Test]
        public async Task RandomPhotosAreInTheOrderTheyWereTakenOnAPage()
        {
            NewPhotos("240517_a", Morning, 40);
            NewPhotos("240518_b", Morning.AddDays(1), 5);

            var photos = await PhotosOf(wizard.Open(New with { Folder = "_a", Order = PhotoOrder.Random }));

            photos.Should().HaveCount(6).And.OnlyContain(photo => photo!.Folder!.EndsWith("240517_a"));
            photos.Select(photo => photo!.Taken).Should().BeInAscendingOrder();
        }

        [Test]
        public async Task TheMarksOfTheSettingsAreLookedAt()
        {
            NewPhotos("240517_a", Morning, 3);
            NewPhotos("240518_b", Morning.AddDays(1), 2);

            (await PhotosOf(wizard.Open(New with { MostlyShows = SampleCategory.Buildings }))).Should().HaveCount(2).And.OnlyContain(photo => photo!.Folder!.EndsWith("240518_b"));
        }

        [Test]
        public async Task AnotherPhotoComesInPlaceOfOneThatCantBeShown()
        {
            Listed("240517_a", NewPhoto("240517_a", "gone.CR2", Morning), NewPhoto("240517_a", "damaged.CR3", Morning.AddMinutes(1)), NewPhoto("240517_a", "good.CR2", Morning.AddMinutes(2)), NewPhoto("240517_a", "alone.jpg", Morning.AddMinutes(3)), NewPhoto("240517_a", "alone.CR2", Morning.AddMinutes(4)) with { HasJpg = false });
            NewPhotos("240518_b", Morning.AddDays(1), 40);
            File.Delete(FileOf("240517_a", "gone.CR2"));
            File.WriteAllBytes(FileOf("240517_a", "damaged.CR3"), new byte[5000]);

            var names = new List<string>();
            var choices = New with { Order = PhotoOrder.Random };
            var page = wizard.Open(choices);
            for (var number = 0; number < 2; number++)
            {
                names.AddRange(await NamesOf(page));
                page = await wizard.GoOn(choices);
            }

            names.Should().HaveCount(12).And.Contain("good.CR2").And.NotContain(["gone.CR2", "damaged.CR3", "alone.jpg", "alone.CR2", "none"]);
        }

        [Test]
        public async Task ManyPhotosThatCantBeReadAreToldNotSkipped()
        {
            NewPhotos("240517_a", Morning, 30);
            Directory.Delete(FileOf("240517_a", ""), true);

            var page = wizard.Open(New);

            (await FluentActions.Awaiting(() => page.Photos[0].Prepared).Should().ThrowAsync<InvalidDataException>()).WithMessage("<library>/photos/240517_a/*.CR2 can't be read: *");
        }

        // Each try can take long with the NAS out of reach
        [Test]
        public async Task OnlyAFewThatCantBeReadAreTriedForAPlace()
        {
            Listed("240517_a", Enumerable.Range(0, 300).Select(number => LibraryPickerTest.Photo($"{number}.CR2", Morning.AddMinutes(number)) with { HasJpg = true }).ToArray());

            var page = wizard.Open(New);

            await Task.WhenAny(Task.WhenAll(page.Photos.Select(photo => photo.Prepared)), Task.Delay(10000));
            page.Photos.Should().HaveCount(6).And.OnlyContain(photo => photo.Prepared.IsFaulted);
            page.Candidates.Should().HaveCount(6 * 4);
        }

        [Test]
        public async Task OnlyPhotosWhoseTrackingFitsAreShown()
        {
            Listed("240517_a", NewPhoto("240517_a", "RAW/1.CR3", Morning), NewPhoto("240517_a", "RAW/2.CR2", Morning.AddMinutes(1)), NewPhoto("240517_a", "RAW/3.CR2", Morning.AddMinutes(2)));

            (await NamesOf(wizard.Open(New with { IsTracked = true }))).Should().Equal("1.CR3");
            (await NamesOf(wizard.Open(New with { IsTracked = false }))).Where(name => name != "none").Should().BeEquivalentTo("2.CR2", "3.CR2");
            (await NamesOf(wizard.Open(New))).Should().HaveCount(3).And.NotContain("none");
        }

        // As a photo moved, whose time doesn't tell it's the same
        [Test]
        public async Task ASampleUnderAnotherNameIsntOffered()
        {
            Listed("240517_a", NewPhoto("240517_a", "1.CR2", null));
            var page = wizard.Open(New);
            await PhotosOf(page);
            await wizard.Answer(page.Photos[0], CategoryAnswer.Skip);
            Directory.Move(FileOf("240517_a", ""), FileOf("240517_moved", ""));
            Listed("240517_a");
            Listed("240517_moved", new LibraryPhoto("1.CR2", 1, default, true, null, null, null, null, null, null, null, null, null, null, null));

            (await NamesOf(NewWizard().Open(New))).Should().Equal("none");
        }

        [Test]
        public async Task EachAnswerKeepsWhatItNeedsAndNothingIsWrittenAmongThePhotos()
        {
            var photos = new[] { NewPhoto("240517_a", "RAW/1.CR3", Morning), NewPhoto("240517_a", "RAW/2.CR3", Morning.AddMinutes(1)), NewPhoto("240517_a", "RAW/3.CR2", Morning.AddMinutes(2)), NewPhoto("240517_a", "RAW/4.CR2", Morning.AddMinutes(3)) };
            Listed("240517_a", photos);
            var before = ThePhotosFiles;
            var page = wizard.Open(New with { Folder = "240517_a" });
            var ids = (await PhotosOf(page)).Select(photo => photo!.Id).ToArray();

            await wizard.Answer(page.Photos[0], CategoryAnswer.Bird);
            await wizard.Answer(page.Photos[1], CategoryAnswer.Landscape);
            await wizard.Answer(page.Photos[2], CategoryAnswer.Mammal);
            await wizard.Answer(page.Photos[3], CategoryAnswer.Skip);

            Copies.Should().BeEquivalentTo(ids[0] + ".cr3.gz", ids[1] + ".small.jpg", ids[2] + ".jpg");
            var samples = TheSamples;
            samples.Categories.Should().BeEquivalentTo(new Dictionary<string, CategoryAnswer>() { [ids[0]] = CategoryAnswer.Bird, [ids[1]] = CategoryAnswer.Landscape, [ids[2]] = CategoryAnswer.Mammal, [ids[3]] = CategoryAnswer.Skip });
            samples.Photos[ids[0]].Should().BeEquivalentTo(new SamplePhoto(ids[0], null, "1.CR3", "<library>/photos/240517_a/RAW", "a camera", Morning, default, ids[0] + ".cr3.gz", new PhotoData(120, 80, null, null, null, null, null, null, "Eye")), options => options.Excluding(photo => photo.Added));
            samples.Photos[ids[0]].Added.Should().BeCloseTo(DateTime.Now, TimeSpan.FromMinutes(1));
            samples.Photos[ids[3]].Copy.Should().BeNull();
            page.Photos.Select(photo => photo.Answer).Should().Equal(CategoryAnswer.Bird, CategoryAnswer.Landscape, CategoryAnswer.Mammal, CategoryAnswer.Skip);
            ThePhotosFiles.Should().BeEquivalentTo(before);
        }

        [Test]
        public async Task AnAnswerCanBeChanged()
        {
            Listed("240517_a", NewPhoto("240517_a", "RAW/1.CR3", Morning));
            var photo = wizard.Open(New).Photos[0];
            var id = (await photo.Prepared)!.Id;

            await wizard.Answer(photo, CategoryAnswer.Landscape);
            Lines.Should().Be(2, "the photo and its category");
            await wizard.Answer(photo, CategoryAnswer.Landscape);
            Lines.Should().Be(2, "the same answer again is saved already");
            await wizard.Answer(photo, CategoryAnswer.Plants);
            Lines.Should().Be(3);
            Copies.Should().Equal(id + ".small.jpg");
            await wizard.Answer(photo, CategoryAnswer.Bird);
            Copies.Should().Equal(id + ".cr3.gz");
            await wizard.Answer(photo, CategoryAnswer.People);
            Copies.Should().Equal([id + ".cr3.gz"], "more is kept than needed, which does no harm");
            await wizard.Answer(photo, CategoryAnswer.Skip);
            Copies.Should().Equal([id + ".cr3.gz"], "a wrong key can still be put right");

            TheSamples.IsSkipped(id).Should().BeTrue();
            TheSamples.Photos.Should().ContainSingle();
            photo.Answer.Should().Be(CategoryAnswer.Skip);
        }

        [Test]
        public async Task ASkippedPhotoCanBeTakenAfterAll()
        {
            Listed("240517_a", NewPhoto("240517_a", "RAW/1.CR3", Morning));
            var photo = wizard.Open(New).Photos[0];
            await wizard.Answer(photo, CategoryAnswer.Skip);
            Copies.Should().BeEmpty();

            await wizard.Answer(photo, CategoryAnswer.Bird);

            Copies.Should().Equal((await photo.Prepared)!.Id + ".cr3.gz");
            TheSamples.IsSkipped((await photo.Prepared)!.Id).Should().BeFalse();
        }

        [Test]
        public async Task WhatCantBeKeptLeavesNoAnswer()
        {
            Listed("240517_a", NewPhoto("240517_a", "RAW/1.CR3", Morning));
            var photo = wizard.Open(New).Photos[0];
            await photo.Prepared;
            File.Delete(FileOf("240517_a", "RAW/1.CR3"));

            await FluentActions.Awaiting(() => wizard.Answer(photo, CategoryAnswer.Bird)).Should().ThrowAsync<InvalidDataException>();

            TheSamples.Should().Be(Samples.None);
            photo.Answer.Should().BeNull();
            await wizard.Answer(photo, CategoryAnswer.Landscape);
            TheSamples.Categories.Values.Should().Equal(CategoryAnswer.Landscape);
        }

        [Test]
        public async Task AWholePageAnsweredAtOnceIsAllSaved()
        {
            NewPhotos("240517_a", Morning, 6, ".CR3");
            var page = wizard.Open(New);

            await Task.WhenAll(page.Photos.Select(photo => wizard.Answer(photo, CategoryAnswer.Bird)));

            TheSamples.Categories.Should().HaveCount(6);
            Copies.Should().HaveCount(6).And.OnlyContain(name => name.EndsWith(".cr3.gz"));
        }

        // Taken over from before the tool, as they are on their lines
        private void TakeOver(string folder, DateTime from, int count)
        {
            var store = workFolder.Open()!;
            for (var number = 0; number < count; number++)
            {
                NewPhoto(folder, $"RAW/{number:00}.CR3", null);
                var photo = store.AddRaw(new FileInfo(FileOf(folder, $"RAW/{number:00}.CR3")), SampleCategory.Animal, $"<library>/photos/{folder}/RAW");
                store.Save(photo with { Taken = from.AddMinutes(number) }, null);
            }
            store.AddGone(TestRaws.Jpeg(16, 12, new Rgb24(1, 2, (byte)count)), SampleCategory.Animal, "gone " + folder);
        }

        [Test]
        public async Task TheSamplesNotCheckedComeByDaysTheNewestFirst()
        {
            TakeOver("240517_a", Morning, 8);
            TakeOver("240518_b", Morning.AddDays(1), 2);

            var first = wizard.Open(NotChecked);
            (await NamesOf(first)).Should().Equal("00.CR3", "01.CR3");
            (await PhotosOf(first)).Should().OnlyContain(photo => photo!.Folder == "<library>/photos/240518_b/RAW" && photo.Data.Tracked == "Eye" && photo.Data.Iso == 400);
            await wizard.Answer(first.Photos[0], CategoryAnswer.Bird);
            var second = await wizard.GoOn(NotChecked);
            (await NamesOf(second)).Should().Equal(Enumerable.Range(0, 6).Select(number => $"{number:00}.CR3"));
            await Task.WhenAll(second.Photos.Select(photo => wizard.Answer(photo, CategoryAnswer.Mammal)));
            var third = await wizard.GoOn(NotChecked);
            (await NamesOf(third)).Should().Equal("06.CR3", "07.CR3");
            await Task.WhenAll(third.Photos.Select(photo => wizard.Answer(photo, CategoryAnswer.Skip)));
            var left = await wizard.GoOn(NotChecked);
            (await PhotosOf(left)).Should().ContainSingle().Which!.Taken.Should().Be(Morning.AddDays(1).AddMinutes(1), "the one left on the first page");
            await wizard.Answer(left.Photos[0], CategoryAnswer.Bird);

            var end = await wizard.GoOn(NotChecked);
            (end.Photos.Count, end.IsEnd).Should().Be((0, false), "the ones whose photo is gone can't be shown, and there's nothing to start again with");
            var samples = TheSamples;
            samples.Categories.Should().HaveCount(10);
            samples.Photos.Values.Where(photo => photo.Copy != null).Should().HaveCount(10).And.OnlyContain(photo => photo.Category == SampleCategory.Animal && photo.Data != null);
            Copies.Should().HaveCount(10);
        }

        [Test]
        public async Task TheAnswersCanBeLookedThroughAndChanged()
        {
            TakeOver("240517_a", Morning, 4);
            var page = wizard.Open(NotChecked);
            foreach (var (photo, answer) in page.Photos.Zip([CategoryAnswer.Bird, CategoryAnswer.Mammal, CategoryAnswer.Skip])) await wizard.Answer(photo, answer);

            var all = wizard.Open(Checked);
            (await NamesOf(all)).Should().Equal("00.CR3", "01.CR3");
            all.Photos.Select(photo => photo.Answer).Should().Equal(CategoryAnswer.Bird, CategoryAnswer.Mammal);
            (await NamesOf(wizard.Open(Checked with { Answer = CategoryAnswer.Mammal }))).Should().Equal("01.CR3");
            var skipped = wizard.Open(Checked with { Answer = CategoryAnswer.Skip });
            (await NamesOf(skipped)).Should().Equal("02.CR3");
            await wizard.Answer(skipped.Photos[0], CategoryAnswer.Bird);

            (await NamesOf(wizard.Open(Checked with { Answer = CategoryAnswer.Bird }))).Should().Equal("00.CR3", "02.CR3");
        }

        [Test]
        public async Task TheSamplesWithAnAnswerAreShownByTheirFolderToo()
        {
            TakeOver("240517_a", Morning, 8);
            TakeOver("240518_b", Morning.AddDays(1), 2);
            for (var page = wizard.Open(NotChecked); page.Photos.Count > 0; page = await wizard.GoOn(NotChecked))
                foreach (var photo in page.Photos) await wizard.Answer(photo, CategoryAnswer.Bird);
            var choices = Checked with { Folder = "240517_a" };

            var first = wizard.Open(choices);
            wizard.PlaceOf(first).Should().Be((1, 6, 8));
            (await PhotosOf(first)).Should().OnlyContain(photo => photo!.Folder == "<library>/photos/240517_a/RAW");
            var second = await wizard.GoOn(choices);
            (await NamesOf(second)).Should().Equal("06.CR3", "07.CR3");
            (await wizard.GoOn(choices)).IsEnd.Should().BeTrue();
        }

        [Test]
        public async Task TheSamplesWithAnAnswerEndAfterTheLastAndStartAgainFromThere()
        {
            TakeOver("240517_a", Morning, 8);
            (wizard.Open(Checked).Photos.Count, wizard.Open(Checked).IsEnd).Should().Be((0, false), "none has an answer yet");
            for (var page = wizard.Open(NotChecked); page.Photos.Count > 0; page = await wizard.GoOn(NotChecked))
                foreach (var photo in page.Photos) await wizard.Answer(photo, CategoryAnswer.Bird);

            var first = wizard.Open(Checked);
            wizard.PlaceOf(first).Should().Be((1, 6, 8));
            await PhotosOf(first);
            await wizard.Answer(first.Photos[0], CategoryAnswer.Skip);
            wizard.PlaceOf(first).Should().Be((1, 6, 8), "the one skipped is still shown");
            var second = await wizard.GoOn(Checked);
            (await NamesOf(second)).Should().Equal("06.CR3", "07.CR3");
            wizard.PlaceOf(second).Should().Be((6, 7, 7));
            second.IsEnd.Should().BeFalse();
            var end = await wizard.GoOn(Checked);
            (end.Photos.Count, end.IsEnd).Should().Be((0, true));
            wizard.Open(Checked).Should().Be(end);
            var again = await wizard.GoOn(Checked);
            (await NamesOf(again)).Should().Equal("01.CR3", "02.CR3", "03.CR3", "04.CR3", "05.CR3", "06.CR3");
            wizard.PlaceOf(again).Should().Be((1, 6, 7));
        }

        [Test]
        public async Task ACopyThatCantBeReadIsTold()
        {
            TakeOver("240517_a", Morning, 2);
            File.Delete(Directory.GetFiles(Path.Combine(tempFolderPath, "work", "copies"))[0]);

            var page = wizard.Open(NotChecked);

            var tasks = page.Photos.Select(photo => photo.Prepared).ToArray();
            await Task.WhenAny(Task.WhenAll(tasks), Task.Delay(10000));
            tasks.Count(task => task.IsCompletedSuccessfully).Should().Be(1);
            tasks.Single(task => task.IsFaulted).Exception!.InnerException.Should().BeOfType<InvalidDataException>().Which.Message.Should().StartWith("The copy of 0");
        }

        [Test]
        public void WithoutAWorkFolderItIsTold()
        {
            WriteConfigurations("""{ "FormatVersion": 1 }""");

            FluentActions.Invoking(() => NewWizard().Open(New)).Should().Throw<InvalidDataException>().WithMessage("*Settings page*");
        }
    }
}
