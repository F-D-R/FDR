using FDR.Tools.Library;
using ImageFormatException = SixLabors.ImageSharp.ImageFormatException;
using Size = SixLabors.ImageSharp.Size;

namespace FDR.Tuning
{
    // Reads what a photo's file tells about it, as the program's library reads it, and of a RAW what only its JPG tells. Its GPS
    // position isn't taken, as nothing here needs it.
    internal static class LibraryReader
    {
        // One higher when photos are to be read again, as they were read wrong before: 1 for how the CRWs are turned, 2 for the
        // NEFs' size
        internal const int Version = 2;

        // Whether a photo read by an earlier version is to be read again
        public static bool IsOutdated(int version, LibraryPhoto photo) =>
            version < 1 && photo.HasJpg && IsCrw(photo.Name) || version < 2 && Path.GetExtension(photo.Name).Equals(".nef", StringComparison.OrdinalIgnoreCase);

        // What the listing knows of the photo, with what its file tells. What a RAW doesn't tell, as a CRW its exposure, comes
        // from its JPG, if it has one.
        public static LibraryPhoto Read(LibraryPhoto listed, string path, string? jpgPath)
        {
            if (IsCrw(path)) return OfCrw(listed, path, jpgPath);
            var photo = Of(listed, PhotoInfoReader.Read(path));
            return !listed.IsRaw || photo.Iso != null || jpgPath == null ? photo : WithItsJpgs(photo, Of(listed, PhotoInfoReader.Read(jpgPath)));
        }

        // Of a file in memory, as a small copy unzipped
        public static LibraryPhoto ReadWhole(LibraryPhoto listed, byte[] file) => Of(listed, PhotoInfoReader.Read(file));

        private static bool IsCrw(string name) => RawContent.FormatOf(name) == RawFormat.Crw;

        private static LibraryPhoto Of(LibraryPhoto listed, PhotoInfo info) => listed with
        {
            Taken = info.Captured, Camera = info.Camera, Lens = info.Lens, Width = info.Width, Height = info.Height, Orientation = info.Orientation,
            Iso = info.Iso, Aperture = info.Aperture, Shutter = info.ShutterSpeed, FocalLength = info.FocalLength
        };

        private static LibraryPhoto WithItsJpgs(LibraryPhoto photo, LibraryPhoto jpg)
        {
            photo = photo with
            {
                Taken = photo.Taken ?? jpg.Taken, Camera = photo.Camera ?? jpg.Camera, Lens = jpg.Lens ?? photo.Lens,
                Iso = jpg.Iso, Aperture = photo.Aperture ?? jpg.Aperture, Shutter = photo.Shutter ?? jpg.Shutter, FocalLength = photo.FocalLength ?? jpg.FocalLength
            };
            return photo.Width != null ? photo : photo with { Width = jpg.Width, Height = jpg.Height, Orientation = jpg.Orientation };
        }

        private static LibraryPhoto OfCrw(LibraryPhoto listed, string path, string? jpgPath)
        {
            using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
            var file = new FileParts(handle, PhotoInfoReader.StartLength);
            var content = RawContent.Read(file, path, true);
            var photo = Of(listed, PhotoInfoReader.OfCrw(content));
            if (jpgPath == null) return photo;
            var jpg = File.ReadAllBytes(jpgPath);
            var ofJpg = ReadWhole(listed, jpg);
            photo = WithItsJpgs(photo, ofJpg);
            return content.CrwSize is { } size && TurnOf(file, content, new Size(size.Width, size.Height), jpg, ofJpg.Orientation) is { } orientation ? photo with { Orientation = orientation } : photo;
        }

        // Null too when one of the pictures can't be read, which the rest doesn't need
        private static int? TurnOf(FileParts file, RawContent content, Size size, byte[] jpg, int? jpgOrientation)
        {
            try
            {
                return PictureTurn.Of(content.ReadLargestJpeg(file, out _, out _, out _), size, jpg, jpgOrientation);
            }
            catch (Exception exception) when (exception is InvalidDataException or ImageFormatException or NotSupportedException)
            {
                return null;
            }
        }
    }
}
