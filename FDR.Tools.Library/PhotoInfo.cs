using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using MetadataExtractor.Formats.Exif.Makernotes;
using MetadataExtractor.Formats.Jpeg;

namespace FDR.Tools.Library
{
    // What a photo's file tells of the shot and of its picture, null where it doesn't. The size is as the file has it, not
    // turned upright.
    internal sealed record PhotoInfo
    {
        // The camera's clock
        public DateTime? Captured { get; init; }

        // E.g. +02:00
        public string? TimeZone { get; init; }

        // As in the EXIF, with the maker if the model doesn't have it
        public string? Camera { get; init; }

        public string? Lens { get; init; }

        public int? Iso { get; init; }

        public double? Aperture { get; init; }

        // In seconds
        public double? ShutterSpeed { get; init; }

        // In millimetres
        public double? FocalLength { get; init; }

        public double? ExposureCompensation { get; init; }

        // In metres
        public double? FocusDistance { get; init; }

        // In degrees, south and west negative
        public double? Latitude { get; init; }

        public double? Longitude { get; init; }

        // In metres, below the sea negative
        public double? Altitude { get; init; }

        public int? Width { get; init; }

        public int? Height { get; init; }

        // As in the EXIF, 1 to 8
        public int? Orientation { get; init; }

        public int? UprightWidth => IsOnItsSide ? Height : Width;

        public int? UprightHeight => IsOnItsSide ? Width : Height;

        private bool IsOnItsSide => Orientation is >= 5 and <= 8;
    }

    // Reads it of a RAW, a JPG or a HEIC. The owner's name isn't taken, as nothing needs it.
    internal static partial class PhotoInfoReader
    {
        // On a NAS each read costs more than its bytes, so a file's start is read in one go: it has all of this
        internal const int StartLength = 128 * 1024;

        private const int OffsetTimeOriginalTag = 0x9011;

        // Canon's file info: the farthest and the nearest place the lens may be focused at, in centimetres, 65535 for infinity
        private const int CanonFileInfoTag = 0x0093;
        private const int FarthestFocusAt = 20;
        private const int NearestFocusAt = 21;

        public static PhotoInfo Read(string path)
        {
            var format = RawContent.FormatOf(path);
            if (format == RawFormat.Crw) return OfCrw(path);
            var directories = DirectoriesOf(path);
            var info = Of(directories);
            return format == null ? info : WithTheSizeOfItsPicture(info, directories, path);
        }

        // Of a file in memory
        public static PhotoInfo Read(byte[] file) => Of(ImageMetadataReader.ReadMetadata(new MemoryStream(file)));

        private static PhotoInfo OfCrw(string path)
        {
            using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
            return OfCrw(RawContent.Read(new FileParts(handle, StartLength), path, true));
        }

        // A CRW doesn't tell its exposure
        internal static PhotoInfo OfCrw(RawContent content)
        {
            ArgumentNullException.ThrowIfNull(content);
            TiffEntry? EntryOf(List<TiffEntry> entries, ushort tag) => entries.FirstOrDefault(entry => entry.Tag == tag);
            return new PhotoInfo
            {
                Captured = Measuring.TakenOf(EntryOf(content.Metadata.ExifEntries, ExifBlock.DateTimeOriginalTag)?.Text(), null),
                Camera = CameraOf(EntryOf(content.Metadata.ImageEntries, ExifBlock.MakeTag)?.Text(), EntryOf(content.Metadata.ImageEntries, ExifBlock.ModelTag)?.Text()),
                Lens = content.CrwFocalLengths is { } lens ? LensOf(lens.Shortest, lens.Longest) : null,
                Width = content.CrwSize?.Width,
                Height = content.CrwSize?.Height,
                Orientation = EntryOf(content.Metadata.ImageEntries, ExifBlock.OrientationTag)?.Numbers() is [var orientation] ? (int)orientation : null
            };
        }

        // A NEF's EXIF doesn't give its size, and its start only its thumbnail's, but its own picture is as large as the photo.
        // A DNG's is smaller than its images.
        private static PhotoInfo WithTheSizeOfItsPicture(PhotoInfo info, IReadOnlyList<MetadataExtractor.Directory> directories, string path)
        {
            if (info.Width is not { } width || info.Height is not { } height || SizeByExif(ExifOf(directories)).Width != null) return info;
            return SizeOfPictureIn(path) is { } picture && (long)picture.Width * picture.Height > (long)width * height ? info with { Width = picture.Width, Height = picture.Height } : info;
        }

        // Null when it has no picture that can be read, which the rest doesn't need
        private static (int Width, int Height)? SizeOfPictureIn(string path)
        {
            using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
            var file = new FileParts(handle, StartLength);
            try
            {
                RawContent.Read(file, path, false).ReadLargestJpeg(file, out var width, out var height, out _);
                return (width, height);
            }
            catch (InvalidDataException)
            {
                return null;
            }
        }

        private static PhotoInfo Of(IReadOnlyList<MetadataExtractor.Directory> directories)
        {
            var image = directories.OfType<ExifIfd0Directory>().FirstOrDefault();
            var exif = ExifOf(directories);
            var canon = directories.OfType<CanonMakernoteDirectory>().FirstOrDefault(directory => directory.TagCount > 0);
            var (taken, exposure) = Measuring.TakenAndExposureOf(exif);
            var (width, height) = SizeOf(directories, exif);
            var (latitude, longitude, altitude) = PlaceOf(directories.OfType<GpsDirectory>().FirstOrDefault());
            return new PhotoInfo
            {
                Captured = taken,
                TimeZone = exif?.GetString(OffsetTimeOriginalTag)?.Trim() is { } zone && TimeZonePattern().IsMatch(zone) ? string.Intern(zone) : null,
                Camera = CameraOf(image?.GetString(ExifDirectoryBase.TagMake), image?.GetString(ExifDirectoryBase.TagModel)),
                Lens = Given(exif?.GetString(ExifDirectoryBase.TagLensModel)) ?? CanonLensOf(canon),
                Iso = exposure.Iso,
                Aperture = exposure.FNumber,
                ShutterSpeed = exposure.ExposureTime,
                FocalLength = exposure.FocalLength,
                ExposureCompensation = NumberOf(exif, ExifDirectoryBase.TagExposureBias) is { } compensation ? Math.Round(compensation, 2) : null,
                FocusDistance = FocusDistanceOf(canon),
                Latitude = latitude,
                Longitude = longitude,
                Altitude = altitude,
                Width = width,
                Height = height,
                Orientation = PositiveOf(image, ExifDirectoryBase.TagOrientation) is >= 1 and <= 8 and var orientation ? orientation : null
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

        // The directories of a RAW's other images are of this type too
        private static ExifSubIfdDirectory? ExifOf(IReadOnlyList<MetadataExtractor.Directory> directories) =>
            directories.OfType<ExifSubIfdDirectory>().FirstOrDefault(directory => directory.ContainsTag(ExifDirectoryBase.TagExposureTime) || directory.ContainsTag(ExifDirectoryBase.TagDateTimeOriginal));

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
            PositiveOf(directory, widthTag) is { } width && PositiveOf(directory, heightTag) is { } height ? (width, height) : (null, null);

        // A receiver without a fix can write zeros, a place in the sea off Africa
        private static (double? Latitude, double? Longitude, double? Altitude) PlaceOf(GpsDirectory? gps)
        {
            if (gps?.TryGetGeoLocation(out var place) != true || place.IsZero) return (null, null, null);
            var altitude = NumberOf(gps, GpsDirectory.TagAltitude);
            if (altitude != null && gps.TryGetInt32(GpsDirectory.TagAltitudeRef, out var below) && below == 1) altitude = -altitude;
            return (Math.Round(place.Latitude, 7), Math.Round(place.Longitude, 7), altitude is { } metres ? Math.Round(metres, 1) : null);
        }

        // The middle of the two places it's between, or the nearest one when it reaches to infinity
        private static double? FocusDistanceOf(CanonMakernoteDirectory? canon)
        {
            if (canon?.GetObject(CanonFileInfoTag) is not ushort[] info || info.Length <= NearestFocusAt) return null;
            var (farthest, nearest) = (info[FarthestFocusAt], info[NearestFocusAt]);
            if (farthest == 0 || nearest is 0 or ushort.MaxValue) return null;
            return farthest == ushort.MaxValue ? nearest / 100.0 : Math.Round((farthest + nearest) / 200.0, 2);
        }

        // The cameras before EXIF had the lens name it in Canon's own part, the first ones only by its focal lengths
        private static string? CanonLensOf(CanonMakernoteDirectory? canon)
        {
            if (canon == null) return null;
            if (Given(canon.GetString(CanonMakernoteDirectory.TagLensModel)) is { } name) return name;
            var (longest, shortest, unit) = (PositiveOf(canon, CanonMakernoteDirectory.CameraSettings.TagLongFocalLength), PositiveOf(canon, CanonMakernoteDirectory.CameraSettings.TagShortFocalLength), PositiveOf(canon, CanonMakernoteDirectory.CameraSettings.TagFocalUnitsPerMm));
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

        private static int? PositiveOf(MetadataExtractor.Directory? directory, int tag) => directory != null && directory.TryGetInt32(tag, out var number) && number > 0 ? number : null;

        private static double? NumberOf(MetadataExtractor.Directory? directory, int tag) => directory != null && directory.TryGetRational(tag, out var value) && value.Denominator != 0 ? value.ToDouble() : null;

        // The same few names on hundreds of thousands of photos, so each is kept once
        private static string? Given(string? text) => string.IsNullOrWhiteSpace(text) ? null : string.Intern(text.Trim());

        [GeneratedRegex(@"^[+-]\d\d:\d\d$", RegexOptions.CultureInvariant)]
        private static partial Regex TimeZonePattern();
    }
}
