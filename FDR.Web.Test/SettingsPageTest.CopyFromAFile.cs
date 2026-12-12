using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using AngleSharp.Html.Dom;
using AwesomeAssertions;
using FDR.Tools.Library;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FDR.Web.Test
{
    // "Copy from a file…" on the Settings page: the web reads the other file and answers with what can be copied, compared with
    // the page's configurations and its changes; the page's script shows that, and sends the ticked ones at Save with the other
    // changes, each with its JSON from the answer. The library's ConfigCopyTest has the comparison's rules; these tests check
    // what the web answers and saves. Every file copied from is in the test's folder, which is the program's folder too.
    public partial class SettingsPageTest
    {
        private string OtherFile => Path.Combine(tempFolderPath, "other.json");

        private string InitialFile => Path.Combine(tempFolderPath, ConfigService.InitialFileName);

        [SetUp]
        public void DeleteTheFilesToCopyFrom()
        {
            File.Delete(OtherFile);
            File.Delete(InitialFile);
        }

        // The test's configurations, changed as another configurations file has them
        private void WriteTheOtherFile(Action<JObject> change)
        {
            var file = JObject.Parse(TestConfigurations);
            change(file);
            File.WriteAllText(OtherFile, file.ToString());
        }

        // As the page's script asks, with the page's changes not saved yet
        private async Task<JObject> Compare(IHtmlDocument page, string path, string changes)
        {
            var form = (IHtmlFormElement)page.GetElementById("SettingsForm")!;
            var token = ((IHtmlInputElement)form.Elements.Single(element => element.GetAttribute("name") == "__RequestVerificationToken")).Value;
            using var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token, ["path"] = path, ["Changes"] = changes });
            using var response = await client.PostAsync($"{Address}?handler=Compare", content);
            response.EnsureSuccessStatusCode();
            return JObject.Parse(await response.Content.ReadAsStringAsync());
        }

        private Task<JObject> Compare(IHtmlDocument page, string path, PageChanges changes) => Compare(page, path, JsonConvert.SerializeObject(changes));

        private Task<JObject> Compare(IHtmlDocument page) => Compare(page, OtherFile, new PageChanges());

        private static JObject OfferOf(JObject answer, string section, string name) => (JObject)answer["offers"]!.Single(offer => (string?)offer["section"] == section && (string?)offer["name"] == name);

        private static (string Section, string Name)[] OffersOf(JObject answer) => answer["offers"]!.Select(offer => ((string)offer["section"]!, (string)offer["name"]!)).ToArray();

        // A ticked offer, as the script sends it: with the fingerprint of the row it changes, none for a new one
        private static object CopyOf(IHtmlDocument page, JObject offer)
        {
            var section = (string)offer["section"]!;
            var name = (string)offer["name"]!;
            return new { Section = section, Name = name, Configuration = (string?)offer["configuration"], Fingerprint = (bool)offer["isNew"]! ? null : RowOf(page, section, name).GetAttribute("data-fingerprint") };
        }

        private static JObject NewRename(string pattern) => new() { ["FilenamePattern"] = pattern };

        private JObject NewImport(string name, params (string Type, string Config)[] actions) => new()
        {
            ["Name"] = name,
            ["DestRoot"] = Path.Combine(tempFolderPath, "destination"),
            ["DestStructure"] = "date",
            ["DateFormat"] = "yyyyMMdd",
            ["Actions"] = new JArray(actions.Select(action => new JObject { ["Type"] = action.Type, ["Config"] = action.Config })),
        };

        [TestCase(true)]
        [TestCase(false)]
        public async Task CopyFromAFileStartsAtTheInitialConfigurationsFile(bool initialFile)
        {
            if (initialFile) File.WriteAllText(InitialFile, TestConfigurations);

            var page = await OpenPage(Address);

            ((IHtmlInputElement)page.GetElementById("CopyFile")!).Value.Should().Be(initialFile ? InitialFile : "");
        }

        [TestCase("none", "Choose the file to copy from.")]
        [TestCase("not there", "The configurations file {0} doesn't exist!")]
        [TestCase("newer", "The configurations file {0} was saved by a newer version, in format 3, and this version reads up to format 2. Update to a newer version to use it.")]
        [TestCase("without configurations", "There are no configurations to copy in {0}.")]
        public async Task AFileThatCantBeCopiedFromIsRefused(string file, string error)
        {
            if (file == "newer") WriteTheOtherFile(other => other["FormatVersion"] = 3);
            if (file == "without configurations") File.WriteAllText(OtherFile, """{ "FormatVersion": 2, "Variables": { "library": "X:/photos" } }""");
            var page = await OpenPage(Address);

            var answer = await Compare(page, file == "none" ? " " : OtherFile, new PageChanges());

            ((string?)answer["error"]).Should().Be(string.Format(error, OtherFile));
            answer["offers"].Should().BeNull();
        }

        // Checked whole, as the configurations file is loaded, so nothing is copied from a file read in part: here an import
        // naming a configuration the file hasn't
        [Test]
        public async Task AFileWithAnErrorIsRefused()
        {
            WriteTheOtherFile(other => other[Import]!["new-import"] = NewImport("new-import", ("rename", "missing-rename")));
            var page = await OpenPage(Address);

            var answer = await Compare(page);

            ((string?)answer["error"]).Should().Be($"The configurations file {OtherFile} has an error in ImportConfigs \"new-import\": The rename action's Config \"missing-rename\" isn't one of the RenameConfigs! Add it there, or correct the name.");
            answer["offers"].Should().BeNull();
        }

        [Test]
        public async Task ChangesThatCantBeReadAreRefused()
        {
            WriteTheOtherFile(other => other[Rename]!["new-rename"] = NewRename("new_{name}"));
            var page = await OpenPage(Address);

            var answer = await Compare(page, OtherFile, "not the page's changes");

            ((string?)answer["error"]).Should().Be("The page's changes couldn't be read.");
        }

        // As the configurations file's setting is
        [Test]
        public async Task AFileWithoutAFullPathIsInTheProgramsFolder()
        {
            WriteTheOtherFile(other => other[Rename]!["new-rename"] = NewRename("new_{name}"));
            var page = await OpenPage(Address);

            var answer = await Compare(page, "other.json", new PageChanges());

            ((string?)answer["error"]).Should().BeNull();
            ((string?)answer["path"]).Should().Be(OtherFile);
            OffersOf(answer).Should().Equal((Rename, "new-rename"));
        }

        [Test]
        public async Task AConfigurationMissingHereIsOfferedAsNew()
        {
            WriteTheOtherFile(other => other[Rename]!["new-rename"] = NewRename("new_{name}"));
            var page = await OpenPage(Address);

            var answer = await Compare(page);

            ((string?)answer["path"]).Should().Be(OtherFile);
            ((int)answer["sameCount"]!).Should().Be(6);
            var offer = OfferOf(answer, Rename, "new-rename");
            ((bool)offer["isNew"]!).Should().BeTrue();
            ((string?)offer["secondColumn"]).Should().Be("new_{name}");
            offer["differences"].Should().BeEmpty();
            offer["blocked"]!.Type.Should().Be(JTokenType.Null);
        }

        // With the names and values the pages show, none where it isn't set, and a setting this version doesn't know too
        [Test]
        public async Task AChangedConfigurationListsTheSettingsThatDiffer()
        {
            WriteTheOtherFile(other =>
            {
                other[Convert]!["test-convert"]!["ExtensionCase"] = "lower";
                other[Convert]!["test-convert"]!["CopyExif"] = false;
                other[Convert]!["test-convert"]!["NewerSetting"] = 5;
            });
            var page = await OpenPage(Address);

            var answer = await Compare(page);

            ((int)answer["sameCount"]!).Should().Be(5);
            OffersOf(answer).Should().Equal((Convert, "test-convert"));
            var offer = OfferOf(answer, Convert, "test-convert");
            ((bool)offer["isNew"]!).Should().BeFalse();
            offer["differences"]!.Select(difference => ((string?)difference["setting"], (string?)difference["here"], (string?)difference["inFile"], (bool)difference["isList"]!))
                .Should().BeEquivalentTo(new[] { ("Extension case", "Upper", "Lower", false), ("Copy EXIF", "yes", "no", false), ("NewerSetting", null, "5", false) });
        }

        // A list, e.g. an import's actions, only as changed
        [Test]
        public async Task AChangedListIsOnlySaidToDiffer()
        {
            WriteTheOtherFile(other => other[Import]!["test-import"]!["Actions"] = new JArray(new JObject { ["Type"] = "rename", ["Config"] = "spare-rename" }));
            var page = await OpenPage(Address);

            var answer = await Compare(page);

            var difference = OfferOf(answer, Import, "test-import")["differences"]!.Should().ContainSingle().Which;
            ((string?)difference["setting"]).Should().Be(nameof(ImportConfig.Actions));
            ((bool)difference["isList"]!).Should().BeTrue();
            difference["here"]!.Type.Should().Be(JTokenType.Null);
            difference["inFile"]!.Type.Should().Be(JTokenType.Null);
        }

        [Test]
        public async Task AFileWithTheSameConfigurationsOffersNone()
        {
            WriteTheOtherFile(other => { });
            var page = await OpenPage(Address);

            var answer = await Compare(page);

            ((string?)answer["error"]).Should().BeNull();
            answer["offers"].Should().BeEmpty();
            ((int)answer["sameCount"]!).Should().Be(6);
        }

        // So the page ticks a missing one with the import, and says a different one here stays unless it's ticked too
        [Test]
        public async Task AnImportNamesTheConfigurationsItUsesAndWhichAreMissingHere()
        {
            WriteTheOtherFile(other =>
            {
                other[Import]!["new-import"] = NewImport("new-import", ("rename", "test-rename"), ("convert", "new-convert"));
                other[Convert]!["new-convert"] = new JObject { ["ExtensionCase"] = "lower" };
            });
            var page = await OpenPage(Address);

            var answer = await Compare(page);

            var offer = OfferOf(answer, Import, "new-import");
            ((string?)offer["importName"]).Should().Be("new-import");
            offer["uses"]!.Select(use => ((string?)use["section"], (string?)use["name"], (bool)use["missing"]!)).Should().Equal((Rename, "test-rename", false), (Convert, "new-convert", true));
        }

        // Updating it changes them too, which the page says
        [Test]
        public async Task AChangedConfigurationNamesTheImportsHereThatUseIt()
        {
            WriteTheOtherFile(other => other[Rename]!["test-rename"]!["FilenamePattern"] = "changed_{name}");
            var page = await OpenPage(Address);

            var answer = await Compare(page);

            OfferOf(answer, Rename, "test-rename")["usedHere"]!.Select(import => (string?)import).Should().Equal("test-import");
        }

        // The Name the dropdown and the import wizard show, as a duplicate's, given before comparing
        [Test]
        public async Task ACopiedImportGetsANameOfItsOwn()
        {
            WriteTheOtherFile(other => other[Import]!["card"] = NewImport("test-import", ("rename", "test-rename")));
            var page = await OpenPage(Address);

            var answer = await Compare(page);

            ((string?)OfferOf(answer, Import, "card")["importName"]).Should().Be("test-import - Copy");
        }

        [Test]
        public async Task AnImportCopiedBeforeIsTheSame()
        {
            ChangeTheConfigurationsFile(configurations => configurations[Import]!["card"] = NewImport("test-import - Copy", ("rename", "test-rename")));
            WriteTheOtherFile(other => other[Import]!["card"] = NewImport("test-import", ("rename", "test-rename")));
            var page = await OpenPage(Address);

            var answer = await Compare(page);

            answer["offers"].Should().BeEmpty();
            ((int)answer["sameCount"]!).Should().Be(7);
        }

        // A copy or a duplicate the page has, not saved yet
        [TestCase("copy")]
        [TestCase("duplicate")]
        public async Task TheChangesOnThePageCount(string change)
        {
            WriteTheOtherFile(other => other[Rename]!["new-rename"] = NewRename("test_{name}"));
            var page = await OpenPage(Address);
            var changes = new PageChanges();
            if (change == "copy") changes.Copies.Add(new { Section = Rename, Name = "new-rename", Configuration = """{ "FilenamePattern": "test_{name}" }""", Fingerprint = (string?)null });
            else changes.Duplicates.Add(DuplicateOf(page, Rename, "test-rename", "new-rename"));

            var answer = await Compare(page, OtherFile, changes);

            answer["offers"].Should().BeEmpty();
            ((int)answer["sameCount"]!).Should().Be(7);
        }

        // Shown with the reason, but not to tick
        [TestCase("Other-Rename", "There's a rename configuration named \"other-rename\" here already.")]
        [TestCase("Spare-Rename", "The deleted rename configuration \"Spare-Rename\" keeps its name until Save. Save first to copy this one.")]
        [TestCase("other|rename", "Its name has a \"|\", which names can't have.")]
        [TestCase("spare-rename", "The deleted rename configuration \"spare-rename\" keeps its name until Save. Save first to copy this one.")]
        public async Task ANameThatCantBeTakenIsntOffered(string name, string reason)
        {
            WriteTheOtherFile(other => other[Rename]![name] = NewRename("new_{name}"));
            var page = await OpenPage(Address);
            var changes = new PageChanges();
            changes.Deletes.Add(DeleteOf(page, Rename, "spare-rename"));

            var answer = await Compare(page, OtherFile, changes);

            ((string?)OfferOf(answer, Rename, name)["blocked"]).Should().Be(reason);
        }

        [Test]
        public async Task AnImportThatNeedsOneThatCantBeCopiedIsntOffered()
        {
            WriteTheOtherFile(other =>
            {
                other[Rename]!["Spare-Rename"] = NewRename("new_{name}");
                other[Import]!["new-import"] = NewImport("new-import", ("rename", "Spare-Rename"));
            });
            var page = await OpenPage(Address);

            var answer = await Compare(page);

            ((string?)OfferOf(answer, Import, "new-import")["blocked"]).Should().Be("It needs the rename configuration \"Spare-Rename\", which can't be copied.");
        }

        [Test]
        public async Task SaveAddsANewCopyAndReplacesAChangedOne()
        {
            WriteTheOtherFile(other =>
            {
                other[Rename]!["new-rename"] = NewRename("new_{name}");
                other[Convert]!["test-convert"]!["ExtensionCase"] = "lower";
            });
            var page = await OpenPage(Address);
            var answer = await Compare(page);
            var changes = new PageChanges();
            changes.Copies.Add(CopyOf(page, OfferOf(answer, Rename, "new-rename")));
            changes.Copies.Add(CopyOf(page, OfferOf(answer, Convert, "test-convert")));

            var after = await Save(page, changes);

            MessagesOf(after).Should().Equal(Saved);
            NamesInTheFile(Rename).Should().Equal("test-rename", "spare-rename", "other-rename", "new-rename");
            ((string?)TheConfigurationsFile[Rename]!["new-rename"]!["FilenamePattern"]).Should().Be("new_{name}");
            ((string?)TheConfigurationsFile[Convert]!["test-convert"]!["ExtensionCase"]).Should().Be("lower");
            ListOf(after, Rename).Should().Contain("new-rename | new_{name}");
        }

        // An import another program saved meanwhile with the Name the copy got
        [Test]
        public async Task ACopiedImportsNameIsGivenAgainAtSave()
        {
            WriteTheOtherFile(other => other[Import]!["card"] = NewImport("travel", ("rename", "test-rename")));
            var page = await OpenPage(Address);
            var answer = await Compare(page);
            var changes = new PageChanges();
            changes.Copies.Add(CopyOf(page, OfferOf(answer, Import, "card")));
            ChangeTheConfigurationsFile(configurations => configurations[Import]!["trip"] = NewImport("travel", ("rename", "test-rename")));

            var after = await Save(page, changes);

            MessagesOf(after).Should().Equal(Saved);
            ((string?)TheConfigurationsFile[Import]!["card"]!["Name"]).Should().Be("travel - Copy");
            ((string?)TheConfigurationsFile[Import]!["trip"]!["Name"]).Should().Be("travel");
        }

        [Test]
        public async Task ACopyOverAConfigurationChangedMeanwhileIsntSaved()
        {
            WriteTheOtherFile(other => other[Convert]!["test-convert"]!["ExtensionCase"] = "lower");
            var page = await OpenPage(Address);
            var answer = await Compare(page);
            var changes = new PageChanges();
            changes.Copies.Add(CopyOf(page, OfferOf(answer, Convert, "test-convert")));
            changes.Deletes.Add(DeleteOf(page, Rename, "spare-rename"));
            ChangeTheConfigurationsFile(configurations => configurations[Convert]!["test-convert"]!["ExtensionCase"] = "unchanged");

            var after = await Save(page, changes);

            ErrorsOf(after).Should().Equal($"Nothing was saved, as another program meanwhile changed the convert configuration \"test-convert\". {MakeThemAgain}");
            ((string?)TheConfigurationsFile[Convert]!["test-convert"]!["ExtensionCase"]).Should().Be("unchanged");
            NamesInTheFile(Rename).Should().Contain("spare-rename");
        }

        [Test]
        public async Task ACopyWhoseNameWasTakenMeanwhileIsntSaved()
        {
            WriteTheOtherFile(other => other[Rename]!["new-rename"] = NewRename("new_{name}"));
            var page = await OpenPage(Address);
            var answer = await Compare(page);
            var changes = new PageChanges();
            changes.Copies.Add(CopyOf(page, OfferOf(answer, Rename, "new-rename")));
            ChangeTheConfigurationsFile(configurations => configurations[Rename]!["new-rename"] = NewRename("theirs_{name}"));

            var after = await Save(page, changes);

            ErrorsOf(after).Should().Equal($"Nothing was saved, as another program meanwhile took the name \"new-rename\" for a rename configuration. {MakeThemAgain}");
            ((string?)TheConfigurationsFile[Rename]!["new-rename"]!["FilenamePattern"]).Should().Be("theirs_{name}");
        }

        [Test]
        public async Task ACopyThatCantBeReadSavesNothing()
        {
            var before = File.ReadAllText(ConfigurationsFilePath);
            var page = await OpenPage(Address);
            var changes = new PageChanges();
            changes.Copies.Add(new { Section = Rename, Name = "new-rename", Configuration = "not a configuration", Fingerprint = (string?)null });
            changes.Deletes.Add(DeleteOf(page, Rename, "spare-rename"));

            var after = await Save(page, changes);

            ErrorsOf(after).Should().Equal("Nothing was saved, as the page's changes couldn't be read.");
            File.ReadAllText(ConfigurationsFilePath).Should().Be(before);
        }

        // An import whose destination root has a variable this computer hasn't: the dialog offers it, but the whole file's check
        // refuses it at Save, the other changes too
        [Test]
        public async Task AnImportWithAVariableThatIsntHereIsntSaved()
        {
            WriteTheOtherFile(other =>
            {
                other["FormatVersion"] = 2;
                other["Variables"] = new JObject { ["photos"] = "X:/photos" };
                other[Import]!["new-import"] = NewImport("new-import", ("rename", "test-rename"));
                other[Import]!["new-import"]!["DestRoot"] = "<photos>/2024";
            });
            var before = File.ReadAllText(ConfigurationsFilePath);
            var page = await OpenPage(Address);
            var answer = await Compare(page);
            var offer = OfferOf(answer, Import, "new-import");
            offer["variables"]!.Select(variable => (string?)variable).Should().Equal("photos");
            offer["blocked"]!.Type.Should().Be(JTokenType.Null);
            var changes = new PageChanges();
            changes.Copies.Add(CopyOf(page, offer));
            changes.Deletes.Add(DeleteOf(page, Rename, "spare-rename"));

            var after = await Save(page, changes);

            ErrorsOf(after).Should().Equal($"The changes couldn't be saved: With the changes, the configurations file {Path.GetFullPath(ConfigurationsFilePath)} would have an error in ImportConfigs \"new-import\": The destination root folder \"<photos>/2024\" has the variable \"photos\", which isn't one of the Variables! Add it there, or correct the name.");
            File.ReadAllText(ConfigurationsFilePath).Should().Be(before);
        }

        // The way it's saved: with the variable added on the Variables tab before Save
        [Test]
        public async Task AnImportWithAVariableIsSavedWithTheVariableAdded()
        {
            WriteTheOtherFile(other =>
            {
                other["FormatVersion"] = 2;
                other["Variables"] = new JObject { ["photos"] = "X:/photos" };
                other[Import]!["new-import"] = NewImport("new-import", ("rename", "test-rename"));
                other[Import]!["new-import"]!["DestRoot"] = "<photos>/2024";
            });
            var page = await OpenPage(Address);
            var answer = await Compare(page);
            var changes = new PageChanges();
            changes.Copies.Add(CopyOf(page, OfferOf(answer, Import, "new-import")));
            changes.Variables.Add(new { Name = "photos", Value = Path.Combine(tempFolderPath, "photos"), LoadedValue = (string?)null, New = true });

            var after = await Save(page, changes);

            MessagesOf(after).Should().Equal(Saved);
            ((string?)TheConfigurationsFile[Import]!["new-import"]!["DestRoot"]).Should().Be("<photos>/2024");
            ((string?)TheConfigurationsFile["Variables"]!["photos"]).Should().Be(Path.Combine(tempFolderPath, "photos"));
        }
    }
}
