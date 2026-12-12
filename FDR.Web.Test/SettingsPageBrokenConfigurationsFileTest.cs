using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AwesomeAssertions;
using FDR.Tools.Library;
using FDR.Web.Pages;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FDR.Web.Test
{
    // The Settings page while the configurations file has an error, e.g. one edited by hand after the web started: the General
    // tab's warning, bringing back the previous version, and what can be saved meanwhile (the command pages are in
    // BrokenConfigurationsFileTest). A test takes a configurations file that's there instead, so the guard takes any file in
    // the test's folder here, and the setting is set back after each test; never an empty setting, which names the user's real
    // configurations file.
    public class SettingsPageBrokenConfigurationsFileTest : WebTestBase
    {
        private const string Address = "/Settings?tab=general";

        private const string Moved = "moved";

        private string MovedFilePath => Path.Combine(tempFolderPath, Moved, ConfigService.FileName);

        private string SettingsFilePath => Path.Combine(tempFolderPath, ConfigService.SettingsFileName);

        private static readonly string[] WaysOut = ["Fix the file where its error says.", "Move it elsewhere: the program then starts again from its initial configurations.", "Choose another configurations file below."];

        protected override bool IsTheTestsOwn(string configurationsFilePath)
        {
            var relative = Path.GetRelativePath(tempFolderPath, configurationsFilePath);
            return !Path.IsPathRooted(relative) && !relative.StartsWith("..");
        }

        [SetUp]
        public void StartWithTheFilesAsTheyShouldBe()
        {
            WriteTheConfigurationsFile(TestConfigurations);
            WriteTheSettingsFile(ConfigurationsFilePath);
            if (Directory.Exists(Path.Combine(tempFolderPath, Moved))) Directory.Delete(Path.Combine(tempFolderPath, Moved), true);
            if (File.Exists(PreviousVersionPath)) File.Delete(PreviousVersionPath);
        }

        // After the guard looked at the file the test left the web with
        [TearDown]
        public async Task SetTheSettingBack()
        {
            await CheckTheConfigurationsFile();
            ConfigServiceOfTheWeb.ChangeFileSetting(ConfigurationsFilePath);
        }

        private static string TextOf(IElement element) => string.Join(" ", element.TextContent.Split((char[]?)null, System.StringSplitOptions.RemoveEmptyEntries));

        private static IElement? WarningOf(IHtmlDocument page) => page.QuerySelector("#general .alert-warning");

        private static string ParagraphOf(IElement warning) => TextOf(warning.QuerySelector("p")!);

        private static string[] WaysOutOf(IElement warning) => warning.QuerySelectorAll("li").Select(TextOf).ToArray();

        private static IHtmlButtonElement? BringBackButtonOf(IHtmlDocument page) => (IHtmlButtonElement?)page.QuerySelector("button[formaction*='handler=BringBack']");

        private static string[] RenameConfigurationsOf(IHtmlDocument page) => page.QuerySelectorAll("table[data-section='RenameConfigs'] tbody tr").Select(row => row.GetAttribute("data-name")!).ToArray();

        private string? FileSettingWritten => (string?)JObject.Parse(File.ReadAllText(SettingsFilePath))[ConfigService.FileSetting];

        // Save pressed, with the field as the user filled it in, and the configurations' changes the page's script sends
        private async Task<IHtmlDocument> Save(IHtmlDocument page, string? field, string? value, string changes)
        {
            var form = (IHtmlFormElement)page.GetElementById("SettingsForm")!;
            if (field != null) Fill(form, field, value!);
            ((IHtmlInputElement)form.Elements.Single(element => element.GetAttribute("name") == "Changes")).Value = changes;
            using var response = await SendForm(form);
            return await PageAfter(response);
        }

        [Test]
        public async Task TheGeneralTabOffersThePreviousVersionThatLoads()
        {
            WriteThePreviousVersion(TestConfigurations);
            BreakTheConfigurationsFile();

            var page = await OpenPage(Address);

            var warning = WarningOf(page)!;
            ParagraphOf(warning).Should().Be("The previous version of the configurations file, from 2026-12-01 10:20, can be loaded: 1 import, 1 convert, 1 rename and 1 resize configurations.");
            WaysOutOf(warning).Should().BeEmpty();
            BringBackButtonOf(page).Should().NotBeNull();
        }

        [Test]
        public async Task APreviousVersionWithAnErrorIsNamedWithItsError()
        {
            WriteThePreviousVersion(FileWithAnError);
            BreakTheConfigurationsFile();

            var page = await OpenPage(Address);

            var warning = WarningOf(page)!;
            ParagraphOf(warning).Should().StartWith($"The previous version of the configurations file, from 2026-12-01 10:20, can't be loaded either: The configurations file {PreviousVersionPath} has an error: ");
            WaysOutOf(warning).Should().Equal(WaysOut);
            BringBackButtonOf(page).Should().BeNull();
        }

        [Test]
        public async Task WithoutAPreviousVersionTheWaysOutAreNamed()
        {
            BreakTheConfigurationsFile();

            var page = await OpenPage(Address);

            var warning = WarningOf(page)!;
            ParagraphOf(warning).Should().Be("There's no previous version of the configurations file to bring back.");
            WaysOutOf(warning).Should().Equal(WaysOut);
            BringBackButtonOf(page).Should().BeNull();
        }

        // Bringing back the previous version would lose what the newer version wrote
        [Test]
        public async Task AFileOfANewerVersionHasNoWarning()
        {
            WriteThePreviousVersion(TestConfigurations);
            WriteTheConfigurationsFile("""{ "FormatVersion": 99 }""");

            var page = await OpenPage(Address);

            WarningOf(page).Should().BeNull();
            ErrorsOf(page).Should().Equal($"The predefined configurations can't be loaded: The configurations file {ConfigurationsFilePath} was saved by a newer version, in format 99, and this version reads up to format {AppConfig.CurrentFormatVersion}. Update to a newer version to use it.");
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task TheOtherTabsSayTheyCantBeShown(bool previousVersionLoads)
        {
            if (previousVersionLoads) WriteThePreviousVersion(TestConfigurations);
            BreakTheConfigurationsFile();

            var page = await OpenPage(Address);

            var bringBack = previousVersionLoads ? " The General tab can bring back their previous version." : "";
            foreach (var tab in SettingsModel.ConfigTabs)
                TextOf(page.GetElementById(tab.TypeName)!).Should().Be("The configurations can't be shown, as they can't be loaded." + bringBack, tab.Title);
            TextOf(page.GetElementById(SettingsModel.VariablesTab)!).Should().Be("The variables can't be shown, as the configurations can't be loaded." + bringBack);
        }

        // They're in the file
        [Test]
        public async Task TheWebAddressTheCentralFileAndCopyingWait()
        {
            BreakTheConfigurationsFile();

            var page = await OpenPage(Address);

            page.QuerySelector("[name='WebAddress']")!.HasAttribute("disabled").Should().BeTrue();
            page.QuerySelector("[name='CentralFile']")!.HasAttribute("disabled").Should().BeTrue();
            page.GetElementById("CopyFromFile")!.HasAttribute("disabled").Should().BeTrue();
            page.QuerySelector("[name='FileSetting']")!.HasAttribute("disabled").Should().BeFalse();
        }

        // The file with the error is kept as the previous version, so nothing is lost
        [Test]
        public async Task BringBackPutsThePreviousVersionBack()
        {
            WriteThePreviousVersion(TestConfigurations);
            BreakTheConfigurationsFile();
            var page = await OpenPage(Address);

            using var response = await Press(BringBackButtonOf(page)!);

            var after = await PageAfter(response);
            MessagesOf(after).Should().Contain($"Brought back the previous version, from 2026-12-01 10:20. The file that had the error is kept as {PreviousVersionPath}, until the next save replaces it.");
            ErrorsOf(after).Should().BeEmpty();
            WarningOf(after).Should().BeNull();
            RenameConfigurationsOf(after).Should().Equal("test-rename");
            File.ReadAllText(ConfigurationsFilePath).Should().Be(TestConfigurations);
            File.ReadAllText(PreviousVersionPath).Should().Be(FileWithAnError);
        }

        // By another program, after the page showed them
        [TestCase("the file")]
        [TestCase("the previous version")]
        [TestCase("the previous version deleted")]
        public async Task BringBackIsRefusedWhenAFileChangedMeanwhile(string changed)
        {
            WriteThePreviousVersion(TestConfigurations);
            BreakTheConfigurationsFile();
            var page = await OpenPage(Address);
            if (changed == "the file") WriteTheConfigurationsFile(FileWithAnError + " ");
            if (changed == "the previous version") WriteThePreviousVersion(TestConfigurations.Replace("test_{name}", "other_{name}"));
            if (changed == "the previous version deleted") File.Delete(PreviousVersionPath);
            var file = File.ReadAllText(ConfigurationsFilePath);

            using var response = await Press(BringBackButtonOf(page)!);

            ErrorsOf(await PageAfter(response)).Should().Contain("Nothing was brought back, as another program meanwhile changed the configurations file or its previous version. The page shows them as they are now.");
            File.ReadAllText(ConfigurationsFilePath).Should().Be(file);
        }

        // Read-only, as in SaveTest; Windows' only
        [Test]
        [Platform("Win")]
        public async Task BringBackSaysWhenTheFileCantBeWritten()
        {
            WriteThePreviousVersion(TestConfigurations);
            BreakTheConfigurationsFile();
            var page = await OpenPage(Address);
            File.SetAttributes(ConfigurationsFilePath, FileAttributes.ReadOnly);
            try
            {
                using var response = await Press(BringBackButtonOf(page)!);

                ErrorsOf(await PageAfter(response)).Should().Contain(error => error.StartsWith("The previous version couldn't be brought back: "));
                File.ReadAllText(ConfigurationsFilePath).Should().Be(FileWithAnError);
                File.ReadAllText(PreviousVersionPath).Should().Be(TestConfigurations);
                LeftoversOfAWrite.Should().BeEmpty();
            }
            finally
            {
                File.SetAttributes(ConfigurationsFilePath, FileAttributes.Normal);
            }
        }

        // From a page opened while the file was right, as the page's script asks
        [Test]
        public async Task CopyFromAFileSaysTheFilesError()
        {
            var page = await OpenPage(Address);
            BreakTheConfigurationsFile();
            var form = (IHtmlFormElement)page.GetElementById("SettingsForm")!;
            var token = ((IHtmlInputElement)form.Elements.Single(element => element.GetAttribute("name") == "__RequestVerificationToken")).Value;
            using var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token, ["path"] = Path.Combine(tempFolderPath, "other.json") });

            using var response = await client.PostAsync("/Settings?handler=Compare", content);

            response.EnsureSuccessStatusCode();
            ((string?)JObject.Parse(await response.Content.ReadAsStringAsync())["error"]).Should().StartWith($"The predefined configurations can't be loaded: The configurations file {ConfigurationsFilePath} has an error: ");
        }

        // As it is, the way out the warning names
        [Test]
        public async Task SaveTakesAnotherConfigurationsFileThatsThere()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(MovedFilePath)!);
            File.WriteAllText(MovedFilePath, """{ "FormatVersion": 1, "RenameConfigs": { "moved-rename": { "FilenamePattern": "moved_{name}" } } }""");
            BreakTheConfigurationsFile();
            var page = await OpenPage(Address);

            var after = await Save(page, "FileSetting", MovedFilePath, "{}");

            MessagesOf(after).Should().Equal($"Saved the changes. The configurations file is {MovedFilePath} now, with the configurations it had.");
            ConfigServiceOfTheWeb.ConfigPath.Should().Be(MovedFilePath);
            WarningOf(after).Should().BeNull();
            RenameConfigurationsOf(after).Should().Equal("moved-rename");
            File.ReadAllText(ConfigurationsFilePath).Should().Be(FileWithAnError);
        }

        // The file with the error isn't copied there; moving it elsewhere starts afresh
        [Test]
        public async Task ANewPlaceIsRefused()
        {
            BreakTheConfigurationsFile();
            var page = await OpenPage(Address);

            var after = await Save(page, "FileSetting", MovedFilePath, "{}");

            ErrorsOf(after).Should().Contain(error => error.StartsWith($"Nothing was saved: The configurations can't be copied to {MovedFilePath}: The configurations file {ConfigurationsFilePath} has an error: "));
            File.Exists(MovedFilePath).Should().BeFalse();
            FileSettingWritten.Should().Be(ConfigurationsFilePath);
            ConfigServiceOfTheWeb.ConfigPath.Should().Be(ConfigurationsFilePath);
        }

        // Made on a page opened while the file was right; they're saved together or not at all
        [TestCase("the web address")]
        [TestCase("a deleted configuration")]
        [TestCase("with the configurations file")]
        public async Task AChangeMadeBeforeTheFileGotItsErrorIsntSaved(string change)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(MovedFilePath)!);
            File.WriteAllText(MovedFilePath, """{ "FormatVersion": 1 }""");
            var page = await OpenPage(Address);
            var row = page.QuerySelectorAll("table[data-section='ConvertConfigs'] tbody tr").Single(row => row.GetAttribute("data-name") == "test-convert");
            var delete = JsonConvert.SerializeObject(new { Deletes = new[] { new { Section = "ConvertConfigs", Name = "test-convert", Fingerprint = row.GetAttribute("data-fingerprint") } } });
            BreakTheConfigurationsFile();

            var after = change switch
            {
                "the web address" => await Save(page, "WebAddress", "http://localhost:5080", "{}"),
                "a deleted configuration" => await Save(page, null, null, delete),
                _ => await Save(page, "FileSetting", MovedFilePath, delete)
            };

            ErrorsOf(after).Should().Contain("Nothing was saved, as the configurations can't be loaded any more.");
            File.ReadAllText(ConfigurationsFilePath).Should().Be(FileWithAnError);
            ConfigServiceOfTheWeb.ConfigPath.Should().Be(ConfigurationsFilePath);
        }
    }
}
