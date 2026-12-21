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
    // The Settings page's General tab: the local configurations file, which appsettings.json names, and the web address, which
    // the configurations file has. These tests move the configurations file, so the guard takes any file in the test's folder
    // here, and the setting is set back after each test. An empty setting names the file in the system's place, the test's own
    // here (see WebTestBase.TestPlatform).
    public class SettingsPageGeneralTabTest : WebTestBase
    {
        private const string Address = "/Settings?tab=general";

        private const string Saved = "Saved the changes.";

        private const string MakeThemAgain = "The page shows the settings as they are now: make the changes again.";

        private const string NewAddressNote = "The web uses the new address when it starts again.";

        // Where a test moves the configurations file to, made by the move
        private const string Moved = "moved";

        private string MovedFilePath => Path.Combine(tempFolderPath, Moved, ConfigService.FileName);

        private string SettingsFilePath => Path.Combine(tempFolderPath, ConfigService.SettingsFileName);

        protected override bool IsTheTestsOwn(string configurationsFilePath)
        {
            var relative = Path.GetRelativePath(tempFolderPath, configurationsFilePath);
            return !Path.IsPathRooted(relative) && !relative.StartsWith("..");
        }

        [SetUp]
        public void WriteTheFilesFresh()
        {
            WriteTheConfigurationsFile(TestConfigurations);
            WriteTheSettingsFile(ConfigurationsFilePath);
            if (Directory.Exists(Path.Combine(tempFolderPath, Moved))) Directory.Delete(Path.Combine(tempFolderPath, Moved), true);
            if (File.Exists(Path.Combine(tempFolderPath, "blocked"))) File.Delete(Path.Combine(tempFolderPath, "blocked"));
            if (Directory.Exists(TestPlatform.ApplicationDataFolderPath)) Directory.Delete(TestPlatform.ApplicationDataFolderPath, true);
        }

        // After the guard looked at the file the test left the web with; appsettings.json written first, as a test can break it
        [TearDown]
        public async Task SetTheSettingBack()
        {
            await CheckTheConfigurationsFile();
            WriteTheSettingsFile(ConfigurationsFilePath);
            ConfigServiceOfTheWeb.ChangeFileSetting(ConfigurationsFilePath);
        }

        private string? FileSettingWritten => (string?)JObject.Parse(File.ReadAllText(SettingsFilePath))[ConfigService.FileSetting];

        private static string FieldOf(IHtmlDocument page, string name) => ((IHtmlInputElement)page.QuerySelector($"[name='{name}']")!).Value;

        private static string[] NotesOf(IHtmlDocument page) => page.QuerySelectorAll("#general .form-text:not(.d-none)").Select(note => string.Join(" ", note.TextContent.Split((char[]?)null, System.StringSplitOptions.RemoveEmptyEntries))).Where(text => text.Length > 0).ToArray();

        private string? WebAddressInTheFile => WebAddressSetting.AddressOf(TheConfigurationsFile);

        private void SaveTheWebAddress(string address) => ChangeTheConfigurationsFile(configurations => WebAddressSetting.SetInto(configurations, address));

        // Save pressed, with the fields as the user filled them in, and the configurations' changes the page's script sends
        private async Task<IHtmlDocument> Save(IHtmlDocument page, string field, string value, string changes)
        {
            var form = (IHtmlFormElement)page.GetElementById("SettingsForm")!;
            Fill(form, field, value);
            ((IHtmlInputElement)form.Elements.Single(element => element.GetAttribute("name") == "Changes")).Value = changes;
            using var response = await SendForm(form);
            return await PageAfter(response);
        }

        private Task<IHtmlDocument> Save(IHtmlDocument page, string field, string value) => Save(page, field, value, "{}");

        // As the script sends a delete, with the fingerprint the page showed
        private static string DeleteOfTheConvertConfiguration(IHtmlDocument page)
        {
            var row = page.QuerySelectorAll("table[data-section='ConvertConfigs'] tbody tr").Single(row => row.GetAttribute("data-name") == "test-convert");
            return JsonConvert.SerializeObject(new { Deletes = new[] { new { Section = "ConvertConfigs", Name = "test-convert", Fingerprint = row.GetAttribute("data-fingerprint") } } });
        }

        private static string[] ConvertConfigurationsOf(string path) => (JObject.Parse(File.ReadAllText(path))["ConvertConfigs"] as JObject)?.Properties().Select(entry => entry.Name).ToArray() ?? [];

        private async Task<JObject> AnswerTo(string address)
        {
            using var response = await client.GetAsync(address);
            response.EnsureSuccessStatusCode();
            return JObject.Parse(await response.Content.ReadAsStringAsync());
        }

        // E.g. edited by hand after the web found the configurations file, which it keeps using: the setting can't be read, so it
        // can't be changed, and the page says why
        [TestCase("{ \"ConfigurationsFile\": ")]
        [TestCase("{ \"ConfigurationsFile\": 5 }")]
        public async Task AnErrorInAppsettingsJsonIsShown(string settings)
        {
            File.WriteAllText(SettingsFilePath, settings);

            var page = await OpenPage(Address);

            var error = settings.EndsWith('}') ? $"The settings file {SettingsFilePath} has an error: {ConfigService.FileSetting} has to be a path in quotes." : $"The settings file {SettingsFilePath} isn't valid JSON: ";
            ErrorsOf(page).Should().ContainSingle().Which.Should().StartWith(error);
            page.QuerySelector("[name='FileSetting']")!.HasAttribute("disabled").Should().BeTrue();
            page.QuerySelectorAll("table[data-section='RenameConfigs'] tbody tr").Select(row => row.GetAttribute("data-name")).Should().Equal("test-rename");
        }

        // On a page opened before: the setting can't be read, to see whether another program changed it meanwhile
        [Test]
        public async Task AnotherConfigurationsFileIsntSavedWhileAppsettingsJsonHasAnError()
        {
            var page = await OpenPage(Address);
            File.WriteAllText(SettingsFilePath, "{ \"ConfigurationsFile\": ");

            var after = await Save(page, "FileSetting", MovedFilePath);

            ErrorsOf(after).Should().Contain(error => error.StartsWith($"Nothing was saved: The settings file {SettingsFilePath} isn't valid JSON: "));
            File.ReadAllText(SettingsFilePath).Should().Be("{ \"ConfigurationsFile\": ");
            File.Exists(MovedFilePath).Should().BeFalse();
            ConfigServiceOfTheWeb.ConfigPath.Should().Be(ConfigurationsFilePath);
        }

        // Its error is at the field, from the page's script (AFolderIsntAConfigurationsFile), not among the page's
        [Test]
        public async Task AFolderInAppsettingsJsonCanBeChanged()
        {
            WriteTheSettingsFile(".");

            var page = await OpenPage(Address);

            ErrorsOf(page).Should().BeEmpty();
            page.QuerySelector("[name='FileSetting']")!.HasAttribute("disabled").Should().BeFalse();
            FieldOf(page, "FileSetting").Should().Be(".");
        }

        // As written, also relative to the program's folder
        [TestCase(true)]
        [TestCase(false)]
        public async Task TheTabShowsTheConfigurationsFileSettingAsWritten(bool fullPath)
        {
            var setting = fullPath ? ConfigurationsFilePath : ConfigService.FileName;
            WriteTheSettingsFile(setting);

            var page = await OpenPage(Address);

            FieldOf(page, "FileSetting").Should().Be(setting);
            FieldOf(page, "LoadedFileSetting").Should().Be(setting);
            page.QuerySelector("[name='FileSetting']")!.GetAttribute("data-path").Should().Be(Path.GetFullPath(ConfigurationsFilePath));
            NotesOf(page).Should().NotContain(note => note.StartsWith("This web"));
        }

        // Empty for the default, which the field shows; a saved one the web doesn't run at yet has a note
        [TestCase(null)]
        [TestCase("http://photo-pc:5080")]
        public async Task TheTabShowsTheWebAddress(string? address)
        {
            if (address != null) SaveTheWebAddress(address);

            var page = await OpenPage(Address);

            FieldOf(page, "WebAddress").Should().Be(address ?? "");
            FieldOf(page, "LoadedWebAddress").Should().Be(address ?? "");
            page.QuerySelector("[name='WebAddress']")!.GetAttribute("placeholder").Should().Be(WebStart.DefaultAddress);
            var runsAt = $"The web runs at {WebStart.DefaultAddress} now.";
            if (address == null) NotesOf(page).Should().NotContain(runsAt);
            else NotesOf(page).Should().Contain(runsAt);
        }

        // As the page asks while it's typed: the file the setting names, relative to the program's folder, and whether it's there
        [TestCase("configurations.json", true)]
        [TestCase(" configurations.json ", true)]
        [TestCase("moved/configurations.json", false)]
        public async Task ThePlaceOfTheConfigurationsFileWhileItsTyped(string setting, bool exists)
        {
            var answer = await AnswerTo($"/Settings?handler=FilePlace&setting={System.Uri.EscapeDataString(setting)}");

            ((string?)answer["path"]).Should().Be(Path.GetFullPath(Path.Combine(tempFolderPath, setting.Trim())));
            ((bool)answer["exists"]!).Should().Be(exists);
            ((string?)answer["error"]).Should().BeNull();
        }

        [Test]
        public async Task ThePlaceOfAConfigurationsFileGivenByItsFullPath()
        {
            var answer = await AnswerTo($"/Settings?handler=FilePlace&setting={System.Uri.EscapeDataString(MovedFilePath)}");

            ((string?)answer["path"]).Should().Be(MovedFilePath);
            ((bool)answer["exists"]!).Should().BeFalse();
        }

        // A folder, also one that isn't there yet but is written as one
        [TestCase(".")]
        [TestCase("moved/")]
        public async Task AFolderIsntAConfigurationsFile(string setting)
        {
            var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(tempFolderPath, setting)));

            var answer = await AnswerTo($"/Settings?handler=FilePlace&setting={System.Uri.EscapeDataString(setting)}");

            ((string?)answer["path"]).Should().BeNull();
            ((string?)answer["error"]).Should().Be($"{folder} is a folder, but it has to be the configurations file itself, e.g. {Path.Combine(folder, ConfigService.FileName)}.");
        }

        private const string StartWithHttp = "The web address has to start with http:// or https:// and name a computer, e.g. http://localhost:5000.";

        private const string EveryNetworkCard = "The web can't listen on every network card yet: give this computer's name instead.";

        [TestCase("", null)]
        [TestCase("http://localhost:5000", null)]
        [TestCase("https://photo-pc", null)]
        [TestCase("photo-pc:5000", StartWithHttp)]
        [TestCase("ftp://photo-pc", StartWithHttp)]
        [TestCase("http://0.0.0.0:5000", EveryNetworkCard)]
        [TestCase("http://*:5000", EveryNetworkCard)]
        [TestCase("http://photo-pc:5000/photos", "The web address can only have a computer's name and a port, e.g. http://localhost:5000.")]
        public async Task TheWebAddressIsCheckedWhileItsTyped(string address, string? error)
        {
            var answer = await AnswerTo($"/Settings?handler=WebAddress&address={System.Uri.EscapeDataString(address)}");

            ((string?)answer["error"]).Should().Be(error);
        }

        // Kestrel listens on every network card for any name but this computer's own, and the web has no sign-in
        [TestCase("", false)]
        [TestCase("http://localhost:5000", false)]
        [TestCase("http://127.0.0.1:5000", false)]
        [TestCase("http://[::1]:5000", false)]
        [TestCase("http://photo-pc:5000", true)]
        [TestCase("http://192.168.1.10:5000", true)]
        public async Task AWebAddressOtherComputersReachIsNamedWhileItsTyped(string address, bool reachable)
        {
            var answer = await AnswerTo($"/Settings?handler=WebAddress&address={System.Uri.EscapeDataString(address)}");

            ((bool)answer["reachable"]!).Should().Be(reachable);
        }

        // As Save takes them, without the spaces around them: one folder's name both Windows and Linux take, or empty for the
        // folder of photos itself
        [TestCase("JpgFolder", "", null)]
        [TestCase("RawFolder", "RAW", null)]
        [TestCase("RawFolder", " Raws ", null)]
        [TestCase("JpgFolder", "JPG originals", null)]
        [TestCase("RawFolder", "RAW/2024", "The RAW folder has to be one folder's name, without any of / \\ : * ? \" < > |.")]
        [TestCase("JpgFolder", "JPG\tcopies", "The JPG folder has to be one folder's name, without any of / \\ : * ? \" < > |.")]
        [TestCase("RawFolder", "RAW.", "The RAW folder can't start or end with a space, nor end with a dot.")]
        [TestCase("JpgFolder", ".jpgs", "The JPG folder can't start with a dot, as such a folder is hidden.")]
        [TestCase("RawFolder", "@eaDir", "The RAW folder can't be @eaDir, the system's own folder.")]
        public async Task TheJpgAndRawFoldersAreCheckedWhileTheyreTyped(string setting, string name, string? error)
        {
            var answer = await AnswerTo($"/Settings?handler=FolderName&setting={setting}&name={System.Uri.EscapeDataString(name)}");

            ((string?)answer["error"]).Should().Be(error);
        }

        // What only a broken page asks
        [TestCase("")]
        [TestCase("Folder")]
        [TestCase("rawfolder")]
        public async Task OnlyTheJpgAndRawFoldersAreChecked(string setting)
        {
            using var response = await client.GetAsync($"/Settings?handler=FolderName&setting={setting}&name=RAW");

            response.StatusCode.Should().Be(System.Net.HttpStatusCode.BadRequest);
        }

        private JToken? FolderInTheFile(string setting) => TheConfigurationsFile[setting];

        private void SetTheFoldersInTheFile(params (string Setting, string? Name)[] folders) => ChangeTheConfigurationsFile(configurations =>
        {
            foreach (var (setting, name) in folders) configurations[setting] = name;
        });

        // The file's, in any letter case; without the RAW folder's setting the RAWs are in RAW, which the field shows as its value,
        // so a save never empties it by accident; an empty one is the folder of photos itself
        [TestCase(null, null, "", "RAW")]
        [TestCase("JPG", "", "JPG", "")]
        [TestCase("", "Raws", "", "Raws")]
        public async Task TheTabShowsTheJpgAndRawFolders(string? jpgFolder, string? rawFolder, string jpgField, string rawField)
        {
            ChangeTheConfigurationsFile(configurations =>
            {
                if (jpgFolder != null) configurations["jpgfolder"] = jpgFolder;
                if (rawFolder != null) configurations["RAWFOLDER"] = rawFolder;
            });

            var page = await OpenPage(Address);

            (FieldOf(page, "JpgFolder"), FieldOf(page, "LoadedJpgFolder"), FieldOf(page, "RawFolder"), FieldOf(page, "LoadedRawFolder")).Should().Be((jpgField, jpgField, rawField, rawField));
            page.QuerySelector("label[for='JpgFolder']")!.TextContent.Trim().Should().Be("JPG folder");
            page.QuerySelector("label[for='RawFolder']")!.TextContent.Trim().Should().Be("RAW folder");
            page.QuerySelector("[name='RawFolder']")!.HasAttribute("placeholder").Should().BeFalse();
            NotesOf(page).Should().Contain(AppConfig.FolderSettingsDescription);
        }

        // Only the one changed, without the spaces around it; the other stays missing, as the program reads it the same
        [TestCase("Raws")]
        [TestCase(" Raws ")]
        public async Task SaveWritesAFolderChanged(string rawFolder)
        {
            var page = await OpenPage(Address);

            var after = await Save(page, "RawFolder", rawFolder);

            MessagesOf(after).Should().Equal(Saved);
            ((string?)FolderInTheFile("RawFolder")).Should().Be("Raws");
            FolderInTheFile("JpgFolder").Should().BeNull();
            FieldOf(after, "RawFolder").Should().Be("Raws");
        }

        // Empty in the file, as a missing setting means RAW: the RAWs beside the JPGs
        [Test]
        public async Task AnEmptiedRawFolderIsWrittenEmpty()
        {
            var page = await OpenPage(Address);

            var after = await Save(page, "RawFolder", "");

            MessagesOf(after).Should().Equal(Saved);
            ((string?)FolderInTheFile("RawFolder")).Should().BeEmpty();
            FieldOf(after, "RawFolder").Should().BeEmpty();
        }

        // As a browser leaves out a field it can't change: nothing of it changes, where an emptied one would
        [Test]
        public async Task AFolderFieldThatWasntSentChangesNothing()
        {
            SetTheFoldersInTheFile(("JpgFolder", "JPG"));
            var page = await OpenPage(Address);
            var form = (IHtmlFormElement)page.GetElementById("SettingsForm")!;
            foreach (var name in new[] { "JpgFolder", "RawFolder" }) form.Elements.Single(element => element.GetAttribute("name") == name).Remove();

            var after = await Save(page, "WebAddress", "http://photo-pc:5080");

            MessagesOf(after).Should().Equal($"{Saved} {NewAddressNote}");
            ((string?)FolderInTheFile("JpgFolder")).Should().Be("JPG");
            FolderInTheFile("RawFolder").Should().BeNull();
        }

        // Nor the page's other changes, as Save writes all or none
        [Test]
        public async Task AFolderNameThatCantBeOneIsntSaved()
        {
            var before = File.ReadAllText(ConfigurationsFilePath);
            var page = await OpenPage(Address);

            var after = await Save(page, "JpgFolder", ".jpgs", DeleteOfTheConvertConfiguration(page));

            ErrorsOf(after).Should().Equal("Nothing was saved. The JPG folder can't start with a dot, as such a folder is hidden.");
            File.ReadAllText(ConfigurationsFilePath).Should().Be(before);
        }

        [Test]
        public async Task AFolderChangedMeanwhileIsntOverwritten()
        {
            var page = await OpenPage(Address);
            SetTheFoldersInTheFile(("RawFolder", "Theirs"));

            var after = await Save(page, "RawFolder", "Raws");

            ErrorsOf(after).Should().Equal($"Nothing was saved, as another program meanwhile changed the RAW folder. {MakeThemAgain}");
            ((string?)FolderInTheFile("RawFolder")).Should().Be("Theirs");
            FieldOf(after, "RawFolder").Should().Be("Theirs");
        }

        // Only a folder changed on the page is checked against the file: the other program's stays
        [Test]
        public async Task AFolderChangedMeanwhileDoesntStopTheOtherChanges()
        {
            var page = await OpenPage(Address);
            SetTheFoldersInTheFile(("RawFolder", "Theirs"));

            var after = await Save(page, "WebAddress", "http://photo-pc:5080");

            MessagesOf(after).Should().Equal($"{Saved} {NewAddressNote}");
            WebAddressInTheFile.Should().Be("http://photo-pc:5080");
            ((string?)FolderInTheFile("RawFolder")).Should().Be("Theirs");
            FieldOf(after, "RawFolder").Should().Be("Theirs");
        }

        // A browser doesn't send them then, as they're greyed; a page opened before the file broke does
        [Test]
        public async Task TheFoldersCantBeChangedWhileTheConfigurationsCantBeLoaded()
        {
            var opened = await OpenPage(Address);
            BreakTheConfigurationsFile();

            var page = await OpenPage(Address);
            var after = await Save(opened, "RawFolder", "Raws");

            page.QuerySelector("[name='JpgFolder']")!.HasAttribute("disabled").Should().BeTrue();
            page.QuerySelector("[name='RawFolder']")!.HasAttribute("disabled").Should().BeTrue();
            NotesOf(page).Should().Contain("They can't be changed while the configurations can't be loaded.");
            ErrorsOf(after).Should().Contain("Nothing was saved, as the configurations can't be loaded any more.");
            File.ReadAllText(ConfigurationsFilePath).Should().Be(FileWithAnError);
        }

        // Also emptied, for the default
        [TestCase(null, "http://photo-pc:5080")]
        [TestCase("http://photo-pc:5080", "")]
        public async Task SaveWritesTheWebAddress(string? saved, string address)
        {
            if (saved != null) SaveTheWebAddress(saved);
            var page = await OpenPage(Address);

            var after = await Save(page, "WebAddress", address);

            MessagesOf(after).Should().Equal($"{Saved} {NewAddressNote}");
            WebAddressInTheFile.Should().Be(address.Length == 0 ? null : address);
            FieldOf(after, "WebAddress").Should().Be(address);
        }

        [Test]
        public async Task AWrongWebAddressIsntSaved()
        {
            var before = File.ReadAllText(ConfigurationsFilePath);
            var page = await OpenPage(Address);

            var after = await Save(page, "WebAddress", "photo-pc:5080", DeleteOfTheConvertConfiguration(page));

            ErrorsOf(after).Should().Equal($"Nothing was saved. {StartWithHttp}");
            File.ReadAllText(ConfigurationsFilePath).Should().Be(before);
        }

        [Test]
        public async Task AWebAddressChangedMeanwhileIsntOverwritten()
        {
            var page = await OpenPage(Address);
            SaveTheWebAddress("http://other-pc:5080");

            var after = await Save(page, "WebAddress", "http://photo-pc:5080");

            ErrorsOf(after).Should().Equal($"Nothing was saved, as another program meanwhile changed the web address. {MakeThemAgain}");
            WebAddressInTheFile.Should().Be("http://other-pc:5080");
            FieldOf(after, "WebAddress").Should().Be("http://other-pc:5080");
        }

        // Into a folder that isn't there yet; the setting as typed, also relative to the program's folder
        [TestCase(true)]
        [TestCase(false)]
        public async Task SaveCopiesTheConfigurationsToAPlaceWithoutAFile(bool fullPath)
        {
            var setting = fullPath ? MovedFilePath : $"{Moved}/{ConfigService.FileName}";
            var before = File.ReadAllText(ConfigurationsFilePath);
            var page = await OpenPage(Address);

            var after = await Save(page, "FileSetting", setting);

            MessagesOf(after).Should().Equal($"{Saved} The configurations were copied to {MovedFilePath}, the configurations file now. The old file stays as it was.");
            File.ReadAllText(MovedFilePath).Should().Be(before);
            File.ReadAllText(ConfigurationsFilePath).Should().Be(before);
            FileSettingWritten.Should().Be(setting);
            ConfigServiceOfTheWeb.ConfigPath.Should().Be(MovedFilePath);
            FieldOf(after, "FileSetting").Should().Be(setting);
            NotesOf(after).Should().NotContain(note => note.StartsWith("This web"));
        }

        // As the page asks while it's typed, for its "Default path:"
        [TestCase("")]
        [TestCase("  ")]
        public async Task ThePlaceOfAnEmptySettingIsTheSystemsPlace(string setting)
        {
            var answer = await AnswerTo($"/Settings?handler=FilePlace&setting={System.Uri.EscapeDataString(setting)}");

            ((string?)answer["path"]).Should().Be(DefaultFilePath);
            ((bool)answer["exists"]!).Should().BeFalse();
            ((string?)answer["error"]).Should().BeNull();
        }

        private string DefaultFilePath => Path.Combine(TestPlatform.ApplicationDataFolderPath, "FDR", ConfigService.FileName);

        // Emptied, as for a user who wants the file in the system's place again
        [Test]
        public async Task SaveCopiesTheConfigurationsToTheSystemsPlaceForAnEmptySetting()
        {
            var before = File.ReadAllText(ConfigurationsFilePath);
            var page = await OpenPage(Address);

            var after = await Save(page, "FileSetting", "");

            DefaultFilePath.Should().StartWith(tempFolderPath);
            MessagesOf(after).Should().Equal($"{Saved} The configurations were copied to {DefaultFilePath}, the configurations file now. The old file stays as it was.");
            File.ReadAllText(DefaultFilePath).Should().Be(before);
            FileSettingWritten.Should().BeEmpty();
            ConfigServiceOfTheWeb.ConfigPath.Should().Be(DefaultFilePath);
            FieldOf(after, "FileSetting").Should().BeEmpty();
        }

        // Saved before the copy, so the copy has it
        [Test]
        public async Task AChangeSavedWithTheMoveReachesTheCopy()
        {
            var page = await OpenPage(Address);

            var after = await Save(page, "FileSetting", MovedFilePath, DeleteOfTheConvertConfiguration(page));

            MessagesOf(after).Should().Equal($"{Saved} The configurations were copied to {MovedFilePath}, the configurations file now. The old file stays as it was.");
            ConvertConfigurationsOf(MovedFilePath).Should().BeEmpty();
            ConvertConfigurationsOf(ConfigurationsFilePath).Should().BeEmpty();
        }

        // A change saved with the move goes into the old file, before the move
        [Test]
        public async Task SaveTakesAConfigurationsFileThatsThereAsItIs()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(MovedFilePath)!);
            File.WriteAllText(MovedFilePath, """{ "FormatVersion": 1, "RenameConfigs": { "moved-rename": { "FilenamePattern": "moved_{name}" } } }""");
            var moved = File.ReadAllText(MovedFilePath);
            var page = await OpenPage(Address);

            var after = await Save(page, "FileSetting", MovedFilePath, DeleteOfTheConvertConfiguration(page));

            MessagesOf(after).Should().Equal($"{Saved} The configurations file is {MovedFilePath} now, with the configurations it had.");
            File.ReadAllText(MovedFilePath).Should().Be(moved);
            ConvertConfigurationsOf(ConfigurationsFilePath).Should().BeEmpty();
            ConfigServiceOfTheWeb.ConfigPath.Should().Be(MovedFilePath);
            after.QuerySelectorAll("table[data-section='RenameConfigs'] tbody tr").Select(row => row.GetAttribute("data-name")).Should().Equal("moved-rename");
        }

        // Nor the other changes
        [TestCase(".")]
        [TestCase("moved/")]
        public async Task TheConfigurationsFileIsntMovedToAFolder(string setting)
        {
            var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(tempFolderPath, setting)));
            var before = File.ReadAllText(ConfigurationsFilePath);
            var page = await OpenPage(Address);

            var after = await Save(page, "FileSetting", setting, DeleteOfTheConvertConfiguration(page));

            ErrorsOf(after).Should().Equal($"Nothing was saved. {folder} is a folder, but it has to be the configurations file itself, e.g. {Path.Combine(folder, ConfigService.FileName)}.");
            File.ReadAllText(ConfigurationsFilePath).Should().Be(before);
            FileSettingWritten.Should().Be(ConfigurationsFilePath);
            Directory.Exists(Path.Combine(tempFolderPath, Moved)).Should().BeFalse();
        }

        // Another program wrote the setting after the page loaded it: here the same file, written relative to the program's folder
        [Test]
        public async Task ASettingChangedMeanwhileIsntOverwritten()
        {
            var page = await OpenPage(Address);
            WriteTheSettingsFile(ConfigService.FileName);

            var after = await Save(page, "FileSetting", MovedFilePath);

            ErrorsOf(after).Should().Equal($"Nothing was saved, as another program meanwhile changed the configurations file. {MakeThemAgain}");
            FileSettingWritten.Should().Be(ConfigService.FileName);
            FieldOf(after, "FileSetting").Should().Be(ConfigService.FileName);
            File.Exists(MovedFilePath).Should().BeFalse();
        }

        // The file it found when it first needed one
        [Test]
        public async Task TheTabSaysTheWebUsesItsFileUntilItStartsAgain()
        {
            WriteTheSettingsFile(MovedFilePath);

            var page = await OpenPage(Address);

            FieldOf(page, "FileSetting").Should().Be(MovedFilePath);
            NotesOf(page).Should().Contain($"This web uses {Path.GetFullPath(ConfigurationsFilePath)} until it starts again.");
        }

        // A file in the way of the folder the configurations would be copied to
        [Test]
        public async Task TheOtherChangesAreSavedWhenTheConfigurationsCantBeMoved()
        {
            File.WriteAllText(Path.Combine(tempFolderPath, "blocked"), "");
            var page = await OpenPage(Address);

            var after = await Save(page, "FileSetting", Path.Combine(tempFolderPath, "blocked", ConfigService.FileName), DeleteOfTheConvertConfiguration(page));

            MessagesOf(after).Should().Equal(Saved);
            ErrorsOf(after).Should().ContainSingle().Which.Should().StartWith("The other changes were saved, but not the configurations file: ");
            ConvertConfigurationsOf(ConfigurationsFilePath).Should().BeEmpty();
            FileSettingWritten.Should().Be(ConfigurationsFilePath);
            ConfigServiceOfTheWeb.ConfigPath.Should().Be(Path.GetFullPath(ConfigurationsFilePath));
        }
    }
}
