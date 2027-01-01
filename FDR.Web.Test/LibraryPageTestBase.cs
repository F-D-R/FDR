using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AwesomeAssertions;
using FDR.Tools.Library;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FDR.Web.Test
{
    // The pages of the photo library, each test with a library of its own, which it fills without photos
    [Platform("Win")]
    public abstract class LibraryPageTestBase : WebTestBase
    {
        private int libraryCount;

        protected string LibraryPath => Path.Combine(tempFolderPath, $"library{libraryCount}.db");

        // A file of its own for each test, as the web keeps what it read from one, and as Windows can refuse its lock file for a while
        // after the lock before
        [SetUp]
        public void GiveTheWebANewLibrary()
        {
            libraryCount++;
            ChangeTheConfigurationsFile(configurations => configurations["LibraryDatabaseFile"] = LibraryPath);
            ConfigServiceOfTheWeb.LibraryPath.Should().Be(LibraryPath);
        }

        private protected void ChangeTheLibrary(System.Action<LibraryDatabase> change)
        {
            using var database = LibraryDatabase.Open(LibraryPath);
            database.InTransaction(() => change(database));
        }

        protected void DeleteTheLibrary() => File.Delete(LibraryPath);

        protected void DamageTheLibrary() => File.WriteAllText(LibraryPath, new string('x', 5000));

        protected string DamagedMessage => $"The library {LibraryPath} is damaged. The web's Library page shows what you can do.";

        // What the program wrote into the page's script, by the name there
        protected static JToken GivenToTheScript(IHtmlDocument page, string name) =>
            JToken.Parse(page.QuerySelectorAll("script").Select(script => Regex.Match(script.TextContent, $@"\bconst {name} = (.*);\r?$", RegexOptions.Multiline)).Single(match => match.Success).Groups[1].Value);

        // As the page's script sends it, with the page's security code
        protected async Task<HttpResponseMessage> Post(string address, HttpContent content, IHtmlDocument? page)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, address) { Content = content };
            if (page != null) request.Headers.Add("RequestVerificationToken", page.QuerySelector<IHtmlInputElement>("[name=__RequestVerificationToken]")!.Value);
            return await client.SendAsync(request);
        }
    }
}
