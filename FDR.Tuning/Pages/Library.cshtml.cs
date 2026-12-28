using System.Globalization;
using FDR.Tools.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FDR.Tuning.Pages
{
    public class LibraryModel : PageModel
    {
        private readonly TuningSettingsFile settingsFile;
        private readonly WorkFolder workFolder;
        private readonly LibraryCollector collector;

        public LibraryModel(TuningSettingsFile settingsFile, WorkFolder workFolder, LibraryCollector collector)
        {
            this.settingsFile = settingsFile;
            this.workFolder = workFolder;
            this.collector = collector;
        }

        public string? Error { get; private set; }

        // Whether the work folder and a sample folder are chosen, without which nothing can be collected
        public bool IsSetUp { get; private set; }

        public string? ListFilePath { get; private set; }

        public PhotoLibrary Library { get; private set; } = PhotoLibrary.None;

        // Null while the list is empty
        public LibraryStatistics? Statistics { get; private set; }

        public IReadOnlyDictionary<LibraryProperty, string> Chosen { get; private set; } = new Dictionary<LibraryProperty, string>();

        // The first and the last day of the photos counted, e.g. of a trip
        [BindProperty(SupportsGet = true)]
        public DateOnly? From { get; set; }

        [BindProperty(SupportsGet = true)]
        public DateOnly? To { get; set; }

        public bool IsAnythingChosen => Chosen.Count > 0 || From != null || To != null;

        public IReadOnlyList<string> Unreadable { get; private set; } = [];

        public CollectorStatus Status => collector.Status;

        public void OnGet()
        {
            Chosen = Enum.GetValues<LibraryProperty>().Where(property => !string.IsNullOrEmpty(Request.Query[property.ToString()])).ToDictionary(property => property, property => Request.Query[property.ToString()].ToString());
            try
            {
                IsSetUp = settingsFile.Load().Settings.SampleFolders.Count > 0;
                if (workFolder.OpenLibrary() is not { } list)
                {
                    IsSetUp = false;
                    return;
                }
                ListFilePath = list.FilePath;
                Library = list.Load();
                if (Library.Folders.Count == 0) return;
                Statistics = LibraryCounts.Of(Library, new LibraryFilter() { From = From, To = To, Values = Chosen });
                Unreadable = Library.Folders.Values.SelectMany(folder => folder.Photos.Where(photo => photo.Error != null).Select(photo => $"{folder.Folder}/{photo.Name}: {photo.Error}")).Order(StringComparer.Ordinal).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Error = ex.Message;
            }
        }

        public IActionResult OnPostStart()
        {
            collector.Start();
            return RedirectToPage();
        }

        public IActionResult OnPostStop()
        {
            collector.Stop();
            return RedirectToPage();
        }

        // What library.js shows each second while a run is on
        public IActionResult OnGetStatus()
        {
            var status = collector.Status;
            var percent = status.State == CollectorState.Reading ? ProgressPercent.Of(status.Read, status.ToRead) : 0;
            return new JsonResult(new
            {
                isRunning = status.IsRunning,
                percent,
                counts = status.State == CollectorState.Reading ? $"{IndexModel.NumberOf(status.Read)} / {IndexModel.NumberOf(status.ToRead)} = {percent}%" : "",
                time = Common.GetTimeString(status.Elapsed) + (status.Remaining is { } remaining ? $" (-{Common.GetTimeString(remaining)})" : ""),
                text = TextOf(status)
            });
        }

        // The run in a sentence or two, while it's on and after it
        public static string TextOf(CollectorStatus status)
        {
            var notListed = status.FoldersNotListed.Count == 0 ? "" : $" {CountOf(status.FoldersNotListed.Count, "folder")} couldn't be opened, the first one: {status.FoldersNotListed[0]}";
            var unreadable = status.Unreadable == 0 ? "" : $" {CountOf(status.Unreadable, "photo")} couldn't be read.";
            var turned = status.SamplesTurned == 0 ? "" : $" {CountOf(status.SamplesTurned, "sample")} turned as the photos are.";
            var read = $"{CountOf(status.Read, "photo")} read";
            return status switch
            {
                { State: CollectorState.NotStarted } => "",
                { Away: { } away } => $"{away} can't be reached just now: waiting for it.",
                { State: CollectorState.Listing } => $"Counting the photos first: {CountOf(status.Photos, "file")} in {CountOf(status.Folders, "folder")} so far.",
                { State: CollectorState.Reading } => $"{CountOf(status.Photos, "photo")} found in {CountOf(status.Folders, "folder")}, {IndexModel.NumberOf(status.ToRead)} of them new or changed. {(status.Folder == null ? "" : $"Reading {status.Folder}.")}{unreadable}{notListed}",
                { State: CollectorState.Done, ToRead: 0 } => $"Nothing new: all {CountOf(status.Photos, "photo")} found were in the list already.{turned}{notListed}",
                { State: CollectorState.Done } => $"Done in {Common.GetTimeString(status.Elapsed)}: {read}.{turned}{unreadable}{notListed}",
                { State: CollectorState.Stopped } => $"Stopped, with {read} and saved. Start goes on from there.{unreadable}",
                _ => $"Ended by an error, with {read}: {status.Error}"
            };
        }

        public static string CountOf(int count, string name) => $"{IndexModel.NumberOf(count)} {name}{(count == 1 ? "" : "s")}";

        public static string TextOf(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        // The page's address with a value chosen, or with null not chosen any more
        public Dictionary<string, string> With(LibraryProperty property, string? value)
        {
            var chosen = Chosen.Where(one => one.Key != property).ToDictionary(one => one.Key.ToString(), one => one.Value);
            if (value != null) chosen.Add(property.ToString(), value);
            if (From is { } from) chosen.Add(nameof(From), TextOf(from));
            if (To is { } to) chosen.Add(nameof(To), TextOf(to));
            return chosen;
        }
    }
}
