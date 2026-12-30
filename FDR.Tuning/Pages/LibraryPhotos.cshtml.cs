using System.Globalization;
using FDR.Tools.Library;
using FDR.Web.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SixLabors.ImageSharp;

namespace FDR.Tuning.Pages
{
    // The library's photos with what the camera focused on and what the AI model finds there
    public class LibraryPhotosModel : PageModel
    {
        public const int PhotosOnAPage = 60;

        private readonly ConfigService configService;
        private readonly LibraryCache library;
        private readonly ModelSource model;
        private JpgAndRawFolders? folders;
        private int roots;

        public LibraryPhotosModel(ConfigService configService, LibraryCache library, ModelSource model)
        {
            this.configService = configService;
            this.library = library;
            this.model = model;
        }

        // Random if none is chosen, as the photos next to each other are mostly alike
        [BindProperty(SupportsGet = true)]
        public PictureOrder Order { get; set; } = PictureOrder.Random;

        // In the page's address, so the order is the same on every page
        [BindProperty(SupportsGet = true)]
        public int? RandomNumber { get; set; }

        // From 1
        [BindProperty(SupportsGet = true)]
        public int Number { get; set; } = 1;

        public string? Error { get; private set; }

        // Null while the library has nothing to look at
        public LibraryFilters? Filters { get; private set; }

        // The ones the filters find
        public int Found { get; private set; }

        public IReadOnlyList<PhotoToLookAt> Photos { get; private set; } = [];

        public PageLinks Links => new("/LibraryPhotos", Number, PageLinks.PagesOf(Found, PhotosOnAPage), AddressOf);

        public IActionResult OnGet()
        {
            try
            {
                if (LoadWithFilters() is not { } pictures) return Page();
                if (Order == PictureOrder.Random && RandomNumber == null) return RedirectToPage(Filters!.With(nameof(RandomNumber), Random.Shared.Next(1_000_000).ToString(CultureInfo.InvariantCulture)));
                var found = pictures.Find(Filters!.Filter, Order, RandomNumber ?? 0);
                Found = found.Count;
                Number = Math.Clamp(Number, 1, PageLinks.PagesOf(Found, PhotosOnAPage));
                Photos = PhotosToLookAt.Read(configService.LibraryPath, found.Skip((Number - 1) * PhotosOnAPage).Take(PhotosOnAPage).Select(picture => picture.ID).ToList());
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

        // Of one photo, or why there's nothing
        public async Task<JsonResult> OnGetFindingsAsync(long id, string name)
        {
            try
            {
                var photo = Tools.Library.LibraryPhoto.Find(configService.LibraryPath, configService.Current, id, name);
                return new JsonResult(await model.Look(session => PhotoFindings.Of(session, photo.Path), HttpContext.RequestAborted));
            }
            // The last one of a RAW whose picture is damaged
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings() || ex is ImageFormatException)
            {
                return new JsonResult(new { error = ex.Message });
            }
        }

        // Without the RAW folder
        public string FolderOf(PhotoToLookAt photo) => folders!.PhotoFolderOf(photo.Raw.Folder).TextAmong(roots);

        // In the same random order, while another filter makes a new one
        private Dictionary<string, string> AddressOf(int number)
        {
            var address = Filters!.With(nameof(Number), number > 1 ? number.ToString(CultureInfo.InvariantCulture) : null);
            if (RandomNumber is { } randomNumber) address[nameof(RandomNumber)] = randomNumber.ToString(CultureInfo.InvariantCulture);
            return address;
        }

        // Null while there's nothing to look at. A library of an earlier version is refused first, as reading it would bring it up to date.
        private LibraryPictures? LoadWithFilters()
        {
            LibraryReader.CheckVersion(configService.LibraryPath);
            if (library.Load(configService.LibraryPath) is not { } all) return null;
            var pictures = PhotosToLookAt.Among(all);
            if (pictures.All.Count == 0) return null;
            folders = JpgAndRawFolders.Of(configService.Current);
            roots = pictures.Roots.Count;
            Filters = new LibraryFilters("/LibraryPhotos", Request.Query, pictures.Roots, nameof(Order)) { HasMore = true };
            return pictures;
        }
    }
}
