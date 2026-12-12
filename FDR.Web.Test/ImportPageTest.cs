using System.IO;
using System.Threading.Tasks;
using AngleSharp.Html.Dom;
using AwesomeAssertions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FDR.Web.Test
{
    // The Import page's own parts. The actions and the rules aren't fields of their own: the page's script keeps each list in a
    // hidden field as JSON. A test changes the list the page itself put there, as the script would, and sends the form; the
    // script's own part is for browser tests. The rules only pick an import configuration for a card when the command line is
    // given none, so here they're only saved. The popup that edits an action's configuration is in ImportPageTest.Popup.cs,
    // the destination root's variables in ImportPageTest.DestinationRoot.cs.
    public partial class ImportPageTest : WebTestBase
    {
        private const string Address = "/Import?config=test-import";

        private const string SavedActions = """[{"Type":"rename","Config":"test-rename"}]""";

        // With a rule, so a test can empty the rules
        protected override string TestConfigurations
        {
            get
            {
                var configurations = JObject.Parse(base.TestConfigurations);
                configurations["ImportConfigs"]!["test-import"]!["Rules"] = JArray.Parse("""[{"Type":"contains_folder","Param":"???CANON"}]""");
                return configurations.ToString();
            }
        }

        [SetUp]
        public void WriteTheConfigurationsFresh() => WriteTheConfigurationsFile(TestConfigurations);

        // A card with a photo, and the destination root, which has to be there, as a share is; with the photo's date folder. The
        // destination root is emptied, as the configuration names the same one for every test.
        private (string Dcim, string DateFolder) WriteCard()
        {
            var dcim = NewFolder("card", "DCIM");
            RunsFromTheCommandPagesTest.WriteJpg(NewFolder("card", "DCIM", "100CANON"), "IMG_0001.JPG");
            var destination = Path.Combine(tempFolderPath, "destination");
            if (Directory.Exists(destination)) Directory.Delete(destination, true);
            return (dcim, Path.Combine(NewFolder("destination"), RunsFromTheCommandPagesTest.Taken.ToString("yyyyMMdd")));
        }

        // The page's list, as JSON without spaces
        private static string ListOf(IHtmlFormElement form, string field) => JToken.Parse(ValueOf(form, field)).ToString(Formatting.None);

        private string SavedListOf(string setting) => TheConfigurationsFile["ImportConfigs"]!["test-import"]![setting]!.ToString(Formatting.None);

        // The actions the page shows for the saved configuration, opened again, as the web holds them
        private async Task<string> ActionsShownAfterwards() => ListOf(FormOf(await OpenPage(Address)), "ActionsAsJson");

        [Test]
        public async Task ARunRunsThePagesActionsRatherThanTheSavedOnes()
        {
            var (dcim, dateFolder) = WriteCard();

            var (_, output) = await Run(Address, form =>
            {
                Fill(form, "Folder", dcim);
                ListOf(form, "ActionsAsJson").Should().Be(SavedActions);
                // The saved rename removed, a hash added
                Fill(form, "ActionsAsJson", """[{"Type":"hash"}]""");
            });

            ShouldHaveEndedWell(output);
            RunsFromTheCommandPagesTest.NamesIn(dateFolder).Should().Equal("100CANON_IMG_0001.JPG");
            File.Exists(Path.Combine(dateFolder, ".100CANON_IMG_0001.JPG.md5")).Should().BeTrue();
            (await ActionsShownAfterwards()).Should().Be(SavedActions);
            SavedListOf("Actions").Should().Be(SavedActions);
        }

        [Test]
        public async Task RunNoActionsCopiesThePhotosAndRunsNone()
        {
            var (dcim, dateFolder) = WriteCard();

            var (_, output) = await Run(Address, form =>
            {
                Fill(form, "Folder", dcim);
                Tick(form, "NoActions", true);
            });

            ShouldHaveEndedWell(output);
            RunsFromTheCommandPagesTest.NamesIn(dateFolder).Should().Equal("100CANON_IMG_0001.JPG");
            (await ActionsShownAfterwards()).Should().Be(SavedActions);
            SavedListOf("Actions").Should().Be(SavedActions);
        }

        // A row whose type takes a configuration and has none chosen has a configuration of its own in the browser (step 5b),
        // so the web's own check is what's left for a list sent without it
        [TestCase("""[{"Type":"rename","Config":"test-rename"},{"Type":""}]""", "Choose a type for action 2.")]
        [TestCase("""[{"Type":"rename","Config":""}]""", "Choose a configuration for action 1.")]
        [TestCase("""[{"Type":"rename","Config":"not-there"}]""", "The rename action's Config \"not-there\" isn't one of the RenameConfigs! Add it there, or correct the name.")]
        [TestCase("""[{"Type":"cleanup"}]""", "Cleanup can't be an import's action.")]
        [TestCase("""{"Type":"hash"}""", "The actions couldn't be read.")]
        [TestCase("""[{"Type":"rename","Config":{"Name":"test-rename"}}]""", "The actions couldn't be read.")]
        public async Task ARunOfActionsThatCantRunIsRefused(string actions, string error)
        {
            var (dcim, _) = WriteCard();
            var form = FormOf(await OpenPage(Address));
            Fill(form, "Folder", dcim);
            Fill(form, "ActionsAsJson", actions);
            var runCount = RunsOfTheWeb.GetAll().Count;

            using var response = await SendForm(form);

            ErrorsOf(await PageAfter(response)).Should().Equal(error);
            RunsOfTheWeb.GetAll().Count.Should().Be(runCount, "no run should start");
        }

        // An emptied list too, which is why each list is sent in one field: an empty list of fields wouldn't be sent at all
        [TestCase("ActionsAsJson", "Actions", """[{"Type":"hash"},{"Type":"rename","Config":"test-rename"}]""")]
        [TestCase("ActionsAsJson", "Actions", "[]")]
        [TestCase("RulesAsJson", "Rules", """[{"Type":"contains_file","Param":"*.CR3"},{"Type":"volume_label","Param":"EOS_DIGITAL"}]""")]
        [TestCase("RulesAsJson", "Rules", "[]")]
        public async Task SaveWritesThePagesList(string field, string setting, string list)
        {
            var page = await OpenPage(Address);
            Fill(FormOf(page), field, list);

            using var response = await Press(OverwriteButtonOf(page));

            MessagesOf(await PageAfter(response)).Should().ContainSingle().Which.Should().StartWith("Saved the import configuration \"test-import\"");
            SavedListOf(setting).Should().Be(list);
        }

        [TestCase("RulesAsJson", """[{"Type":"contains_file","Param":""}]""", "Rule parameter cannot be empty!")]
        [TestCase("RulesAsJson", """[{"Type":"contains_file","Param":"*.CR3"}""", "The rules couldn't be read.")]
        [TestCase("ActionsAsJson", """[{"Type":"cleanup"}]""", "Cleanup can't be an import's action.")]
        public async Task AListThatDoesntPassItsCheckIsNotSaved(string field, string list, string error)
        {
            var before = File.ReadAllText(ConfigurationsFilePath);
            var page = await OpenPage(Address);
            Fill(FormOf(page), field, list);

            using var response = await Press(OverwriteButtonOf(page));

            var after = await PageAfter(response);
            ErrorsOf(after).Should().Equal(error);
            MessagesOf(after).Should().BeEmpty();
            File.ReadAllText(ConfigurationsFilePath).Should().Be(before);
        }

        // As a newer version may write one, which the page's list keeps with the action
        [Test]
        public async Task AnActionsSettingThePageDoesntShowIsKept()
        {
            ChangeTheConfigurationsFile(configurations => configurations["ImportConfigs"]!["test-import"]!["Actions"]![0]!["SettingOfANewerVersion"] = "kept");
            var page = await OpenPage(Address);
            Fill(FormOf(page), "ImportConfig.DateFormat", "yyyy-MM-dd");

            using var response = await Press(OverwriteButtonOf(page));

            MessagesOf(await PageAfter(response)).Should().ContainSingle().Which.Should().StartWith("Saved the import configuration \"test-import\"");
            SavedListOf("Actions").Should().Be("""[{"Type":"rename","Config":"test-rename","SettingOfANewerVersion":"kept"}]""");
        }

        // The dropdown and the import wizard show the name, so a copy gets one of its own, as a copied file does
        [TestCase("test-import", "test-import - Copy")]
        [TestCase("TEST-IMPORT", "TEST-IMPORT - Copy")]
        [TestCase("card import", "card import")]
        public async Task SaveAsGivesTheCopyANameOfItsOwn(string typed, string saved)
        {
            var page = await OpenPage(Address);
            Fill(FormOf(page), "ImportConfig.Name", typed);
            Fill(FormOf(page), "SaveAsName", "copy");

            using var response = await Press(SaveAsButtonOf(page));

            MessagesOf(await PageAfter(response)).Should().ContainSingle().Which.Should().StartWith("Saved the import configuration \"copy\"");
            ((string?)TheConfigurationsFile["ImportConfigs"]!["copy"]!["Name"]).Should().Be(saved);
            ((string?)TheConfigurationsFile["ImportConfigs"]!["test-import"]!["Name"]).Should().Be("test-import");
        }

        [Test]
        public async Task SaveAsCountsTheCopies()
        {
            foreach (var copy in new[] { "copy-1", "copy-2" })
            {
                var page = await OpenPage(Address);
                Fill(FormOf(page), "SaveAsName", copy);
                using var response = await Press(SaveAsButtonOf(page));
                MessagesOf(await PageAfter(response)).Should().ContainSingle().Which.Should().StartWith($"Saved the import configuration \"{copy}\"");
            }

            ((string?)TheConfigurationsFile["ImportConfigs"]!["copy-1"]!["Name"]).Should().Be("test-import - Copy");
            ((string?)TheConfigurationsFile["ImportConfigs"]!["copy-2"]!["Name"]).Should().Be("test-import - Copy (2)");
        }
    }
}
