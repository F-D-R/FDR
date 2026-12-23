using System.Globalization;
using FDR.Tools.Library;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using MetadataExtractor.Formats.Exif.Makernotes;
using MetadataExtractor.Formats.Jpeg;
using ImageFormatException = SixLabors.ImageSharp.ImageFormatException;
using Size = SixLabors.ImageSharp.Size;

namespace FDR.Tuning
{
    // Reads what a photo's file tells about it. Neither its GPS position nor its owner's name is taken, as nothing here needs them.
    internal static class LibraryReader
    {
        // On the NAS each read costs more than its bytes, so a file's start is read in one go: it has all of this
        internal const int StartLength = 128 * 1024;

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
            if (!listed.IsRaw) return OfFile(listed, path);
            var photo = OfRaw(listed, path);
            return photo.Iso != null || jpgPath == null ? photo : WithItsJpgs(photo, OfFile(listed, jpgPath));
        }

        private static bool IsCrw(string name) => RawContent.FormatOf(name) == RawFormat.Crw;

        private static LibraryPhoto WithItsJpgs(LibraryPhoto photo, LibraryPhoto jpg)
        {
            photo = photo with
            {
                Taken = photo.Taken ?? jpg.Taken, Camera = photo.Camera ?? jpg.Camera, Lens = jpg.Lens ?? photo.Lens,
                Iso = jpg.Iso, Aperture = photo.Aperture ?? jpg.Aperture, Shutter = photo.Shutter ?? jpg.Shutter, FocalLength = photo.FocalLength ?? jpg.FocalLength
            };
            return photo.Width != null ? photo : photo with { Width = jpg.Width, Height = jpg.Height, Orientation = jpg.Orientation };
        }

        // Of a file in memory, as a small copy unzipped
        public static LibraryPhoto ReadWhole(LibraryPhoto listed, byte[] file) => Of(listed, ImageMetadataReader.ReadMetadata(new MemoryStream(file)));

        private static LibraryPhoto OfCrw(LibraryPhoto listed, string path, string? jpgPath)
        {
            using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
            var file = new FileParts(handle, StartLength);
            var content = RawContent.Read(file, path, true);
            var photo = OfCrw(listed, content);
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

        private static LibraryPhoto OfCrw(LibraryPhoto listed, RawContent content)
        {
            TiffEntry? EntryOf(List<TiffEntry> entries, ushort tag) => entries.FirstOrDefault(entry => entry.Tag == tag);
            return listed with
            {
                Taken = Measuring.TakenOf(EntryOf(content.Metadata.ExifEntries, ExifBlock.DateTimeOriginalTag)?.Text(), null),
                Camera = CameraOf(EntryOf(content.Metadata.ImageEntries, ExifBlock.MakeTag)?.Text(), EntryOf(content.Metadata.ImageEntries, ExifBlock.ModelTag)?.Text()),
                Lens = content.CrwFocalLengths is { } lens ? LensOf(lens.Shortest, lens.Longest) : null,
                Width = content.CrwSize?.Width,
                Height = content.CrwSize?.Height,
                Orientation = EntryOf(content.Metadata.ImageEntries, ExifBlock.OrientationTag)?.Numbers() is [var orientation] ? (int)orientation : null
            };
        }

        private static LibraryPhoto OfFile(LibraryPhoto listed, string path) => Of(listed, DirectoriesOf(path));

        // A NEF's EXIF doesn't give its size, and its start only its thumbnail's, but its own picture is as large as the photo.
        // A DNG's is smaller than its images.
        private static LibraryPhoto OfRaw(LibraryPhoto listed, string path)
        {
            var directories = DirectoriesOf(path);
            var photo = Of(listed, directories);
            if (photo.Width is not { } width || photo.Height is not { } height || SizeByExif(ExifOf(directories)).Width != null) return photo;
            return SizeOfPictureIn(path) is { } picture && (long)picture.Width * picture.Height > (long)width * height ? photo with { Width = picture.Width, Height = picture.Height } : photo;
        }

        // Null when it has no picture that can be read, which the rest doesn't need
        private static Size? SizeOfPictureIn(string path)
        {
            using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
            var file = new FileParts(handle, StartLength);
            try
            {
                RawContent.Read(file, path, false).ReadLargestJpeg(file, out var width, out var height, out _);
                return new Size(width, height);
            }
            catch (InvalidDataException)
            {
                return null;
            }
        }

        private static LibraryPhoto Of(LibraryPhoto listed, IReadOnlyList<MetadataExtractor.Directory> directories)
        {
            var image = directories.OfType<ExifIfd0Directory>().FirstOrDefault();
            var exif = ExifOf(directories);
            var (taken, exposure) = Measuring.TakenAndExposureOf(exif);
            var (width, height) = SizeOf(directories, exif);
            return listed with
            {
                Taken = taken,
                Camera = CameraOf(image?.GetString(ExifDirectoryBase.TagMake), image?.GetString(ExifDirectoryBase.TagModel)),
                Lens = Given(exif?.GetString(ExifDirectoryBase.TagLensModel)) ?? CanonLensOf(directories.OfType<CanonMakernoteDirectory>().FirstOrDefault(directory => directory.TagCount > 0)),
                Width = width,
                Height = height,
                Orientation = NumberOf(image, ExifDirectoryBase.TagOrientation) is >= 1 and <= 8 and var orientation ? orientation : null,
                Iso = exposure.Iso,
                Aperture = exposure.FNumber,
                Shutter = exposure.ExposureTime,
                FocalLength = exposure.FocalLength
            };
        }

        private static IReadOnlyList<MetadataExtractor.Directory> DirectoriesOf(string path)
        {
            byte[] start;
            bool isWhole;
            using (var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess))
            {
                var file = new FileParts(handle, StartLength);
                isWhole = file.Length <= StartLength;
                start = file.Read(0, (int)Math.Min(file.Length, StartLength)).ToArray();
            }
            // One with long segments before its picture is read in many small reads
            return DirectoriesOfStart(start, isWhole) ?? ImageMetadataReader.ReadMetadata(path);
        }

        // The directories of a RAW's other images are of this type too
        private static ExifSubIfdDirectory? ExifOf(IReadOnlyList<MetadataExtractor.Directory> directories) =>
            directories.OfType<ExifSubIfdDirectory>().FirstOrDefault(directory => directory.ContainsTag(ExifDirectoryBase.TagExposureTime) || directory.ContainsTag(ExifDirectoryBase.TagDateTimeOriginal));

        // Null if a file's start doesn't tell enough: a JPG's size comes after its EXIF
        internal static IReadOnlyList<MetadataExtractor.Directory>? DirectoriesOfStart(byte[] start, bool isWhole)
        {
            try
            {
                var directories = ImageMetadataReader.ReadMetadata(new MemoryStream(start));
                return isWhole || directories.OfType<JpegDirectory>().Any() || ExifOf(directories) != null ? directories : null;
            }
            catch (Exception exception) when (!isWhole && exception is ImageProcessingException or IOException)
            {
                return null;
            }
        }

        // The JPG's own; a RAW's as its EXIF gives it, else its largest image's, as its first one can be a small preview
        private static (int? Width, int? Height) SizeOf(IReadOnlyList<MetadataExtractor.Directory> directories, ExifSubIfdDirectory? exif)
        {
            var jpg = SizeIn(directories.OfType<JpegDirectory>().FirstOrDefault(), JpegDirectory.TagImageWidth, JpegDirectory.TagImageHeight);
            if (jpg.Width != null) return jpg;
            var photo = SizeByExif(exif);
            return photo.Width != null ? photo
                : directories.OfType<ExifDirectoryBase>().Select(directory => SizeIn(directory, ExifDirectoryBase.TagImageWidth, ExifDirectoryBase.TagImageHeight)).OrderByDescending(size => (long)(size.Width ?? 0) * (size.Height ?? 0)).FirstOrDefault();
        }

        private static (int? Width, int? Height) SizeByExif(ExifSubIfdDirectory? exif) => SizeIn(exif, ExifDirectoryBase.TagExifImageWidth, ExifDirectoryBase.TagExifImageHeight);

        private static (int? Width, int? Height) SizeIn(MetadataExtractor.Directory? directory, int widthTag, int heightTag) =>
            NumberOf(directory, widthTag) is { } width && NumberOf(directory, heightTag) is { } height ? (width, height) : (null, null);

        // The cameras before EXIF had the lens name it in Canon's own part, the first ones only by its focal lengths
        private static string? CanonLensOf(CanonMakernoteDirectory? canon)
        {
            if (canon == null) return null;
            if (Given(canon.GetString(CanonMakernoteDirectory.TagLensModel)) is { } name) return name;
            var (longest, shortest, unit) = (NumberOf(canon, CanonMakernoteDirectory.CameraSettings.TagLongFocalLength), NumberOf(canon, CanonMakernoteDirectory.CameraSettings.TagShortFocalLength), NumberOf(canon, CanonMakernoteDirectory.CameraSettings.TagFocalUnitsPerMm));
            return longest != null && shortest != null && unit != null ? LensOf((double)shortest / unit.Value, (double)longest / unit.Value) : null;
        }

        private static string LensOf(double shortest, double longest) =>
            string.Intern(shortest == longest ? string.Create(CultureInfo.InvariantCulture, $"{shortest:0.#} mm") : string.Create(CultureInfo.InvariantCulture, $"{shortest:0.#}-{longest:0.#} mm"));

        private static string? CameraOf(string? make, string? model)
        {
            make = Given(make);
            model = Given(model);
            return make == null || model == null || model.StartsWith(make, StringComparison.OrdinalIgnoreCase) ? model ?? make : string.Intern($"{make} {model}");
        }

        private static int? NumberOf(MetadataExtractor.Directory? directory, int tag) => directory != null && directory.TryGetInt32(tag, out var number) && number > 0 ? number : null;

        // The same few names on hundreds of thousands of photos, so each is kept once
        private static string? Given(string? text) => string.IsNullOrWhiteSpace(text) ? null : string.Intern(text.Trim());
    }
}
