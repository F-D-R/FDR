using System.Globalization;
using FDR.Tools.Library;
using FDR.Web.Shared;
using FDR.Web.Shared.Pages.Library;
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
        public sealed record Row(string BaseName, string Time, string Folder, string? Photo, int Files, int MissingFiles, IReadOnlyDictionary<string, string> Texts);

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
        public PictureOrder Order { get; set; }

        // In the page's address, so the order is the same after a reload
        [BindProperty(SupportsGet = true)]
        public int? RandomNumber { get; set; }

        // Null while the library is empty
        public LibraryFilters? Filters { get; private set; }

        public bool HasList => Error == null && Filters is { AreGiven: true };

        // The ones the filters find
        public int Found { get; private set; }

        // The first of them
        public IReadOnlyList<Row> Rows { get; private set; } = [];

        public TextEditing Editing { get; private set; } = new([], []);

        public IActionResult OnGet()
        {
            try
            {
                IsBeingUpdated = LibraryChanges.IsBeingUpdated(configService.LibraryPath);
                if (LoadWithFilters() is not { } pictures || !Filters!.AreGiven) return Page();
                if (Order == PictureOrder.Random && RandomNumber == null) return RedirectToPage(Filters.With(nameof(RandomNumber), Random.Shared.Next(1_000_000).ToString(CultureInfo.InvariantCulture)));
                var found = pictures.Find(Filters.Filter, Order, RandomNumber ?? 0);
                Found = found.Count;
                if (LibraryTexts.Read(configService.LibraryPath, found.Take(MostListed).Select(picture => picture.ID)) is not { } texts) return Page();
                Editing = new TextEditing(texts.Languages, LibraryKeywords.Read(configService.LibraryPath)?.Lines ?? []);
                var folders = JpgAndRawFolders.Of(configService.Current);
                Rows = texts.Pictures.Select(picture => new Row(picture.BaseName, picture.Captured?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "", folders.PhotoFolderOf(picture.File.Folder).TextAmong(pictures.Roots.Count),
                    PhotoModel.AddressOf(Url, picture.File, false), picture.Files, picture.MissingFiles, picture.Texts)).ToList();
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                Error = ex.Message;
            }
            return Page();
        }

        // The lists of "More filters", when they're opened
        public IActionResult OnGetChoices()
        {
            try
            {
                if (LoadWithFilters() is not { } pictures) return NotFound();
                Filters!.Choices = pictures.ChoicesOf(Filters.Filter);
                return Partial("_LibraryChoices", Filters);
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

        // What the info icon of a picture shows
        public IActionResult OnGetAttributes(string? name)
        {
            try
            {
                return PictureAttributes.Read(configService.LibraryPath, name ?? "") is { } attributes ? new JsonResult(attributes) : NotFound();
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
            Filters = new LibraryFilters("/Library/Pictures", Request.Query, pictures.Roots, nameof(Order)) { HasMore = true, AreAwaited = true };
            return pictures;
        }

        public string NumberOf(int number) => number.ToString("N0", CultureInfo.InvariantCulture);
    }
}
