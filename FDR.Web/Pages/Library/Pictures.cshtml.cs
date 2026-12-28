using System.Globalization;
using FDR.Tools.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FDR.Web.Pages.Library
{
    public class PicturesModel : PageModel
    {
        // More would make the page slow. The largest folders have nearly as many.
        public const int MostListed = 6000;

        // What the page sends to be saved
        public sealed record Changes(IReadOnlyList<TextChange> Texts);

        // A picture as the page's script needs it
        public sealed record Row(string BaseName, string Time, string Folder, string? Photo, IReadOnlyDictionary<string, string> Texts);

        private readonly ConfigService configService;
        private readonly LibraryCache library;
        private readonly LibraryChanges changes;

        public PicturesModel(ConfigService configService, LibraryCache library, LibraryChanges changes)
        {
            this.configService = configService;
            this.library = library;
            this.changes = changes;
        }

        public string? Error { get; private set; }

        // Nothing can be saved then
        public bool IsBeingUpdated { get; private set; }

        [BindProperty(SupportsGet = true)]
        public bool NewestFirst { get; set; }

        // Null while the library is empty
        public LibraryFilters? Filters { get; private set; }

        public bool HasList => Error == null && Filters is { AreGiven: true };

        // The ones the filters find
        public int Found { get; private set; }

        // The first of them
        public IReadOnlyList<Row> Rows { get; private set; } = [];

        public IReadOnlyList<LibraryLanguage> Languages { get; private set; } = [];

        // The list for "Add keywords", each line followed by the ones below it
        public IReadOnlyList<KeywordLine> Keywords { get; private set; } = [];

        // Only for "More filters"
        public IReadOnlyDictionary<LibraryProperty, IReadOnlyList<LibraryCount>>? Choices { get; private set; }

        public void OnGet()
        {
            try
            {
                IsBeingUpdated = LibraryChanges.IsBeingUpdated(configService.LibraryPath);
                if (LoadWithFilters() is not { } pictures || !Filters!.AreGiven) return;
                var found = pictures.Find(Filters.Filter, NewestFirst);
                Found = found.Count;
                if (LibraryTexts.Read(configService.LibraryPath, found.Take(MostListed).Select(picture => picture.ID)) is not { } texts) return;
                Languages = texts.Languages;
                Keywords = LibraryKeywords.Read(configService.LibraryPath)?.Lines ?? [];
                var folders = JpgAndRawFolders.Of(configService.Current);
                Rows = texts.Pictures.Select(picture => new Row(picture.BaseName, picture.Captured?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "", TextOf(folders.PhotoFolderOf(picture.File.Folder), pictures.Roots.Count),
                    PhotoModel.AddressOf(Url, picture.File, false), picture.Texts)).ToList();
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                Error = ex.Message;
            }
        }

        // The lists of "More filters", when they're opened
        public IActionResult OnGetChoices()
        {
            try
            {
                if (LoadWithFilters() is not { } pictures) return NotFound();
                Choices = pictures.ChoicesOf(Filters!.Filter);
                return Partial("_LibraryChoices", this);
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                return StatusCode(StatusCodes.Status500InternalServerError);
            }
        }

        // The list again, as it may have been changed in another tab
        public IActionResult OnGetKeywords()
        {
            try
            {
                return new JsonResult(LibraryKeywords.Read(configService.LibraryPath)?.Lines ?? []);
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                return StatusCode(StatusCodes.Status500InternalServerError);
            }
        }

        // Answers with the texts that were changed elsewhere meanwhile, if nothing was saved because of them, or with the error
        public JsonResult OnPostSave([FromBody] Changes? sent)
        {
            if (sent?.Texts == null) return new JsonResult(new { error = "The page's changes couldn't be read." });
            try
            {
                return new JsonResult(new { conflicts = changes.SaveTexts(configService.LibraryPath, sent.Texts) });
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                return new JsonResult(new { error = ex.Message });
            }
        }

        // Null while there's nothing to filter
        private LibraryPictures? LoadWithFilters()
        {
            if (library.Load(configService.LibraryPath) is not { All.Count: > 0 } pictures) return null;
            Filters = new LibraryFilters("/Library/Pictures", Request.Query, pictures.Roots, nameof(NewestFirst)) { HasMore = true, AreAwaited = true };
            return pictures;
        }

        public string NumberOf(int number) => number.ToString("N0", CultureInfo.InvariantCulture);

        // The root only if there are more, or for the root itself
        private static string TextOf(PictureFolder folder, int roots) => folder.Path.Length == 0 ? folder.Root : roots > 1 ? $"{folder.Root}/{folder.Path}" : folder.Path;
    }
}
