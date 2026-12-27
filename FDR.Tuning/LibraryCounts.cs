using FDR.Tools.Library;

namespace FDR.Tuning
{
    // The list's photos counted as the library's pictures are
    internal static class LibraryCounts
    {
        // Only the ones that can be samples
        public static LibraryStatistics Of(PhotoLibrary library, IReadOnlyDictionary<LibraryProperty, string> chosen, DateOnly? from, DateOnly? to)
        {
            ArgumentNullException.ThrowIfNull(library);
            return LibraryStatistics.Of(PicturesOf(library.WithRawAndJpg()), chosen, from, to);
        }

        // The values of a property, the most photos first, to choose from
        public static IReadOnlyList<LibraryCount> ValuesOf(PhotoLibrary library, LibraryProperty property)
        {
            ArgumentNullException.ThrowIfNull(library);
            return LibraryStatistics.ValuesOf(PicturesOf(library), property);
        }

        public static string OrientationOf(int? width, int? height, int? orientation)
        {
            var (uprightWidth, uprightHeight) = UprightOf(width, height, orientation);
            return LibraryStatistics.OrientationOf(uprightWidth, uprightHeight);
        }

        // A photo that doesn't tell its day was taken on its folder's
        private static IEnumerable<CountedPicture> PicturesOf(PhotoLibrary library) => library.Folders.Values.SelectMany(folder => folder.Photos.Select(photo =>
        {
            var (width, height) = UprightOf(photo.Width, photo.Height, photo.Orientation);
            return new CountedPicture(photo.Taken is { } taken ? DateOnly.FromDateTime(taken) : folder.Day, photo.Camera, photo.Lens, photo.FocalLength, photo.Aperture, photo.Shutter, photo.Iso, width, height, null);
        }));

        private static (int? Width, int? Height) UprightOf(int? width, int? height, int? orientation) => orientation >= 5 ? (height, width) : (width, height);
    }
}
