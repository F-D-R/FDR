using System.Globalization;
using FDR.Tools.Library;
using FDR.Web.Shared;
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

        // Null as long as there's nothing to filter
        public LibraryFilters? Filters { get; private set; }

        public IReadOnlyList<string> Unreadable { get; private set; } = [];

        public void OnGet()
        {
            try
            {
                if (library.Load(configService.LibraryPath) is not { } pictures) return;
                Unreadable = pictures.Unreadable;
                WithoutInfo = pictures.WithoutInfo;
                if (pictures.Pictures.Count + WithoutInfo == 0) return;
                Filters = new LibraryFilters("/Library/Statistics", Request.Query, pictures.Roots);
                Statistics = LibraryStatistics.Of(pictures.Pictures, Filters.Filter);
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                Error = ex.Message;
            }
        }

        public string NumberOf(int number) => number.ToString("N0", CultureInfo.InvariantCulture);

        public string CountOf(int count, string name) => $"{NumberOf(count)} {name}{(count == 1 ? "" : "s")}";
    }
}
