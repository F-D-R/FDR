using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using AwesomeAssertions;
using NUnit.Framework;
using static FDR.Tools.Library.Test.TestCanonAutofocus;

namespace FDR.Tools.Library.Test
{
    // Rate with an AI model installed, the tests' tiny one, on photos of a made-up animal whose camera focused on its red body, where
    // there's no edge: only the eye the model finds gives them a sharpness
    public class RateAiModelTest : TempFolderTestBase
    {
        private const int Width = TestAnimals.Width;
        private const int Height = TestAnimals.Height;

        private string PhotosPath => Path.Combine(tempFolderPath, "Photos");
        private string ModelFolder => Path.Combine(tempFolderPath, "Model");

        // The photos "eye", with a clear head, and "nohead", the body only, their RAWs in the RAW folder; the camera's picture as
        // large as its AF info says, unless it's to be a small preview's
        private void WritePhotos(ushort imageWidth = Width, ushort imageHeight = Height)
        {
            Directory.CreateDirectory(Path.Combine(PhotosPath, "RAW"));
            var inTheMiddle = MakerNote(Servo, AutofocusInfo(imageWidth, imageHeight, FlexibleZoneThree, 1053, 1, new Point(0, 0, 100, 100, true, true)));
            foreach (var (name, withHead) in new[] { ("eye", true), ("nohead", false) })
            {
                using var picture = TestAnimals.Picture(withHead);
                File.WriteAllBytes(Path.Combine(PhotosPath, name + ".jpg"), TestRaws.Jpeg(16, 12));
                File.WriteAllBytes(Path.Combine(PhotosPath, "RAW", name + ".cr3"), Cr3(TestPictures.Jpeg(picture), inTheMiddle, TimedMetadata(Animal, Nothing, 0, 0, 0, 0)));
            }
        }

        private RecordingReporter Run(bool use = true, string? modelFolder = null, Action<RateSettings>? change = null)
        {
            var settings = new RateSettings();
            (settings.AiModel.Use, settings.AiModel.Folder) = (use, modelFolder ?? ModelFolder);
            change?.Invoke(settings);
            reporter = new RecordingReporter();
            new Rate(reporter, TestPlatform, new JpgAndRawFolders("", "RAW"), settings).RateFolder(new DirectoryInfo(PhotosPath), false, CancellationToken.None);
            return reporter;
        }

        private Dictionary<string, MeasuredPhoto> Measured() => MeasurementsFile.Read(new DirectoryInfo(PhotosPath))!.ToDictionary(photo => Path.GetFileNameWithoutExtension(photo.File));

        private string Counts(string counts) => $"Measurements of the 2 photos in {PhotosPath}: {counts}";
        private string EyesLine => $"Eyes the AI model found in {PhotosPath}: 1; no clear head in 1, judged at the camera's AF place";
        private string SharpAtTheEye => $"Levels of the 2 photos in {PhotosPath}: 1 Sharp, 1 without a level (1 too few clear edges)";
        private string NoneSharp => $"Levels of the 2 photos in {PhotosPath}: 2 without a level (2 too few clear edges)";

        private string DetailsOf(string name, string how) => reporter.Of(MessageType.Verbose).Single(line => line.StartsWith($"Measures of {Path.Combine(PhotosPath, name + ".jpg")}, {how}: ", StringComparison.Ordinal));

        // The photo with a clear head at its eye, the other at its AF place, both with what the model found, the CSV list and the
        // details telling it
        [Test]
        public void APhotoWithAClearHeadIsJudgedAtTheEyeFoundTheOtherAtItsAutofocusPlace()
        {
            WritePhotos();
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);

            Run(true, null, settings => settings.CsvList.Write = true);

            reporter.Of(MessageType.Status).Should().Contain($"AI model: version 1, in {ModelFolder}").And.Contain("Measuring done: 2 photos in 1 folder");
            reporter.Of(MessageType.Warning).Should().BeEmpty();
            reporter.Of(MessageType.Info).Should().ContainInOrder(Counts("2 measured"), $"AF places of the 2 photos in {PhotosPath}: the AF points in focus in 2", EyesLine,
                $"Photos with too few clear edges for a sharpness value: 1 in {PhotosPath}").And.Contain(SharpAtTheEye);
            var measured = Measured();
            measured.Values.Select(photo => photo.Model).Should().Equal("1", "1");
            var animal = measured["eye"].Measures.Animal!;
            (animal.HeadScore, animal.Eye.Score, measured["eye"].Measures.Sharpness!.Steepness).Should().Be((3.8, 2.93, null));
            measured["nohead"].Measures.Animal!.HeadScore.Should().BeLessThan(0);
            var thousandths = Levels.ThousandthsOf(animal.Eye.Sharpness.Steepness!.Value);
            var eye = animal.Eye.Sharpness;
            DetailsOf("eye", "measured").Should().Contain($": sharpness {thousandths} in the 128-pixel square at the eye the AI model found, centred at {eye.CentreX}, {eye.CentreY}; brightness {animal.Eye.Light.Median:0} of 255 there; "
                + $"the AI model's head at {animal.HeadX}, {animal.HeadY}, about {animal.HeadSize} pixels large, scores 3.80, the eye 2.93; ");
            DetailsOf("nohead", "measured").Should().Contain(": too few clear edges for a sharpness value at the AF points in focus ").And.Contain("; the AI model's best guess of a head, not clear enough, at ");
            reporter.Of(MessageType.Verbose).Should().ContainSingle(line => line.Contains($"sharpness {thousandths} at the eye the AI model found, Sharp from 330"));
            File.ReadAllLines(Path.Combine(PhotosPath, "ratings.csv"))[1..].Should().Equal($"eye;the eye the AI model found;;{thousandths};1;;{(int)Level.Sharp};Sharp;", "nohead;the AF points in focus;;;1;;;;too few clear edges");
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

            Run().Of(MessageType.Info).Should().Contain(Counts("2 from the earlier measurements")).And.Contain(EyesLine).And.Contain(SharpAtTheEye);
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

            Run().Of(MessageType.Info).Should().Contain(Counts("2 measured again with the AI model")).And.Contain(SharpAtTheEye);

            Run(true, none).Of(MessageType.Info).Should().Contain(Counts("2 from the earlier measurements")).And.Contain(SharpAtTheEye);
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
            var animal = new AnimalMeasure(890, 370, 3.78, 140, 540, eye, eye with { Score = 2.1 });
            var measures = new PhotoMeasures(Width, Height, null, new Exposure(null, null, null, null), TestAnimals.FocusedInTheMiddle(Width, Height), null, false, null, null, null, [[1]], [[2]], null, animal);

            MeasurementsFile.Write(folder, [new MeasuredPhoto("a.cr3", 1, DateTime.UtcNow, null, DateTime.UtcNow, Measuring.Version, "1", null, measures.ToJudge(true), null)]);

            var read = MeasurementsFile.Read(folder)!.Single().Measures;
            read.Animal.Should().Be(animal);
            read.JudgedAtTheEyeFound.Should().BeFalse();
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

            var judged = measures.ToJudge(withTheModel);

            (judged.JudgedAtTheEyeFound, judged.JudgedSharpness, judged.JudgedLight, judged.Animal != null).Should().Be((atTheEye, atTheEye ? eye.Sharpness : atThePlace, atTheEye ? eye.Light : light, withTheModel));
            Rate.MeasuredAtOf(judged).Should().Be(atTheEye ? "the eye the AI model found" : "the AF points in focus");
            Rate.Described(judged).Should().StartWith(atTheEye ? "sharpness 380 " : "sharpness 200 ").And.Contain($"brightness {(atTheEye ? 91 : 50)} of 255 there");
        }

        // A photo without a head or an AF place: at its AF place, or nowhere
        [Test]
        public void WithoutAnAnimalAPhotoIsJudgedAtItsAutofocusPlace()
        {
            var atThePlace = new SharpnessMeasure(700, 500, 0.2, 50);
            var measures = new PhotoMeasures(Width, Height, null, new Exposure(null, null, null, null), TestAnimals.FocusedInTheMiddle(Width, Height), null, false, atThePlace, null, null, [[]], [[]]);

            (measures.ToJudge(true).JudgedAtTheEyeFound, measures.ToJudge(true).JudgedSharpness).Should().Be((false, atThePlace));
        }
    }
}
