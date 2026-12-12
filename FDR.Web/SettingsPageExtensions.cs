using FDR.Tools.Library;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FDR.Web
{
    public static class SettingsPageExtensions
    {
        // The configurations file's error among the page's errors, which is only shown: a run takes the page's settings, and a
        // save needs the configurations anyway
        public const string FileErrorKey = "ConfigurationsFile";

        // The configurations file's configurations, for a page's predefined configurations, or null when the file can't be used
        // (missing, invalid, or locked while it's saved): the page then says why among its errors, and offers only its default
        // configuration. A file with an error isn't replaced by its previous version on its own: the error says where that's
        // brought back.
        public static AppConfig? LoadSettings(this PageModel page, ConfigService configService)
        {
            try
            {
                return configService.Current;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                var note = ex is InvalidDataException ? configService.NoteOnPreviousVersion() : null;
                page.ModelState.AddModelError(FileErrorKey, note == null ? CantBeLoaded(ex) : $"{CantBeLoaded(ex)} {note}");
                return null;
            }
        }

        public static string CantBeLoaded(Exception error) => $"The predefined configurations can't be loaded: {error.Message}";

        // ModelState.IsValid without the configurations file's error
        public static bool FormIsValid(this PageModel page) =>
            page.ModelState.Where(entry => entry.Key != FileErrorKey).All(entry => entry.Value.ValidationState is ModelValidationState.Valid or ModelValidationState.Skipped);
    }
}
