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
    // A web started with an empty configurations file setting, as a new install has it: the file in the system's place for the
    // user's settings, the test's own here (see WebTestBase.TestPlatform), made from the initial one on the first start
    public class DefaultConfigurationsFileTest : WebTestBase
    {
        protected override string ConfigurationsFileName => Path.Combine("ApplicationData", "FDR", ConfigService.FileName);

        private const string InitialConfigurations = """{ "FormatVersion": 1, "RenameConfigs": { "initial-rename": { "FilenamePattern": "{name}" } } }""";

        protected override void WriteTestFiles()
        {
            File.WriteAllText(Path.Combine(tempFolderPath, ConfigService.InitialFileName), InitialConfigurations);
            WriteTheSettingsFile("");
        }

        [Test]
        public async Task TheWebUsesTheFileInTheSystemsPlaceMadeFromTheInitialOne()
        {
            var page = await OpenPage("/Settings?tab=general");

            ConfigServiceOfTheWeb.ConfigPath.Should().Be(Path.Combine(TestPlatform.ApplicationDataFolderPath, "FDR", ConfigService.FileName));
            File.ReadAllText(ConfigurationsFilePath).Should().Be(InitialConfigurations);
            ErrorsOf(page).Should().BeEmpty();
            ((IHtmlInputElement)page.QuerySelector("[name='FileSetting']")!).Value.Should().BeEmpty();
            page.QuerySelectorAll("table[data-section='RenameConfigs'] tbody tr").Select(row => row.GetAttribute("data-name")).Should().Equal("initial-rename");
        }

        // As the page asks for its "Default path:": the file in use
        [Test]
        public async Task ThePlaceOfTheEmptySettingIsTheFileInUse()
        {
            using var response = await client.GetAsync("/Settings?handler=FilePlace&setting=");

            var answer = JObject.Parse(await response.Content.ReadAsStringAsync());
            ((string?)answer["path"]).Should().Be(ConfigurationsFilePath);
            ((bool)answer["exists"]!).Should().BeTrue();
        }
    }
}
