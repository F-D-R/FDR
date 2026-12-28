using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FDR.Tools.Library
{
    // Which pictures of the library a page is about. What isn't given leaves out none.
    public sealed record LibraryFilter
    {
        // The first and the last day, e.g. of a trip
        public DateOnly? From { get; init; }

        public DateOnly? To { get; init; }

        // As the library has it
        public string? Root { get; init; }

        // In the path of a folder
        public string? Folder { get; init; }

        // Words that are all in the names or the texts, wherever each is
        public string? Text { get; init; }

        public IReadOnlyDictionary<LibraryProperty, string> Values { get; init; } = new Dictionary<LibraryProperty, string>();

        public bool IsEmpty => From == null && To == null && Root == null && Folder == null && Text == null && Values.Count == 0;

        // The value of each picture is by all of the library
        internal IReadOnlyList<CountedPicture> Find(IEnumerable<CountedPicture> library, Func<LibraryProperty, CountedPicture, string> valueOf)
        {
            var folder = string.IsNullOrWhiteSpace(Folder) ? null : Folder.Trim().Replace('\\', '/');
            var words = (Text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            return library.Where(picture => (From == null || picture.Day >= From) && (To == null || picture.Day <= To) && (Root == null && folder == null || picture.Folders.Any(one => one.Fits(Root, folder)))
                && Values.All(value => valueOf(value.Key, picture) == value.Value) && words.All(word => picture.Searched.Any(text => Contains(text, word)))).ToList();
        }

        // "to" finds "Tó" too, as not every keyboard has its letters
        private static bool Contains(string text, string word) => CultureInfo.InvariantCulture.CompareInfo.IndexOf(text, word, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
    }
}
