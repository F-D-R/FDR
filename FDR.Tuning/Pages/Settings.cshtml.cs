using FDR.Tools.Library;
using FDR.Web.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Newtonsoft.Json;

namespace FDR.Tuning.Pages
{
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
        public string? AnimalKeyword { get; set; }

        [BindProperty]
        public string? PeopleKeyword { get; set; }

        // As the page showed the settings, to tell whether another program changed them meanwhile
        [BindProperty]
        public string? Fingerprint { get; set; }

        public string? WorkFolderError { get; private set; }

        public string? KeywordsError { get; private set; }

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
            var settings = new TuningSettings() { WorkFolder = WorkFolder?.Trim() ?? "", AnimalKeyword = AnimalKeyword?.Trim() ?? "", PeopleKeyword = PeopleKeyword?.Trim() ?? "" };
            try
            {
                WorkFolderError = TuningFolders.ErrorOf(configService.Current, settings.WorkFolder, LibraryReader.FoldersOf(configService.LibraryPath));
                KeywordsError = settings.GroupKeywords.Error;
                if (WorkFolderError != null || KeywordsError != null)
                {
                    // The page keeps what was entered
                    SavedValues = ValuesOf(settingsFile.Load().Settings);
                    ConfigurationsFilePath = configService.ConfigPath;
                    ModelState.AddModelError("", $"Nothing was saved, as {(WorkFolderError == null ? "the keywords" : KeywordsError == null ? "the work folder" : "the work folder and the keywords")} can't be used.");
                    return Page();
                }
                if (!settingsFile.Save(settings, Fingerprint)) return NotSaved("Nothing was saved, as another program meanwhile changed the settings. The page shows them as they are now: make the changes again.");
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                return NotSaved($"Nothing was saved: {ex.Message}");
            }
            Saved = true;
            ShowTheFiles();
            return Page();
        }

        // What the folder in the field is on this computer, asked while it's typed
        public JsonResult OnGetWorkFolder(string? folder)
        {
            try
            {
                return new JsonResult(TuningFolders.WorkFolderOf(configService.Current, folder ?? ""));
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                return new JsonResult(new FolderOnThisComputer(null, ex.Message, null));
            }
        }

        // The folder picked in the folder selector, written with the variable whose folder holds it
        public ContentResult OnGetPicked(string folder, string? before)
        {
            try
            {
                return Content(configService.Current.FolderWrittenWithVariable(folder, before));
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                return Content(folder);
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
            (WorkFolder, AnimalKeyword, PeopleKeyword) = (null, null, null);
            Fingerprint = null;
            try
            {
                var loaded = settingsFile.Load();
                (WorkFolder, AnimalKeyword, PeopleKeyword) = (loaded.Settings.WorkFolder, loaded.Settings.AnimalKeyword, loaded.Settings.PeopleKeyword);
                Fingerprint = loaded.Fingerprint;
                SavedValues = ValuesOf(loaded.Settings);
                ConfigurationsFilePath = configService.ConfigPath;
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                ModelState.AddModelError("", $"The settings can't be loaded: {ex.Message}");
            }
        }

        private static string ValuesOf(TuningSettings settings) => JsonConvert.SerializeObject(new { WorkFolder = settings.WorkFolder.Trim(), AnimalKeyword = settings.AnimalKeyword.Trim(), PeopleKeyword = settings.PeopleKeyword.Trim() });
    }
}
