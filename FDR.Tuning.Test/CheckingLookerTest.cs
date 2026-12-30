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
            looker = new CheckingLooker(workFolder, model);
        }

        [TearDown]
        public void CloseTheModel() => model.Dispose();

        private SampleStore Store => workFolder.Open()!;

        // The first is the newest
        private SamplePhoto AddChosen(int number, bool isAnswered = true)
        {
            var small = SmallCopy.Of(NewRaw("photos", $"{number}.CR3", (byte)(number * 8)));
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
