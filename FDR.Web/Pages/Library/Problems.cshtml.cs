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

        private readonly ConfigService configService;
        private readonly LibraryCache library;

        public ProblemsModel(ConfigService configService, LibraryCache library)
        {
            this.configService = configService;
            this.library = library;
        }

        public string? Error { get; private set; }

        // Null while the library is empty
        public LibraryProblems? Problems { get; private set; }

        [BindProperty(SupportsGet = true)]
        public LibraryProblemType? Tab { get; set; }

        // Without a chosen one, the first that has something to do
        public LibraryProblemType ActiveTab => Tab ?? Enum.GetValues<LibraryProblemType>().FirstOrDefault(type => Problems?.CountOf(type) > 0);

        public void OnGet()
        {
            try
            {
                if (library.LoadProblems(configService.LibraryPath, JpgAndRawFolders.Of(configService.Current)) is { HasPhotos: true } problems) Problems = problems;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or PlatformNotSupportedException)
            {
                Error = ex.Message;
            }
        }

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
