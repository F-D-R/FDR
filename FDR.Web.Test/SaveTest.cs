using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using AngleSharp.Html.Dom;
using AwesomeAssertions;
using FDR.Tools.Library;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FDR.Web.Test
{
    // Save and Save as on the configuration pages, checked in the test's configurations file, which is written fresh before
    // each test. "Someone else" (another browser, another computer) is the test changing the file after the page loaded it.
    public class SaveTest : WebTestBase
    {
        public static IEnumerable<Operation> CommandsWithConfigurations() => PagesTest.CommandsWithConfigurations();

        // With a rename configuration no import uses, which a test can change or delete without breaking the import
        protected override string TestConfigurations
        {
            get
            {
                var configurations = JObject.Parse(base.TestConfigurations);
                configurations["RenameConfigs"]!["spare-rename"] = new JObject { ["FilenamePattern"] = "spare_{name}" };
                return configurations.ToString();
            }
        }

        [SetUp]
        public void WriteTheConfigurationsFresh() => File.WriteAllText(ConfigurationsFilePath, TestConfigurations);

        private JObject TheFile => JObject.Parse(File.ReadAllText(ConfigurationsFilePath));

        // As another program saves it
        private void ChangeTheFile(Action<JObject> change)
        {
            var configurations = TheFile;
            change(configurations);
            File.WriteAllText(ConfigurationsFilePath, configurations.ToString());
        }

        // A setting each page shows, changed, and how the file has it once saved
        private static (string Field, string Value, string Section, string Setting, string Saved) ChangeOf(Operation command) => command switch
        {
            Operation.Rename => ("RenameConfig.FilenamePattern", "saved_{name}", nameof(AppConfig.RenameConfigs), "FilenamePattern", "saved_{name}"),
            Operation.Resize => ("ResizeConfig.FilenamePattern", "saved/{name}", nameof(AppConfig.ResizeConfigs), "FilenamePattern", "saved/{name}"),
            Operation.Convert => ("ConvertConfig.ExtensionCase", ((int)CharacterCasing.lower).ToString(), nameof(AppConfig.ConvertConfigs), "ExtensionCase", nameof(CharacterCasing.lower)),
            Operation.Import => ("ImportConfig.DateFormat", "yyyy-MM-dd", nameof(AppConfig.ImportConfigs), "DateFormat", "yyyy-MM-dd"),
            _ => throw new ArgumentOutOfRangeException(nameof(command), $"The test has no setting of the {command} page yet.")
        };

        private static IHtmlButtonElement OverwriteButtonOf(IHtmlDocument page) => (IHtmlButtonElement)page.QuerySelector("#ConfigSavePopup button[type=submit]")!;

        private static IHtmlButtonElement SaveAsButtonOf(IHtmlDocument page) => (IHtmlButtonElement)page.QuerySelector("#ConfigSaveAsSubmit")!;

        // The page a save shows: the same page again, with its message or errors
        private static async Task<IHtmlDocument> PageAfter(HttpResponseMessage response)
        {
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            return await PageOf(response);
        }

        private static string[] MessagesOf(IHtmlDocument page) => page.QuerySelectorAll(".alert").Select(alert => string.Join(" ", alert.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))).ToArray();

        private static string[] ErrorsOf(IHtmlDocument page) => page.QuerySelectorAll(".validation-summary-errors li").Select(item => item.TextContent.Trim()).ToArray();

        [TestCaseSource(nameof(CommandsWithConfigurations))]
        public async Task SaveWritesTheChangedSettingIntoTheSelectedConfiguration(Operation command)
        {
            var (field, value, section, setting, saved) = ChangeOf(command);
            var name = PagesTest.ConfigurationOf(command);
            var page = await OpenPage(PagesTest.AddressOf(command));
            Fill(FormOf(page), field, value);

            using var response = await Press(OverwriteButtonOf(page));

            MessagesOf(await PageAfter(response)).Should().ContainSingle().Which.Should().StartWith($"Saved the {command.ToString().ToLowerInvariant()} configuration \"{name}\"");
            ((string?)TheFile[section]![name]![setting]).Should().Be(saved);
        }

        [TestCaseSource(nameof(CommandsWithConfigurations))]
        public async Task SaveAsAddsANewConfigurationAndSelectsIt(Operation command)
        {
            var (field, value, section, setting, saved) = ChangeOf(command);
            var name = PagesTest.ConfigurationOf(command);
            var before = (string?)TheFile[section]![name]![setting];
            var page = await OpenPage(PagesTest.AddressOf(command));
            Fill(FormOf(page), field, value);
            Fill(FormOf(page), "SaveAsName", "saved-as");

            using var response = await Press(SaveAsButtonOf(page));

            var after = await PageAfter(response);
            MessagesOf(after).Should().ContainSingle().Which.Should().StartWith($"Saved the {command.ToString().ToLowerInvariant()} configuration \"saved-as\"");
            ValueOf(FormOf(after), "ConfigKey").Should().Be("saved-as");
            ((string?)TheFile[section]!["saved-as"]![setting]).Should().Be(saved);
            ((string?)TheFile[section]![name]![setting]).Should().Be(before);
        }

        [Test]
        public async Task SaveWithoutASelectedConfigurationIsRefused()
        {
            var before = File.ReadAllText(ConfigurationsFilePath);
            var page = await OpenPage("/Rename");

            using var response = await Press(OverwriteButtonOf(page));

            ErrorsOf(await PageAfter(response)).Should().Equal("Select the rename configuration to save into, or use Save as.");
            File.ReadAllText(ConfigurationsFilePath).Should().Be(before);
        }

        [TestCase("", "Give the new configuration a name.")]
        [TestCase("  ", "Give the new configuration a name.")]
        [TestCase("a|b", "A name can't contain \"|\".")]
        [TestCase("TEST-RENAME", "There's a rename configuration named \"test-rename\" already. Choose another name, or select it and save.")]
        public async Task SaveAsRefusesANameItCantTake(string name, string error)
        {
            var before = File.ReadAllText(ConfigurationsFilePath);
            var page = await OpenPage("/Rename?config=test-rename");
            Fill(FormOf(page), "SaveAsName", name);

            using var response = await Press(SaveAsButtonOf(page));

            ErrorsOf(await PageAfter(response)).Should().Equal(error);
            File.ReadAllText(ConfigurationsFilePath).Should().Be(before);
        }

        [Test]
        public async Task SettingsThatDontPassTheirCheckAreNotSaved()
        {
            var before = File.ReadAllText(ConfigurationsFilePath);
            var page = await OpenPage("/Rename?config=test-rename");
            Fill(FormOf(page), "RenameConfig.FilenamePattern", "");

            using var response = await Press(OverwriteButtonOf(page));

            ErrorsOf(await PageAfter(response)).Should().Equal("Renaming filename pattern cannot be empty!");
            File.ReadAllText(ConfigurationsFilePath).Should().Be(before);
        }

        // Refused by the field's own rule alone, as an emptied number box can't be taken, so the configuration's check never sees
        // it; with a setting changed besides, so a save that let it through would write the file
        [Test]
        public async Task AnEmptiedNumberBoxIsNotSaved()
        {
            var before = File.ReadAllText(ConfigurationsFilePath);
            var page = await OpenPage("/Resize?config=test-resize");
            Fill(FormOf(page), "ResizeConfig.MaxWidth", "");
            Fill(FormOf(page), "ResizeConfig.FilenamePattern", "saved/{name}");

            using var response = await Press(OverwriteButtonOf(page));

            var after = await PageAfter(response);
            ErrorsOf(after).Should().NotBeEmpty();
            MessagesOf(after).Should().BeEmpty();
            File.ReadAllText(ConfigurationsFilePath).Should().Be(before);
        }

        [Test]
        public async Task NothingChangedIsNotWritten()
        {
            var written = File.GetLastWriteTimeUtc(ConfigurationsFilePath);
            var page = await OpenPage("/Rename?config=test-rename");

            using var response = await Press(OverwriteButtonOf(page));

            MessagesOf(await PageAfter(response)).Should().Equal("Nothing to save: the settings on this page are the same as in the rename configuration \"test-rename\".");
            File.GetLastWriteTimeUtc(ConfigurationsFilePath).Should().Be(written);
        }

        [Test]
        public async Task SettingsThePageDoesntShowAreKept()
        {
            ChangeTheFile(configurations => configurations["RenameConfigs"]!["test-rename"]!["SettingOfANewerVersion"] = "kept");
            var page = await OpenPage("/Rename?config=test-rename");
            Fill(FormOf(page), "RenameConfig.FilenamePattern", "saved_{name}");

            using var response = await Press(OverwriteButtonOf(page));

            MessagesOf(await PageAfter(response)).Should().ContainSingle().Which.Should().StartWith("Saved");
            var saved = TheFile["RenameConfigs"]!["test-rename"]!;
            ((string?)saved["FilenamePattern"], (string?)saved["SettingOfANewerVersion"]).Should().Be(("saved_{name}", "kept"));
        }

        [Test]
        public async Task AConfigurationChangedMeanwhileIsOverwrittenOnlyWhenAsked()
        {
            var page = await OpenPage("/Rename?config=spare-rename");
            Fill(FormOf(page), "RenameConfig.FilenamePattern", "mine_{name}");
            ChangeTheFile(configurations => configurations["RenameConfigs"]!["spare-rename"]!["FilenamePattern"] = "theirs_{name}");

            using var response = await Press(OverwriteButtonOf(page));

            var after = await PageAfter(response);
            MessagesOf(after).Should().ContainSingle().Which.Should().StartWith("The rename configuration \"spare-rename\" was changed since this page loaded it, so nothing was saved.");
            ((string?)TheFile["RenameConfigs"]!["spare-rename"]!["FilenamePattern"]).Should().Be("theirs_{name}");

            using var overwrite = await Press(OverwriteButtonOf(after));

            MessagesOf(await PageAfter(overwrite)).Should().ContainSingle().Which.Should().StartWith("Saved the rename configuration \"spare-rename\"");
            ((string?)TheFile["RenameConfigs"]!["spare-rename"]!["FilenamePattern"]).Should().Be("mine_{name}");
        }

        [Test]
        public async Task AConfigurationDeletedMeanwhileCanBeSavedAgain()
        {
            var page = await OpenPage("/Rename?config=spare-rename");
            Fill(FormOf(page), "RenameConfig.FilenamePattern", "mine_{name}");
            ChangeTheFile(configurations => ((JObject)configurations["RenameConfigs"]!).Remove("spare-rename"));

            using var response = await Press(OverwriteButtonOf(page));

            var after = await PageAfter(response);
            MessagesOf(after).Should().ContainSingle().Which.Should().StartWith("The rename configuration \"spare-rename\" was deleted since this page loaded it, so nothing was saved.");
            TheFile["RenameConfigs"]!["spare-rename"].Should().BeNull();
            ValueOf(FormOf(after), "SaveAsName").Should().Be("spare-rename");

            using var again = await Press(SaveAsButtonOf(after));

            MessagesOf(await PageAfter(again)).Should().ContainSingle().Which.Should().StartWith("Saved the rename configuration \"spare-rename\"");
            ((string?)TheFile["RenameConfigs"]!["spare-rename"]!["FilenamePattern"]).Should().Be("mine_{name}");
        }

        [Test]
        public async Task TheOverwriteQuestionNamesTheImportsUsingTheConfiguration()
        {
            var used = await OpenPage("/Rename?config=test-rename");
            used.QuerySelector("#ConfigSavePopup .modal-body")!.TextContent.Should().Contain("The import configuration \"test-import\" uses it, so its imports will use the new settings too.");

            var unused = await OpenPage("/Rename?config=spare-rename");
            unused.QuerySelector("#ConfigSavePopup .modal-body")!.TextContent.Should().NotContain("uses it");
        }

        [Test]
        public async Task SaveIsOffUntilTheSettingsDifferFromTheSavedOnes()
        {
            var page = await OpenPage("/Rename?config=test-rename");
            page.QuerySelector("#ConfigSaveButton")!.HasAttribute("disabled").Should().BeTrue("the page shows the configuration as saved");

            // A refused run (no folder) shows the page again with the settings sent
            using (var unchanged = await SendForm(FormOf(page)))
                (await PageAfter(unchanged)).QuerySelector("#ConfigSaveButton")!.HasAttribute("disabled").Should().BeTrue("nothing was changed");

            Fill(FormOf(page), "RenameConfig.FilenamePattern", "changed_{name}");
            using (var changed = await SendForm(FormOf(page)))
                (await PageAfter(changed)).QuerySelector("#ConfigSaveButton")!.HasAttribute("disabled").Should().BeFalse("the pattern was changed");
        }
    }
}
