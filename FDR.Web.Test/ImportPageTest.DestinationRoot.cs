using System;
using System.IO;
using System.Net;
using System.Threading.Tasks;
using AngleSharp.Html.Dom;
using AwesomeAssertions;
using FDR.Tools.Library;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FDR.Web.Test
{
    // The destination root's variables, e.g. <library>/2024, which each computer fills in with its own folder. The library's
    // VariablesTest has the rules of filling them in and of writing a picked folder with one; these tests check what the page
    // makes of them: the line under the field, the folder selector's pick, a run and a save.
    public partial class ImportPageTest
    {
        private string Library => Path.Combine(tempFolderPath, "library");

        // "library" with this computer's folder, "phone" a folder inside it, and "elsewhere" without a value on this computer, as
        // another computer may have one, which takes the configurations file's format 2
        private void WriteTheVariables() => ChangeTheConfigurationsFile(configurations =>
        {
            configurations["FormatVersion"] = 2;
            configurations["Variables"] = new JObject { ["library"] = Library, ["phone"] = Path.Combine(Library, "phone"), ["elsewhere"] = JValue.CreateNull() };
        });

        private void SaveTheDestinationRoot(string destRoot) => ChangeTheConfigurationsFile(configurations => configurations["ImportConfigs"]!["test-import"]!["DestRoot"] = destRoot);

        // The line under the destination root as the page shows it: none for a root without variables, else its folder on this
        // computer, or in red why it has none
        private static (string? Folder, string? Error)? LineUnderTheDestinationRootOf(IHtmlDocument page)
        {
            var line = page.GetElementById("DestRootOnThisComputer")!;
            if (line.ClassList.Contains("d-none")) return null;
            var red = line.ClassList.Contains("text-danger");
            page.GetElementById("DestRootOnThisComputerLabel")!.ClassList.Contains("d-none").Should().Be(red, "an error is shown without \"On this computer:\"");
            var text = page.GetElementById("DestRootOnThisComputerText")!.TextContent;
            return red ? (null, text) : (text, null);
        }

        // What the page's script gets for the line while the user types
        private async Task<(string? Folder, string? Error)?> LineWhileTyping(string destRoot)
        {
            using var response = await client.GetAsync("/Import?handler=DestRootOnThisComputer&destRoot=" + Uri.EscapeDataString(destRoot));
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            var answer = JToken.Parse(await response.Content.ReadAsStringAsync());
            return answer.Type == JTokenType.Null ? null : ((string?)answer["folder"], (string?)answer["error"]);
        }

        // The line expected: a folder in the library's, or an error
        private (string? Folder, string? Error)? Expected(string? inTheLibrary, string? error) => inTheLibrary == null && error == null ? null
            : (inTheLibrary == null ? null : Path.Combine([Library, .. inTheLibrary.Split('/')]), error);

        private const string WithoutAValue = "The destination root folder \"<elsewhere>/2024\" has the variable \"elsewhere\", which has no value on this computer: set it on the Settings page's Variables tab.";

        private const string Unknown = "The destination root folder \"<librry>/2024\" has the variable \"librry\", which isn't one of the Variables! Add it there, or correct the name.";

        private const string Stray = "The destination root folder \"<library/2024\" has a \"<\" or \">\" that isn't part of a variable, written as <variable>.";

        // The saved root: the test's own folder, without variables, and one the file can have with a variable
        [TestCase(null, null, null)]
        [TestCase("<library>/2024", "2024", null)]
        [TestCase("<elsewhere>/2024", null, WithoutAValue)]
        public async Task TheLineUnderTheDestinationRootShowsItsFolderOnThisComputer(string? destRoot, string? inTheLibrary, string? error)
        {
            WriteTheVariables();
            if (destRoot != null) SaveTheDestinationRoot(destRoot);

            var page = await OpenPage(Address);

            LineUnderTheDestinationRootOf(page).Should().Be(Expected(inTheLibrary, error));
        }

        [TestCase("photos/2024", null, null)]
        [TestCase("<library>/2024", "2024", null)]
        [TestCase("<elsewhere>/2024", null, WithoutAValue)]
        [TestCase("<librry>/2024", null, Unknown)]
        [TestCase("<library/2024", null, Stray)]
        public async Task TheLineFollowsTheDestinationRootTyped(string destRoot, string? inTheLibrary, string? error)
        {
            WriteTheVariables();

            (await LineWhileTyping(destRoot)).Should().Be(Expected(inTheLibrary, error));
        }

        // With the variable whose folder holds it, the one the field has first, else the closest; one no variable holds as it is
        [TestCase("library/2024", "", "<library>/2024")]
        [TestCase("library/phone/2024", "", "<phone>/2024")]
        [TestCase("library/phone/2024", "<library>/older", "<library>/phone/2024")]
        [TestCase("other/2024", "", null)]
        public async Task APickedFolderIsWrittenWithTheVariableThatHoldsIt(string picked, string field, string? written)
        {
            WriteTheVariables();
            var folder = Path.Combine([tempFolderPath, .. picked.Split('/')]);

            using var response = await client.GetAsync("/Import?handler=DestRootPicked&folder=" + Uri.EscapeDataString(folder) + "&destRoot=" + Uri.EscapeDataString(field));

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            (await response.Content.ReadAsStringAsync()).Should().Be(written ?? folder);
        }

        [Test]
        public async Task ARunCopiesIntoTheVariablesFolderOnThisComputer()
        {
            WriteTheVariables();
            SaveTheDestinationRoot("<library>/2024");
            var (dcim, _) = WriteCard();
            if (Directory.Exists(Library)) Directory.Delete(Library, true);
            var root = NewFolder("library", "2024");
            var before = File.ReadAllText(ConfigurationsFilePath);

            var (_, output) = await Run(Address, form => Fill(form, "Folder", dcim));

            ShouldHaveEndedWell(output);
            RunsFromTheCommandPagesTest.NamesIn(Path.Combine(root, RunsFromTheCommandPagesTest.Taken.ToString("yyyyMMdd"))).Should().Equal("test_100CANON_IMG_0001.jpg");
            File.ReadAllText(ConfigurationsFilePath).Should().Be(before);
            ValueOf(FormOf(await OpenPage(Address)), "ImportConfig.DestRoot").Should().Be("<library>/2024");
        }

        [TestCase("<elsewhere>/2024", WithoutAValue)]
        [TestCase("<librry>/2024", Unknown)]
        public async Task ARunWithAVariableItCantFillInIsRefused(string destRoot, string error)
        {
            WriteTheVariables();
            var (dcim, _) = WriteCard();
            var form = FormOf(await OpenPage(Address));
            Fill(form, "Folder", dcim);
            Fill(form, "ImportConfig.DestRoot", destRoot);
            var runCount = RunsOfTheWeb.GetAll().Count;

            using var response = await SendForm(form);

            ErrorsOf(await PageAfter(response)).Should().Equal(error);
            RunsOfTheWeb.GetAll().Count.Should().Be(runCount, "no run should start");
        }

        // E.g. one saved so before, with which a run filled <elsewhere>/2024 in as /2024
        [TestCase("")]
        [TestCase("   ")]
        public async Task AVariableWithAnEmptyValueHasNoValueHere(string value)
        {
            WriteTheVariables();
            ChangeTheConfigurationsFile(configurations => configurations["Variables"]!["elsewhere"] = value);
            SaveTheDestinationRoot("<elsewhere>/2024");
            var (dcim, _) = WriteCard();
            var page = await OpenPage(Address);
            LineUnderTheDestinationRootOf(page).Should().Be(Expected(null, WithoutAValue));
            var form = FormOf(page);
            Fill(form, "Folder", dcim);
            var runCount = RunsOfTheWeb.GetAll().Count;

            using var response = await SendForm(form);

            ErrorsOf(await PageAfter(response)).Should().Equal(WithoutAValue);
            RunsOfTheWeb.GetAll().Count.Should().Be(runCount, "no run should start");
        }

        // So the check that two runs don't work in the same folder gets the folder, not the variable
        [Test]
        public async Task ARunIsRefusedWhileAnotherRunWorksInItsFilledInDestination()
        {
            WriteTheVariables();
            var dcim = NewFolder("card", "DCIM");
            var root = NewFolder("library", "2024");
            var other = new StandInRun(RunsOfTheWeb, Operation.Hash, root);
            try
            {
                var form = FormOf(await OpenPage(Address));
                Fill(form, "Folder", dcim);
                Fill(form, "ImportConfig.DestRoot", "<library>/2024");

                using var response = await SendForm(form);

                ErrorsOf(await PageAfter(response)).Should().Equal($"The Hash run #{other.Run.Id} is working on {root}. Wait until it finishes, or stop it.");
            }
            finally
            {
                other.Run.Stop();
                await other.Ended();
            }
        }

        // As typed, also with a variable that has no value on this computer, as another computer may have one
        [TestCase("<library>/2024", "2024", null)]
        [TestCase("<elsewhere>/2024", null, WithoutAValue)]
        public async Task SaveWritesTheDestinationRootWithItsVariables(string destRoot, string? inTheLibrary, string? error)
        {
            WriteTheVariables();
            var page = await OpenPage(Address);
            Fill(FormOf(page), "ImportConfig.DestRoot", destRoot);

            using var response = await Press(OverwriteButtonOf(page));

            var after = await PageAfter(response);
            MessagesOf(after).Should().Equal("Saved the import configuration \"test-import\".");
            ((string?)TheConfigurationsFile["ImportConfigs"]!["test-import"]!["DestRoot"]).Should().Be(destRoot);
            LineUnderTheDestinationRootOf(after).Should().Be(Expected(inTheLibrary, error));
        }

        [TestCase("<librry>/2024", Unknown)]
        [TestCase("<library/2024", Stray)]
        public async Task ADestinationRootWithAVariableThatIsntThereIsNotSaved(string destRoot, string error)
        {
            WriteTheVariables();
            var before = File.ReadAllText(ConfigurationsFilePath);
            var page = await OpenPage(Address);
            Fill(FormOf(page), "ImportConfig.DestRoot", destRoot);

            using var response = await Press(OverwriteButtonOf(page));

            var after = await PageAfter(response);
            ErrorsOf(after).Should().Equal(error);
            MessagesOf(after).Should().BeEmpty();
            File.ReadAllText(ConfigurationsFilePath).Should().Be(before);
        }
    }
}
