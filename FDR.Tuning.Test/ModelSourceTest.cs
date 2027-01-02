using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using FDR.Tools.Library;
using FDR.Tools.Library.Test;
using Microsoft.ML.OnnxRuntime;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class ModelSourceTest : TuningTestBase
    {
        private ModelSource source = null!;

        private string ModelFolder => Path.Combine(tempFolderPath, "Model");

        [SetUp]
        public void NewSource()
        {
            Use(ModelFolder);
            source = new ModelSource(NewConfigService(), TestPlatform, null);
        }

        [TearDown]
        public void CloseIt() => source.Dispose();

        private void Use(string folder, bool isOnForMeasure = true, bool graphicsCard = true) => WriteConfigurations(new JObject
        {
            ["FormatVersion"] = 1,
            ["RateSettings"] = new JObject { ["AiModel"] = new JObject { ["Use"] = isOnForMeasure, ["UseGraphicsCard"] = graphicsCard, ["Folder"] = folder } }
        }.ToString());

        // Longer than any test needs, so one that would wait forever fails
        private static readonly TimeSpan Forever = TimeSpan.FromSeconds(30);

        private Task<AiModelSession> SessionNow() => source.Look(model => model, CancellationToken.None).WaitAsync(Forever);

        [Test]
        public async Task ItStaysOpenUntilTheSettingsOrItsFilesChange()
        {
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);
            var first = await SessionNow();

            (await SessionNow()).Should().BeSameAs(first);

            Use(ModelFolder, true, false);
            var second = await SessionNow();
            second.Should().NotBeSameAs(first);

            var another = Path.Combine(tempFolderPath, "Another");
            TestAnimals.WriteModelFolder(TestPlatform, another);
            Use(another, true, false);
            var third = await SessionNow();
            third.Should().NotBeSameAs(second);
            (await SessionNow()).Should().BeSameAs(third);
        }

        // Each keeps hundreds of megabytes
        [Test]
        public async Task TheOneNotNeededAnyMoreIsClosed()
        {
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);
            using var picture = TestAnimals.Picture();
            var first = await SessionNow();

            Use(ModelFolder, true, false);
            var second = await SessionNow();

            FluentActions.Invoking(() => first.LookAtFrame(picture)).Should().Throw<ObjectDisposedException>();
            second.LookAtFrame(picture).Should().NotBeEmpty();

            source.Dispose();
            FluentActions.Invoking(() => second.LookAtFrame(picture)).Should().Throw<ObjectDisposedException>();
        }

        [Test]
        public async Task MeasuresOwnSwitchDoesntMatter()
        {
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);
            Use(ModelFolder, false);

            (await SessionNow()).Version.Should().Be(1);
        }

        [Test]
        public async Task WithoutTheModelItIsTold()
        {
            await FluentActions.Awaiting(SessionNow).Should().ThrowAsync<InvalidDataException>().WithMessage($"The AI model isn't installed in {ModelFolder}");

            // The next one can still look, and finds it once it's there
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);
            (await SessionNow()).Should().NotBeNull();
        }

        [Test]
        public async Task AModelThatCantBeUsedIsTold()
        {
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);
            File.AppendAllText(Path.Combine(ModelFolder, "eye.bin"), "more");

            (await FluentActions.Awaiting(SessionNow).Should().ThrowAsync<InvalidDataException>()).Which.Message.Should().StartWith("The AI model can't be used: ").And.Contain("eye.bin");
        }

        // The results are kept by it
        [Test]
        public async Task TheVersionIsKnownWithoutOpeningIt()
        {
            FluentActions.Invoking(() => source.InstalledVersion).Should().Throw<InvalidDataException>().WithMessage($"The AI model isn't installed in {ModelFolder}");

            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);
            source.InstalledVersion.Should().Be(1);

            var descriptionPath = Path.Combine(ModelFolder, AiModel.DescriptionFileName);
            var description = JObject.Parse(File.ReadAllText(descriptionPath));
            description["Version"] = 3;
            File.WriteAllText(descriptionPath, description.ToString());
            source.InstalledVersion.Should().Be(3);
            (await SessionNow()).Version.Should().Be(3);

            File.AppendAllText(Path.Combine(ModelFolder, "eye.bin"), "more");
            FluentActions.Invoking(() => source.InstalledVersion).Should().Throw<InvalidDataException>().Which.Message.Should().StartWith("The AI model can't be used: ").And.Contain("eye.bin");
        }

        [Test]
        public async Task AFailureOfTheModelIsTold()
        {
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);

            await FluentActions.Awaiting(() => source.Look<int>(_ => { using var options = new SessionOptions(); using var failing = new InferenceSession([1, 2, 3], options); return 0; }, CancellationToken.None))
                .Should().ThrowAsync<InvalidDataException>().WithMessage("The AI model failed: *");

            (await SessionNow()).Should().NotBeNull();
        }

        [Test]
        public async Task OneAtATimeAndOneGivenUpDoesntWait()
        {
            TestAnimals.WriteModelFolder(TestPlatform, ModelFolder);
            using var started = new SemaphoreSlim(0);
            using var finish = new SemaphoreSlim(0);
            var first = Task.Run(() => source.Look(_ => { started.Release(); finish.Wait(); return 1; }, CancellationToken.None));
            await started.WaitAsync();
            var hasStarted = false;
            var second = source.Look(_ => { hasStarted = true; return 2; }, CancellationToken.None);
            using var givenUp = new CancellationTokenSource();
            var third = source.Look(_ => 3, givenUp.Token);

            await givenUp.CancelAsync();

            try
            {
                await FluentActions.Awaiting(() => third.WaitAsync(Forever)).Should().ThrowAsync<OperationCanceledException>();
                hasStarted.Should().BeFalse();
            }
            finally
            {
                finish.Release();
            }
            (await first.WaitAsync(Forever), await second.WaitAsync(Forever)).Should().Be((1, 2));
        }
    }
}
