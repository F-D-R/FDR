using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AwesomeAssertions;
using FDR.Tools.Library;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FDR.Web.Test
{
    // The list of pictures, so far only its info icon: what the program answers to the page's script about a picture. How the script
    // shows it, with the mouse, a click or a tap, needs a browser. How the values are written is the library's own test.
    [Platform("Win")]
    public class PicturesPageTest : WebTestBase
    {
        private const string Address = "/Library/Pictures";
        private const string Lens = "RF100-500mm F4.5-7.1 L IS USM";

        // With the characters an address needs in another form
        private const string SpecialName = "Tó & hegy #1+2%";

        private int libraryCount;
        private string LibraryPath => Path.Combine(tempFolderPath, $"library{libraryCount}.db");

        // A file of its own for each test, as the web keeps what it read from one
        [SetUp]
        public void MakeALibrary()
        {
            libraryCount++;
            ChangeTheConfigurationsFile(configurations => configurations["LibraryDatabaseFile"] = LibraryPath);
            ConfigServiceOfTheWeb.LibraryPath.Should().Be(LibraryPath);
            using var database = LibraryDatabase.Open(LibraryPath);
            database.InTransaction(() =>
            {
                var root = database.AddRoot("<library>/Photos");
                void Add(string name, PhotoInfo info)
                {
                    database.Save(new LibraryPicture(name) { Info = info });
                    database.Save(new LibraryFile() { PictureID = name, RootID = root.ID, Folder = "2024", Name = $"{name}.jpg", Size = 1000 });
                }
                Add("240517_001", new PhotoInfo() { Captured = new DateTime(2024, 5, 17, 10, 11, 12), Lens = Lens, FocalLength = 500 });
                Add("240517_002", new PhotoInfo());
                Add(SpecialName, new PhotoInfo() { Iso = 400 });
            });
        }

        private static string ScriptOf(IHtmlDocument page) => page.QuerySelectorAll("script").Select(script => script.TextContent).Single(text => text.Contains("attributesAddress"));

        // What the program wrote into the script, by the name there
        private static JToken InScript(IHtmlDocument page, string name) => JToken.Parse(Regex.Match(ScriptOf(page), $@"\bconst {name} = (.*);\r?$", RegexOptions.Multiline).Groups[1].Value);

        // As the page's script asks for it
        private Task<HttpResponseMessage> Ask(IHtmlDocument page, string name) => client.GetAsync($"{(string)InScript(page, "attributesAddress")!}&name={Uri.EscapeDataString(name)}");

        private static async Task<string> JsonOf(HttpResponseMessage response)
        {
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            return JToken.Parse(await response.Content.ReadAsStringAsync()).ToString(Formatting.None);
        }

        [TestCase("240517_001", """[{"name":"Shooting time","text":"2024-05-17 10:11:12"},{"name":"Lens","text":"RF100-500mm F4.5-7.1 L IS USM"},{"name":"Focal length","text":"500 mm"}]""")]
        [TestCase("240517_002", "[]")]
        [TestCase(SpecialName, """[{"name":"ISO","text":"400"}]""")]
        public async Task TheInfoIconGetsWhatTheCameraRecorded(string name, string expected)
        {
            var page = await OpenPage($"{Address}?All=true");
            InScript(page, "pictures").Select(picture => (string?)picture["baseName"]).Should().Contain(name);

            using var response = await Ask(page, name);

            (await JsonOf(response)).Should().Be(expected);
        }

        // With the data of thousands of pictures the page would be much larger
        [Test]
        public async Task TheListHasTheInfoIconButNotItsData()
        {
            var page = await OpenPage($"{Address}?All=true");

            var icons = page.QuerySelectorAll<IHtmlTemplateElement>("template").SelectMany(template => template.Content.QuerySelectorAll(".picture-info")).ToList();
            icons.Should().ContainSingle();
            icons[0].GetAttribute("type").Should().Be("button");
            icons[0].GetAttribute("aria-label").Should().Be("What the camera recorded");
            InScript(page, "pictures").Should().HaveCount(3);
            page.Source.Text.Should().NotContain(Lens);
        }

        [TestCase("&name=240517_999")]
        [TestCase("&name=")]
        [TestCase("")]
        public async Task APictureThatIsntInTheLibraryIsNotFound(string name)
        {
            using var response = await client.GetAsync($"{Address}?handler=Attributes{name}");

            response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        [Test]
        public async Task WithoutALibraryThePictureIsNotFound()
        {
            File.Delete(LibraryPath);

            using var response = await client.GetAsync($"{Address}?handler=Attributes&name=240517_001");

            response.StatusCode.Should().Be(HttpStatusCode.NotFound);
            File.Exists(LibraryPath).Should().BeFalse();
        }

        // The script only tells that it can't be read now, as the page itself tells why when it's loaded again
        [Test]
        public async Task ADamagedLibraryIsAnErrorWithoutDetails()
        {
            File.WriteAllText(LibraryPath, new string('x', 5000));

            await ShouldOnlyFail();
        }

        [Test]
        public async Task AnErrorInTheSettingsIsAnErrorWithoutDetails()
        {
            ChangeTheConfigurationsFile(configurations => configurations["LibraryDatabaseFile"] = "library.db");

            await ShouldOnlyFail();
        }

        private async Task ShouldOnlyFail()
        {
            using var response = await client.GetAsync($"{Address}?handler=Attributes&name=240517_001");

            response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
            (await response.Content.ReadAsStringAsync()).Should().BeEmpty();
        }
    }
}
