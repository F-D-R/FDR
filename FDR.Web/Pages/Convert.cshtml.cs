using FDR.Tools.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using System.ComponentModel.DataAnnotations;

namespace FDR.Web.Pages
{
    public class ConvertModel : ConfigPageModel<ConvertConfig>
    {
        private readonly Runs Runs;

        public ConvertModel(Runs runs, ConfigService configService) : base(configService)
        {
            Runs = runs;
        }

        [BindProperty]
        public ConvertConfig ConvertConfig { get; set; } = new ConvertConfig();

        protected override ConvertConfig Config { get => ConvertConfig; set => ConvertConfig = value; }

        public override string ConfigPropertyName => nameof(ConvertConfig);

        protected override Dictionary<string, ConvertConfig> ConfigsOf(AppConfig appConfig) => appConfig.ConvertConfigs;

        public override string Section => nameof(AppConfig.ConvertConfigs);

        public override string TypeName => "convert";

        [Required(ErrorMessage = "Folder is empty!")]
        [PageRemote(AdditionalFields = "__RequestVerificationToken", HttpMethod = "POST", PageHandler = "ValidateFolder", ErrorMessage = "Folder doesn't exist!")]
        [BindProperty]
        public string? Folder { get; set; }

        public async Task OnGetAsync()
        {
            Console.WriteLine("ConvertModel.OnGet...");
            await LoadPageAsync(Runs, Operation.Convert);
        }

        public JsonResult OnPostValidateFolder()
        {
            var folder = new DirectoryInfo(Folder!);
            return new JsonResult(folder.Exists);
        }

        public IActionResult OnPost()
        {
            Console.WriteLine("ConvertModel.OnPost...");
            AppConfig = this.LoadSettings(ConfigService);

            if (!this.FormIsValid())
            {
                Console.WriteLine("ConvertModel.OnPost ModelState is NOT valid!!!");
                return Page();
            }

            try { ConvertConfig.Validate(); }
            catch (Exception ex)
            {
                ModelState.AddModelError("ConvertConfig", ex.Message ?? "Invalid convert configuration!");
                return Page();
            }

            var folder = new DirectoryInfo(Folder!);
            if (!folder.Exists)
            {
                ModelState.AddModelError("Folder", "Folder doesn't exist!");
                return Page();
            }

            Console.WriteLine("ConvertModel.OnPost ModelState is valid...");

            Console.WriteLine("");
            Console.WriteLine($"Selected config: {ConfigKey}");
            Console.WriteLine($"File filter: {ConvertConfig.FileFilter}");
            Console.WriteLine($"Filename pattern: {ConvertConfig.FilenamePattern}");
            Console.WriteLine($"Filename case: {ConvertConfig.FilenameCase}");
            Console.WriteLine($"Extension case: {ConvertConfig.ExtensionCase}");
            Console.WriteLine($"Copy EXIF: {ConvertConfig.CopyExif}");
            Console.WriteLine($"Hash: {ConvertConfig.Hash}");
            Console.WriteLine($"Stop on error: {ConvertConfig.StopOnError}");
            Console.WriteLine($"Folder: {Folder}");

            var config = ConvertConfig;
            return this.StartRun(Runs, Operation.Convert, new[] { folder.FullName }, (reporter, token) => new Conversion(reporter).ConvertFilesInFolder(folder, config, null, token));
        }
    }
}
