using System.Globalization;
using FDR.Tools.Library;
using Microsoft.AspNetCore.Http;

namespace FDR.Web.Shared
{
    // The filters of a page of the library. They're in the page's address, so another page can be opened with the same ones.
    public sealed class LibraryFilters
    {
        // The roots are the library's. The others are what else of the page's address stays when the filters change.
        public LibraryFilters(string page, IQueryCollection query, IReadOnlyList<string> roots, params string[] others)
        {
            ArgumentNullException.ThrowIfNull(query);
            ArgumentNullException.ThrowIfNull(roots);
            string? ValueOf(string name) => query[name].ToString() is { } value && !string.IsNullOrWhiteSpace(value) ? value : null;
            DateOnly? DayOf(string name) => DateOnly.TryParseExact(ValueOf(name), DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

            Page = page;
            isAll = ValueOf(All) != null;
            if (roots.Count > 1) Roots = roots;
            Others = others.Where(name => ValueOf(name) != null).ToDictionary(name => name, name => ValueOf(name)!);
            Filter = new LibraryFilter()
            {
                From = DayOf(nameof(LibraryFilter.From)), To = DayOf(nameof(LibraryFilter.To)), Folder = ValueOf(nameof(LibraryFilter.Folder)), Text = ValueOf(nameof(LibraryFilter.Text)),
                // Not one that the page can't show as chosen, e.g. in a bookmark from before another folder took its place
                Root = ValueOf(nameof(LibraryFilter.Root)) is { } root && Roots.Contains(root) ? root : null,
                Values = Enum.GetValues<LibraryProperty>().Where(property => ValueOf(property.ToString()) != null).ToDictionary(property => property, property => ValueOf(property.ToString())!)
            };
        }

        private const string DayFormat = "yyyy-MM-dd";

        // In the address if Filter was clicked without any filter, on a page that shows nothing before that
        public const string All = "All";

        private readonly bool isAll;

        public string Page { get; }

        public LibraryFilter Filter { get; }

        // Whether there's a filter, or all was asked for
        public bool AreGiven => isAll || !Filter.IsEmpty;

        // Whether the page shows nothing until they're given
        public bool AreAwaited { get; init; }

        public IReadOnlyDictionary<string, string> Others { get; }

        // To choose from, none if there's only one
        public IReadOnlyList<string> Roots { get; } = [];

        // Whether the page has "More filters", for the values that are clicked on Statistics
        public bool HasMore { get; init; }

        // Only for "More filters", when they're opened
        public IReadOnlyDictionary<LibraryProperty, IReadOnlyList<LibraryCount>>? Choices { get; set; }

        public static string TextOf(DateOnly day) => day.ToString(DayFormat, CultureInfo.InvariantCulture);

        // For the page's address with one part of it changed, or with null taken out
        public Dictionary<string, string> With(string name, string? value)
        {
            var address = Filter.Values.ToDictionary(one => one.Key.ToString(), one => one.Value);
            if (Filter.From is { } from) address.Add(nameof(Filter.From), TextOf(from));
            if (Filter.To is { } to) address.Add(nameof(Filter.To), TextOf(to));
            if (Filter.Root is { } root) address.Add(nameof(Filter.Root), root);
            if (Filter.Folder is { } folder) address.Add(nameof(Filter.Folder), folder);
            if (Filter.Text is { } text) address.Add(nameof(Filter.Text), text);
            foreach (var (other, otherValue) in Others) address.Add(other, otherValue);
            if (isAll) address.Add(All, "true");
            address.Remove(name);
            if (value != null) address.Add(name, value);
            return address;
        }

        public Dictionary<string, string> With(LibraryProperty property, string? value) => With(property.ToString(), value);
    }
}
