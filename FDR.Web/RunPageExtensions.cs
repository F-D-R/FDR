using FDR.Tools.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.RazorPages.Infrastructure;
using Microsoft.Extensions.Primitives;
using System.Globalization;

namespace FDR.Web
{
    public static class RunPageExtensions
    {
        // The commands whose page can be opened again as it was when it started a run (see FillInAsync)
        private static readonly Operation[] OpenedAgain = [Operation.Cleanup, Operation.Rename];

        // Starts the work as a run and shows its output. When another run works on one of the folders, the page is shown again
        // with that as the folder's error. The work gets the run's reporter and token; it must not use the page, which is gone
        // when the request ends, so the values it needs are copied into variables first.
        public static IActionResult StartRun(this PageModel page, Runs runs, Operation operation, IEnumerable<string> folders, Action<IReporter, CancellationToken> work)
        {
            // Without the page's security code, which is the browser's
            var sentForm = OpenedAgain.Contains(operation)
                ? page.Request.Form.Where(field => field.Key != "__RequestVerificationToken").ToDictionary(field => field.Key, field => field.Value.Select(value => value ?? "").ToArray())
                : null;
            try
            {
                var run = runs.Start(operation, folders, work, sentForm);
                return page.RedirectToPage("./Output", new { id = run.Id });
            }
            catch (InvalidOperationException ex)
            {
                page.ModelState.AddModelError("Folder", ex.Message);
                return page.Page();
            }
        }

        // Fills in the page as it was when it started the run its address names (?run=12), or returns false when that run isn't
        // there any more, or is another command's. The fields go onto the page's bound properties as a sent form's do, only
        // without errors, and are the request's form then, so the page is drawn as one shown again after a refused run.
        public static async Task<bool> FillInAsync(this PageModel page, Runs runs, Operation operation)
        {
            if (!int.TryParse(page.Request.Query["run"], out var id) || runs.Get(id) is not { SentForm: not null } run || run.Operation != operation) return false;

            page.Request.Form = new FormCollection(run.SentForm.ToDictionary(field => field.Key, field => new StringValues(field.Value)));
            var values = new FormValueProvider(BindingSource.Form, page.Request.Form, CultureInfo.CurrentCulture);
            var services = page.HttpContext.RequestServices;
            var binderFactory = services.GetRequiredService<IModelBinderFactory>();
            var parameterBinder = services.GetRequiredService<ParameterBinder>();
            foreach (var bound in page.PageContext.ActionDescriptor.BoundProperties.Cast<PageBoundPropertyDescriptor>())
            {
                // Without [BindProperty]'s own binding info, which refuses the fields on a page opened by its address
                var field = new ParameterDescriptor { Name = bound.Name, ParameterType = bound.ParameterType };
                var metadata = page.MetadataProvider.GetMetadataForProperty(page.GetType(), bound.Property.Name);
                var binder = binderFactory.CreateBinder(new ModelBinderFactoryContext { Metadata = metadata, CacheToken = metadata });
                var result = await parameterBinder.BindModelAsync(page.PageContext, binder, values, field, metadata, null);
                if (result.IsModelSet) bound.Property.SetValue(page, result.Model);
            }
            page.ModelState.Clear();
            return true;
        }
    }
}
