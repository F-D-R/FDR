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
    // The Measure page: the folder, the run's options, the outputs' settings for this run only, which the page's script sends as
    // JSON in a hidden field, and Measure again. A run gets the configurations file's settings with the page's options; the
    // file isn't changed. A run's photos are the tests' own, which Measure lists without a level, as they have no AF place.
    public class MeasurePageTest : WebTestBase
    {
        private const string Address = "/Measure";

        private const string CantBeRead = "Measure didn't run, as the page's options couldn't be read.";

        [SetUp]
        public void WriteTheConfigurationsFresh() => WriteTheConfigurationsFile(TestConfigurations);

        private void ChangeTheRateSettings(Action<JObject> change) => ChangeTheConfigurationsFile(configurations => change((JObject)configurations["RateSettings"]!));

        // A JPG of the folder with its RAW of the same name in the RAW folder, as the configurations' defaults have them
        internal static void WritePhoto(string folder)
        {
            File.WriteAllBytes(Path.Combine(folder, "photo.jpg"), TestRaws.Jpeg(16, 12));
            var rawFolder = Path.Combine(folder, AppConfig.DefaultOf(nameof(AppConfig.RawFolder)));
            Directory.CreateDirectory(rawFolder);
            File.WriteAllBytes(Path.Combine(rawFolder, "photo.cr3"), TestRaws.Cr3(TestRaws.Jpeg(64, 48), TestRaws.Jpeg(32, 24), TestRaws.Jpeg(16, 12)));
        }

        private string FolderWithAPhoto()
        {
            var folder = NewFolder("Measure " + Guid.NewGuid());
            WritePhoto(folder);
            return folder;
        }

        // As the page's script fills it in at Measure: the options' settings, each with its text
        private static void SetOptions(IHtmlFormElement form, string options) => ((IHtmlInputElement)form.Elements.Single(element => element.GetAttribute("name") == "Options")).Value = options;

        private static string OptionsOf(params (string Setting, string Value)[] options) => JsonConvert.SerializeObject(options.Select(option => new { option.Setting, option.Value }));

        private static IElement RateFieldOf(IDocument page, string setting) => page.QuerySelectorAll($"[data-rate-setting='{setting}']").Single();

        private static bool OptionsAreOpen(IDocument page) => page.GetElementById("MeasureOptions")!.ClassList.Contains("show") && page.QuerySelector("a[href='#MeasureOptions']")!.GetAttribute("aria-expanded") == "true";

        // The AI model's on/off and the outputs' settings, but the graphics card, the model's folder and FastStone's database folder,
        // which are each computer's own and set on the Settings page
        private static readonly string[] Options = RateSettingFields.All.Select(field => field.Setting)
            .Where(setting => setting.Split('.')[0] is nameof(RateSettings.AiModel) or nameof(RateSettings.ExcelList) or nameof(RateSettings.XmpSidecars) or nameof(RateSettings.FastStoneMarks))
            .Where(setting => setting is not ($"{nameof(RateSettings.FastStoneMarks)}.{nameof(FastStoneMarkSettings.DatabaseFolder)}" or $"{nameof(RateSettings.AiModel)}.{nameof(AiModelSettings.UseGraphicsCard)}"
                or $"{nameof(RateSettings.AiModel)}.{nameof(AiModelSettings.Folder)}")).ToArray();

        // The page sent, as the user fills it in, and the page it answers with when Measure doesn't run
        private async Task<IHtmlDocument> NotRun(string folder, string options)
        {
            var form = FormOf(await OpenPage(Address));
            Fill(form, "Folder", folder);
            SetOptions(form, options);
            using var response = await SendForm(form);
            response.StatusCode.Should().Be(HttpStatusCode.OK, "Measure shouldn't run");
            return await PageOf(response);
        }

        // As the real configurations file is kept out of reach: FastStone's database in the test's own folder, which every test's
        // configurations name, so a run can't reach the user's own (see WebTestBase)
        [Test]
        public void TheTestsFastStoneDatabaseIsInTheTestsOwnFolder()
        {
            ConfigServiceOfTheWeb.Current.RateSettings.FastStoneMarks.DatabasePathOn(TestPlatform).Should().Be(Path.Combine(TestFastStoneFolderPath, FastStoneMarkSettings.DatabaseFileName));
            TestFastStoneFolderPath.Should().StartWith(tempFolderPath + Path.DirectorySeparatorChar);
        }

        [Test]
        public async Task TheMenuHasMeasureAfterResizeWithAGauge()
        {
            var page = await OpenPage("/");

            var links = page.QuerySelectorAll("nav a.nav-link").ToList();
            var measure = links.Single(link => link.GetAttribute("href") == Address);
            measure.TextContent.Trim().Should().Be("Measure");
            measure.QuerySelector("span.fa-gauge-high").Should().NotBeNull();
            links[links.IndexOf(measure) - 1].GetAttribute("href").Should().Be("/Resize");
        }

        // Closed at first, the page's script naming the outputs turned on beside it by their short names, or what it shows for none
        [Test]
        public async Task TheOptionsAreClosedAtFirstWithTheOutputsShortNames()
        {
            ChangeTheRateSettings(settings =>
            {
                settings["ExcelList"] = new JObject { ["Write"] = true };
                settings["FastStoneMarks"]!["Write"] = true;
            });

            var page = await OpenPage(Address);

            page.GetElementById("MeasureOptions")!.ClassList.Should().Contain("collapse").And.NotContain("show");
            page.QuerySelector("a[href='#MeasureOptions']")!.GetAttribute("aria-expanded").Should().Be("false");
            page.GetElementById("MeasureOutputs")!.GetAttribute("data-none").Should().Be("Measurement only");
            page.QuerySelectorAll(".rate-output .rate-switch").Select(output => (output.GetAttribute("data-short-name"), ((IHtmlInputElement)output.QuerySelector("input")!).IsChecked))
                .Should().Equal(("Excel", true), ("XMP", false), ("FastStone", true));
        }

        // The Settings page's AI model and output sections with the file's values, without the model's folder and status,
        // FastStone's database folder and the notes on what's each computer's own, as the page's options are for its run only
        [Test]
        public async Task TheOptionsAreTheOutputsSettingsWithTheFilesValues()
        {
            ChangeTheRateSettings(settings => settings["ExcelList"] = new JObject { ["Name"] = "list.xlsx" });

            var page = await OpenPage(Address);

            var options = page.GetElementById("MeasureOptions")!;
            options.QuerySelectorAll("[data-rate-setting]").Select(field => field.GetAttribute("data-rate-setting")).Should().Equal(Options);
            ((IHtmlInputElement)RateFieldOf(page, "ExcelList.Name")).Value.Should().Be("list.xlsx");
            options.TextContent.Should().NotContain("this computer only");
            page.QuerySelector("[id$='DatabaseFolderPlace']").Should().BeNull();
            page.QuerySelector("[id$='AiModel_FolderPlace']").Should().BeNull();
            page.GetElementById("AiModelStatus").Should().BeNull();
        }

        private string TestModelFolderPath => Path.Combine(tempFolderPath, "Model");

        private void SetTheModelFolder() => ChangeTheRateSettings(settings => settings["AiModel"] = new JObject { ["Folder"] = TestModelFolderPath });

        // First in the options, with its short name, which the page's script puts before the outputs'; greyed with what the folder
        // holds while the model can't be used, as the run would go without it anyway
        [TestCase("")]
        [TestCase("a newer format")]
        public async Task TheAiModelsSwitchComesFirstGreyedWhileTheModelCantBeUsed(string change)
        {
            if (change != "")
            {
                TestModelFolders.Write(TestPlatform, TestModelFolderPath, description => description["Format"] = 2);
                SetTheModelFolder();
            }

            var page = await OpenPage(Address);

            var model = page.GetElementById("MeasureOptions")!.QuerySelector(".rate-switch")!;
            model.ParentElement!.ClassList.Should().Contain("rate-model");
            model.GetAttribute("data-short-name").Should().Be("AI model");
            var use = (IHtmlInputElement)RateFieldOf(page, "AiModel.Use");
            (use.IsChecked, use.IsDisabled).Should().Be((true, true));
            model.QuerySelector("label")!.ClassList.Should().Contain("text-secondary");
            model.QuerySelector(".form-text")!.TextContent.Trim().Should().Be(change == ""
                ? $"Not installed in {Path.Combine(TestPlatform.LocalApplicationDataFolderPath, "FDR", "Model")}. Without it, the sharpness is measured at the camera's AF place."
                : "Can't be used: its format (2) needs a newer version of this program.");
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task TheAiModelsSwitchCanBeChangedWhileItsInstalled(bool use)
        {
            TestModelFolders.Write(TestPlatform, TestModelFolderPath);
            ChangeTheRateSettings(settings => settings["AiModel"] = new JObject { ["Use"] = use, ["Folder"] = TestModelFolderPath });

            var page = await OpenPage(Address);

            var field = (IHtmlInputElement)RateFieldOf(page, "AiModel.Use");
            (field.IsChecked, field.IsDisabled).Should().Be((use, false));
            field.Closest(".rate-switch")!.QuerySelector(".form-text").Should().BeNull();
        }

        // Turned off for this run only: the run says so, and the file is unchanged
        [Test]
        public async Task ARunCanGoWithoutTheModel()
        {
            var folder = FolderWithAPhoto();
            var before = File.ReadAllText(ConfigurationsFilePath);

            var (_, output) = await Run(Address, form =>
            {
                Fill(form, "Folder", folder);
                SetOptions(form, OptionsOf(("AiModel.Use", "false")));
            });

            ShouldHaveEndedWell(output);
            LinesOf(output).Should().Contain("AI model: turned off in the settings, so the sharpness is measured at the camera's AF place");
            File.ReadAllText(ConfigurationsFilePath).Should().Be(before);
        }

        // On in the file, the model not installed in the test's default place
        [Test]
        public async Task ARunSaysTheModelIsntInstalled()
        {
            var folder = FolderWithAPhoto();

            var (_, output) = await Run(Address, form => Fill(form, "Folder", folder));

            ShouldHaveEndedWell(output);
            LinesOf(output).Should().Contain(line => line.StartsWith($"AI model: not installed in {Path.Combine(TestPlatform.LocalApplicationDataFolderPath, "FDR", "Model")}, ", StringComparison.Ordinal));
        }

        [Test]
        public async Task MeasureAgainSaysItsAsSlowAsTheFirstRun()
        {
            var page = await OpenPage(Address);

            page.QuerySelector("label[for='Force']")!.TextContent.Trim().Should().Be("Measure again");
            page.GetElementById("Force")!.GetAttribute("data-bs-title").Should().Be("Measure again the photos measured with an older AI model than the installed one; the others would get the same measurements, so they're left alone");
        }

        // The Excel list, off in the file, turned on and named on the page: written under the page's name, and the file unchanged
        [Test]
        public async Task ARunTakesThePagesOptions()
        {
            var folder = FolderWithAPhoto();
            var before = File.ReadAllText(ConfigurationsFilePath);

            var (_, output) = await Run(Address, form =>
            {
                Fill(form, "Folder", folder);
                SetOptions(form, OptionsOf(("ExcelList.Write", "true"), ("ExcelList.Name", "page.xlsx")));
            });

            ShouldHaveEndedWell(output);
            LinesOf(output).Should().Contain(line => line.StartsWith("Excel list written", StringComparison.Ordinal) && line.Contains("page.xlsx"));
            File.Exists(Path.Combine(folder, "page.xlsx")).Should().BeTrue();
            Directory.GetFiles(folder, "*.xlsx").Should().ContainSingle();
            File.ReadAllText(ConfigurationsFilePath).Should().Be(before);
        }

        // Behind the link in the run's result line; an option the page didn't send is the file's
        [Test]
        public async Task ThePageOfARunShowsItsOptions()
        {
            var (run, _) = await Run(Address, form =>
            {
                Fill(form, "Folder", FolderWithAPhoto());
                Tick(form, "Force", true);
                SetOptions(form, OptionsOf(("ExcelList.Write", "true"), ("ExcelList.Name", "page.xlsx")));
            });
            ChangeTheRateSettings(settings => settings["XmpSidecars"] = new JObject { ["PoseKeywords"] = true });

            var page = await PageBehindTheLinkOf(run);

            ((IHtmlInputElement)RateFieldOf(page, "ExcelList.Write")).IsChecked.Should().BeTrue();
            ((IHtmlInputElement)RateFieldOf(page, "ExcelList.Name")).Value.Should().Be("page.xlsx");
            ((IHtmlInputElement)RateFieldOf(page, "XmpSidecars.PoseKeywords")).IsChecked.Should().BeTrue();
            ((IHtmlInputElement)page.QuerySelector("input[type=checkbox][name=Force]")!).IsChecked.Should().BeTrue();
            ErrorsOf(page).Should().BeEmpty();
        }

        // It's for the photos an older AI model measured; the test has no model, so the run says that it changed nothing
        [Test]
        public async Task MeasureAgainReachesTheRun()
        {
            var folder = FolderWithAPhoto();
            string MeasurementsLine(Measure.MeasurementType how) => $"Measurements of the 1 photo in {folder}: 1 {how.GetDisplayName()}";

            var (_, first) = await Run(Address, form => Fill(form, "Folder", folder));
            var (_, second) = await Run(Address, form => Fill(form, "Folder", folder));
            var (_, third) = await Run(Address, form =>
            {
                Fill(form, "Folder", folder);
                Tick(form, "Force", true);
            });

            LinesOf(first).Should().Contain(MeasurementsLine(Measure.MeasurementType.New));
            LinesOf(second).Should().Contain(MeasurementsLine(Measure.MeasurementType.FromTheEarlier));
            LinesOf(third).Should().Contain(MeasurementsLine(Measure.MeasurementType.FromTheEarlier)).And.Contain(line => line.StartsWith("\"Measure again\" (-force) changed nothing", StringComparison.Ordinal));
            LinesOf(second).Should().NotContain(line => line.StartsWith("\"Measure again\"", StringComparison.Ordinal));
        }

        // Its error at the top, as the tab names it; the options open, with the page's values kept
        [Test]
        public async Task AWrongOptionStopsTheRun()
        {
            var folder = FolderWithAPhoto();

            var page = await NotRun(folder, OptionsOf(("ExcelList.Write", "true"), ("ExcelList.Name", "list.txt")));

            ErrorsOf(page).Should().Equal("Excel list, file name: it has to end with .xlsx, not \"list.txt\".");
            OptionsAreOpen(page).Should().BeTrue();
            ((IHtmlInputElement)RateFieldOf(page, "ExcelList.Write")).IsChecked.Should().BeTrue();
            ((IHtmlInputElement)RateFieldOf(page, "ExcelList.Name")).Value.Should().Be("list.txt");
            File.Exists(Path.Combine(folder, "list.txt")).Should().BeFalse();
        }

        // What only a broken page sends: no list, a setting unknown or not given, or a value that isn't the setting's
        [TestCase("[")]
        [TestCase("null")]
        [TestCase("[null]")]
        [TestCase("""[{"Value":"true"}]""")]
        [TestCase("""[{"Setting":"ExcelList","Value":"true"}]""")]
        [TestCase("""[{"Setting":"ExcelList.Name","Value":"page.xlsx"},{"Setting":"Nothing","Value":"1"}]""")]
        [TestCase("""[{"Setting":"ExcelList.Write","Value":"maybe"}]""")]
        public async Task OptionsThatCantBeReadStopTheRun(string options)
        {
            var folder = FolderWithAPhoto();

            var page = await NotRun(folder, options);

            ErrorsOf(page).Should().Equal(CantBeRead);
            OptionsAreOpen(page).Should().BeTrue();
            ((IHtmlInputElement)RateFieldOf(page, "ExcelList.Name")).Value.Should().Be("{pfolder}_measurements.xlsx", "the options show the file's values");
        }

        // Measure can't make its settings from scratch, nor know the JPG and RAW folders
        [Test]
        public async Task AConfigurationsFileThatCantBeLoadedStopsMeasure()
        {
            var folder = FolderWithAPhoto();
            BreakTheConfigurationsFile();

            var opened = await OpenPage(Address);
            var sent = await NotRun(folder, OptionsOf(("ExcelList.Write", "true")));

            foreach (var page in new[] { opened, sent })
            {
                ErrorsOf(page).Should().ContainSingle().Which.Should().StartWith("Measure can't run, as its settings and the JPG and RAW folders can't be loaded: ");
                page.GetElementById("MeasureOptions")!.TextContent.Trim().Should().Be("Measure's options can't be shown, as the configurations can't be loaded.");
            }
            Directory.GetFiles(folder).Should().Equal(Path.Combine(folder, "photo.jpg"));
        }
    }
}
