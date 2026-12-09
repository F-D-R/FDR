using FDR.Tools.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Newtonsoft.Json;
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

        protected override string? TakeSettingsSentApart(ImportConfig config)
        {
            if (RulesAsJson == null) return null;
            List<ImportRule>? rules;
            try { rules = JsonConvert.DeserializeObject<List<ImportRule>>(RulesAsJson); }
            catch (JsonException) { rules = null; }
            if (rules == null || rules.Any(rule => rule == null)) return "The rules couldn't be read.";
            config.Rules.Clear();
            config.Rules.AddRange(rules);
            return null;
        }

        [BindProperty]
        public Boolean IsDateFormatVisible => !(ImportConfig.DestStructure == FolderStructure.year_month_day || ImportConfig.DestStructure == FolderStructure.year_month);

        [DisplayName("Overwrite existing folders")]
        [BindProperty]
        public bool Force { get; set; } = false;

        [DisplayName("Run no actions")]
        [BindProperty]
        public bool NoActions { get; set; } = false;

        // The form doesn't send the actions, so a run and a save take the selected configuration's as saved; the page shows
        // those, also when it's shown again after a refused run or save, whose configuration has only the form's settings
        public IReadOnlyList<FDR.Tools.Library.Action> ActionsOfSelected => (Find(ConfigKey)?.Value ?? new ImportConfig()).Actions;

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

            // With the selected configuration's actions, which the form doesn't send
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
