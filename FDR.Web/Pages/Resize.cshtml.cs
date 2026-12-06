using FDR.Tools.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace FDR.Web.Pages
{
    public class ResizeModel : ConfigPageModel<ResizeConfig>
    {
        private readonly Runs Runs;

        public ResizeModel(Runs runs, ConfigService configService) : base(configService)
        {
            Runs = runs;
        }

        [BindProperty]
        public ResizeConfig ResizeConfig { get; set; } = new ResizeConfig();

        protected override ResizeConfig Config { get => ResizeConfig; set => ResizeConfig = value; }

        public override string ConfigPropertyName => nameof(ResizeConfig);

        protected override Dictionary<string, ResizeConfig> ConfigsOf(AppConfig appConfig) => appConfig.ResizeConfigs;

        public override string Section => nameof(AppConfig.ResizeConfigs);

        public override string TypeName => "resize";

        // The dropdown's and the Settings page's, so they show the same, e.g. "Fit in 1920 x 1080"
        public static string SizeOf(ResizeConfig config) => $"{config.ResizeMethod.GetDisplayName()} {config.MaxWidth} x {config.MaxHeight}";

        [DisplayName("Overwrite existing files")]
        [BindProperty]
        public bool Force { get; set; } = false;

        [DisplayName("Verbose output")]
        [BindProperty]
        public bool Verbose { get; set; } = false;

        [Required(ErrorMessage = "Folder is empty!")]
        [PageRemote(AdditionalFields = "__RequestVerificationToken", HttpMethod = "POST", PageHandler = "ValidateFolder", ErrorMessage = "Folder doesn't exist!")]
        [BindProperty]
        public string? Folder { get; set; }

        public void OnGet()
        {
            Console.WriteLine("ResizeModel.OnGet...");
            ResizeConfig = LoadSelected(Request.Query["config"]);
        }

        public JsonResult OnPostValidateFolder()
        {
            var folder = new DirectoryInfo(Folder!);
            return new JsonResult(folder.Exists);
        }

        public IActionResult OnPost()
        {
            Console.WriteLine("ResizeModel.OnPost...");
            AppConfig = this.LoadSettings(ConfigService);

            if (!ModelState.IsValid)
            {
                Console.WriteLine("ResizeModel.OnPost ModelState is NOT valid!!!");
                return Page();
            }

            try { ResizeConfig.Validate(); }
            catch (Exception ex)
            {
                ModelState.AddModelError("ResizeConfig", ex.Message ?? "Invalid resize configuration!");
                return Page();
            }

            var folder = new DirectoryInfo(Folder!);
            if (!folder.Exists)
            {
                ModelState.AddModelError("Folder", "Folder doesn't exist!");
                return Page();
            }

            Console.WriteLine("ResizeModel.OnPost ModelState is valid...");

            Console.WriteLine("");
            Console.WriteLine($"Selected config: {ConfigKey}");
            Console.WriteLine($"File filter: {ResizeConfig.FileFilter}");
            Console.WriteLine($"Filename pattern: {ResizeConfig.FilenamePattern}");
            Console.WriteLine($"Filename case: {ResizeConfig.FilenameCase}");
            Console.WriteLine($"Extension case: {ResizeConfig.ExtensionCase}");
            Console.WriteLine($"Stop on error: {ResizeConfig.StopOnError}");
            Console.WriteLine($"Folder: {Folder}");
            Console.WriteLine($"Force: {Force}");
            Console.WriteLine($"Verbose output: {Verbose}");

            var config = ResizeConfig;
            var force = Force;
            return this.StartRun(Runs, Operation.Resize, new[] { folder.FullName }, Verbose, (reporter, token) => new Resize(reporter).ResizeFilesInFolder(folder, config, null, force, token));
        }
    }
}
