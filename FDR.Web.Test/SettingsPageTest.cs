using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AngleSharp.Html.Dom;
using AwesomeAssertions;
using FDR.Tools.Library;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FDR.Web.Test
{
    // The Settings page's configuration tabs (Import, Convert, Rename, Resize): what they list, and Save of what was done on
    // them. The page's script keeps the changes on the page and sends them at Save in one hidden field as JSON: each delete
    // and duplicate with the fingerprint of the configuration as the page showed it, and a tab's order only when it was set by
    // hand. A test writes there what the script would, and sends the form; the script's own part is for browser tests. The
    // Variables tab is in SettingsPageTest.Variables.cs, "Copy from a file…" in SettingsPageTest.CopyFromAFile.cs.
    public partial class SettingsPageTest : WebTestBase
    {
        private const string Address = "/Settings";

        private const string Import = nameof(AppConfig.ImportConfigs);
        private const string Convert = nameof(AppConfig.ConvertConfigs);
        private const string Rename = nameof(AppConfig.RenameConfigs);
        private const string Resize = nameof(AppConfig.ResizeConfigs);

        private const string Saved = "Saved the changes.";

        private const string MakeThemAgain = "The page shows the settings as they are now: make the changes again.";

        // Three rename configurations, for the order; only the first is used by an import
        protected override string TestConfigurations
        {
            get
            {
                var configurations = JObject.Parse(base.TestConfigurations);
                configurations[Rename]!["spare-rename"] = new JObject { ["FilenamePattern"] = "spare_{name}" };
                configurations[Rename]!["other-rename"] = new JObject { ["FilenamePattern"] = "other_{name}" };
                return configurations.ToString();
            }
        }

        [SetUp]
        public void WriteTheConfigurationsFresh() => WriteTheConfigurationsFile(TestConfigurations);

        // As the page's script sends them
        private sealed class PageChanges
        {
            public List<object> Deletes { get; } = [];
            public List<object> Duplicates { get; } = [];
            public List<object> Copies { get; } = [];
            public List<object> Variables { get; } = [];
            public List<object> Orders { get; } = [];
            public List<object> RateSettings { get; } = [];
        }

        private static IHtmlTableRowElement RowOf(IHtmlDocument page, string section, string name) => (IHtmlTableRowElement)page.QuerySelectorAll($"table[data-section='{section}'] tbody tr").Single(row => row.GetAttribute("data-name") == name);

        private static object DeleteOf(IHtmlDocument page, string section, string name) => new { Section = section, Name = name, Fingerprint = RowOf(page, section, name).GetAttribute("data-fingerprint") };

        private static object DuplicateOf(IHtmlDocument page, string section, string name, string newName) => new { Section = section, Name = name, Fingerprint = RowOf(page, section, name).GetAttribute("data-fingerprint"), NewName = newName };

        // The tab's names in their new order, with the order the page loaded them in
        private static object OrderOf(IHtmlDocument page, string section, params string[] names) => new { Section = section, Names = names, LoadedNames = NamesListedOn(page, section) };

        private static string[] NamesListedOn(IHtmlDocument page, string section) => page.QuerySelectorAll($"table[data-section='{section}'] tbody tr").Select(row => row.GetAttribute("data-name")!).ToArray();

        // Each row's name and second column, as the tab shows them
        private static string[] ListOf(IHtmlDocument page, string section) => page.QuerySelectorAll($"table[data-section='{section}'] tbody tr")
            .Select(row => string.Join(" | ", row.QuerySelectorAll("td.settings-name").Select(cell => cell.TextContent.Trim()))).ToArray();

        private string[] NamesInTheFile(string section) => ((JObject)TheConfigurationsFile[section]!).Properties().Select(entry => entry.Name).ToArray();

        // Save pressed, with the changes as the page's script writes them into the form
        private Task<IHtmlDocument> Save(IHtmlDocument page, PageChanges changes) => Save(page, JsonConvert.SerializeObject(changes));

        private async Task<IHtmlDocument> Save(IHtmlDocument page, string changes)
        {
            var form = (IHtmlFormElement)page.GetElementById("SettingsForm")!;
            ((IHtmlInputElement)form.Elements.Single(element => element.GetAttribute("name") == "Changes")).Value = changes;
            using var response = await SendForm(form);
            return await PageAfter(response);
        }

        [Test]
        public async Task EachTabListsItsConfigurationsWithTheirSecondColumn()
        {
            var page = await OpenPage(Address);

            ListOf(page, Import).Should().Equal("test-import | test-import");
            ListOf(page, Convert).Should().Equal("test-convert | {name}");
            ListOf(page, Rename).Should().Equal("test-rename | test_{name}", "spare-rename | spare_{name}", "other-rename | other_{name}");
            ListOf(page, Resize).Should().Equal("test-resize | Fit in 100 x 100");
        }

        [Test]
        public async Task ATabWithoutConfigurationsSaysSo()
        {
            ChangeTheConfigurationsFile(configurations => configurations[Convert] = new JObject());

            var page = await OpenPage(Address);

            page.QuerySelector($"table[data-section='{Convert}']")!.ClassList.Contains("d-none").Should().BeTrue();
            var none = page.QuerySelector("#convert .settings-none")!;
            none.ClassList.Contains("d-none").Should().BeFalse();
            none.TextContent.Should().Be("No convert configurations yet. Save one on the Convert page with Save as, or copy one from a file.");
        }

        [Test]
        public async Task SaveDeletesAConfiguration()
        {
            var page = await OpenPage(Address);
            var changes = new PageChanges();
            changes.Deletes.Add(DeleteOf(page, Rename, "spare-rename"));

            var after = await Save(page, changes);

            MessagesOf(after).Should().Equal(Saved);
            NamesInTheFile(Rename).Should().Equal("test-rename", "other-rename");
            NamesListedOn(after, Rename).Should().Equal("test-rename", "other-rename");
        }

        [Test]
        public async Task AConfigurationAnImportUsesIsntDeleted()
        {
            var before = File.ReadAllText(ConfigurationsFilePath);
            var page = await OpenPage(Address);
            var changes = new PageChanges();
            changes.Deletes.Add(DeleteOf(page, Rename, "test-rename"));

            var after = await Save(page, changes);

            ErrorsOf(after).Should().Equal("Nothing was saved. The rename configuration \"test-rename\" can't be deleted, as the import configuration \"test-import\" uses it.");
            MessagesOf(after).Should().BeEmpty();
            File.ReadAllText(ConfigurationsFilePath).Should().Be(before);
        }

        [Test]
        public async Task AConfigurationIsDeletedWithTheImportThatUsesIt()
        {
            var page = await OpenPage(Address);
            var changes = new PageChanges();
            changes.Deletes.Add(DeleteOf(page, Import, "test-import"));
            changes.Deletes.Add(DeleteOf(page, Rename, "test-rename"));

            var after = await Save(page, changes);

            MessagesOf(after).Should().Equal(Saved);
            NamesInTheFile(Import).Should().BeEmpty();
            NamesInTheFile(Rename).Should().Equal("spare-rename", "other-rename");
        }

        // With its settings, also one the page doesn't show (as from a newer version); after the others
        [Test]
        public async Task SaveAddsADuplicateUnderItsNewName()
        {
            ChangeTheConfigurationsFile(configurations => configurations[Rename]!["spare-rename"]!["SettingOfANewerVersion"] = "kept");
            var page = await OpenPage(Address);
            var changes = new PageChanges();
            changes.Duplicates.Add(DuplicateOf(page, Rename, "spare-rename", "copy-rename"));

            var after = await Save(page, changes);

            MessagesOf(after).Should().Equal(Saved);
            NamesInTheFile(Rename).Should().Equal("test-rename", "spare-rename", "other-rename", "copy-rename");
            // The copy is written with its defaults too, as any save writes a configuration
            var source = (JObject)TheConfigurationsFile[Rename]!["spare-rename"]!;
            var copy = (JObject)TheConfigurationsFile[Rename]!["copy-rename"]!;
            source.Properties().Select(setting => setting.Name).Should().Equal("FilenamePattern", "SettingOfANewerVersion");
            foreach (var setting in source.Properties()) copy[setting.Name]!.ToString(Formatting.None).Should().Be(setting.Value.ToString(Formatting.None), setting.Name);
            ListOf(after, Rename).Should().EndWith("copy-rename | spare_{name}");
        }

        // The dropdown and the import wizard show the Name, so a copy gets one of its own, as with Save as
        [Test]
        public async Task ADuplicateImportConfigurationGetsANameOfItsOwn()
        {
            var page = await OpenPage(Address);
            var changes = new PageChanges();
            changes.Duplicates.Add(DuplicateOf(page, Import, "test-import", "copy-1"));
            changes.Duplicates.Add(DuplicateOf(page, Import, "test-import", "copy-2"));

            var after = await Save(page, changes);

            MessagesOf(after).Should().Equal(Saved);
            ((string?)TheConfigurationsFile[Import]!["copy-1"]!["Name"]).Should().Be("test-import - Copy");
            ((string?)TheConfigurationsFile[Import]!["copy-2"]!["Name"]).Should().Be("test-import - Copy (2)");
            ((string?)TheConfigurationsFile[Import]!["test-import"]!["Name"]).Should().Be("test-import");
        }

        // The page's duplicate popup refuses them; the web's own check is what's left for changes sent without it
        [TestCase("", null)]
        [TestCase("a|b", null)]
        [TestCase("twin", "TWIN")]
        public async Task ADuplicateWithoutANameItCanGetIsRefused(string newName, string? secondNewName)
        {
            var before = File.ReadAllText(ConfigurationsFilePath);
            var page = await OpenPage(Address);
            var changes = new PageChanges();
            changes.Duplicates.Add(DuplicateOf(page, Rename, "spare-rename", newName));
            if (secondNewName != null) changes.Duplicates.Add(DuplicateOf(page, Rename, "spare-rename", secondNewName));

            var after = await Save(page, changes);

            ErrorsOf(after).Should().Equal("Nothing was saved, as a copy of the rename configuration \"spare-rename\" had no name it could get.");
            File.ReadAllText(ConfigurationsFilePath).Should().Be(before);
        }

        // What the page did, and what another program did to the file after the page loaded it
        private static readonly Dictionary<string, (Action<IHtmlDocument, PageChanges> Change, Action<JObject> Meanwhile, string What)> ChangedMeanwhile = new()
        {
            ["a deleted one changed"] = ((page, changes) => changes.Deletes.Add(DeleteOf(page, Rename, "spare-rename")),
                configurations => configurations[Rename]!["spare-rename"]!["FilenamePattern"] = "theirs_{name}", "changed the rename configuration \"spare-rename\""),
            ["a duplicated one changed"] = ((page, changes) => changes.Duplicates.Add(DuplicateOf(page, Rename, "spare-rename", "copy-rename")),
                configurations => configurations[Rename]!["spare-rename"]!["FilenamePattern"] = "theirs_{name}", "changed the rename configuration \"spare-rename\""),
            ["a duplicated one deleted"] = ((page, changes) => changes.Duplicates.Add(DuplicateOf(page, Rename, "spare-rename", "copy-rename")),
                configurations => ((JObject)configurations[Rename]!).Remove("spare-rename"), "deleted the rename configuration \"spare-rename\""),
            ["the duplicate's name taken"] = ((page, changes) => changes.Duplicates.Add(DuplicateOf(page, Rename, "spare-rename", "copy-rename")),
                configurations => configurations[Rename]!["copy-rename"] = new JObject { ["FilenamePattern"] = "theirs_{name}" }, "took the name \"copy-rename\" for a rename configuration"),
            ["the duplicate's name taken in other capitals"] = ((page, changes) => changes.Duplicates.Add(DuplicateOf(page, Rename, "spare-rename", "copy-rename")),
                configurations => configurations[Rename]!["Copy-Rename"] = new JObject { ["FilenamePattern"] = "theirs_{name}" }, "took the name \"copy-rename\" for a rename configuration"),
            ["the order changed"] = ((page, changes) => changes.Orders.Add(OrderOf(page, Rename, "spare-rename", "test-rename", "other-rename")),
                configurations => configurations[Rename] = new JObject(((JObject)configurations[Rename]!).Properties().Reverse()), "changed the order of the rename configurations"),
        };

        [TestCase("a deleted one changed")]
        [TestCase("a duplicated one changed")]
        [TestCase("a duplicated one deleted")]
        [TestCase("the duplicate's name taken")]
        [TestCase("the duplicate's name taken in other capitals")]
        [TestCase("the order changed")]
        public async Task NothingIsSavedOverWhatAnotherProgramChangedMeanwhile(string what)
        {
            var (change, meanwhile, text) = ChangedMeanwhile[what];
            var page = await OpenPage(Address);
            var changes = new PageChanges();
            change(page, changes);
            ChangeTheConfigurationsFile(meanwhile);
            var theirs = File.ReadAllText(ConfigurationsFilePath);

            var after = await Save(page, changes);

            ErrorsOf(after).Should().Equal($"Nothing was saved, as another program meanwhile {text}. {MakeThemAgain}");
            File.ReadAllText(ConfigurationsFilePath).Should().Be(theirs);
            NamesListedOn(after, Rename).Should().Equal(NamesInTheFile(Rename), "the page shows the file as it is now");
        }

        // In one write, or none
        [Test]
        public async Task ChangesWithOneRefusedSaveNone()
        {
            var page = await OpenPage(Address);
            var changes = new PageChanges();
            changes.Deletes.Add(DeleteOf(page, Rename, "other-rename"));
            changes.Deletes.Add(DeleteOf(page, Rename, "spare-rename"));
            ChangeTheConfigurationsFile(configurations => configurations[Rename]!["spare-rename"]!["FilenamePattern"] = "theirs_{name}");

            var after = await Save(page, changes);

            ErrorsOf(after).Should().Equal($"Nothing was saved, as another program meanwhile changed the rename configuration \"spare-rename\". {MakeThemAgain}");
            NamesInTheFile(Rename).Should().Equal("test-rename", "spare-rename", "other-rename");
        }

        [Test]
        public async Task SaveWritesTheOrderSetOnTheTab()
        {
            var page = await OpenPage(Address);
            var changes = new PageChanges();
            changes.Orders.Add(OrderOf(page, Rename, "other-rename", "test-rename", "spare-rename"));

            var after = await Save(page, changes);

            MessagesOf(after).Should().Equal(Saved);
            NamesInTheFile(Rename).Should().Equal("other-rename", "test-rename", "spare-rename");
            NamesListedOn(after, Rename).Should().Equal("other-rename", "test-rename", "spare-rename");
        }

        [TestCase("{")]
        [TestCase("""{"Deletes":[{"Section":"RenameConfigs","Name":"spare-rename"}]}""")]
        [TestCase("""{"Deletes":[{"Section":"Variables","Name":"spare-rename","Fingerprint":"any"}]}""")]
        [TestCase("""{"Orders":[{"Section":"RenameConfigs","Names":["spare-rename",null],"LoadedNames":[]}]}""")]
        [TestCase("""{"Variables":[{"Value":"D:/photos","New":true}]}""")]
        [TestCase("""{"RateSettings":[{"Value":"80","LoadedValue":"90"}]}""")]
        [TestCase("""{"RateSettings":[{"Setting":"Poses","Value":"80","LoadedValue":"90"}]}""")]
        [TestCase("""{"RateSettings":[{"Setting":"Poses.LikenessPercent","Value":"80","LoadedValue":"ninety"}]}""")]
        public async Task ChangesThatCantBeReadAreNotSaved(string changes)
        {
            var before = File.ReadAllText(ConfigurationsFilePath);
            var page = await OpenPage(Address);

            var after = await Save(page, changes);

            ErrorsOf(after).Should().Equal("Nothing was saved, as the page's changes couldn't be read.");
            File.ReadAllText(ConfigurationsFilePath).Should().Be(before);
        }

        [Test]
        public async Task SaveShowsTheTabItWasPressedOn()
        {
            var page = await OpenPage(Address + "?tab=rename");
            var changes = new PageChanges();
            changes.Deletes.Add(DeleteOf(page, Rename, "spare-rename"));

            var after = await Save(page, changes);

            MessagesOf(after).Should().Equal(Saved);
            after.QuerySelector(".nav-link.active")!.GetAttribute("data-tab").Should().Be("rename");
            after.QuerySelector(".tab-pane.active")!.Id.Should().Be("rename");
        }
    }
}
