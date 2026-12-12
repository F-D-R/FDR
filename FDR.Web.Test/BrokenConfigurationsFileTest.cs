using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using FDR.Tools.Library;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace FDR.Web.Test
{
    // The web while its configurations file has an error, e.g. one edited by hand after the web started: what needs no saved
    // configuration still runs (the user's rule)
    public class BrokenConfigurationsFileTest : WebTestBase
    {
        private const string FileWithAnError = """{ "FormatVersion": 1, "RenameConfigs": { """;

        [SetUp]
        public void StartWithAnErrorInTheConfigurationsFile()
        {
            foreach (var name in new[] { "card", "destination", "rename", "resize", "convert" })
                if (Directory.Exists(Path.Combine(tempFolderPath, name))) Directory.Delete(Path.Combine(tempFolderPath, name), true);
            WriteTheConfigurationsFile(FileWithAnError);
        }

        // A card with a photo, and the destination root, which has to be there, as a share is
        private (string Dcim, string Destination) NewCardAndDestination()
        {
            var dcim = NewFolder("card", "DCIM");
            RunsFromTheCommandPagesTest.WriteJpg(NewFolder("card", "DCIM", "100CANON"), "IMG_0001.JPG");
            return (dcim, NewFolder("destination"));
        }

        private static string[] PhotosIn(string folder) => Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Select(Path.GetFileName).Where(name => !name!.StartsWith('.')).ToArray()!;

        // The page's own settings, without the saved ones
        [Test]
        public async Task RenameRuns()
        {
            var folder = NewFolder("rename");
            RunsFromTheCommandPagesTest.WriteJpg(folder, "IMG_0001.jpg");

            var (run, output) = await Run("/Rename", form =>
            {
                Fill(form, "RenameConfig.FilenamePattern", "web_{name}");
                Fill(form, "Folder", folder);
            });

            run.Operation.Should().Be(Operation.Rename);
            ShouldHaveEndedWell(output);
            RunsFromTheCommandPagesTest.NamesIn(folder).Should().Equal("web_IMG_0001.jpg");
        }

        [Test]
        public async Task ResizeRuns()
        {
            var folder = NewFolder("resize");
            RunsFromTheCommandPagesTest.WriteJpg(folder, "IMG_0001.jpg", 200, 100, new Rgb24(40, 120, 60));

            var (run, output) = await Run("/Resize", form =>
            {
                Fill(form, "ResizeConfig.FilenamePattern", "small/{name}");
                Fill(form, "ResizeConfig.MaxWidth", "50");
                Fill(form, "ResizeConfig.MaxHeight", "50");
                Fill(form, "Folder", folder);
            });

            run.Operation.Should().Be(Operation.Resize);
            ShouldHaveEndedWell(output);
            var copy = Image.Identify(Path.Combine(folder, "small", RunsFromTheCommandPagesTest.NamesIn(Path.Combine(folder, "small")).Single()));
            (copy.Width, copy.Height).Should().Be((50, 25));
        }

        [Test]
        public async Task ConvertRuns()
        {
            var folder = NewFolder("convert");
            RunsFromTheCommandPagesTest.WriteCr2(folder, "IMG_0001.CR2");

            var (run, output) = await Run("/Convert", form =>
            {
                Fill(form, "ConvertConfig.FilenamePattern", "jpg/{name}");
                Fill(form, "Folder", folder);
            });

            run.Operation.Should().Be(Operation.Convert);
            ShouldHaveEndedWell(output);
            RunsFromTheCommandPagesTest.NamesIn(Path.Combine(folder, "jpg")).Should().ContainSingle();
        }

        // Made on the page, without an action naming a saved configuration, so nothing of the file is needed
        [TestCase("[]", "[]", "100CANON_IMG_0001.JPG")]
        [TestCase("""[{"Type":"hash"}]""", "[]", "100CANON_IMG_0001.JPG")]
        [TestCase("""[{"Type":"rename","Config":""}]""", """[{"Type":"rename","Configuration":{"FilenamePattern":"own_{name}"}}]""", "own_100CANON_IMG_0001.jpg")]
        public async Task AnImportMadeOnThePageRuns(string actions, string ownConfigurations, string photo)
        {
            var (dcim, destination) = NewCardAndDestination();

            var (_, output) = await Run("/Import", form =>
            {
                Fill(form, "ImportConfig.DestRoot", destination);
                Fill(form, "ActionsAsJson", actions);
                Fill(form, "UnnamedConfigsAsJson", ownConfigurations);
                Fill(form, "Folder", dcim);
            });

            ShouldHaveEndedWell(output);
            PhotosIn(destination).Should().Equal(photo);
        }

        // The page starts it, as it can't tell whether the configuration is in the file; the run stops before anything is copied
        [Test]
        public async Task AnImportWhoseActionNamesASavedConfigurationSaysTheFilesError()
        {
            var (dcim, destination) = NewCardAndDestination();

            var (_, output) = await Run("/Import", form =>
            {
                Fill(form, "ImportConfig.DestRoot", destination);
                Fill(form, "ActionsAsJson", """[{"Type":"rename","Config":"test-rename"}]""");
                Fill(form, "Folder", dcim);
            });

            ((int)output["errors"]!).Should().Be(1);
            LinesOf(output).Should().Contain(line => line.Contains($"The configurations file {ConfigurationsFilePath} has an error"));
            PhotosIn(destination).Should().BeEmpty();
        }
    }
}
