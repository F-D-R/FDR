using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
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
    // The page of one picture with all its files: what the program shows and gives the page's script, and that what the page sends from
    // it is saved or removed. What the script does, e.g. typing, undoing and opening the camera data, needs a browser.
    public class PicturePageTest : LibraryPageTestBase
    {
        private const string Name = "240517_001";
        private const string NothingKnown = "240517_002";
        private const string OnlySizeKnown = "240517_003";

        // With the characters an address needs in another form
        private const string SpecialName = "Tó & hegy #1+2%";

        private static readonly DateTime Modified = new(2024, 5, 18, 20, 30, 0, DateTimeKind.Utc);

        [SetUp]
        public void FillTheLibrary() => ChangeTheLibrary(database =>
        {
            var root = database.AddRoot("<library>/Photos");
            LibraryFile Add(string picture, string folder, string name, Action<LibraryFile>? change = null)
            {
                var file = new LibraryFile() { PictureID = picture, RootID = root.ID, Folder = folder, Name = name };
                change?.Invoke(file);
                database.Save(file);
                return file;
            }
            void AddPicture(string name, PhotoInfo info) => database.Save(new LibraryPicture(name) { Info = info });

            database.Save([new("en", "English"), new("hu", "magyar")]);
            AddPicture(Name, new PhotoInfo()
            {
                Captured = new DateTime(2024, 5, 17, 10, 11, 12).AddMilliseconds(340), TimeZone = "+02:00", Camera = "Canon EOS R5", Lens = "RF100-500mm", FocalLength = 500, Aperture = 7.1, ShutterSpeed = 1 / 2000.0, Iso = 12800,
                FocusDistance = 12.34, Latitude = 47.5, Longitude = 19.05, Altitude = 120, Width = 8192, Height = 5464
            });
            Add(Name, "2024/RAW", $"{Name}.CR3", file => (file.Size, file.Width, file.Height, file.Modified) = (45 * 1024 * 1024, 8192, 5464, Modified));
            var jpg = Add(Name, "2024", $"{Name}.jpg", file => file.Size = 2 * 1024 * 1024);
            Add(Name, "2024/Copy", $"{Name}.jpg", file => file.MissingSince = new DateTime(2024, 6, 1, 12, 0, 0));
            database.SaveText(Name, "title_en", "Heron");
            database.SaveText(Name, "keywords_hu", "madár, tó");
            database.SaveText(jpg.ID, "title_en", "Grey \"heron\" <1>");

            AddPicture(NothingKnown, new PhotoInfo());
            Add(NothingKnown, "2024", $"{NothingKnown}.jpg");
            AddPicture(OnlySizeKnown, new PhotoInfo() { Width = 600, Height = 400 });
            Add(OnlySizeKnown, "2024", $"{OnlySizeKnown}.jpg");
            AddPicture(SpecialName, new PhotoInfo() { Iso = 400 });
            Add(SpecialName, "2024", $"{SpecialName}.jpg");
        });

        private Task<IHtmlDocument> Open(string name) => OpenPage($"/Library/Picture?name={Uri.EscapeDataString(name)}");

        private static string TextOf(IElement? element) => string.Join(" ", element!.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        // The picture's own row first, then its files'
        private static IHtmlCollection<IElement> RowsOf(IHtmlDocument page) => page.QuerySelectorAll("#Files .picture-row");

        [Test]
        public async Task TheNameIsInTheLineWithTheTimeUndoAndSave()
        {
            var page = await Open(Name);

            page.Title.Should().EndWith($" - {Name}");
            TextOf(page.QuerySelector("h1")).Should().Be("Picture");
            TextOf(page.QuerySelector(".pictures-bar strong")).Should().Be(Name);
            TextOf(page.QuerySelector(".pictures-bar .picture-time")).Should().Be("2024-05-17 10:11:12.34");
            page.QuerySelectorAll(".pictures-bar button").Select(button => button.Id).Should().Equal("UndoChange", "SaveChanges");
            page.QuerySelectorAll(".pictures-bar textarea, .pictures-bar .picture-names").Should().BeEmpty();
        }

        [TestCase(Name, 3, "3 files")]
        [TestCase(NothingKnown, 1, "1 file")]
        public async Task ThePicturesTextsAreAboveTheFilesEvenIfTheCameraDataIsOpen(string name, int files, string count)
        {
            var page = await Open(name);

            page.QuerySelectorAll("main .form-text.mb-3, main .pictures-bar, main .camera-data, main .picture-names, main .picture-row, main #FilesCount")
                .Select(part => part.Id is { Length: > 0 } id ? id : $"{part.ClassList[0]} {part.GetAttribute("data-n")}".Trim()).Should()
                .Equal(["form-text", "pictures-bar", "camera-data", "picture-names", "picture-row 0", "FilesCount", .. Enumerable.Range(1, files).Select(number => $"picture-row {number}")]);
            TextOf(page.QuerySelector("#FilesCount")).Should().Be(count);
            TextOf(RowsOf(page)[0].QuerySelector(".picture-about")).Should().Be("The picture Its texts are for all its files");
        }

        [TestCase(Name, "Canon EOS R5, RF100-500mm, 500 mm, f/7.1, 1/2000 s, ISO 12800",
            "Shooting time: 2024-05-17 10:11:12.34 +02:00|Picture size: 8192 × 5464 pixels|Camera: Canon EOS R5|Lens: RF100-500mm|Focal length: 500 mm|Focus distance: 12.34 m|Aperture: f/7.1|Shutter speed: 1/2000 s|ISO: 12800|GPS position: 47.5, 19.05|Altitude: 120 m")]
        [TestCase(SpecialName, "ISO 400", "ISO: 400")]
        [TestCase(OnlySizeKnown, "The camera's data isn't known.", "Picture size: 600 × 400 pixels")]
        public async Task TheCameraDataIsClosedWithTheSettingsInItsLine(string name, string line, string data)
        {
            var page = await Open(name);

            var button = page.QuerySelector(".camera-data button")!;
            TextOf(button.QuerySelector(".if-closed")).Should().Be(line);
            (button.GetAttribute("data-bs-toggle"), button.GetAttribute("data-bs-target"), button.GetAttribute("aria-expanded")).Should().Be(("collapse", "#CameraData", "false"));
            page.QuerySelector("#CameraData")!.ClassList.Should().Equal("collapse");
            string.Join('|', page.QuerySelectorAll("#CameraData dl > div").Select(one => $"{TextOf(one.QuerySelector("dt"))}: {TextOf(one.QuerySelector("dd"))}")).Should().Be(data);
        }

        [Test]
        public async Task WithoutAnyCameraDataThePageTellsIt()
        {
            var page = await Open(NothingKnown);

            TextOf(page.QuerySelector(".camera-data .if-closed")).Should().Be("The camera's data isn't known.");
            TextOf(page.QuerySelector("#CameraData")).Should().Be("Nothing was recorded, or it couldn't be read.");
            page.QuerySelectorAll(".picture-time").Should().BeEmpty();
        }

        // The best file first, and the missing one last, without its photo
        [Test]
        public async Task EachFileTellsWhatsKnownOfIt()
        {
            var page = await Open(Name);

            var abouts = RowsOf(page).Skip(1).Select(row => row.QuerySelector(".picture-about")!).ToList();
            abouts.Select(TextOf).Should().Equal(
                $"{Name}.CR3 2024/RAW 8192 × 5464 pixels, 45.0 MB Modify date: {Modified.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}",
                $"{Name}.jpg 2024 2.0 MB",
                $"{Name}.jpg Missing 2024/Copy Missing since 2024-06-01");
            var files = LibraryPictureFiles.Read(LibraryPath, Name)!.Files.Select(file => file.File).ToList();
            files[0].Version.Should().NotBeNullOrEmpty();
            abouts.Select(about => about.QuerySelector("a.small-photo")?.GetAttribute("href")).Should()
                .Equal($"/Library/Photo/{files[0].ID}/{Name}.CR3?version={files[0].Version}", $"/Library/Photo/{files[1].ID}/{Name}.jpg", null);
            abouts.Select(about => about.QuerySelector("a.small-photo img")?.GetAttribute("src")).Should()
                .Equal($"/Library/Photo/{files[0].ID}/{Name}.CR3?small=true&version={files[0].Version}", $"/Library/Photo/{files[1].ID}/{Name}.jpg?small=true", null);
            abouts.Select(about => about.QuerySelector(".remove-file") != null).Should().Equal(false, false, true);
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task ThereAreFieldsForEachLanguageInUse(bool hasTwo)
        {
            if (!hasTwo) ChangeTheLibrary(database => database.Save([new("en", "English"), new("hu", "magyar", true)]));

            var page = await Open(Name);

            page.QuerySelectorAll(".picture-names > div:not(.invisible)").Select(TextOf).Should().Equal("", "Title", "Description", "Location", "Keywords");
            page.QuerySelectorAll(".picture-names > .invisible").Should().HaveCount(hasTwo ? 1 : 0);
            page.QuerySelector(".pictures")!.ClassList.Contains("many-languages").Should().Be(hasTwo);
            string[] languages = hasTwo ? ["en", "hu"] : ["en"];
            RowsOf(page).Should().HaveCount(4).And.AllSatisfy(row => row.QuerySelectorAll("textarea").Select(area => area.GetAttribute("data-field")).Should()
                .Equal(languages.SelectMany(language => new[] { $"title_{language}", $"description_{language}", $"location_{language}", $"keywords_{language}" })));
            page.Body!.TextContent.Contains("Each language counts for itself.").Should().Be(hasTwo);
        }

        private static IEnumerable<string> TextsGivenTo(IHtmlDocument page) =>
            GivenToTheScript(page, "items").Select(item => $"{item["baseName"]} {item["name"]}: {string.Join("; ", ((JObject)item["texts"]!).Properties().Select(text => $"{text.Name}={text.Value}"))}");

        [Test]
        public async Task TheScriptGetsThePicturesTextsAndTheFilesOwnOnes()
        {
            var page = await Open(Name);

            TextsGivenTo(page).Should().Equal($"{Name} : title_en=Heron; keywords_hu=madár, tó", $"{Name} {Name}.CR3: ", $"{Name} {Name}.jpg: title_en=Grey \"heron\" <1>", $"{Name} {Name}.jpg: ");
            GivenToTheScript(page, "items").Select(item => (long?)item["fileID"]).Should().Equal([null, .. LibraryPictureFiles.Read(LibraryPath, Name)!.Files.Select(file => (long?)file.File.ID)]);

            // The large view has no photo of the missing file, and the picture's is its best file's
            var photos = RowsOf(page).Skip(1).Select(row => row.QuerySelector("a.small-photo")?.GetAttribute("href")).ToList();
            GivenToTheScript(page, "items").Select(item => (string?)item["photo"]).Should().Equal([photos[0], .. photos]);
        }

        [Test]
        public async Task TheTextsSentFromThePageAreThereWhenItsOpenedAgain()
        {
            var page = await Open(Name);
            var items = GivenToTheScript(page, "items");
            static JObject ChangeOf(JToken item, string field, string? before, string after) => new() { ["baseName"] = item["baseName"], ["fileID"] = item["fileID"], ["field"] = field, ["before"] = before, ["after"] = after };
            var texts = new JArray(ChangeOf(items[0]!, "title_en", "Heron", "Egret"), ChangeOf(items[1]!, "title_hu", null, "Kócsag"));

            using var response = await Post("/Library/Pictures?handler=Save", new StringContent(new JObject { ["texts"] = texts }.ToString(), Encoding.UTF8, "application/json"), page);

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            JObject.Parse(await response.Content.ReadAsStringAsync()).ToString(Formatting.None).Should().Be("""{"conflicts":[]}""");
            TextsGivenTo(await Open(Name)).Take(2).Should().Equal($"{Name} : title_en=Egret; keywords_hu=madár, tó", $"{Name} {Name}.CR3: title_hu=Kócsag");
        }

        [Test]
        public async Task TheMissingFileIsGoneAfterItsRemoval()
        {
            var page = await Open(Name);
            var missing = (string)GivenToTheScript(page, "items")[3]!["fileID"]!;

            using var response = await Post("/Library/Problems?handler=RemoveFile", new FormUrlEncodedContent(new Dictionary<string, string>() { ["file"] = missing }), page);

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            JObject.Parse(await response.Content.ReadAsStringAsync()).ToString(Formatting.None).Should().Be("""{"question":null}""");
            page = await Open(Name);
            TextOf(page.QuerySelector("#FilesCount")).Should().Be("2 files");
            page.QuerySelectorAll(".remove-file").Should().BeEmpty();
        }

        [TestCase("", "No picture is chosen.")]
        [TestCase("?name=", "No picture is chosen.")]
        [TestCase("?name=240517_999", "The library has no picture with the name 240517_999.")]
        public async Task WithoutAPictureThePageTellsWhereToChooseOne(string query, string message)
        {
            ShouldOnlyTell(await OpenPage($"/Library/Picture{query}"), $"{message} Choose one on the page Pictures.", "/Library/Pictures");
        }

        [Test]
        public async Task WithoutALibraryThereIsNoPicture()
        {
            DeleteTheLibrary();

            ShouldOnlyTell(await Open(Name), $"The library has no picture with the name {Name}. Choose one on the page Pictures.", "/Library/Pictures");
            System.IO.File.Exists(LibraryPath).Should().BeFalse();
        }

        [Test]
        public async Task ADamagedLibraryIsTold()
        {
            DamageTheLibrary();

            ShouldOnlyTell(await Open(Name), $"The library can't be shown: {DamagedMessage}", null);
        }

        private static void ShouldOnlyTell(IHtmlDocument page, string message, string? link)
        {
            TextOf(page.QuerySelector("h1")).Should().Be("Picture");
            var text = page.QuerySelectorAll("main p").Should().ContainSingle().Subject;
            TextOf(text).Should().Be(message);
            text.QuerySelector("a")?.GetAttribute("href").Should().Be(link);
            page.QuerySelectorAll("main button, main textarea").Should().BeEmpty();
            page.QuerySelectorAll("script").Where(script => script.TextContent.Contains("MakeTextsEditable")).Should().BeEmpty();
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task WhileTheLibraryIsUpdatedThePageTellsItAndNothingCanBeRemoved(bool isUpdated)
        {
            using var update = isUpdated ? LibraryLock.Take(LibraryPath, "") : null;

            var page = await Open(Name);

            page.QuerySelectorAll("main p").Select(TextOf).Contains("The library is being updated, so nothing can be saved here until that's done.").Should().Be(isUpdated);
            page.QuerySelector(".remove-file")!.HasAttribute("disabled").Should().Be(isUpdated);
        }
    }
}
