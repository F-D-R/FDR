using System.Globalization;
using FDR.Tools.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FDR.Web.Pages.Library
{
    public class ProblemsModel : PageModel
    {
        // Of the cases on a tab, and of the photos in a case: many more would only make the page slow
        public const int MostListed = 500;

        // Of a folder's photos on "Another day", from the first to the last
        public const int MostPictures = 4;

        // A shorter list is open from the start
        public const int MostOpen = 5;

        // Of the pictures and files whose texts would be lost
        private const int MostNamed = 5;

        private readonly ConfigService configService;
        private readonly LibraryCache library;
        private readonly LibraryChanges changes;
        private LibraryFolders? folders;

        public ProblemsModel(ConfigService configService, LibraryCache library, LibraryChanges changes)
        {
            this.configService = configService;
            this.library = library;
            this.changes = changes;
        }

        public string? Error { get; private set; }

        // Null while the library is empty
        public LibraryProblems? Problems { get; private set; }

        // The buttons don't work then
        public bool IsBeingUpdated { get; private set; }

        [BindProperty(SupportsGet = true)]
        public LibraryProblemType? Tab { get; set; }

        // Without a chosen one, the first that has something to do
        public LibraryProblemType ActiveTab => Tab ?? Enum.GetValues<LibraryProblemType>().FirstOrDefault(type => Problems?.CountOf(type) > 0);

        public void OnGet()
        {
            try
            {
                var libraryPath = configService.LibraryPath;
                folders = new LibraryFolders(configService.Current);
                IsBeingUpdated = LibraryChanges.IsBeingUpdated(libraryPath);
                if (library.LoadProblems(libraryPath, JpgAndRawFolders.Of(configService.Current)) is { HasPhotos: true } problems) Problems = problems;
            }
            catch (Exception ex) when (IsOfTheLibraryOrTheSettings(ex))
            {
                Error = ex.Message;
            }
        }

        public JsonResult OnPostSamePicture(string[] names, long[] files, string name) => Answer(() => new { undo = changes.JoinPictures(configService.LibraryPath, names, files, name) });

        public JsonResult OnPostUndo(int number) => Answer(() =>
        {
            changes.TakeBack(configService.LibraryPath, number);
            return new { };
        });

        public JsonResult OnPostRemoveFolder(string root, string? path, int count, bool withTexts) =>
            AnswerOfRemoval(() => changes.RemoveMissing(configService.LibraryPath, new PictureFolder(root, path ?? ""), count, withTexts), withTexts);

        public JsonResult OnPostRemoveFile(long file, bool withTexts) => AnswerOfRemoval(() => changes.RemoveMissing(configService.LibraryPath, file, withTexts), withTexts);

        // With what to ask first, if texts would be lost
        private JsonResult AnswerOfRemoval(Func<IReadOnlyList<string>> remove, bool withTexts) => Answer(() => new { question = remove() is { Count: > 0 } lost && !withTexts ? $"The texts of {NamesOf(lost)} would be lost." : null });

        // The page shows an error beside the button
        private JsonResult Answer(Func<object> change)
        {
            try
            {
                return new JsonResult(change());
            }
            catch (Exception ex) when (IsOfTheLibraryOrTheSettings(ex))
            {
                return new JsonResult(new { error = ex.Message });
            }
        }

        private static bool IsOfTheLibraryOrTheSettings(Exception exception) => exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or PlatformNotSupportedException;

        private string NamesOf(IReadOnlyList<string> names)
        {
            var named = names.Count > MostNamed ? names.Take(MostNamed).Append($"{NumberOf(names.Count - MostNamed)} more").ToList() : names;
            return named.Count == 1 ? named[0] : $"{string.Join(", ", named.SkipLast(1))} and {named[^1]}";
        }

        // On this computer, null if it isn't known
        public string? PathOf(PictureFolder folder) => folders!.PathOf(folder);

        public string NumberOf(int number) => number.ToString("N0", CultureInfo.InvariantCulture);

        public string CountOf(int count, string name) => $"{NumberOf(count)} {name}{(count == 1 ? "" : "s")}";

        // The root only if there are more, or for the root itself
        public string TextOf(PictureFolder folder) => folder.Path.Length == 0 ? folder.Root : Problems!.Roots.Count > 1 ? $"{folder.Root}/{folder.Path}" : folder.Path;

        public string TextOf(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        // With its hundredths, if the camera wrote them
        public string TextOf(DateTime time) => time.ToString(time.Ticks % TimeSpan.TicksPerSecond > 0 ? "yyyy-MM-dd HH:mm:ss.ff" : "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

        // One day, or the first and the last
        public string DaysOf(DateOnly first, DateOnly last) => first == last ? TextOf(first) : $"{TextOf(first)} – {TextOf(last)}";

        public string? AddressOf(ProblemFile file, bool small) => Url.Page("/Library/Photo", new { id = file.ID, name = file.Name, small = small ? "true" : null, version = file.Version });

        public IEnumerable<ProblemShot> PicturesOf(AnotherDayCase one) =>
            one.Pictures.Count <= MostPictures ? one.Pictures : Enumerable.Range(0, MostPictures).Select(n => one.Pictures[n * (one.Pictures.Count - 1) / (MostPictures - 1)]);

        // On this computer's clock
        public DateOnly DayOf(DateTime utc) => DateOnly.FromDateTime(utc.ToLocalTime());
    }
}
