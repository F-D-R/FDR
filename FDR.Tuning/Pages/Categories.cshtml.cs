using System.Globalization;
using FDR.Tools.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FDR.Tuning.Pages
{
    public class CategoriesModel : PageModel
    {
        // The picture sizes most photos have; the rest are pictures cut by hand
        private const int MostPictureSizes = 20;

        private const string NotOpen = "This page isn't open any more: load it again.";

        private readonly TuningSettingsFile settingsFile;
        private readonly WorkFolder workFolder;
        private readonly CategoryWizard wizard;

        public CategoriesModel(TuningSettingsFile settingsFile, WorkFolder workFolder, CategoryWizard wizard)
        {
            this.settingsFile = settingsFile;
            this.workFolder = workFolder;
            this.wizard = wizard;
        }

        // Null until the user chose where the photos come from
        [BindProperty(SupportsGet = true)]
        public PhotoSource? Source { get; set; }

        [BindProperty(SupportsGet = true)]
        public string? Folder { get; set; }

        [BindProperty(SupportsGet = true)]
        public SampleCategory? MostlyShows { get; set; }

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

        public PhotoLibrary Library { get; private set; } = PhotoLibrary.None;

        public IReadOnlyList<LibraryCount> Cameras { get; private set; } = [];

        public IReadOnlyList<LibraryCount> Orientations { get; private set; } = [];

        public IReadOnlyList<LibraryCount> PictureSizes { get; private set; } = [];

        // The folders of photos and the ones above them, to find one by a part of its name
        public IReadOnlyList<string> Folders { get; private set; } = [];

        // The categories a sample folder is marked with in the settings
        public IReadOnlyList<SampleCategory> Marks { get; private set; } = [];

        // The source the page starts with
        public PhotoSource SourceShown => Source ?? (NotChecked > 0 ? PhotoSource.NotChecked : PhotoSource.Library);

        public CategoryPage? Photos { get; private set; }

        // Of samples with an answer, where the page is among them
        public string? Place { get; private set; }

        // How many samples each answer has, but Skip, to see what's missing
        public IReadOnlyDictionary<string, int> Counts { get; private set; } = new Dictionary<string, int>();

        private CategoryChoices Choices => Source switch
        {
            PhotoSource.Library => new CategoryChoices(PhotoSource.Library, Folder, MostlyShows, Camera, Orientation, PictureSize, IsTracked, Order, Step, null),
            _ => new CategoryChoices(Source!.Value, null, null, null, null, null, null, default, default, Source == PhotoSource.Checked ? Answer : null)
        };

        public void OnGet()
        {
            try
            {
                if (workFolder.Open() is not { } store) return;
                IsSetUp = true;
                var samples = store.Load();
                NotChecked = samples.Photos.Values.Count(photo => SampleCounts.IsToCheck(samples, photo));
                Checked = samples.Photos.Values.Count(photo => photo.Copy != null && samples.Categories.ContainsKey(photo.Id));
                Library = workFolder.OpenLibrary()!.Load().WithoutScans();
                Cameras = LibraryStatistics.ValuesOf(Library, LibraryProperty.Camera);
                Orientations = LibraryStatistics.ValuesOf(Library, LibraryProperty.Orientation);
                PictureSizes = LibraryStatistics.ValuesOf(Library, LibraryProperty.PictureSize).Take(MostPictureSizes).ToList();
                Folders = Library.Folders.Keys.Concat(Library.Folders.Keys.Select(AboveOf).OfType<string>().Distinct(PhotoLibrary.FolderComparer)).OrderDescending(StringComparer.Ordinal).ToList();
                Marks = settingsFile.Load().Settings.SampleFolders.SelectMany(folder => folder.Categories).Distinct().Order().ToList();
                Counts = SampleCounts.Of(samples).Categories.ToDictionary(count => count.Category!.Value.GetDisplayName(), count => count.All.Samples);
                if (Source != null && (Source != PhotoSource.Library || Library.Folders.Count > 0)) Photos = wizard.Open(Choices);
                if (Source == PhotoSource.Checked && Photos?.Photos.Count > 0)
                {
                    var (first, last, all) = wizard.PlaceOf(Photos);
                    Place = $"{IndexModel.NumberOf(first)}–{IndexModel.NumberOf(last)} of {IndexModel.NumberOf(all)}";
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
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
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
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
                    text = string.Join(" · ", new[] { photo.Taken?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? photo.Day?.ToString("O", CultureInfo.InvariantCulture), photo.Camera }.OfType<string>()),
                    file = $"{photo.Folder}/{photo.Name}",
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
            [nameof(MostlyShows)] = MostlyShows?.ToString(),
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

        private static string? AboveOf(string folder) => folder.LastIndexOf('/') is > 0 and var end ? folder[..end] : null;
    }
}
