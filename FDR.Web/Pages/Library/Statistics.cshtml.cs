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

        public bool IsAnythingChosen => Chosen.Count > 0 || From != null || To != null;

        public IReadOnlyList<string> Unreadable { get; private set; } = [];

        public void OnGet()
        {
            Chosen = Enum.GetValues<LibraryProperty>().Where(property => !string.IsNullOrEmpty(Request.Query[property.ToString()])).ToDictionary(property => property, property => Request.Query[property.ToString()].ToString());
            try
            {
                if (library.Load(configService.LibraryPath) is not { } pictures) return;
                Unreadable = pictures.Unreadable;
                WithoutInfo = pictures.WithoutInfo;
                if (pictures.Pictures.Count + WithoutInfo > 0) Statistics = LibraryStatistics.Of(pictures.Pictures, Chosen, From, To);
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
            return chosen;
        }
    }
}
