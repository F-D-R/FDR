using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AwesomeAssertions;
using FDR.Tools.Library;
using FDR.Tools.Library.Test;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FDR.Web.Test
{
    // The Measure tab and the Measure page as on Linux, where FastStone's marks aren't set: this web's Platform says it isn't Windows.
    // FastStone's on/off is greyed with its note while it's off, and usable while it's on, as only a file brought over has it so;
    // its other settings can't be changed; and the database folder's place isn't shown, as FastStone's place means nothing there.
    public class MeasureOffWindowsTest : WebTestBase
    {
        private const string Write = "FastStoneMarks.Write";
        private const string ReplaceMarks = "FastStoneMarks.ReplaceMarks";

        protected override Platform TestPlatform => new(false, base.TestPlatform.ApplicationDataFolderPath, base.TestPlatform.LocalApplicationDataFolderPath);

        // The AI model is for Linux too: its settings usable, its folder's default place shown, and Linux's package installed
        [Test]
        public async Task TheAiModelIsUsableOffWindows()
        {
            var modelFolder = Path.Combine(TestPlatform.LocalApplicationDataFolderPath, "FDR", "Model");
            TestModelFolders.Write(TestPlatform, modelFolder);
            try
            {
                var page = await OpenPage("/Settings?tab=measure");

                CanBeChanged(page, "AiModel.Use").Should().BeTrue();
                CanBeChanged(page, "AiModel.UseGraphicsCard").Should().BeTrue();
                CanBeChanged(page, "AiModel.Folder").Should().BeTrue();
                page.GetElementById("Rate_AiModel_FolderPlace").Should().NotBeNull();
                page.QuerySelector("[id$='DatabaseFolderPlace']").Should().BeNull();
                page.GetElementById("AiModelStatus")!.TextContent.Should().StartWith("Installed: version 1, for Linux ");
                var options = await OpenPage("/Measure");
                CanBeChanged(options, "AiModel.Use").Should().BeTrue();
            }
            finally
            {
                Directory.Delete(modelFolder, true);
            }
        }

        [SetUp]
        public void WriteTheConfigurationsFresh() => WriteTheConfigurationsFile(TestConfigurations);

        private void TurnFastStonesMarksOn() => ChangeTheConfigurationsFile(configurations => configurations["RateSettings"]!["FastStoneMarks"]!["Write"] = true);

        private static IElement RateFieldOf(IDocument page, string setting) => page.QuerySelectorAll($"[data-rate-setting='{setting}']").Single();

        private static bool CanBeChanged(IDocument page, string setting) => !RateFieldOf(page, setting).HasAttribute("disabled");

        private static readonly string[] FastStonesOtherSettings = RateSettingFields.All.Select(field => field.Setting).Where(setting => setting.StartsWith("FastStoneMarks.", StringComparison.Ordinal) && setting != Write).ToArray();

        private static string WindowsOnlyNote => RateSettingFields.Of(Write)!.WindowsOnlyNote!;

        // Its name greyed, its note under it
        private static void ShouldShowFastStonesSwitchGreyed(IDocument page, bool greyed)
        {
            var output = RateFieldOf(page, Write).Closest(".rate-switch")!;
            output.QuerySelector("label")!.ClassList.Contains("text-secondary").Should().Be(greyed);
            output.QuerySelector(".form-text")!.TextContent.Trim().Should().Be(WindowsOnlyNote);
        }

        private Task<IHtmlDocument> SaveTheMeasureTab(IHtmlDocument page, string setting, string value)
        {
            var changes = new { RateSettings = new[] { new { Setting = setting, Value = value, LoadedValue = RateFieldOf(page, setting).GetAttribute("data-loaded") } } };
            var form = (IHtmlFormElement)page.GetElementById("SettingsForm")!;
            ((IHtmlInputElement)form.Elements.Single(element => element.GetAttribute("name") == "Changes")).Value = JsonConvert.SerializeObject(changes);
            return SentForm(form);
        }

        private async Task<IHtmlDocument> SentForm(IHtmlFormElement form)
        {
            using var response = await SendForm(form);
            return await PageAfter(response);
        }

        [TestCase("/Settings?tab=measure")]
        [TestCase("/Measure")]
        public async Task FastStonesMarksCantBeTurnedOnWithTheirNote(string address)
        {
            var page = await OpenPage(address);

            CanBeChanged(page, Write).Should().BeFalse();
            ShouldShowFastStonesSwitchGreyed(page, true);
            FastStonesOtherSettings.Where(setting => page.QuerySelector($"[data-rate-setting='{setting}']") != null).Should().OnlyContain(setting => !CanBeChanged(page, setting));
            CanBeChanged(page, "ExcelList.Write").Should().BeTrue();
        }

        // Only a file brought over from Windows has them on: they can be turned off, their other settings stay as they are
        [TestCase("/Settings?tab=measure")]
        [TestCase("/Measure")]
        public async Task FastStonesMarksOnCanBeTurnedOff(string address)
        {
            TurnFastStonesMarksOn();

            var page = await OpenPage(address);

            CanBeChanged(page, Write).Should().BeTrue();
            ShouldShowFastStonesSwitchGreyed(page, false);
            FastStonesOtherSettings.Where(setting => page.QuerySelector($"[data-rate-setting='{setting}']") != null).Should().OnlyContain(setting => !CanBeChanged(page, setting));
        }

        [Test]
        public async Task SaveTurnsFastStonesMarksOff()
        {
            TurnFastStonesMarksOn();
            var page = await OpenPage("/Settings?tab=measure");

            var after = await SaveTheMeasureTab(page, Write, "false");

            MessagesOf(after).Should().Equal("Saved the changes.");
            ((bool)TheConfigurationsFile["RateSettings"]!["FastStoneMarks"]!["Write"]!).Should().BeFalse();
        }

        // Which the page doesn't send, as their fields can't be changed
        [TestCase(false, Write, "true")]
        [TestCase(false, ReplaceMarks, "true")]
        [TestCase(true, ReplaceMarks, "true")]
        public async Task SaveRefusesFastStonesSettingsThatCantBeChanged(bool on, string setting, string value)
        {
            if (on) TurnFastStonesMarksOn();
            var before = TheConfigurationsFile.ToString();
            var page = await OpenPage("/Settings?tab=measure");

            var after = await SaveTheMeasureTab(page, setting, value);

            ErrorsOf(after).Should().Equal("Nothing was saved, as the page's changes couldn't be read.");
            TheConfigurationsFile.ToString().Should().Be(before);
        }

        [TestCase(false, Write, "true")]
        [TestCase(true, ReplaceMarks, "true")]
        public async Task TheMeasurePageRefusesFastStonesOptionsThatCantBeChanged(bool on, string setting, string value)
        {
            if (on) TurnFastStonesMarksOn();
            var form = FormOf(await OpenPage("/Measure"));
            Fill(form, "Folder", NewFolder("Measure " + Guid.NewGuid()));
            ((IHtmlInputElement)form.Elements.Single(element => element.GetAttribute("name") == "Options")).Value = JsonConvert.SerializeObject(new[] { new { Setting = setting, Value = value } });

            using var response = await SendForm(form);

            response.StatusCode.Should().Be(HttpStatusCode.OK, "Measure shouldn't run");
            ErrorsOf(await PageOf(response)).Should().Equal("Measure didn't run, as the page's options couldn't be read.");
        }

        // Turned off for the run, it runs without them, where with them it would stop for want of FastStone's database
        [Test]
        public async Task TheMeasurePageRunsWithFastStonesMarksTurnedOff()
        {
            TurnFastStonesMarksOn();
            var folder = NewFolder("Measure " + Guid.NewGuid());
            MeasurePageTest.WritePhoto(folder);

            var (_, output) = await Run("/Measure", form =>
            {
                Fill(form, "Folder", folder);
                ((IHtmlInputElement)form.Elements.Single(element => element.GetAttribute("name") == "Options")).Value = JsonConvert.SerializeObject(new[] { new { Setting = Write, Value = "false" } });
            });

            ShouldHaveEndedWell(output);
        }

        // Turned off in the file since the run, so the page can't take the run's options any more and shows the file's
        [Test]
        public async Task ThePageOfARunWithOptionsThatCantBeChangedAnyMoreShowsTheFiles()
        {
            TurnFastStonesMarksOn();
            var folder = NewFolder("Measure " + Guid.NewGuid());
            var (run, _) = await Run("/Measure", form =>
            {
                Fill(form, "Folder", folder);
                ((IHtmlInputElement)form.Elements.Single(element => element.GetAttribute("name") == "Options")).Value = JsonConvert.SerializeObject(new[] { new { Setting = "ExcelList.Write", Value = "true" }, new { Setting = Write, Value = "false" } });
            });
            ((IHtmlInputElement)RateFieldOf(await PageBehindTheLinkOf(run), "ExcelList.Write")).IsChecked.Should().BeTrue();
            WriteTheConfigurationsFile(TestConfigurations);

            var page = await PageBehindTheLinkOf(run);

            ((IHtmlInputElement)RateFieldOf(page, "ExcelList.Write")).IsChecked.Should().BeFalse();
            ValueOf(FormOf(page), "Folder").Should().Be(folder);
            ErrorsOf(page).Should().BeEmpty();
        }

        // Kept on, as the switch is usable while on: the page lets it through unchanged, and Measure stops at the start, as the web
        // says it isn't on Windows, before it asks for FastStone or its database
        [Test]
        public async Task TheMeasurePageRunsWithFastStonesMarksKeptOnStop()
        {
            TurnFastStonesMarksOn();
            var folder = NewFolder("Measure " + Guid.NewGuid());
            MeasurePageTest.WritePhoto(folder);

            var (_, output) = await Run("/Measure", form => Fill(form, "Folder", folder));

            ((int)output["errors"]!).Should().Be(1);
            LinesOf(output).Should().Contain(line => line.Contains("FastStone's marks are for Windows only, as FastStone is: turn them off on this computer (RateSettings.FastStoneMarks.Write)."));
        }

        [Test]
        public async Task TheDatabaseFolderHasNoPlaceNorNote()
        {
            TurnFastStonesMarksOn();

            var page = await OpenPage("/Settings?tab=measure");

            var id = RateFieldOf(page, "FastStoneMarks.DatabaseFolder").Id;
            page.GetElementById(id + "Place").Should().BeNull();
            page.GetElementById(id + "Note").Should().BeNull();
        }
    }
}
