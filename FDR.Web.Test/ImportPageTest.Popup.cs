using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using AngleSharp.Html.Dom;
using AwesomeAssertions;
using FDR.Tools.Library;
using Microsoft.AspNetCore.WebUtilities;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FDR.Web.Test
{
    // The popup that edits an action's configuration, and the configurations edited or made on the page: a run runs them as
    // they are, and only Save writes them, with the import. The page's script opens the popup with the fields the web gives for
    // the configuration, sends them back at OK to be checked, and puts the answer into a list in a hidden field. A test does
    // what the script does, the whole way for what a user does; what only a broken page could send, it writes into the lists.
    public partial class ImportPageTest
    {
        private const string Prefix = "ActionConfig.";

        private static string SectionOf(string type) => FDR.Tools.Library.Action.SectionOf(Enum.Parse<ActionType>(type))!;

        private static string FingerprintOf(string section, JToken configuration) => ConfigService.Fingerprint((ConfigPartBase)configuration.ToObject(AppConfig.ConfigurationTypeOf(section))!);

        private string FingerprintInTheFile(string section, string name) => FingerprintOf(section, TheConfigurationsFile[section]![name]!);

        private string? SavedPatternOf(string name) => (string?)TheConfigurationsFile["RenameConfigs"]![name]?["FilenamePattern"];

        private static IHtmlFormElement PopupOf(IHtmlDocument page) => (IHtmlFormElement)page.GetElementById("ActionConfigForm")!;

        // As the page's script sends it to one of the popup's handlers: the given fields, with the action's type, the
        // configuration's name and the configuration as edited on the page, if it was
        private async Task<HttpResponseMessage> SendToPopup(string handler, IEnumerable<KeyValuePair<string, string>> fields, string type, string name, string? edited)
        {
            var sent = fields.Append(new("type", type)).Append(new("name", name));
            if (edited != null) sent = sent.Append(new("edited", edited));
            using var content = new FormUrlEncodedContent(sent);
            return await client.PostAsync("/Import?handler=" + handler, content);
        }

        private static KeyValuePair<string, string> SecurityCodeOf(IHtmlDocument page) => new("__RequestVerificationToken", ValueOf(PopupOf(page), "__RequestVerificationToken"));

        // The popup as it opens: the fields the web gives go into its form on the page; with the fingerprint of the configuration
        // as saved, none for one the file doesn't have
        private async Task<(IHtmlFormElement Popup, string? LoadedFingerprint)> OpenPopup(IHtmlDocument page, string type, string name, string? edited)
        {
            using var response = await SendToPopup("ActionConfigFields", [SecurityCodeOf(page)], type, name, edited);
            response.StatusCode.Should().Be(HttpStatusCode.OK, "the popup should open");
            page.GetElementById("ActionConfigFields")!.InnerHtml = await response.Content.ReadAsStringAsync();
            return (PopupOf(page), response.Headers.TryGetValues("X-Loaded-Fingerprint", out var values) ? values.Single() : null);
        }

        // The popup's OK, which sends its form: the configuration with its text and whether it differs from the saved one, or
        // the errors with the fields they're of
        private async Task<JObject> PressOk(IHtmlFormElement popup, string type, string name, string? edited)
        {
            using var reader = new StreamReader(popup.GetSubmission()!.Body, Encoding.UTF8);
            var fields = QueryHelpers.ParseQuery(await reader.ReadToEndAsync()).SelectMany(field => field.Value.Select(value => new KeyValuePair<string, string>(field.Key, value!)));
            using var response = await SendToPopup("TakeActionConfig", fields, type, name, edited);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            return JObject.Parse(await response.Content.ReadAsStringAsync());
        }

        private async Task<(JObject Answer, string? LoadedFingerprint)> ChangedInThePopup(IHtmlDocument page, string type, string name, (string Field, string Value)[] changes)
        {
            var (popup, loadedFingerprint) = await OpenPopup(page, type, name, null);
            foreach (var (field, value) in changes) Fill(popup, Prefix + field, value);
            var answer = await PressOk(popup, type, name, null);
            answer["errors"].Should().BeNull("the popup should take the settings");
            return (answer, loadedFingerprint);
        }

        // A configuration an action names, edited in its popup as the user does it; the script puts it into the page's edited
        // ones, with the fingerprint the popup opened with
        private async Task EditInThePopup(IHtmlDocument page, string type, string name, params (string Field, string Value)[] changes)
        {
            var (answer, loadedFingerprint) = await ChangedInThePopup(page, type, name, changes);
            var section = SectionOf(type);
            var form = FormOf(page);
            var edited = new JArray(JArray.Parse(ValueOf(form, "EditedConfigsAsJson")).Where(edit => (string?)edit["Section"] != section || (string?)edit["Name"] != name));
            if ((bool)answer["changed"]!) edited.Add(new JObject { ["Section"] = section, ["Name"] = name, ["Configuration"] = answer["configuration"], ["LoadedFingerprint"] = loadedFingerprint });
            Fill(form, "EditedConfigsAsJson", edited.ToString(Formatting.None));
        }

        // An action's own configuration, without a name, edited in its popup; the script puts it into the row's place
        private async Task EditOwnInThePopup(IHtmlDocument page, int action, string type, params (string Field, string Value)[] changes)
        {
            var (answer, _) = await ChangedInThePopup(page, type, "", changes);
            var form = FormOf(page);
            var own = JArray.Parse(ValueOf(form, "UnnamedConfigsAsJson"));
            while (own.Count < JArray.Parse(ValueOf(form, "ActionsAsJson")).Count) own.Add(JValue.CreateNull());
            own[action] = new JObject { ["Type"] = type, ["Configuration"] = answer["configuration"] };
            Fill(form, "UnnamedConfigsAsJson", own.ToString(Formatting.None));
        }

        // The run the page's form starts, once it has ended
        private async Task<JObject> RunOf(IHtmlDocument page)
        {
            using var response = await SendForm(FormOf(page));
            return await OutputOf(await RunStartedBy(response));
        }

        // The configurations each action type's dropdowns offer, with their texts and the other imports that use them
        private static string ConfigsOfTheList(IHtmlDocument page, string type) => JObject.Parse(page.GetElementById("ActionsList")!.GetAttribute("data-configs")!)[type]!.ToString(Formatting.None);

        [TestCase("rename", "test-rename", "FilenamePattern", "test_{name}")]
        [TestCase("resize", "test-resize", "MaxWidth", "100")]
        [TestCase("convert", "test-convert", "ExtensionCase", (int)CharacterCasing.upper)]
        public async Task ThePopupOpensWithTheSavedSettings(string type, string name, string field, object shown)
        {
            var page = await OpenPage(Address);

            var (popup, loadedFingerprint) = await OpenPopup(page, type, name, null);

            ValueOf(popup, Prefix + field).Should().Be(shown.ToString());
            loadedFingerprint.Should().Be(FingerprintInTheFile(SectionOf(type), name));
            // The fields as shown are the saved settings, each of them
            var answer = await PressOk(popup, type, name, null);
            ((bool)answer["changed"]!).Should().BeFalse("nothing was changed");
            FingerprintOf(SectionOf(type), answer["configuration"]!).Should().Be(loadedFingerprint);
        }

        [Test]
        public async Task ThePopupOpensAgainWithTheSettingsEditedOnThePage()
        {
            var page = await OpenPage(Address);
            var (popup, _) = await OpenPopup(page, "rename", "test-rename", null);
            Fill(popup, Prefix + "FilenamePattern", "edited_{name}");
            var edited = (await PressOk(popup, "rename", "test-rename", null))["configuration"]!.ToString(Formatting.None);

            var (again, _) = await OpenPopup(page, "rename", "test-rename", edited);

            ValueOf(again, Prefix + "FilenamePattern").Should().Be("edited_{name}");
        }

        // So the page forgets the edit, and a save doesn't write it
        [Test]
        public async Task SettingsChangedBackToTheSavedOnesAreNoLongerChanged()
        {
            var page = await OpenPage(Address);
            var (popup, _) = await OpenPopup(page, "rename", "test-rename", null);
            Fill(popup, Prefix + "FilenamePattern", "edited_{name}");
            var edited = (await PressOk(popup, "rename", "test-rename", null))["configuration"]!.ToString(Formatting.None);
            var (again, _) = await OpenPopup(page, "rename", "test-rename", edited);
            Fill(again, Prefix + "FilenamePattern", "test_{name}");

            var answer = await PressOk(again, "rename", "test-rename", edited);

            ((bool)answer["changed"]!).Should().BeFalse();
        }

        // A name the file doesn't have, typed into the row, and an action's own configuration, without a name
        [TestCase("web")]
        [TestCase("")]
        public async Task ANewConfigurationStartsWithTheDefaultSettings(string name)
        {
            var page = await OpenPage(Address);

            var (popup, loadedFingerprint) = await OpenPopup(page, "rename", name, null);

            ValueOf(popup, Prefix + "FilenamePattern").Should().Be(new RenameConfig().FilenamePattern);
            loadedFingerprint.Should().BeNull("the file doesn't have it");
            var answer = await PressOk(popup, "rename", name, null);
            ((bool)answer["changed"]!).Should().BeTrue("the file doesn't have it");
            FingerprintOf("RenameConfigs", answer["configuration"]!).Should().Be(ConfigService.Fingerprint(new RenameConfig()));
        }

        [TestCase("hash", "", null, "There's no configuration to edit.")]
        [TestCase("rename", "a|b", null, "There's no configuration to edit.")]
        [TestCase("rename", "test-rename", "{", "The edited rename configuration \"test-rename\" couldn't be read.")]
        public async Task ThePopupDoesntOpenWithoutAConfigurationToEdit(string type, string name, string? edited, string error)
        {
            var page = await OpenPage(Address);

            using var response = await SendToPopup("ActionConfigFields", [SecurityCodeOf(page)], type, name, edited);

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await response.Content.ReadAsStringAsync()).Should().Be(error);
        }

        [TestCase("rename", "test-rename", "FilenamePattern", "popup_{name}", "popup_{name}")]
        [TestCase("resize", "test-resize", "MaxWidth", "200", "Fit in 200 x 100")]
        public async Task OkTakesTheChangedSettingsWithTheirText(string type, string name, string field, string value, string text)
        {
            var page = await OpenPage(Address);
            var (popup, _) = await OpenPopup(page, type, name, null);
            Fill(popup, Prefix + field, value);

            var answer = await PressOk(popup, type, name, null);

            ((bool)answer["changed"]!).Should().BeTrue();
            answer["configuration"]![field]!.ToString().Should().Be(value);
            ((string?)answer["text"]).Should().Be(text);
        }

        // With the fields to mark; the configuration's own check names none
        [TestCase("rename", "test-rename", "FilenamePattern", "", "Renaming filename pattern cannot be empty!", "FilenamePattern")]
        [TestCase("resize", "test-resize", "MaxWidth", "0", "Maximum width must be more than zero!", null)]
        [TestCase("resize", "test-resize", "MaxWidth", "", "The value '' is invalid.", "MaxWidth")]
        public async Task OkRefusesSettingsThatDontPassTheirChecks(string type, string name, string field, string value, string error, string? marked)
        {
            var page = await OpenPage(Address);
            var (popup, _) = await OpenPopup(page, type, name, null);
            Fill(popup, Prefix + field, value);

            var answer = await PressOk(popup, type, name, null);

            answer["errors"]!.Values<string>().Should().Equal(error);
            answer["fields"]!.Values<string>().Should().Equal(marked == null ? Array.Empty<string>() : new[] { Prefix + marked });
            answer["configuration"].Should().BeNull();
        }

        // As a newer version may write one
        [Test]
        public async Task OkAndSaveKeepASettingThePopupDoesntShow()
        {
            ChangeTheConfigurationsFile(configurations => configurations["RenameConfigs"]!["test-rename"]!["SettingOfANewerVersion"] = "kept");
            var page = await OpenPage(Address);
            await EditInThePopup(page, "rename", "test-rename", ("FilenamePattern", "mine_{name}"));

            using var response = await Press(OverwriteButtonOf(page));

            MessagesOf(await PageAfter(response)).Should().ContainSingle().Which.Should().StartWith("Saved the import configuration \"test-import\" and the rename configuration \"test-rename\"");
            SavedPatternOf("test-rename").Should().Be("mine_{name}");
            ((string?)TheConfigurationsFile["RenameConfigs"]!["test-rename"]!["SettingOfANewerVersion"]).Should().Be("kept");
        }

        [Test]
        public async Task ARunRunsAConfigurationEditedInThePopupAsEdited()
        {
            var (dcim, dateFolder) = WriteCard();
            var before = File.ReadAllText(ConfigurationsFilePath);
            var page = await OpenPage(Address);
            await EditInThePopup(page, "rename", "test-rename", ("FilenamePattern", "edited_{name}"));
            Fill(FormOf(page), "Folder", dcim);

            ShouldHaveEndedWell(await RunOf(page));

            RunsFromTheCommandPagesTest.NamesIn(dateFolder).Should().Equal("edited_100CANON_IMG_0001.jpg");
            File.ReadAllText(ConfigurationsFilePath).Should().Be(before);
            // As the web holds it
            var (popup, _) = await OpenPopup(await OpenPage(Address), "rename", "test-rename", null);
            ValueOf(popup, Prefix + "FilenamePattern").Should().Be("test_{name}");
        }

        // A name typed into the row, or none: either runs as it is, and neither is saved
        [TestCase("web")]
        [TestCase("")]
        public async Task ARunRunsAConfigurationMadeOnThePage(string name)
        {
            var (dcim, dateFolder) = WriteCard();
            var before = File.ReadAllText(ConfigurationsFilePath);
            var page = await OpenPage(Address);
            Fill(FormOf(page), "ActionsAsJson", $$"""[{"Type":"rename","Config":"{{name}}"}]""");
            if (name == "") await EditOwnInThePopup(page, 0, "rename", ("FilenamePattern", "made_{name}"));
            else await EditInThePopup(page, "rename", name, ("FilenamePattern", "made_{name}"));
            Fill(FormOf(page), "Folder", dcim);

            ShouldHaveEndedWell(await RunOf(page));

            RunsFromTheCommandPagesTest.NamesIn(dateFolder).Should().Equal("made_100CANON_IMG_0001.jpg");
            File.ReadAllText(ConfigurationsFilePath).Should().Be(before);
        }

        // The run names it "action 1" for itself, unless a configuration has that name, which another action may name
        [Test]
        public async Task AnActionsOwnConfigurationRunsUnderANameNoOtherActionNames()
        {
            ChangeTheConfigurationsFile(configurations => configurations["RenameConfigs"]!["action 1"] = new JObject { ["FilenamePattern"] = "theirs_{name}" });
            var (dcim, dateFolder) = WriteCard();
            var page = await OpenPage(Address);
            Fill(FormOf(page), "ActionsAsJson", """[{"Type":"rename","Config":""},{"Type":"rename","Config":"action 1"}]""");
            await EditOwnInThePopup(page, 0, "rename", ("FilenamePattern", "own_{name}"));
            Fill(FormOf(page), "Folder", dcim);

            ShouldHaveEndedWell(await RunOf(page));

            RunsFromTheCommandPagesTest.NamesIn(dateFolder).Should().Equal("theirs_own_100CANON_IMG_0001.jpg");
        }

        // Each as the popup's OK checks it, and what the page's script never sends
        [TestCase("""[{"Type":"resize","Config":"test-resize"}]""", """[{"Section":"ResizeConfigs","Name":"test-resize","Configuration":{"MaxWidth":0,"MaxHeight":100},"LoadedFingerprint":"any"}]""", "[]", "The resize configuration \"test-resize\": Maximum width must be more than zero!")]
        [TestCase("""[{"Type":"resize","Config":""}]""", "[]", """[{"Type":"resize","Configuration":{}}]""", "The resize configuration of action 1: Maximum width must be more than zero!")]
        [TestCase("""[{"Type":"rename","Config":"TEST-RENAME"}]""", """[{"Section":"RenameConfigs","Name":"TEST-RENAME","Configuration":{"FilenamePattern":"x_{name}"},"LoadedFingerprint":null}]""", "[]", "There's a rename configuration named \"test-rename\" already. Choose it, or another name.")]
        [TestCase(SavedActions, "[", "[]", "The edited configurations couldn't be read.")]
        [TestCase("""[{"Type":"resize","Config":"test-resize"}]""", """[{"Section":"ResizeConfigs","Name":"test-resize","Configuration":{"MaxWidth":"wide","MaxHeight":100},"LoadedFingerprint":"any"}]""", "[]", "The edited configurations couldn't be read.")]
        [TestCase("""[{"Type":"rename","Config":"a|b"}]""", """[{"Section":"RenameConfigs","Name":"a|b","Configuration":{"FilenamePattern":"x_{name}"},"LoadedFingerprint":null}]""", "[]", "The edited configurations couldn't be read.")]
        [TestCase(SavedActions, """[{"Section":"RenameConfigs","Name":"test-rename","Configuration":{"FilenamePattern":"x_{name}"},"LoadedFingerprint":"any"},{"Section":"RenameConfigs","Name":"test-rename","Configuration":{"FilenamePattern":"y_{name}"},"LoadedFingerprint":"any"}]""", "[]", "The edited configurations couldn't be read.")]
        [TestCase("""[{"Type":"rename","Config":""}]""", "[]", "{", "The actions' configurations couldn't be read.")]
        [TestCase("""[{"Type":"rename","Config":""}]""", "[]", """[{"Type":"resize","Configuration":{"MaxWidth":100,"MaxHeight":100}}]""", "The actions' configurations couldn't be read.")]
        [TestCase(SavedActions, "[]", """[{"Type":"rename","Configuration":{}}]""", "The actions' configurations couldn't be read.")]
        [TestCase(SavedActions, "[]", """[null,{"Type":"rename","Configuration":{}}]""", "The actions' configurations couldn't be read.")]
        [TestCase("""[{"Type":"resize","Config":""}]""", "[]", """[{"Type":"resize","Configuration":{"MaxWidth":"wide","MaxHeight":100}}]""", "The actions' configurations couldn't be read.")]
        [TestCase("""[{"Type":"hash"}]""", "[]", """[{"Type":"hash","Configuration":{}}]""", "The actions' configurations couldn't be read.")]
        public async Task ARunOfConfigurationsThatCantRunIsRefused(string actions, string edited, string own, string error)
        {
            var (dcim, _) = WriteCard();
            var form = FormOf(await OpenPage(Address));
            Fill(form, "Folder", dcim);
            Fill(form, "ActionsAsJson", actions);
            Fill(form, "EditedConfigsAsJson", edited);
            Fill(form, "UnnamedConfigsAsJson", own);
            var runCount = RunsOfTheWeb.GetAll().Count;

            using var response = await SendForm(form);

            ErrorsOf(await PageAfter(response)).Should().Equal(error);
            RunsOfTheWeb.GetAll().Count.Should().Be(runCount, "no run should start");
        }

        [Test]
        public async Task ARefusedRunKeepsTheConfigurationsMadeAndEditedOnThePage()
        {
            var page = await OpenPage(Address);
            Fill(FormOf(page), "ActionsAsJson", """[{"Type":"rename","Config":"test-rename"},{"Type":"rename","Config":"web"},{"Type":"rename","Config":""}]""");
            await EditInThePopup(page, "rename", "test-rename", ("FilenamePattern", "edited_{name}"));
            await EditInThePopup(page, "rename", "web", ("FilenamePattern", "web_{name}"));
            await EditOwnInThePopup(page, 2, "rename", ("FilenamePattern", "own_{name}"));
            Fill(FormOf(page), "Folder", NewFolder("card"));

            using var response = await SendForm(FormOf(page));

            var after = await PageAfter(response);
            ErrorsOf(after).Should().Equal("The given import folder is not a DCIM folder!");
            JArray.Parse(ValueOf(FormOf(after), "EditedConfigsAsJson")).Select(edit => ((string?)edit["Name"], (string?)edit["Configuration"]!["FilenamePattern"], (string?)edit["LoadedFingerprint"]))
                .Should().Equal(("test-rename", "edited_{name}", FingerprintInTheFile("RenameConfigs", "test-rename")), ("web", "web_{name}", null));
            JArray.Parse(ValueOf(FormOf(after), "UnnamedConfigsAsJson")).Select(own => own is JObject fields ? (string?)fields["Configuration"]!["FilenamePattern"] : null).Should().Equal(null, null, "own_{name}");
            after.GetElementById("UnnamedConfigsAsJson")!.GetAttribute("data-texts").Should().Be("""[null,null,"own_{name}"]""");
            ConfigsOfTheList(after, "rename").Should().Be("""[["test-rename","edited_{name}",[]],["web","web_{name}",[]]]""");
        }

        // Save writes it, though the import's own settings are the saved ones
        [Test]
        public async Task AConfigurationEditedOnThePageTurnsSaveOn()
        {
            var page = await OpenPage(Address);
            await EditInThePopup(page, "rename", "test-rename", ("FilenamePattern", "edited_{name}"));
            Fill(FormOf(page), "Folder", NewFolder("card"));

            using var response = await SendForm(FormOf(page));

            (await PageAfter(response)).QuerySelector("#ConfigSaveButton")!.HasAttribute("disabled").Should().BeFalse();
        }

        // For the popup's note and Save's question, which say that the other imports will use the changes too
        [Test]
        public async Task TheListsNameTheOtherImportsThatUseAConfiguration()
        {
            ChangeTheConfigurationsFile(configurations =>
            {
                var other = configurations["ImportConfigs"]!["test-import"]!.DeepClone();
                other["Name"] = "other-import";
                configurations["ImportConfigs"]!["other-import"] = other;
            });

            var page = await OpenPage(Address);

            ConfigsOfTheList(page, "rename").Should().Be("""[["test-rename","test_{name}",["other-import"]]]""");
            ConfigsOfTheList(page, "resize").Should().Be("""[["test-resize","Fit in 100 x 100",[]]]""");
        }

        [Test]
        public async Task SaveWritesAConfigurationEditedOnThePageThoughTheImportIsUnchanged()
        {
            var page = await OpenPage(Address);
            await EditInThePopup(page, "rename", "test-rename", ("FilenamePattern", "edited_{name}"));

            using var response = await Press(OverwriteButtonOf(page));

            var after = await PageAfter(response);
            MessagesOf(after).Should().Equal("Saved the import configuration \"test-import\" and the rename configuration \"test-rename\".");
            SavedPatternOf("test-rename").Should().Be("edited_{name}");
            ValueOf(FormOf(after), "EditedConfigsAsJson").Should().Be("[]");
            after.QuerySelector("#ConfigSaveButton")!.HasAttribute("disabled").Should().BeTrue("the page shows the configurations as saved");
        }

        [Test]
        public async Task SaveWritesTheConfigurationsMadeOnThePageWithTheImport()
        {
            var page = await OpenPage(Address);
            Fill(FormOf(page), "ActionsAsJson", """[{"Type":"rename","Config":"test-rename"},{"Type":"resize","Config":"web"}]""");
            await EditInThePopup(page, "rename", "test-rename", ("FilenamePattern", "edited_{name}"));
            await EditInThePopup(page, "resize", "web", ("MaxWidth", "200"), ("MaxHeight", "150"));

            using var response = await Press(OverwriteButtonOf(page));

            MessagesOf(await PageAfter(response)).Should().Equal("Saved the import configuration \"test-import\", the rename configuration \"test-rename\" and the new resize configuration \"web\".");
            SavedListOf("Actions").Should().Be("""[{"Type":"rename","Config":"test-rename"},{"Type":"resize","Config":"web"}]""");
            SavedPatternOf("test-rename").Should().Be("edited_{name}");
            ((int?)TheConfigurationsFile["ResizeConfigs"]!["web"]!["MaxWidth"]).Should().Be(200);
            ((int?)TheConfigurationsFile["ResizeConfigs"]!["web"]!["MaxHeight"]).Should().Be(150);
        }

        // Behind the link in the run's result line, marked as before the run (see PageOfARunTest for the other fields)
        [Test]
        public async Task ThePageOfARunKeepsTheListsAndTheConfigurationsMadeAndEditedOnIt()
        {
            var (dcim, _) = WriteCard();
            var page = await OpenPage(Address);
            Fill(FormOf(page), "Folder", dcim);
            Fill(FormOf(page), "RulesAsJson", """[{"Type":"contains_folder","Param":"100CANON"}]""");
            Fill(FormOf(page), "ActionsAsJson", """[{"Type":"rename","Config":"test-rename"},{"Type":"rename","Config":""}]""");
            ((IHtmlInputElement)FormOf(page).Elements.Single(element => element.GetAttribute("name") == "ActionsSavedAs")).Value = "[0,null]";
            await EditInThePopup(page, "rename", "test-rename", ("FilenamePattern", "edited_{name}"));
            await EditOwnInThePopup(page, 1, "rename", ("FilenamePattern", "own_{name}"));
            var sent = SentFieldsOf(FormOf(page));
            using var response = await SendForm(FormOf(page));
            var run = await RunStartedBy(response);

            var after = await PageBehindTheLinkOf(run);

            SentFieldsOf(FormOf(after)).Should().Equal(sent);
            after.GetElementById("UnnamedConfigsAsJson")!.GetAttribute("data-texts").Should().Be("""[null,"own_{name}"]""");
            ConfigsOfTheList(after, "rename").Should().Contain("""["test-rename","edited_{name}",[]]""");
        }

        // The import itself as saved
        [Test]
        public async Task ThePageOfARunCanSaveTheConfigurationEditedOnIt()
        {
            var (dcim, _) = WriteCard();
            var page = await OpenPage(Address);
            Fill(FormOf(page), "Folder", dcim);
            await EditInThePopup(page, "rename", "test-rename", ("FilenamePattern", "edited_{name}"));
            using var response = await SendForm(FormOf(page));

            var after = await PageBehindTheLinkOf(await RunStartedBy(response));

            after.QuerySelector("#ConfigSaveButton")!.HasAttribute("disabled").Should().BeFalse();
            using var saved = await Press(OverwriteButtonOf(after));
            ErrorsOf(await PageAfter(saved)).Should().BeEmpty();
            SavedPatternOf("test-rename").Should().Be("edited_{name}");
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task AnActionsOwnConfigurationIsntSavedWithoutAName(bool saveAs)
        {
            var before = File.ReadAllText(ConfigurationsFilePath);
            var page = await OpenPage(Address);
            Fill(FormOf(page), "ActionsAsJson", """[{"Type":"hash"},{"Type":"rename","Config":""}]""");
            await EditOwnInThePopup(page, 1, "rename", ("FilenamePattern", "own_{name}"));
            if (saveAs) Fill(FormOf(page), "SaveAsName", "copy");

            using var response = await Press(saveAs ? SaveAsButtonOf(page) : OverwriteButtonOf(page));

            var after = await PageAfter(response);
            ErrorsOf(after).Should().Equal("Type a name for the rename configuration of action 2 into its row.");
            after.GetElementById("ActionsList")!.GetAttribute("data-mark-unnamed").Should().Be("true");
            File.ReadAllText(ConfigurationsFilePath).Should().Be(before);
        }

        // Another program changed the one edited after the popup opened, or saved one under the new name
        [TestCase("test-rename", "The rename configuration \"test-rename\" was changed since you edited it.")]
        [TestCase("web", "Another rename configuration named \"web\" was saved since you made yours.")]
        public async Task AConfigurationSavedMeanwhileIsOverwrittenOnlyWhenAsked(string name, string message)
        {
            var page = await OpenPage(Address);
            Fill(FormOf(page), "ActionsAsJson", $$"""[{"Type":"rename","Config":"{{name}}"}]""");
            await EditInThePopup(page, "rename", name, ("FilenamePattern", "mine_{name}"));
            ChangeTheConfigurationsFile(configurations => configurations["RenameConfigs"]![name] = new JObject { ["FilenamePattern"] = "theirs_{name}" });

            using var refused = await Press(OverwriteButtonOf(page));

            var after = await PageAfter(refused);
            MessagesOf(after).Should().Equal(message + " Nothing was saved: save again to overwrite it with your changes.");
            SavedPatternOf(name).Should().Be("theirs_{name}");
            using var again = await Press(OverwriteButtonOf(after));
            MessagesOf(await PageAfter(again)).Should().ContainSingle().Which.Should().StartWith("Saved the import configuration \"test-import\" and the rename configuration");
            SavedPatternOf(name).Should().Be("mine_{name}");
        }

        // Named as changed, though it was deleted: found with these tests, left as it is
        [Test]
        public async Task AConfigurationDeletedMeanwhileIsSavedAgainOnlyWhenAsked()
        {
            ChangeTheConfigurationsFile(configurations => configurations["RenameConfigs"]!["spare-rename"] = new JObject { ["FilenamePattern"] = "spare_{name}" });
            var page = await OpenPage(Address);
            Fill(FormOf(page), "ActionsAsJson", """[{"Type":"rename","Config":"spare-rename"}]""");
            await EditInThePopup(page, "rename", "spare-rename", ("FilenamePattern", "mine_{name}"));
            ChangeTheConfigurationsFile(configurations => ((JObject)configurations["RenameConfigs"]!).Remove("spare-rename"));

            using var refused = await Press(OverwriteButtonOf(page));

            var after = await PageAfter(refused);
            MessagesOf(after).Should().Equal("The rename configuration \"spare-rename\" was changed since you edited it. Nothing was saved: save again to overwrite it with your changes.");
            SavedPatternOf("spare-rename").Should().BeNull();
            using var again = await Press(OverwriteButtonOf(after));
            MessagesOf(await PageAfter(again)).Should().Equal("Saved the import configuration \"test-import\" and the new rename configuration \"spare-rename\".");
            SavedPatternOf("spare-rename").Should().Be("mine_{name}");
        }
    }
}
