using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using System.Diagnostics;
using System.Linq;

namespace FDR.Web.Pages
{
    public class OutputModel : PageModel
    {
        public Processes Processes { get; }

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
            // Without a valid id show the latest process
            SelectedProcess = Processes.FirstOrDefault(p => p.Id == Id) ?? Processes.LastOrDefault();
            Id = SelectedProcess?.Id ?? 0;
            Output = SelectedProcess?.Output.ToString();
        }

        public IActionResult OnPostCancel(int id)
        {
            Console.WriteLine($"OutputModel.OnPostCancel(id={id})");
            var process = Processes.FirstOrDefault(p => p.Id == id);
            if (process != null)
            {
                process.CancellationTokenSource?.Cancel();
                Processes.Remove(process);
            }
            return Processes.Count > 0 ? RedirectToPage("./Output") : RedirectToPage("./Index");
        }

        public IActionResult OnGetOutput()
        {
            var process = Processes.FirstOrDefault(p => p.Id == Id);
            var output = process?.Output.ToString() ?? string.Empty;
            var running = process != null && !process.Task.IsCompleted;
            return new JsonResult(new { output, running });
        }
    }
}
