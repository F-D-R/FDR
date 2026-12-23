using System.ComponentModel.DataAnnotations;
using System.Globalization;

namespace FDR.Tuning
{
    // What the library's photos are counted by, in the page's order
    public enum LibraryProperty
    {
        [Display(Name = "Year")]
        Year,
        [Display(Name = "Camera")]
        Camera,
        [Display(Name = "Lens")]
        Lens,
        [Display(Name = "Focal length")]
        FocalLength,
        [Display(Name = "Aperture")]
        Aperture,
        [Display(Name = "Shutter speed")]
        ShutterSpeed,
        [Display(Name = "ISO")]
        Iso,
        [Display(Name = "Orientation")]
        Orientation,
        [Display(Name = "Picture size")]
        PictureSize,
        [Display(Name = "Files")]
        Files
    }

    // The photos with one value of a property, and the days they were taken on, as far as that's known
    public sealed record LibraryCount(string Value, int Photos, int Days, DateOnly? First, DateOnly? Last);

    // The photos counted by each property, all of them or the ones with the chosen values, of the days from one to the other
    public sealed record LibraryStatistics(LibraryCount All, IReadOnlyDictionary<LibraryProperty, IReadOnlyList<LibraryCount>> Counts)
    {
        // A value like any other, so the photos without one can be chosen too
        public const string NotGiven = "Not given";

        // How a picture is held
        public const string Landscape = "Landscape";
        public const string Portrait = "Portrait";

        private static readonly double[] Apertures = [1.4, 2, 2.8, 4, 5.6, 8, 11, 16, 22];
        private static readonly int[] FocalLengths = [15, 24, 35, 50, 70, 100, 200, 300, 400, 600];

        // From the shortest: a time belongs to the first one it's at most as long as, or a little longer, as some files have it
        // rounded (0.00100000005 s)
        private static readonly (double Longest, string Text)[] ShutterSpeeds =
        [
            (1 / 8000.0, "1/8000 s and shorter"), (1 / 4000.0, "1/4000–1/6400 s"), (1 / 2000.0, "1/2000–1/3200 s"), (1 / 1000.0, "1/1000–1/1600 s"), (1 / 500.0, "1/500–1/800 s"),
            (1 / 250.0, "1/250–1/400 s"), (1 / 125.0, "1/125–1/200 s"), (1 / 60.0, "1/60–1/100 s"), (1 / 30.0, "1/30–1/50 s"), (1 / 15.0, "1/15–1/25 s"), (1 / 8.0, "1/8–1/13 s"),
            (1 / 4.0, "1/4–1/6 s"), (0.42, "0.3–0.4 s"), (0.85, "0.5–0.8 s"), (double.PositiveInfinity, "1 s and longer")
        ];

        public static LibraryStatistics Of(PhotoLibrary library, IReadOnlyDictionary<LibraryProperty, string> chosen, DateOnly? from, DateOnly? to)
        {
            ArgumentNullException.ThrowIfNull(library);
            ArgumentNullException.ThrowIfNull(chosen);
            var photos = library.Folders.Values.SelectMany(folder => folder.Photos.Select(photo => (Photo: photo, Day: DayOf(folder, photo))))
                .Where(photo => (from == null || photo.Day >= from) && (to == null || photo.Day <= to) && chosen.All(value => ValueOf(value.Key, photo.Photo, photo.Day).Text == value.Value)).ToList();

            LibraryCount CountOf(string value, IReadOnlyCollection<(LibraryPhoto Photo, DateOnly? Day)> counted)
            {
                var days = counted.Select(photo => photo.Day).OfType<DateOnly>().ToHashSet();
                return new LibraryCount(value, counted.Count, days.Count, days.Count > 0 ? days.Min() : null, days.Count > 0 ? days.Max() : null);
            }
            IReadOnlyList<LibraryCount> CountsBy(LibraryProperty property)
            {
                var counts = photos.GroupBy(photo => ValueOf(property, photo.Photo, photo.Day)).Select(group => (group.Key.Order, Count: CountOf(group.Key.Text, group.ToList())));
                // The ones without an order of their own, the most photos first
                return counts.OrderBy(count => count.Count.Value == NotGiven).ThenBy(count => count.Order).ThenByDescending(count => count.Count.Photos).ThenBy(count => count.Count.Value, StringComparer.Ordinal)
                    .Select(count => count.Count).ToList();
            }
            return new LibraryStatistics(CountOf("", photos), Enum.GetValues<LibraryProperty>().ToDictionary(property => property, CountsBy));
        }

        // The values of a property, the most photos first, to choose from
        internal static IReadOnlyList<LibraryCount> ValuesOf(PhotoLibrary library, LibraryProperty property) =>
            library.Folders.Values.SelectMany(folder => folder.Photos.Select(photo => ValueOf(property, photo, null).Text)).CountBy(value => value)
                .Select(value => new LibraryCount(value.Key, value.Value, 0, null, null)).OrderByDescending(count => count.Photos).ThenBy(count => count.Value, StringComparer.Ordinal).ToList();

        internal static string OrientationOf(int? width, int? height, int? orientation) =>
            LibraryPhoto.IsPortraitOf(width, height, orientation) is { } isPortrait ? width == height ? "Square" : isPortrait ? Portrait : Landscape : NotGiven;

        internal static string PictureSizeOf(int? width, int? height) =>
            width is { } one && height is { } other ? string.Create(CultureInfo.InvariantCulture, $"{Math.Max(one, other)} × {Math.Min(one, other)}") : NotGiven;

        // A scan or a converted JPG often doesn't tell its day, but its folder does
        private static DateOnly? DayOf(LibraryFolder folder, LibraryPhoto photo) => photo.Taken is { } taken ? DateOnly.FromDateTime(taken) : folder.Day;

        private static (double Order, string Text) ValueOf(LibraryProperty property, LibraryPhoto photo, DateOnly? day)
        {
            return property switch
            {
                LibraryProperty.Year => day is { } known ? (-known.Year, known.Year.ToString(CultureInfo.InvariantCulture)) : (0, NotGiven),
                LibraryProperty.Camera => (0, photo.Camera ?? NotGiven),
                LibraryProperty.Lens => (0, photo.Lens ?? NotGiven),
                LibraryProperty.FocalLength => photo.FocalLength is { } focalLength ? FocalLengthOf((int)Math.Round(focalLength)) : (0, NotGiven),
                LibraryProperty.Aperture => photo.Aperture is { } aperture ? ApertureOf(Math.Round(aperture, 1)) : (0, NotGiven),
                LibraryProperty.ShutterSpeed => photo.Shutter is { } shutter ? ShutterSpeedOf(shutter) : (0, NotGiven),
                LibraryProperty.Iso => photo.Iso is { } iso ? IsoOf(iso) : (0, NotGiven),
                LibraryProperty.Orientation => (0, OrientationOf(photo.Width, photo.Height, photo.Orientation)),
                LibraryProperty.PictureSize => (0, PictureSizeOf(photo.Width, photo.Height)),
                LibraryProperty.Files => (0, photo.IsRaw ? photo.HasJpg ? "RAW and JPG" : "RAW only" : "JPG only"),
                _ => throw new ArgumentOutOfRangeException(nameof(property), property, null)
            };
        }

        private static (double Order, string Text) FocalLengthOf(int focalLength)
        {
            var group = Array.FindIndex(FocalLengths, longest => focalLength <= longest);
            return group switch
            {
                -1 => (FocalLengths.Length, $"Over {FocalLengths[^1]} mm"),
                0 => (0, $"Up to {FocalLengths[0]} mm"),
                _ => (group, $"{FocalLengths[group - 1] + 1}–{FocalLengths[group]} mm")
            };
        }

        // In full stops, each up to the next one
        private static (double Order, string Text) ApertureOf(double aperture)
        {
            static string TextOf(double number) => number.ToString("0.#", CultureInfo.InvariantCulture);
            var group = Array.FindLastIndex(Apertures, widest => aperture >= widest);
            if (group < 0) return (-1, $"Wider than f/{TextOf(Apertures[0])}");
            return (group, group == Apertures.Length - 1 ? $"f/{TextOf(Apertures[group])} and narrower" : $"f/{TextOf(Apertures[group])}–{TextOf(Apertures[group + 1] - 0.1)}");
        }

        private static (double Order, string Text) ShutterSpeedOf(double shutter)
        {
            var group = Array.FindIndex(ShutterSpeeds, speed => shutter <= speed.Longest * 1.03);
            return (group, ShutterSpeeds[group].Text);
        }

        private static (double Order, string Text) IsoOf(int iso)
        {
            long highest = 100;
            while (highest < iso) highest *= 2;
            return (highest, highest == 100 ? "Up to 100" : string.Create(CultureInfo.InvariantCulture, $"{highest / 2 + 1}–{highest}"));
        }
    }
}
