using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AwesomeAssertions;
using FDR.Tools.Library;
using FDR.Tools.Library.Test;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace FDR.Web.Test
{
    // The web while its configurations file has an error, e.g. one edited by hand after the web started (one that isn't JSON
    // when the web starts keeps it from starting, as its address is in the file): the commands that need no configuration run,
    // the ones whose configuration is made on the page run too, and nothing is saved until the file is put right (the user's
    // rules). Each test starts with the file as it should be, and breaks it where it needs.
    public class BrokenConfigurationsFileTest : WebTestBase
    {
        private const string FileWithAnError = """{ "FormatVersion": 1, "RenameConfigs": { """;

        private static readonly DateTime PreviousVersionSaved = new(2026, 12, 1, 10, 20, 0);

        private string PreviousVersionPath => ConfigService.BackupPathOf(ConfigurationsFilePath);

        [SetUp]
        public void StartWithTheConfigurationsFileAsItShouldBe()
        {
            foreach (var name in new[] { "card", "destination", "rename", "resize", "convert", "hash", "verify", "cleanup", "diff", "reference" })
                if (Directory.Exists(Path.Combine(tempFolderPath, name))) Directory.Delete(Path.Combine(tempFolderPath, name), true);
            if (File.Exists(PreviousVersionPath)) File.Delete(PreviousVersionPath);
            WriteTheConfigurationsFile(TestConfigurations);
        }

        private void BreakTheConfigurationsFile() => WriteTheConfigurationsFile(FileWithAnError);

        // As a save leaves it, the configurations file before it
        private void WriteThePreviousVersion(string text)
        {
            File.WriteAllText(PreviousVersionPath, text);
            File.SetLastWriteTime(PreviousVersionPath, PreviousVersionSaved);
        }

        private string ErrorStart => $"The predefined configurations can't be loaded: The configurations file {ConfigurationsFilePath} has an error: ";

        private const string NoteOnThePreviousVersion = " The web's Settings page can bring back the previous version, from 2026-12-01 10:20.";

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
            BreakTheConfigurationsFile();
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
            BreakTheConfigurationsFile();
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
            BreakTheConfigurationsFile();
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
            BreakTheConfigurationsFile();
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
            BreakTheConfigurationsFile();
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

        public static IEnumerable<Operation> CommandsWithoutConfigurations() => PagesTest.CommandsWithPages().Except(PagesTest.CommandsWithConfigurations());

        public static IEnumerable<Operation> CommandsWithConfigurations() => PagesTest.CommandsWithConfigurations();

        // Each on a folder it ends well with: photos hashed for Verify, a RAW whose JPG is there for Cleanup, the same photo hashed
        // on both sides for Diff
        [TestCaseSource(nameof(CommandsWithoutConfigurations))]
        public async Task ACommandWithoutConfigurationsRuns(Operation command)
        {
            var folder = NewFolder(command.ToString().ToLowerInvariant());
            RunsFromTheCommandPagesTest.WriteJpg(folder, "IMG_0001.jpg");
            string? reference = null;
            switch (command)
            {
                case Operation.Hash:
                    break;
                case Operation.Verify:
                    new Verify(new MemoryReporter()).HashFolder(new DirectoryInfo(folder));
                    break;
                case Operation.Cleanup:
                    File.WriteAllText(Path.Combine(NewFolder(command.ToString().ToLowerInvariant(), "RAW"), "IMG_0001.CR2"), "raw");
                    break;
                case Operation.Diff:
                    reference = NewFolder("reference");
                    File.Copy(Path.Combine(folder, "IMG_0001.jpg"), Path.Combine(reference, "IMG_0001.jpg"));
                    new Verify(new MemoryReporter()).HashFolder(new DirectoryInfo(folder));
                    new Verify(new MemoryReporter()).HashFolder(new DirectoryInfo(reference));
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(command), $"The test has no folder for the {command} page yet.");
            }
            BreakTheConfigurationsFile();

            var (run, output) = await Run("/" + command, form =>
            {
                Fill(form, "Folder", folder);
                if (reference != null) Fill(form, "ReferenceFolder", reference);
            });

            run.Operation.Should().Be(command);
            ShouldHaveEndedWell(output);
        }

        // Only its default configuration, without the list of saved ones and their Save buttons
        [TestCaseSource(nameof(CommandsWithConfigurations))]
        public async Task AConfigurationPageShowsTheFilesError(Operation command)
        {
            BreakTheConfigurationsFile();

            var page = await OpenPage("/" + command);

            ErrorsOf(page).Should().ContainSingle().Which.Should().StartWith(ErrorStart).And.NotContain("previous version");
            page.QuerySelector("select[name=ConfigKey]").Should().BeNull();
            SaveAsButtonOf(page).Should().BeNull();
        }

        [TestCaseSource(nameof(CommandsWithConfigurations))]
        public async Task AConfigurationPageNamesThePreviousVersionThatLoads(Operation command)
        {
            WriteThePreviousVersion(TestConfigurations);
            BreakTheConfigurationsFile();

            var page = await OpenPage("/" + command);

            ErrorsOf(page).Should().ContainSingle().Which.Should().StartWith(ErrorStart).And.EndWith(NoteOnThePreviousVersion);
        }

        [Test]
        public async Task APreviousVersionWithAnErrorIsntNamed()
        {
            WriteThePreviousVersion(FileWithAnError);
            BreakTheConfigurationsFile();

            var page = await OpenPage("/Rename");

            ErrorsOf(page).Should().ContainSingle().Which.Should().StartWith(ErrorStart).And.NotContain("previous version");
        }

        // Bringing back the previous version would lose what the newer version wrote
        [Test]
        public async Task AFileOfANewerVersionSaysSoWithoutThePreviousVersion()
        {
            WriteThePreviousVersion(TestConfigurations);
            WriteTheConfigurationsFile("""{ "FormatVersion": 99 }""");

            var page = await OpenPage("/Rename");

            ErrorsOf(page).Should().Equal($"The predefined configurations can't be loaded: The configurations file {ConfigurationsFilePath} was saved by a newer version, in format 99, and this version reads up to format {AppConfig.CurrentFormatVersion}. Update to a newer version to use it.");
        }

        // The fields as they're sent, without the security code, which each page has its own of
        private static string[] FieldsOf(IHtmlFormElement form) => form.Elements
            .Where(element => element.GetAttribute("name") is string name && name != "__RequestVerificationToken")
            .Select(element => element switch
            {
                IHtmlInputElement { Type: "checkbox" } box => $"{box.Name}: {box.IsChecked}",
                IHtmlInputElement input => $"{input.Name}: {input.Value}",
                IHtmlSelectElement select => $"{select.Name}: {select.Value}",
                _ => $"{element.GetAttribute("name")}: {element.TextContent}"
            }).ToArray();

        // E.g. a bookmark; the test's saved configuration has settings of its own
        [TestCaseSource(nameof(CommandsWithConfigurations))]
        public async Task ALinkToASavedConfigurationOpensTheDefault(Operation command)
        {
            FieldsOf(FormOf(await OpenPage(PagesTest.AddressOf(command)))).Should().NotEqual(FieldsOf(FormOf(await OpenPage("/" + command))));
            BreakTheConfigurationsFile();

            var page = await OpenPage(PagesTest.AddressOf(command));

            FieldsOf(FormOf(page)).Should().Equal(FieldsOf(FormOf(await OpenPage("/" + command))));
        }

        // A page opened while the file was right, its Save pressed after the file got its error
        [TestCaseSource(nameof(CommandsWithConfigurations))]
        public async Task SaveIsRefused(Operation command)
        {
            var page = await OpenPage(PagesTest.AddressOf(command));
            BreakTheConfigurationsFile();

            using var response = await Press(OverwriteButtonOf(page));

            var after = await PageAfter(response);
            ErrorsOf(after).Should().ContainSingle().Which.Should().StartWith(ErrorStart);
            MessagesOf(after).Should().BeEmpty();
            File.ReadAllText(ConfigurationsFilePath).Should().Be(FileWithAnError);
            File.Exists(PreviousVersionPath).Should().BeFalse();
        }

        [TestCaseSource(nameof(CommandsWithConfigurations))]
        public async Task SaveAsIsRefused(Operation command)
        {
            var page = await OpenPage(PagesTest.AddressOf(command));
            Fill(FormOf(page), "SaveAsName", "saved-as");
            BreakTheConfigurationsFile();

            using var response = await Press(SaveAsButtonOf(page));

            var after = await PageAfter(response);
            ErrorsOf(after).Should().ContainSingle().Which.Should().StartWith(ErrorStart);
            MessagesOf(after).Should().BeEmpty();
            File.ReadAllText(ConfigurationsFilePath).Should().Be(FileWithAnError);
            File.Exists(PreviousVersionPath).Should().BeFalse();
        }

        // As the page's script sends it to one of the popup's handlers, for a new action's configuration
        private async Task<HttpResponseMessage> SendToPopup(string handler, IEnumerable<KeyValuePair<string, string>> fields)
        {
            using var content = new FormUrlEncodedContent(fields.Append(new("type", "rename")).Append(new("name", "")));
            return await client.PostAsync("/Import?handler=" + handler, content);
        }

        // An import made on the page needs it, for an action's own configuration
        [Test]
        public async Task TheImportPagesPopupMakesANewActionsConfiguration()
        {
            BreakTheConfigurationsFile();
            var page = await OpenPage("/Import");
            var popup = (IHtmlFormElement)page.GetElementById("ActionConfigForm")!;
            var securityCode = new KeyValuePair<string, string>("__RequestVerificationToken", ValueOf(popup, "__RequestVerificationToken"));

            using var fields = await SendToPopup("ActionConfigFields", [securityCode]);
            fields.StatusCode.Should().Be(HttpStatusCode.OK);
            page.GetElementById("ActionConfigFields")!.InnerHtml = await fields.Content.ReadAsStringAsync();
            Fill(popup, "ActionConfig.FilenamePattern", "own_{name}");
            var sent = popup.Elements.OfType<IHtmlInputElement>().Where(input => !string.IsNullOrEmpty(input.Name) && input.Type is not ("checkbox" or "submit" or "button"))
                .Select(input => new KeyValuePair<string, string>(input.Name!, input.Value));
            using var ok = await SendToPopup("TakeActionConfig", sent);

            ok.StatusCode.Should().Be(HttpStatusCode.OK);
            var answer = JObject.Parse(await ok.Content.ReadAsStringAsync());
            answer["errors"].Should().BeNull();
            ((string?)answer["configuration"]!["FilenamePattern"]).Should().Be("own_{name}");
            ((bool)answer["changed"]!).Should().BeTrue();
        }
    }
}
