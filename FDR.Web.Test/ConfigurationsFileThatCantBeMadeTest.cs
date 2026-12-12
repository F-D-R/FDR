using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AngleSharp.Html.Dom;
using AwesomeAssertions;
using FDR.Tools.Library;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FDR.Web.Test
{
    // A web started while its configurations file isn't there and can't be made from the initial one, e.g. on a drive that
    // isn't plugged in: here in a folder under a file, which no computer can make. The web starts all the same, so the
    // Settings page can choose another place. A test moves the file setting, so the guard takes any file in the test's folder
    // here, and the setting is set back after each test.
    public class ConfigurationsFileThatCantBeMadeTest : WebTestBase
    {
        private const string AFile = "a-file";

        private const string Moved = "moved";

        protected override string ConfigurationsFileName => Path.Combine(AFile, ConfigService.FileName);

        private string MovedFilePath => Path.Combine(tempFolderPath, Moved, ConfigService.FileName);

        private string SettingsFilePath => Path.Combine(tempFolderPath, ConfigService.SettingsFileName);

        // As an install has it, so the configurations file isn't missing only for want of it
        private const string InitialConfigurations = """{ "FormatVersion": 1, "RenameConfigs": { "initial-rename": { "FilenamePattern": "{name}" } } }""";

        protected override void WriteTestFiles()
        {
            File.WriteAllText(Path.Combine(tempFolderPath, AFile), "");
            File.WriteAllText(Path.Combine(tempFolderPath, ConfigService.InitialFileName), InitialConfigurations);
            WriteTheSettingsFile(ConfigurationsFilePath);
        }

        protected override bool IsTheTestsOwn(string configurationsFilePath)
        {
            var relative = Path.GetRelativePath(tempFolderPath, configurationsFilePath);
            return !Path.IsPathRooted(relative) && !relative.StartsWith("..");
        }

        // Without the moved file, so none is copied back
        [TearDown]
        public async Task SetTheSettingBack()
        {
            await CheckTheConfigurationsFile();
            if (Directory.Exists(Path.Combine(tempFolderPath, Moved))) Directory.Delete(Path.Combine(tempFolderPath, Moved), true);
            ConfigServiceOfTheWeb.ChangeFileSetting(ConfigurationsFilePath);
        }

        private const string CantBeLoaded = "The predefined configurations can't be loaded: ";

        [TestCase("/Rename")]
        [TestCase("/Settings?tab=general")]
        public async Task ThePagesSayTheConfigurationsCantBeLoaded(string address)
        {
            var page = await OpenPage(address);

            ErrorsOf(page).Should().ContainSingle().Which.Should().StartWith(CantBeLoaded).And.Contain(Path.Combine(tempFolderPath, AFile));
            File.Exists(ConfigurationsFilePath).Should().BeFalse();
        }

        // Not a file with an error, so no previous version is offered
        [Test]
        public async Task TheSettingsPageLetsAnotherPlaceBeChosen()
        {
            var page = await OpenPage("/Settings?tab=general");

            page.QuerySelector("#general .alert-warning").Should().BeNull();
            page.QuerySelector("[name='FileSetting']")!.HasAttribute("disabled").Should().BeFalse();
            ((IHtmlInputElement)page.QuerySelector("[name='FileSetting']")!).Value.Should().Be(ConfigurationsFilePath);
        }

        // Started from the initial configurations, as there are none to take along
        [Test]
        public async Task AnotherPlaceStartsFromTheInitialConfigurations()
        {
            var page = await OpenPage("/Settings?tab=general");
            var form = (IHtmlFormElement)page.GetElementById("SettingsForm")!;
            Fill(form, "FileSetting", MovedFilePath);
            ((IHtmlInputElement)form.Elements.Single(element => element.GetAttribute("name") == "Changes")).Value = "{}";

            using var response = await SendForm(form);

            var after = await PageAfter(response);
            MessagesOf(after).Should().Equal($"Saved the changes. The configurations file is {MovedFilePath} now.");
            ErrorsOf(after).Should().BeEmpty();
            after.QuerySelectorAll("table[data-section='RenameConfigs'] tbody tr").Select(row => row.GetAttribute("data-name")).Should().Equal("initial-rename");
            ((string?)JObject.Parse(File.ReadAllText(SettingsFilePath))[ConfigService.FileSetting]).Should().Be(MovedFilePath);
            ConfigServiceOfTheWeb.ConfigPath.Should().Be(MovedFilePath);
        }
    }
}
