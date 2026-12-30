using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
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
    // The page with the list of keywords: what the program gives its script, and what it answers to the script's Save, Import and
    // Export. What the script does with it, e.g. moving, closing and undoing, needs a browser. How the library checks and stores the
    // list, and how a workbook is read, are the library's own tests.
    [Platform("Win")]
    public class KeywordsPageTest : WebTestBase
    {
        private const string Address = "/Library/Keywords";
        private const string BeingUpdatedNote = "The library is being updated, so nothing can be saved here until that's done.";
        private const string Reload = "The library was changed since this page was opened. Reload the page.";

        private static readonly LibraryLanguage English = new("en", "English"), Hungarian = new("hu", "magyar"), German = new("de", "Deutsch");

        private int libraryCount;
        private string LibraryPath => Path.Combine(tempFolderPath, $"library{libraryCount}.db");

        // English and Hungarian are in use, and German was deleted, with a keyword that's still there. A file of its own for each test,
        // as Windows can refuse its lock file for a while after the lock before.
        [SetUp]
        public void MakeALibrary()
        {
            libraryCount++;
            ChangeTheConfigurationsFile(configurations => configurations["LibraryDatabaseFile"] = LibraryPath);
            ConfigServiceOfTheWeb.LibraryPath.Should().Be(LibraryPath);
            using (var database = LibraryDatabase.Open(LibraryPath)) database.InTransaction(() => database.Save([English, Hungarian, German with { IsDeleted = true }]));
            Write(LineOf("A", null, "Animal", ("en", "animal"), ("hu", "állat"), ("de", "Tier")), LineOf("AB", 1, "Bird", ("en", "bird")), LineOf("AM", 2, "Mammal"), LineOf("P", null, "Plant", ("en", "plant")));
        }

        // The whole list, not by the page
        private void Write(params KeywordLine[] lines)
        {
            using var database = LibraryDatabase.Open(LibraryPath);
            database.InTransaction(() => database.SaveKeywords(lines));
        }

        private static KeywordLine LineOf(string code, int? position, string text, params (string Language, string Keyword)[] keywords) => new(code, position, text, keywords.ToDictionary(keyword => keyword.Language, keyword => keyword.Keyword));

        private void DeleteTheLibrary() => File.Delete(LibraryPath);

        private void DamageTheLibrary() => File.WriteAllText(LibraryPath, new string('x', 5000));

        private string DamagedMessage => $"The library {LibraryPath} is damaged. The web's Library page shows what you can do.";

        // As they're in the library now: "AB|1|Bird|en=bird"
        private string[] SavedLines => LibraryKeywords.Read(LibraryPath)!.Lines
            .Select(line => string.Join('|', line.Keywords.Select(keyword => $"{keyword.Key}={keyword.Value}").Prepend(line.ListText).Prepend($"{line.Position}").Prepend(line.Code))).ToArray();

        private static readonly string[] LinesAtFirst = ["A||Animal|en=animal|hu=állat|de=Tier", "AB|1|Bird|en=bird", "AM|2|Mammal", "P||Plant|en=plant"];

        private static string ScriptOf(IHtmlDocument page) => page.QuerySelectorAll("script").Select(script => script.TextContent).Single(text => text.Contains("LineTemplate"));

        // What the program wrote into the script, by the name there; the lines come after an empty list of the same name
        private static JToken InScript(IHtmlDocument page, string name) => JToken.Parse(Regex.Matches(ScriptOf(page), $@"\b{name} = ([\[{{].*);\r?$", RegexOptions.Multiline).Last().Groups[1].Value);

        private static JArray LoadedLinesOf(IHtmlDocument page) => (JArray)InScript(page, "loaded");

        // As the page's script sends it, with the page's security code
        private async Task<HttpResponseMessage> Post(string handler, HttpContent content, IHtmlDocument? page)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{Address}?handler={handler}") { Content = content };
            if (page != null) request.Headers.Add("RequestVerificationToken", page.QuerySelector<IHtmlInputElement>("[name=__RequestVerificationToken]")!.Value);
            return await client.SendAsync(request);
        }

        private async Task<JObject> AnswerTo(string handler, HttpContent content, IHtmlDocument page)
        {
            using var response = await Post(handler, content, page);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            return JObject.Parse(await response.Content.ReadAsStringAsync());
        }

        private static StringContent JsonOf(JToken? json) => new(json?.ToString() ?? "", Encoding.UTF8, "application/json");

        private Task<JObject> Save(IHtmlDocument page, JToken loaded, JToken lines) => AnswerTo("Save", JsonOf(new JObject { ["loaded"] = loaded, ["lines"] = lines }), page);

        private async Task<JObject> Import(IHtmlDocument page, byte[] file)
        {
            using var form = new MultipartFormDataContent { { new ByteArrayContent(file), "file", "list.xlsx" } };
            return await AnswerTo("Import", form, page);
        }

        private static JObject NewLine(string code, string text) => new() { ["code"] = code, ["position"] = null, ["listText"] = text, ["keywords"] = new JObject() };

        // Not BeEquivalentTo, which doesn't look at the texts in it
        private static void ShouldBe(JToken json, string expected) => JToken.DeepEquals(json, JToken.Parse(expected)).Should().BeTrue($"it's {json}");

        private static void ShouldOnlyTell(JObject answer, string error)
        {
            answer.Properties().Select(property => property.Name).Should().Equal("error");
            ((string?)answer["error"]).Should().Be(error);
        }

        [Test]
        public async Task ThereIsAFieldForEachLanguageInUse()
        {
            var page = await OpenPage(Address);

            page.QuerySelectorAll(".keyword-names > div").Select(name => name.TextContent).Should().Equal("Code", "Order", "Text in the list", "Keyword (English)", "Keyword (Hungarian)");
            var fields = page.QuerySelector<IHtmlTemplateElement>("#LineTemplate")!.Content.QuerySelectorAll("[data-field]");
            fields.Select(field => field.GetAttribute("data-field")).Should().Equal("code", "position", "text", "en", "hu");
            fields.Select(field => field.GetAttribute("lang")).Should().Equal(null, null, null, "en", "hu");
            fields.Select(field => field.GetAttribute("placeholder")).Should().Equal(page.QuerySelectorAll(".keyword-names > div").Select(name => name.TextContent));
            page.QuerySelector("style")!.TextContent.Should().Contain("repeat(3, minmax(0, 1fr))");
            page.QuerySelectorAll("main p").Select(text => text.TextContent).Should().NotContain(BeingUpdatedNote);
        }

        [Test]
        public async Task TheScriptGetsTheLanguagesInUse()
        {
            var page = await OpenPage(Address);

            ShouldBe(InScript(page, "languages"), """["en", "hu"]""");
            ShouldBe(InScript(page, "languageNames"), """{ "en": "English", "hu": "Hungarian" }""");
        }

        // Those of the deleted language too, so a save keeps them
        [Test]
        public async Task TheScriptGetsTheLinesInTheirOrder()
        {
            var page = await OpenPage(Address);

            ShouldBe(LoadedLinesOf(page), """
                [
                  { "code": "A", "position": null, "listText": "Animal", "keywords": { "en": "animal", "hu": "állat", "de": "Tier" } },
                  { "code": "AB", "position": 1, "listText": "Bird", "keywords": { "en": "bird" } },
                  { "code": "AM", "position": 2, "listText": "Mammal", "keywords": {} },
                  { "code": "P", "position": null, "listText": "Plant", "keywords": { "en": "plant" } }
                ]
                """);
        }

        [Test]
        public async Task ATextCantEndTheScript()
        {
            const string text = "</script><b id=\"Broken\">\\ 'ő' & \"ű\"";
            Write(LineOf("A", null, text, ("en", text)));

            var page = await OpenPage(Address);

            page.QuerySelector("#Broken").Should().BeNull();
            ((string)LoadedLinesOf(page).Single()["listText"]!).Should().Be(text);
            ((string)LoadedLinesOf(page).Single()["keywords"]!["en"]!).Should().Be(text);
        }

        [Test]
        public async Task ALibraryWithoutLinesHasThePageToo()
        {
            Write();

            var page = await OpenPage(Address);

            LoadedLinesOf(page).Should().BeEmpty();
            page.QuerySelector("#AddLine").Should().NotBeNull();
        }

        // A name changed in only one of them would show only in the browser
        [Test]
        public async Task ThePageAndItsScriptNameTheSameParts()
        {
            var page = await OpenPage(Address);
            var script = ScriptOf(page);

            var named = Regex.Matches(script, @"(?:getElementById|showChoice)\('(\w+)'").Select(match => match.Groups[1].Value).Distinct().ToList();
            named.Should().Contain(["LineTemplate", "CloseAll", "OverwriteLines"]);
            named.Where(id => page.GetElementById(id) == null).Should().BeEmpty();
            page.QuerySelectorAll("main button[id]").Select(button => button.Id).Except(named).Should().BeEmpty("a button that the script doesn't know does nothing");

            var line = page.QuerySelector<IHtmlTemplateElement>("#LineTemplate")!.Content;
            foreach (var button in new[] { "keyword-toggle", "keyword-add" })
            {
                line.QuerySelectorAll($"button.{button}").Should().ContainSingle();
                script.Contains($"button.matches('.{button}')").Should().BeTrue($"the script should know {button}");
            }
            // The script takes any other button for it
            line.QuerySelectorAll("button:not(.keyword-toggle, .keyword-add)").Should().ContainSingle().Which.GetAttribute("title").Should().Be("Delete");
            // Where the script writes what's wrong with the field
            line.QuerySelectorAll("[data-field]").Select(field => field.NextElementSibling?.ClassName).Should().AllBe("small text-danger");
        }

        [Test]
        public async Task WithoutALibraryThePageTellsWhereToAddPhotos()
        {
            DeleteTheLibrary();

            var page = await OpenPage(Address);

            var text = page.QuerySelectorAll("main p").Single();
            text.TextContent.Should().Be("The library has no photos yet. Add a folder with photos on the page Library.");
            text.QuerySelector("a")!.GetAttribute("href").Should().Be("/Library");
            ShouldHaveNoList(page);
            File.Exists(LibraryPath).Should().BeFalse();
        }

        [Test]
        public async Task ADamagedLibraryIsTold()
        {
            DamageTheLibrary();

            var page = await OpenPage(Address);

            page.QuerySelectorAll("main p").Single().TextContent.Should().Be($"The library can't be shown: {DamagedMessage}");
            ShouldHaveNoList(page);
        }

        [Test]
        public async Task AnErrorInTheSettingsIsTold()
        {
            ChangeTheConfigurationsFile(configurations => configurations["LibraryDatabaseFile"] = "library.db");

            var page = await OpenPage(Address);

            page.QuerySelectorAll("main p").Single().TextContent.Should().StartWith($"The library can't be shown: The configurations file {ConfigurationsFilePath} has an error in LibraryDatabaseFile: ");
            ShouldHaveNoList(page);
        }

        private static void ShouldHaveNoList(IHtmlDocument page)
        {
            page.QuerySelectorAll("main button, main template").Should().BeEmpty();
            page.QuerySelectorAll("script").Where(script => script.TextContent.Contains("LineTemplate")).Should().BeEmpty();
        }

        [Test]
        public async Task WhileTheLibraryIsUpdatedThePageTellsItAndNothingIsSaved()
        {
            using var update = LibraryLock.Take(LibraryPath, "");

            var page = await OpenPage(Address);

            page.QuerySelectorAll("main p").Select(text => text.TextContent).Should().Contain(BeingUpdatedNote);
            LoadedLinesOf(page).Should().HaveCount(4);
            ShouldOnlyTell(await Save(page, LoadedLinesOf(page), new JArray(NewLine("X", "New"))), "The library is being updated. Try it again when that's done.");
            SavedLines.Should().Equal(LinesAtFirst);
        }

        // The answer is what the script compares the next changes with, and what it sends as the loaded lines then
        [Test]
        public async Task ASaveAnswersWithTheLinesAsTheyAreNow()
        {
            var page = await OpenPage(Address);
            var lines = LoadedLinesOf(page);
            lines[3]["position"] = 1;
            lines[1]["keywords"]!["hu"] = " madár ";
            lines.Add(NewLine("ac", "Cat"));

            var answer = await Save(page, LoadedLinesOf(page), lines);

            SavedLines.Should().Equal("P|1|Plant|en=plant", "A||Animal|en=animal|hu=állat|de=Tier", "AB|1|Bird|en=bird|hu=madár", "AM|2|Mammal", "AC||Cat");
            ShouldBe(answer, """
                {
                  "lines": [
                    { "code": "P", "position": 1, "listText": "Plant", "keywords": { "en": "plant" } },
                    { "code": "A", "position": null, "listText": "Animal", "keywords": { "en": "animal", "hu": "állat", "de": "Tier" } },
                    { "code": "AB", "position": 1, "listText": "Bird", "keywords": { "en": "bird", "hu": "madár" } },
                    { "code": "AM", "position": 2, "listText": "Mammal", "keywords": {} },
                    { "code": "AC", "position": null, "listText": "Cat", "keywords": {} }
                  ]
                }
                """);
        }

        [Test]
        public async Task AllTheLinesCanBeDeleted()
        {
            var page = await OpenPage(Address);

            var answer = await Save(page, LoadedLinesOf(page), new JArray());

            ShouldBe(answer, """{ "lines": [] }""");
            SavedLines.Should().BeEmpty();
        }

        // The page checks it already, except in another program's request or an old page
        [Test]
        public async Task ASaveWithAMistakeTellsItAndSavesNothing()
        {
            var page = await OpenPage(Address);
            var lines = LoadedLinesOf(page);
            lines[0]["listText"] = "Beast";
            lines.Add(NewLine("AB", "Bear"));

            ShouldOnlyTell(await Save(page, LoadedLinesOf(page), lines), "The code AB is there twice.");

            SavedLines.Should().Equal(LinesAtFirst);
        }

        [Test]
        public async Task AChangeMadeElsewhereIsntOverwritten()
        {
            var page = await OpenPage(Address);
            Write([.. LibraryKeywords.Read(LibraryPath)!.Lines, LineOf("X", null, "Another's")]);

            ShouldOnlyTell(await Save(page, LoadedLinesOf(page), new JArray(NewLine("Y", "Mine"))), Reload);

            SavedLines.Should().Equal([.. LinesAtFirst, "X||Another's"]);
        }

        [Test]
        public async Task ASaveIntoALibraryThatIsGoneOrDamagedTellsIt()
        {
            var page = await OpenPage(Address);
            DeleteTheLibrary();
            ShouldOnlyTell(await Save(page, LoadedLinesOf(page), new JArray()), Reload);
            File.Exists(LibraryPath).Should().BeFalse();

            DamageTheLibrary();
            ShouldOnlyTell(await Save(page, LoadedLinesOf(page), new JArray()), DamagedMessage);
        }

        [TestCase("")]
        [TestCase("null")]
        [TestCase("no JSON")]
        [TestCase("""{ "lines": [] }""")]
        [TestCase("""{ "loaded": LOADED }""")]
        [TestCase("""{ "loaded": LOADED, "lines": [ { "code": "A", "position": "first", "listText": "Animal", "keywords": {} } ] }""")]
        public async Task ASaveThatCantBeReadSavesNothing(string sent)
        {
            var page = await OpenPage(Address);
            using var content = new StringContent(sent.Replace("LOADED", LoadedLinesOf(page).ToString()), Encoding.UTF8, "application/json");

            ShouldOnlyTell(await AnswerTo("Save", content, page), "The page's changes couldn't be read.");

            SavedLines.Should().Equal(LinesAtFirst);
        }

        // Another website's page could send it otherwise
        [TestCase("Save")]
        [TestCase("Import")]
        public async Task WithoutThePagesSecurityCodeNothingIsDone(string handler)
        {
            var loaded = LoadedLinesOf(await OpenPage(Address));
            using var response = await Post(handler, JsonOf(new JObject { ["loaded"] = loaded, ["lines"] = new JArray() }), null);

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            SavedLines.Should().Equal(LinesAtFirst);
        }

        [Test]
        public async Task TheExportIsTheListAsAWorkbook()
        {
            using var response = await client.GetAsync($"{Address}?handler=Export");

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            response.Content.Headers.ContentType!.MediaType.Should().Be("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
            response.Content.Headers.ContentDisposition!.DispositionType.Should().Be("attachment");
            response.Content.Headers.ContentDisposition.FileName.Should().Be("keywords.xlsx");
            var keywords = LibraryKeywords.Read(LibraryPath)!;
            (await response.Content.ReadAsByteArrayAsync()).Should().Equal(KeywordsWorkbook.ContentOf(keywords));
        }

        // The page tells why there's nothing to export
        [TestCase(false)]
        [TestCase(true)]
        public async Task WithoutAListTheExportGoesToThePage(bool isDamaged)
        {
            if (isDamaged) DamageTheLibrary(); else DeleteTheLibrary();

            using var response = await client.GetAsync($"{Address}?handler=Export");

            response.StatusCode.Should().Be(HttpStatusCode.Redirect);
            response.Headers.Location!.OriginalString.Should().Be(Address);
        }

        // The page adds them to its own lines, and only its Save writes them
        [Test]
        public async Task AnImportAnswersWithTheFilesLinesAndSavesNothing()
        {
            var file = KeywordsWorkbook.ContentOf(new LibraryKeywords([German, Hungarian], [LineOf("b", 3, "Building", ("hu", "épület"), ("de", "Gebäude")), LineOf("BC", null, "Church")]));

            var answer = await Import(await OpenPage(Address), file);

            ShouldBe(answer, """
                {
                  "rows": [
                    { "code": "b", "position": "3", "listText": "Building", "keywords": { "hu": "épület" } },
                    { "code": "BC", "position": "", "listText": "Church", "keywords": { "hu": "" } }
                  ],
                  "leftOut": [ "Keyword (German)" ]
                }
                """);
            SavedLines.Should().Equal(LinesAtFirst);
        }

        // An uploaded file is another sort of stream than the library's tests read, and it answers a very short one differently
        [TestCase("")]
        [TestCase("Code;Order")]
        [TestCase("Code;Order;Text in the list\nA;1;Animal\n")]
        public async Task AFileThatIsntAWorkbookIsTold(string content)
        {
            ShouldOnlyTell(await Import(await OpenPage(Address), Encoding.UTF8.GetBytes(content)), "It isn't an Excel workbook (.xlsx), or it has a password.");
        }

        [Test]
        public async Task AFileThatCantBeImportedIsTold()
        {
            var page = await OpenPage(Address);
            var file = KeywordsWorkbook.ContentOf(LibraryKeywords.Read(LibraryPath)!);

            using (var empty = new MultipartFormDataContent { { new StringContent("list.xlsx"), "name" } }) ShouldOnlyTell(await AnswerTo("Import", empty, page), "It couldn't be read.");
            DeleteTheLibrary();
            ShouldOnlyTell(await Import(page, file), "The library has no photos yet.");
            DamageTheLibrary();
            ShouldOnlyTell(await Import(page, file), DamagedMessage);
        }
    }
}
