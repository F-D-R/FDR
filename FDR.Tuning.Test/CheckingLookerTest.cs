using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using FDR.Tools.Library;
using FDR.Tools.Library.Test;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace FDR.Tuning.Test
{
    public class CheckingLookerTest : TuningTestBase
    {
        private static readonly DateTime Morning = new(2024, 5, 17, 6, 12, 34);

        private WorkFolder workFolder = null!;
        private ModelSource model = null!;
        private CheckingLooker looker = null!;

        private string ModelFolder => Path.Combine(tempFolderPath, "Model");

        [SetUp]
        public void NewLooker()
        {
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);
            WriteConfigurations($$"""{ "FormatVersion": 1, "Variables": { "library": {{Quoted(tempFolderPath)}} }, "RateSettings": { "AiModel": { "Folder": {{Quoted(ModelFolder)}} } }, "Tuning": { "WorkFolder": "<library>/work" } }""");
            var configService = NewConfigService();
            workFolder = new WorkFolder(configService, new TuningSettingsFile(configService));
            model = new ModelSource(configService, TestPlatform, null);
            looker = new CheckingLooker(workFolder, model) { AwakeUntilTheNext = TimeSpan.Zero };
        }

        [TearDown]
        public void CloseTheModel() => model.Dispose();

        private SampleStore Store => workFolder.Open()!;

        // The first is the newest
        private SamplePhoto AddChosen(int number, bool isAnswered = true) => AddChosen(number, isAnswered, NewRaw("photos", $"{number}.CR3", (byte)(number * 8)));

        private SamplePhoto AddChosen(int number, bool isAnswered, FileInfo raw)
        {
            var small = SmallCopy.Of(raw);
            var photo = new SamplePhoto(small.Id, null, $"{number}.CR3", "<library>/photos", small.Camera, Morning.AddDays(-number), default, small.Id + ".cr3.gz");
            Store.Save(photo, small.Zipped);
            Store.Add(new CheckingPhoto(photo.Id, default));
            var notVisible = new PartPlace(PartSeen.NotVisible);
            if (isAnswered) Store.Add(new CheckingAnswers(photo.Id, notVisible, notVisible, null, false, null, default));
            return photo;
        }

        private Task<(int Looked, int Missing)> LookAtMore() => looker.LookAtMore(CancellationToken.None);

        [Test]
        public async Task AFewAreLookedAtAtOnceUntilNoneIsLeft()
        {
            var photos = Enumerable.Range(1, 7).Select(number => AddChosen(number)).ToList();
            AddChosen(8, false);

            (await LookAtMore()).Should().Be((5, 2));
            Store.Found.Load(model.InstalledVersion).Keys.Should().BeEquivalentTo(photos.Take(5).Select(photo => photo.Id));
            (await LookAtMore()).Should().Be((2, 0));
            (await LookAtMore()).Should().Be((0, 0));

            var found = Store.Found.Load(model.InstalledVersion);
            found.Keys.Should().BeEquivalentTo(photos.Select(photo => photo.Id));
            var copy = new FileParts(SmallCopy.Unzip(Store.CopyPathOf(photos[3])!));
            var expected = await model.Look(session => PhotoFindings.Of(session, copy, "4.CR3"), CancellationToken.None);
            expected.Found.Should().NotBeNull();
            found[photos[3].Id].Should().BeEquivalentTo(KeptFindings.Of(photos[3].Id, model.InstalledVersion, expected));
        }

        // Both kinds of looks can take many minutes, in which the user does nothing at the computer
        [TestCase(false)]
        [TestCase(true)]
        public async Task TheComputerStaysAwakeWhileTheModelLooks(bool forTheSizes)
        {
            if (!OperatingSystem.IsWindows()) Assert.Ignore("Only Windows is kept awake; elsewhere there's nothing to hold");
            Judge(AddChosen(1), SharpnessAnswer.Soft);
            var before = KeepAwake.Held;
            using var isBusy = new ManualResetEventSlim();
            using var isFree = new ManualResetEventSlim();
            var other = Task.Run(() => model.Look(_ => { isBusy.Set(); return isFree.Wait(10000); }, CancellationToken.None));
            isBusy.Wait(10000).Should().BeTrue();

            var looking = forTheSizes ? looker.LookForMoreSizes(CancellationToken.None) : LookAtMore();
            var held = KeepAwake.Held;
            isFree.Set();
            await other;

            (await looking).Should().Be((1, 0));
            held.Should().Be(before + 1);
            KeepAwake.Held.Should().Be(before);
        }

        // The page asks for the next ones by itself, a moment later
        [Test]
        public async Task TheComputerStaysAwakeUntilTheNextOnesToo()
        {
            if (!OperatingSystem.IsWindows()) Assert.Ignore("Only Windows is kept awake; elsewhere there's nothing to hold");
            foreach (var number in Enumerable.Range(1, 6)) AddChosen(number);
            var before = KeepAwake.Held;
            looker = new CheckingLooker(workFolder, model) { AwakeUntilTheNext = TimeSpan.FromSeconds(1) };

            (await LookAtMore()).Should().Be((5, 1));
            KeepAwake.Held.Should().Be(before + 1);
            SpinWait.SpinUntil(() => KeepAwake.Held == before, 10000).Should().BeTrue();

            (await LookAtMore()).Should().Be((1, 0));
            KeepAwake.Held.Should().Be(before, "none is left");
        }

        // With an animal on it, on which the camera focused
        private FileInfo RawOfAnAnimal(params (Rectangle Place, Rgb24 Colour)[] more)
        {
            using var picture = TestAnimals.Picture(true, false, more);
            using var stream = new MemoryStream();
            picture.Mutate(context => context.Rotate(RotateMode.Rotate180));
            picture.SaveAsJpeg(stream);
            var path = Path.Combine(NewFolder("photos"), "animal.CR3");
            File.WriteAllBytes(path, TestCanonAutofocus.Cr3(stream.ToArray(), TestCanonAutofocus.MakerNote(), TestCanonAutofocus.TimedMetadata(TestCanonAutofocus.Animal, TestCanonAutofocus.Eye, TestCanonAutofocus.ImageWidth / 2, TestCanonAutofocus.ImageHeight / 2, 400, 300)));
            return new FileInfo(path);
        }

        private void Judge(SamplePhoto photo, SharpnessAnswer word)
        {
            Store.Add(new EarlierEye(photo.Id, 5, 6));
            Store.Add(new EyeSharpness(photo.Id, 5, 6, word, default));
        }

        [Test]
        public async Task TheSizesAreLookedForWhereAnEyeWasJudged()
        {
            var photos = Enumerable.Range(1, 9).Select(number => number == 3 ? AddChosen(number, false, RawOfAnAnimal()) : AddChosen(number, false)).ToList();
            foreach (var photo in photos.Take(7)) Judge(photo, SharpnessAnswer.Soft);
            Judge(photos[7], SharpnessAnswer.CantJudge);
            CheckingLooker.WithoutSizeOf(Store, model.InstalledVersion).Should().BeEquivalentTo(photos.Take(7));

            (await looker.LookForMoreSizes(CancellationToken.None)).Should().Be((5, 2));
            (await looker.LookForMoreSizes(CancellationToken.None)).Should().Be((2, 0));
            (await looker.LookForMoreSizes(CancellationToken.None)).Should().Be((0, 0));

            var found = Store.Found.Load(model.InstalledVersion);
            found.Keys.Should().BeEquivalentTo(photos.Take(7).Select(photo => photo.Id));
            found.Values.Should().OnlyContain(one => one.Found != null && one.HasSize);
            found[photos[2].Id].AnimalSize.Should().BeGreaterThan(200);
            found[photos[0].Id].AnimalSize.Should().Be(0, "there's no animal on it");
        }

        // The model finds another head here, and what was found when the user answered the questions has to stay
        [Test]
        public async Task OnlyTheSizeIsAddedToWhatWasKeptBefore()
        {
            var photo = AddChosen(1, true, RawOfAnAnimal());
            Judge(photo, SharpnessAnswer.Soft);
            var kept = new KeptFindings(photo.Id, 1, Measuring.Version, new FoundByModel(1, new FoundHead(7, 8, 9, 4.2, true), [new FoundEye(5, 6, 3.1)], true), new FoundBox(5, 6, 128, 128), [new FoundBox(1, 2, 3, 4)]);
            Store.Found.Add(kept);

            (await looker.LookForMoreSizes(CancellationToken.None)).Should().Be((1, 0));

            var now = Store.Found.Load(1)[photo.Id];
            now.AnimalSize.Should().BeGreaterThan(200);
            (now with { AnimalSize = null }).Should().BeEquivalentTo(kept);
        }

        // It has no size then, and isn't asked for again and again
        [Test]
        public void WhereNothingWasFoundNoSizeIsMissing()
        {
            var photo = AddChosen(1);
            Judge(photo, SharpnessAnswer.Soft);
            Store.Found.Add(new KeptFindings(photo.Id, 1, Measuring.Version, null, null, []));

            CheckingLooker.WithoutSizeOf(Store, 1).Should().BeEmpty();
        }

        // Its copy has no place the camera focused at, so nothing is found now, though something was before
        [Test]
        public async Task ASizeThatCantBeFoundIsKeptAsNotKnown()
        {
            var path = Path.Combine(NewFolder("photos"), "1.CR3");
            File.WriteAllBytes(path, TestRaws.Cr3(TestRaws.Jpeg(90, 60), 1));
            var photo = AddChosen(1, true, new FileInfo(path));
            Judge(photo, SharpnessAnswer.Soft);
            Store.Found.Add(new KeptFindings(photo.Id, 1, Measuring.Version, new FoundByModel(1, new FoundHead(7, 8, 9, 4.2, true), [], false), null, []));

            (await looker.LookForMoreSizes(CancellationToken.None)).Should().Be((1, 0));

            Store.Found.Load(1)[photo.Id].AnimalSize.Should().Be(0);
        }

        // The eye of the made-up animal is 40 pixels large, and its photo was taken upside down. It's all burnt out, so only the spot beside it has edges that
        // count.
        [Test]
        public async Task TheEyesAreFoundWhereOneWasJudged()
        {
            var beside = (new Rectangle(TestAnimals.Eye.Right + 8, TestAnimals.Eye.Top, 8, 40), new Rgb24(255, 0, 0));
            var photos = Enumerable.Range(1, 8).Select(number => number == 3 ? AddChosen(number, false, RawOfAnAnimal(beside)) : AddChosen(number, false)).ToList();
            foreach (var photo in photos.Take(7)) Judge(photo, SharpnessAnswer.Soft);
            CheckingLooker.WithoutEyeOf(Store, model.InstalledVersion).Should().BeEquivalentTo(photos.Take(7));

            (await looker.FindMoreEyes(CancellationToken.None)).Should().Be((5, 2));
            (await looker.FindMoreEyes(CancellationToken.None)).Should().Be((2, 0));
            (await looker.FindMoreEyes(CancellationToken.None)).Should().Be((0, 0));

            var found = Store.FoundEyes.Load(model.InstalledVersion);
            found.Keys.Should().BeEquivalentTo(photos.Take(7).Select(photo => photo.Id));
            var (area, sharpness) = (found[photos[2].Id].Area!, found[photos[2].Id].Sharpness!);
            var middle = TestAnimals.Eye.Location + TestAnimals.Eye.Size / 2;
            area.Contains(middle.X, middle.Y).Should().BeTrue();
            sharpness.Should().HaveCount(11).And.BeInAscendingOrder(at => at.StrongEdges).And.OnlyContain(at => at.Steepness != null == at.StrongEdges >= 3);
            sharpness[10].StrongEdges.Should().BeInRange(20, 999);
            (area.Width, area.Height).Should().Match<(int Width, int Height)>(size => size.Width >= 28 && size.Width <= 56 && size.Height >= 28 && size.Height <= 56);
            (sharpness[0].CentreX, sharpness[0].CentreY).Should().Be((TestAnimals.Width - area.Left - area.Width / 2, TestAnimals.Height - area.Top - area.Height / 2), "it's measured as the camera wrote it");
        }

        // From the place the head was found at when the user answered the questions
        [Test]
        public async Task TheEyeIsLookedForAtTheHeadThatWasKept()
        {
            var photo = AddChosen(1, true, RawOfAnAnimal());
            Judge(photo, SharpnessAnswer.Soft);
            Store.Found.Add(new KeptFindings(photo.Id, 1, Measuring.Version, new FoundByModel(1, new FoundHead(450, 700, 9, 4.2, true), [], false), null, []));

            (await looker.FindMoreEyes(CancellationToken.None)).Should().Be((1, 0));

            var area = Store.FoundEyes.Load(1)[photo.Id].Area!;
            (area.Left + area.Width / 2, area.Top + area.Height / 2).Should().Match<(int X, int Y)>(at => Math.Abs(at.X - 450) <= 200 && Math.Abs(at.Y - 700) <= 200);
            File.ReadAllLines(Store.Found.FilePath).Should().ContainSingle();
        }

        // And isn't looked for again and again
        [Test]
        public async Task WithoutAHeadThereIsNoEye()
        {
            var photo = AddChosen(1);
            Judge(photo, SharpnessAnswer.Soft);
            Store.Found.Add(new KeptFindings(photo.Id, 1, Measuring.Version, null, null, []));

            (await looker.FindMoreEyes(CancellationToken.None)).Should().Be((1, 0));

            Store.FoundEyes.Load(1)[photo.Id].Should().Be(new FoundEyeArea(photo.Id, 1, FoundEyeArea.Version, null, null));
            CheckingLooker.WithoutEyeOf(Store, 1).Should().BeEmpty();
        }

        [Test]
        public void AnEyeFoundByAnotherVersionIsLookedForAgain()
        {
            var photo = AddChosen(1);
            Judge(photo, SharpnessAnswer.Soft);
            Store.FoundEyes.Add(new FoundEyeArea(photo.Id, 1, FoundEyeArea.Version, null, null));
            Store.FoundEyes.Add(new FoundEyeArea(photo.Id, 2, FoundEyeArea.Version - 1, null, null));

            CheckingLooker.WithoutEyeOf(Store, 1).Should().BeEmpty();
            CheckingLooker.WithoutEyeOf(Store, 2).Should().ContainSingle();
        }

        [Test]
        public void AnEyeNotMeasuredAtEachDistanceIsLookedForAgain()
        {
            var photo = AddChosen(1);
            Judge(photo, SharpnessAnswer.Soft);
            var sharpness = Enumerable.Repeat(new SharpnessMeasure(1, 2, 0.3, 40), 11).ToList();
            var area = new EyeArea(1, 2, ["#"], 3, false);
            var folder = Path.GetDirectoryName(Store.FoundEyes.FilePath)!;

            foreach (var kept in new[] { null, sharpness[1..] }) Store.FoundEyes.Add(new FoundEyeArea(photo.Id, 1, FoundEyeArea.Version, area, kept));
            new FoundEyeAreaStore(folder).Load(1).Should().BeEmpty();

            Store.FoundEyes.Add(new FoundEyeArea(photo.Id, 1, FoundEyeArea.Version, area, sharpness));
            new FoundEyeAreaStore(folder).Load(1).Should().ContainKey(photo.Id).WhoseValue.Sharpness.Should().Equal(sharpness);
        }

        // The rest are looked at all the same, and it's told only when nothing else is left
        [Test]
        public async Task ACopyThatCantBeReadIsPassedOver()
        {
            var photos = Enumerable.Range(1, 3).Select(number => AddChosen(number)).ToList();
            File.WriteAllText(Store.CopyPathOf(photos[0])!, "not a copy");
            File.Delete(Store.CopyPathOf(photos[1])!);

            (await LookAtMore()).Should().Be((1, 2));
            (await FluentActions.Awaiting(LookAtMore).Should().ThrowAsync<InvalidDataException>()).WithMessage("The copy of 1.CR3 can't be looked at: *");
        }

        [Test]
        public async Task WhatWasFoundIsKeptOnce()
        {
            var photo = AddChosen(1);

            var first = await looker.Look(Store, photo, CancellationToken.None);
            (await looker.Look(Store, photo, CancellationToken.None)).Should().BeEquivalentTo(first);

            File.ReadAllLines(Store.Found.FilePath).Should().ContainSingle();
        }

        // The model would never find this one here
        [Test]
        public async Task WhatWasKeptIsShownUntilThereIsAnotherVersion()
        {
            var photo = AddChosen(1);
            var kept = new KeptFindings(photo.Id, 1, Measuring.Version, new FoundByModel(1, new FoundHead(7, 8, 9, 4.2, true), [new FoundEye(5, 6, 3.1)], true), new FoundBox(5, 6, 128, 128), [new FoundBox(1, 2, 3, 4)]);
            Store.Found.Add(kept);

            var shown = await looker.Look(Store, photo, CancellationToken.None);
            KeptFindings.Of(photo.Id, 1, shown).Should().BeEquivalentTo(kept);
            shown.About.Should().Equal("The camera tracked the eye of an animal", "Head 4.2, clear", "Eye 3.1", "Maybe other animals");

            var descriptionPath = Path.Combine(ModelFolder, AiModel.DescriptionFileName);
            File.WriteAllText(descriptionPath, new JObject(JObject.Parse(File.ReadAllText(descriptionPath))) { ["Version"] = 2 }.ToString());
            var anew = await looker.Look(Store, photo, CancellationToken.None);
            anew.Found!.ModelVersion.Should().Be(2);
            anew.Found.Head.Should().NotBe(kept.Found!.Head);
            Store.Found.Load(2).Keys.Should().Equal(photo.Id);
            Store.Found.Load(1)[photo.Id].Should().BeEquivalentTo(kept, "the older version's stays");
        }

        [Test]
        public async Task WithoutTheModelItsTold()
        {
            AddChosen(1);
            Directory.Delete(ModelFolder, true);

            (await FluentActions.Awaiting(LookAtMore).Should().ThrowAsync<InvalidDataException>()).WithMessage("The AI model isn't installed in *");
        }

        [Test]
        public async Task WithoutAWorkFolderThereIsNothingToLookAt()
        {
            WriteConfigurations("""{ "FormatVersion": 1 }""");

            (await LookAtMore()).Should().Be((0, 0));
        }
    }
}
