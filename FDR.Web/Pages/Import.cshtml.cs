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

        // The configurations each action type can name, for the list's dropdowns, each a name and the text the Settings page's tab
        // shows next to it; none for a type that names none
        public string ConfigsOfActionTypes => JsonConvert.SerializeObject(ImportConfig.ActionTypesOfImport.ToDictionary(type => type.ToString(),
            type => FDR.Tools.Library.Action.SectionOf(type) is string section ? ConfigsOf(section) : null));

        private List<string?[]> ConfigsOf(string section)
        {
            var textOf = SettingsModel.ConfigTabs.Single(tab => tab.Section == section).SecondColumnOf;
            return AppConfig?.EntriesOf(section).Select(entry => new[] { entry.Key, textOf?.Invoke(entry.Value) }).ToList() ?? new List<string?[]>();
        }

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
            return null;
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
            var settings = ConfigService;
            var force = Force;
            return this.StartRun(Runs, Operation.Import, new[] { folder.FullName, forRun.DestRoot! }, Verbose, (reporter, token) =>
                new Import(reporter, new ActionRunner(settings.Current, reporter)).ImportFiles(folder, forRun, force, token));
        }
    }
}
