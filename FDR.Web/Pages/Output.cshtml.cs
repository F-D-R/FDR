using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using System.Diagnostics;
using System.Linq;

namespace FDR.Web.Pages
{
    public class OutputModel : PageModel
    {
        public Processes Processes { get; }

        // A copy of the process list, so the page can be drawn while other requests change the list
        public List<ProcessInfo> ProcessList { get; set; } = new();

        [BindProperty(SupportsGet = true)]
        public int Id { get; set; }

        public string? Output { get; set; }

        public ProcessInfo? SelectedProcess { get; set; }

        public OutputModel(Processes processes)
        {
            Processes = processes;
        }

        public void OnGet()
        {
            ProcessList = Processes.GetAll();

            // Without a valid id show the latest process
            SelectedProcess = ProcessList.Find(p => p.Id == Id) ?? ProcessList.LastOrDefault();
            Id = SelectedProcess?.Id ?? 0;
            Output = SelectedProcess?.GetOutput();
        }

        public IActionResult OnPostCancel(int id)
        {
            Console.WriteLine($"OutputModel.OnPostCancel(id={id})");
            var process = Processes.Get(id);
            if (process != null)
            {
                process.CancellationTokenSource?.Cancel();
                Processes.Remove(process);
            }
            return Processes.Count > 0 ? RedirectToPage("./Output") : RedirectToPage("./Index");
        }

        public IActionResult OnGetOutput()
        {
            var process = Processes.Get(Id);
            var output = process?.GetOutput() ?? string.Empty;
            var running = process != null && !process.Task.IsCompleted;
            return new JsonResult(new { output, running });
        }
    }
}
