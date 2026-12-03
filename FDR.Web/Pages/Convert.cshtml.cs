using FDR.Tools.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace FDR.Web.Pages
{
    public class ConvertModel : PageModel
    {
        private readonly Runs Runs;
        private readonly ConfigService ConfigService;

        public ConvertModel(Runs runs, ConfigService configService)
        {
            Runs = runs;
            ConfigService = configService;
        }

        public AppConfig? AppConfig { get; set; }

        [BindProperty]
        public string? ConfigKey { get; set; }

        [BindProperty]
        public ConvertConfig ConvertConfig { get; set; } = new ConvertConfig();

        [DisplayName("Verbose output")]
        [BindProperty]
        public bool Verbose { get; set; } = false;

        [Required(ErrorMessage = "Folder is empty!")]
        [PageRemote(AdditionalFields = "__RequestVerificationToken", HttpMethod = "POST", PageHandler = "ValidateFolder", ErrorMessage = "Folder doesn't exist!")]
        [BindProperty]
        public string? Folder { get; set; }

        public void OnGet()
        {
            Console.WriteLine("ConvertModel.OnGet...");
            try
            {
                AppConfig = ConfigService.Current;
            }
            catch { }

            // The dropdown offers only existing names, so an unknown name (from a typed URL) simply gets the default config
            ConfigKey = Request.Query["config"];
            if (AppConfig != null && !string.IsNullOrWhiteSpace(ConfigKey))
            {
                ConvertConfig = AppConfig.ConvertConfigs.Where(d => string.Equals(d.Key, ConfigKey, StringComparison.OrdinalIgnoreCase)).FirstOrDefault().Value?.Clone() ?? new ConvertConfig();
            }
        }

        public JsonResult OnPostValidateFolder()
        {
            var folder = new DirectoryInfo(Folder!);
            return new JsonResult(folder.Exists);
        }

        public IActionResult OnPost()
        {
            Console.WriteLine("ConvertModel.OnPost...");

            if (!ModelState.IsValid)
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
            Console.WriteLine($"Verbose output: {Verbose}");

            var config = ConvertConfig;
            return this.StartRun(Runs, Operation.Convert, new[] { folder.FullName }, Verbose, (reporter, token) => new Conversion(reporter).ConvertFilesInFolder(folder, config, null, token));
        }
    }
}
