using System;
using System.IO;
using System.Linq;
using System.Threading;
using AwesomeAssertions;
using FDR.Tools.Library.Test;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class SampleStoreTest : TuningTestBase
    {
        private string WorkFolderPath => Path.Combine(tempFolderPath, "work");

        private SampleStore NewStore() => new(WorkFolderPath);

        private string[] Lines => File.ReadAllLines(NewStore().FilePath);

        private static EarlierAnswer AnswerOn(string sample, int round) => new(sample, Wizard.Sharpness, JToken.FromObject(SharpnessAnswer.VerySharp), new DateOnly(2024, 5, 17), round, 0.31, null);

        [Test]
        public void AWorkFolderThatIsntThereHasNoSamplesAndIsntMade()
        {
            NewStore().Load().Should().Be(Samples.None);

            Directory.Exists(WorkFolderPath).Should().BeFalse();
        }

        [Test]
        public void ARawIsKeptAsItsSmallCopyAndALine()
        {
            var raw = NewRaw("photos", "photo.CR3");

            var photo = NewStore().AddRaw(raw, SampleCategory.Animal, "<library>/2024");

            photo.Should().Be(new SamplePhoto(SmallCopy.Of(raw).Id, SampleCategory.Animal, "photo.CR3", "<library>/2024", TestCanonAutofocus.R5MarkII, SmallCopy.Of(raw).Taken, photo.Added, photo.Id + ".cr3.gz"));
            photo.Added.Should().BeCloseTo(DateTime.Now, TimeSpan.FromMinutes(1));
            NewStore().Load().Photos.Values.Should().Equal(photo);
            File.ReadAllBytes(Path.Combine(WorkFolderPath, "copies", photo.Copy!)).Should().Equal(SmallCopy.Of(raw).Zipped);
            Directory.GetFiles(Path.Combine(WorkFolderPath, "copies")).Should().ContainSingle();
            Directory.GetFileSystemEntries(Path.Combine(tempFolderPath, "photos")).Should().Equal(raw.FullName);
        }

        [Test]
        public void APhotoIsASampleOnlyOnce()
        {
            var store = NewStore();
            var first = store.AddRaw(NewRaw("photos", "photo.CR3"), SampleCategory.Animal, "photos");
            var copyPath = Path.Combine(store.CopiesFolderPath, first.Copy!);
            File.WriteAllText(copyPath, "as it was");

            store.AddRaw(NewRaw("photos renamed", "renamed.CR3"), SampleCategory.Landscape, "photos renamed").Should().Be(first);

            Lines.Should().ContainSingle();
            File.ReadAllText(copyPath).Should().Be("as it was");
        }

        [Test]
        public void ARawThatCantBeReadLeavesNothing()
        {
            var raw = NewRaw("photos", "photo.CR3");
            File.WriteAllBytes(raw.FullName, new byte[5000]);

            FluentActions.Invoking(() => NewStore().AddRaw(raw, SampleCategory.Animal, null)).Should().Throw<InvalidDataException>();

            Directory.Exists(WorkFolderPath).Should().BeFalse();
        }

        [Test]
        public void APhotoThatsGoneIsKeptByItsPicture()
        {
            var store = NewStore();
            var picture = TestRaws.Jpeg(64, 48);

            var photo = store.AddGone(picture, SampleCategory.Animal, "photo");
            var name = store.AddPicture(picture);

            store.AddGone(picture, SampleCategory.Animal, "photo").Should().Be(photo);
            Lines.Should().ContainSingle();
            photo.Copy.Should().BeNull();
            File.ReadAllBytes(Path.Combine(WorkFolderPath, "pictures", name)).Should().Equal(picture);
            NewStore().Load().Photos.Values.Should().Equal(photo);
        }

        // Each line as the file has it, so a later version reads the older ones
        [Test]
        public void TheLinesAreAsTheyWereSettled()
        {
            var store = NewStore();
            store.AddRaw(NewRaw("photos", "photo.CR3"), SampleCategory.SomethingElse, "<library>/2024");
            store.Add(AnswerOn("a41f", 3));
            store.Add(new EarlierAnswer("a41f", Wizard.Outline, new JArray(new JArray(10, 20), new JArray(30, 20), new JArray(30, 40)), new DateOnly(2024, 5, 18), null, null, "eye.jpg"));
            store.Add(new LearnedShot("240517_001", new DateOnly(2024, 5, 17), "a41f", new CameraEye(100, 200, 30)));
            store.Add(new LearnedShot("240517_002", new DateOnly(2024, 5, 17), null, null));

            var photo = JObject.Parse(Lines[0]);
            photo.Properties().Select(property => property.Name).Should().Equal("type", "id", "category", "name", "folder", "camera", "taken", "added", "copy");
            ((string)photo["type"]!).Should().Be("photo");
            ((string)photo["category"]!).Should().Be("something_else");
            Lines.Skip(1).Should().Equal(
                """{"type":"earlier_answer","sample":"a41f","wizard":"sharpness","value":"very_sharp","answered":"2024-05-17","round":3,"sharpness":0.31}""",
                """{"type":"earlier_answer","sample":"a41f","wizard":"outline","value":[[10,20],[30,20],[30,40]],"answered":"2024-05-18","picture":"eye.jpg"}""",
                """{"type":"learned","name":"240517_001","day":"2024-05-17","sample":"a41f","eye":{"x":100,"y":200,"size":30}}""",
                """{"type":"learned","name":"240517_002","day":"2024-05-17"}""");
        }

        [Test]
        public void ThePhotosAndTheCategoriesOfTheToolAreAsSettled()
        {
            var store = NewStore();
            var photo = new SamplePhoto("a41f", null, "1.CR3", "<library>/2024/RAW", "a camera", new DateTime(2024, 5, 17, 6, 0, 1), new DateTime(2026, 12, 22, 1, 2, 3), "a41f.small.jpg", new PhotoData(8192, 5464, 8, "a lens", 800, 4.5, 0.0005, 600, "Eye"));
            store.Save(photo, [1, 2, 3]);
            store.Add(new CategoryGiven("a41f", CategoryAnswer.OtherAnimal, new DateTime(2026, 12, 22, 1, 2, 4)));
            store.Add(new CategoryGiven("b52e", null, new DateTime(2026, 12, 22, 1, 2, 5)));
            store.Save(new SamplePhoto("b52e", null, "2.CR3", null, null, null, new DateTime(2026, 12, 22, 1, 2, 6), "b52e.jpg") { Group = PhotoGroup.EverythingElse }, null);

            Lines.Should().Equal(
                """{"type":"photo","id":"a41f","name":"1.CR3","folder":"<library>/2024/RAW","camera":"a camera","taken":"2024-05-17T06:00:01","added":"2026-12-22T01:02:03","copy":"a41f.small.jpg","data":{"width":8192,"height":5464,"orientation":8,"lens":"a lens","iso":800,"aperture":4.5,"shutter":0.0005,"focalLength":600.0,"tracked":"Eye"}}""",
                """{"type":"category","sample":"a41f","category":"other_animal","answered":"2026-12-22T01:02:04"}""",
                """{"type":"category","sample":"b52e","answered":"2026-12-22T01:02:05"}""",
                """{"type":"photo","id":"b52e","name":"2.CR3","added":"2026-12-22T01:02:06","copy":"b52e.jpg","group":"everything_else"}""");
            var read = NewStore().Load();
            read.Photos["a41f"].Should().Be(photo);
            read.Photos["b52e"].Group.Should().Be(PhotoGroup.EverythingElse);
            read.Categories.Should().ContainSingle().Which.Value.Should().Be(CategoryAnswer.OtherAnimal);
            read.IsSkipped("a41f").Should().BeFalse();
            File.ReadAllBytes(store.CopyPathOf(photo)!).Should().Equal(1, 2, 3);
        }

        [Test]
        public void ThePhotosToCheckTheModelWithAreAsSettled()
        {
            var store = NewStore();
            store.Add(new CheckingPhoto("a41f", new DateTime(2026, 12, 30, 1, 2, 3)));

            File.ReadAllText(store.FilePath).Trim().Should().Be("""{"type":"chosen_for_checking","sample":"a41f","chosen":"2026-12-30T01:02:03"}""");
            new SampleStore(store.WorkFolderPath).Load().Checking.Should().BeEquivalentTo(store.Load().Checking).And.HaveCount(1);
        }

        [Test]
        public void TheAnswersForCheckingAreAsSettled()
        {
            var store = NewStore();
            var given = new DateTime(2026, 12, 30, 1, 2, 3);
            store.Add(new CheckingAnswers("a41f", new PartPlace(PartSeen.Visible, 10, 20), null, null, null, null, given));
            store.Add(new CheckingAnswers("a41f", new PartPlace(PartSeen.Visible, 10, 20), new PartPlace(PartSeen.NotSure), SharpnessAnswer.VerySharp, true, null, given) { ChangedLater = true });
            store.Add(new CheckingAnswers("b52e", null, null, null, null, WithoutAnimalAnswer.Person, given));
            store.Add(new CheckingAnswers("c63d", null, null, null, null, null, given) { CantTellWhich = true });
            store.Add(new CheckingAnswers("d74c", new PartPlace(PartSeen.Visible, 10, 20), new PartPlace(PartSeen.Visible, 11, 21), null, null, null, given) { OtherEye = new PartPlace(PartSeen.Visible, 12, 22) });
            store.Add(new FoundCorrection("a41f", new FoundByModel(1, new FoundHead(1, 2, 3, 4.5, true), [new FoundEye(5.5, 6, 7)], false), FoundResult.WrongAnimal, null, given));

            File.ReadAllLines(store.FilePath).Should().Equal(
                """{"type":"checking_answers","sample":"a41f","head":{"seen":"visible","x":10,"y":20},"given":"2026-12-30T01:02:03","changedLater":false}""",
                """{"type":"checking_answers","sample":"a41f","head":{"seen":"visible","x":10,"y":20},"eye":{"seen":"not_sure"},"sharpness":"very_sharp","hasOtherAnimals":true,"given":"2026-12-30T01:02:03","changedLater":true}""",
                """{"type":"checking_answers","sample":"b52e","withoutAnimal":"person","given":"2026-12-30T01:02:03","changedLater":false}""",
                """{"type":"checking_answers","sample":"c63d","given":"2026-12-30T01:02:03","cantTellWhich":true,"changedLater":false}""",
                """{"type":"checking_answers","sample":"d74c","head":{"seen":"visible","x":10,"y":20},"eye":{"seen":"visible","x":11,"y":21},"given":"2026-12-30T01:02:03","otherEye":{"seen":"visible","x":12,"y":22},"changedLater":false}""",
                """{"type":"found_correction","sample":"a41f","found":{"modelVersion":1,"head":{"x":1,"y":2,"size":3,"score":4.5,"isClear":true},"eyes":[{"x":5.5,"y":6.0,"score":7.0}],"othersSeen":false},"head":"wrong_animal","given":"2026-12-30T01:02:03"}""");
            var read = new SampleStore(store.WorkFolderPath).Load();
            read.Answers.Should().BeEquivalentTo(store.Load().Answers).And.HaveCount(4);
            read.Answers["d74c"].OtherEye.Should().Be(new PartPlace(PartSeen.Visible, 12, 22));
            read.Answers["c63d"].Should().Be(store.Load().Answers["c63d"]).And.Match<CheckingAnswers>(answers => answers.CantTellWhich && answers.AreAllGiven);
            read.Answers["a41f"].Should().Be(store.Load().Answers["a41f"]).And.Match<CheckingAnswers>(answers => answers.AreAllGiven);
            read.Corrections.Should().BeEquivalentTo(store.Load().Corrections).And.HaveCount(1);
        }

        [Test]
        public void TheEyesToJudgeAreAsSettled()
        {
            var store = NewStore();
            store.Add(new EarlierEye("a41f", 10, 20));
            store.Add(new EyeSharpness("a41f", 10, 20, SharpnessAnswer.CantJudge, new DateTime(2026, 12, 30, 1, 2, 3)));

            File.ReadAllLines(store.FilePath).Should().Equal(
                """{"type":"earlier_eye","sample":"a41f","x":10,"y":20}""",
                """{"type":"eye_sharpness","sample":"a41f","x":10,"y":20,"sharpness":"cant_judge","given":"2026-12-30T01:02:03","round":1}""");
            foreach (var read in new[] { store.Load(), new SampleStore(store.WorkFolderPath).Load() })
            {
                read.EarlierEyes.Values.Should().Equal(new EarlierEye("a41f", 10, 20));
                read.EyeSharpness.Values.SelectMany(words => words.Values).Should().Equal(new EyeSharpness("a41f", 10, 20, SharpnessAnswer.CantJudge, new DateTime(2026, 12, 30, 1, 2, 3)));
            }
        }

        [Test]
        public void TheSizeOfAnEyeIsKeptWithBothItsEnds()
        {
            var store = NewStore();
            var marked = new EyeSize("a41f", 10, 20, new EyeLine(4.5, 16, 7.5, 20), new DateTime(2026, 12, 31, 1, 2, 3));
            var notTold = new EyeSize("b52e", 30, 40, null, new DateTime(2026, 12, 31, 1, 2, 4));
            store.Add(marked);
            store.Add(notTold);

            File.ReadAllLines(store.FilePath).Should().Equal(
                """{"type":"eye_size","sample":"a41f","x":10,"y":20,"longest":{"fromX":4.5,"fromY":16.0,"toX":7.5,"toY":20.0},"given":"2026-12-31T01:02:03"}""",
                """{"type":"eye_size","sample":"b52e","x":30,"y":40,"given":"2026-12-31T01:02:04"}""");
            foreach (var read in new[] { store.Load(), new SampleStore(store.WorkFolderPath).Load() }) read.EyeSizes.Values.Should().BeEquivalentTo([marked, notTold]);
        }

        [Test]
        public void TheWordOnTheOtherAnimalsIsKeptWithTheirBoxes()
        {
            var store = NewStore();
            var correction = new FoundCorrection("a41f", new FoundByModel(1, new FoundHead(1, 2, 3, 4.5, true), [], true), null, null, new DateTime(2026, 12, 30, 1, 2, 3)) { Others = FoundResult.Wrong, OtherBoxes = [new FoundBox(585.1, 20, 3, 4)] };
            store.Add(correction);

            File.ReadAllText(store.FilePath).TrimEnd().Should().EndWith(""","given":"2026-12-30T01:02:03","others":"wrong","otherBoxes":[{"x":585.1,"y":20.0,"width":3.0,"height":4.0}]}""");
            new SampleStore(store.WorkFolderPath).Load().Corrections["a41f"].Should().BeEquivalentTo(correction);
        }

        [Test]
        public void WithTheLastAnswerTakenBackTheUsersWordGoesToo()
        {
            var store = NewStore();
            var answers = new CheckingAnswers("a41f", new PartPlace(PartSeen.Visible, 10, 20), null, null, null, null, default);
            store.Add(new FoundCorrection("a41f", new FoundByModel(1, new FoundHead(1, 2, 3, 4.5, true), [], true), FoundResult.Wrong, null, default));

            store.Add(answers);
            store.Load().Corrections.Should().HaveCount(1);
            store.Add(answers with { Sample = "b52e", Head = null });
            store.Load().Corrections.Should().HaveCount(1, "that was another photo");
            store.Add(answers with { Head = null });
            (store.Load().Corrections.Count, new SampleStore(store.WorkFolderPath).Load().Corrections.Count).Should().Be((0, 0));
        }

        // They were chosen by chance from the whole library, in a trial
        [Test]
        public void TheFirstPhotosChosenForCheckingDontCount()
        {
            var store = NewStore();
            Directory.CreateDirectory(WorkFolderPath);
            File.WriteAllText(store.FilePath, """{"type":"checking","sample":"a41f","isDayApart":false,"chosen":"2026-12-30T01:02:03"}""" + "\n");

            var samples = store.Load();

            (samples.Checking.Count, samples.UnreadableLines).Should().Be((0, 0));
        }

        private static readonly FoundByModel Found = new(1, new FoundHead(400, 300, 120, 3.125, true), [new FoundEye(410.5, 290.2, 2.5)], false);

        [Test]
        public void TheFeedbackIsAsSettled()
        {
            var store = NewStore();
            store.Add(new PhotoFeedback("a41f", new PartFeedback(PartAnswer.Right), new PartFeedback(PartAnswer.Wrong, 422, 281), true, null, Found, new DateTime(2026, 12, 29, 1, 2, 3)));
            store.Add(new PhotoFeedback("b52e", new PartFeedback(PartAnswer.NotVisible), new PartFeedback(PartAnswer.Right, 415, 288), null, null, Found, new DateTime(2026, 12, 29, 1, 2, 4)));
            store.Add(new PhotoFeedback("c63d", null, null, null, WithoutAnimalAnswer.Neither, Found, new DateTime(2026, 12, 29, 1, 2, 5)));
            store.Add(new PhotoFeedback("d74e", null, new PartFeedback(PartAnswer.NotSure), null, null, Found, new DateTime(2026, 12, 29, 1, 2, 6)));
            store.Add(new PhotoFeedback("e85f", new PartFeedback(PartAnswer.WrongAnimal, 900, 700), new PartFeedback(PartAnswer.WrongAnimal, 910, 690), true, null, Found, new DateTime(2026, 12, 29, 1, 2, 7)));

            const string found = "\"found\":" + """{"modelVersion":1,"head":{"x":400,"y":300,"size":120,"score":3.125,"isClear":true},"eyes":[{"x":410.5,"y":290.2,"score":2.5}],"othersSeen":false}""";
            Lines.Should().Equal(
                $$"""{"type":"feedback","sample":"a41f","head":{"answer":"right"},"eye":{"answer":"wrong","x":422,"y":281},"hasOtherAnimals":true,{{found}},"given":"2026-12-29T01:02:03"}""",
                $$"""{"type":"feedback","sample":"b52e","head":{"answer":"not_visible"},"eye":{"answer":"right","x":415,"y":288},{{found}},"given":"2026-12-29T01:02:04"}""",
                $$"""{"type":"feedback","sample":"c63d","withoutAnimal":"neither",{{found}},"given":"2026-12-29T01:02:05"}""",
                $$"""{"type":"feedback","sample":"d74e","eye":{"answer":"not_sure"},{{found}},"given":"2026-12-29T01:02:06"}""",
                $$"""{"type":"feedback","sample":"e85f","head":{"answer":"wrong_animal","x":900,"y":700},"eye":{"answer":"wrong_animal","x":910,"y":690},"hasOtherAnimals":true,{{found}},"given":"2026-12-29T01:02:07"}""");
            NewStore().Load().Feedback.Should().BeEquivalentTo(store.Load().Feedback).And.HaveCount(5);
        }

        [Test]
        public void TheLastFeedbackOnAPhotoCountsUntilItsTakenBack()
        {
            var store = NewStore();
            void Give(PartFeedback? head, PartFeedback? eye, bool? hasOtherAnimals, WithoutAnimalAnswer? withoutAnimal = null) => store.Add(new PhotoFeedback("a41f", head, eye, hasOtherAnimals, withoutAnimal, Found, default));

            Give(new PartFeedback(PartAnswer.Right, 400, 300), null, null);
            Give(null, null, false);
            var feedback = NewStore().Load().Feedback["a41f"];
            (feedback.Head, feedback.HasOtherAnimals).Should().Be((null, false));
            Give(null, new PartFeedback(PartAnswer.NotVisible), null);
            NewStore().Load().Feedback["a41f"].Eye!.Answer.Should().Be(PartAnswer.NotVisible);
            Give(null, null, null, WithoutAnimalAnswer.Person);
            NewStore().Load().Feedback["a41f"].WithoutAnimal.Should().Be(WithoutAnimalAnswer.Person);

            Give(null, null, null);
            NewStore().Load().Feedback.Should().BeEmpty();
        }

        // One of the first ones, the model's place at (400, 300) and (410.5, 290.2)
        [TestCase(PartAnswer.Right, 400, 300, 411, 290, null, null)]
        [TestCase(PartAnswer.Right, 401, 300, 411, 291, 401, 411)]
        [TestCase(PartAnswer.Right, 400, 301, 410, 290, 400, 410)]
        [TestCase(PartAnswer.Wrong, 400, 300, 411, 290, 400, 411)]
        public void ThePlaceOfTheModelIsntOneTheUserClicked(PartAnswer answer, int headX, int headY, int eyeX, int eyeY, int? expectedHeadX, int? expectedEyeX)
        {
            NewStore().Add(new PhotoFeedback("a41f", new PartFeedback(answer, headX, headY), new PartFeedback(answer, eyeX, eyeY), null, null, Found, default));

            var feedback = NewStore().Load().Feedback["a41f"];

            feedback.Head.Should().Be(new PartFeedback(answer, expectedHeadX, expectedHeadX == null ? null : headY));
            feedback.Eye.Should().Be(new PartFeedback(answer, expectedEyeX, expectedEyeX == null ? null : eyeY));
        }

        // A right one only if the user clicked it too
        [TestCase(PartAnswer.Right, 1, 2, true)]
        [TestCase(PartAnswer.Wrong, 1, 2, true)]
        [TestCase(PartAnswer.Wrong, null, 2, false)]
        [TestCase(PartAnswer.Wrong, 1, null, false)]
        [TestCase(PartAnswer.Right, null, null, true)]
        [TestCase(PartAnswer.Right, 1, null, false)]
        [TestCase(PartAnswer.Right, null, 2, false)]
        [TestCase(PartAnswer.Wrong, null, null, true)]
        [TestCase(PartAnswer.NotVisible, null, null, true)]
        [TestCase(PartAnswer.NotVisible, 1, 2, false)]
        [TestCase(PartAnswer.NotVisible, 1, null, false)]
        [TestCase(PartAnswer.NotVisible, null, 2, false)]
        [TestCase(PartAnswer.NotSure, null, null, true)]
        [TestCase(PartAnswer.NotSure, 1, 2, false)]
        [TestCase(PartAnswer.WrongAnimal, 1, 2, true)]
        [TestCase(PartAnswer.WrongAnimal, null, null, false)]
        public void AnAnswerHasThePlaceItNeeds(PartAnswer answer, int? x, int? y, bool isWhole)
        {
            var part = new PartFeedback(answer, x, y);

            part.IsWhole.Should().Be(isWhole);
            new PhotoFeedback("a41f", part, null, null, null, Found, default).IsWhole.Should().Be(isWhole && answer != PartAnswer.NotSure);
            new PhotoFeedback("a41f", null, part, null, null, Found, default).IsWhole.Should().Be(isWhole && answer != PartAnswer.WrongAnimal);
        }

        // Of the wrong animal the eye is told for the right one, or not at all
        [TestCase(PartAnswer.WrongAnimal, null, true)]
        [TestCase(PartAnswer.WrongAnimal, PartAnswer.WrongAnimal, true)]
        [TestCase(PartAnswer.WrongAnimal, PartAnswer.NotVisible, true)]
        [TestCase(PartAnswer.WrongAnimal, PartAnswer.NotSure, true)]
        [TestCase(PartAnswer.WrongAnimal, PartAnswer.Right, false)]
        [TestCase(PartAnswer.WrongAnimal, PartAnswer.Wrong, false)]
        [TestCase(PartAnswer.Right, PartAnswer.WrongAnimal, false)]
        [TestCase(PartAnswer.Wrong, PartAnswer.WrongAnimal, false)]
        [TestCase(PartAnswer.Wrong, PartAnswer.Right, true)]
        public void TheAnswersAreOnTheSameAnimal(PartAnswer head, PartAnswer? eye, bool isWhole)
        {
            static PartFeedback PartOf(PartAnswer answer) => answer is PartAnswer.Wrong or PartAnswer.WrongAnimal ? new PartFeedback(answer, 1, 2) : new PartFeedback(answer);

            new PhotoFeedback("a41f", PartOf(head), eye is { } answer ? PartOf(answer) : null, true, null, Found, default).IsWhole.Should().Be(isWhole);
        }

        [Test]
        public void APhotoWithoutAnAnimalHasNoOtherAnswer()
        {
            var feedback = new PhotoFeedback("a41f", null, null, null, WithoutAnimalAnswer.Person, Found, default);

            feedback.IsWhole.Should().BeTrue();
            (feedback with { Head = new PartFeedback(PartAnswer.Right) }).IsWhole.Should().BeFalse();
            (feedback with { Eye = new PartFeedback(PartAnswer.Right) }).IsWhole.Should().BeFalse();
            (feedback with { HasOtherAnimals = false }).IsWhole.Should().BeFalse();
        }

        [Test]
        public void ACopyReplacedIsDeleted()
        {
            var store = NewStore();
            var photo = new SamplePhoto("a", null, "1.CR3", null, null, null, default, "a.small.jpg");
            store.Save(photo, [1]);

            store.Save(photo with { Copy = "a.cr3.gz" }, [2]);

            Directory.GetFiles(store.CopiesFolderPath).Should().ContainSingle().Which.Should().EndWith("a.cr3.gz");
            store.Save(photo with { Copy = "a.cr3.gz", Name = "2.CR3" }, null);
            File.ReadAllBytes(Path.Combine(store.CopiesFolderPath, "a.cr3.gz")).Should().Equal(2);
        }

        [Test]
        public void ASampleTakenOutCanBePutBackAsItWas()
        {
            var store = NewStore();
            void Answer(string id, CategoryAnswer? answer) => store.Add(new CategoryGiven(id, answer, default));
            Answer("bird", CategoryAnswer.Mammal);
            Answer("bird", CategoryAnswer.Bird);
            NewStore().Load().AnswersBefore.Should().BeEmpty();
            Answer("bird", CategoryAnswer.Skip);
            Answer("bird", CategoryAnswer.Skip);
            Answer("without an answer", CategoryAnswer.Skip);

            var samples = NewStore().Load();
            samples.AnswersBefore.Should().ContainSingle().Which.Should().Be(new System.Collections.Generic.KeyValuePair<string, CategoryAnswer>("bird", CategoryAnswer.Bird));
            (samples.IsSkipped("bird"), samples.IsSkipped("without an answer")).Should().Be((true, true));

            Answer("bird", CategoryAnswer.Bird);
            Answer("without an answer", null);
            samples = NewStore().Load();
            samples.Categories.Should().ContainSingle().Which.Value.Should().Be(CategoryAnswer.Bird);
            (samples.IsSkipped("bird"), samples.IsSkipped("without an answer")).Should().Be((false, false));
        }

        [Test]
        public void OnlyTheCopiesOfTheOnesTakenOutAreDeleted()
        {
            var store = NewStore();
            foreach (var id in new[] { "skipped", "bird", "not checked" }) store.Save(new SamplePhoto(id, null, id, null, null, null, default, id + ".jpg"), [1]);
            store.Save(new SamplePhoto("never kept", null, "never kept", null, null, null, default, null), null);
            foreach (var id in new[] { "skipped", "never kept", "bird" }) store.Add(new CategoryGiven(id, CategoryAnswer.Skip, default));
            store.Add(new CategoryGiven("bird", CategoryAnswer.Bird, default));

            store.DeleteCopiesOfTakenOut();

            Directory.GetFiles(store.CopiesFolderPath).Select(Path.GetFileName).Should().BeEquivalentTo("bird.jpg", "not checked.jpg");
            NewStore().Load().Photos["skipped"].Copy.Should().BeNull();
            NewStore().Load().IsSkipped("skipped").Should().BeTrue();
            var lines = Lines.Length;
            store.DeleteCopiesOfTakenOut();
            Lines.Should().HaveCount(lines);
        }

        [Test]
        public void EachLineIsSavedAtOnceAndReadAsWritten()
        {
            var store = NewStore();
            for (var round = 1; round <= 3; round++)
            {
                store.Add(AnswerOn("a41f", round));

                var read = NewStore().Load();
                read.EarlierAnswers.Should().HaveCount(round);
                read.EarlierAnswers[^1].Should().BeEquivalentTo(AnswerOn("a41f", round), options => options.Excluding(answer => answer.Value));
                read.EarlierAnswers[^1].Value.ToObject<SharpnessAnswer>().Should().Be(SharpnessAnswer.VerySharp);
                store.Load().EarlierAnswers.Should().HaveCount(round);
            }
            var shot = new LearnedShot("240517_001", new DateOnly(2024, 5, 17), "a41f", new CameraEye(100, 200, 30));
            store.Add(shot);
            NewStore().Load().LearnedShots.Should().Equal(shot);
        }

        // As a connection lost in the middle of a write leaves it
        [Test]
        public void ACutOffLastLineCostsOnlyItself()
        {
            var store = NewStore();
            store.Add(AnswerOn("a41f", 1));
            store.Add(AnswerOn("a41f", 2));
            var text = File.ReadAllText(store.FilePath);
            File.WriteAllText(store.FilePath, text[..^20]);

            var cutOff = NewStore();
            var read = cutOff.Load();
            read.EarlierAnswers.Should().ContainSingle();
            read.UnreadableLines.Should().Be(1);

            cutOff.Add(AnswerOn("a41f", 3));

            foreach (var samples in new[] { cutOff.Load(), NewStore().Load() })
            {
                samples.EarlierAnswers.Select(answer => answer.Round).Should().Equal(1, 3);
                samples.UnreadableLines.Should().Be(1);
            }
        }

        [Test]
        public void AWholeLastLineWithoutItsEndCounts()
        {
            var store = NewStore();
            store.Add(AnswerOn("a41f", 1));
            File.WriteAllText(store.FilePath, File.ReadAllText(store.FilePath).TrimEnd('\n'));

            NewStore().Add(AnswerOn("a41f", 2));

            var read = NewStore().Load();
            read.EarlierAnswers.Select(answer => answer.Round).Should().Equal(1, 2);
            read.UnreadableLines.Should().Be(0);
        }

        // Of a newer version of the tool
        [Test]
        public void WhatItDoesntKnowStaysAndDoesntDisturb()
        {
            const string newer = """
                {"type":"something_newer","sample":"a41f"}
                {"sample":"a41f"}
                {"type":"learned","name":"240517_001","day":"2024-05-17","something":{"newer":1}}

                """;
            Directory.CreateDirectory(WorkFolderPath);
            File.WriteAllText(NewStore().FilePath, newer);
            var store = NewStore();

            store.Load().LearnedShots.Should().Equal(new LearnedShot("240517_001", new DateOnly(2024, 5, 17), null, null));
            store.Load().UnreadableLines.Should().Be(0);
            store.Add(AnswerOn("a41f", 1));

            File.ReadAllText(store.FilePath).Should().StartWith(newer);
        }

        [TestCase("[1, 2]")]
        [TestCase("nothing like it")]
        [TestCase("""{"type":"learned","name":"1","day":"2024-05-17"}{"type":"learned","name":"2","day":"2024-05-17"}""")]
        [TestCase("""{"type":"learned","name":"240517_001","day":"some day"}""")]
        public void ALineThatCantBeReadIsCounted(string line)
        {
            Directory.CreateDirectory(WorkFolderPath);
            File.WriteAllText(NewStore().FilePath, line + "\n" + SampleStore.TextOf(AnswerOn("a41f", 1)) + "\n");

            var read = NewStore().Load();

            read.UnreadableLines.Should().Be(1);
            read.EarlierAnswers.Should().ContainSingle();
        }

        [Test]
        public void ALaterLineOfAPhotoCountsOverTheEarlier()
        {
            var photo = NewStore().AddRaw(NewRaw("photos", "photo.CR3"), SampleCategory.Animal, null);
            File.AppendAllText(NewStore().FilePath, SampleStore.TextOf(photo with { Category = SampleCategory.Landscape }) + "\n");

            NewStore().Load().Photos.Values.Should().Equal(photo with { Category = SampleCategory.Landscape });
        }

        [Test]
        public void AnotherProgramsLinesAreSeen()
        {
            var store = NewStore();
            store.Add(AnswerOn("a41f", 1));

            NewStore().Add(AnswerOn("a41f", 2));
            store.Load().EarlierAnswers.Should().HaveCount(2);

            NewStore().Add(AnswerOn("a41f", 3));
            store.Add(AnswerOn("a41f", 4));
            store.Load().EarlierAnswers.Select(answer => answer.Round).Should().Equal(1, 2, 3, 4);
        }

        // As a NAS that hasn't finished the last closing, or a virus scanner, holds it now and then
        [Test]
        public void AFileHeldForAMomentIsWaitedFor()
        {
            var store = NewStore();
            store.Add(AnswerOn("a41f", 1));

            HeldForAMoment(() => store.Add(AnswerOn("a41f", 2)));
            HeldForAMoment(() => NewStore().Load().EarlierAnswers.Should().HaveCount(2));

            void HeldForAMoment(Action action)
            {
                using var held = new FileStream(store.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                using var release = new Timer(_ => held.Dispose(), null, 300, Timeout.Infinite);
                action();
            }
        }

        [Test]
        public void ManyAddedAtTheSameTimeAreAllThere()
        {
            var store = NewStore();
            var raws = Enumerable.Range(0, 12).Select(number => NewRaw("photos", $"{number}.CR3", (byte)(number * 20))).ToList();

            raws.AsParallel().ForAll(raw => store.AddRaw(raw, SampleCategory.Animal, null));

            store.Load().Photos.Should().HaveCount(12);
            NewStore().Load().Photos.Values.Select(photo => photo.Name).Should().BeEquivalentTo(raws.Select(raw => raw.Name));
        }

        [Test]
        public void OnePhotoAddedManyTimesAtTheSameTimeIsOneSample()
        {
            var store = NewStore();
            var raws = Enumerable.Range(0, 12).Select(number => NewRaw("photos", $"{number}.CR3")).ToList();

            raws.AsParallel().WithDegreeOfParallelism(12).Select(raw => store.AddRaw(raw, SampleCategory.Animal, null)).ToHashSet().Should().ContainSingle();

            Lines.Should().ContainSingle();
        }

        [Test]
        public void ASmallCopyThatCantBeWrittenLeavesNoLineAndNoPartOfIt()
        {
            var raw = NewRaw("photos", "photo.CR3");
            var store = NewStore();
            Directory.CreateDirectory(Path.Combine(store.CopiesFolderPath, SmallCopy.Of(raw).Id + ".cr3.gz"));

            var exception = FluentActions.Invoking(() => store.AddRaw(raw, SampleCategory.Animal, null)).Should().Throw<Exception>().Which;

            (exception is IOException or UnauthorizedAccessException).Should().BeTrue();
            File.Exists(store.FilePath).Should().BeFalse();
            Directory.GetFiles(store.CopiesFolderPath).Should().BeEmpty();
        }
    }
}
