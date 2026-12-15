using FDR.Tools.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FDR.Web.Pages
{
    public class OutputModel : PageModel
    {
        public Runs Runs { get; }

        // A copy of the run list, so the page can be drawn while other requests change the list
        public List<Run> RunList { get; set; } = new();

        [BindProperty(SupportsGet = true)]
        public int Id { get; set; }

        // The run whose report is shown
        public Run? Selected { get; set; }

        public OutputModel(Runs runs)
        {
            Runs = runs;
        }

        // How a result looks: its label, its Bootstrap colour and its Font Awesome icon, the same in the list and in the banner
        public static (string Label, string Color, string Icon) Look(RunResult result)
        {
            return result switch
            {
                RunResult.Succeeded => ("Succeeded", "success", "fa-circle-check"),
                RunResult.SucceededWithWarnings => ("Succeeded with warnings", "warning", "fa-triangle-exclamation"),
                RunResult.Stopped => ("Stopped", "warning", "fa-circle-stop"),
                RunResult.FinishedWithErrors => ("Finished with errors", "danger", "fa-circle-xmark"),
                RunResult.Failed => ("Failed", "danger", "fa-circle-xmark"),
                _ => ("Running", "secondary", "fa-spinner fa-spin")
            };
        }

        public void OnGet()
        {
            RunList = Runs.GetAll();

            // Without a valid id show the latest run
            Selected = RunList.Find(r => r.Id == Id) ?? RunList.LastOrDefault();
            Id = Selected?.Id ?? 0;
        }

        // A running run finishes the files in progress and stays on the list with what it did so far
        public IActionResult OnPostStop(int id)
        {
            Runs.Get(id)?.Stop();
            return RedirectToPage("./Output", new { id });
        }

        public IActionResult OnPostRemove(int id)
        {
            Runs.Remove(id);
            return Runs.GetAll().Count > 0 ? RedirectToPage("./Output") : RedirectToPage("./Index");
        }

        // Every running run finishes the files in progress and stays on the list; new runs can start afterwards.
        // The page keeps showing the run it showed (Id).
        public IActionResult OnPostStopAll()
        {
            Runs.StopAll();
            return RedirectToPage("./Output", new { id = Id });
        }

        // The finished runs go, the running ones stay; the page keeps showing its run if that's still there
        public IActionResult OnPostRemoveAll()
        {
            Runs.RemoveAllFinished();
            return Runs.GetAll().Count > 0 ? RedirectToPage("./Output", new { id = Id }) : RedirectToPage("./Index");
        }

        // The lines of the run's report from the given index on, with the progress and, once it has finished, the result.
        // The page asks for the lines it doesn't have yet, so a long report isn't sent again and again.
        public IActionResult OnGetEntries(int id, int from)
        {
            var run = Runs.Get(id);
            if (run == null) return NotFound();

            var report = run.Reporter.Read(from);
            var look = Look(report.Result);
            return new JsonResult(new
            {
                entries = report.Entries.Select(e => new
                {
                    e.Index,
                    entryType = e.EntryType.ToString(),
                    messageType = e.MessageType.ToString(),
                    e.Text,
                    e.StepStartIndex,
                    e.Duration,
                    nameChanges = e.NameChanges?.Select(change => new { change.From, change.To })
                }),
                progress = report.Progress == null ? null : new
                {
                    report.Progress.Done,
                    report.Progress.Total,
                    report.Progress.Percent,
                    elapsed = Common.GetTimeString(report.Progress.Elapsed),
                    remaining = report.Progress.Remaining == null ? null : Common.GetTimeString(report.Progress.Remaining.Value)
                },
                report.Warnings,
                report.Errors,
                finished = report.Result != RunResult.Running,
                result = new { look.Label, look.Color, look.Icon },
                duration = run.Duration == null ? null : Common.GetTimeString(run.Duration.Value)
            });
        }
    }
}
