using System.Globalization;
using FDR.Tools.Library;
using FDR.Web.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FDR.Tuning.Pages
{
    public class CategoriesModel : PageModel
    {
        private const string NotOpen = "This page isn't open any more: load it again.";

        private readonly WorkFolder workFolder;
        private readonly LibrarySource library;
        private readonly CategoryWizard wizard;

        public CategoriesModel(WorkFolder workFolder, LibrarySource library, CategoryWizard wizard)
        {
            this.workFolder = workFolder;
            this.library = library;
            this.wizard = wizard;
        }

        // Null until the user chose where the photos come from
        [BindProperty(SupportsGet = true)]
        public PhotoSource? Source { get; set; }

        [BindProperty(SupportsGet = true)]
        public string? Folder { get; set; }

        [BindProperty(SupportsGet = true)]
        public string? Camera { get; set; }

        [BindProperty(SupportsGet = true)]
        public string? Orientation { get; set; }

        [BindProperty(SupportsGet = true)]
        public string? PictureSize { get; set; }

        [BindProperty(SupportsGet = true)]
        public bool? IsTracked { get; set; }

        [BindProperty(SupportsGet = true)]
        public PhotoOrder Order { get; set; }

        [BindProperty(SupportsGet = true)]
        public PhotoStep Step { get; set; } = PhotoStep.OneMinute;

        [BindProperty(SupportsGet = true)]
        public CategoryAnswer? Answer { get; set; }

        public string? Error { get; private set; }

        // Whether a work folder is chosen
        public bool IsSetUp { get; private set; }

        public int NotChecked { get; private set; }

        public int Checked { get; private set; }

        // Null if there's no library yet
        public PhotoLibrary? Library { get; private set; }

        public IReadOnlyList<LibraryCount> Cameras { get; private set; } = [];

        public IReadOnlyList<LibraryCount> Orientations { get; private set; } = [];

        public IReadOnlyList<LibraryCount> PictureSizes { get; private set; } = [];

        // The folders of photos and the ones above them, to find one by a part of its name
        public IReadOnlyList<string> Folders { get; private set; } = [];

        // The same of the samples with an answer
        public IReadOnlyList<LibraryCount> SampleCameras { get; private set; } = [];

        public IReadOnlyList<LibraryCount> SampleOrientations { get; private set; } = [];

        public IReadOnlyList<LibraryCount> SamplePictureSizes { get; private set; } = [];

        public IReadOnlyList<string> SampleFolders { get; private set; } = [];

        // The source the page starts with
        public PhotoSource SourceShown => Source ?? (NotChecked > 0 ? PhotoSource.NotChecked : PhotoSource.Library);

        public CategoryPage? Photos { get; private set; }

        // Of samples with an answer, where the page is among them
        public string? Place { get; private set; }

        // How many samples each answer has, but Skip, to see what's missing
        public IReadOnlyDictionary<string, int> Counts { get; private set; } = new Dictionary<string, int>();

        private CategoryChoices Choices => Source switch
        {
            PhotoSource.Library => new CategoryChoices(PhotoSource.Library, Folder, Camera, Orientation, PictureSize, IsTracked, Order, Step, null),
            PhotoSource.Checked => new CategoryChoices(PhotoSource.Checked, Folder, Camera, Orientation, PictureSize, null, default, default, Answer),
            _ => new CategoryChoices(Source!.Value, null, null, null, null, null, default, default, null)
        };

        public void OnGet()
        {
            try
            {
                if (workFolder.Open() is not { } store) return;
                IsSetUp = true;
                // First, as the samples get their photos' new names with it
                var all = library.Load();
                var samples = store.Load();
                NotChecked = samples.Photos.Values.Count(photo => SampleCounts.IsToCheck(samples, photo));
                var answered = samples.Photos.Values.Where(photo => SampleCounts.IsAnswered(samples, photo)).ToList();
                Checked = answered.Count;
                SampleCameras = LibraryStatistics.CountsOf(answered.Select(photo => photo.Camera ?? LibraryStatistics.NotGiven));
                SampleOrientations = LibraryStatistics.CountsOf(answered.Select(photo => LibraryPhoto.OrientationOf(photo.Data?.Width, photo.Data?.Height, photo.Data?.Orientation)));
                SamplePictureSizes = LibraryStatistics.CountsOf(answered.Select(photo => LibraryStatistics.PictureSizeOf(photo.Data?.Width, photo.Data?.Height)));
                // Without the folder of the RAWs, as the library's are
                SampleFolders = WithTheOnesAbove(answered.Select(photo => photo.Folder).OfType<string>().Distinct().Select(folder => AboveOf(folder) is { } above && all?.Folders.ContainsKey(above) == true ? above : folder));
                Library = all?.WithRawAndJpg();
                var offered = Library ?? PhotoLibrary.None;
                Cameras = LibraryCounts.ValuesOf(offered, LibraryProperty.Camera);
                Orientations = LibraryCounts.ValuesOf(offered, LibraryProperty.Orientation);
                PictureSizes = LibraryCounts.ValuesOf(offered, LibraryProperty.PictureSize);
                Folders = WithTheOnesAbove(offered.Folders.Keys);
                Counts = SampleCounts.Of(samples).Categories.ToDictionary(count => count.Category!.Value.GetDisplayName(), count => count.All.Samples);
                if (Source != null && (Source != PhotoSource.Library || offered.Folders.Count > 0)) Photos = wizard.Open(Choices);
                if (Source == PhotoSource.Checked && Photos?.Photos.Count > 0)
                {
                    var (first, last, count) = wizard.PlaceOf(Photos);
                    Place = $"{IndexModel.NumberOf(first)}–{IndexModel.NumberOf(last)} of {IndexModel.NumberOf(count)}";
                }
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                Error = ex.Message;
            }
        }

        public async Task<IActionResult> OnPostNextAsync()
        {
            if (Source == null) return RedirectToPage();
            try
            {
                await wizard.GoOn(Choices);
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                // The page shows it
            }
            // At the photos, as only they matter from the second page on
            return RedirectToPage(null, null, ChoicesInTheAddress(), "Photos");
        }

        // What categories.js puts under a photo, when it's read
        public async Task<IActionResult> OnGetPhotoAsync(string photos, int place)
        {
            if (wizard.Find(photos, place) is not { } offered) return new JsonResult(new { error = NotOpen });
            try
            {
                if (await offered.Prepared is not { } photo) return new JsonResult(new { isMissing = true });
                return new JsonResult(new
                {
                    name = photo.Name,
                    taken = photo.Taken?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? photo.Day?.ToString("O", CultureInfo.InvariantCulture),
                    details = string.Join("\n", new[] { $"{photo.Folder}/{photo.Name}", photo.Camera }.OfType<string>()),
                    answer = offered.Answer?.ToString()
                });
            }
            catch (Exception ex) when (IsOfOnePhoto(ex))
            {
                return new JsonResult(new { error = ex is OperationCanceledException ? NotOpen : ex.Message });
            }
        }

        public async Task<IActionResult> OnGetPictureAsync(string photos, int place)
        {
            try
            {
                if (wizard.Find(photos, place) is not { } offered || await offered.Prepared is not { } photo) return NotFound();
                Response.Headers.CacheControl = "private, max-age=3600";
                return File(photo.Picture, "image/jpeg");
            }
            catch (Exception ex) when (IsOfOnePhoto(ex))
            {
                return NotFound();
            }
        }

        public async Task<IActionResult> OnPostAnswerAsync(string photos, int place, CategoryAnswer given)
        {
            if (!ModelState.IsValid || wizard.Find(photos, place) is not { } offered) return new JsonResult(new { error = NotOpen });
            try
            {
                await wizard.Answer(offered, given);
                return new JsonResult(new { answer = given.ToString() });
            }
            catch (Exception ex) when (IsOfOnePhoto(ex))
            {
                return new JsonResult(new { error = ex.Message });
            }
        }

        public Dictionary<string, string?> ChoicesInTheAddress() => new Dictionary<string, string?>()
        {
            [nameof(Source)] = Source?.ToString(),
            [nameof(Folder)] = Folder,
            [nameof(Camera)] = Camera,
            [nameof(Orientation)] = Orientation,
            [nameof(PictureSize)] = PictureSize,
            [nameof(IsTracked)] = IsTracked?.ToString(),
            [nameof(Order)] = Source == PhotoSource.Library ? Order.ToString() : null,
            [nameof(Step)] = Source == PhotoSource.Library ? Step.ToString() : null,
            [nameof(Answer)] = Answer?.ToString()
        }.Where(choice => !string.IsNullOrEmpty(choice.Value)).ToDictionary();

        // 1 to 9, and 0 for the last one
        public static int KeyOf(CategoryAnswer answer) => ((int)answer + 1) % 10;

        private static bool IsOfOnePhoto(Exception exception) => exception is IOException or UnauthorizedAccessException or InvalidDataException or OperationCanceledException;

        private static IReadOnlyList<string> WithTheOnesAbove(IEnumerable<string> folders)
        {
            var own = folders.ToList();
            return own.Concat(own.Select(AboveOf).OfType<string>()).Distinct(PhotoLibrary.FolderComparer).OrderDescending(StringComparer.Ordinal).ToList();
        }

        private static string? AboveOf(string folder) => folder.LastIndexOf('/') is > 0 and var end ? folder[..end] : null;
    }
}
