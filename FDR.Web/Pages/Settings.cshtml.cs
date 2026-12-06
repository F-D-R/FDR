using FDR.Tools.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Newtonsoft.Json;

namespace FDR.Web.Pages
{
    // A tab of configurations: its title, its section in the configurations file, its type for the texts (e.g. "rename"), and
    // the title and the text of a second column, which shows what the page's dropdown shows next to a name
    public sealed record ConfigTab(string Title, string Section, string TypeName, string? SecondColumnTitle = null, Func<ConfigPartBase, string?>? SecondColumnOf = null);

    // The settings on tabs: General, then one per type of configuration, where they're duplicated and deleted. The changes stay
    // on the page until Save writes them all at once, or Cancel drops them. General's configurations file is appsettings.json's
    // setting, the web address is the configurations file's.
    public class SettingsModel : PageModel
    {
        private readonly ConfigService ConfigService;
        private readonly IConfiguration Configuration;

        public SettingsModel(ConfigService configService, IConfiguration configuration)
        {
            ConfigService = configService;
            Configuration = configuration;
        }

        // In the menu's order
        public static readonly IReadOnlyList<ConfigTab> ConfigTabs =
        [
            new("Import", nameof(AppConfig.ImportConfigs), "import", "Name", entry => ((ImportConfig)entry).Name),
            new("Convert", nameof(AppConfig.ConvertConfigs), "convert", "Filename pattern", entry => ((ConvertConfig)entry).FilenamePattern),
            new("Rename", nameof(AppConfig.RenameConfigs), "rename", "Filename pattern", entry => ((RenameConfig)entry).FilenamePattern),
            new("Resize", nameof(AppConfig.ResizeConfigs), "resize", "Size", entry => ResizeModel.SizeOf((ResizeConfig)entry)),
        ];

        public const string GeneralTab = "general";

        public AppConfig? AppConfig { get; set; }

        [BindProperty(SupportsGet = true)]
        public string? Tab { get; set; }

        public string ActiveTab => ConfigTabs.Any(tab => tab.TypeName == Tab) ? Tab! : GeneralTab;

        // What the page changed, as PageChanges' JSON
        [BindProperty]
        public string? Changes { get; set; }

        public bool Saved { get; private set; }

        // What the save did beside saving, e.g. where the configurations are now
        public List<string> SavedNotes { get; } = [];

        // The configurations file has an error, not a newer version's format: its previous version, if there's one, is shown
        // with it, and brought back only here (the user's call)
        public bool FileHasError { get; private set; }

        public PreviousVersion? PreviousVersion { get; private set; }

        // As the page showed them, to tell whether another program changed the files meanwhile
        [BindProperty]
        public string? PreviousFileFingerprint { get; set; }

        [BindProperty]
        public string? PreviousFingerprint { get; set; }

        public string? BroughtBackNote { get; private set; }

        // As written in appsettings.json, and as it was when the page was shown, to tell whether another program changed it
        [BindProperty]
        public string? FileSetting { get; set; }

        [BindProperty]
        public string? LoadedFileSetting { get; set; }

        // Null when appsettings.json can't be read, whose error the page shows
        public string? FilePath { get; private set; }

        public bool FileSettingCanBeChanged { get; private set; }

        // The configurations file's own, empty for the one in appsettings.json or ASP.NET Core's
        [BindProperty]
        public string? WebAddress { get; set; }

        [BindProperty]
        public string? LoadedWebAddress { get; set; }

        public bool WebAddressCanBeChanged { get; private set; }

        public string DefaultWebAddress { get; private set; } = WebStart.DefaultAddress;

        // As the web took them when it started: the configurations file's Kestrel endpoints, else ASP.NET Core's default
        public IReadOnlyList<string> RunningWebAddresses
        {
            get
            {
                var addresses = Configuration.GetSection("Kestrel:Endpoints").GetChildren().Select(endpoint => endpoint["Url"]).OfType<string>().ToList();
                if (addresses.Count == 0 && Configuration["urls"] is string urls) addresses = urls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
                return addresses.Count > 0 ? addresses : [WebStart.DefaultAddress];
            }
        }

        public string? GivenFilePath => ConfigService.GivenFilePath;

        // A -configfile, or the setting's file when it was first needed, e.g. before another program changed the setting
        public string? PathInUse
        {
            get
            {
                try
                {
                    return ConfigService.ConfigPath;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
                {
                    return null;
                }
            }
        }

        // The settings as they are in the files now; their errors are shown with the configurations'
        private void LoadGeneral()
        {
            foreach (var field in new[] { nameof(FileSetting), nameof(LoadedFileSetting), nameof(WebAddress), nameof(LoadedWebAddress) }) ModelState.Remove(field);
            FilePath = null;
            FileSettingCanBeChanged = false;
            try
            {
                FileSetting = LoadedFileSetting = ConfigService.FileSettingValue ?? "";
                FileSettingCanBeChanged = true;
                FilePath = ConfigService.PathOfSetting(FileSetting);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is ArgumentException)
            {
                // A folder in the setting can be changed, with its error on the page
            }
            try
            {
                DefaultWebAddress = ConfigService.DefaultWebAddress;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
            }
            WebAddressCanBeChanged = false;
            WebAddress = LoadedWebAddress = "";
            if (AppConfig == null) return;
            try
            {
                WebAddress = LoadedWebAddress = ConfigService.WebAddress ?? "";
                WebAddressCanBeChanged = true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
            }
        }

        private static string Normalized(string? text) => text?.Trim() ?? "";

        private static string? NullIfEmpty(string? text) => Normalized(text) is { Length: > 0 } trimmed ? trimmed : null;

        // The checks the page shows while the fields are typed in
        public JsonResult OnGetFilePlace(string? setting)
        {
            try
            {
                var path = ConfigService.PathOfSetting(Normalized(setting));
                return new JsonResult(new { Path = path, Exists = System.IO.File.Exists(path), Error = (string?)null });
            }
            catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is NotSupportedException || ex is System.Security.SecurityException)
            {
                return new JsonResult(new { Path = (string?)null, Exists = false, Error = (string?)ex.Message });
            }
        }

        public JsonResult OnGetWebAddress(string? address)
        {
            return new JsonResult(new { Error = WebAddressSetting.ErrorOf(address), Reachable = WebAddressSetting.IsReachableFromOtherComputers(address) });
        }

        public static IReadOnlyDictionary<string, ConfigPartBase> EntriesOf(AppConfig appConfig, string section)
        {
            return section switch
            {
                nameof(AppConfig.ImportConfigs) => appConfig.ImportConfigs.ToDictionary(entry => entry.Key, entry => (ConfigPartBase)entry.Value),
                nameof(AppConfig.ConvertConfigs) => appConfig.ConvertConfigs.ToDictionary(entry => entry.Key, entry => (ConfigPartBase)entry.Value),
                nameof(AppConfig.RenameConfigs) => appConfig.RenameConfigs.ToDictionary(entry => entry.Key, entry => (ConfigPartBase)entry.Value),
                nameof(AppConfig.ResizeConfigs) => appConfig.ResizeConfigs.ToDictionary(entry => entry.Key, entry => (ConfigPartBase)entry.Value),
                _ => throw new ArgumentException($"{section} isn't a section of configurations.", nameof(section))
            };
        }

        // E.g. "2 import and 1 rename configurations"
        public static string ContentsOf(AppConfig configurations)
        {
            var counts = ConfigTabs.Select(tab => (Count: EntriesOf(configurations, tab.Section).Count, tab.TypeName)).Where(entry => entry.Count > 0).ToList();
            if (counts.Count == 0) return "no configurations";
            var texts = counts.Select(entry => $"{entry.Count} {entry.TypeName}").ToList();
            var list = texts.Count == 1 ? texts[0] : $"{string.Join(", ", texts.Take(texts.Count - 1))} and {texts[^1]}";
            return $"{list} {(counts.Sum(entry => entry.Count) == 1 ? "configuration" : "configurations")}";
        }

        // As the other pages load them, but a file with an error gets its previous version offered instead of the note on it
        private void LoadConfigurations()
        {
            FileHasError = false;
            PreviousVersion = null;
            try
            {
                AppConfig = ConfigService.Current;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                AppConfig = null;
                ModelState.AddModelError(string.Empty, SettingsPageExtensions.CantBeLoaded(ex));

                // Not for appsettings.json's error, when there's no configurations file to speak of
                if (ex is not InvalidDataException || FDR.Tools.Library.AppConfig.IsNewerFormat(ex) || PathInUse == null) return;
                FileHasError = true;
                try
                {
                    PreviousVersion = ConfigService.FindPreviousVersion();
                }
                catch (Exception findError) when (findError is IOException || findError is UnauthorizedAccessException || findError is InvalidDataException)
                {
                }
            }
        }

        public void OnGet()
        {
            LoadConfigurations();
            LoadGeneral();
        }

        public IActionResult OnPostBringBack()
        {
            PreviousVersion? previous;
            ConfigSaveResult result;
            try
            {
                previous = ConfigService.FindPreviousVersion();
                result = previous == null || PreviousFileFingerprint == null || PreviousFingerprint == null ? ConfigSaveResult.ChangedMeanwhile : ConfigService.BringBackPreviousVersion(PreviousFileFingerprint, PreviousFingerprint);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                return NotSaved($"The previous version couldn't be brought back: {ex.Message}");
            }
            if (result == ConfigSaveResult.ChangedMeanwhile) return NotSaved("Nothing was brought back, as another program meanwhile changed the configurations file or its previous version. The page shows them as they are now.");
            BroughtBackNote = $"Brought back the previous version, from {previous!.SavedTimeText}. The file that had the error is kept as {previous.Path}, until the next save replaces it.";
            return ShowAsSaved();
        }

        public IActionResult OnPostSave()
        {
            // Its error is shown once, with the page as saved
            try
            {
                AppConfig = ConfigService.Current;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                AppConfig = null;
            }
            var fileSetting = Normalized(FileSetting);
            var fileSettingChanged = fileSetting != Normalized(LoadedFileSetting);
            var webAddress = Normalized(WebAddress);
            var webAddressChanged = webAddress != Normalized(LoadedWebAddress);
            PageChanges? changes = null;
            try
            {
                changes = JsonConvert.DeserializeObject<PageChanges>(Changes ?? "");
            }
            catch (JsonException)
            {
            }

            // Without the configurations only the configurations file can be changed, e.g. to one that can be loaded. Other
            // changes were made while they loaded, and they're saved together or not at all.
            if (AppConfig == null)
            {
                if (webAddressChanged || changes?.Deletes.Count > 0 || changes?.Duplicates.Count > 0) return NotSaved("Nothing was saved, as the configurations can't be loaded any more.");
                if (!fileSettingChanged) return ShowAsSaved();
                var error = FileSettingError(fileSetting);
                return error != null ? NotSaved(error) : SaveFileSetting(fileSetting);
            }

            if (changes == null || changes.Deletes.Concat(changes.Duplicates).Any(change => TabOf(change.Section) == null || change.Name == null || change.Fingerprint == null))
                return NotSaved("Nothing was saved, as the page's changes couldn't be read.");

            var saving = changes.Deletes.Select(delete => new ConfigChange(delete.Section!, delete.Name!, null, delete.Fingerprint)).ToList();
            var meanwhile = new List<string>();
            var newNames = new List<(string Section, string Name)>();
            var importNames = AppConfig.ImportConfigs.Values.Select(import => import.Name).ToList();
            foreach (var duplicate in changes.Duplicates)
            {
                var tab = TabOf(duplicate.Section)!;
                var entries = EntriesOf(AppConfig, tab.Section);
                var newName = duplicate.NewName?.Trim();
                if (string.IsNullOrEmpty(newName) || newName.Contains('|') || newNames.Contains((tab.Section, newName), SameName))
                    return NotSaved($"Nothing was saved, as a copy of the {tab.TypeName} configuration \"{duplicate.Name}\" had no name it could get.");
                if (entries.Keys.Any(name => string.Equals(name, newName, StringComparison.OrdinalIgnoreCase)))
                {
                    meanwhile.Add($"took the name \"{newName}\" for a {tab.TypeName} configuration");
                    continue;
                }
                newNames.Add((tab.Section, newName));
                if (!entries.TryGetValue(duplicate.Name!, out var source))
                {
                    meanwhile.Add($"deleted the {tab.TypeName} configuration \"{duplicate.Name}\"");
                    continue;
                }
                if (ConfigService.Fingerprint(source) != duplicate.Fingerprint)
                {
                    meanwhile.Add($"changed the {tab.TypeName} configuration \"{duplicate.Name}\"");
                    continue;
                }

                // Through its JSON, which keeps the settings a newer version wrote
                var copy = (ConfigPartBase)JsonConvert.DeserializeObject(JsonConvert.SerializeObject(source), source.GetType())!;
                if (copy is ImportConfig import)
                {
                    import.Name = ImportModel.NameOfCopy(import.Name, importNames);
                    importNames.Add(import.Name);
                }
                saving.Add(new ConfigChange(tab.Section, newName, copy, null));
            }
            if (webAddressChanged && WebAddressSetting.ErrorOf(webAddress) is string addressError) return NotSaved($"Nothing was saved. {addressError}");
            if (fileSettingChanged)
            {
                var error = FileSettingError(fileSetting);
                if (error != null) return NotSaved(error);
            }
            if (meanwhile.Count > 0) return NotSavedMeanwhile(meanwhile);
            if (saving.Count == 0 && !webAddressChanged && !fileSettingChanged) return ShowAsSaved();

            if (saving.Count > 0 || webAddressChanged)
            {
                ConfigSaveOutcome outcome;
                try
                {
                    outcome = ConfigService.Save(saving, webAddressChanged ? new WebAddressChange(webAddress, NullIfEmpty(LoadedWebAddress)) : null);
                }
                catch (InvalidOperationException ex)
                {
                    return NotSaved($"Nothing was saved. {ex.Message}");
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is ArgumentException)
                {
                    return NotSaved($"The changes couldn't be saved: {ex.Message}");
                }
                var changedMeanwhile = outcome.ChangedMeanwhile.Select(change => change.Configuration == null
                    ? $"changed the {TabOf(change.Section)!.TypeName} configuration \"{change.Name}\""
                    : $"took the name \"{change.Name}\" for a {TabOf(change.Section)!.TypeName} configuration").ToList();
                if (outcome.WebAddressChangedMeanwhile) changedMeanwhile.Add("changed the web address");
                if (changedMeanwhile.Count > 0) return NotSavedMeanwhile(changedMeanwhile);
                Saved = true;
                if (webAddressChanged) SavedNotes.Add("The web uses the new address when it starts again.");
            }
            if (fileSettingChanged) return SaveFileSetting(fileSetting);

            Saved = true;
            return ShowAsSaved();
        }

        // Checked before anything is saved: the setting another program changed meanwhile, as the page's other changes
        private string? FileSettingError(string fileSetting)
        {
            try
            {
                ConfigService.PathOfSetting(fileSetting);
                if (Normalized(ConfigService.FileSettingValue) != Normalized(LoadedFileSetting))
                    return "Nothing was saved, as another program meanwhile changed the configurations file. The page shows the settings as they are now: make the changes again.";
                return null;
            }
            catch (ArgumentException ex)
            {
                return $"Nothing was saved. {ex.Message}";
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                return $"Nothing was saved: {ex.Message}";
            }
        }

        // After the configurations' changes, so a copy of them has them
        private IActionResult SaveFileSetting(string fileSetting)
        {
            string path;
            bool wasThere;
            try
            {
                path = ConfigService.PathOfSetting(fileSetting);
                wasThere = System.IO.File.Exists(path);
                ConfigService.ChangeFileSetting(fileSetting);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is ArgumentException)
            {
                return NotSaved(Saved ? $"The other changes were saved, but not the configurations file: {ex.Message}" : $"Nothing was saved: {ex.Message}");
            }
            if (wasThere)
                SavedNotes.Add($"The configurations file is {path} now, with the configurations it had.");
            else if (System.IO.File.Exists(path))
                SavedNotes.Add($"The configurations were copied to {path}, the configurations file now. The old file stays as it was.");
            else
                SavedNotes.Add($"The configurations file is {path} now.");
            Saved = true;
            return ShowAsSaved();
        }

        private static readonly IEqualityComparer<(string Section, string Name)> SameName = new SameNameComparer();

        private sealed class SameNameComparer : IEqualityComparer<(string Section, string Name)>
        {
            public bool Equals((string Section, string Name) x, (string Section, string Name) y) => x.Section == y.Section && string.Equals(x.Name, y.Name, StringComparison.OrdinalIgnoreCase);

            public int GetHashCode((string Section, string Name) entry) => HashCode.Combine(entry.Section, entry.Name.ToUpperInvariant());
        }

        private static ConfigTab? TabOf(string? section) => ConfigTabs.FirstOrDefault(tab => tab.Section == section);

        private IActionResult NotSavedMeanwhile(List<string> what)
        {
            var whatText = what.Count == 1 ? what[0] : $"{string.Join(", ", what.Take(what.Count - 1))} and {what[^1]}";
            return NotSaved($"Nothing was saved, as another program meanwhile {whatText}. The page shows the settings as they are now: make the changes again.");
        }

        // The page shows the configurations as they are in the file now, without its changes
        private IActionResult NotSaved(string message)
        {
            ModelState.AddModelError(string.Empty, message);
            return ShowAsSaved();
        }

        private IActionResult ShowAsSaved()
        {
            LoadConfigurations();
            ModelState.Remove(nameof(Changes));
            Changes = null;
            LoadGeneral();
            return Page();
        }

        // Sent by the page's script on Save
        public sealed class PageChanges
        {
            public List<PageChange> Deletes { get; set; } = [];

            // Name and Fingerprint are of the configuration copied
            public List<PageChange> Duplicates { get; set; } = [];
        }

        public sealed class PageChange
        {
            public string? Section { get; set; }

            public string? Name { get; set; }

            public string? Fingerprint { get; set; }

            public string? NewName { get; set; }
        }
    }
}
