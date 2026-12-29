using FDR.Tools.Library;

namespace FDR.Tuning
{
    // The library's photos counted as its pictures are
    internal static class LibraryCounts
    {
        // The values of a property, the most photos first, to choose from
        public static IReadOnlyList<LibraryCount> ValuesOf(PhotoLibrary library, LibraryProperty property)
        {
            ArgumentNullException.ThrowIfNull(library);
            return LibraryStatistics.ValuesOf(library.Photos.Select(one =>
            {
                var photo = one.Photo;
                var isLyingInTheFile = photo.Orientation is null or < 5;
                var (width, height) = isLyingInTheFile != photo.IsTurnedInItsJpg ? (photo.Width, photo.Height) : (photo.Height, photo.Width);
                return new CountedPicture(one.Day, photo.Camera, photo.Lens, photo.FocalLength, photo.Aperture, photo.Shutter, photo.Iso, width, height, null);
            }), property);
        }
    }
}
