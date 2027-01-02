using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using AwesomeAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    // The AI model's settings, what its folder holds as model.json describes it, and what Measure says of it at the start. The
    // folders are the test's own, with made-up files, but for ONNX Runtime's native library, which the test project's package has
    // for every system; never the real model folder, as TestPlatform's places are in the test's folder.
    public class AiModelTest : TempFolderTestBase
    {
        private string ModelFolder => Path.Combine(tempFolderPath, "Model");

        private const string SimplerWay = "so the sharpness is measured at the camera's AF place";

        // E.g. "x64", "ARM64", as the status names this computer's processor
        private static readonly string Processor = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "ARM64" : RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();

        private void WriteModelFolder(Platform platform, Action<JObject>? change = null, string? runtime = null, bool forGraphicsCards = false) =>
            TestModelFolders.Write(platform, ModelFolder, change, runtime, null, forGraphicsCards);

        private string NativeLibraryOfThisComputer(string name) => TestModelFolders.NativeLibraryOn(TestPlatform, name);

        private string RuntimeOfThisComputer => NativeLibraryOfThisComputer(AiModel.RuntimeFileNameOn(TestPlatform));

        [Test]
        public void TheModelIsUsedFromTheDefaultPlaceByDefault()
        {
            var settings = new RateSettings().AiModel;
            var defaultPlace = Path.Combine(TestPlatform.LocalApplicationDataFolderPath, "FDR", "Model");

            (settings.Use, settings.UseGraphicsCard, settings.Folder).Should().Be((true, true, ""));
            AiModel.FolderOf(TestPlatform, "").Should().Be(defaultPlace);
            AiModel.FolderOf(TestPlatform, null).Should().Be(defaultPlace);
            AiModel.FolderOf(TestPlatform, ModelFolder).Should().Be(ModelFolder);
            defaultPlace.Should().StartWith(tempFolderPath + Path.DirectorySeparatorChar);
        }

        // E.g. a Linux service without a home folder
        [Test]
        public void WithoutTheSystemsPlaceTheModelFolderHasToBeSet()
        {
            var platform = new Platform(OperatingSystem.IsWindows(), TestPlatform.ApplicationDataFolderPath, "");

            var model = AiModel.Check(platform, "");

            (model.Type, model.Folder).Should().Be((AiModelStateType.CantBeUsed, null));
            model.Status.Should().Be("Can't be used: this system has no place for this computer's own data, so the model folder has to be set.");
            AiModel.Check(platform, ModelFolder).Should().Be(new AiModelState(AiModelStateType.NotInstalled, ModelFolder, null, null, null));
        }

        [Test]
        public void TheModelFolderIsAFullPathOrEmpty()
        {
            var example = OperatingSystem.IsWindows() ? @"C:\Model" : "/opt/model";
            var settings = new RateSettings { AiModel = { Folder = "Model" } };

            settings.Errors().Should().Equal($"RateSettings.AiModel.Folder: It has to be a full path, e.g. {example}, or empty for the default place, not \"Model\".");
            new RateSettings { AiModel = { Folder = ModelFolder } }.Errors().Should().BeEmpty();
            new RateSettings { AiModel = { Folder = null } }.Errors().Should().BeEmpty();
            FluentActions.Invoking(() => AppConfig.Parse("""{ "RateSettings": { "AiModel": { "Folder": "Model" } } }""", "configurations.json", "The configurations file has an error"))
                .Should().Throw<InvalidDataException>().WithMessage("*RateSettings.AiModel.Folder: It has to be a full path*");
        }

        // Whether it's installed, and worth its time, differs from computer to computer
        [Test]
        public void TheModelsSettingsAreThisComputersOwn()
        {
            SharedSettings.Paths.Should().NotContain(path => path.StartsWith("RateSettings.AiModel", StringComparison.Ordinal)).And.Contain("RateSettings.Poses.LikenessPercent");
        }

        [Test]
        public void TheProgramsOnnxRuntimeIs1_32_0()
        {
            AiModel.RuntimeVersion.Should().Be("1.32.0");
        }

        [TestCase("win-x64", "Windows x64")]
        [TestCase("win-arm64", "Windows ARM64")]
        [TestCase("linux-x64", "Linux x64")]
        [TestCase("linux-arm64", "Linux ARM64")]
        [TestCase("osx-arm64", "macOS ARM64")]
        [TestCase("other", "other")]
        public void ASystemIsNamedInWords(string system, string name)
        {
            AiModel.NameOfSystem(system).Should().Be(name);
        }

        // No folder, an empty one, or model.json in another letter case, as Linux tells them apart
        [TestCase(false, null)]
        [TestCase(true, null)]
        [TestCase(true, "Model.json")]
        public void WithoutModelJsonTheModelIsntInstalled(bool folderThere, string? otherFile)
        {
            if (folderThere) Directory.CreateDirectory(ModelFolder);
            if (otherFile != null) File.WriteAllText(Path.Combine(ModelFolder, otherFile), "{}");

            var model = AiModel.Check(TestPlatform, ModelFolder);

            model.Should().Be(new AiModelState(AiModelStateType.NotInstalled, ModelFolder, null, null, null));
            model.Status.Should().Be($"Not installed in {ModelFolder}. Without it, the sharpness is measured at the camera's AF place.");
        }

        // In the order model.json is checked for them, each 4-byte floats: the finders' 384 weights and bias with the place correction
        // of their squares, 48 x 48 and 41 x 41 patches of 14 pixels, the outline's finder, the whole frame's 72 x 48 places twice,
        // the 8 part types
        [Test]
        public void Format1sLearnedFilesHaveTheirSizes()
        {
            AiModel.LearnedFiles.Select(file => (file.Key, file.Value)).Should().Equal(
                ("head.bin", 3_540_484L), ("eye.bin", 2_583_556L), ("outline.bin", 1_540L), ("frame.bin", 10_616_832L), ("parts.bin", 12_288L));
        }

        // On each system with its own native library's name
        [TestCase(true, "Windows", "onnxruntime.dll")]
        [TestCase(false, "Linux", "libonnxruntime.so")]
        public void AFolderWithItsFilesIsInstalled(bool windows, string system, string runtime)
        {
            var platform = TestPlatformOn(windows);
            WriteModelFolder(platform);

            AiModel.RuntimeFileNameOn(platform).Should().Be(runtime);

            var model = AiModel.Check(platform, ModelFolder);

            model.Should().Be(new AiModelState(AiModelStateType.Installed, ModelFolder, 1, $"{(windows ? "win" : "linux")}-{Processor.ToLowerInvariant()}", null));
            model.Status.Should().Be($"Installed: version 1, for {system} {Processor}.");
        }

        // ONNX Runtime's add-on and, on Windows, a library of Microsoft's it needs; a package without them, or with one only, is
        // installed all the same, for the processor
        [TestCase(true, null, true)]
        [TestCase(true, "onnxruntime_providers_webgpu.dll", false)]
        [TestCase(true, "dxcompiler.dll", false)]
        [TestCase(false, null, true)]
        [TestCase(false, "libonnxruntime_providers_webgpu.so", false)]
        public void TheFilesForGraphicsCardsMayBeLeftOut(bool windows, string? leftOut, bool forGraphicsCards)
        {
            var platform = TestPlatformOn(windows);
            WriteModelFolder(platform, description => { if (leftOut != null) ((JObject)description["Files"]!).Remove(leftOut).Should().BeTrue(); }, null, true);

            var model = AiModel.Check(platform, ModelFolder);

            (model.Type, model.ForGraphicsCards).Should().Be((AiModelStateType.Installed, forGraphicsCards));
        }

        // As they're loaded into the program
        [Test]
        public void TheFilesForGraphicsCardsAreCheckedAsTheOthers()
        {
            var name = AiModel.GraphicsCardFileNamesOn(TestPlatform)[0];
            WriteModelFolder(TestPlatform, null, null, true);
            File.AppendAllText(Path.Combine(ModelFolder, name), "changed");

            AiModel.Check(TestPlatform, ModelFolder).Status.Should().Be($"Can't be used: {name} isn't the file model.json names.");

            File.Delete(Path.Combine(ModelFolder, name));
            AiModel.Check(TestPlatform, ModelFolder).Status.Should().Be($"Can't be used: {name} is missing.");
        }

        [TestCase("no version", "model.json doesn't say the package's version")]
        [TestCase("version 0", "model.json doesn't say the package's version")]
        [TestCase("no system", "model.json doesn't say the system it's for")]
        [TestCase("no format", "model.json doesn't say its format")]
        [TestCase("a newer format", "its format (2) needs a newer version of this program")]
        [TestCase("an older format", "its format (0) is an older package's, which this program no longer reads")]
        [TestCase("no runtime", "model.json doesn't say its ONNX Runtime version")]
        [TestCase("another runtime", "its ONNX Runtime is 1.33.0; this program needs 1.32.0")]
        [TestCase("no files", "model.json doesn't name model.onnx")]
        [TestCase("the model not named", "model.json doesn't name model.onnx")]
        [TestCase("the runtime not named", "model.json doesn't name onnxruntime.dll")]
        [TestCase("a file missing", "notes.txt is missing")]
        [TestCase("a file not named so", "head.bin isn't the file model.json names")]
        [TestCase("a name in another letter case", "head.bin is missing")]
        public void AFolderThatDoesntFitItsDescriptionCantBeUsed(string change, string reason)
        {
            var platform = TestPlatformOn(true);
            WriteModelFolder(platform, description =>
            {
                var files = (JObject)description["Files"]!;
                switch (change)
                {
                    case "no version": description.Remove("Version"); break;
                    case "version 0": description["Version"] = 0; break;
                    case "no system": description.Remove("System"); break;
                    case "no format": description.Remove("Format"); break;
                    case "a newer format": description["Format"] = 2; break;
                    case "an older format": description["Format"] = 0; break;
                    case "no runtime": description.Remove("Runtime"); break;
                    case "another runtime": description["Runtime"] = "1.33.0"; break;
                    case "no files": description["Files"] = null; break;
                    case "the model not named": files.Remove(AiModel.ModelFileName); break;
                    case "the runtime not named": files.Remove("onnxruntime.dll"); break;
                    case "a file missing": files["notes.txt"] = files[AiModel.ModelFileName]!.DeepClone(); break;
                    case "a file not named so": files["head.bin"] = files[AiModel.ModelFileName]!.DeepClone(); break;
                    case "a name in another letter case": File.Move(Path.Combine(ModelFolder, "head.bin"), Path.Combine(ModelFolder, "Head.bin")); break;
                }
            });

            var model = AiModel.Check(platform, ModelFolder);

            model.Should().Be(new AiModelState(AiModelStateType.CantBeUsed, ModelFolder, null, null, reason));
            model.Status.Should().Be($"Can't be used: {reason}.");
        }

        [Test]
        public void EachLearnedFileHasToBeNamed([Values("head.bin", "eye.bin", "outline.bin", "frame.bin", "parts.bin")] string name)
        {
            WriteModelFolder(TestPlatform, description => ((JObject)description["Files"]!).Remove(name));

            AiModel.Check(TestPlatform, ModelFolder).Status.Should().Be($"Can't be used: model.json doesn't name {name}.");
        }

        // Its size told before its fingerprint is worked out, also while model.json names the file as it is; the numbers as in
        // English on a computer in another language too, as the rest of the text is
        [SetCulture("de-DE")]
        [TestCase(1_234, false, "1,234")]
        [TestCase(3_540_488, true, "3,540,488")]
        public void ALearnedFileOfAnotherSizeCantBeUsed(int bytes, bool namedAsItIs, string told)
        {
            WriteModelFolder(TestPlatform, description =>
            {
                var head = Path.Combine(ModelFolder, "head.bin");
                File.WriteAllBytes(head, new byte[bytes]);
                if (namedAsItIs) description["Files"]!["head.bin"] = TestModelFolders.FingerprintOf(head);
            });

            AiModel.Check(TestPlatform, ModelFolder).Status.Should().Be($"Can't be used: head.bin has {told} bytes; format 1 needs 3,540,484.");
        }

        [Test]
        public void AnotherSystemsPackageCantBeUsed()
        {
            WriteModelFolder(TestPlatformOn(false));

            AiModel.Check(TestPlatformOn(true), ModelFolder).Status.Should().Be($"Can't be used: it's the package for Linux {Processor}; this computer needs the one for Windows {Processor}.");
        }

        [Test]
        public void ADescriptionThatCantBeReadCantBeUsed()
        {
            Directory.CreateDirectory(ModelFolder);
            File.WriteAllText(Path.Combine(ModelFolder, AiModel.DescriptionFileName), "{ not JSON");

            AiModel.Check(TestPlatform, ModelFolder).Status.Should().StartWith("Can't be used: model.json can't be read: ");
        }

        // Its fingerprint is worked out again once its size or its date changes, each on its own
        [TestCase(true)]
        [TestCase(false)]
        public void AFileChangedAfterwardsIsNoticed(bool sizeChanged)
        {
            WriteModelFolder(TestPlatform);
            AiModel.Check(TestPlatform, ModelFolder).Type.Should().Be(AiModelStateType.Installed);
            var model = Path.Combine(ModelFolder, AiModel.ModelFileName);
            var written = File.GetLastWriteTimeUtc(model);

            File.WriteAllText(model, sizeChanged ? "made-up model.onnx, changed" : "made-up MODEL.onnx");
            File.SetLastWriteTimeUtc(model, sizeChanged ? written : written.AddMinutes(1));

            AiModel.Check(TestPlatform, ModelFolder).Status.Should().Be("Can't be used: model.onnx isn't the file model.json names.");
        }

        // E.g. while it's still being unzipped
        [Test]
        public void AFileAnotherProgramHoldsCantBeUsed()
        {
            if (!OperatingSystem.IsWindows()) Assert.Ignore("Only Windows keeps others from reading a file held open");
            WriteModelFolder(TestPlatform);
            var head = Path.Combine(ModelFolder, "head.bin");
            File.SetLastWriteTimeUtc(head, File.GetLastWriteTimeUtc(head).AddMinutes(1));

            using (new FileStream(head, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                AiModel.Check(TestPlatform, ModelFolder).Status.Should().StartWith("Can't be used: head.bin can't be read: ");
        }

        // Before a run the native library is loaded and asked its version, then let go, so the folder can be deleted; the pages
        // don't load it
        [Test]
        public void BeforeARunTheRuntimeIsLoadedFromTheModelFolderAndLetGo()
        {
            WriteModelFolder(TestPlatform, null, RuntimeOfThisComputer);

            var model = AiModel.CheckBeforeUse(TestPlatform, ModelFolder);

            model.Type.Should().Be(AiModelStateType.Installed);
            Directory.Delete(ModelFolder, true);
            Directory.Exists(ModelFolder).Should().BeFalse();
        }

        [Test]
        public void ARuntimeThatCantBeLoadedCantBeUsed()
        {
            WriteModelFolder(TestPlatform);
            var name = AiModel.RuntimeFileNameOn(TestPlatform);

            AiModel.Check(TestPlatform, ModelFolder).Type.Should().Be(AiModelStateType.Installed, "the pages don't load it");
            var model = AiModel.CheckBeforeUse(TestPlatform, ModelFolder);

            (model.Type, model.Folder).Should().Be((AiModelStateType.CantBeUsed, ModelFolder));
            model.Reason.Should().StartWith($"{name} can't be loaded: ");
        }

        // Another of ONNX Runtime's libraries, which it loads for other processors' parts
        [Test]
        public void ALibraryThatIsntOnnxRuntimeCantBeUsed()
        {
            WriteModelFolder(TestPlatform, null, NativeLibraryOfThisComputer(OperatingSystem.IsWindows() ? "onnxruntime_providers_shared.dll" : "libonnxruntime_providers_shared.so"));

            AiModel.CheckBeforeUse(TestPlatform, ModelFolder).Status.Should().Be($"Can't be used: {AiModel.RuntimeFileNameOn(TestPlatform)} isn't ONNX Runtime.");
        }

        // A JPG with its RAW, of a camera whose AF place isn't read, measured with the settings changed as the test says
        private RecordingReporter MeasureWithTheModel(Action<AiModelSettings> change, Platform? platform = null)
        {
            var folder = Path.Combine(tempFolderPath, "Photos");
            Directory.CreateDirectory(Path.Combine(folder, "RAW"));
            File.WriteAllBytes(Path.Combine(folder, "photo.jpg"), TestRaws.Jpeg(16, 12));
            File.WriteAllBytes(Path.Combine(folder, "RAW", "photo.cr3"), TestRaws.Cr3(TestRaws.Jpeg(64, 48), TestRaws.Jpeg(32, 24), TestRaws.Jpeg(16, 12)));
            var settings = new RateSettings();
            change(settings.AiModel);
            var reporter = new RecordingReporter();
            new Measure(reporter, platform ?? TestPlatform, new JpgAndRawFolders("", "RAW"), settings) { GraphicsCards = TestGraphicsCards.None }.MeasureFolder(new DirectoryInfo(folder), false, CancellationToken.None);
            return reporter;
        }

        // Right after the outputs, and the run goes on the simpler way
        [Test]
        public void ARunSaysTheModelIsTurnedOff()
        {
            var reporter = MeasureWithTheModel(model => model.Use = false);

            var statuses = reporter.Of(MessageType.Status);
            statuses[statuses.FindIndex(line => line.StartsWith("Outputs: ", StringComparison.Ordinal)) + 1].Should().Be($"AI model: turned off in the settings, {SimplerWay}");
            statuses.Should().Contain("Measuring done: 1 photo in 1 folder");
            reporter.Of(MessageType.Warning).Should().BeEmpty();
        }

        // In the default place, which is the test's own; a status line, not a warning, as the setting is on by default
        [Test]
        public void ARunSaysTheModelIsntInstalledAndWhereItIs()
        {
            var reporter = MeasureWithTheModel(model => { });

            var statuses = reporter.Of(MessageType.Status);
            statuses[statuses.FindIndex(line => line.StartsWith("Outputs: ", StringComparison.Ordinal)) + 1]
                .Should().Be($"AI model: not installed in {AiModel.FolderOf(TestPlatform, "")}, {SimplerWay}; how to install it: https://github.com/F-D-R/FDR/blob/master/docs/model.md");
            statuses.Should().Contain("Measuring done: 1 photo in 1 folder");
            reporter.Of(MessageType.Warning).Should().BeEmpty();
        }

        [Test]
        public void ARunWarnsOfAModelThatCantBeUsed()
        {
            WriteModelFolder(TestPlatform, description => description["Format"] = 2);

            var reporter = MeasureWithTheModel(model => model.Folder = ModelFolder);

            reporter.Of(MessageType.Warning).Should().Equal($"The AI model in {ModelFolder} can't be used, as its format (2) needs a newer version of this program, {SimplerWay}.");
            reporter.Of(MessageType.Status).Should().Contain("Measuring done: 1 photo in 1 folder").And.NotContain(line => line.StartsWith("AI model", StringComparison.Ordinal));
        }

        [Test]
        public void ARunWarnsOfARuntimeThatCantBeLoaded()
        {
            WriteModelFolder(TestPlatform);

            var reporter = MeasureWithTheModel(model => model.Folder = ModelFolder);

            reporter.Of(MessageType.Warning).Should().ContainSingle().Which.Should().StartWith($"The AI model in {ModelFolder} can't be used, as {AiModel.RuntimeFileNameOn(TestPlatform)} can't be loaded: ")
                .And.EndWith($", {SimplerWay}.");
        }

        [Test]
        public void ARunWarnsWithoutAPlaceForTheModel()
        {
            var reporter = MeasureWithTheModel(model => { }, new Platform(OperatingSystem.IsWindows(), TestPlatform.ApplicationDataFolderPath, ""));

            reporter.Of(MessageType.Warning).Should().Equal($"The AI model can't be used, as this system has no place for this computer's own data, so the model folder has to be set, {SimplerWay}.");
        }

        // The photo has no AF place, so the model isn't asked
        [Test]
        public void ARunNamesTheModelInstalled()
        {
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);

            var reporter = MeasureWithTheModel(model => model.Folder = ModelFolder);

            reporter.Of(MessageType.Status).Should().Contain($"AI model: version 1, in {ModelFolder}, running on the processor, as this computer has no separate graphics card");
            reporter.Of(MessageType.Warning).Should().BeEmpty();
        }
    }
}
