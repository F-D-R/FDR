using System.IO;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class WorkFolderTest : TuningTestBase
    {
        private WorkFolder NewWorkFolder()
        {
            var configService = NewConfigService();
            return new WorkFolder(configService, new TuningSettingsFile(configService));
        }

        private void WriteWorkFolder(string folder) => WriteConfigurations($$"""{ "FormatVersion": 1, "Variables": { "library": {{Quoted(tempFolderPath)}} }, "Tuning": { "WorkFolder": {{Quoted(folder)}} } }""");

        [Test]
        public void WithoutASettingThereIsNone()
        {
            WriteConfigurations("""{ "FormatVersion": 1 }""");

            NewWorkFolder().Open().Should().BeNull();
        }

        [Test]
        public void TheSettingsFolderIsOneStoreUntilItChanges()
        {
            WriteWorkFolder("<library>/work");
            var workFolder = NewWorkFolder();

            var store = workFolder.Open()!;

            store.WorkFolderPath.Should().Be(Path.Combine(tempFolderPath, "work"));
            workFolder.Open().Should().BeSameAs(store);
            WriteWorkFolder("<library>/another folder");
            workFolder.Open()!.WorkFolderPath.Should().Be(Path.Combine(tempFolderPath, "another folder"));
        }

        [Test]
        public void AFolderThatCantBeUsedIsAnError()
        {
            WriteWorkFolder("<library>/missing/work");

            FluentActions.Invoking(() => NewWorkFolder().Open()).Should().Throw<InvalidDataException>().WithMessage("The work folder can't be used: *can't be found*");
        }
    }
}
