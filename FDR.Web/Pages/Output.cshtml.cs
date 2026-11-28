using FDR.Tools.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using System.Text;

namespace FDR.Web.Pages
{
    public class OutputModel : PageModel
    {
        public Runs Runs { get; }

        // A copy of the run list, so the page can be drawn while other requests change the list
        public List<Run> RunList { get; set; } = new();

        [BindProperty(SupportsGet = true)]
        public int Id { get; set; }

        public string? Output { get; set; }

        // Whether the shown run is still running, so the page follows its output until it ends
        public bool IsRunning { get; set; }

        public OutputModel(Runs runs)
        {
            Runs = runs;
        }

        public void OnGet()
        {
            RunList = Runs.GetAll();

            // Without a valid id show the latest run
            var selected = RunList.Find(r => r.Id == Id) ?? RunList.LastOrDefault();
            Id = selected?.Id ?? 0;
            Output = selected == null ? null : ToText(selected);
            IsRunning = selected?.IsRunning ?? false;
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

        public IActionResult OnGetOutput()
        {
            var run = Runs.Get(Id);
            var output = run == null ? string.Empty : ToText(run);
            var running = run != null && run.IsRunning;
            return new JsonResult(new { output, running });
        }

        // Until the new Output page (step 5.4 of the configuration rework): the run's report as plain text, as FDR.exe printed it
        private static string ToText(Run run)
        {
            var report = run.Reporter.Read();
            var text = new StringBuilder();
            foreach (var entry in report.Entries)
            {
                if (entry.MessageType == MessageType.Verbose)
                {
                    if (run.ShowVerbose) text.Append("    ").Append(entry.Text).Append('\n');
                }
                else if (entry.StepTime != null)
                    text.Append(entry.Text).Append(" (").Append(entry.StepTime).Append(")\n");
                else
                    text.Append(entry.Text).Append('\n');
            }
            if (report.Percent != null) text.Append("    ").Append(report.Percent).Append("%\n");
            return text.ToString();
        }
    }
}
