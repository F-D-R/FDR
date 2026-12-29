using FDR.Tools.Library;
using FDR.Web.Shared;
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

        // The list as it's saved. The page itself shows why there's none.
        public IActionResult OnGetExport()
        {
            try
            {
                if (LibraryKeywords.Read(configService.LibraryPath) is { } keywords) return File(KeywordsWorkbook.ContentOf(keywords), KeywordsWorkbook.ContentType, KeywordsWorkbook.FileName);
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings()) { }
            return RedirectToPage();
        }

        // Answers with a workbook's lines, or with why it can't be read. Nothing is saved here: the page adds them to its own ones.
        public JsonResult OnPostImport(IFormFile? file)
        {
            if (file == null) return new JsonResult(new { error = "It couldn't be read." });
            try
            {
                if (LibraryKeywords.Read(configService.LibraryPath) is not { } keywords) return new JsonResult(new { error = "The library has no photos yet." });
                using var content = file.OpenReadStream();
                return new JsonResult(KeywordsWorkbook.Read(content, keywords.Languages));
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                return new JsonResult(new { error = ex.Message });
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
