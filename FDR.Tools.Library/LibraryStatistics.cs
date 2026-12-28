using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Linq;

namespace FDR.Tools.Library
{
    // What the library's pictures are counted by, in the page's order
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
        [Display(Name = "File types")]
        FileTypes,
        [Display(Name = "Shooting info")]
        ShootingInfo,
        [Display(Name = "Title")]
        Title,
        [Display(Name = "Description")]
        Description,
        [Display(Name = "Location")]
        Location,
        [Display(Name = "Keywords")]
        Keywords,
        [Display(Name = "Files' own texts")]
        TextsOfFiles
    }

    // What a picture is counted by, null where it isn't known. Its size is upright.
    public sealed record CountedPicture(DateOnly? Day, string? Camera, string? Lens, double? FocalLength, double? Aperture, double? ShutterSpeed, int? Iso, int? Width, int? Height, string? FileTypes)
    {
        // Its base name
        public string ID { get; init; } = "";

        public DateTime? Captured { get; init; }

        // A scan of film has none, though its scanner may name its maker as the camera. A CRW doesn't tell its exposure, but its lens.
        public bool HasShootingInfo => Lens != null || Iso != null || Aperture != null || ShutterSpeed != null || FocalLength != null;

        // The ones its files are in
        public IReadOnlyList<PictureFolder> Folders { get; init; } = [];

        // The languages of each of its texts that isn't empty, together
        public IReadOnlyDictionary<LibraryProperty, string> TextLanguages { get; init; } = new Dictionary<LibraryProperty, string>();

        // Whether one of its files has a text of its own
        public bool HasTextsOfFiles { get; init; }

        // What the words of a filter are looked for in: the names and the texts
        public IReadOnlyList<string> Searched { get; init; } = [];
    }

    // A folder by its root, as the library has it, and its place below that, with "/" between the names
    public sealed record PictureFolder(string Root, string Path)
    {
        // With the root only if the library has more of them, or for the root itself
        public string TextAmong(int roots) => Path.Length == 0 ? Root : roots > 1 ? $"{Root}/{Path}" : Path;

        // Whether it's in the root and its path has the text, both only if given. A "/" in the text is where a name starts or ends,
        // so the path is looked at with one at both of its ends too.
        internal bool Fits(string? root, string? text) => (root == null || Root == root) && (text == null || $"/{Path}/".Contains(text, StringComparison.OrdinalIgnoreCase));
    }

    // The pictures with one value of a property, and the days they were taken on, as far as that's known
    public sealed record LibraryCount(string Value, int Pictures, int Days, DateOnly? First, DateOnly? Last);

    // The pictures counted by each property, the ones that a filter finds
    public sealed record LibraryStatistics(LibraryCount All, IReadOnlyDictionary<LibraryProperty, IReadOnlyList<LibraryCount>> Counts)
    {
        // A value like any other, so the pictures without one can be chosen too
        public const string NotGiven = "Not given";

        // Of what a picture has or hasn't
        public const string Given = "Given";

        // How a picture is held
        public const string Landscape = "Landscape";
        public const string Portrait = "Portrait";

        // The picture sizes that nearly each picture has alone, as a stitched panorama does, are in these two groups
        public const string Panoramas = "Panoramas";
        public const string OtherSizes = "Other sizes";

        // A picture longer than this many times its shorter side is a panorama
        public const int LongestOfNoPanorama = 2;

        // A size of fewer pictures is one of the other sizes
        public const int FewestOfASize = 10;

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

        public static LibraryStatistics Of(IEnumerable<CountedPicture> pictures, LibraryFilter filter)
        {
            ArgumentNullException.ThrowIfNull(pictures);
            ArgumentNullException.ThrowIfNull(filter);
            var all = pictures as IReadOnlyCollection<CountedPicture> ?? pictures.ToList();
            var groupOf = GroupsIn(all);
            var counted = Find(all, filter, groupOf);
            return new LibraryStatistics(CountOf("", counted), Enum.GetValues<LibraryProperty>().ToDictionary(property => property, property => CountsBy(property, counted, groupOf)));
        }

        // The ones that a filter finds, in the order they're given in
        public static IReadOnlyList<CountedPicture> Find(IReadOnlyCollection<CountedPicture> pictures, LibraryFilter filter)
        {
            ArgumentNullException.ThrowIfNull(pictures);
            ArgumentNullException.ThrowIfNull(filter);
            return Find(pictures, filter, GroupsIn(pictures));
        }

        private static IReadOnlyList<CountedPicture> Find(IEnumerable<CountedPicture> pictures, LibraryFilter filter, Func<LibraryProperty, CountedPicture, (double Order, string Text)> groupOf) =>
            filter.Find(pictures, (property, picture) => groupOf(property, picture).Text);

        // What a picture is counted with, and its place in the order. The sizes are counted in the whole library, so the few pictures
        // of a trip keep their camera's size.
        private static Func<LibraryProperty, CountedPicture, (double Order, string Text)> GroupsIn(IEnumerable<CountedPicture> all)
        {
            var rareSizes = all.Select(picture => SizeOf(picture.Width, picture.Height)).OfType<(int Longer, int Shorter)>().CountBy(size => size).Where(size => size.Value < FewestOfASize).Select(size => size.Key).ToHashSet();
            return (property, picture) =>
                property != LibraryProperty.PictureSize || SizeOf(picture.Width, picture.Height) is not { } size ? ValueOf(property, picture)
                : IsPanorama(picture.Width, picture.Height) ? (1, Panoramas)
                : rareSizes.Contains(size) ? (2, OtherSizes)
                : ValueOf(property, picture);
        }

        private static LibraryCount CountOf(string value, IReadOnlyCollection<CountedPicture> counted)
        {
            var days = counted.Select(picture => picture.Day).OfType<DateOnly>().ToHashSet();
            return new LibraryCount(value, counted.Count, days.Count, days.Count > 0 ? days.Min() : null, days.Count > 0 ? days.Max() : null);
        }

        // The ones without an order of their own, the most pictures first
        private static IReadOnlyList<LibraryCount> CountsBy(LibraryProperty property, IEnumerable<CountedPicture> counted, Func<LibraryProperty, CountedPicture, (double Order, string Text)> groupOf) =>
            counted.GroupBy(picture => groupOf(property, picture)).Select(group => (group.Key.Order, Count: CountOf(group.Key.Text, group.ToList())))
                .OrderBy(count => count.Count.Value == NotGiven).ThenBy(count => count.Order).ThenByDescending(count => count.Count.Pictures).ThenBy(count => count.Count.Value, StringComparer.Ordinal)
                .Select(count => count.Count).ToList();

        // The values of a property, the most pictures first, to choose from
        public static IReadOnlyList<LibraryCount> ValuesOf(IEnumerable<CountedPicture> pictures, LibraryProperty property) => CountsOf(pictures.Select(picture => ValueOf(property, picture).Text));

        public static IReadOnlyList<LibraryCount> CountsOf(IEnumerable<string> values) =>
            values.CountBy(value => value).Select(value => new LibraryCount(value.Key, value.Value, 0, null, null)).OrderByDescending(count => count.Pictures).ThenBy(count => count.Value, StringComparer.Ordinal).ToList();

        public static bool IsPanorama(int? width, int? height) => SizeOf(width, height) is { } size && size.Longer > (long)LongestOfNoPanorama * size.Shorter;

        // Of an upright size
        public static string OrientationOf(int? width, int? height) => width == null || height == null ? NotGiven : width == height ? "Square" : height > width ? Portrait : Landscape;

        public static string PictureSizeOf(int? width, int? height) => SizeOf(width, height) is { } size ? string.Create(CultureInfo.InvariantCulture, $"{size.Longer} × {size.Shorter}") : NotGiven;

        private static (int Longer, int Shorter)? SizeOf(int? width, int? height) => width is { } one && height is { } other ? (Math.Max(one, other), Math.Min(one, other)) : null;

        private static (double Order, string Text) ValueOf(LibraryProperty property, CountedPicture picture)
        {
            return property switch
            {
                LibraryProperty.Year => picture.Day is { } day ? (-day.Year, day.Year.ToString(CultureInfo.InvariantCulture)) : (0, NotGiven),
                LibraryProperty.Camera => (0, picture.Camera ?? NotGiven),
                LibraryProperty.Lens => (0, picture.Lens ?? NotGiven),
                LibraryProperty.FocalLength => picture.FocalLength is { } focalLength ? FocalLengthOf((int)Math.Round(focalLength)) : (0, NotGiven),
                LibraryProperty.Aperture => picture.Aperture is { } aperture ? ApertureOf(Math.Round(aperture, 1)) : (0, NotGiven),
                LibraryProperty.ShutterSpeed => picture.ShutterSpeed is { } shutterSpeed ? ShutterSpeedOf(shutterSpeed) : (0, NotGiven),
                LibraryProperty.Iso => picture.Iso is { } iso ? IsoOf(iso) : (0, NotGiven),
                LibraryProperty.Orientation => (0, OrientationOf(picture.Width, picture.Height)),
                LibraryProperty.PictureSize => (0, PictureSizeOf(picture.Width, picture.Height)),
                LibraryProperty.FileTypes => (0, picture.FileTypes ?? NotGiven),
                LibraryProperty.ShootingInfo => (0, picture.HasShootingInfo ? Given : NotGiven),
                LibraryProperty.Title or LibraryProperty.Description or LibraryProperty.Location or LibraryProperty.Keywords => (0, picture.TextLanguages.GetValueOrDefault(property, NotGiven)),
                LibraryProperty.TextsOfFiles => (0, picture.HasTextsOfFiles ? Given : NotGiven),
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

        private static (double Order, string Text) ShutterSpeedOf(double shutterSpeed)
        {
            var group = Array.FindIndex(ShutterSpeeds, speed => shutterSpeed <= speed.Longest * 1.03);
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
