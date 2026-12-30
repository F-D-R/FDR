using System.Collections.Immutable;
using System.Globalization;
using FDR.Tools.Library;

namespace FDR.Tuning
{
    // A RAW of the photo library. Its name is its file's in its folder of photos, with the RAW folder, e.g. RAW/photo.CR3. The size is the picture's as
    // it lies in the file, before the orientation (EXIF's, 1 to 8) turns it. What isn't known is null. The JPG, if it has one, is written with its folder.
    public sealed record LibraryPhoto(string Name, string? Jpg, DateTime? Taken, string? Camera, string? Lens, int? Width, int? Height, int? Orientation, int? Iso, double? Aperture, double? Shutter, double? FocalLength, string? Error)
    {
        // The user turned only the JPG, which is how the photo is shown: the Canon 10D's RAWs often say it was held lying when it was standing
        public bool IsTurnedInItsJpg { get; init; }

        // Its picture's in the library
        public string? PictureID { get; init; }

        // By its picture's keywords, null without any
        public PhotoGroup? Group { get; init; }

        // Of a photo of animals, the codes of its lines in the keyword list, see AnimalKinds
        public IReadOnlyList<string> Kinds { get; init; } = [];

        public string ShownAs => OrientationOf(IsTurnedInItsJpg ? Height : Width, IsTurnedInItsJpg ? Width : Height, Orientation);

        // Whether it's higher than wide as it's shown
        internal static bool? IsPortraitOf(int? width, int? height, int? orientation) => width == null || height == null ? null : orientation is >= 5 ? width > height : height > width;

        internal static string OrientationOf(int? width, int? height, int? orientation) => orientation >= 5 ? LibraryStatistics.OrientationOf(height, width) : LibraryStatistics.OrientationOf(width, height);
    }

    // A folder of photos, written as the samples' folders are, with a variable
    public sealed record LibraryFolder(string Folder, IReadOnlyList<LibraryPhoto> Photos)
    {
        // As the folders are named, e.g. 2024/240517_Somewhere, or one of a folder in it: its own name's or the closest one's above
        internal static DateOnly? DayOf(string folder)
        {
            foreach (var name in folder.Split('/', '\\').Reverse())
                if (name.Length >= 6 && (name.Length == 6 || !char.IsAsciiDigit(name[6])) && DateOnly.TryParseExact(name.AsSpan(0, 6), "yyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                    return day;
            return null;
        }
    }

    // The RAWs of the photo library that are there
    public sealed class PhotoLibrary
    {
        internal static readonly PhotoLibrary None = new([]);

        internal static readonly StringComparer FolderComparer = OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

        private readonly Dictionary<string, LibraryCandidate> photosByPath = new(FolderComparer);

        internal PhotoLibrary(IEnumerable<LibraryFolder> folders)
        {
            Folders = folders.ToImmutableDictionary(folder => folder.Folder, FolderComparer);
            Photos = Folders.Values.SelectMany(folder => folder.Photos.Select(photo => new LibraryCandidate(folder.Folder, photo))).ToList();
            foreach (var photo in Photos) photosByPath.TryAdd($"{photo.FolderOfFile}/{photo.FileName}", photo);
        }

        public ImmutableDictionary<string, LibraryFolder> Folders { get; }

        internal IReadOnlyList<LibraryCandidate> Photos { get; }

        // The lines of the keyword list for the kinds of animals, the one for all of them first
        internal IReadOnlyList<KeywordLine> AnimalLines { get; init; } = [];

        // The sample's photo, if it's where the sample says: one that has another time is another photo, renamed so. The earlier samples have their
        // time without the fractions of a second.
        internal LibraryCandidate? Find(SamplePhoto sample) =>
            photosByPath.GetValueOrDefault($"{sample.Folder}/{sample.Name}") is { } photo && (photo.Photo.Taken is not { } taken || sample.Taken is not { } ofSample || SecondOf(taken) == SecondOf(ofSample)) ? photo : null;

        // By its file, whose folder is written as the samples' are
        internal LibraryCandidate? Find(string folder, string fileName) => photosByPath.GetValueOrDefault($"{folder}/{fileName}");

        internal static long SecondOf(DateTime time) => time.Ticks / TimeSpan.TicksPerSecond;
    }
}
