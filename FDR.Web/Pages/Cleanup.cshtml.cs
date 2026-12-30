using FDR.Tools.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace FDR.Web.Pages
{
    public class CleanupModel : PageModel
    {
        private readonly Runs Runs;
        private readonly ConfigService ConfigService;

        public CleanupModel(Runs runs, ConfigService configService)
        {
            Runs = runs;
            ConfigService = configService;
        }

        [Required(ErrorMessage = "Folder is empty!")]
        [PageRemote(AdditionalFields = "__RequestVerificationToken", HttpMethod = "POST", PageHandler = "ValidateFolder", ErrorMessage = "Folder doesn't exist!")]
        [BindProperty]
        public string? Folder { get; set; }

        [DisplayName("Simulate (nothing is deleted)")]
        [BindProperty]
        public bool Simulate { get; set; } = false;

        public List<ConfigSyncMessage> SyncMessages { get; private set; } = [];

        private const string CantRun = "Cleanup can't run, as the JPG and RAW folders can't be loaded";

        // Synced first, as the JPG and RAW folders are shared; a configurations file that can't be loaded is shown at once
        public async Task OnGetAsync()
        {
            Console.WriteLine("CleanupModel.OnGet...");
            await this.FillInAsync(Runs, Operation.Cleanup);
            SyncMessages = ConfigSync.MessagesOf(ConfigService.Sync());
            this.LoadSettings(ConfigService, CantRun);
        }

        public JsonResult OnPostValidateFolder()
        {
            var folder = new DirectoryInfo(Folder!);
            return new JsonResult(folder.Exists);
        }

        public IActionResult OnPost()
        {
            Console.WriteLine("CleanupModel.OnPost...");
            // The JPG and RAW folders decide what's deleted, so without the configurations it doesn't run (the error is shown)
            var configurations = this.LoadSettings(ConfigService, CantRun);

            if (!ModelState.IsValid || configurations == null)
            {
                Console.WriteLine("CleanupModel.OnPost ModelState is NOT valid!");
                return Page();
            }

            var folder = new DirectoryInfo(Folder!);
            if (!folder.Exists)
            {
                ModelState.AddModelError("Folder", "Folder doesn't exist!");
                return Page();
            }

            Console.WriteLine("CleanupModel.OnPost ModelState is valid...");

            Console.WriteLine("");
            Console.WriteLine($"Folder: {Folder}");
            Console.WriteLine($"Simulate: {Simulate}");

            var simulate = Simulate;
            return this.StartRun(Runs, Operation.Cleanup, new[] { folder.FullName }, (reporter, token) => new Raw(reporter, configurations).CleanupFolder(folder, simulate, token));
        }
    }
}
