using FDR.Tools.Library;
using FDR.Web.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FDR.Web.Pages.Library
{
    public class LanguagesModel : PageModel
    {
        // What the page sends: the languages as they were when it was opened, and as they are on it
        public sealed record Changes(IReadOnlyList<LibraryLanguage> Loaded, IReadOnlyList<LibraryLanguage> Languages);

        private readonly ConfigService configService;
        private readonly LibraryChanges changes;

        public LanguagesModel(ConfigService configService, LibraryChanges changes)
        {
            this.configService = configService;
            this.changes = changes;
        }

        public string? Error { get; private set; }

        // Null while there's no library
        public IReadOnlyList<LibraryLanguage>? Languages { get; private set; }

        // Nothing can be saved then
        public bool IsBeingUpdated { get; private set; }

        public void OnGet()
        {
            try
            {
                IsBeingUpdated = LibraryChanges.IsBeingUpdated(configService.LibraryPath);
                Languages = LibraryLanguage.Read(configService.LibraryPath);
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                Error = ex.Message;
            }
        }

        // Answers with what they're now, or with the error, which the page shows with the user's changes kept
        public JsonResult OnPostSave([FromBody] Changes? sent)
        {
            if (sent?.Loaded == null || sent.Languages == null) return new JsonResult(new { error = "The page's changes couldn't be read." });
            try
            {
                changes.SaveLanguages(configService.LibraryPath, sent.Loaded, sent.Languages);
                return new JsonResult(new { languages = LibraryLanguage.Read(configService.LibraryPath) });
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                return new JsonResult(new { error = ex.Message });
            }
        }
    }
}
