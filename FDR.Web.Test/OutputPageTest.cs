using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AwesomeAssertions;
using FDR.Tools.Library;
using NUnit.Framework;

namespace FDR.Web.Test
{
    // The Output page: its list of runs, its buttons, and what its script reads while a run works
    public class OutputPageTest : WebTestBase
    {
        [SetUp]
        public async Task EmptyTheRunList()
        {
            foreach (var run in RunsOfTheWeb.StopAll()) await run.Task.WaitAsync(TimeSpan.FromMinutes(1));
            RunsOfTheWeb.RemoveAllFinished();
        }

        private StandInRun Running(Operation command, string folderName) => new(RunsOfTheWeb, command, NewFolder(folderName));

        private Task<StandInRun> Finished(Operation command, string folderName) => Running(command, folderName).Release();

        private static IElement[] RowsOf(IHtmlDocument page) => page.QuerySelectorAll("tr.run-row").ToArray();

        private static IElement RowOf(IHtmlDocument page, Run run) => RowsOf(page).Single(row => row.QuerySelector("td")!.TextContent.Trim() == run.Id.ToString());

        // The cells as the user reads them: the number, the start, the command, the folder and the result, without its counts
        // of warnings and errors, hidden while they're 0
        private static string[] CellsOf(IElement row)
        {
            var cells = row.QuerySelectorAll("td").Take(4).Select(cell => cell.TextContent.Trim()).ToList();
            cells.Add(row.QuerySelectorAll("td")[4].QuerySelector(".badge")!.TextContent.Trim());
            return cells.ToArray();
        }

        private static IHtmlFormElement? FormWithButton(IElement scope, string title) => scope.QuerySelector($"button[title='{title}']")?.Closest("form") as IHtmlFormElement;

        // The run whose report the page shows, by the number in its heading
        private static string ShownRunOf(IHtmlDocument page) => page.QuerySelector("#report-card .card-header .text-muted")!.TextContent.Trim();

        private static string WhereItLeads(HttpResponseMessage response)
        {
            response.StatusCode.Should().Be(HttpStatusCode.Redirect);
            return response.Headers.Location!.OriginalString;
        }

        [Test]
        public async Task WithoutRunsThePageSaysSo()
        {
            var page = await OpenPage("/Output");

            page.Body!.TextContent.Should().Contain("No runs yet.");
            RowsOf(page).Should().BeEmpty();
            page.QuerySelector("#report-card").Should().BeNull();
        }

        [Test]
        public async Task TheListShowsEachRunWithItsButton()
        {
            var hash = await Finished(Operation.Hash, "hashed");
            var verify = Running(Operation.Verify, "verified");

            var page = await OpenPage("/Output");

            RowsOf(page).Should().HaveCount(2);
            var hashCells = CellsOf(RowOf(page, hash.Run));
            (hashCells[0], hashCells[2], hashCells[3], hashCells[4]).Should().Be((hash.Run.Id.ToString(), "Hash", hash.Run.Folders[0], "Succeeded"));
            FormWithButton(RowOf(page, hash.Run), "Remove").Should().NotBeNull();
            var verifyCells = CellsOf(RowOf(page, verify.Run));
            (verifyCells[0], verifyCells[2], verifyCells[3], verifyCells[4]).Should().Be((verify.Run.Id.ToString(), "Verify", verify.Run.Folders[0], "Running"));
            FormWithButton(RowOf(page, verify.Run), "Stop").Should().NotBeNull();
        }

        [Test]
        public async Task StopAllShowsOnlyWhileARunIsGoing()
        {
            var running = Running(Operation.Hash, "going");

            var page = await OpenPage("/Output");
            FormWithButton(page.DocumentElement, "Stop all").Should().NotBeNull();
            FormWithButton(page.DocumentElement, "Remove all finished").Should().BeNull();

            await running.Release();
            page = await OpenPage("/Output");
            FormWithButton(page.DocumentElement, "Stop all").Should().BeNull();
            FormWithButton(page.DocumentElement, "Remove all finished").Should().NotBeNull();
        }

        [Test]
        public async Task ThePageShowsTheRunAskedForOrTheLatest()
        {
            var first = await Finished(Operation.Hash, "first");
            var latest = await Finished(Operation.Verify, "latest");

            ShownRunOf(await OpenPage($"/Output?id={first.Run.Id}")).Should().StartWith($"#{first.Run.Id},");
            ShownRunOf(await OpenPage("/Output")).Should().StartWith($"#{latest.Run.Id},");
            ShownRunOf(await OpenPage($"/Output?id={latest.Run.Id + 100}")).Should().StartWith($"#{latest.Run.Id},");
        }

        [Test]
        public async Task StopEndsTheRunWhichStaysOnTheList()
        {
            var running = Running(Operation.Hash, "stopped");
            var page = await OpenPage("/Output");

            using var response = await SendForm(FormWithButton(RowOf(page, running.Run), "Stop")!);

            WhereItLeads(response).Should().Be($"/Output?id={running.Run.Id}");
            await running.Ended();
            running.Run.Reporter.Result.Should().Be(RunResult.Stopped);
            CellsOf(RowOf(await OpenPage("/Output"), running.Run))[4].Should().Be("Stopped");
        }

        [Test]
        public async Task RemoveTakesTheRunOffTheListAndTheLastOneLeadsHome()
        {
            var first = await Finished(Operation.Hash, "removed-first");
            var last = await Finished(Operation.Verify, "removed-last");

            using (var response = await SendForm(FormWithButton(RowOf(await OpenPage("/Output"), first.Run), "Remove")!))
                WhereItLeads(response).Should().Be("/Output");
            RunsOfTheWeb.GetAll().Should().Equal(last.Run);

            using (var response = await SendForm(FormWithButton(RowOf(await OpenPage("/Output"), last.Run), "Remove")!))
                WhereItLeads(response).Should().Be("/");
            RunsOfTheWeb.GetAll().Should().BeEmpty();
        }

        [Test]
        public async Task StopAllStopsEveryRunAndKeepsTheRunShown()
        {
            var shown = Running(Operation.Hash, "all-first");
            var other = Running(Operation.Verify, "all-second");
            var page = await OpenPage($"/Output?id={shown.Run.Id}");

            using var response = await SendForm(FormWithButton(page.DocumentElement, "Stop all")!);

            WhereItLeads(response).Should().Be($"/Output?id={shown.Run.Id}");
            await shown.Ended();
            await other.Ended();
            shown.Run.Reporter.Result.Should().Be(RunResult.Stopped);
            other.Run.Reporter.Result.Should().Be(RunResult.Stopped);
            RunsOfTheWeb.GetAll().Should().HaveCount(2);
        }

        [Test]
        public async Task RemoveAllFinishedLeavesTheRunningOnes()
        {
            var finished = await Finished(Operation.Hash, "finished");
            var running = Running(Operation.Verify, "running");
            var page = await OpenPage($"/Output?id={running.Run.Id}");

            using (var response = await SendForm(FormWithButton(page.DocumentElement, "Remove all finished")!))
                WhereItLeads(response).Should().Be($"/Output?id={running.Run.Id}");
            RunsOfTheWeb.GetAll().Should().Equal(running.Run);

            // With none left, home
            await running.Release();
            using (var response = await SendForm(FormWithButton((await OpenPage("/Output")).DocumentElement, "Remove all finished")!))
                WhereItLeads(response).Should().Be("/");
            RunsOfTheWeb.GetAll().Should().BeEmpty();
        }

        // In yellow, in the list and in the report's banner
        [Test]
        public async Task ARunWithWarningsOnlySucceededWithWarnings()
        {
            var run = await new StandInRun(RunsOfTheWeb, Operation.Hash, NewFolder("warned"), reporter => reporter.Warning("A warning")).Release();

            var row = RowOf(await OpenPage("/Output"), run.Run);
            CellsOf(row)[4].Should().Be("Succeeded with warnings");
            row.QuerySelectorAll("td")[4].QuerySelector(".badge")!.ClassList.Should().Contain("text-bg-warning");
            var output = await OutputOf(run.Run);
            ((string)output["result"]!["label"]!, (string)output["result"]!["color"]!).Should().Be(("Succeeded with warnings", "warning"));
        }

        [Test]
        public async Task TheScriptGetsTheLinesItHasntGotTheProgressAndTheResult()
        {
            var run = new StandInRun(RunsOfTheWeb, Operation.Hash, NewFolder("report"), reporter =>
            {
                reporter.Info("The first line");
                reporter.Warning("A warning");
                reporter.Error("An error");
                reporter.Progress(2, 8);
            });

            var output = await OutputOf(run.Run);
            LinesOf(output).Should().Equal("The first line", "A warning", "An error");
            output["entries"]!.Select(entry => (string)entry["messageType"]!).Should().Equal("Info", "Warning", "Error");
            ((int)output["progress"]!["done"]!, (int)output["progress"]!["total"]!, (int)output["progress"]!["percent"]!).Should().Be((2, 8, 25));
            ((int)output["warnings"]!, (int)output["errors"]!).Should().Be((1, 1));
            ((bool)output["finished"]!).Should().BeFalse();
            ((string)output["result"]!["label"]!).Should().Be("Running");
            output["duration"]!.Type.Should().Be(Newtonsoft.Json.Linq.JTokenType.Null);

            // Only the lines from the one asked for, as the page has the ones before
            using (var response = await client.GetAsync($"/Output/Entries?id={run.Run.Id}&from=2"))
                LinesOf(Newtonsoft.Json.Linq.JObject.Parse(await response.Content.ReadAsStringAsync())).Should().Equal("An error");

            await run.Release();
            output = await OutputOf(run.Run);
            ((bool)output["finished"]!).Should().BeTrue();
            ((string)output["result"]!["label"]!).Should().Be("Finished with errors");
            output["progress"]!.Type.Should().Be(Newtonsoft.Json.Linq.JTokenType.Null);
            ((string)output["duration"]!).Should().NotBeNullOrEmpty();
        }

        [Test]
        public async Task TheScriptGetsAListOfNamesAsPairs()
        {
            // E.g. a rename's simulation, which the page shows as a table; the other lines have none
            var run = new StandInRun(RunsOfTheWeb, Operation.Rename, NewFolder("names"), reporter =>
            {
                reporter.Info("The first line");
                reporter.NameChanges([new NameChange("a.pri", "1.pri"), new NameChange(System.IO.Path.Combine("RAW", "a.cr3"), System.IO.Path.Combine("RAW", "1.cr3"))]);
            });

            var entries = (await OutputOf(run.Run))["entries"]!;
            entries.Select(entry => ((string)entry["entryType"]!, (string)entry["messageType"]!)).Should().Equal(("Message", "Info"), ("NameChanges", "Info"));
            entries[0]!["nameChanges"]!.Type.Should().Be(Newtonsoft.Json.Linq.JTokenType.Null);
            entries[1]!["nameChanges"]!.Select(change => ((string)change["from"]!, (string)change["to"]!))
                .Should().Equal(("a.pri", "1.pri"), (System.IO.Path.Combine("RAW", "a.cr3"), System.IO.Path.Combine("RAW", "1.cr3")));
            await run.Release();
        }

        [Test]
        public async Task TheScriptGetsNotFoundForARunThatIsntThere()
        {
            using var response = await client.GetAsync("/Output/Entries?id=12345&from=0");

            response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
    }
}
