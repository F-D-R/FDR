using System.Globalization;
using FDR.Tools.Library;
using FDR.Web.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FDR.Tuning.Pages
{
    public class IndexModel : PageModel
    {
        private readonly ConfigService configService;
        private readonly TuningSettingsFile settingsFile;
        private readonly WorkFolder workFolder;
        private readonly LibrarySource library;
        private readonly SampleTaker taker;

        public IndexModel(ConfigService configService, TuningSettingsFile settingsFile, WorkFolder workFolder, LibrarySource library, SampleTaker taker)
        {
            this.configService = configService;
            this.settingsFile = settingsFile;
            this.workFolder = workFolder;
            this.library = library;
            this.taker = taker;
        }

        public string? Error { get; private set; }

        // Null when no work folder is chosen
        public string? WorkFolderPath { get; private set; }

        public int UnreadableLines { get; private set; }

        public string? SamplesFilePath { get; private set; }

        public int SamplesMoved { get; private set; }

        public bool HasSamples { get; private set; }

        public SampleTotals? Totals { get; private set; }

        public SampleCounts? Counts { get; private set; }

        // By the lines of the keyword list, empty if it has none for animals
        public IReadOnlyList<AnimalKind> Kinds { get; private set; } = [];

        // The photos to check the model with, and their kinds
        public SampleCount? ForChecking { get; private set; }

        public IReadOnlyList<CheckedKind> CheckedKinds { get; private set; } = [];

        public GroupKeywords? GroupKeywords { get; private set; }

        // Why the library's photos can't be counted
        public string? LibraryError { get; private set; }

        // For the links to its page Pictures, null when it isn't running
        public string? WebAddress { get; private set; }

        // Where the web should be running, null if it is or there's nothing to link to
        public string? MissingWebAddress { get; private set; }

        public async Task OnGetAsync()
        {
            try
            {
                var store = workFolder.Open();
                if (store == null) return;
                WorkFolderPath = store.WorkFolderPath;
                SamplesFilePath = store.FilePath;
                var photos = LoadLibrary();
                SamplesMoved = library.SamplesMoved;
                var samples = store.Load();
                UnreadableLines = samples.UnreadableLines;
                HasSamples = samples.Photos.Count > 0;
                Totals = SampleTotals.Of(samples, FilesIn(store.CopiesFolderPath), FilesIn(store.PicturesFolderPath).Keys.ToHashSet());
                Counts = SampleCounts.Of(samples, photos);
                Kinds = AnimalKinds.CountIn(photos, CheckingSet.CanCheckWith(samples, photos));
                ForChecking = SampleCount.Of(new CheckingSet(samples).Photos);
                CheckedKinds = new CheckingChoice(samples, photos).Kinds();
                GroupKeywords = settingsFile.Load().Settings.GroupKeywords;
                if (LibraryError != null || Kinds.All(kind => !kind.IsMissingSome) && !Counts.Groups.SelectMany(group => group.Cameras.Take(Counts.Cameras.Count)).Any(camera => camera.Lying.IsFewWithMore || camera.Standing.IsFewWithMore)) return;
                var address = WebLink.AddressOf(configService);
                if (await WebLink.IsRunning(address)) WebAddress = address;
                else MissingWebAddress = address;
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                Error = ex.Message;
            }
        }

        public IActionResult OnPostDeleteTakenOut()
        {
            try
            {
                workFolder.Open()?.DeleteCopiesOfTakenOut();
                return RedirectToPage();
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                Error = ex.Message;
                return Page();
            }
        }

        // A few more photos to check the model with: the page asks again until it has them all
        public async Task<JsonResult> OnPostTakeForCheckingAsync()
        {
            try
            {
                var taken = await taker.TakeForChecking();
                var samples = workFolder.Open()!.Load();
                return new JsonResult(new { taken, photos = new CheckingSet(samples).Photos.Count, missing = new CheckingChoice(samples, library.Load() ?? PhotoLibrary.None).Kinds().Sum(kind => kind.CanChoose) });
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                return new JsonResult(new { error = ex.Message });
            }
        }

        // The samples are shown without it too, by the user's answers
        private PhotoLibrary LoadLibrary()
        {
            try
            {
                if (library.Load() is { } photos) return photos;
                LibraryError = "There's no photo library yet: make it in the web, on its page Library. Until then the samples are counted by your answers here.";
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                LibraryError = $"The photo library can't be read, so the samples are counted by your answers here: {ex.Message}";
            }
            return PhotoLibrary.None;
        }

        public static string NumberOf(long number) => number.ToString("N0", CultureInfo.InvariantCulture);

        public static string CountOf(int count, string name) => $"{NumberOf(count)} {name}{(count == 1 ? "" : "s")}";

        public static string TextOf(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        private static Dictionary<string, long> FilesIn(string folderPath) =>
            Directory.Exists(folderPath) ? new DirectoryInfo(folderPath).EnumerateFiles().ToDictionary(file => file.Name, file => file.Length) : [];
    }
}
