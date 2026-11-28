using FDR.Tools.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FDR.Web
{
    public static class RunPageExtensions
    {
        // Starts the work as a run and shows its output. When another run works on one of the folders, the page is shown again
        // with that as the folder's error. The work gets the run's reporter and token; it must not use the page, which is gone
        // when the request ends, so the values it needs are copied into variables first.
        public static IActionResult StartRun(this PageModel page, Runs runs, Operation operation, IEnumerable<string> folders, bool showVerbose, Action<IReporter, CancellationToken> work)
        {
            try
            {
                var run = runs.Start(operation, folders, showVerbose, work);
                return page.RedirectToPage("./Output", new { id = run.Id });
            }
            catch (InvalidOperationException ex)
            {
                page.ModelState.AddModelError("Folder", ex.Message);
                return page.Page();
            }
        }
    }
}
