using System.Globalization;
using FDR.Tools.Library;
using Microsoft.AspNetCore.Http;

namespace FDR.Web
{
    // The filters of a page of the library. They're in the page's address, so another page can be opened with the same ones.
    public sealed class LibraryFilters
    {
        // The roots are the library's
        public LibraryFilters(string page, IQueryCollection query, IReadOnlyList<string> roots)
        {
            ArgumentNullException.ThrowIfNull(query);
            ArgumentNullException.ThrowIfNull(roots);
            string? ValueOf(string name) => query[name].ToString() is { } value && !string.IsNullOrWhiteSpace(value) ? value : null;
            DateOnly? DayOf(string name) => DateOnly.TryParseExact(ValueOf(name), DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

            Page = page;
            if (roots.Count > 1) Roots = roots;
            Filter = new LibraryFilter()
            {
                From = DayOf(nameof(LibraryFilter.From)), To = DayOf(nameof(LibraryFilter.To)), Folder = ValueOf(nameof(LibraryFilter.Folder)), Text = ValueOf(nameof(LibraryFilter.Text)),
                // Not one that the page can't show as chosen, e.g. in a bookmark from before another folder took its place
                Root = ValueOf(nameof(LibraryFilter.Root)) is { } root && Roots.Contains(root) ? root : null,
                Values = Enum.GetValues<LibraryProperty>().Where(property => ValueOf(property.ToString()) != null).ToDictionary(property => property, property => ValueOf(property.ToString())!)
            };
        }

        private const string DayFormat = "yyyy-MM-dd";

        public string Page { get; }

        public LibraryFilter Filter { get; }

        // To choose from, none if there's only one
        public IReadOnlyList<string> Roots { get; } = [];

        public static string TextOf(DateOnly day) => day.ToString(DayFormat, CultureInfo.InvariantCulture);

        // For the page's address with a value chosen, or with null not chosen any more
        public Dictionary<string, string> With(LibraryProperty property, string? value)
        {
            var chosen = Filter.Values.Where(one => one.Key != property).ToDictionary(one => one.Key.ToString(), one => one.Value);
            if (value != null) chosen.Add(property.ToString(), value);
            if (Filter.From is { } from) chosen.Add(nameof(Filter.From), TextOf(from));
            if (Filter.To is { } to) chosen.Add(nameof(Filter.To), TextOf(to));
            if (Filter.Root is { } root) chosen.Add(nameof(Filter.Root), root);
            if (Filter.Folder is { } folder) chosen.Add(nameof(Filter.Folder), folder);
            if (Filter.Text is { } text) chosen.Add(nameof(Filter.Text), text);
            return chosen;
        }
    }
}
