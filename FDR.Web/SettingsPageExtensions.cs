using FDR.Tools.Library;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FDR.Web
{
    public static class SettingsPageExtensions
    {
        // The configurations file's configurations, for a page's predefined configurations, or null when the file can't be used
        // (missing, invalid, or locked while it's saved): the page then says why among its errors, and offers only its default
        // configuration
        public static AppConfig? LoadSettings(this PageModel page, ConfigService configService)
        {
            try
            {
                return configService.Current;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                page.ModelState.AddModelError(string.Empty, $"The predefined configurations can't be loaded: {ex.Message}");
                return null;
            }
        }
    }
}
