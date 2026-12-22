using FDR.Tools.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Newtonsoft.Json;

namespace FDR.Tuning.Pages
{
    // A sample folder's row as the page sends it, whose empty field comes as null
    public sealed class SampleFolderRow
    {
        public string? Folder { get; set; }

        public List<SampleCategory> Categories { get; set; } = [];
    }

    public class SettingsModel : PageModel
    {
        private readonly ConfigService configService;
        private readonly TuningSettingsFile settingsFile;

        public SettingsModel(ConfigService configService, TuningSettingsFile settingsFile)
        {
            this.configService = configService;
            this.settingsFile = settingsFile;
        }

        [BindProperty]
        public string? WorkFolder { get; set; }

        [BindProperty]
        public List<SampleFolderRow> SampleFolders { get; set; } = [];

        // As the page showed the settings, to tell whether another program changed them meanwhile
        [BindProperty]
        public string? Fingerprint { get; set; }

        public string? WorkFolderError { get; private set; }

        public IReadOnlyDictionary<int, string> SampleFolderErrors { get; private set; } = new Dictionary<int, string>();

        public bool Saved { get; private set; }

        // The settings the file has, as the page's script writes the fields', to tell whether anything is changed; null when they
        // can't be loaded
        public string? SavedValues { get; private set; }

        public string? ConfigurationsFilePath { get; private set; }

        public void OnGet() => ShowTheFiles();

        public IActionResult OnPost()
        {
            if (!ModelState.IsValid || Fingerprint == null)
            {
                ModelState.Clear();
                return NotSaved("Nothing was saved, as the page's changes couldn't be read.");
            }
            var settings = new TuningSettings()
            {
                WorkFolder = WorkFolder?.Trim() ?? "",
                SampleFolders = SampleFolders.Select(row => new SampleFolder() { Folder = row.Folder?.Trim() ?? "", Categories = row.Categories.Distinct().Order().ToList() }).ToList()
            };
            try
            {
                var (workFolderError, sampleFolderErrors) = TuningFolders.ErrorsOf(configService.Current, settings);
                if (workFolderError != null || sampleFolderErrors.Count > 0)
                {
                    // The page keeps what was entered
                    SavedValues = ValuesOf(settingsFile.Load().Settings);
                    ConfigurationsFilePath = configService.ConfigPath;
                    WorkFolderError = workFolderError;
                    SampleFolderErrors = sampleFolderErrors;
                    ModelState.AddModelError("", "Nothing was saved, as some of the folders can't be used.");
                    return Page();
                }
                if (!settingsFile.Save(settings, Fingerprint)) return NotSaved("Nothing was saved, as another program meanwhile changed the settings. The page shows them as they are now: make the changes again.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                return NotSaved($"Nothing was saved: {ex.Message}");
            }
            Saved = true;
            ShowTheFiles();
            return Page();
        }

        // What the folder in a field is on this computer, asked while it's typed
        public JsonResult OnGetWorkFolder(string? folder) => OnThisComputer(configurations => TuningFolders.WorkFolderOf(configurations, folder ?? ""));

        public JsonResult OnGetSampleFolder(string? folder) => OnThisComputer(configurations => TuningFolders.SampleFolderOf(configurations, folder ?? ""));

        // The folder picked in the folder selector, written with the variable whose folder holds it
        public ContentResult OnGetPicked(string folder, string? before)
        {
            try
            {
                return Content(configService.Current.FolderWrittenWithVariable(folder, before));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                return Content(folder);
            }
        }

        private JsonResult OnThisComputer(Func<AppConfig, FolderOnThisComputer> look)
        {
            try
            {
                return new JsonResult(look(configService.Current));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                return new JsonResult(new FolderOnThisComputer(null, ex.Message, null));
            }
        }

        private PageResult NotSaved(string error)
        {
            ModelState.AddModelError("", error);
            ShowTheFiles();
            return Page();
        }

        private void ShowTheFiles()
        {
            WorkFolder = null;
            SampleFolders = [];
            Fingerprint = null;
            try
            {
                var loaded = settingsFile.Load();
                WorkFolder = loaded.Settings.WorkFolder;
                SampleFolders = loaded.Settings.SampleFolders.Select(folder => new SampleFolderRow() { Folder = folder.Folder, Categories = folder.Categories }).ToList();
                Fingerprint = loaded.Fingerprint;
                SavedValues = ValuesOf(loaded.Settings);
                ConfigurationsFilePath = configService.ConfigPath;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                ModelState.AddModelError("", $"The settings can't be loaded: {ex.Message}");
            }
        }

        private static string ValuesOf(TuningSettings settings) => JsonConvert.SerializeObject(new
        {
            WorkFolder = settings.WorkFolder.Trim(),
            SampleFolders = settings.SampleFolders.Select(folder => new { Folder = folder.Folder.Trim(), Categories = folder.Categories.Distinct().Order().Select(category => category.ToString()) })
        });
    }
}
