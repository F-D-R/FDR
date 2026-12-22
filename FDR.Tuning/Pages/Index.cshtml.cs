using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FDR.Tuning.Pages
{
    public class IndexModel : PageModel
    {
        private readonly WorkFolder workFolder;

        public IndexModel(WorkFolder workFolder)
        {
            this.workFolder = workFolder;
        }

        public string? Error { get; private set; }

        // Null when no work folder is chosen
        public string? WorkFolderPath { get; private set; }

        public int UnreadableLines { get; private set; }

        public string? SamplesFilePath { get; private set; }

        // Null without samples
        public SampleTotals? Totals { get; private set; }

        public SampleCounts? Counts { get; private set; }

        public void OnGet()
        {
            try
            {
                var store = workFolder.Open();
                if (store == null) return;
                WorkFolderPath = store.WorkFolderPath;
                SamplesFilePath = store.FilePath;
                var samples = store.Load();
                UnreadableLines = samples.UnreadableLines;
                if (samples.Photos.Count == 0) return;
                Totals = SampleTotals.Of(samples, FilesIn(store.CopiesFolderPath), FilesIn(store.PicturesFolderPath).Keys.ToHashSet());
                Counts = SampleCounts.Of(samples);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Error = ex.Message;
            }
        }

        public IActionResult OnPostDeleteSkipped()
        {
            try
            {
                workFolder.Open()?.DeleteCopiesOfSkipped();
                return RedirectToPage();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Error = ex.Message;
                return Page();
            }
        }

        public static string NumberOf(long number) => number.ToString("N0", CultureInfo.InvariantCulture);

        private static Dictionary<string, long> FilesIn(string folderPath) =>
            Directory.Exists(folderPath) ? new DirectoryInfo(folderPath).EnumerateFiles().ToDictionary(file => file.Name, file => file.Length) : [];
    }
}
