using FDR.Tools.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FDR.Web.Pages.Library
{
    public class KeywordsModel : PageModel
    {
        // What the page sends: the lines as they were when it was opened, and as they are on it
        public sealed record Changes(IReadOnlyList<KeywordLine> Loaded, IReadOnlyList<KeywordLine> Lines);

        private readonly ConfigService configService;
        private readonly LibraryChanges changes;

        public KeywordsModel(ConfigService configService, LibraryChanges changes)
        {
            this.configService = configService;
            this.changes = changes;
        }

        public string? Error { get; private set; }

        // Null while there's no library
        public LibraryKeywords? Keywords { get; private set; }

        // Nothing can be saved then
        public bool IsBeingUpdated { get; private set; }

        public void OnGet()
        {
            try
            {
                IsBeingUpdated = LibraryChanges.IsBeingUpdated(configService.LibraryPath);
                Keywords = LibraryKeywords.Read(configService.LibraryPath);
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                Error = ex.Message;
            }
        }

        // Answers with the lines as they're now, or with the error, which the page shows with the user's changes kept
        public JsonResult OnPostSave([FromBody] Changes? sent)
        {
            if (sent?.Loaded == null || sent.Lines == null) return new JsonResult(new { error = "The page's changes couldn't be read." });
            try
            {
                changes.SaveKeywords(configService.LibraryPath, sent.Loaded, sent.Lines);
                return new JsonResult(new { lines = LibraryKeywords.Read(configService.LibraryPath)?.Lines });
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                return new JsonResult(new { error = ex.Message });
            }
        }
    }
}
