using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AngleSharp.Html.Dom;
using AwesomeAssertions;
using FDR.Tools.Library;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FDR.Web.Test
{
    // The link in a run's result line, back to the page the run was started on: filled in as it was sent, with nothing run by
    // opening it. Import's actions with configurations of their own are in ImportPageTest, Measure's options in MeasurePageTest and
    // MeasureOffWindowsTest.
    public class PageOfARunTest : WebTestBase
    {
        private const string SpareRename = "/Rename?config=spare-rename";

        public static IEnumerable<Operation> CommandsWithPages() => PagesTest.CommandsWithPages();

        // With a rename configuration no import uses, which a test can delete without breaking the import
        protected override string TestConfigurations
        {
            get
            {
                var configurations = JObject.Parse(base.TestConfigurations);
                configurations["RenameConfigs"]!["spare-rename"] = new JObject { ["FilenamePattern"] = "spare_{name}" };
                return configurations.ToString();
            }
        }

        [SetUp]
        public void WriteTheConfigurationsFresh() => WriteTheConfigurationsFile(TestConfigurations);

        private string FolderWithAPhoto()
        {
            var folder = NewFolder("photos " + Guid.NewGuid());
            RunsFromTheCommandPagesTest.WriteJpg(folder, "IMG_0001.jpg");
            return folder;
        }

        // Every field the user sees, but the configuration, so a field added to a page is tested too: a folder of the test's own,
        // each box turned over, each dropdown's next choice, a number lowered, and a letter more in a text. The folder selector's
        // popup has fields without a name, which aren't sent.
        private void ChangeEveryField(IHtmlFormElement form)
        {
            foreach (var field in form.Elements.Where(element => !string.IsNullOrEmpty(element.GetAttribute("name"))))
                switch (field)
                {
                    case IHtmlSelectElement { Name: not "ConfigKey" } select:
                        select.Value = select.Options[(select.SelectedIndex + 1) % select.Options.Length].Value;
                        break;
                    case IHtmlInputElement { Type: "checkbox" } box:
                        box.IsChecked = !box.IsChecked;
                        break;
                    case IHtmlInputElement { Type: "text" or "number" } input when !IsTheScripts(input.Name!):
                        input.Value = Changed(input);
                        break;
                }
        }

        // The lists Import's script writes, and the name in Save as's popup
        private static bool IsTheScripts(string name) => name.EndsWith("AsJson", StringComparison.Ordinal) || name is "ActionsSavedAs" or "SaveAsName";

        private string Changed(IHtmlInputElement input)
        {
            var name = input.Name!.Split('.')[^1];
            // Import takes a card's folder only
            if (name == "Folder") return NewFolder("sent " + Guid.NewGuid(), "DCIM");
            if (name is "ReferenceFolder" or "DestRoot") return NewFolder("sent " + Guid.NewGuid());
            if (input.Type == "number") return input.Value == "" ? "80" : (int.Parse(input.Value, CultureInfo.InvariantCulture) - 1).ToString(CultureInfo.InvariantCulture);
            // As the page shows it, in this computer's language
            return float.TryParse(input.Value, CultureInfo.CurrentCulture, out var number) ? (number - 0.5f).ToString(CultureInfo.CurrentCulture) : input.Value + "x";
        }

        private static bool SaveCanBeUsed(IHtmlDocument page) => !page.QuerySelector("#ConfigSaveButton")!.HasAttribute("disabled");

        // A simulated rename of the configuration no import uses, with another pattern unless it's the saved one
        private async Task<Run> SimulatedRename(string? folder, string? pattern)
        {
            var (run, _) = await Run(SpareRename, form =>
            {
                if (pattern != null) Fill(form, "RenameConfig.FilenamePattern", pattern);
                Fill(form, "Folder", folder ?? FolderWithAPhoto());
                Tick(form, "Simulate", true);
            });
            return run;
        }

        [TestCaseSource(nameof(CommandsWithPages))]
        public async Task EveryFieldComesBackAsItWasSent(Operation command)
        {
            var form = FormOf(await OpenPage(PagesTest.AddressOf(command)));
            var before = SentFieldsOf(form);
            ChangeEveryField(form);
            var sent = SentFieldsOf(form);
            sent.Should().NotEqual(before);
            using var response = await SendForm(form);
            var run = await RunStartedBy(response);
            var runCount = RunsOfTheWeb.GetAll().Count;

            var page = await PageBehindTheLinkOf(run);

            page.Location.PathName.Should().Be($"/{command}");
            SentFieldsOf(FormOf(page)).Should().Equal(sent);
            ErrorsOf(page).Should().BeEmpty();
            RunsOfTheWeb.GetAll().Count.Should().Be(runCount, "opening the page shouldn't start a run");
        }

        // On a computer whose language writes 2.5 as "2,5", which read in another language is 25
        [Test]
        public async Task ANumberWithADecimalCommaComesBackAsItWasSent()
        {
            var culture = CultureInfo.DefaultThreadCurrentCulture;
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            try
            {
                var (run, _) = await Run("/Resize?config=test-resize", form =>
                {
                    Fill(form, "Folder", NewFolder("decimal comma"));
                    Fill(form, "ResizeConfig.SharpeningSigma", "2,5");
                });

                ValueOf(FormOf(await PageBehindTheLinkOf(run)), "ResizeConfig.SharpeningSigma").Should().Be("2,5");
            }
            finally
            {
                CultureInfo.DefaultThreadCurrentCulture = culture;
            }
        }

        // Hidden until the page's script puts it in the result's line
        [Test]
        public async Task TheOutputPageHasTheLinkWithTheCommandsName()
        {
            var run = await SimulatedRename(null, null);

            var link = (await OpenPage($"/Output?id={run.Id}")).QuerySelector("#page-of-run")!;

            link.TextContent.Should().Be("Back to Rename");
            link.GetAttribute("href").Should().Be($"/Rename?run={run.Id}");
            link.GetAttribute("title").Should().Be("Opens the page as you started this run. Nothing runs until you start it there.");
            link.ClassList.Should().Contain("d-none");
        }

        [Test]
        public async Task ARunThatWasntStartedOnAPageHasNoLink()
        {
            var run = await new StandInRun(RunsOfTheWeb, Operation.Rename, NewFolder("no page")).Release();

            (await OpenPage($"/Output?id={run.Run.Id}")).QuerySelector("#page-of-run").Should().BeNull();
        }

        // It's the browser's that sent the form
        [Test]
        public async Task ARunDoesntKeepThePagesSecurityCode()
        {
            var run = await SimulatedRename(null, null);

            run.SentForm!.Keys.Should().Contain("Folder").And.NotContain("__RequestVerificationToken");
        }

        [Test]
        public async Task ASimulatedRenameIsDoneFromItsPage()
        {
            var folder = FolderWithAPhoto();
            var simulated = await SimulatedRename(folder, "web_{name}");
            var form = FormOf(await PageBehindTheLinkOf(simulated));
            RunsFromTheCommandPagesTest.NamesIn(folder).Should().Equal("IMG_0001.jpg");
            Tick(form, "Simulate", false);

            using var response = await SendForm(form);

            ShouldHaveEndedWell(await OutputOf(await RunStartedBy(response)));
            RunsFromTheCommandPagesTest.NamesIn(folder).Should().Equal("web_IMG_0001.jpg");
        }

        [TestCase(null, false)]
        [TestCase("web_{name}", true)]
        public async Task SaveCanBeUsedWhenTheRunsSettingsArentTheSavedOnes(string? pattern, bool expected)
        {
            var page = await PageBehindTheLinkOf(await SimulatedRename(null, pattern));

            ValueOf(FormOf(page), "ConfigKey").Should().Be("spare-rename");
            SaveCanBeUsed(page).Should().Be(expected);
        }

        [Test]
        public async Task AConfigurationChangedSinceTheRunIsOverwrittenOnlyWhenAsked()
        {
            var run = await SimulatedRename(null, "mine_{name}");
            ChangeTheConfigurationsFile(configurations => configurations["RenameConfigs"]!["spare-rename"]!["FilenamePattern"] = "theirs_{name}");

            var page = await PageBehindTheLinkOf(run);

            ValueOf(FormOf(page), "ConfigKey").Should().Be("spare-rename");
            ValueOf(FormOf(page), "RenameConfig.FilenamePattern").Should().Be("mine_{name}");
            using var response = await Press(OverwriteButtonOf(page));
            MessagesOf(await PageAfter(response)).Should().ContainSingle().Which.Should().StartWith("The rename configuration \"spare-rename\" was changed since this page loaded it, so nothing was saved.");
            ((string?)TheConfigurationsFile["RenameConfigs"]!["spare-rename"]!["FilenamePattern"]).Should().Be("theirs_{name}");
        }

        [Test]
        public async Task AConfigurationDeletedSinceTheRunIsntSelectedAndTheFieldsStay()
        {
            var folder = FolderWithAPhoto();
            var run = await SimulatedRename(folder, "mine_{name}");
            ChangeTheConfigurationsFile(configurations => ((JObject)configurations["RenameConfigs"]!).Remove("spare-rename"));

            var page = await PageBehindTheLinkOf(run);

            var form = FormOf(page);
            ValueOf(form, "ConfigKey").Should().BeEmpty();
            ValueOf(form, "LoadedFingerprint").Should().BeEmpty();
            ValueOf(form, "RenameConfig.FilenamePattern").Should().Be("mine_{name}");
            ValueOf(form, "Folder").Should().Be(folder);
            SaveCanBeUsed(page).Should().BeFalse();
            // Whose script would turn Save on at the next change
            page.GetElementById("ConfigSavePopup")!.TextContent.Should().NotContain("spare-rename", "it can't be overwritten any more");
        }

        // Import's script turns the date format's field off while the destination structure doesn't use it, so it isn't sent
        [Test]
        public async Task ASettingThePageDidntSendIsTheConfigurationsOwn()
        {
            var destination = NewFolder("destination");
            var (run, _) = await Run("/Import?config=test-import", form =>
            {
                Fill(form, "Folder", NewFolder("card", "DCIM"));
                Fill(form, "ImportConfig.DestStructure", ((int)FolderStructure.year_month_day).ToString());
                form.Elements.Single(element => element.GetAttribute("name") == "ImportConfig.DateFormat").SetAttribute("disabled", "");
            });
            run.Folders.Should().Contain(destination);

            var form = FormOf(await PageBehindTheLinkOf(run));

            ValueOf(form, "ImportConfig.DestStructure").Should().Be(((int)FolderStructure.year_month_day).ToString());
            ValueOf(form, "ImportConfig.DateFormat").Should().Be("yyyyMMdd").And.NotBe(new ImportConfig().DateFormat);
        }

        // E.g. of the page Problems
        [TestCase("")]
        [TestCase("&run=12345")]
        public async Task TheLibraryPageTakesTheFolderOfALink(string run)
        {
            var folder = NewFolder("linked");

            var page = await OpenPage($"/Library?folder={Uri.EscapeDataString(folder)}{run}");

            ValueOf(FormOf(page), "Folder").Should().Be(folder);
        }

        // One removed from the list, no number, another command's, and one that wasn't started on a page
        [TestCaseSource(nameof(CommandsWithPages))]
        public async Task WithoutTheRunThePageIsAsWithoutTheLink(Operation command)
        {
            var folder = NewFolder("other");
            var (another, _) = command == Operation.Hash ? await Run("/Verify", form => Fill(form, "Folder", folder)) : await Run("/Hash", form => Fill(form, "Folder", folder));
            var withoutAPage = await new StandInRun(RunsOfTheWeb, command, folder).Release();
            var address = PagesTest.AddressOf(command);
            var expected = SentFieldsOf(FormOf(await OpenPage(address)));

            foreach (var run in new[] { "12345", "x", "", another.Id.ToString(), withoutAPage.Run.Id.ToString() })
            {
                var page = await OpenPage($"{address}{(address.Contains('?') ? '&' : '?')}run={run}");

                SentFieldsOf(FormOf(page)).Should().Equal(expected, $"there's no run \"{run}\" of the page");
                ErrorsOf(page).Should().BeEmpty();
            }
        }
    }
}
