using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AwesomeAssertions;
using FDR.Tools.Library;
using FDR.Tools.Library.Test;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FDR.Web.Test
{
    // The Measure tab's AI model: its switch, the graphics card and its folder first, and what the folder holds, as the page loads it and as its script asks
    // while the folder is typed. The model folders are the test's own, with made-up files (see TestModelFolders); the default place
    // is the test's too (see WebTestBase.TestPlatform).
    public partial class SettingsPageTest
    {
        private const string UseAiModel = "AiModel.Use";
        private const string UseGraphicsCard = "AiModel.UseGraphicsCard";
        private const string ModelFolderSetting = "AiModel.Folder";

        private string TestModelFolderPath => Path.Combine(tempFolderPath, "Model");

        private string DefaultModelFolderPath => Path.Combine(TestPlatform.LocalApplicationDataFolderPath, "FDR", "Model");

        [SetUp]
        public void DeleteTheModelFolders()
        {
            foreach (var folder in new[] { TestModelFolderPath, DefaultModelFolderPath })
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        private void SetTheModelFolder(string folder) => ChangeTheRateSettings(settings => settings["AiModel"] = new JObject { ["Folder"] = folder });

        // Under "Judging the photos", before the limits: the switch as its heading, the folder with its default place, and the status,
        // with the link to the install page on a line of its own, blue without an underline as the web's other links
        [Test]
        public async Task TheAiModelComesFirstWithItsSwitchFolderAndStatus()
        {
            var page = await OpenPage(Address + MeasureTab);

            var tab = page.GetElementById("measure")!;
            var model = tab.QuerySelector(".rate-model")!;
            model.PreviousElementSibling!.TextContent.Trim().Should().Be("Judging the photos");
            model.NextElementSibling!.TextContent.Trim().Should().Be("Sharpness limits");
            model.QuerySelectorAll("[data-rate-setting]").Select(field => field.GetAttribute("data-rate-setting")).Should().Equal(UseAiModel, UseGraphicsCard, ModelFolderSetting);
            var use = (IHtmlInputElement)RateFieldOf(page, UseAiModel);
            use.IsChecked.Should().BeTrue();
            page.QuerySelector($"label[for='{use.Id}']")!.TextContent.Trim().Should().Be("Use AI model");
            ((IHtmlInputElement)RateFieldOf(page, UseGraphicsCard)).IsChecked.Should().BeTrue();
            ((IHtmlInputElement)RateFieldOf(page, ModelFolderSetting)).Value.Should().BeEmpty();
            page.GetElementById("Rate_AiModel_FolderPlace").Should().NotBeNull("the script shows the default place there");
            page.GetElementById("AiModelStatus")!.TextContent.Should().Be($"Not installed in {DefaultModelFolderPath}. Without it, the sharpness is measured at the camera's AF place.");
            var link = (IHtmlAnchorElement)model.QuerySelector("a")!;
            (link.TextContent.Trim(), link.Href, link.Target).Should().Be(("How to install the AI model", "https://github.com/F-D-R/FDR/blob/master/docs/model.md", "_blank"));
            link.ClassList.Should().Equal("text-decoration-none");
            link.ParentElement!.Children.Should().Equal(link);
            link.ParentElement.Contains(page.GetElementById("AiModelStatus")!).Should().BeFalse();
        }

        // As the outputs' settings: the graphics card, the folder and the status follow the switch, the page's script showing and hiding them
        [TestCase(true)]
        [TestCase(false)]
        public async Task TheModelsFolderAndStatusAreHiddenWhileItsOff(bool use)
        {
            ChangeTheRateSettings(settings => settings["AiModel"] = new JObject { ["Use"] = use });

            var page = await OpenPage(Address + MeasureTab);

            var options = page.GetElementById("measure")!.QuerySelector(".rate-model .rate-options");
            options.Should().NotBeNull();
            options!.ClassList.Contains("d-none").Should().Be(!use);
            options.Contains(RateFieldOf(page, UseGraphicsCard)).Should().BeTrue();
            options.Contains(RateFieldOf(page, ModelFolderSetting)).Should().BeTrue();
            options.Contains(page.GetElementById("AiModelStatus")!).Should().BeTrue();
            options.Contains(page.QuerySelector("a[href$='docs/model.md']")!).Should().BeTrue();
            options.Contains(RateFieldOf(page, UseAiModel)).Should().BeFalse();
        }

        // As the file's folder holds it, with the switch on or off, as the page's script shows it once the switch is turned on
        [TestCase(true, "")]
        [TestCase(false, "")]
        [TestCase(true, "a newer format")]
        public async Task TheStatusIsWhatTheFolderHolds(bool use, string change)
        {
            TestModelFolders.Write(TestPlatform, TestModelFolderPath, change == "" ? null : description => description["Format"] = 2);
            ChangeTheRateSettings(settings => settings["AiModel"] = new JObject { ["Use"] = use, ["Folder"] = TestModelFolderPath });

            var page = await OpenPage(Address + MeasureTab);

            var status = page.GetElementById("AiModelStatus")!.TextContent;
            if (change == "")
                status.Should().StartWith($"Installed: version 1, for {(OperatingSystem.IsWindows() ? "Windows" : "Linux")} ").And.EndWith(".");
            else
                status.Should().Be("Can't be used: its format (2) needs a newer version of this program.");
            ((IHtmlInputElement)RateFieldOf(page, UseAiModel)).IsChecked.Should().Be(use);
            RateFieldOf(page, UseAiModel).HasAttribute("disabled").Should().BeFalse("it can be turned on or off on the tab, installed or not");
        }

        // As the page's script asks while the folder is typed: the default place while it's empty, the folder given without its
        // spaces, and what it holds
        [TestCase("")]
        [TestCase("  ")]
        public async Task TheDefaultPlaceIsTheTestsOwnWhileTheFolderIsEmpty(string folder)
        {
            var answer = await AnswerTo($"/Settings?handler=AiModel&folder={Uri.EscapeDataString(folder)}");

            DefaultModelFolderPath.Should().StartWith(tempFolderPath);
            ((string?)answer["folder"]).Should().Be(DefaultModelFolderPath);
            ((string?)answer["status"]).Should().Be($"Not installed in {DefaultModelFolderPath}. Without it, the sharpness is measured at the camera's AF place.");
        }

        [Test]
        public async Task TheModelIsLookedForInTheFolderGiven()
        {
            TestModelFolders.Write(TestPlatform, TestModelFolderPath);

            var answer = await AnswerTo($"/Settings?handler=AiModel&folder={Uri.EscapeDataString(" " + TestModelFolderPath + " ")}");

            ((string?)answer["folder"]).Should().Be(TestModelFolderPath);
            ((string?)answer["status"]).Should().StartWith("Installed: version 1, for ");
        }

        // Which Save refuses, so the page shows nothing for it
        [TestCase("Model")]
        [TestCase(@"FDR\Model")]
        public async Task AModelFolderThatIsntAFullPathHasNoStatus(string folder)
        {
            var answer = await AnswerTo($"/Settings?handler=AiModel&folder={Uri.EscapeDataString(folder)}");

            answer["folder"]!.Type.Should().Be(JTokenType.Null);
            ((string?)answer["status"]).Should().BeEmpty();
        }

        // All three, as each computer's own, with the tab's other changes
        [Test]
        public async Task SaveWritesTheModelsSettings()
        {
            var before = TheConfigurationsFile;
            var page = await OpenPage(Address + MeasureTab);
            var changes = new PageChanges();
            changes.RateSettings.Add(RateChangeOf(page, UseAiModel, "false"));
            changes.RateSettings.Add(RateChangeOf(page, UseGraphicsCard, "false"));
            changes.RateSettings.Add(RateChangeOf(page, ModelFolderSetting, " " + TestModelFolderPath + " "));

            var after = await Save(page, changes);

            MessagesOf(after).Should().Equal(Saved);
            before["RateSettings"]!["AiModel"] = new JObject { ["Use"] = false, ["UseGraphicsCard"] = false, ["Folder"] = TestModelFolderPath };
            JToken.DeepEquals(TheConfigurationsFile, before).Should().BeTrue(TheConfigurationsFile.ToString());
            after.GetElementById("AiModelStatus")!.TextContent.Should().Be($"Not installed in {TestModelFolderPath}. Without it, the sharpness is measured at the camera's AF place.");
        }

        [Test]
        public async Task AModelFolderThatIsntAFullPathIsntSaved()
        {
            var before = File.ReadAllText(ConfigurationsFilePath);
            var page = await OpenPage(Address + MeasureTab);
            var changes = new PageChanges();
            changes.RateSettings.Add(RateChangeOf(page, ModelFolderSetting, "Model"));

            var after = await Save(page, changes);

            var example = OperatingSystem.IsWindows() ? @"C:\Model" : "/opt/model";
            ErrorsOf(after).Should().Equal($"Nothing was saved. AI model, model folder: it has to be a full path, e.g. {example}, or empty for the default place, not \"Model\".");
            File.ReadAllText(ConfigurationsFilePath).Should().Be(before);
        }

        [Test]
        public async Task TheModelFolderSetIsShownWithItsStatus()
        {
            SetTheModelFolder(TestModelFolderPath);

            var page = await OpenPage(Address + MeasureTab);

            ((IHtmlInputElement)RateFieldOf(page, ModelFolderSetting)).Value.Should().Be(TestModelFolderPath);
            page.GetElementById("AiModelStatus")!.TextContent.Should().Be($"Not installed in {TestModelFolderPath}. Without it, the sharpness is measured at the camera's AF place.");
        }
    }
}
