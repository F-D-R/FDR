using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AwesomeAssertions;
using FDR.Tools.Library;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FDR.Web.Test
{
    // The Measure tab: Measure's settings as RateSettingFields lists them, and Save of what was changed on it, which the page's script
    // sends with the tab's other changes, each with its value as the page loaded it
    public partial class SettingsPageTest
    {
        private const string MeasureTab = "?tab=measure";

        private const string Likeness = "Poses.LikenessPercent";
        private const string FrameShift = "Poses.FrameShiftPercent";
        private const string TrashBelow = "SharpnessLimits.Eye.TrashBelow";

        private static IElement RateFieldOf(IDocument page, string setting) => page.QuerySelectorAll($"[data-rate-setting='{setting}']").Single();

        // As the page's script sends it: the text, and the value as the page loaded it
        private static object RateChangeOf(IDocument page, string setting, string value) => new { Setting = setting, Value = value, LoadedValue = RateFieldOf(page, setting).GetAttribute("data-loaded") };

        // As the user sees it: a box ticked or not, a dropdown's choice, a field's text
        private static string ShownValueOf(IElement field) => field switch
        {
            IHtmlInputElement { Type: "checkbox" } box => box.IsChecked ? "true" : "false",
            IHtmlSelectElement select => select.Options.Single(option => option.IsSelected).Value,
            IHtmlInputElement input => input.Value,
            _ => throw new ArgumentException($"{field.Id} isn't a field.", nameof(field))
        };

        private RateSettings RateSettingsInTheFile => AppConfig.Parse(File.ReadAllText(ConfigurationsFilePath), ConfigurationsFilePath, "The configurations file has an error").RateSettings;

        private void ChangeTheRateSettings(Action<JObject> change) => ChangeTheConfigurationsFile(configurations => change((JObject)configurations["RateSettings"]!));

        [Test]
        public async Task TheMeasureTabShowsMeasuresSettingsInItsTwoParts()
        {
            var page = await OpenPage(Address + MeasureTab);

            var tab = page.GetElementById("measure")!;
            tab.QuerySelectorAll("h5:not(.modal-title)").Select(heading => heading.TextContent.Trim()).Should().Equal("Judging the photos", "Outputs");
            tab.QuerySelectorAll("h6").Select(heading => heading.TextContent.Trim()).Should().Equal("Sharpness limits", "Same pose", "Movement sequences");
            tab.QuerySelectorAll("[data-rate-setting]").Select(field => field.GetAttribute("data-rate-setting")).Should().BeEquivalentTo(RateSettingFields.All.Select(field => field.Setting));
        }

        // Each with its name, and its unit in brackets, beside it; its help with its default in its tooltip; the file's value, an
        // empty limit empty
        [Test]
        public async Task EachRateSettingShowsItsNameItsHelpAndItsValue()
        {
            ChangeTheRateSettings(settings =>
            {
                settings["Poses"] = new JObject { ["LikenessPercent"] = 80 };
                settings["SharpnessLimits"] = new JObject { ["Eye"] = new JObject { ["TrashBelow"] = null } };
                settings["ExcelList"] = new JObject { ["Write"] = true, ["Name"] = "list.xlsx" };
            });
            var inTheFile = RateSettingsInTheFile;

            var page = await OpenPage(Address + MeasureTab);

            foreach (var field in RateSettingFields.All)
            {
                var element = RateFieldOf(page, field.Setting);
                page.QuerySelector($"label[for='{element.Id}']")!.TextContent.Trim().Should().StartWith(field.Label, field.Setting);
                element.GetAttribute("data-bs-title").Should().Be(field.Help, field.Setting);
                element.GetAttribute("data-loaded").Should().Be(field.TextIn(inTheFile), field.Setting);
                ShownValueOf(element).Should().Be(field.TextIn(inTheFile), field.Setting);
            }
            RateFieldOf(page, "Poses.FrameShiftPercent").GetAttribute("value").Should().Be("10");
            page.QuerySelector($"label[for='{RateFieldOf(page, FrameShift).Id}']")!.TextContent.Trim().Should().Be("Max frame shift [%]");
            ((IHtmlInputElement)RateFieldOf(page, Likeness)).Value.Should().Be("80");
            ((IHtmlInputElement)RateFieldOf(page, TrashBelow)).Value.Should().BeEmpty();
            ((IHtmlInputElement)RateFieldOf(page, "ExcelList.Name")).Value.Should().Be("list.xlsx");
            ((IHtmlInputElement)RateFieldOf(page, "ExcelList.Write")).IsChecked.Should().BeTrue();
            RateFieldOf(page, "FastStoneMarks.Files").QuerySelectorAll("option").Select(option => option.TextContent).Should().Equal("The JPGs", "The RAWs", "The JPGs and the RAWs");
        }

        // The AI model's settings, an output's on/off, and FastStone's database folder, are each computer's own
        [Test]
        public async Task ThisComputersOwnSettingsAreMarkedSo()
        {
            var page = await OpenPage(Address + MeasureTab);

            var marked = page.GetElementById("measure")!.QuerySelectorAll("small[data-bs-title]").Select(note => (Text: note.TextContent.Trim(), Help: note.GetAttribute("data-bs-title"))).ToList();
            marked.Should().Equal(RateSettingFields.All.Where(field => field.ThisComputersOwnHelp != null)
                .Select(field => (field.Setting.EndsWith(".Use", StringComparison.Ordinal) || field.Setting.EndsWith(".Write", StringComparison.Ordinal) ? "– on/off: this computer only" : "– this computer only", field.ThisComputersOwnHelp)));
            marked.Select(note => note.Text).Should().Equal("– on/off: this computer only", "– this computer only", "– this computer only", "– on/off: this computer only", "– on/off: this computer only", "– on/off: this computer only", "– this computer only");
        }

        // The page's script shows and hides them as the box is ticked
        [Test]
        public async Task AnOutputsSettingsAreHiddenWhileItsOff()
        {
            ChangeTheRateSettings(settings => settings["ExcelList"] = new JObject { ["Write"] = true });

            var page = await OpenPage(Address + MeasureTab);

            page.QuerySelectorAll(".rate-output").Select(output => (((IHtmlInputElement)output.QuerySelector(".rate-switch input")!).IsChecked, output.QuerySelector(".rate-options")!.ClassList.Contains("d-none")))
                .Should().Equal((true, false), (false, true), (false, true));
        }

        [Test]
        public async Task SaveWritesARateSettingChanged()
        {
            var before = TheConfigurationsFile;
            var page = await OpenPage(Address + MeasureTab);
            var changes = new PageChanges();
            changes.RateSettings.Add(RateChangeOf(page, Likeness, "80"));

            var after = await Save(page, changes);

            MessagesOf(after).Should().Equal(Saved);
            before["RateSettings"]!["Poses"] = new JObject { ["LikenessPercent"] = 80 };
            JToken.DeepEquals(TheConfigurationsFile, before).Should().BeTrue(TheConfigurationsFile.ToString());
            RateFieldOf(after, Likeness).GetAttribute("data-loaded").Should().Be("80");
        }

        // Null in the file, which for a limit is never
        [Test]
        public async Task AnEmptiedRateSettingIsWrittenAsNull()
        {
            ChangeTheRateSettings(settings => settings["SharpnessLimits"] = new JObject { ["Eye"] = new JObject { ["TrashBelow"] = 300 } });
            var page = await OpenPage(Address + MeasureTab);
            var changes = new PageChanges();
            changes.RateSettings.Add(RateChangeOf(page, TrashBelow, " "));

            var after = await Save(page, changes);

            MessagesOf(after).Should().Equal(Saved);
            TheConfigurationsFile["RateSettings"]!["SharpnessLimits"]!["Eye"]!["TrashBelow"]!.Type.Should().Be(JTokenType.Null);
            RateSettingsInTheFile.SharpnessLimits.Eye.TrashBelow.Should().BeNull();
            ((IHtmlInputElement)RateFieldOf(after, TrashBelow)).Value.Should().BeEmpty();
        }

        [Test]
        public async Task RateSettingsAreSavedWithThePagesOtherChanges()
        {
            var page = await OpenPage(Address + MeasureTab);
            var changes = new PageChanges();
            changes.Deletes.Add(DeleteOf(page, Rename, "spare-rename"));
            changes.RateSettings.Add(RateChangeOf(page, Likeness, "80"));
            changes.RateSettings.Add(RateChangeOf(page, "ExcelList.Write", "true"));

            var after = await Save(page, changes);

            MessagesOf(after).Should().Equal(Saved);
            NamesInTheFile(Rename).Should().Equal("test-rename", "other-rename");
            RateSettingsInTheFile.Poses.LikenessPercent.Should().Be(80);
            RateSettingsInTheFile.ExcelList.Write.Should().BeTrue();
        }

        // Every one at the top, named as the tab names it, and none of the page's changes saved: first those whose text isn't a
        // value, else the configurations file's checks
        [TestCase("abc", "x", "Nothing was saved. Same pose, likeness: it has to be a whole number, not \"abc\".", "Same pose, max frame shift: it has to be a whole number, not \"x\".")]
        [TestCase("120", "50", "Nothing was saved. Same pose, likeness: it has to be from 0 to 100, not 120.", "Same pose, max frame shift: it has to be from 0 to 40, not 50.")]
        [TestCase("abc", "50", "Nothing was saved. Same pose, likeness: it has to be a whole number, not \"abc\".")]
        public async Task RateSettingsWithErrorsSaveNothing(string likeness, string frameShift, params string[] errors)
        {
            var before = File.ReadAllText(ConfigurationsFilePath);
            var page = await OpenPage(Address + MeasureTab);
            var changes = new PageChanges();
            changes.Deletes.Add(DeleteOf(page, Rename, "spare-rename"));
            changes.RateSettings.Add(RateChangeOf(page, Likeness, likeness));
            changes.RateSettings.Add(RateChangeOf(page, FrameShift, frameShift));

            var after = await Save(page, changes);

            ErrorsOf(after).Should().Equal(errors);
            MessagesOf(after).Should().BeEmpty();
            File.ReadAllText(ConfigurationsFilePath).Should().Be(before);
        }

        [Test]
        public async Task ARateSettingChangedMeanwhileStopsTheSave()
        {
            var page = await OpenPage(Address + MeasureTab);
            var changes = new PageChanges();
            changes.RateSettings.Add(RateChangeOf(page, Likeness, "80"));
            changes.RateSettings.Add(RateChangeOf(page, FrameShift, "20"));
            ChangeTheRateSettings(settings => settings["Poses"] = new JObject { ["LikenessPercent"] = 70 });
            var theirs = File.ReadAllText(ConfigurationsFilePath);

            var after = await Save(page, changes);

            ErrorsOf(after).Should().Equal($"Nothing was saved, as another program meanwhile changed the Measure setting \"Same pose, likeness\". {MakeThemAgain}");
            File.ReadAllText(ConfigurationsFilePath).Should().Be(theirs);
            RateFieldOf(after, Likeness).GetAttribute("data-loaded").Should().Be("70", "the page shows the file as it is now");
        }

        // Where the page shows FastStone's database folder: FastStone's own place while the folder is empty, the test's own here
        // (see WebTestBase.TestPlatform), and whether the database is there, only asked, never opened
        [TestCase("", true)]
        [TestCase("  ", true)]
        [TestCase("", false)]
        public async Task FastStonesDatabaseIsInItsOwnPlaceWhileTheFolderIsEmpty(string folder, bool there)
        {
            var ownPlace = Path.Combine(TestPlatform.LocalApplicationDataFolderPath, "FastStone", "FSIV");
            var databasePath = Path.Combine(ownPlace, "FSIV.db");
            Directory.CreateDirectory(ownPlace);
            if (there) File.WriteAllText(databasePath, "");
            else File.Delete(databasePath);

            var answer = await AnswerTo($"/Settings?handler=FastStoneDatabase&folder={Uri.EscapeDataString(folder)}");

            ownPlace.Should().StartWith(tempFolderPath);
            ((string?)answer["folder"]).Should().Be(ownPlace);
            ((bool)answer["exists"]!).Should().Be(there);
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task FastStonesDatabaseIsLookedForInTheFolderGiven(bool there)
        {
            var folder = NewFolder("FastStone database " + there);
            if (there) File.WriteAllText(Path.Combine(folder, "FSIV.db"), "");

            var answer = await AnswerTo($"/Settings?handler=FastStoneDatabase&folder={Uri.EscapeDataString(" " + folder + " ")}");

            ((string?)answer["folder"]).Should().Be(folder);
            ((bool)answer["exists"]!).Should().Be(there);
        }

        // Which Save refuses, so the page shows nothing for it
        [TestCase("FastStone")]
        [TestCase(@"FastStone\FSIV")]
        public async Task AFolderThatIsntAFullPathHasNoPlaceForFastStonesDatabase(string folder)
        {
            var answer = await AnswerTo($"/Settings?handler=FastStoneDatabase&folder={Uri.EscapeDataString(folder)}");

            ((string?)answer["folder"]).Should().BeNull();
            ((bool)answer["exists"]!).Should().BeFalse();
        }

        // Its place under the folder, for the page's script to fill in, and no note that FastStone's marks are for Windows only
        [Test]
        public async Task OnWindowsFastStonesMarksHaveTheDatabaseFoldersPlaceAndNoNote()
        {
            var page = await OpenPage(Address + MeasureTab);

            var id = RateFieldOf(page, "FastStoneMarks.DatabaseFolder").Id;
            page.GetElementById(id + "Place").Should().NotBeNull();
            page.GetElementById(id + "Note").Should().NotBeNull();
            page.QuerySelectorAll(".rate-switch .form-text").Should().BeEmpty();
            ((IHtmlInputElement)RateFieldOf(page, "FastStoneMarks.Write")).IsDisabled.Should().BeFalse();
        }

        private async Task<JObject> AnswerTo(string address)
        {
            using var response = await client.GetAsync(address);
            response.EnsureSuccessStatusCode();
            return JObject.Parse(await response.Content.ReadAsStringAsync());
        }
    }
}
