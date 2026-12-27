using System.Globalization;
using FDR.Tools.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FDR.Web.Pages.Library
{
    public class StatisticsModel : PageModel
    {
        private readonly ConfigService configService;
        private readonly LibraryCache library;

        public StatisticsModel(ConfigService configService, LibraryCache library)
        {
            this.configService = configService;
            this.library = library;
        }

        public string? Error { get; private set; }

        // The pictures left out, as they have no shooting info
        public int WithoutInfo { get; private set; }

        // Null while the library is empty
        public LibraryStatistics? Statistics { get; private set; }

        public IReadOnlyDictionary<LibraryProperty, string> Chosen { get; private set; } = new Dictionary<LibraryProperty, string>();

        // The first and the last day of the pictures counted, e.g. of a trip
        [BindProperty(SupportsGet = true)]
        public DateOnly? From { get; set; }

        [BindProperty(SupportsGet = true)]
        public DateOnly? To { get; set; }

        // The pictures of one of the library's roots only
        [BindProperty(SupportsGet = true)]
        public string? Root { get; set; }

        // The pictures of the folders with this in their path only
        [BindProperty(SupportsGet = true)]
        public string? Folder { get; set; }

        // To choose from, none if there's only one
        public IReadOnlyList<string> Roots { get; private set; } = [];

        public bool IsAnythingChosen => Chosen.Count > 0 || From != null || To != null || Root != null || Folder != null;

        public IReadOnlyList<string> Unreadable { get; private set; } = [];

        public void OnGet()
        {
            Chosen = Enum.GetValues<LibraryProperty>().Where(property => !string.IsNullOrEmpty(Request.Query[property.ToString()])).ToDictionary(property => property, property => Request.Query[property.ToString()].ToString());
            try
            {
                if (library.Load(configService.LibraryPath) is not { } pictures) return;
                Unreadable = pictures.Unreadable;
                WithoutInfo = pictures.WithoutInfo;
                if (pictures.Roots.Count > 1) Roots = pictures.Roots;
                // One that the page can't show as chosen, e.g. in a bookmark from before another folder took its place
                if (Root != null && !Roots.Contains(Root)) Root = null;
                if (pictures.Pictures.Count + WithoutInfo > 0) Statistics = LibraryStatistics.Of(pictures.Pictures, Chosen, From, To, Root, Folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or PlatformNotSupportedException)
            {
                Error = ex.Message;
            }
        }

        public string NumberOf(int number) => number.ToString("N0", CultureInfo.InvariantCulture);

        public string CountOf(int count, string name) => $"{NumberOf(count)} {name}{(count == 1 ? "" : "s")}";

        public string TextOf(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        // The page's address with a value chosen, or with null not chosen any more
        public Dictionary<string, string> With(LibraryProperty property, string? value)
        {
            var chosen = Chosen.Where(one => one.Key != property).ToDictionary(one => one.Key.ToString(), one => one.Value);
            if (value != null) chosen.Add(property.ToString(), value);
            if (From is { } from) chosen.Add(nameof(From), TextOf(from));
            if (To is { } to) chosen.Add(nameof(To), TextOf(to));
            if (Root is { } root) chosen.Add(nameof(Root), root);
            if (Folder is { } folder) chosen.Add(nameof(Folder), folder);
            return chosen;
        }
    }
}
