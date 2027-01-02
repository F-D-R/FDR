using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using AwesomeAssertions;
using Microsoft.ML.OnnxRuntime;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using static FDR.Tools.Library.Test.TestCanonAutofocus;
using Point = FDR.Tools.Library.Test.TestCanonAutofocus.Point;

namespace FDR.Tools.Library.Test
{
    // Measure with an AI model installed, the tests' tiny one, on photos of a made-up animal whose camera focused on its red body, where
    // there's no edge: only the eye the model finds gives them a sharpness
    public class MeasureAiModelTest : TempFolderTestBase
    {
        private const int Width = TestAnimals.Width;
        private const int Height = TestAnimals.Height;

        private string PhotosPath => Path.Combine(tempFolderPath, "Photos");
        private string ModelFolder => Path.Combine(tempFolderPath, "Model");

        // The photos "eye", with a clear head, and "nohead", the body only, taken at once, their RAWs in the RAW folder; the camera's picture as
        // large as its AF info says, unless it's to be a small preview's
        private void WritePhotos(ushort imageWidth = Width, ushort imageHeight = Height)
        {
            WritePhoto("eye", TestAnimals.Picture(), imageWidth, imageHeight);
            WritePhoto("nohead", TestAnimals.Picture(false), imageWidth, imageHeight);
        }

        private RecordingReporter Run(bool use = true, string? modelFolder = null, Action<RateSettings>? change = null, GraphicsCards? graphicsCards = null, Action<RecordingReporter>? prepare = null, CancellationToken token = default, bool measureAgain = false)
        {
            var settings = new RateSettings();
            (settings.AiModel.Use, settings.AiModel.Folder) = (use, modelFolder ?? ModelFolder);
            change?.Invoke(settings);
            reporter = new RecordingReporter();
            prepare?.Invoke(reporter);
            new Measure(reporter, TestPlatform, new JpgAndRawFolders("", "RAW"), settings) { GraphicsCards = graphicsCards ?? TestGraphicsCards.None }.MeasureFolder(new DirectoryInfo(PhotosPath), measureAgain, token);
            return reporter;
        }

        private Dictionary<string, MeasuredPhoto> Measured() => MeasurementsFile.Read(new DirectoryInfo(PhotosPath))!.ToDictionary(photo => Path.GetFileNameWithoutExtension(photo.File));

        private string Counts(string counts) => $"Measurements of the 2 photos in {PhotosPath}: {counts}";
        private string EyesLine => $"Eyes the AI model found in {PhotosPath}: 1; no clear head in 1";
        private string BestAtTheEye => $"Levels of the 2 photos in {PhotosPath}: 1 Trash (1 of them without a head in a burst that shows one), 1 Best";
        private string ModelLine(string runsOn) => $"AI model: version 1, in {ModelFolder}, running on {runsOn}";
        private string NoneSharp => $"Levels of the 2 photos in {PhotosPath}: 2 without a level (2 too few clear edges)";

        // The camera focused in the middle
        private void WritePhoto(string name, Image<Rgb24> picture, ushort imageWidth = Width, ushort imageHeight = Height)
        {
            Directory.CreateDirectory(Path.Combine(PhotosPath, "RAW"));
            var inTheMiddle = MakerNote(Servo, AutofocusInfo(imageWidth, imageHeight, FlexibleZoneThree, 1053, 1, new Point(0, 0, 100, 100, true, true)));
            File.WriteAllBytes(Path.Combine(PhotosPath, name + ".jpg"), TestRaws.Jpeg(16, 12));
            File.WriteAllBytes(Path.Combine(PhotosPath, "RAW", name + ".cr3"), Cr3(TestPictures.Jpeg(picture), inTheMiddle, TimedMetadata(Animal, Nothing, 0, 0, 0, 0)));
            picture.Dispose();
        }

        private void TakeThreeSecondsLater(string name)
        {
            var path = Path.Combine(PhotosPath, "RAW", name + ".cr3");
            File.WriteAllBytes(path, Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(File.ReadAllBytes(path)).Replace(TestRaws.DateTaken, "2024:05:17 06:12:37", StringComparison.Ordinal)));
        }

        private string DetailsOf(string name, string how) => reporter.Of(MessageType.Verbose).Single(line => line.StartsWith($"Measures of {Path.Combine(PhotosPath, name + ".jpg")}, {how}: ", StringComparison.Ordinal));

        // The photo with a clear head at its eye, the other, of the same burst, Trash, both with what the model found, the Excel list and
        // the details telling it
        [Test]
        public void APhotoWithAClearHeadIsJudgedAtTheEyeFoundTheOtherOfItsBurstIsTrash()
        {
            WritePhotos();
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);

            Run(true, null, settings => settings.ExcelList.Write = true);

            reporter.Of(MessageType.Status).Should().Contain(ModelLine("the processor, as this computer has no separate graphics card")).And.Contain("Measuring done: 2 photos in 1 folder");
            reporter.Of(MessageType.Warning).Should().BeEmpty();
            reporter.Of(MessageType.Info).Should().ContainInOrder(Counts("2 measured"), $"AF places of the 2 photos in {PhotosPath}: the AF points in focus in 2", EyesLine,
                $"Photos with too few clear edges for a sharpness value: 1 in {PhotosPath}").And.Contain(BestAtTheEye);
            var measured = Measured();
            measured.Values.Select(photo => photo.Model).Should().Equal("1", "1");
            var animal = measured["eye"].Measures.Animal!;
            (animal.HeadScore, animal.Eye.Score, measured["eye"].Measures.Sharpness!.Steepness).Should().Be((3.79, 2.93, null));
            measured["nohead"].Measures.Animal!.HeadScore.Should().BeLessThan(0);
            var outline = animal.Outline!;
            var eye = outline.Sharpness;
            var measuredValue = Levels.ThousandthsOf(eye.Steepness!.Value);
            var correction = EyeSize.CorrectionOf(outline.Size, measured["eye"].Measures.Height, 25);
            correction.Should().BeNegative("the eye is small");
            var corrected = measuredValue + correction;
            DetailsOf("eye", "measured").Should().Contain($": sharpness {measuredValue}, corrected to {corrected} for the eye's size, in the outline of the eye the AI model found, about {outline.Size:0} pixels large, and 50% of its radius around it, centred at {eye.CentreX}, {eye.CentreY}; brightness {animal.Eye.Light.Median:0} of 255 there; "
                + $"the AI model's head at {animal.HeadX}, {animal.HeadY}, about {animal.HeadSize} pixels large, scores 3.79, the eye 2.93; the whole animal about {animal.BodySize} pixels large; ");
            DetailsOf("nohead", "measured").Should().Contain(": too few clear edges for a sharpness value at the AF points in focus ").And.Contain("; the AI model's best guess of a head, not clear enough, at ").And.Contain("; the photo searched for other heads: none found; ");
            reporter.Of(MessageType.Verbose).Should().ContainSingle(line => line.Contains($"sharpness {corrected} at the eye the AI model found, {measuredValue} before the correction for the eye's size, very sharp from 340"));
            MeasurementsWorkbookTest.RowsOf(File.ReadAllBytes(Path.Combine(PhotosPath, "Photos_measurements.xlsx")))[1..].Should().Equal($"eye;the eye the AI model found;;{corrected};1;;{(int)Level.Best};Best;", $"nohead;no clear head;;;1;;{(int)Level.Trash};Trash;");
            reporter.Of(MessageType.Verbose).Should().Contain($"Level of {Path.Combine(PhotosPath, "nohead.jpg")}: Trash, pose 1 (no clear head, though another photo of its burst shows one)");
        }

        // Taken a while after the other, the photo without a head is judged at its AF place, without measuring it again
        [Test]
        public void APhotoWithoutAHeadInNoBurstThatShowsOneIsJudgedAtItsAutofocusPlace()
        {
            WritePhotos();
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);
            Run();
            var folder = new DirectoryInfo(PhotosPath);
            MeasurementsFile.Write(folder, MeasurementsFile.Read(folder)!.Select(photo => photo.File == "nohead.cr3" ? photo with { Measures = photo.Measures with { Taken = photo.Measures.Taken!.Value.AddSeconds(3) } } : photo));

            Run(true, null, settings => settings.ExcelList.Write = true).Of(MessageType.Info).Should().Contain(Counts("2 from the earlier measurements")).And.Contain(EyesLine)
                .And.Contain($"Levels of the 2 photos in {PhotosPath}: 1 Best, 1 without a level (1 too few clear edges)");

            MeasurementsWorkbookTest.RowsOf(File.ReadAllBytes(Path.Combine(PhotosPath, "Photos_measurements.xlsx")))[2].Should().Be("nohead;the AF points in focus;;;1;;;;too few clear edges");
        }

        // Where the head of the animal focused on isn't clear, or its eye is blurred, the other animal's eye decides; where the first
        // one's eye is sharp the photo isn't searched
        [Test]
        public void AnotherAnimalsSharpEyeDecides()
        {
            WritePhoto("blurred", BlurredBesideAnother());
            WritePhoto("hidden", TestAnimals.Picture(false, false, TestAnimals.Another));
            WritePhoto("sharp", TestAnimals.Picture(true, false, TestAnimals.Another));
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);

            Run(true, null, settings => settings.ExcelList.Write = true);

            reporter.Of(MessageType.Info).Should().ContainInOrder($"Eyes the AI model found in {PhotosPath}: 3", $"Photos searched for other heads in {PhotosPath}: 2; judged at another animal than the camera focused on: 2");
            foreach (var name in new[] { "blurred", "hidden" })
            {
                var other = Measured()[name].Measures.Animal!.Others!.Single(other => other.OnAnotherAnimal == true);
                DetailsOf(name, "measured").Should().Contain($" in the outline of the eye the AI model found on another animal, about {other.Outline!.Size:0} pixels large, and 50% of its radius around it, centred at {other.Outline!.Sharpness.CentreX}, {other.Outline!.Sharpness.CentreY}; ")
                    .And.Contain($"; the AI model's head at {other.HeadX}, {other.HeadY}, about {other.HeadSize} pixels large, scores ").And.Contain("; the photo searched for other heads: 1 found; ");
            }
            DetailsOf("sharp", "measured").Should().Contain("in the outline of the eye the AI model found, ").And.NotContain("searched");
            MeasurementsWorkbookTest.RowsOf(File.ReadAllBytes(Path.Combine(PhotosPath, "Photos_measurements.xlsx")))[1..].Select(line => line.Split(';')[1])
                .Should().Equal("the eye the AI model found on another animal", "the eye the AI model found on another animal", "the eye the AI model found");
        }

        private static Image<Rgb24> BlurredBesideAnother()
        {
            var picture = TestAnimals.Picture(true, false, TestAnimals.Another);
            picture.Mutate(context => context.GaussianBlur(new Rectangle(700, 200, 390, 400), 8));
            return picture;
        }

        // With "Sharp from" raised over its sharpness, only the photo that needs it is measured again, and then not once more; with the
        // model turned off none is
        [Test]
        public void ARaisedLimitHasOnlyThePhotosUnderItSearched()
        {
            WritePhoto("alone", TestAnimals.Picture());
            WritePhoto("two", TestAnimals.Picture(true, false, TestAnimals.Another));
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);
            Run().Of(MessageType.Info).Should().Contain(Counts("2 measured")).And.NotContain(line => line.Contains("searched"));
            void Raised(RateSettings settings) => (settings.SharpnessLimits.Eye.SharpFrom, settings.SharpnessLimits.Eye.VerySharpFrom) = (900, 950);

            Run(false, null, Raised).Of(MessageType.Info).Should().Contain(Counts("2 from the earlier measurements"));
            Run(true, null, Raised).Of(MessageType.Info).Should().Contain(Counts("1 measured again to look for other heads, 1 from the earlier measurements")).And.Contain($"Photos searched for other heads in {PhotosPath}: 1");
            Measured().Should().OnlyContain(photo => (photo.Value.Measures.Animal!.Others != null) == (photo.Key == "two"));

            Run(true, null, Raised).Of(MessageType.Info).Should().Contain(Counts("2 from the earlier measurements"));
        }

        // The size counts in each run by what's kept, so with another correction only the photo that has to be searched by it is measured
        // again; a photo not measured yet is searched by it at once
        [Test]
        public void AnotherCorrectionForTheEyesSizeMeasuresOnlyWhatHasToBeSearched()
        {
            WritePhoto("alone", TestAnimals.Picture());
            WritePhoto("two", TestAnimals.Picture(true, false, TestAnimals.Another));
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);
            Run();
            var measurementsFile = MeasurementsFile.PathIn(new DirectoryInfo(PhotosPath));
            var sharpness = Measured().Values.Min(photo => Levels.ThousandthsOf(photo.Measures.Animal!.Outline!.Sharpness.Steepness!.Value));
            Action<RateSettings> With(int eyeSizeCorrection) => settings =>
                (settings.SharpnessLimits.EyeSizeCorrection, settings.SharpnessLimits.Eye.SharpFrom, settings.SharpnessLimits.Eye.VerySharpFrom) = (eyeSizeCorrection, sharpness, sharpness);
            string LevelOf(string name) => reporter.Of(MessageType.Verbose).Single(line => line.StartsWith($"Level of {Path.Combine(PhotosPath, name + ".jpg")}: ", StringComparison.Ordinal));

            Run(true, null, With(0)).Of(MessageType.Info).Should().Contain(Counts("2 from the earlier measurements"));
            LevelOf("alone").Should().Contain($" at the eye the AI model found, very sharp from {sharpness}");
            Run(false, null, With(50)).Of(MessageType.Info).Should().Contain(Counts("2 from the earlier measurements"));
            Run(true, null, With(50)).Of(MessageType.Info).Should().Contain(Counts("1 measured again to look for other heads, 1 from the earlier measurements"));
            LevelOf("alone").Should().Contain($" before the correction for the eye's size, Sharp from {sharpness}");
            Run(true, null, With(50)).Of(MessageType.Info).Should().Contain(Counts("2 from the earlier measurements"));

            File.Delete(measurementsFile);
            Run(true, null, With(0)).Of(MessageType.Info).Should().Contain(Counts("2 measured")).And.NotContain(line => line.Contains("searched"));
            File.Delete(measurementsFile);
            Run(true, null, With(50)).Of(MessageType.Info).Should().Contain(Counts("2 measured")).And.Contain($"Photos searched for other heads in {PhotosPath}: 1");
        }

        // Measured before other animals were kept: those with a sharp eye are taken as they are, the others measured once more
        [Test]
        public void EarlierMeasurementsAreSearchedWhereItsNeeded()
        {
            WritePhoto("sharp", TestAnimals.Picture());
            WritePhoto("hidden", TestAnimals.Picture(false));
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);
            Run();
            var folder = new DirectoryInfo(PhotosPath);
            MeasurementsFile.Write(folder, MeasurementsFile.Read(folder)!.Select(photo => photo with { Measures = photo.Measures with { Animal = photo.Measures.Animal! with { OthersSeen = null, Others = null } } }));

            Run().Of(MessageType.Info).Should().Contain(Counts("1 measured again to look for other heads, 1 from the earlier measurements"));

            Measured()["sharp"].Measures.Animal!.OthersSeen.Should().BeNull();
            Measured()["hidden"].Measures.Animal!.Others.Should().BeEmpty();
        }

        // Measured before the eye's outline was, the photos the model looked at are measured once more, on their own; without the model they
        // can't be, so with one that can't be used the eye is judged by the square around it, as it was then
        [Test]
        public void PhotosMeasuredBeforeTheEyesOutlineAreMeasuredAgainOnce()
        {
            WritePhotos();
            WritePhoto("small", TestAnimals.Picture(), Width * 2, Height * 2);
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);
            Run();
            WithoutOutlines();
            string CountsOfThree(string counts) => Counts(counts).Replace("2 photos", "3 photos");

            Run(false).Of(MessageType.Info).Should().Contain(CountsOfThree("3 from the earlier measurements"));
            Run(true, Path.Combine(tempFolderPath, "None")).Of(MessageType.Info).Should().Contain(CountsOfThree("3 from the earlier measurements"));
            DetailsOf("eye", "from the earlier measurements").Should().Contain(" for the animal's size, in the 128-pixel square at the eye the AI model found, centred at ");
            Run().Of(MessageType.Info).Should().Contain(CountsOfThree("2 measured again as measured an older way, 1 from the earlier measurements"));
            Measured()["eye"].Measures.Animal!.Outline.Should().NotBeNull();
            Run().Of(MessageType.Info).Should().Contain(CountsOfThree("3 from the earlier measurements"));
        }

        private void WithoutOutlines()
        {
            var folder = new DirectoryInfo(PhotosPath);
            MeasurementsFile.Write(folder, MeasurementsFile.Read(folder)!.Select(photo => photo with { Measures = photo.Measures with { Animal = photo.Measures.Animal == null ? null : photo.Measures.Animal with { Outline = null } } }));
        }

        // Turned off, the photos are judged at their AF places, those measured with the model too, whose file stays as it was; on
        // again, at the eye, measuring nothing
        [Test]
        public void TurnedOffAndOnNothingIsMeasuredAgain()
        {
            WritePhotos();
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);
            Run();
            var written = File.GetLastWriteTimeUtc(MeasurementsFile.PathIn(new DirectoryInfo(PhotosPath)));

            Run(false).Of(MessageType.Info).Should().Contain(Counts("2 from the earlier measurements")).And.Contain(NoneSharp).And.NotContain(line => line.StartsWith("Eyes", StringComparison.Ordinal));
            DetailsOf("eye", "from the earlier measurements").Should().Contain("at the AF points in focus").And.NotContain("AI model");
            File.GetLastWriteTimeUtc(MeasurementsFile.PathIn(new DirectoryInfo(PhotosPath))).Should().Be(written);
            Measured()["eye"].Measures.Animal.Should().NotBeNull();

            Run().Of(MessageType.Info).Should().Contain(Counts("2 from the earlier measurements")).And.Contain(EyesLine).And.Contain(BestAtTheEye);
            reporter.ReportedProgress.Should().BeEmpty();
        }

        // On without being installed, the photos measured without the model are taken as they are, and measured again once it is; those
        // measured with it are judged at the eye found then, also when the model is gone
        [Test]
        public void PhotosMeasuredWithoutTheModelAreMeasuredAgainWithIt()
        {
            WritePhotos();
            var none = Path.Combine(tempFolderPath, "NoModel");
            Run(true, none).Of(MessageType.Info).Should().Contain(Counts("2 measured")).And.Contain(NoneSharp);
            Measured().Values.Should().OnlyContain(photo => photo.Model == null && photo.Measures.Animal == null);
            Run(true, none).Of(MessageType.Info).Should().Contain(Counts("2 from the earlier measurements"));
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);

            Run().Of(MessageType.Info).Should().Contain(Counts("2 measured again with the AI model")).And.Contain(BestAtTheEye);

            Run(true, none).Of(MessageType.Info).Should().Contain(Counts("2 from the earlier measurements")).And.Contain(BestAtTheEye);
        }

        // The model folder's package of another version, the same but for its number
        private void InstallVersion(int version)
        {
            var path = Path.Combine(ModelFolder, AiModel.DescriptionFileName);
            var description = JObject.Parse(File.ReadAllText(path));
            description["Version"] = version;
            File.WriteAllText(path, description.ToString());
        }

        private void MovePhoto(string name, string folder, string newName)
        {
            Directory.CreateDirectory(Path.Combine(folder, "RAW"));
            File.Move(Path.Combine(PhotosPath, name + ".jpg"), Path.Combine(folder, newName + ".jpg"));
            File.Move(Path.Combine(PhotosPath, "RAW", name + ".cr3"), Path.Combine(folder, "RAW", newName + ".cr3"));
        }

        private Dictionary<string, string?> Versions() => Measured().ToDictionary(photo => photo.Key, photo => photo.Value.Model);
        private const string ChangedNothing = "\"Measure again\" (-force) changed nothing, as ";
        private const string ToMeasureAgain = "run Measure again with \"Measure again\" (-force).";

        // Measured again in a run without the model, turned off or not installed, the photos keep the eyes found, as there's nothing
        // to measure anew
        [TestCase(true)]
        [TestCase(false)]
        public void MeasuringAgainWithoutTheModelKeepsWhatItFound(bool use)
        {
            WritePhotos();
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);
            Run();
            var path = MeasurementsFile.PathIn(new DirectoryInfo(PhotosPath));
            var written = File.ReadAllBytes(path);

            Run(use, Path.Combine(tempFolderPath, "NoModel"), null, null, null, default, true).Of(MessageType.Info).Should().Contain(Counts("2 from the earlier measurements"));

            Versions().Values.Should().OnlyContain(version => version == "1");
            Measured()["eye"].Measures.Animal.Should().NotBeNull();
            File.ReadAllBytes(path).Should().Equal(written);
            reporter.Of(MessageType.Status).Should().Contain(ChangedNothing + "this run doesn't use the AI model");
        }

        // An older model's photos are taken as they are, which is told, a new one measured with the installed model beside them; measured
        // again, only the older ones are, a renamed one too
        [Test]
        public void AnOlderModelsPhotosAreToldAndMeasuredAgainOnlyWhenAsked()
        {
            WritePhotos();
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);
            Run().Of(MessageType.Warning).Should().BeEmpty();
            InstallVersion(2);

            Run().Of(MessageType.Info).Should().Contain([Counts("2 from the earlier measurements"), $"Photos measured with an older AI model in {PhotosPath}: 2, with version 1", BestAtTheEye]);
            reporter.Of(MessageType.Warning).Should().Equal($"Photos measured with an older AI model: 2. To measure them with the installed one, version 2, {ToMeasureAgain}");
            DetailsOf("eye", "from the earlier measurements, with version 1 of the AI model").Should().Contain("the eye the AI model found");
            reporter.Of(MessageType.Status).Should().NotContain(line => line.StartsWith(ChangedNothing, StringComparison.Ordinal));
            reporter.ReportedProgress.Should().BeEmpty();

            WritePhoto("new", TestAnimals.Picture());
            Run().Of(MessageType.Info).Should().Contain($"Photos measured with an older AI model in {PhotosPath}: 2, with version 1");
            Versions().Should().BeEquivalentTo(new Dictionary<string, string?> { ["eye"] = "1", ["nohead"] = "1", ["new"] = "2" });
            MovePhoto("nohead", PhotosPath, "renamed");

            Run(true, null, null, null, null, default, true).Of(MessageType.Info).Should().Contain(Counts("2 measured again with the newer AI model, 1 from the earlier measurements").Replace("2 photos", "3 photos"))
                .And.NotContain(line => line.StartsWith("Photos measured with", StringComparison.Ordinal));
            reporter.Of(MessageType.Warning).Should().BeEmpty();
            reporter.Of(MessageType.Status).Should().NotContain(line => line.StartsWith(ChangedNothing, StringComparison.Ordinal));
            Versions().Values.Should().OnlyContain(version => version == "2");

            Run(true, null, null, null, null, default, true).Of(MessageType.Info).Should().Contain(Counts("3 from the earlier measurements").Replace("2 photos", "3 photos"));
            reporter.Of(MessageType.Status).Should().Contain(ChangedNothing + "no photo here was measured with an older AI model");
            reporter.ReportedProgress.Should().BeEmpty();
        }

        // Stopped, measuring again goes on with the photos left, instead of from the start
        [Test]
        public void MeasuringAgainGoesOnWhereItWasStopped()
        {
            WriteThreePatterned();
            Run();
            InstallVersion(2);
            using var source = new CancellationTokenSource();
            WithLittleMemory(() => FluentActions.Invoking(() => Run(true, null, null, null, reporter => reporter.CancelAtProgress(source, 1), source.Token, true)).Should().Throw<OperationCanceledException>());
            Versions().Values.Should().BeEquivalentTo("2", "1", "1");

            Run(true, null, null, null, null, default, true).Of(MessageType.Info).Should().Contain(Counts("2 measured again with the newer AI model, 1 from the earlier measurements").Replace("2 photos", "3 photos")).And.Contain(PosesLine(TwoPoses));

            Versions().Values.Should().OnlyContain(version => version == "2");
        }

        // A newer model's photos, measured on another computer, are never measured with this one's older model, neither when asked nor
        // for a raised limit, nor for the eye's outline
        [TestCase(true)]
        [TestCase(false)]
        public void ANewerModelsPhotosAreToldAndKept(bool withOutlines)
        {
            WritePhoto("a", TestAnimals.Picture());
            WritePhoto("b", TestAnimals.Picture(true, false, TestAnimals.Another));
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);
            InstallVersion(3);
            Run();
            if (!withOutlines) WithoutOutlines();
            InstallVersion(2);

            Run(true, null, settings => (settings.SharpnessLimits.Eye.SharpFrom, settings.SharpnessLimits.Eye.VerySharpFrom) = (900, 950), null, null, default, true).Of(MessageType.Info)
                .Should().Contain([Counts("2 from the earlier measurements"), $"Photos measured with a newer AI model in {PhotosPath}: 2, with version 3"]);

            reporter.Of(MessageType.Warning).Should().Equal($"Photos measured with a newer AI model than the installed one, version 2: 2. They're taken as they are; install the newer model on this computer too: {AiModel.InstallPage}");
            reporter.Of(MessageType.Status).Should().Contain(ChangedNothing + "no photo here was measured with an older AI model");
            Versions().Values.Should().OnlyContain(version => version == "3");
        }

        // Photos no model looked at, here for their small previews, would be the same with another one
        [Test]
        public void PhotosNoModelLookedAtArentOfAnOlderModel()
        {
            WritePhotos(Width * 2, Height * 2);
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);
            Run();
            InstallVersion(2);

            Run(true, null, null, null, null, default, true).Of(MessageType.Info).Should().Contain(Counts("2 from the earlier measurements")).And.NotContain(line => line.StartsWith("Photos measured with", StringComparison.Ordinal));

            reporter.Of(MessageType.Warning).Should().BeEmpty();
        }

        // Over several folders the total is told, each folder's versions with it; the third folder has a new photo only
        [Test]
        public void TheOlderModelsPhotosAreCountedOverTheFolders()
        {
            WritePhotos();
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);
            Run();
            InstallVersion(2);
            WritePhoto("a", TestAnimals.Picture());
            WritePhoto("new", TestAnimals.Picture());
            var (other, third) = (Path.Combine(PhotosPath, "Other"), Path.Combine(PhotosPath, "Third"));
            MovePhoto("nohead", other, "nohead");
            File.Move(Path.Combine(PhotosPath, "new.jpg"), Path.Combine(tempFolderPath, "new.jpg"));
            Run();
            InstallVersion(3);
            File.Move(Path.Combine(tempFolderPath, "new.jpg"), Path.Combine(PhotosPath, "new.jpg"));
            MovePhoto("new", third, "new");

            Run().Of(MessageType.Info).Should().Contain([$"Photos measured with an older AI model in {PhotosPath}: 2, with versions 1 and 2", $"Photos measured with an older AI model in {other}: 1, with version 2"]);

            reporter.Of(MessageType.Warning).Should().Equal($"Photos measured with an older AI model: 3 in 2 folders. To measure them with the installed one, version 3, {ToMeasureAgain}");
        }

        // The animal with a pattern on its body, as the patches of one colour are all alike, and with another head if it's to be
        private static Image<Rgb24> Patterned(bool anotherHead = false, params (Rectangle Place, Rgb24 Colour)[] more)
        {
            var random = new Random(7);
            const int Tile = 20;
            var body = TestAnimals.Body;
            var tiles = Enumerable.Range(0, body.Width / Tile * (body.Height / Tile))
                .Select(at => (new Rectangle(body.X + at % (body.Width / Tile) * Tile, body.Y + at / (body.Width / Tile) * Tile, Tile, Tile), new Rgb24(255, (byte)random.Next(110), (byte)random.Next(110))))
                .Where(tile => !TestAnimals.Head.Contains(tile.Item1)).ToList();
            if (anotherHead) tiles.Add((new Rectangle(TestAnimals.Head.X, TestAnimals.Head.Y + 90, 140, 50), new Rgb24(255, 0, 255)));
            return TestAnimals.Picture(true, false, [.. tiles, .. more]);
        }

        private void WriteThreePatterned()
        {
            WritePhoto("a", Patterned());
            WritePhoto("b", Patterned(true));
            WritePhoto("c", Patterned());
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);
        }

        private string PosesLine(string poses) => $"Poses of the 3 photos measured in {PhotosPath}: {poses}; no movement";
        private string LookedAgain(int photos) => $"Photos the AI model looks at again in {PhotosPath}, to compare their heads: {photos}";
        private const string TwoPoses = "2 poses, 1 of them of a single photo, the largest of 2";

        private List<HeadLikeness> Heads()
        {
            MeasurementsFile.Read(new DirectoryInfo(PhotosPath), out var heads);
            return heads;
        }

        // Three photos alike by the whole picture, one with another head: it's of another pose with the model, which is told. The
        // comparisons are kept, so the next run needs no look, and without the model they're all of one pose.
        [Test]
        public void APhotoWithAnotherHeadIsOfAnotherPose()
        {
            WriteThreePatterned();

            Run().Of(MessageType.Info).Should().Contain([PosesLine(TwoPoses), $"Pairs of photos alike but for the animal's head in {PhotosPath}, so of two poses: 2"]).And.NotContain(LookedAgain(3));
            reporter.Of(MessageType.Verbose).Where(line => line.StartsWith("Different heads", StringComparison.Ordinal)).Should().HaveCount(2)
                .And.Contain(line => line.StartsWith($"Different heads in {PhotosPath}: a.jpg and b.jpg, ", StringComparison.Ordinal) && line.EndsWith("% in the least alike tenth", StringComparison.Ordinal));
            var heads = Heads();
            heads.Select(pair => pair.Different).Should().BeEquivalentTo([true, true, false]);
            Measured().Values.Select(photo => photo.Number).Should().BeEquivalentTo(new int?[] { 1, 2, 3 });
            var written = File.GetLastWriteTimeUtc(MeasurementsFile.PathIn(new DirectoryInfo(PhotosPath)));

            Run().Of(MessageType.Info).Should().Contain(PosesLine(TwoPoses));
            reporter.ReportedProgress.Should().BeEmpty();
            Run(false).Of(MessageType.Info).Should().Contain(PosesLine("1 pose of 3 photos")).And.NotContain(line => line.StartsWith("Pairs", StringComparison.Ordinal));
            // With the model gone the kept ones are still used
            Run(true, Path.Combine(tempFolderPath, "NoModel")).Of(MessageType.Info).Should().Contain(PosesLine(TwoPoses));
            Heads().Should().Equal(heads);
            File.GetLastWriteTimeUtc(MeasurementsFile.PathIn(new DirectoryInfo(PhotosPath))).Should().Be(written);
        }

        // Photos measured before the heads were compared are looked at once more, giving the same as when they were measured
        [Test]
        public void PhotosMeasuredBeforeAreLookedAtAgainOnce()
        {
            WriteThreePatterned();
            Run();
            var heads = Heads();
            var folder = new DirectoryInfo(PhotosPath);
            MeasurementsFile.Write(folder, MeasurementsFile.Read(folder)!.Select(photo => photo with { Number = null }));

            Run(true, Path.Combine(tempFolderPath, "NoModel")).Of(MessageType.Info).Should().Contain(PosesLine("1 pose of 3 photos"));
            Run().Of(MessageType.Info).Should().ContainInOrder(Counts("3 from the earlier measurements").Replace("2 photos", "3 photos"), LookedAgain(3), PosesLine(TwoPoses));
            reporter.ReportedProgress.Should().HaveCount(4).And.EndWith((3, 3));

            Heads().Should().Equal(heads);
            Run().Of(MessageType.Info).Should().NotContain(LookedAgain(3));
        }

        // A renamed photo keeps its comparisons, those of a deleted one stay for when it comes back, and those of a photo changed since
        // are made again, the older photos looked at again for it
        [Test]
        public void TheComparisonsFollowTheirPhotos()
        {
            WriteThreePatterned();
            Run();
            var heads = Heads();
            void Move(string from, string to)
            {
                File.Move(Path.Combine(PhotosPath, from + ".jpg"), Path.Combine(PhotosPath, to + ".jpg"));
                File.Move(Path.Combine(PhotosPath, "RAW", from + ".cr3"), Path.Combine(PhotosPath, "RAW", to + ".cr3"));
            }

            Move("b", "z");
            Run().Of(MessageType.Info).Should().Contain(PosesLine(TwoPoses)).And.NotContain(line => line.StartsWith("Photos the AI model looks", StringComparison.Ordinal));
            File.Move(Path.Combine(PhotosPath, "RAW", "z.cr3"), Path.Combine(tempFolderPath, "z.cr3"));
            Run();
            Heads().Should().Equal(heads);
            File.Move(Path.Combine(tempFolderPath, "z.cr3"), Path.Combine(PhotosPath, "RAW", "z.cr3"));
            Run().Of(MessageType.Info).Should().Contain(PosesLine(TwoPoses)).And.NotContain(line => line.StartsWith("Photos the AI model looks", StringComparison.Ordinal));

            WritePhoto("z", Patterned());
            File.SetLastWriteTimeUtc(Path.Combine(PhotosPath, "RAW", "z.cr3"), DateTime.UtcNow.AddHours(1));
            Run().Of(MessageType.Info).Should().Contain([LookedAgain(2), PosesLine("1 pose of 3 photos")]);
            Heads().Should().HaveCount(3).And.OnlyContain(pair => !pair.Different);
            Measured()["z"].Number.Should().Be(Heads().Max(pair => pair.Other));
        }

        // Runs with memory for one photo at a time only
        private static void WithLittleMemory(System.Action run)
        {
            var memory = Common.MemoryForFilesAtATime;
            Common.MemoryForFilesAtATime = 1;
            try
            {
                run();
            }
            finally
            {
                Common.MemoryForFilesAtATime = memory;
            }
        }

        // What there's no memory to hold while measuring is looked at again in the same run
        [Test]
        public void WithLittleMemoryThePhotosAreLookedAtAgain()
        {
            WriteThreePatterned();

            WithLittleMemory(() => Run().Of(MessageType.Info).Should().ContainInOrder(LookedAgain(3), PosesLine(TwoPoses)));

            Heads().Should().HaveCount(3);
        }

        // Cancelled while the photos are looked at again: those seen so far are compared and kept, so the next run looks at the rest only
        [Test]
        public void ACancelledRunKeepsTheHeadsComparedSoFar()
        {
            WriteThreePatterned();
            Run();
            var folder = new DirectoryInfo(PhotosPath);
            MeasurementsFile.Write(folder, MeasurementsFile.Read(folder)!.Select(photo => photo with { Number = null }));
            using var source = new CancellationTokenSource();

            WithLittleMemory(() => FluentActions.Invoking(() => Run(true, null, null, null, reporter => reporter.CancelAtProgress(source, 2), source.Token)).Should().Throw<OperationCanceledException>()
                .WithMessage($"Measuring cancelled after looking again at 2 of 3 photos in {PhotosPath}; its measurements are kept."));

            Heads().Should().ContainSingle();
            Run().Of(MessageType.Info).Should().Contain(PosesLine(TwoPoses));
            Heads().Should().HaveCount(3);
        }

        // A photo that can't be read when it's looked at again: its heads aren't compared, which the run tells, and the next one tries again
        [Test]
        public void APhotoThatCantBeLookedAtAgainIsTold()
        {
            WriteThreePatterned();
            Run();
            var folder = new DirectoryInfo(PhotosPath);
            MeasurementsFile.Write(folder, MeasurementsFile.Read(folder)!.Select(photo => photo with { Number = null }));
            var raw = Path.Combine(PhotosPath, "RAW", "b.cr3");

            using (new FileStream(raw, FileMode.Open, FileAccess.Read, FileShare.None))
                Run().Of(MessageType.Info).Should().Contain(PosesLine("1 pose of 3 photos"));

            reporter.Of(MessageType.Warning).Should().Equal($"Photos the AI model can't look at again, so their heads aren't compared: 1 in {PhotosPath}");
            reporter.Of(MessageType.Verbose).Should().Contain(line => line.StartsWith($"Can't look again at {raw}: ", StringComparison.Ordinal));
            Heads().Should().ContainSingle();
            Run().Of(MessageType.Info).Should().Contain([LookedAgain(3), PosesLine(TwoPoses)]);
        }

        // Searched for other heads by a raised limit, the photo's own head is the same, so its comparisons stay, and the photo it was
        // compared with, which has no other animals, isn't looked at again
        [Test]
        public void TheComparisonsStayWhenAPhotoIsSearchedForOtherHeads()
        {
            WritePhoto("a", Patterned(false, TestAnimals.Another));
            WritePhoto("b", Patterned(true));
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);
            Run();
            var heads = Heads();
            heads.Should().ContainSingle().Which.Different.Should().BeTrue();

            Run(true, null, settings => (settings.SharpnessLimits.Eye.SharpFrom, settings.SharpnessLimits.Eye.VerySharpFrom) = (900, 950)).Of(MessageType.Info)
                .Should().Contain(Counts("1 measured again to look for other heads, 1 from the earlier measurements")).And.NotContain(line => line.StartsWith("Photos the AI model looks", StringComparison.Ordinal));

            Heads().Should().Equal(heads);
        }

        // Searched with a newer model than the one that measured it, its head may be found elsewhere, so it's compared again
        [Test]
        public void TheComparisonsAreMadeAgainWhenANewerModelSearches()
        {
            WritePhoto("a", Patterned(false, TestAnimals.Another));
            WritePhoto("b", Patterned(true));
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);
            Run();
            InstallVersion(2);

            Run(true, null, settings => (settings.SharpnessLimits.Eye.SharpFrom, settings.SharpnessLimits.Eye.VerySharpFrom) = (900, 950)).Of(MessageType.Info)
                .Should().Contain([Counts("1 measured again to look for other heads, 1 from the earlier measurements"), LookedAgain(1), $"Photos measured with an older AI model in {PhotosPath}: 1, with version 1"]);

            Heads().Should().ContainSingle().Which.Different.Should().BeTrue();
        }

        // With a clear head in one of them only, its place is compared in the other too, if that's of another burst; in the same one it's Trash
        [Test]
        public void AClearHeadInOnePhotoIsComparedWithItsPlaceInTheOther()
        {
            WritePhoto("a", Patterned());
            WritePhoto("b", Patterned(false, (TestAnimals.Head, new Rgb24(255, 60, 60))));
            TakeThreeSecondsLater("b");
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);

            Run().Of(MessageType.Info).Should().Contain($"Poses of the 2 photos measured in {PhotosPath}: 2 poses, each of a single photo; no movement");

            Heads().Should().ContainSingle().Which.Different.Should().BeTrue();
        }

        // The outputs' notes are written into the same file after the comparisons, which stay in it
        [Test]
        public void TheComparisonsStayWithTheOutputsNotes()
        {
            WriteThreePatterned();

            Run(true, null, settings => settings.XmpSidecars.Write = true);

            Measured().Values.Should().Contain(photo => photo.Outputs != null);
            Heads().Should().HaveCount(3);
        }

        // Compared another way, by another version of the program, they're made again
        [Test]
        public void ComparisonsMadeAnotherWayAreMadeAgain()
        {
            WriteThreePatterned();
            Run();
            var path = MeasurementsFile.PathIn(new DirectoryInfo(PhotosPath));
            string json;
            using (var reader = new StreamReader(new GZipStream(File.OpenRead(path), CompressionMode.Decompress))) json = reader.ReadToEnd();
            json.Should().Contain($"\"comparingVersion\":{HeadComparison.Version},");
            File.SetAttributes(path, FileAttributes.Normal);
            using (var writer = new StreamWriter(new GZipStream(File.Create(path), CompressionLevel.Fastest))) writer.Write(json.Replace($"\"comparingVersion\":{HeadComparison.Version},", "\"comparingVersion\":0,"));

            Run().Of(MessageType.Info).Should().Contain([LookedAgain(3), PosesLine(TwoPoses)]);

            Heads().Should().HaveCount(3);
        }

        // Without a clear head in either photo there's nothing to compare
        [Test]
        public void PhotosWithoutAClearHeadArentCompared()
        {
            WritePhoto("a", TestAnimals.Picture(false));
            WritePhoto("b", TestAnimals.Picture(false));
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);

            Run().Of(MessageType.Info).Should().Contain($"Poses of the 2 photos measured in {PhotosPath}: 1 pose of 2 photos; no movement");

            Heads().Should().BeEmpty();
            Measured().Values.Should().OnlyContain(photo => photo.Number == null);
        }

        // The computer's separate card, opened with the add-on and the model of the folder, gives the same as the processor
        [Test]
        public void TheModelRunsOnTheGraphicsCard()
        {
            WritePhotos();
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder, 0.5f, null, true);
            Run();
            var onTheProcessor = Measured();
            File.Delete(MeasurementsFile.PathIn(new DirectoryInfo(PhotosPath)));
            var opened = new List<(string AddOnPath, string ModelPath)>();

            Run(true, null, null, TestGraphicsCards.With((addOnPath, modelPath) =>
            {
                opened.Add((addOnPath, modelPath));
                return new InferenceSession(modelPath);
            }, TestGraphicsCards.Card));

            opened.Should().Equal((Path.Combine(ModelFolder, AiModel.GraphicsCardFileNamesOn(TestPlatform)[0]), Path.Combine(ModelFolder, AiModel.ModelFileName)));
            reporter.Of(MessageType.Status).Should().Contain(ModelLine("the graphics card (Test Card)"));
            reporter.Of(MessageType.Warning).Should().BeEmpty();
            reporter.Of(MessageType.Info).Should().Contain(Counts("2 measured")).And.Contain(BestAtTheEye);
            foreach (var (name, photo) in Measured()) photo.Measures.Animal.Should().BeEquivalentTo(onTheProcessor[name].Measures.Animal);
        }

        // Turned off, without a separate card, or without its files in the model folder, and the first lines say which
        [TestCase(false, true, true, "the processor, as the graphics card is turned off in the settings")]
        [TestCase(true, false, true, "the processor, as this computer has no separate graphics card")]
        [TestCase(true, true, false, "the processor, as the model folder has no files for the graphics card (Test Card)")]
        public void WithoutAGraphicsCardToUseTheModelRunsOnTheProcessor(bool use, bool separate, bool files, string runsOn)
        {
            WritePhotos();
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder, 0.5f, null, files);
            var opened = false;

            Run(true, null, settings => settings.AiModel.UseGraphicsCard = use, TestGraphicsCards.With((addOnPath, modelPath) =>
            {
                opened = true;
                return new InferenceSession(modelPath);
            }, TestGraphicsCards.Card with { Separate = separate }));

            opened.Should().BeFalse();
            reporter.Of(MessageType.Status).Should().Contain(ModelLine(runsOn));
            reporter.Of(MessageType.Warning).Should().BeEmpty();
            reporter.Of(MessageType.Info).Should().Contain(BestAtTheEye);
        }

        // E.g. because of its driver: ONNX Runtime's error, or the add-on not knowing the card; the run goes on with the processor
        [TestCase(true)]
        [TestCase(false)]
        public void ACardThatCantBeUsedIsToldAndTheProcessorDoesIt(bool runtimesError)
        {
            WritePhotos();
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder, 0.5f, null, true);

            Run(true, null, null, TestGraphicsCards.With((addOnPath, modelPath) =>
                runtimesError ? TestGraphicsCards.OpenAnother(modelPath, [1, 2, 3]) : throw new NotSupportedException("the add-on\r\n   doesn't know it\n"), TestGraphicsCards.Card));

            reporter.Of(MessageType.Warning).Should().Equal("The graphics card (Test Card) can't be used, so the AI model runs on the processor, which takes longer. The error is in the details.");
            var error = reporter.Of(MessageType.Verbose).Single(line => line.StartsWith("Error of the graphics card (Test Card): ", StringComparison.Ordinal));
            if (runtimesError) error.Should().Contain("another.onnx"); else error.Should().EndWith(": the add-on doesn't know it");
            reporter.Of(MessageType.Status).Should().Contain(ModelLine("the processor"));
            reporter.Of(MessageType.Info).Should().Contain(Counts("2 measured")).And.Contain(BestAtTheEye);
        }

        // Neither is it known which card then
        [Test]
        public void CardsThatCantBeFoundAreToldAndTheProcessorDoesIt()
        {
            WritePhotos();
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder, 0.5f, null, true);

            Run(true, null, null, TestGraphicsCards.None with { Find = () => throw new NotSupportedException("no list") });

            reporter.Of(MessageType.Warning).Should().Equal("The graphics card can't be used, so the AI model runs on the processor, which takes longer. The error is in the details.");
            reporter.Of(MessageType.Verbose).Should().Contain("Error of the graphics card: no list");
            reporter.Of(MessageType.Info).Should().Contain(BestAtTheEye);
        }

        // By an error, or by results that aren't numbers, which would leave the photos without an eye and be kept so: told once, and
        // the look that failed is taken again on the processor
        [TestCase(true)]
        [TestCase(false)]
        public void ACardThatStopsWorkingIsToldAndTheProcessorGoesOn(bool error)
        {
            WritePhotos();
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder, 0.5f, null, true);
            var failing = error ? TestModelFolders.TinyModel(589) : TestModelFolders.TinyModel(AiModel.NumbersOfAPatch, float.NaN);

            Run(true, null, null, TestGraphicsCards.With((addOnPath, modelPath) => TestGraphicsCards.OpenAnother(modelPath, failing), TestGraphicsCards.Card));

            reporter.Of(MessageType.Status).Should().Contain(ModelLine("the graphics card (Test Card)"));
            reporter.Of(MessageType.Warning).Should().Equal("The graphics card (Test Card) stopped working, so the AI model goes on with the processor, which takes longer. The error is in the details.");
            var told = reporter.Of(MessageType.Verbose).Single(line => line.StartsWith("Error of the graphics card (Test Card): ", StringComparison.Ordinal));
            if (!error) told.Should().EndWith(": it gave results that aren't numbers");
            reporter.Of(MessageType.Info).Should().Contain(Counts("2 measured")).And.Contain(BestAtTheEye);
            Measured().Values.Should().OnlyContain(photo => photo.Model == "1" && photo.Measures.Animal != null);
        }

        // The processor's own failures aren't put on the card, which is told once
        [Test]
        public void ThePhotosCantBeMeasuredIfTheProcessorFailsAfterTheCard()
        {
            WritePhotos();
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder, 0.5f, TestModelFolders.TinyModel(589), true);

            Run(true, null, null, TestGraphicsCards.With((addOnPath, modelPath) => new InferenceSession(modelPath), TestGraphicsCards.Card));

            reporter.Of(MessageType.Warning).Should().Equal("The graphics card (Test Card) stopped working, so the AI model goes on with the processor, which takes longer. The error is in the details.",
                $"Photos that can't be measured: 2 in {PhotosPath}");
        }

        // It gets no level anyway, so the model doesn't spend its seconds on it
        [Test]
        public void ASmallPreviewIsntLookedAt()
        {
            WritePhotos(Width * 2, Height * 2);
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);

            Run().Of(MessageType.Info).Should().Contain($"Levels of the 2 photos in {PhotosPath}: 2 without a level (2 a small preview only)").And.NotContain(line => line.StartsWith("Eyes", StringComparison.Ordinal));

            Measured().Values.Should().OnlyContain(photo => photo.Model == "1" && photo.Measures.Animal == null);
        }

        // The model's file is another one, though its fingerprint is right; the run goes on without it
        [Test]
        public void ARunWarnsOfAModelThatCantBeOpened()
        {
            WritePhotos();
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder, 0.5f, [1, 2, 3]);

            Run();

            reporter.Of(MessageType.Warning).Should().ContainSingle().Which.Should().StartWith($"The AI model in {ModelFolder} can't be used, as it can't be opened: ").And.EndWith(", so the sharpness is measured at the camera's AF place.");
            reporter.Of(MessageType.Info).Should().Contain(Counts("2 measured")).And.Contain(NoneSharp);
            Measured().Values.Should().OnlyContain(photo => photo.Model == null);
        }

        // A model whose look fails, in ONNX Runtime (589 numbers can't be made of a patch's 588) or by an answer of another size: the
        // photos can't be measured, and the run goes on
        [TestCase(589)]
        [TestCase(380)]
        public void APhotoTheModelFailsOnCantBeMeasured(int numbers)
        {
            WritePhotos();
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder, 0.5f, TestModelFolders.TinyModel(numbers));

            Run();

            reporter.Of(MessageType.Warning).Should().Equal($"Photos that can't be measured: 2 in {PhotosPath}");
            reporter.Of(MessageType.Verbose).Should().Contain(line => line.StartsWith($"Can't measure {Path.Combine(PhotosPath, "RAW", "eye.cr3")}: ", StringComparison.Ordinal));
            reporter.Of(MessageType.Status).Should().Contain("Measuring done: 2 photos in 1 folder");
        }

        // Written with the photo and read back; where it's judged isn't kept, as each run chooses it
        [Test]
        public void TheAnimalIsKeptInTheMeasurementsFile()
        {
            var folder = new DirectoryInfo(tempFolderPath);
            var eye = new EyeMeasure(2.93, new SharpnessMeasure(900, 364, 0.3456, 78), new LightMeasure(91.5, 180, 0.01, 0.02), 345.6);
            var other = new AnimalMeasure(1240, 760, 3.5, 40, 240, eye, null, null, null, true, new EyeOutlineMeasure(new SharpnessMeasure(1240, 760, null, 2), 14.7));
            var animal = new AnimalMeasure(890, 370, 3.78, 140, 540, eye, eye with { Score = 2.1 }, true, [other], null, new EyeOutlineMeasure(new SharpnessMeasure(902, 366, 0.4567, 31, [new(881, 362, 0.4512, 0), new(905, 371, 0.4622, 3)]), 45.1));
            var measures = new PhotoMeasures(Width, Height, null, new Exposure(null, null, null, null), TestAnimals.FocusedInTheMiddle(Width, Height), null, false, null, null, null, [[1]], [[2]], null, animal);

            MeasurementsFile.Write(folder, [new MeasuredPhoto("a.cr3", 1, DateTime.UtcNow, null, DateTime.UtcNow, Measuring.Version, "1", null, measures.ToJudge(true, 25), null)]);

            var read = MeasurementsFile.Read(folder)!.Single().Measures;
            read.Animal.Should().BeEquivalentTo(animal);
            read.JudgedAtTheEyeFound.Should().BeFalse();
            using var reader = new StreamReader(new GZipStream(File.OpenRead(MeasurementsFile.PathIn(folder)), CompressionMode.Decompress));
            var written = JObject.Parse(reader.ReadToEnd());
            ((JObject)written["photos"]![0]!["measures"]!["animal"]!).Properties().Select(property => property.Name)
                .Should().Equal("headX", "headY", "headScore", "headSize", "bodySize", "eye", "secondEye", "othersSeen", "others", "outline");
            written["photos"]![0]!["measures"]!["animal"]!["outline"]!["sharpness"]!["decidingEdges"]!.ToString(Formatting.None).Should().Be("[[881,362,0.4512,0],[905,371,0.4622,3]]");
        }

        // As any other file that isn't one of measurements
        [TestCase("[1,2,0.3]")]
        [TestCase("{}")]
        [TestCase("null")]
        public void ADecidingEdgeThatIsntOneMakesTheFileUnreadable(string edge)
        {
            var folder = new DirectoryInfo(tempFolderPath);
            var measures = new PhotoMeasures(Width, Height, null, new Exposure(null, null, null, null), null, null, false, new SharpnessMeasure(1, 2, 0.3, 90, [new(5, 6, 0.3, 1)]), null, null, [[1]], [[2]]);
            MeasurementsFile.Write(folder, [new MeasuredPhoto("a.cr3", 1, DateTime.UtcNow, null, DateTime.UtcNow, Measuring.Version, null, null, measures, null)]);
            var path = MeasurementsFile.PathIn(folder);
            string text;
            using (var reader = new StreamReader(new GZipStream(File.OpenRead(path), CompressionMode.Decompress))) text = reader.ReadToEnd();
            text.Should().Contain("[5,6,0.3,1]");
            File.Delete(path);
            using (var writer = new StreamWriter(new GZipStream(File.Create(path), CompressionMode.Compress))) writer.Write(text.Replace("[5,6,0.3,1]", edge));

            folder.Invoking(MeasurementsFile.Read).Should().Throw<InvalidDataException>();
        }

        // The ones of the place that tells the sharpness, as the others' are never needed
        [TestCase(3, 0.4, false, true)]
        [TestCase(3, null, true, false)]
        [TestCase(0.5, 0.4, true, false)]
        public void OnlyTheDecidingEdgesOfItsSharpnessAreKeptOfAnAnimal(double eyeScore, double? atTheOutline, bool ofTheEye, bool ofTheOutline)
        {
            SharpnessMeasure Measured(double? steepness) => new(900, 364, steepness, 90, steepness == null ? null : [new(5, 6, 0.3, 1)]);
            var eye = new EyeMeasure(eyeScore, Measured(0.3), new LightMeasure(91, 180, 0, 0), 345);

            var animal = (new AnimalMeasure(890, 370, 3, 140, 540, eye, eye) { Outline = new EyeOutlineMeasure(Measured(atTheOutline), 45) }).WithItsDecidingEdgesOnly();

            (animal.Eye.Sharpness.DecidingEdges != null, animal.SecondEye!.Sharpness.DecidingEdges != null, animal.Outline!.Sharpness.DecidingEdges != null).Should().Be((ofTheEye, false, ofTheOutline));
            (animal.Sharpness.DecidingEdges != null).Should().BeTrue();
            (animal.Eye.Sharpness.Steepness, animal.Outline.Sharpness.Steepness).Should().Be((0.3, atTheOutline));
            (animal with { SecondEye = null, Outline = null }).WithItsDecidingEdgesOnly().Should().Be(animal with { SecondEye = null, Outline = null });
        }

        // At the eye's outline, or in the square, told with why
        [TestCase(0.38, 1, "sharpness 380, corrected to 405 for the eye's size, in the outline of the eye the AI model found, about 170 pixels large, and 50% of its radius around it, centred at 902, 366; ")]
        [TestCase(0.38, 0.99, "sharpness 200, corrected to 180 for the animal's size, in the 128-pixel square at the eye the AI model found, as it doesn't look much like an eye, centred at 900, 364; ")]
        [TestCase(null, 1, "sharpness 200, corrected to 180 for the animal's size, in the 128-pixel square at the eye the AI model found, as the eye itself has too few clear edges, centred at 900, 364; ")]
        [TestCase(null, 0.99, "sharpness 200, corrected to 180 for the animal's size, in the 128-pixel square at the eye the AI model found, as it doesn't look much like an eye, centred at 900, 364; ")]
        public void TheDetailsTellWhatWasMeasuredAtTheEye(double? steepness, double eyeScore, string start)
        {
            var eye = new EyeMeasure(eyeScore, new SharpnessMeasure(900, 364, 0.2, 78), new LightMeasure(91, 180, 0, 0), 345);
            var measures = new PhotoMeasures(Width, Height, null, new Exposure(null, null, null, null), TestAnimals.FocusedInTheMiddle(Width, Height), null, false, null, null, null, [[]], [[]],
                null, new AnimalMeasure(890, 370, 3, 140, 540, eye, null) { Outline = new EyeOutlineMeasure(new SharpnessMeasure(902, 366, steepness, 30), 170) });

            Measure.Described(measures.ToJudge(true, 25)).Should().StartWith(start);
        }

        // From the head's limit on, and only with the model used
        [TestCase(2.5, true, true)]
        [TestCase(2.49, true, false)]
        [TestCase(4, false, false)]
        public void APhotoIsJudgedAtTheEyeFoundFromAClearHeadOn(double headScore, bool withTheModel, bool atTheEye)
        {
            var eye = new EyeMeasure(1, new SharpnessMeasure(900, 364, 0.38, 78), new LightMeasure(91, 180, 0, 0), 345);
            var atThePlace = new SharpnessMeasure(700, 500, 0.2, 50);
            var light = new LightMeasure(50, 60, 0, 0);
            var measures = new PhotoMeasures(Width, Height, null, new Exposure(null, null, null, null), TestAnimals.FocusedInTheMiddle(Width, Height), null, false, atThePlace, light, 20, [[]], [[]],
                new PointsMeasure(1, 1, [atThePlace]), new AnimalMeasure(890, 370, headScore, 140, 540, eye, null));

            var judged = measures.ToJudge(withTheModel, 25);

            (judged.JudgedAtTheEyeFound, judged.JudgedSharpness, judged.JudgedLight, judged.Animal != null).Should().Be((atTheEye, atTheEye ? eye.Sharpness : atThePlace, atTheEye ? eye.Light : light, withTheModel));
            Measure.MeasuredAtOf(judged).Should().Be(atTheEye ? "the eye the AI model found" : "the AF points in focus");
            Measure.Described(judged).Should().StartWith(atTheEye ? "sharpness 380, corrected to 360 for the animal's size, in the 128-pixel square at the eye " : "sharpness 200 at ").And.Contain($"brightness {(atTheEye ? 91 : 50)} of 255 there");
        }

        // With no body found the size isn't known: neither told nor counted
        [TestCase(540, "sharpness 380, corrected to 360 for the animal's size, in", "the eye 1.00; the whole animal about 540 pixels large")]
        [TestCase(0, "sharpness 380 in", "the eye 1.00")]
        public void TheAnimalsSizeIsToldIfItsKnown(int bodySize, string start, string end)
        {
            var eye = new EyeMeasure(1, new SharpnessMeasure(900, 364, 0.38, 78), new LightMeasure(91, 180, 0, 0), 345);
            var measures = new PhotoMeasures(Width, Height, null, new Exposure(null, null, null, null), TestAnimals.FocusedInTheMiddle(Width, Height), null, false, null, null, null, [[]], [[]],
                null, new AnimalMeasure(890, 370, 3, 140, bodySize, eye, null));

            Measure.Described(measures.ToJudge(true, 25)).Should().StartWith(start).And.EndWith(end);
        }

        // A photo without a head or an AF place: at its AF place, or nowhere
        [Test]
        public void WithoutAnAnimalAPhotoIsJudgedAtItsAutofocusPlace()
        {
            var atThePlace = new SharpnessMeasure(700, 500, 0.2, 50);
            var measures = new PhotoMeasures(Width, Height, null, new Exposure(null, null, null, null), TestAnimals.FocusedInTheMiddle(Width, Height), null, false, atThePlace, null, null, [[]], [[]]);

            (measures.ToJudge(true, 25).JudgedAtTheEyeFound, measures.ToJudge(true, 25).JudgedSharpness).Should().Be((false, atThePlace));
        }
    }
}
