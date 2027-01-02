using FDR.Tools.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Newtonsoft.Json;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace FDR.Web.Pages
{
    public class MeasureModel : PageModel
    {
        private readonly Runs Runs;
        private readonly ConfigService ConfigService;

        public MeasureModel(Runs runs, ConfigService configService, Platform platform)
        {
            Runs = runs;
            ConfigService = configService;
            Platform = platform;
        }

        public Platform Platform { get; }

        [Required(ErrorMessage = "Folder is empty!")]
        [PageRemote(AdditionalFields = "__RequestVerificationToken", HttpMethod = "POST", PageHandler = "ValidateFolder", ErrorMessage = "Folder doesn't exist!")]
        [BindProperty]
        public string? Folder { get; set; }

        [DisplayName(Measure.MeasureAgainName)]
        [BindProperty]
        public bool Force { get; set; } = false;

        // The page's options as its script sends them, each setting with its text
        [BindProperty]
        public string? Options { get; set; }

        public sealed record Option(string? Setting, string? Value);

        public List<ConfigSyncMessage> SyncMessages { get; private set; } = [];

        // The file's settings with the page's options, which the page shows; null without the configurations
        public RateSettings? Settings { get; private set; }

        // What the AI model's folder holds, so the page greys its switch while the model can't be used
        public AiModelState? AiModelState => Settings == null ? null : aiModelState ??= AiModel.Check(Platform, Settings.AiModel.Folder);

        private AiModelState? aiModelState;

        private const string CantRun = "Measure can't run, as its settings and the JPG and RAW folders can't be loaded";

        // Synced first, as Measure's settings and the JPG and RAW folders are shared; a configurations file that can't be loaded is
        // shown at once
        public async Task OnGetAsync()
        {
            Console.WriteLine("MeasureModel.OnGet...");
            await this.FillInAsync(Runs, Operation.Measure);
            SyncMessages = ConfigSync.MessagesOf(ConfigService.Sync());
            Settings = this.LoadSettings(ConfigService, CantRun)?.RateSettings;
            // The options of the run the page was filled in from, or the file's when they can't be used any more
            if (Settings != null && ChangesOf(Settings) is { } changes) Settings = RateSettingFields.With(Settings, changes);
        }

        public JsonResult OnPostValidateFolder()
        {
            var folder = new DirectoryInfo(Folder!);
            return new JsonResult(folder.Exists);
        }

        // The run gets settings of its own, the file's as they are now with the page's options, so runs side by side can each have
        // theirs; Measure can't make them from scratch, so without the configurations it doesn't run (the error is shown)
        public IActionResult OnPost()
        {
            Console.WriteLine("MeasureModel.OnPost...");
            var configurations = this.LoadSettings(ConfigService, CantRun);
            if (configurations == null) return Page();

            var changes = ChangesOf(configurations.RateSettings);
            if (changes == null)
            {
                Settings = configurations.RateSettings;
                ModelState.AddModelError(nameof(Options), "Measure didn't run, as the page's options couldn't be read.");
                return Page();
            }
            var settings = RateSettingFields.With(configurations.RateSettings, changes);
            Settings = settings;
            foreach (var error in RateSettingFields.ErrorsWith(configurations.RateSettings, changes)) ModelState.AddModelError(nameof(Options), error);

            if (!ModelState.IsValid)
            {
                Console.WriteLine("MeasureModel.OnPost ModelState is NOT valid!");
                return Page();
            }

            var folder = new DirectoryInfo(Folder!);
            if (!folder.Exists)
            {
                ModelState.AddModelError("Folder", "Folder doesn't exist!");
                return Page();
            }

            Console.WriteLine("MeasureModel.OnPost ModelState is valid...");

            Console.WriteLine("");
            Console.WriteLine($"Folder: {Folder}");
            Console.WriteLine($"{Measure.MeasureAgainName}: {Force}");
            Console.WriteLine($"Options: {Options}");

            var folders = JpgAndRawFolders.Of(configurations);
            var force = Force;
            return this.StartRun(Runs, Operation.Measure, new[] { folder.FullName }, (reporter, token) => new Measure(reporter, Platform, folders, settings).MeasureFolder(folder, force, token));
        }

        // Null when they can't be read: not the page's (a setting unknown, a value that isn't the setting's, or one that can't be
        // changed here, e.g. FastStone's marks off Windows, whose fields the page doesn't send)
        private List<RateSettingChange>? ChangesOf(RateSettings settings)
        {
            if (string.IsNullOrEmpty(Options)) return [];
            List<Option>? options;
            try { options = JsonConvert.DeserializeObject<List<Option>>(Options); }
            catch (JsonException) { return null; }
            if (options == null) return null;

            var changes = new List<RateSettingChange>();
            foreach (var option in options)
            {
                if (option?.Setting is not { } setting || RateSettingFields.Of(setting) is not { } field || !field.CanBeChanged(settings, Platform.IsWindows)) return null;
                var value = field.ValueOf(option.Value, out var error);
                if (error != null) return null;
                changes.Add(new RateSettingChange(setting, value, field.ValueIn(settings)));
            }
            return changes;
        }
    }
}
