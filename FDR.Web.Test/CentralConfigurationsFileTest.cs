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
    // The central configurations file, which the General tab names, and the web's sync with it: on opening a configuration page
    // or the Settings page, and after a save. The library's tests have the merge's rules; these tests check what the web does
    // with them and the messages it shows, one case of each. Every central file is in the test's folder, as "the NAS".
    public class CentralConfigurationsFileTest : WebTestBase
    {
        private const string Address = "/Settings?tab=general";

        private const string Saved = "Saved the changes.";

        private string Nas => Path.Combine(tempFolderPath, "nas");

        private string Central => Path.Combine(Nas, ConfigService.FileName);

        private string OtherNas => Path.Combine(tempFolderPath, "other-nas");

        private string OtherCentral => Path.Combine(OtherNas, ConfigService.FileName);

        private string OwnCopy => Path.Combine(tempFolderPath, "configurations.own.json");

        private string LocalPath => Path.GetFullPath(ConfigurationsFilePath);

        [SetUp]
        public void WriteTheFilesFresh()
        {
            WriteTheConfigurationsFile(TestConfigurations);
            File.Delete(ConfigSync.LastSyncedPathOf(LocalPath));
            File.Delete(ConfigSync.UnreachablePathOf(LocalPath));
            foreach (var copy in Directory.GetFiles(tempFolderPath, "configurations.own*.json")) File.Delete(copy);
            foreach (var folder in new[] { Nas, OtherNas }.Where(Directory.Exists)) Directory.Delete(folder, true);
        }

        private static int centralWrites;

        // As another computer writes it, dated apart from the sync's own writes, which the sync tells a change of the file by
        private void WriteTheCentralFile(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(-2).AddSeconds(++centralWrites));
        }

        private void ChangeTheCentralFile(Action<JObject> change)
        {
            var central = JObject.Parse(File.ReadAllText(Central));
            change(central);
            WriteTheCentralFile(Central, central.ToString());
        }

        private static string[] NamesIn(JObject file, string section) => (file[section] as JObject)?.Properties().Select(entry => entry.Name).ToArray() ?? [];

        private JObject TheCentralFile => JObject.Parse(File.ReadAllText(Central));

        // The central file named in this computer's file and made by the sync of a page opened
        private async Task SyncWithTheCentralFile()
        {
            Directory.CreateDirectory(Nas);
            ChangeTheConfigurationsFile(configurations => configurations[ConfigSync.CentralFileSetting] = Central);
            var page = await OpenPage(Address);
            MessagesOf(page).Should().Equal($"Made the central configurations file {Central} of this computer's configurations.");
        }

        private static string FieldOf(IHtmlDocument page, string name) => ((IHtmlInputElement)page.QuerySelector($"[name='{name}']")!).Value;

        // Save pressed with the central file typed in, and the configurations' changes the page's script sends
        private async Task<IHtmlDocument> SaveTheCentralFile(IHtmlDocument page, string setting, string changes)
        {
            var form = (IHtmlFormElement)page.GetElementById("SettingsForm")!;
            Fill(form, "CentralFile", setting);
            ((IHtmlInputElement)form.Elements.Single(element => element.GetAttribute("name") == "Changes")).Value = changes;
            using var response = await SendForm(form);
            return await PageAfter(response);
        }

        private Task<IHtmlDocument> SaveTheCentralFile(IHtmlDocument page, string setting) => SaveTheCentralFile(page, setting, "{}");

        private static string DeleteOf(IHtmlDocument page, string section, string name)
        {
            var row = page.QuerySelectorAll($"table[data-section='{section}'] tbody tr").Single(row => row.GetAttribute("data-name") == name);
            return JsonConvert.SerializeObject(new { Deletes = new[] { new { Section = section, Name = name, Fingerprint = row.GetAttribute("data-fingerprint") } } });
        }

        private string JoinedMessage(string central, bool ownCopy) => ownCopy
            ? $"This computer now uses the configurations of the central configurations file {central}. Its own are kept in {OwnCopy}, from which \"Copy from a file…\" on the web's Settings page brings any back."
            : $"This computer now uses the configurations of the central configurations file {central}, the same as its own.";

        // The test's own configurations, as a central file another computer made of them
        private string CentralOfTheTestsConfigurations()
        {
            var configurations = JObject.Parse(TestConfigurations);
            return new JObject(configurations.Properties().Where(setting => AppConfig.Sections.Contains(setting.Name) || setting.Name == "FormatVersion")).ToString();
        }

        [Test]
        public async Task TheTabShowsTheCentralFileAsSaved()
        {
            await SyncWithTheCentralFile();

            var page = await OpenPage(Address);

            FieldOf(page, "CentralFile").Should().Be(Central);
            FieldOf(page, "LoadedCentralFile").Should().Be(Central);
            MessagesOf(page).Should().BeEmpty("the files are synced");
        }

        // What the page asks while it's typed, by the test's names for the places
        private Dictionary<string, string> PlacesTyped => new()
        {
            ["none"] = "",
            ["relative"] = "nas/configurations.json",
            ["this computer's file"] = LocalPath,
            ["a folder"] = Nas,
            ["a folder written as one"] = Nas + Path.DirectorySeparatorChar,
            ["a file there"] = Central,
            ["no file there"] = Path.Combine(Nas, "new.json"),
            ["a folder that isn't there"] = Path.Combine(OtherNas, ConfigService.FileName),
        };

        private string FolderError => $"{Nas} is a folder, but it has to be the central configurations file itself, e.g. {Central}.";

        [TestCase("none", "NotSet", null)]
        [TestCase("relative", "Error", "The central configurations file \"nas/configurations.json\" isn't a full path: write it with its drive or share.")]
        [TestCase("this computer's file", "Error", "own")]
        [TestCase("a folder", "Error", "folder")]
        [TestCase("a folder written as one", "Error", "folder")]
        [TestCase("a file there", "Existing", null)]
        [TestCase("no file there", "Missing", null)]
        [TestCase("a folder that isn't there", "Unreachable", "missing")]
        public async Task ThePlaceOfTheCentralFileWhileItsTyped(string place, string type, string? text)
        {
            WriteTheCentralFile(Central, CentralOfTheTestsConfigurations());
            var expected = text switch
            {
                "own" => $"The central configurations file can't be this computer's own configurations file, {LocalPath}.",
                "folder" => FolderError,
                "missing" => $"the folder {OtherNas} isn't there",
                _ => text,
            };

            using var response = await client.GetAsync($"/Settings?handler=CentralPlace&setting={Uri.EscapeDataString(PlacesTyped[place])}");
            var answer = JObject.Parse(await response.Content.ReadAsStringAsync());

            ((string?)answer["type"]).Should().Be(type);
            ((string?)answer["text"]).Should().Be(expected);
        }

        // Nor the other changes
        [TestCase("relative", "The central configurations file \"nas/configurations.json\" isn't a full path: write it with its drive or share.")]
        [TestCase("this computer's file", "own")]
        [TestCase("a folder written as one", "folder")]
        public async Task ACentralFileThatCantBeOneIsntSaved(string place, string error)
        {
            Directory.CreateDirectory(Nas);
            var expected = error switch
            {
                "own" => $"The central configurations file can't be this computer's own configurations file, {LocalPath}.",
                "folder" => FolderError,
                _ => error,
            };
            var before = File.ReadAllText(ConfigurationsFilePath);
            var page = await OpenPage(Address);

            var after = await SaveTheCentralFile(page, PlacesTyped[place], DeleteOf(page, "ConvertConfigs", "test-convert"));

            ErrorsOf(after).Should().Equal($"Nothing was saved. {expected}");
            File.ReadAllText(ConfigurationsFilePath).Should().Be(before);
        }

        // Save doesn't look at the place, so it never waits for the NAS; the sync then does, and says what's wrong
        [Test]
        public async Task AFolderSavedAsTheCentralFileIsntSynced()
        {
            Directory.CreateDirectory(Nas);
            var page = await OpenPage(Address);

            var after = await SaveTheCentralFile(page, Nas);

            MessagesOf(after).Should().Equal(Saved, $"{FolderError} So the configurations weren't synced, and this computer's are used.");
            ((string?)TheConfigurationsFile[ConfigSync.CentralFileSetting]).Should().Be(Nas);
        }

        [Test]
        public async Task ACentralFileChangedMeanwhileIsntOverwritten()
        {
            Directory.CreateDirectory(Nas);
            Directory.CreateDirectory(OtherNas);
            var page = await OpenPage(Address);
            ChangeTheConfigurationsFile(configurations => configurations[ConfigSync.CentralFileSetting] = OtherCentral);

            var after = await SaveTheCentralFile(page, Central);

            ErrorsOf(after).Should().Equal("Nothing was saved, as another program meanwhile changed the central configurations file. The page shows the settings as they are now: make the changes again.");
            ((string?)TheConfigurationsFile[ConfigSync.CentralFileSetting]).Should().Be(OtherCentral);
            File.Exists(Central).Should().BeFalse();
        }

        // Only the configurations, not this computer's own settings, e.g. its web address or the central file's place
        [Test]
        public async Task SaveMakesTheCentralFileOfThisComputersConfigurations()
        {
            Directory.CreateDirectory(Nas);
            ChangeTheConfigurationsFile(configurations => WebAddressSetting.SetInto(configurations, "http://photo-pc:5080"));
            var page = await OpenPage(Address);

            var after = await SaveTheCentralFile(page, Central);

            MessagesOf(after).Should().Equal(Saved, $"Made the central configurations file {Central} of this computer's configurations.");
            ((string?)TheConfigurationsFile[ConfigSync.CentralFileSetting]).Should().Be(Central);
            var central = TheCentralFile;
            foreach (var section in AppConfig.Sections)
                JToken.DeepEquals(central[section], TheConfigurationsFile[section]).Should().BeTrue(section);
            central.Properties().Select(setting => setting.Name).Should().BeEquivalentTo(new[] { "FormatVersion" }.Concat(AppConfig.Sections));
            File.Exists(ConfigSync.LastSyncedPathOf(LocalPath)).Should().BeTrue();
        }

        // Its configurations as they are; this computer's, which differ, are kept aside
        [Test]
        public async Task SaveJoinsACentralFileThatsThere()
        {
            var before = TheConfigurationsFile;
            WriteTheCentralFile(Central, """{ "FormatVersion": 1, "RenameConfigs": { "central-rename": { "FilenamePattern": "central_{name}" } } }""");
            var page = await OpenPage(Address);

            var after = await SaveTheCentralFile(page, Central);

            MessagesOf(after).Should().Equal(Saved, JoinedMessage(Central, true));
            NamesIn(TheConfigurationsFile, "RenameConfigs").Should().Equal("central-rename");
            NamesIn(TheConfigurationsFile, "ImportConfigs").Should().BeEmpty();
            var own = JObject.Parse(File.ReadAllText(OwnCopy));
            foreach (var section in AppConfig.Sections)
                JToken.DeepEquals(own[section], before[section]).Should().BeTrue(section);
            after.QuerySelectorAll("table[data-section='RenameConfigs'] tbody tr").Select(row => row.GetAttribute("data-name")).Should().Equal("central-rename");
        }

        [Test]
        public async Task ACentralFileWithThisComputersConfigurationsIsJoinedWithoutACopy()
        {
            WriteTheCentralFile(Central, CentralOfTheTestsConfigurations());
            var page = await OpenPage(Address);

            var after = await SaveTheCentralFile(page, Central);

            MessagesOf(after).Should().Equal(Saved, JoinedMessage(Central, false));
            File.Exists(OwnCopy).Should().BeFalse();
        }

        // A variable added on another computer, whose folder there isn't this computer's
        [Test]
        public async Task AVariableJoinedWithoutAValueIsNamed()
        {
            var central = JObject.Parse(CentralOfTheTestsConfigurations());
            central["FormatVersion"] = 2;
            central["Variables"] = new JObject { ["library"] = JValue.CreateNull() };
            WriteTheCentralFile(Central, central.ToString());
            var page = await OpenPage(Address);

            var after = await SaveTheCentralFile(page, Central);

            MessagesOf(after).Should().Equal(Saved, JoinedMessage(Central, false),
                "The variable \"library\" came from the central configurations file without a value: set this computer's value on the Settings page's Variables tab.");
            ((JObject)TheConfigurationsFile["Variables"]!).Properties().Select(variable => (variable.Name, (string?)variable.Value)).Should().Equal(("library", (string?)null));
        }

        // On opening a configuration page, as on the Settings page
        [Test]
        public async Task AChangeInTheCentralFileReachesThisComputer()
        {
            await SyncWithTheCentralFile();
            ChangeTheCentralFile(central => central["RenameConfigs"]!["central-rename"] = new JObject { ["FilenamePattern"] = "central_{name}" });

            var page = await OpenPage(PagesTest.AddressOf(Operation.Rename));

            MessagesOf(page).Should().BeEmpty();
            page.QuerySelectorAll("#ConfigKey option").Select(option => option.GetAttribute("value")).Should().Contain("central-rename");
            NamesIn(TheConfigurationsFile, "RenameConfigs").Should().Equal("test-rename", "central-rename");
        }

        [Test]
        public async Task AChangeSavedOnTheSettingsPageReachesTheCentralFile()
        {
            await SyncWithTheCentralFile();
            var page = await OpenPage(Address);

            var after = await SaveTheCentralFile(page, Central, DeleteOf(page, "ConvertConfigs", "test-convert"));

            MessagesOf(after).Should().Equal(Saved);
            NamesIn(TheCentralFile, "ConvertConfigs").Should().BeEmpty();
        }

        [Test]
        public async Task AConfigurationSavedOnItsPageReachesTheCentralFile()
        {
            await SyncWithTheCentralFile();
            var page = await OpenPage(PagesTest.AddressOf(Operation.Rename));
            Fill(FormOf(page), "SaveAsName", "saved-as");

            using var response = await Press(SaveAsButtonOf(page));

            var after = await PageAfter(response);
            MessagesOf(after).Should().ContainSingle().Which.Should().StartWith("Saved the rename configuration \"saved-as\"");
            NamesIn(TheCentralFile, "RenameConfigs").Should().Equal("test-rename", "saved-as");
        }

        // The central one keeps the name, this computer's is kept beside it under the computer's name
        [Test]
        public async Task AConfigurationChangedOnBothSidesIsKeptTwice()
        {
            await SyncWithTheCentralFile();
            ChangeTheConfigurationsFile(configurations => configurations["RenameConfigs"]!["test-rename"]!["FilenamePattern"] = "here_{name}");
            ChangeTheCentralFile(central => central["RenameConfigs"]!["test-rename"]!["FilenamePattern"] = "there_{name}");
            var computersName = $"test-rename ({Environment.MachineName})";

            var page = await OpenPage(Address);

            MessagesOf(page).Should().Equal($"The rename configuration \"test-rename\" was changed both on this computer and in the central configurations file: the central one is kept as \"test-rename\", this computer's as \"{computersName}\".");
            ((string?)TheConfigurationsFile["RenameConfigs"]!["test-rename"]!["FilenamePattern"]).Should().Be("there_{name}");
            ((string?)TheConfigurationsFile["RenameConfigs"]![computersName]!["FilenamePattern"]).Should().Be("here_{name}");
        }

        // Another computer deleted it with its import, while this one added an import that uses it
        [Test]
        public async Task AConfigurationDeletedThatAnImportStillUsesIsKept()
        {
            await SyncWithTheCentralFile();
            ChangeTheConfigurationsFile(configurations => configurations["ImportConfigs"]!["new-import"] = new JObject
            {
                ["Name"] = "new-import",
                ["DestRoot"] = Path.Combine(tempFolderPath, "destination"),
                ["DestStructure"] = "date",
                ["DateFormat"] = "yyyyMMdd",
                ["Actions"] = new JArray(new JObject { ["Type"] = "rename", ["Config"] = "test-rename" }),
            });
            ChangeTheCentralFile(central =>
            {
                ((JObject)central["ImportConfigs"]!).Remove("test-import");
                ((JObject)central["RenameConfigs"]!).Remove("test-rename");
            });

            var page = await OpenPage(Address);

            MessagesOf(page).Should().Equal("The rename configuration \"test-rename\" was deleted, but it's kept, as the import configuration \"new-import\" uses it.");
            NamesIn(TheConfigurationsFile, "RenameConfigs").Should().Equal("test-rename");
            NamesIn(TheCentralFile, "RenameConfigs").Should().Equal("test-rename");
            NamesIn(TheConfigurationsFile, "ImportConfigs").Should().Equal("new-import");
        }

        // And for a while no look at all, so the pages don't wait for a NAS that's away
        [Test]
        public async Task ACentralFileThatCantBeReachedLeavesThisComputersConfigurations()
        {
            await SyncWithTheCentralFile();
            var central = File.ReadAllText(Central);
            Directory.Delete(Nas, true);
            var unreachable = $"The central configurations file {Central} couldn't be reached: the folder {Nas} isn't there. This computer's configurations are used.";

            var page = await OpenPage(Address);

            MessagesOf(page).Should().Equal(unreachable);
            File.Exists(ConfigSync.UnreachablePathOf(LocalPath)).Should().BeTrue();

            WriteTheCentralFile(Central, central);
            ChangeTheCentralFile(configurations => configurations["RenameConfigs"]!["central-rename"] = new JObject { ["FilenamePattern"] = "central_{name}" });
            var again = await OpenPage(Address);

            MessagesOf(again).Should().Equal(unreachable);
            NamesIn(TheConfigurationsFile, "RenameConfigs").Should().Equal("test-rename");
        }

        [Test]
        public async Task ACentralFileWithAnErrorLeavesThisComputersConfigurations()
        {
            await SyncWithTheCentralFile();
            var before = File.ReadAllText(ConfigurationsFilePath);
            WriteTheCentralFile(Central, "{ \"RenameConfigs\": ");

            var page = await OpenPage(Address);

            MessagesOf(page).Should().ContainSingle().Which.Should()
                .StartWith($"The central configurations file {Central} has an error: ").And
                .EndWith(" So the configurations weren't synced, and this computer's are used.");
            File.ReadAllText(ConfigurationsFilePath).Should().Be(before);
        }

        // Emptied, a change in the central file no longer comes here
        [Test]
        public async Task SyncingStopsWithoutACentralFile()
        {
            await SyncWithTheCentralFile();
            var page = await OpenPage(Address);

            var after = await SaveTheCentralFile(page, "");

            MessagesOf(after).Should().Equal(Saved);
            TheConfigurationsFile[ConfigSync.CentralFileSetting].Should().BeNull();
            File.Exists(ConfigSync.LastSyncedPathOf(LocalPath)).Should().BeFalse();
            ChangeTheCentralFile(central => central["RenameConfigs"]!["central-rename"] = new JObject { ["FilenamePattern"] = "central_{name}" });
            await OpenPage(Address);
            NamesIn(TheConfigurationsFile, "RenameConfigs").Should().Equal("test-rename");
        }

        // Rather than merged as of the earlier sync, which would take everything changed here since for this computer's changes
        [Test]
        public async Task TheCentralFileNamedAgainIsJoined()
        {
            await SyncWithTheCentralFile();
            var page = await OpenPage(Address);
            await SaveTheCentralFile(page, "");
            ChangeTheConfigurationsFile(configurations => ((JObject)configurations["ConvertConfigs"]!).Remove("test-convert"));
            page = await OpenPage(Address);

            var after = await SaveTheCentralFile(page, Central);

            MessagesOf(after).Should().Equal(Saved, JoinedMessage(Central, true));
            NamesIn(TheConfigurationsFile, "ConvertConfigs").Should().Equal("test-convert");
            NamesIn(TheCentralFile, "ConvertConfigs").Should().Equal("test-convert");
        }

        [Test]
        public async Task AnotherCentralFileNamedIsJoined()
        {
            await SyncWithTheCentralFile();
            WriteTheCentralFile(OtherCentral, """{ "FormatVersion": 1, "RenameConfigs": { "central-rename": { "FilenamePattern": "central_{name}" } } }""");
            var page = await OpenPage(Address);

            var after = await SaveTheCentralFile(page, OtherCentral);

            MessagesOf(after).Should().Equal(Saved, JoinedMessage(OtherCentral, true));
            NamesIn(TheConfigurationsFile, "RenameConfigs").Should().Equal("central-rename");
            NamesIn(TheCentralFile, "RenameConfigs").Should().Equal("test-rename");
        }
    }
}
