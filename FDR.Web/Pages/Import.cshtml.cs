using FDR.Tools.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace FDR.Web.Pages
{
    public class ImportModel : ConfigPageModel<ImportConfig>
    {
        private readonly Runs Runs;

        public ImportModel(Runs runs, ConfigService configService) : base(configService)
        {
            Runs = runs;
        }

        [BindProperty]
        public ImportConfig ImportConfig { get; set; } = new ImportConfig();

        protected override ImportConfig Config { get => ImportConfig; set => ImportConfig = value; }

        public override string ConfigPropertyName => nameof(ImportConfig);

        protected override Dictionary<string, ImportConfig> ConfigsOf(AppConfig appConfig) => appConfig.ImportConfigs;

        public override string Section => nameof(AppConfig.ImportConfigs);

        public override string TypeName => "import";

        protected override void PrepareCopy(ImportConfig config)
        {
            if (AppConfig == null) return;
            config.Name = NameOfCopy(config.Name, AppConfig.ImportConfigs.Values.Select(import => import.Name).ToList());
        }

        // The dropdown and the import wizard show the Name, so a copy gets one of its own, as a copied file does
        public static string? NameOfCopy(string? name, ICollection<string?> names)
        {
            var taken = names.ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(name) || !taken.Contains(name)) return name;
            var copy = $"{name} - Copy";
            for (var number = 2; taken.Contains(copy); number++) copy = $"{name} - Copy ({number})";
            return copy;
        }

        // The rules as the page's rules editor sends them: in one field, so a list emptied is sent too
        [BindProperty]
        public string? RulesAsJson { get; set; }

        // The posted rules on a page shown again, or the configuration's
        public string RulesAsJsonShown => RulesAsJson ?? JsonConvert.SerializeObject(ImportConfig.Rules);

        // The selected configuration's rules as saved, which tell whether the page's are changed
        public string RulesAsJsonSaved => JsonConvert.SerializeObject((Find(ConfigKey)?.Value ?? new ImportConfig()).Rules);

        // The actions as the page's list sends them, in one field as the rules
        [BindProperty]
        public string? ActionsAsJson { get; set; }

        public string ActionsAsJsonShown => ActionsAsJson ?? JsonConvert.SerializeObject(ImportConfig.Actions);

        public string ActionsAsJsonSaved => JsonConvert.SerializeObject((Find(ConfigKey)?.Value ?? new ImportConfig()).Actions);

        // Which saved action each of the list's actions was, null for one added, so a page shown again after a refused run or save
        // still marks the changed and the new ones; after a save they're all the saved ones
        [BindProperty]
        public string? ActionsSavedAs { get; set; }

        public string ActionsSavedAsShown => ActionsSavedAs != null && SavedName == null ? ActionsSavedAs : JsonConvert.SerializeObject(Enumerable.Range(0, ImportConfig.Actions.Count));

        // The configurations each action type can name, for the list's dropdowns, each a name, the text the Settings page's tab
        // shows next to it (of the configuration as edited on the page, if it was), and the other import configurations that use
        // it; none for a type that names none
        public string ConfigsOfActionTypes => JsonConvert.SerializeObject(ImportConfig.ActionTypesOfImport.ToDictionary(type => type.ToString(),
            type => FDR.Tools.Library.Action.SectionOf(type) is string section ? ConfigsOf(section) : null));

        private List<object?[]> ConfigsOf(string section)
        {
            if (AppConfig == null) return [];
            var edited = EditedConfigsShown;
            return AppConfig.EntriesOf(section).Select(entry => new object?[] {
                entry.Key,
                TextOf(section, edited.FirstOrDefault(change => change.Section == section && change.Name == entry.Key)?.Configuration ?? entry.Value),
                AppConfig.ImportConfigsUsing(section, entry.Key).Where(name => !string.Equals(name, ConfigKey, StringComparison.OrdinalIgnoreCase)).ToList()
            }).ToList();
        }

        private static string? TextOf(string section, ConfigPartBase configuration) => SettingsModel.ConfigTabs.Single(tab => tab.Section == section).SecondColumnOf?.Invoke(configuration);

        // The section of the configurations each action type names, for the ones that name one
        public string SectionsOfActionTypes => JsonConvert.SerializeObject(ImportConfig.ActionTypesOfImport.Where(type => FDR.Tools.Library.Action.SectionOf(type) != null)
            .ToDictionary(type => type.ToString(), type => FDR.Tools.Library.Action.SectionOf(type)));

        // E.g. "rename" for RenameConfigs, as the Rename page names its configurations
        private static string TypeNameOf(string section) => ImportConfig.ActionTypesOfImport.First(type => FDR.Tools.Library.Action.SectionOf(type) == section).ToString();

        // E.g. 'the rename configuration "raw" and the resize configuration "small"'
        private static string NamesOf(IEnumerable<ConfigChange> changes)
        {
            var names = changes.Select(change => $"the {TypeNameOf(change.Section)} configuration \"{change.Name}\"").ToList();
            return names.Count < 2 ? string.Concat(names) : $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}";
        }

        // The configurations the actions name, edited in the popup: the popup's OK puts them in the page, and a run and Save take
        // them. In one field, each with the fingerprint of the configuration as saved when it was edited first, so a save can tell
        // whether another program changed it meanwhile.
        [BindProperty]
        public string? EditedConfigsAsJson { get; set; }

        private (List<ConfigChange>? Changes, string? Error)? editedConfigs;

        private (List<ConfigChange>? Changes, string? Error) EditedConfigs => editedConfigs ??= EditedConfigsSent(EditedConfigsAsJson);

        // As sent, or none after a save, which saved them
        private List<ConfigChange> EditedConfigsShown => SavedName != null ? [] : EditedConfigs.Changes ?? [];

        public string EditedConfigsAsJsonShown => EditedConfigsAsJson == null || SavedName != null ? "[]"
            : EditedConfigs.Changes is List<ConfigChange> changes ? JsonOf(changes) : EditedConfigsAsJson;

        private static string JsonOf(List<ConfigChange> changes) => new JArray(changes.Select(change => new JObject
        {
            [nameof(ConfigChange.Section)] = change.Section,
            [nameof(ConfigChange.Name)] = change.Name,
            [nameof(ConfigChange.Configuration)] = JObject.FromObject(change.Configuration!),
            [nameof(ConfigChange.LoadedFingerprint)] = change.LoadedFingerprint
        })).ToString(Formatting.None);

        // Each checked as the popup's OK checked it, so a run or a save doesn't start with one that can't be run or saved
        private static (List<ConfigChange>?, string?) EditedConfigsSent(string? json)
        {
            const string unreadable = "The edited configurations couldn't be read.";
            if (json == null) return ([], null);
            JArray items;
            try { items = JArray.Parse(json); }
            catch (JsonException) { return (null, unreadable); }
            var changes = new List<ConfigChange>();
            foreach (var item in items)
            {
                if (item is not JObject fields
                    || fields[nameof(ConfigChange.Section)] is not JValue { Type: JTokenType.String } sectionValue || (string?)sectionValue is not string section
                    || !ImportConfig.ActionTypesOfImport.Any(type => FDR.Tools.Library.Action.SectionOf(type) == section)
                    || fields[nameof(ConfigChange.Name)] is not JValue { Type: JTokenType.String } nameValue || (string?)nameValue is not string name
                    || fields[nameof(ConfigChange.Configuration)] is not JObject settings
                    || fields[nameof(ConfigChange.LoadedFingerprint)] is JToken fingerprint && fingerprint.Type != JTokenType.String && fingerprint.Type != JTokenType.Null)
                    return (null, unreadable);
                ConfigPartBase? configuration;
                try { configuration = (ConfigPartBase?)settings.ToObject(AppConfig.ConfigurationTypeOf(section)); }
                catch (JsonException) { configuration = null; }
                if (configuration == null) return (null, unreadable);
                try { configuration.Validate(); }
                catch (InvalidDataException ex) { return (null, $"The {TypeNameOf(section)} configuration \"{name}\": {ex.Message}"); }
                changes.Add(new ConfigChange(section, name, configuration, (string?)fields[nameof(ConfigChange.LoadedFingerprint)]));
            }
            if (changes.GroupBy(change => (change.Section, change.Name)).Any(same => same.Count() > 1)) return (null, unreadable);
            return (changes, null);
        }

        protected override IReadOnlyList<ConfigChange> ChangesSavedAlong() => EditedConfigs.Changes ?? [];

        public override string SavedAlongText => SavedAlong.Count == 0 ? "" : (SavedAlong.Count == 1 ? " and " : ", ") + NamesOf(SavedAlong);

        public List<ConfigChange> ConfigsChangedMeanwhile { get; private set; } = [];

        public string ConfigsChangedMeanwhileText => ConfigsChangedMeanwhile.Count == 1
            ? $"{Capitalized(NamesOf(ConfigsChangedMeanwhile))} was changed since you edited it, so nothing was saved. Save again to overwrite it with your changes."
            : $"{Capitalized(NamesOf(ConfigsChangedMeanwhile))} were changed since you edited them, so nothing was saved. Save again to overwrite them with your changes.";

        private static string Capitalized(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

        // As the import's own configuration's "Overwrite it": they take their fingerprints as saved now, so a save again overwrites them
        protected override void TakeChangedMeanwhileAlong(IReadOnlyList<ConfigChange> changes)
        {
            ConfigsChangedMeanwhile = changes.ToList();
            if (EditedConfigs.Changes is not List<ConfigChange> edited) return;
            editedConfigs = (edited.Select(change => changes.Any(other => other.Section == change.Section && other.Name == change.Name)
                ? change with { LoadedFingerprint = AppConfig?.EntriesOf(change.Section).GetValueOrDefault(change.Name) is ConfigPartBase saved ? ConfigService.Fingerprint(saved) : null }
                : change).ToList(), null);
        }

        // Edited ones count too, as Save writes them
        public override bool SettingsDifferFromSaved() => base.SettingsDifferFromSaved() || (Request.HasFormContentType && EditedConfigsShown.Count > 0);

        // The fields of the popup that edits an action's configuration are the Rename, Resize or Convert page's, with this prefix
        public const string ActionConfigPrefix = "ActionConfig";

        // The configuration an action names, as edited on the page (sent along), or as saved: a copy, for the popup to change
        private (string? Section, ConfigPartBase? Configuration, string? Error) ActionConfigOf(ActionType type, string? name, string? edited)
        {
            if (!ImportConfig.ActionTypesOfImport.Contains(type) || FDR.Tools.Library.Action.SectionOf(type) is not string section || string.IsNullOrEmpty(name))
                return (null, null, "There's no configuration to edit.");
            var configurationType = AppConfig.ConfigurationTypeOf(section);
            if (edited != null)
            {
                ConfigPartBase? configuration;
                try { configuration = (ConfigPartBase?)JsonConvert.DeserializeObject(edited, configurationType); }
                catch (JsonException) { configuration = null; }
                return configuration == null ? (section, null, $"The edited {type} configuration \"{name}\" couldn't be read.") : (section, configuration, null);
            }
            if (AppConfig?.EntriesOf(section).GetValueOrDefault(name) is not ConfigPartBase saved)
                return (section, null, $"The {type} configuration \"{name}\" isn't in the configurations file.");
            return (section, (ConfigPartBase)JsonConvert.DeserializeObject(JsonConvert.SerializeObject(saved), configurationType)!, null);
        }

        // The popup's fields for the configuration; the fingerprint of the one saved goes in a header, for the page to save it with
        public IActionResult OnPostActionConfigFields(ActionType type, string? name, string? edited)
        {
            AppConfig = this.LoadSettings(ConfigService);
            var (section, configuration, error) = ActionConfigOf(type, name, edited);
            if (configuration == null) return BadRequest(error!);
            if (AppConfig?.EntriesOf(section!).GetValueOrDefault(name!) is ConfigPartBase saved) Response.Headers["X-Loaded-Fingerprint"] = ConfigService.Fingerprint(saved);
            // The form's settings of the page aren't the popup's
            ModelState.Clear();
            var fields = Partial($"/Pages/Shared/ConfigFields/_{configuration.GetType().Name}Fields.cshtml", configuration);
            fields.ViewData.TemplateInfo.HtmlFieldPrefix = ActionConfigPrefix;
            return fields;
        }

        // The popup's OK: its fields onto the configuration, checked as the configuration's page checks them; the configuration,
        // its text and whether it differs from the one saved, or the errors with the fields they're of
        public async Task<IActionResult> OnPostTakeActionConfigAsync(ActionType type, string? name, string? edited)
        {
            AppConfig = this.LoadSettings(ConfigService);
            var (section, configuration, error) = ActionConfigOf(type, name, edited);
            if (configuration == null) return JsonContent(new { errors = new[] { error }, fields = Array.Empty<string>() });
            ModelState.Clear();
            await TryUpdateModelAsync(configuration, configuration.GetType(), ActionConfigPrefix);
            var invalid = ModelState.Where(entry => entry.Value!.Errors.Count > 0).ToList();
            var errors = invalid.SelectMany(entry => entry.Value!.Errors.Select(error => error.ErrorMessage)).ToList();
            if (errors.Count == 0)
            {
                try { configuration.Validate(); }
                catch (InvalidDataException ex) { errors.Add(ex.Message); }
            }
            if (errors.Count > 0) return JsonContent(new { errors, fields = invalid.Select(entry => entry.Key).ToList() });
            var saved = AppConfig?.EntriesOf(section!).GetValueOrDefault(name!);
            return JsonContent(new
            {
                configuration = JObject.FromObject(configuration),
                text = TextOf(section!, configuration),
                changed = saved == null || ConfigService.Fingerprint(configuration) != ConfigService.Fingerprint(saved)
            });
        }

        // With the configurations' own JSON, as they're saved
        private ContentResult JsonContent(object value) => Content(JsonConvert.SerializeObject(value), "application/json");

        protected override string? TakeSettingsSentApart(ImportConfig config)
        {
            if (RulesAsJson != null)
            {
                List<ImportRule>? rules;
                try { rules = JsonConvert.DeserializeObject<List<ImportRule>>(RulesAsJson); }
                catch (JsonException) { rules = null; }
                if (rules == null || rules.Any(rule => rule == null)) return "The rules couldn't be read.";
                config.Rules.Clear();
                config.Rules.AddRange(rules);
            }
            if (ActionsAsJson != null)
            {
                var (actions, error) = ActionsSent(ActionsAsJson);
                if (actions == null) return error;
                config.Actions.Clear();
                config.Actions.AddRange(actions);
            }
            return EditedConfigs.Error;
        }

        // The list sends a row without a type, or without the configuration its type needs, as it is, so the error can name it. A
        // type the list doesn't offer is left to the configuration's check, which says why.
        private static (List<FDR.Tools.Library.Action>?, string?) ActionsSent(string json)
        {
            const string unreadable = "The actions couldn't be read.";
            JArray items;
            try { items = JArray.Parse(json); }
            catch (JsonException) { return (null, unreadable); }
            var actions = new List<FDR.Tools.Library.Action>();
            foreach (var (item, number) in items.Select((item, index) => (item, index + 1)))
            {
                if (item is not JObject fields) return (null, unreadable);
                if (fields[nameof(FDR.Tools.Library.Action.Type)] is not JValue { Type: JTokenType.String } type || string.IsNullOrEmpty((string?)type))
                    return (null, $"Choose a type for action {number}.");
                FDR.Tools.Library.Action? action;
                try { action = fields.ToObject<FDR.Tools.Library.Action>(); }
                catch (JsonException) { action = null; }
                if (action == null) return (null, unreadable);
                if (ImportConfig.ActionTypesOfImport.Contains(action.Type) && FDR.Tools.Library.Action.SectionOf(action.Type) != null && string.IsNullOrWhiteSpace(action.Config))
                    return (null, $"Choose a configuration for action {number}.");
                actions.Add(action);
            }
            return (actions, null);
        }

        [BindProperty]
        public Boolean IsDateFormatVisible => !(ImportConfig.DestStructure == FolderStructure.year_month_day || ImportConfig.DestStructure == FolderStructure.year_month);

        [DisplayName("Overwrite existing folders")]
        [BindProperty]
        public bool Force { get; set; } = false;

        [DisplayName("Run no actions")]
        [BindProperty]
        public bool NoActions { get; set; } = false;

        [DisplayName("Verbose output")]
        [BindProperty]
        public bool Verbose { get; set; } = false;

        [Required(ErrorMessage = "Folder is empty!")]
        [PageRemote(AdditionalFields = "__RequestVerificationToken", HttpMethod = "POST", PageHandler = "ValidateFolder", ErrorMessage = "Folder doesn't exist!")]
        [BindProperty]
        public string? Folder { get; set; }

        public void OnGet()
        {
            Console.WriteLine("ImportModel.OnGet...");
            ImportConfig = LoadSelected(Request.Query["config"]);
        }

        // What the line under the destination root shows: its folder on this computer, or why a run can't fill in its variables
        public sealed record FolderOnThisComputer(string? Folder, string? Error);

        // None for a destination root without variables, which is its own folder
        public FolderOnThisComputer? DestRootOnThisComputer(string? destRoot)
        {
            if (destRoot == null || destRoot.IndexOfAny(['<', '>']) < 0) return null;
            try
            {
                return new FolderOnThisComputer(new ImportConfig() { DestRoot = destRoot }.CopyForRun(AppConfig ?? new AppConfig()).DestRoot, null);
            }
            catch (InvalidDataException ex)
            {
                return new FolderOnThisComputer(null, ex.Message);
            }
        }

        public JsonResult OnGetDestRootOnThisComputer(string? destRoot)
        {
            AppConfig = this.LoadSettings(ConfigService);
            return new JsonResult(DestRootOnThisComputer(destRoot));
        }

        // The folder picked for the destination root, written with the variable whose folder holds it
        public ContentResult OnGetDestRootPicked(string folder, string? destRoot)
        {
            AppConfig = this.LoadSettings(ConfigService);
            return Content((AppConfig ?? new AppConfig()).FolderWrittenWithVariable(folder, destRoot));
        }

        public JsonResult OnPostValidateFolder()
        {
            var folder = new DirectoryInfo(Folder!);
            return new JsonResult(folder.Exists);
        }

        public async Task<IActionResult> OnPostAsync()
        {
            Console.WriteLine("ImportModel.OnPost...");
            AppConfig = this.LoadSettings(ConfigService);

            if (!ModelState.IsValid)
            {
                Console.WriteLine("ImportModel.OnPost ModelState is NOT valid!!!");
                return Page();
            }

            // The form's settings, rules and actions onto the selected configuration
            if (await BindOntoSelectedAsync() is not ImportConfig config) return Page();
            ImportConfig = config;

            try { ImportConfig.Validate(); }
            catch (Exception ex)
            {
                ModelState.AddModelError("ImportConfig", ex.Message ?? "Invalid import configuration!");
                return Page();
            }

            var folder = new DirectoryInfo(Folder!);
            if (!folder.Exists)
            {
                ModelState.AddModelError("Folder", "Folder doesn't exist!");
                return Page();
            }
            if (folder.Name != "DCIM")
            {
                ModelState.AddModelError("Folder", "The given import folder is not a DCIM folder!");
                return Page();
            }

            Console.WriteLine("ImportModel.OnPost ModelState is valid...");

            Console.WriteLine("");
            Console.WriteLine($"Selected config: {ConfigKey}");
            Console.WriteLine($"Name: {ImportConfig.Name}");
            Console.WriteLine($"File filter: {ImportConfig.FileFilter}");
            Console.WriteLine($"Hash: {ImportConfig.Hash}");
            Console.WriteLine($"Convert: {ImportConfig.Convert}");
            Console.WriteLine($"Dest root: {ImportConfig.DestRoot}");
            Console.WriteLine($"Dest structure: {ImportConfig.DestStructure}");
            Console.WriteLine($"Date format: {ImportConfig.DateFormat}");
            Console.WriteLine($"Folder: {Folder}");
            Console.WriteLine($"Force: {Force}");
            Console.WriteLine($"Run no actions: {NoActions}");
            Console.WriteLine($"Verbose output: {Verbose}");

            // The page's own copy, so the saved configuration keeps its actions
            if (NoActions) config.Actions.Clear();

            // The destination root with this computer's values of its variables
            ImportConfig forRun;
            try { forRun = config.CopyForRun(AppConfig ?? new AppConfig()); }
            catch (InvalidDataException ex)
            {
                ModelState.AddModelError("ImportConfig", ex.Message);
                return Page();
            }

            // The folder and the configuration are given, so the wizard's questions aren't needed. The run takes the settings when
            // it starts, for the configurations the actions name; if the configurations file is broken, only this run fails, showing why.
            // The actions' configurations edited on the page are run as they are, saved or not
            var settings = ConfigService;
            var force = Force;
            var edited = EditedConfigsShown;
            return this.StartRun(Runs, Operation.Import, new[] { folder.FullName, forRun.DestRoot! }, Verbose, (reporter, token) =>
                new Import(reporter, new ActionRunner(edited.Count == 0 ? settings.Current : settings.Current.With(edited), reporter)).ImportFiles(folder, forRun, force, token));
        }
    }
}
