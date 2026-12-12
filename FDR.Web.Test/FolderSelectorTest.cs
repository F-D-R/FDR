using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using AngleSharp.Html.Parser;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Web.Test
{
    // What the folder and file selectors list, as the web answers their script; the script itself needs a browser
    public class FolderSelectorTest : WebTestBase
    {
        [SetUp]
        public void DeleteTheFoldersOfTheTestBefore()
        {
            foreach (var name in new[] { "photos", "settings" })
                if (Directory.Exists(Path.Combine(tempFolderPath, name))) Directory.Delete(Path.Combine(tempFolderPath, name), true);
        }

        // The names of the options the web answers with, as the selector shows them
        private async Task<string[]> OptionsOf(string address)
        {
            using var response = await client.GetAsync(address);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            var options = new HtmlParser().ParseDocument($"<select>{await response.Content.ReadAsStringAsync()}</select>").QuerySelectorAll("option");
            return options.Select(option => option.TextContent).ToArray();
        }

        private static string SubfoldersOf(string folder, bool forFileSelector) => $"/Folder/Subfolders?folder={Uri.EscapeDataString(folder)}" + (forFileSelector ? "&forFileSelector=true" : "");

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

        [Test]
        public async Task TheFileSelectorListsADotFile()
        {
            var folder = NewFolder("settings");
            File.WriteAllText(Path.Combine(folder, "configurations.json"), "{}");
            File.WriteAllText(Path.Combine(folder, ".configurations.json"), "{}");

            var options = await OptionsOf($"/Folder/Files?folder={Uri.EscapeDataString(folder)}");

            options.Should().Equal(".configurations.json", "configurations.json");
        }
    }
}
