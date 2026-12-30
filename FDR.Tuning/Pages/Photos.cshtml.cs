using System.Globalization;
using FDR.Tools.Library;
using FDR.Web.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SixLabors.ImageSharp;

namespace FDR.Tuning.Pages
{
    // The samples of a number on the Samples page, the ones to check the model with, or the ones taken out
    public class PhotosModel : PageModel
    {
        public const int PhotosOnAPage = 60;

        // The page asks for all it shows at once, and each takes the memory of a photo
        private static readonly SemaphoreSlim SmallPictures = new(4);

        private readonly WorkFolder workFolder;
        private readonly LibrarySource library;
        private readonly SampleTaker taker;

        public PhotosModel(WorkFolder workFolder, LibrarySource library, SampleTaker taker)
        {
            this.workFolder = workFolder;
            this.library = library;
            this.taker = taker;
        }

        [BindProperty(SupportsGet = true)]
        public PhotoGroup? Group { get; set; }

        [BindProperty(SupportsGet = true)]
        public string? Camera { get; set; }

        [BindProperty(SupportsGet = true)]
        public string? Orientation { get; set; }

        [BindProperty(SupportsGet = true)]
        public bool TakenOut { get; set; }

        [BindProperty(SupportsGet = true)]
        public bool ForChecking { get; set; }

        // From 1
        [BindProperty(SupportsGet = true)]
        public int Number { get; set; } = 1;

        // What the last + did
        [TempData]
        public string? Outcome { get; set; }

        [TempData]
        public bool IsOutcomeAnError { get; set; }

        public string? Error { get; private set; }

        public IReadOnlyList<SamplePhoto> Photos { get; private set; } = [];

        public SampleCount Count { get; private set; } = new(0, 0);

        public PageLinks Links => new("/Photos", Number, PageLinks.PagesOf(Count.Samples, PhotosOnAPage), AddressOf);

        // What they are, for the title
        public string Subject => TakenOut ? "Taken out" : ForChecking ? "To check the model with" : string.Join(", ", new[] { Group?.GetDisplayName() ?? "All", Camera, Orientation switch { LibraryStatistics.Portrait => "standing", LibraryStatistics.Landscape => "lying", _ => null } }.OfType<string>());

        private SampleChoice Choice => new(Group, Camera, Orientation);

        public void OnGet()
        {
            try
            {
                if (workFolder.Open() is not { } store) return;
                // First, as the samples get their photos' new names with it
                var photos = library.Load() ?? PhotoLibrary.None;
                var samples = store.Load();
                var groups = new SampleGroups(samples, photos);
                var all = TakenOut ? SampleChoice.TakenOutOf(samples) : ForChecking ? new CheckingSet(samples).Photos : Choice.Of(samples, groups);
                Count = SampleCount.Of(all) with { More = TakenOut || ForChecking || Group == null ? 0 : Choice.MoreOf(groups).Count };
                Number = Math.Clamp(Number, 1, Links.Pages);
                Photos = all.Skip((Number - 1) * PhotosOnAPage).Take(PhotosOnAPage).ToList();
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                Error = ex.Message;
            }
        }

        // The new ones are the first on the page then
        public async Task<IActionResult> OnPostTakeAsync()
        {
            try
            {
                var taken = await taker.Take(Choice);
                Outcome = taken == 0 ? "The library has no more photos of this kind that aren't samples already." : $"Took {IndexModel.CountOf(taken, "more photo")}: {(taken == 1 ? "it's the first one" : "they're the first ones")} here.";
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                Outcome = $"Not all could be taken: {ex.Message}";
                IsOutcomeAnError = true;
            }
            return RedirectToPage(AddressOf(1));
        }

        public IActionResult OnPostTakeOut(string id) => Save(samples => new CategoryGiven(id, CategoryAnswer.Skip, SampleStore.Now), id);

        public IActionResult OnPostPutBack(string id) => Save(samples => samples.PutBack(id), id);

        public async Task<IActionResult> OnGetPictureAsync(string id, bool small)
        {
            Response.Headers.CacheControl = "no-store";
            if (small) await SmallPictures.WaitAsync(HttpContext.RequestAborted);
            try
            {
                if (workFolder.Open() is not { } store || store.Load().Photos.GetValueOrDefault(id) is not { Copy: not null } photo) return Problem(StatusCodes.Status404NotFound, "Its copy was deleted");
                var picture = PhotoPicture.Of(photo, store.CopyPathOf(photo)!, small);
                Response.Headers.CacheControl = "private, max-age=86400";
                return File(picture, "image/jpeg");
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings() || ex is ImageFormatException)
            {
                return Problem(StatusCodes.Status500InternalServerError, $"It can't be shown: {ex.Message}");
            }
            finally
            {
                if (small) SmallPictures.Release();
            }
        }

        public Dictionary<string, string> AddressOf(int number) => new Dictionary<string, string?>()
        {
            [nameof(Group)] = Group?.ToString(),
            [nameof(Camera)] = Camera,
            [nameof(Orientation)] = Orientation,
            [nameof(TakenOut)] = TakenOut ? "true" : null,
            [nameof(ForChecking)] = ForChecking ? "true" : null,
            [nameof(Number)] = number > 1 ? number.ToString(CultureInfo.InvariantCulture) : null
        }.Where(part => part.Value != null).ToDictionary(part => part.Key, part => part.Value!);

        private ContentResult Problem(int status, string text)
        {
            var result = Content(text);
            result.StatusCode = status;
            return result;
        }

        private JsonResult Save(Func<Samples, CategoryGiven> given, string id)
        {
            try
            {
                if (workFolder.Open() is not { } store || !store.Load().Photos.ContainsKey(id)) return new JsonResult(new { error = "It isn't a sample any more: reload the page." });
                store.Add(given(store.Load()));
                return new JsonResult(new { isTakenOut = store.Load().IsSkipped(id) });
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                return new JsonResult(new { error = ex.Message });
            }
        }
    }
}
