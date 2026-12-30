using System.Globalization;
using FDR.Tools.Library;
using FDR.Web.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FDR.Web.Pages
{
    public class LibraryModel : PageModel
    {
        private const string CantRun = "The library can't be updated, as the variables of its folders can't be loaded";

        private readonly Runs runs;
        private readonly ConfigService configService;
        private readonly LibraryBackups backups;
        private readonly LibraryCache library;

        public LibraryModel(Runs runs, ConfigService configService, LibraryBackups backups, LibraryCache library)
        {
            this.runs = runs;
            this.configService = configService;
            this.backups = backups;
            this.library = library;
        }

        // Empty for the whole library
        [PageRemote(AdditionalFields = "__RequestVerificationToken", HttpMethod = "POST", PageHandler = "ValidateFolder", ErrorMessage = "Folder doesn't exist!")]
        [BindProperty]
        public string? Folder { get; set; }

        public IReadOnlyList<LibraryFolder> Folders { get; private set; } = [];

        // Why the library can't be opened
        public string? Error { get; private set; }

        public string? LibraryPath { get; private set; }

        public LibraryCondition Condition { get; private set; }

        // Of the backup folder, for a library without pictures, null if it has none
        public LibraryBackupFile? BackupFile { get; private set; }

        // The user decides what the library starts from, before an update can fill it
        public bool HasToBeStarted => Condition == LibraryCondition.Damaged || Condition == LibraryCondition.NotThere && BackupFile != null;

        // What was done with the library by the button that opened the page
        [TempData]
        public string? StartedNote { get; set; }

        [TempData]
        public string? StartError { get; set; }

        public bool HasBackupFolder { get; private set; }

        public bool IsBackupBeingMade { get; private set; }

        // Null while the library has nothing to back up
        public LibraryBackupState? Backup { get; private set; }

        // With the folder of a link, e.g. of the page Problems
        public async Task OnGetAsync(string? folder)
        {
            if (!await this.FillInAsync(runs, Operation.Library)) Folder = folder;
            this.LoadSettings(configService, CantRun);
            ReadLibrary();
        }

        // The backup's part of the page alone
        public IActionResult OnGetBackup()
        {
            ReadLibrary();
            return Partial("_LibraryBackup", this);
        }

        public IActionResult OnPostReplaceBackup()
        {
            backups.ReplaceAnother();
            return Redirect("/Library");
        }

        public IActionResult OnPostStartFromBackup() => Start(start => start.FromTheBackup(), "The library was started from its backup.");

        public IActionResult OnPostStartEmpty() => Start(start => start.Empty(), "The library is empty now. Update a folder to add it.");

        private RedirectResult Start(Func<LibraryStart, string?> start, string note)
        {
            try
            {
                var keptPath = start(configService.LibraryStart);
                StartedNote = keptPath == null ? note : $"{note} The file it had before is {keptPath} now. You can delete it if you don't need it.";
                // The backup is this library's from now on
                backups.Make();
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                StartError = $"The library couldn't be started: {ex.Message}";
            }
            return Redirect("/Library");
        }

        public JsonResult OnPostValidateFolder() => new(Directory.Exists(Folder));

        // What an update would do with the folder besides updating it, as the page shows it under the field, empty for nothing
        public JsonResult OnGetPlace(string? folder)
        {
            try
            {
                if (!Path.IsPathFullyQualified(folder ?? "") || !Directory.Exists(folder)) return new JsonResult("");
                return new JsonResult(new LibraryFolders(configService.Current).PartsOfNew(configService.LibraryPath, new DirectoryInfo(folder)) switch
                {
                    null => "",
                    { Count: 0 } => "This folder isn't in the library yet. Update will add it.",
                    var parts => $"This folder isn't in the library yet. Update will add it, and {string.Join(" and ", parts)} {(parts.Count == 1 ? "becomes" : "become")} part of it."
                });
            }
            // The page shows these when it's opened or sent
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                return new JsonResult("");
            }
        }

        public IActionResult OnPost()
        {
            var configurations = this.LoadSettings(configService, CantRun);
            ReadLibrary();
            var folder = string.IsNullOrWhiteSpace(Folder) ? null : new DirectoryInfo(Folder.Trim());
            if (folder is { Exists: false }) ModelState.AddModelError(nameof(Folder), "Folder doesn't exist!");
            if (folder == null && Folders.Count == 0 && Error == null) ModelState.AddModelError(nameof(Folder), "Choose the first folder to add to the library.");
            if (!ModelState.IsValid || configurations == null || Error != null || HasToBeStarted) return Page();

            var libraryPath = configService.LibraryPath;
            var folders = folder == null ? new LibraryFolders(configurations).ReachableIn(libraryPath) : [folder.FullName];
            return this.StartRun(runs, Operation.Library, folders, (reporter, token) => new LibraryUpdate(reporter, configurations, libraryPath).Update(folder, token));
        }

        // On this computer's clock
        public string TextOf(DateTime utc) => utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

        private void ReadLibrary()
        {
            try
            {
                LibraryPath = configService.LibraryPath;
                var backup = configService.LibraryBackup;
                HasBackupFolder = backup != null;
                Condition = configService.LibraryStart.ConditionBy(library);
                if (Condition != LibraryCondition.Damaged)
                {
                    Folders = LibraryFolders.Read(LibraryPath);
                    // Asked first, so the state is of the one that's done
                    IsBackupBeingMade = backups.IsBeingMade;
                    Backup = backup?.State();
                }
                if (Condition != LibraryCondition.Works) BackupFile = backup?.Find();
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                Error = ex.Message;
            }
        }
    }
}
