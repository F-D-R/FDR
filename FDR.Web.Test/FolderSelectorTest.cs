using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading.Tasks;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Web.Test
{
    // Where the folder and file selectors open and what they list, as the web answers their script; the script itself needs a
    // browser. The folder Select took last is one for the whole web, so it's forgotten before each test.
    public class FolderSelectorTest : WebTestBase
    {
        [SetUp]
        public void StartWithoutTheFoldersOfTheTestBefore()
        {
            foreach (var name in new[] { "photos", "settings" })
                if (Directory.Exists(Path.Combine(tempFolderPath, name))) Directory.Delete(Path.Combine(tempFolderPath, name), true);
            SelectedFolderOfTheWeb.Folder = null;
        }

        private async Task<IElement[]> OptionElementsOf(string address)
        {
            using var response = await client.GetAsync(address);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            return new HtmlParser().ParseDocument($"<select>{await response.Content.ReadAsStringAsync()}</select>").QuerySelectorAll("option").ToArray();
        }

        // The names of the options the web answers with, as the selector shows them
        private async Task<string[]> OptionsOf(string address) => (await OptionElementsOf(address)).Select(option => option.TextContent).ToArray();

        private static string SubfoldersOf(string folder, bool forFileSelector) => $"/Folder/Subfolders?folder={Uri.EscapeDataString(folder)}" + (forFileSelector ? "&forFileSelector=true" : "");

        private static string SubfoldersOf(string folder) => SubfoldersOf(folder, false);

        private static string FilesOf(string folder) => $"/Folder/Files?folder={Uri.EscapeDataString(folder)}";

        private async Task<string> StartOf(string folder)
        {
            using var response = await client.GetAsync($"/Folder/Folder?folder={Uri.EscapeDataString(folder)}");
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            return await response.Content.ReadAsStringAsync();
        }

        // As a selector's Select tells it, with the security code of the page it's on
        private async Task<HttpResponseMessage> Select(string folder, bool withSecurityCode)
        {
            var page = await OpenPage("/Hash");
            var token = ValueOf(FormOf(page), "__RequestVerificationToken");
            using var request = new HttpRequestMessage(HttpMethod.Post, "/Folder/Selected") { Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["folder"] = folder }) };
            if (withSecurityCode) request.Headers.Add("RequestVerificationToken", token);
            return await client.SendAsync(request);
        }

        // The drive's root the web runs on, where a selector opens without a folder
        private static string DefaultFolder => new DirectoryInfo("/").FullName;

        [Test]
        public async Task ASelectorOpensAtTheFieldsFolder()
        {
            var folder = NewFolder("photos", "2024");

            (await StartOf(folder)).Should().Be(folder);
        }

        // E.g. a folder renamed, or on a card taken out; the file selector gives the file's path
        [TestCase("2024", "240401", "raw")]
        [TestCase("2024", "configurations.json")]
        public async Task AFolderThatIsntThereOpensAtTheNearestAboveIt(params string[] names)
        {
            NewFolder("photos", "2024");

            var start = await StartOf(Path.Combine([tempFolderPath, "photos", .. names]));

            start.Should().Be(Path.Combine(tempFolderPath, "photos", "2024"));
        }

        [Test]
        public async Task AnEmptyFieldOpensAtTheFolderSelectedLast()
        {
            var folder = NewFolder("photos", "2024");
            (await Select(folder, true)).StatusCode.Should().Be(HttpStatusCode.NoContent);

            (await StartOf("")).Should().Be(folder);
            SelectedFolderOfTheWeb.Folder.Should().Be(folder);
        }

        [Test]
        public async Task AnEmptyFieldOpensAtTheDefaultWithoutAFolderSelected()
        {
            (await StartOf("")).Should().Be(DefaultFolder);
        }

        // The selector shows only folders that are there, so it's a page's broken or old script. The relative one is the web's
        // current folder, which is there.
        [TestCase("empty")]
        [TestCase("relative")]
        [TestCase("not there")]
        public async Task SelectKeepsOnlyTheFullPathOfAFolderThatIsThere(string folder)
        {
            var selected = NewFolder("photos", "2024");
            await Select(selected, true);
            var path = folder == "empty" ? "" : folder == "relative" ? "." : Path.Combine(tempFolderPath, "photos", "2025");

            (await Select(path, true)).StatusCode.Should().Be(HttpStatusCode.NoContent);

            SelectedFolderOfTheWeb.Folder.Should().Be(selected);
        }

        [Test]
        public async Task SelectWithoutThePagesSecurityCodeIsRefused()
        {
            var folder = NewFolder("photos", "2024");

            (await Select(folder, false)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

            SelectedFolderOfTheWeb.Folder.Should().BeNull();
        }

        [Test]
        public async Task TheDrivesAreTheReadyOnesWithTheFoldersSelected()
        {
            var folder = NewFolder("photos", "2024");

            var options = await OptionElementsOf($"/Folder/Drives?folder={Uri.EscapeDataString(folder)}");

            options.Select(option => option.GetAttribute("value")).Should().Equal(DriveInfo.GetDrives().Where(drive => drive.IsReady).Select(drive => drive.Name));
            options.Where(option => option.HasAttribute("selected")).Select(option => option.GetAttribute("value")).Should().Equal(Path.GetPathRoot(folder));
        }

        // Each by name, with its full path; the folder above first, as ".."
        [Test]
        public async Task TheSubfoldersAreListedAfterTheFolderAbove()
        {
            var folder = NewFolder("photos");
            NewFolder("photos", "2023");
            NewFolder("photos", "2024");

            var options = await OptionElementsOf(SubfoldersOf(folder));

            options.Select(option => (option.TextContent, option.GetAttribute("value"))).Should().Equal(
                ("..", tempFolderPath), ("2023", Path.Combine(folder, "2023")), ("2024", Path.Combine(folder, "2024")));
        }

        [Test]
        public async Task ADrivesRootHasNoFolderAbove()
        {
            var options = await OptionsOf(SubfoldersOf(Path.GetPathRoot(tempFolderPath)!));

            options.Should().NotBeEmpty().And.NotContain("..");
        }

        // As Explorer leaves out "protected operating system files"; one only hidden is the user's
        [Test]
        public async Task AHiddenSystemFolderIsntListed()
        {
            var folder = NewFolder("photos");
            NewFolder("photos", "2024");
            new DirectoryInfo(NewFolder("photos", "hidden")).Attributes |= FileAttributes.Hidden;
            new DirectoryInfo(NewFolder("photos", "system")).Attributes |= FileAttributes.Hidden | FileAttributes.System;

            var options = await OptionsOf(SubfoldersOf(folder));

            options.Should().Equal("..", "2024", "hidden");
        }

        // E.g. one gone meanwhile, which the selector opened before
        [Test]
        public async Task AFolderThatIsntThereListsTheDefault()
        {
            var options = await OptionsOf(SubfoldersOf(Path.Combine(tempFolderPath, "photos", "2025")));

            options.Should().Equal(await OptionsOf(SubfoldersOf(DefaultFolder)));
        }

        // The test denies itself the listing of a folder of its own, e.g. another user's profile, and lifts that after
        private static void SetListingDenied(string path, bool denied)
        {
            if (!OperatingSystem.IsWindows()) throw new IgnoreException("A folder that can't be listed is made with Windows' access rules.");
            var folder = new DirectoryInfo(path);
            var security = folder.GetAccessControl();
            var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
            if (denied) security.AddAccessRule(rule);
            else security.RemoveAccessRule(rule);
            folder.SetAccessControl(security);
        }

        // Tried on a local drive only
        [Test]
        public async Task AFolderThatCantBeListedIsntListed()
        {
            var folder = NewFolder("photos");
            NewFolder("photos", "2024");
            var locked = NewFolder("photos", "locked");
            SetListingDenied(locked, true);
            try
            {
                var options = await OptionsOf(SubfoldersOf(folder));

                options.Should().Equal("..", "2024");
            }
            finally
            {
                SetListingDenied(locked, false);
            }
        }

        // With an error, so the selector keeps the folder it had and shows why
        [Test]
        public async Task AFolderThatCantBeOpenedSaysWhy()
        {
            var locked = NewFolder("photos", "locked");
            SetListingDenied(locked, true);
            try
            {
                using var response = await client.GetAsync(SubfoldersOf(locked));

                response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
                (await response.Content.ReadAsStringAsync()).Should().Be($"{locked} can't be opened: access is denied.");
            }
            finally
            {
                SetListingDenied(locked, false);
            }
        }

        // In any letter case, also on Linux, by name in any letter case
        [Test]
        public async Task TheFilesAreTheJsonFilesByName()
        {
            var folder = NewFolder("settings");
            foreach (var name in new[] { "c.json", "B.JSON", "a.Json", "photo.jpg", "notes.txt", "d.json.bak" })
                File.WriteAllText(Path.Combine(folder, name), "{}");
            NewFolder("settings", "e.json");

            var options = await OptionsOf(FilesOf(folder));

            options.Should().Equal("a.Json", "B.JSON", "c.json");
        }

        // Every hidden one, not only the system's own as the folders: the listing skips them (EnumerationOptions' default), on
        // Linux and a Mac a dot-file too, which .NET marks hidden there
        [Test]
        public async Task AHiddenFileIsntListed()
        {
            var folder = NewFolder("settings");
            foreach (var name in new[] { "configurations.json", "hidden.json", "system.json" })
                File.WriteAllText(Path.Combine(folder, name), "{}");
            File.SetAttributes(Path.Combine(folder, "hidden.json"), FileAttributes.Hidden);
            File.SetAttributes(Path.Combine(folder, "system.json"), FileAttributes.Hidden | FileAttributes.System);

            var options = await OptionsOf(FilesOf(folder));

            options.Should().Equal("configurations.json");
        }

        [Test]
        public async Task AFolderThatIsntThereHasNoFiles()
        {
            var options = await OptionsOf(FilesOf(Path.Combine(tempFolderPath, "settings", "2025")));

            options.Should().BeEmpty();
        }

        // Which Linux marks neither hidden nor system, and Windows doesn't see over the network: the library's listings skip
        // them by name. Neither selector lists them.
        [TestCase("@eaDir", false)]
        [TestCase("#recycle", false)]
        [TestCase("#snapshot", false)]
        [TestCase("@EADIR", false)]
        [TestCase("$RECYCLE.BIN", false)]
        [TestCase("System Volume Information", false)]
        [TestCase("@eaDir", true)]
        [TestCase("System Volume Information", true)]
        public async Task TheSystemsOwnFoldersArentListed(string name, bool forFileSelector)
        {
            var folder = NewFolder("photos");
            NewFolder("photos", "2024");
            NewFolder("photos", name);

            var options = await OptionsOf(SubfoldersOf(folder, forFileSelector));

            options.Should().Equal("..", "2024");
        }

        // A dot-folder is never one of photos, which the library doesn't go into, but on Linux and a Mac the configurations
        // file's default place is in one, ~/.config/FDR
        [TestCase(false, new[] { "..", "2024" })]
        [TestCase(true, new[] { "..", ".config", "2024" })]
        public async Task ADotFolderIsListedOnlyInTheFileSelector(bool forFileSelector, string[] listed)
        {
            var folder = NewFolder("photos");
            NewFolder("photos", "2024");
            NewFolder("photos", ".config");

            var options = await OptionsOf(SubfoldersOf(folder, forFileSelector));

            options.Should().Equal(listed);
        }

        // On Windows, where a dot-file isn't hidden (see AHiddenFileIsntListed)
        [Test]
        public async Task TheFileSelectorListsADotFile()
        {
            var folder = NewFolder("settings");
            File.WriteAllText(Path.Combine(folder, "configurations.json"), "{}");
            File.WriteAllText(Path.Combine(folder, ".configurations.json"), "{}");

            var options = await OptionsOf(FilesOf(folder));

            options.Should().Equal(".configurations.json", "configurations.json");
        }
    }
}
