using System.ComponentModel.DataAnnotations;
using System.Globalization;
using FDR.Tools.Library;
using FDR.Web.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FDR.Web.Pages
{
    // A tab of configurations: its title, its section in the configurations file, its type for the texts (e.g. "rename"), and
    // the title of a second column, which shows each configuration's Summary, as the page's dropdown does next to a name
    public sealed record ConfigTab(string Title, string Section, string TypeName, string SecondColumnTitle);

    // The settings on tabs: General, Variables, then one per type of configuration, where they're duplicated and deleted, then
    // Measure's settings. The changes stay on the page until Save writes them all at once, or Cancel drops them. General's configurations file is
    // appsettings.json's setting, the others are the configurations file's.
    public class SettingsModel : PageModel
    {
        private readonly ConfigService ConfigService;
        private readonly IConfiguration Configuration;
        private readonly LibraryBackups libraryBackups;

        public SettingsModel(ConfigService configService, IConfiguration configuration, Platform platform, LibraryBackups libraryBackups)
        {
            ConfigService = configService;
            this.libraryBackups = libraryBackups;
            Configuration = configuration;
            Platform = platform;
        }

        // In the menu's order
        public static readonly IReadOnlyList<ConfigTab> ConfigTabs =
        [
            new("Import", nameof(AppConfig.ImportConfigs), "import", "Name"),
            new("Convert", nameof(AppConfig.ConvertConfigs), "convert", "Filename pattern"),
            new("Rename", nameof(AppConfig.RenameConfigs), "rename", "Filename pattern"),
            new("Resize", nameof(AppConfig.ResizeConfigs), "resize", "Size"),
        ];

        public const string GeneralTab = "general";

        public const string VariablesTab = "variables";

        public const string MeasureTab = "measure";

        public Platform Platform { get; }

        public AppConfig? AppConfig { get; set; }

        // What the AI model's folder holds, for the Measure tab
        public AiModelState? AiModelState => AppConfig == null ? null : aiModelState ??= AiModel.Check(Platform, AppConfig.RateSettings.AiModel.Folder);

        private AiModelState? aiModelState;

        [BindProperty(SupportsGet = true)]
        public string? Tab { get; set; }

        public string ActiveTab => Tab == VariablesTab || Tab == MeasureTab || ConfigTabs.Any(tab => tab.TypeName == Tab) ? Tab! : GeneralTab;

        // What the page changed, as PageChanges' JSON
        [BindProperty]
        public string? Changes { get; set; }

        public bool Saved { get; private set; }

        // What the save did beside saving, e.g. where the configurations are now
        public List<string> SavedNotes { get; } = [];

        // What the sync with the central configurations file did, on the page's load or right after a save
        public List<ConfigSyncMessage> SyncMessages { get; private set; } = [];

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

        // The configurations file's own, as written, and as it was when the page was shown
        [BindProperty]
        public string? CentralFile { get; set; }

        [BindProperty]
        public string? LoadedCentralFile { get; set; }

        public bool CentralFileCanBeChanged { get; private set; }

        // The configurations file's own, as written, empty for the library in the system's place
        [BindProperty]
        public string? LibraryDatabaseFile { get; set; }

        [BindProperty]
        public string? LoadedLibraryDatabaseFile { get; set; }

        // The backup folder too
        public bool LibraryDatabaseFileCanBeChanged { get; private set; }

        // The configurations file's own, as written, empty for no backup of the library
        [BindProperty]
        public string? LibraryBackupFolder { get; set; }

        [BindProperty]
        public string? LoadedLibraryBackupFolder { get; set; }

        // The configurations file's own, RAW for the RAW folder while the file hasn't the setting, so it's never emptied by
        // accident, which would put the RAWs beside the JPGs. An empty field stays empty, so a field that wasn't sent changes
        // nothing.
        [BindProperty, DisplayFormat(ConvertEmptyStringToNull = false)]
        public string? JpgFolder { get; set; }

        [BindProperty, DisplayFormat(ConvertEmptyStringToNull = false)]
        public string? LoadedJpgFolder { get; set; }

        [BindProperty, DisplayFormat(ConvertEmptyStringToNull = false)]
        public string? RawFolder { get; set; }

        [BindProperty, DisplayFormat(ConvertEmptyStringToNull = false)]
        public string? LoadedRawFolder { get; set; }

        public bool FolderSettingsCanBeChanged { get; private set; }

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

        // Where copying from a file starts: the program's initial configurations, e.g. a later version's
        public string? InitialFilePath => System.IO.File.Exists(ConfigService.InitialFilePath) ? ConfigService.InitialFilePath : null;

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
            foreach (var field in new[] { nameof(FileSetting), nameof(LoadedFileSetting), nameof(CentralFile), nameof(LoadedCentralFile), nameof(WebAddress), nameof(LoadedWebAddress), nameof(LibraryDatabaseFile), nameof(LoadedLibraryDatabaseFile), nameof(LibraryBackupFolder), nameof(LoadedLibraryBackupFolder), nameof(JpgFolder), nameof(LoadedJpgFolder), nameof(RawFolder), nameof(LoadedRawFolder) }) ModelState.Remove(field);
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
                // A folder in the setting can be changed, with its error on the page. An unreadable appsettings.json is said here
                // when the web found the configurations file before; otherwise the configurations' error says it.
                if (!FileSettingCanBeChanged && PathInUse != null) ModelState.AddModelError(string.Empty, ex.Message);
            }
            try
            {
                DefaultWebAddress = ConfigService.DefaultWebAddress;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
            }
            WebAddressCanBeChanged = CentralFileCanBeChanged = LibraryDatabaseFileCanBeChanged = FolderSettingsCanBeChanged = false;
            WebAddress = LoadedWebAddress = CentralFile = LoadedCentralFile = LibraryDatabaseFile = LoadedLibraryDatabaseFile = LibraryBackupFolder = LoadedLibraryBackupFolder = JpgFolder = LoadedJpgFolder = RawFolder = LoadedRawFolder = "";
            if (AppConfig == null) return;
            JpgFolder = LoadedJpgFolder = AppConfig.JpgFolder;
            RawFolder = LoadedRawFolder = AppConfig.RawFolder;
            FolderSettingsCanBeChanged = true;
            LibraryDatabaseFile = LoadedLibraryDatabaseFile = Normalized(AppConfig.LibraryDatabaseFile);
            LibraryBackupFolder = LoadedLibraryBackupFolder = Normalized(AppConfig.LibraryBackupFolder);
            LibraryDatabaseFileCanBeChanged = true;
            try
            {
                WebAddress = LoadedWebAddress = ConfigService.WebAddress ?? "";
                WebAddressCanBeChanged = true;
                CentralFile = LoadedCentralFile = ConfigService.CentralConfigurationsFile ?? "";
                CentralFileCanBeChanged = true;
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

        // A look at the place within the sync's time limit, so a NAS that's away doesn't keep the page waiting
        public JsonResult OnGetCentralPlace(string? setting)
        {
            try
            {
                var place = ConfigSync.PlaceOf(setting, ConfigService.ConfigPath);
                return new JsonResult(new { Type = place.Type.ToString(), place.Text });
            }
            catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is NotSupportedException)
            {
                return new JsonResult(new { Type = nameof(CentralPlaceType.Error), Text = (string?)ex.Message });
            }
        }

        // What Save does with the library, compared with the one the page was shown with, when there's a library already, its date
        public JsonResult OnGetLibraryPlace(string? setting, string? loadedSetting)
        {
            try
            {
                var path = ConfigService.LibraryPathOf(setting);
                return new JsonResult(new
                {
                    Path = (string?)path,
                    Change = ConfigService.LibraryPlaceChangeTo(setting, loadedSetting).ToString(),
                    Changed = System.IO.File.GetLastWriteTime(path).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                    IsOnTheNetwork = Common.IsOnNetworkDrive(path),
                    Error = (string?)null
                });
            }
            catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException || ex is System.Security.SecurityException)
            {
                return new JsonResult(new { Path = (string?)null, Change = "", Changed = "", IsOnTheNetwork = false, Error = (string?)ex.Message });
            }
        }

        // The folder with the library's file as they're typed
        public JsonResult OnGetLibraryBackupPlace(string? setting, string? libraryDatabaseFile)
        {
            try
            {
                if (ConfigService.LibraryBackupFolderOf(setting) is not { } folder) return new JsonResult(new { Problem = (string?)null, IsOnTheLibrarysDrive = false, Error = (string?)null });
                var place = new LibraryBackup(LibraryPathOrTheDefault(libraryDatabaseFile), folder).Place();
                return new JsonResult(new { place.Problem, place.IsOnTheLibrarysDrive, Error = (string?)null });
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                return new JsonResult(new { Problem = (string?)null, IsOnTheLibrarysDrive = false, Error = (string?)ex.Message });
            }
        }

        // The other field shows its error itself
        private string LibraryPathOrTheDefault(string? setting) => ConfigService.LibraryPathOf(LibraryDatabaseFileError(Normalized(setting)) == null ? setting : null);

        public JsonResult OnGetWebAddress(string? address)
        {
            return new JsonResult(new { Error = WebAddressSetting.ErrorOf(address), Reachable = WebAddressSetting.IsReachableFromOtherComputers(address) });
        }

        // The folder Measure looks in for FastStone's database, FastStone's own place while it's empty, and whether the database is there;
        // none for a folder that isn't a full path, which Save refuses
        public JsonResult OnGetFastStoneDatabase(string? folder)
        {
            var given = Normalized(folder);
            if (given.Length > 0 && !Path.IsPathFullyQualified(given)) return new JsonResult(new { Folder = (string?)null, Exists = false });
            var databaseFolder = FastStoneMarkSettings.DatabaseFolderOf(Platform, given);
            return new JsonResult(new { Folder = databaseFolder, Exists = System.IO.File.Exists(Path.Combine(databaseFolder, FastStoneMarkSettings.DatabaseFileName)) });
        }

        // The folder Measure looks in for the AI model, the default place while it's empty, and what it holds; none for a folder that
        // isn't a full path, which Save refuses
        public JsonResult OnGetAiModel(string? folder)
        {
            var given = Normalized(folder);
            if (given.Length > 0 && !Path.IsPathFullyQualified(given)) return new JsonResult(new { Folder = (string?)null, Status = "" });
            var model = AiModel.Check(Platform, given);
            return new JsonResult(new { model.Folder, model.Status });
        }

        // As Save takes it, without the spaces around it
        public IActionResult OnGetFolderName(string? setting, string? name)
        {
            if (!FDR.Tools.Library.AppConfig.FolderSettings.Contains(setting)) return BadRequest();
            return new JsonResult(new { Error = FDR.Tools.Library.AppConfig.FolderNameErrorOf(setting!, Normalized(name)) });
        }

        // The ones changed on the page; a field that wasn't sent isn't changed
        private List<FolderSettingChange> FolderSettingChanges()
        {
            var changes = new List<FolderSettingChange>();
            foreach (var (setting, value, loadedValue) in new[] { (nameof(FDR.Tools.Library.AppConfig.JpgFolder), JpgFolder, LoadedJpgFolder), (nameof(FDR.Tools.Library.AppConfig.RawFolder), RawFolder, LoadedRawFolder) })
                if (value != null && Normalized(value) != Normalized(loadedValue)) changes.Add(new FolderSettingChange(setting, Normalized(value), Normalized(loadedValue)));
            return changes;
        }

        // E.g. "2 import and 1 rename configurations"
        public static string ContentsOf(AppConfig configurations)
        {
            var counts = ConfigTabs.Select(tab => (Count: configurations.EntriesOf(tab.Section).Count, tab.TypeName)).Where(entry => entry.Count > 0).ToList();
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
            SyncMessages = ConfigSync.MessagesOf(ConfigService.Sync());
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
            // It joins the central file again, which the page shows at once
            SyncMessages = ConfigSync.MessagesOf(ConfigService.Sync());
            return ShowAsSaved();
        }

        // The page's changes, or null when they can't be read
        private PageChanges? ReadChanges()
        {
            PageChanges? changes;
            try
            {
                changes = JsonConvert.DeserializeObject<PageChanges>(Changes ?? "");
            }
            catch (JsonException)
            {
                return null;
            }
            if (changes == null
                || changes.Deletes.Concat(changes.Duplicates).Any(change => TabOf(change.Section) == null || change.Name == null || change.Fingerprint == null)
                || changes.Copies.Any(copy => TabOf(copy.Section) == null || copy.Name == null || copy.Configuration == null)
                || changes.Variables.Any(variable => variable.Name == null)
                || changes.RateSettings.Any(setting => setting.Setting == null || RateSettingFields.Of(setting.Setting) == null)
                || changes.Orders.Any(order => (order.Section != nameof(AppConfig.Variables) && TabOf(order.Section) == null) || order.Names == null || order.LoadedNames == null || order.Names.Contains(null) || order.LoadedNames.Contains(null)))
                return null;
            return changes;
        }

        // The configurations of another configurations file that can be copied here: the ones missing here and the ones different
        // there, compared with the saved configurations, as the page offers it only without changes. The ones that can't be
        // copied say why: a name taken in other capitals, or with a "|", and an import configuration that needs one of them.
        public IActionResult OnPostCompare(string? path)
        {
            AppConfig appConfig;
            try
            {
                appConfig = ConfigService.Current;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                return new JsonResult(new { Error = SettingsPageExtensions.CantBeLoaded(ex) });
            }
            if (string.IsNullOrWhiteSpace(path)) return new JsonResult(new { Error = "Choose the file to copy from." });
            string filePath;
            AppConfig file;
            try
            {
                filePath = ConfigService.PathOfSetting(path.Trim());
                file = ConfigCopy.LoadFile(filePath);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is ArgumentException || ex is NotSupportedException || ex is System.Security.SecurityException)
            {
                return new JsonResult(new { Error = ex.Message });
            }
            // As a duplicate's, an import configuration's Name is its own, as the dropdown and the import wizard show it: given
            // before comparing, so one copied before is the same
            var importNames = appConfig.ImportConfigs.Values.Select(import => import.Name).ToList();
            foreach (var (name, import) in file.ImportConfigs)
            {
                var names = importNames.ToList();
                if (appConfig.ImportConfigs.TryGetValue(name, out var importHere)) names.Remove(importHere.Name);
                import.Name = ImportModel.NameOfCopy(import.Name, names);
                importNames.Add(import.Name);
            }

            var comparison = ConfigCopy.Compare(file, appConfig);
            var blocked = new Dictionary<(string Section, string Name), string>();
            foreach (var offer in comparison.Offers.Where(offer => offer.Type == ConfigOfferType.New))
            {
                var typeName = TabOf(offer.Section)!.TypeName;
                var taken = appConfig.EntriesOf(offer.Section).Keys.FirstOrDefault(name => string.Equals(name, offer.Name, StringComparison.OrdinalIgnoreCase));
                if (taken != null)
                    blocked[(offer.Section, offer.Name)] = $"There's a {typeName} configuration named \"{taken}\" here already.";
                else if (offer.Name.Contains('|'))
                    blocked[(offer.Section, offer.Name)] = "Its name has a \"|\", which names can't have.";
            }
            bool IsMissing(ConfigReference use) => !appConfig.EntriesOf(use.Section).ContainsKey(use.Name);
            foreach (var offer in comparison.Offers.Where(offer => !blocked.ContainsKey((offer.Section, offer.Name))))
            {
                var needed = offer.Uses.FirstOrDefault(use => IsMissing(use) && blocked.ContainsKey((use.Section, use.Name)));
                if (needed != null) blocked[(offer.Section, offer.Name)] = $"It needs the {TabOf(needed.Section)!.TypeName} configuration \"{needed.Name}\", which can't be copied.";
            }

            var offers = comparison.Offers.Select(offer => new
            {
                offer.Section,
                offer.Name,
                IsNew = offer.Type == ConfigOfferType.New,
                SecondColumn = offer.Configuration.Summary(),
                ImportName = (offer.Configuration as ImportConfig)?.Name,
                Variables = (offer.Configuration as ImportConfig)?.VariablesUsed() ?? [],
                offer.MissingVariables,
                Differences = offer.Differences.Select(difference => new { difference.Setting, Here = difference.ValueHere, InFile = difference.ValueInFile, difference.IsList }).ToList(),
                Uses = offer.Uses.Select(use => new { use.Section, use.Name, Missing = IsMissing(use) }).ToList(),
                UsedHere = offer.Section == nameof(AppConfig.ImportConfigs) ? [] : appConfig.ImportConfigsUsing(offer.Section, offer.Name).ToList(),
                Blocked = blocked.GetValueOrDefault((offer.Section, offer.Name)),
                Configuration = JsonConvert.SerializeObject(offer.Configuration),
            }).ToList();
            return new JsonResult(new { Error = (string?)null, Path = filePath, comparison.SameCount, Offers = offers });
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
            var centralFile = Normalized(CentralFile);
            var centralFileChanged = centralFile != Normalized(LoadedCentralFile);
            var libraryDatabaseFile = Normalized(LibraryDatabaseFile);
            var libraryDatabaseFileChanged = libraryDatabaseFile != Normalized(LoadedLibraryDatabaseFile);
            var libraryBackupFolder = Normalized(LibraryBackupFolder);
            var libraryBackupFolderChanged = libraryBackupFolder != Normalized(LoadedLibraryBackupFolder);
            var folderSettings = FolderSettingChanges();
            var changes = ReadChanges();

            // Without the configurations only the configurations file can be changed, e.g. to one that can be loaded. Other
            // changes were made while they loaded, and they're saved together or not at all.
            if (AppConfig == null)
            {
                if (webAddressChanged || centralFileChanged || libraryDatabaseFileChanged || libraryBackupFolderChanged || folderSettings.Count > 0 || changes?.Deletes.Count > 0 || changes?.Duplicates.Count > 0 || changes?.Copies.Count > 0 || changes?.Variables.Count > 0 || changes?.Orders.Count > 0 || changes?.RateSettings.Count > 0) return NotSaved("Nothing was saved, as the configurations can't be loaded any more.");
                if (!fileSettingChanged) return ShowAsSaved();
                var error = FileSettingError(fileSetting);
                return error != null ? NotSaved(error) : SaveFileSetting(fileSetting);
            }

            if (changes == null) return NotSaved("Nothing was saved, as the page's changes couldn't be read.");

            var saving = changes.Deletes.Select(delete => new ConfigChange(delete.Section!, delete.Name!, null, delete.Fingerprint)).ToList();
            var meanwhile = new List<string>();
            var newNames = new List<(string Section, string Name)>();
            var importNames = AppConfig.ImportConfigs.Values.Select(import => import.Name).ToList();
            foreach (var duplicate in changes.Duplicates)
            {
                var tab = TabOf(duplicate.Section)!;
                var entries = AppConfig.EntriesOf(tab.Section);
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

            // As the other file has them, with the fingerprint of the one they replace, so one another program changed meanwhile
            // isn't overwritten. A new import configuration's Name is checked again, as a duplicate's.
            foreach (var copied in changes.Copies)
            {
                ConfigPartBase? configuration;
                try
                {
                    configuration = (ConfigPartBase?)JsonConvert.DeserializeObject(copied.Configuration!, FDR.Tools.Library.AppConfig.ConfigurationTypeOf(copied.Section!));
                }
                catch (JsonException)
                {
                    configuration = null;
                }
                if (configuration == null) return NotSaved("Nothing was saved, as the page's changes couldn't be read.");
                if (configuration is ImportConfig import && copied.Fingerprint == null)
                {
                    import.Name = ImportModel.NameOfCopy(import.Name, importNames);
                    importNames.Add(import.Name);
                }
                saving.Add(new ConfigChange(copied.Section!, copied.Name!, configuration, copied.Fingerprint));
            }
            if (webAddressChanged && WebAddressSetting.ErrorOf(webAddress) is string addressError) return NotSaved($"Nothing was saved. {addressError}");
            if (centralFileChanged && centralFile.Length > 0 && ConfigSync.SettingErrorOf(centralFile, ConfigService.ConfigPath) is string centralFileError) return NotSaved($"Nothing was saved. {centralFileError}");
            if (libraryDatabaseFileChanged && LibraryDatabaseFileError(libraryDatabaseFile) is string libraryError) return NotSaved($"Nothing was saved. {libraryError}");
            if (libraryBackupFolderChanged && LibraryBackupFolderError(libraryBackupFolder) is string backupError) return NotSaved($"Nothing was saved. {backupError}");
            foreach (var folderSetting in folderSettings)
                if (FDR.Tools.Library.AppConfig.FolderNameErrorOf(folderSetting.Setting, folderSetting.Value) is string folderError) return NotSaved($"Nothing was saved. {folderError}");
            if (fileSettingChanged)
            {
                var error = FileSettingError(fileSetting);
                if (error != null) return NotSaved(error);
            }
            var rateSettings = new List<RateSettingChange>();
            var rateErrors = new List<string>();
            foreach (var setting in changes.RateSettings)
            {
                var field = RateSettingFields.Of(setting.Setting!)!;
                var loadedValue = field.ValueOf(setting.LoadedValue, out var loadedError);
                if (loadedError != null || !field.CanBeChanged(AppConfig.RateSettings, Platform.IsWindows)) return NotSaved("Nothing was saved, as the page's changes couldn't be read.");
                var value = field.ValueOf(setting.Value, out var error);
                if (error != null) rateErrors.Add(error);
                else if (!Equals(value, loadedValue)) rateSettings.Add(new RateSettingChange(field.Setting, value, loadedValue));
            }
            // The configurations file's checks, as the page's own check only the ranges and the limits' order
            if (rateErrors.Count == 0) rateErrors.AddRange(RateSettingFields.ErrorsWith(AppConfig.RateSettings, rateSettings));
            if (rateErrors.Count > 0) return NotSaved([$"Nothing was saved. {rateErrors[0]}", .. rateErrors.Skip(1)]);
            var variables = changes.Variables.Select(variable => new VariableChange(variable.Name!, variable.Value, variable.LoadedValue)).ToList();
            var orders = changes.Orders.Select(order => new ConfigOrderChange(order.Section!, order.Names!.Select(name => name!).ToList(), order.LoadedNames!.Select(name => name!).ToList())).ToList();
            if (meanwhile.Count > 0) return NotSavedMeanwhile(meanwhile);
            if (saving.Count == 0 && variables.Count == 0 && orders.Count == 0 && folderSettings.Count == 0 && rateSettings.Count == 0 && !webAddressChanged && !centralFileChanged && !libraryDatabaseFileChanged && !libraryBackupFolderChanged && !fileSettingChanged) return ShowAsSaved();

            if (saving.Count > 0 || variables.Count > 0 || orders.Count > 0 || folderSettings.Count > 0 || rateSettings.Count > 0 || webAddressChanged || centralFileChanged || libraryDatabaseFileChanged || libraryBackupFolderChanged)
            {
                ConfigSaveOutcome outcome;
                try
                {
                    outcome = ConfigService.Save(saving, webAddressChanged ? new WebAddressChange(webAddress, NullIfEmpty(LoadedWebAddress)) : null, variables,
                        centralFileChanged ? new CentralConfigurationsFileChange(NullIfEmpty(centralFile), NullIfEmpty(LoadedCentralFile)) : null, orders, folderSettings, rateSettings,
                        libraryDatabaseFileChanged ? new LibraryDatabaseFileChange(NullIfEmpty(libraryDatabaseFile), NullIfEmpty(LoadedLibraryDatabaseFile)) : null,
                        libraryBackupFolderChanged ? new LibraryBackupFolderChange(NullIfEmpty(libraryBackupFolder), NullIfEmpty(LoadedLibraryBackupFolder)) : null);
                }
                catch (InvalidOperationException ex)
                {
                    return NotSaved($"Nothing was saved. {ex.Message}");
                }
                catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
                {
                    return NotSaved($"The changes couldn't be saved: {ex.Message}");
                }
                var changedMeanwhile = outcome.ChangedMeanwhile.Select(change => change.Configuration != null && change.LoadedFingerprint == null
                    ? $"took the name \"{change.Name}\" for a {TabOf(change.Section)!.TypeName} configuration"
                    : $"changed the {TabOf(change.Section)!.TypeName} configuration \"{change.Name}\"").ToList();
                var newVariables = changes.Variables.Where(variable => variable.New).Select(variable => variable.Name).ToList();
                changedMeanwhile.AddRange(outcome.VariablesChangedMeanwhile.Select(change => newVariables.Contains(change.Name, StringComparer.OrdinalIgnoreCase) ? $"took the name \"{change.Name}\" for a variable" : $"changed the variable \"{change.Name}\""));
                changedMeanwhile.AddRange(outcome.OrdersChangedMeanwhile.Select(order => order.Section == nameof(AppConfig.Variables) ? "changed the order of the variables" : $"changed the order of the {TabOf(order.Section)!.TypeName} configurations"));
                if (outcome.WebAddressChangedMeanwhile) changedMeanwhile.Add("changed the web address");
                if (outcome.CentralConfigurationsFileChangedMeanwhile) changedMeanwhile.Add("changed the central configurations file");
                if (outcome.LibraryDatabaseFileChangedMeanwhile) changedMeanwhile.Add("changed the library database's place");
                if (outcome.LibraryBackupFolderChangedMeanwhile) changedMeanwhile.Add("changed the database backup folder");
                changedMeanwhile.AddRange(outcome.FolderSettingsChangedMeanwhile.Select(change => $"changed the {FDR.Tools.Library.AppConfig.DisplayNameOf(change.Setting)}"));
                changedMeanwhile.AddRange(outcome.RateSettingsChangedMeanwhile.Select(change => $"changed the Measure setting \"{RateSettingFields.FullNameOf(change.Setting)}\""));
                if (changedMeanwhile.Count > 0) return NotSavedMeanwhile(changedMeanwhile);
                Saved = true;
                if (webAddressChanged) SavedNotes.Add("The web uses the new address when it starts again.");
                if (outcome.LibraryPlaceChange != null)
                {
                    var libraryPath = ConfigService.LibraryPathOf(libraryDatabaseFile);
                    SavedNotes.Add(outcome.LibraryPlaceChange switch
                    {
                        LibraryPlaceChangeType.CopiesTheLibrary => $"The library was copied to {libraryPath}, the library database now. The old file stays as it was.",
                        LibraryPlaceChangeType.UsesTheLibraryThere => $"The library database is {libraryPath} now, with the pictures and texts it had.",
                        _ => $"The library database is {libraryPath} now.",
                    });
                }
                if (libraryBackupFolderChanged)
                    SavedNotes.Add(HasOnlyABackup() ? "There's a backup of a library in the backup folder. The page Library can start your library from it." : libraryBackupFolder.Length > 0 ? "The backup of the library is kept there from now on. The page Library shows when the first one is made." : "The library has no backup folder anymore. The backup that's there stays, but it isn't renewed.");
                // The library at a new place is one of its own
                if (libraryBackupFolderChanged || libraryDatabaseFileChanged) libraryBackups.Make();
            }
            if (fileSettingChanged) return SaveFileSetting(fileSetting);

            Saved = true;
            return ShowAsSaved();
        }

        // As on a computer that's set up again, or when the library is damaged
        private bool HasOnlyABackup()
        {
            try
            {
                return ConfigService.LibraryStart.ConditionBy(new LibraryCache()) != LibraryCondition.Works && ConfigService.LibraryBackup?.Find() is { Problem: null };
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                return false;
            }
        }

        private static string? LibraryBackupFolderError(string setting)
        {
            try
            {
                ConfigService.LibraryBackupFolderOf(setting);
                return null;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is IOException)
            {
                return ex.Message;
            }
        }

        private string? LibraryDatabaseFileError(string setting)
        {
            try
            {
                ConfigService.LibraryPathOf(setting);
                return null;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is IOException)
            {
                return ex.Message;
            }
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
        private IActionResult NotSaved(string message) => NotSaved([message]);

        private IActionResult NotSaved(IReadOnlyList<string> messages)
        {
            foreach (var message in messages) ModelState.AddModelError(string.Empty, message);
            return ShowAsSaved();
        }

        private IActionResult ShowAsSaved()
        {
            // So what was saved reaches the central file at once
            if (Saved) SyncMessages = ConfigSync.MessagesOf(ConfigService.Sync());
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

            // From another configurations file, as its JSON: with the Fingerprint of the one it replaces, none for a new one
            public List<PageChange> Copies { get; set; } = [];

            public List<PageVariable> Variables { get; set; } = [];

            // A tab's order set by hand, sent only when it differs from the one Save would give anyway
            public List<PageOrder> Orders { get; set; } = [];

            public List<PageRateSetting> RateSettings { get; set; } = [];
        }

        // A setting of Measure's changed on its tab, e.g. Poses.LikenessPercent, with its value as the page loaded it, both as the
        // page's texts
        public sealed class PageRateSetting
        {
            public string? Setting { get; set; }

            public string? Value { get; set; }

            public string? LoadedValue { get; set; }
        }

        // The names of a tab's configurations, or of the variables, as the tab shows them, the new ones too, with the names in the
        // order the page loaded them
        public sealed class PageOrder
        {
            public string? Section { get; set; }

            public List<string?>? Names { get; set; }

            public List<string?>? LoadedNames { get; set; }
        }

        // A variable's new value, none to delete it, with its value as the page loaded it, none for a new one or one loaded
        // without a value
        public sealed class PageVariable
        {
            public string? Name { get; set; }

            public string? Value { get; set; }

            public string? LoadedValue { get; set; }

            public bool New { get; set; }
        }

        public sealed class PageChange
        {
            public string? Section { get; set; }

            public string? Name { get; set; }

            public string? Fingerprint { get; set; }

            public string? NewName { get; set; }

            public string? Configuration { get; set; }
        }
    }
}
