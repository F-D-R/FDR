using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using FDR.Tools.Library;
using NUnit.Framework;

namespace FDR.Web.Test
{
    // -configfile, which "fdr -web -configfile" passes on, wins over the one appsettings.json names
    public class ConfigFileArgumentTest : WebTestBase
    {
        protected override string ConfigurationsFileName => "from-argument.json";

        protected override string[] Arguments => [CommandLine.NameOf(CommandLineOption.ConfigFile), ConfigurationsFilePath];

        protected override string TestConfigurations => $$"""
            {
              "FormatVersion": 1,
              "RateSettings": {{TestRateSettings}},
              "RenameConfigs": { "from-argument": { "FilenamePattern": "{name}" } }
            }
            """;

        protected override void WriteTestFiles()
        {
            base.WriteTestFiles();
            File.WriteAllText(Path.Combine(tempFolderPath, ConfigService.FileName), """
                {
                  "FormatVersion": 1,
                  "RenameConfigs": { "from-settings": { "FilenamePattern": "{name}" } }
                }
                """);
        }

        [SetUp]
        public void WriteTheConfigurationsFresh() => WriteTheConfigurationsFile(TestConfigurations);

        [Test]
        public async Task ThePagesOfferTheConfigurationsOfTheFileGiven()
        {
            var page = await OpenPage("/Rename");

            page.QuerySelectorAll("#ConfigKey option").Select(option => option.GetAttribute("value")).Should().Equal("", "from-argument");
        }

        [Test]
        public async Task TheSettingsPageSaysTheWebUsesTheFileGiven()
        {
            var page = await OpenPage("/Settings?tab=general");

            page.QuerySelectorAll("#general .form-text").Select(note => note.TextContent.Trim()).Should()
                .Contain($"This web was started with {CommandLine.NameOf(CommandLineOption.ConfigFile)}, so it uses {Path.GetFullPath(ConfigurationsFilePath)} until it starts again without it.");
        }

        // Moved elsewhere, the file given would be missing, not started afresh, as a -configfile is never created
        [Test]
        public async Task TheWarningOnAFileWithAnErrorDoesntSayToMoveTheFileGiven()
        {
            BreakTheConfigurationsFile();

            var page = await OpenPage("/Settings?tab=general");

            page.QuerySelectorAll("#general .alert-warning li").Select(item => item.TextContent.Trim()).Should().Equal("Fix the file where its error says.", "Choose another configurations file below.");
        }
    }
}
