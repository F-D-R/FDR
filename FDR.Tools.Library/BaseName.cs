using System;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace FDR.Tools.Library
{
    // What ties a picture's files together: the name without what's after the number, 240517_001 for 240517_001.CR3,
    // 240517_001.jpg and 240517_001c.jpg
    internal static partial class BaseName
    {
        // By the file's name alone, so it's the same in every folder. A name without a date and a number has one only if it's
        // like a camera's, e.g. IMG_0001: a short number followed by words can be a list's, as in 01 Budapest.jpg and 01 Paris.jpg.
        public static string Of(string fileName)
        {
            var name = Path.GetFileNameWithoutExtension(Verify.WithoutInvalidMarker(fileName));
            if (DateAndNumber().Match(name) is { Success: true } dated)
                return IsMoreNumbers().IsMatch(dated.Groups["after"].Value) ? name : dated.Groups["base"].Value;
            return NumberAndMark().Match(name) is { Success: true } numbered ? numbered.Groups["base"].Value : name;
        }

        // The day in a base name, null if it has none
        public static DateOnly? DayOf(string baseName) =>
            DateOnly.TryParseExact(DateAndNumber().Match(baseName).Groups["date"].Value, ["yyMMdd", "yyyyMMdd", "yyyy-MM-dd"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

        // A panorama's, see IsMoreNumbers
        public static bool IsOfMorePhotos(string baseName) => IsMoreNumbers().IsMatch(DateAndNumber().Match(baseName).Groups["after"].Value);

        [GeneratedRegex(@"^(?<base>.*?(?<!\d)(?<date>\d{8}|\d{6}|\d{4}-\d\d-\d\d)_\d+)(?<after>\D.*)?$", RegexOptions.CultureInvariant | RegexOptions.Singleline | RegexOptions.ExplicitCapture)]
        private static partial Regex DateAndNumber();

        // A panorama's, named by its first and last photo, as 240517_001-005p, or by all of them
        [GeneratedRegex(@"^[-_]\d", RegexOptions.CultureInvariant)]
        private static partial Regex IsMoreNumbers();

        [GeneratedRegex(@"^(?<base>.*\D(?<!\d-)\d{4,})[^\d\s().][^\d\s]*$", RegexOptions.CultureInvariant | RegexOptions.Singleline | RegexOptions.ExplicitCapture)]
        private static partial Regex NumberAndMark();
    }
}
