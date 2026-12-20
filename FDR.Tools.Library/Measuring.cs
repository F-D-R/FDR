using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using Newtonsoft.Json;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace FDR.Tools.Library
{
    // The exposure as the photo's EXIF gives it: the exposure time in seconds, the f-number, the ISO and the focal length in
    // millimetres; what it doesn't give is null
    internal sealed record Exposure(double? ExposureTime, double? FNumber, int? Iso, double? FocalLength)
    {
        // How bright the light was, as the exposure tells it: the exposure value at ISO 100, one more for twice the light (about
        // 15 in sunshine, 7 at dusk). The noise, and the noise reduction that smears the detail, grow as it falls.
        [JsonIgnore]
        public double? LightValue => ExposureTime > 0 && FNumber > 0 && Iso > 0 ? Math.Log2(FNumber.Value * FNumber.Value / ExposureTime.Value) - Math.Log2(Iso.Value / 100.0) : null;
    }

    // How sharp the photo is at its AF place: the steepness of the edges in the square of Measuring.SquareSize pixels centred at
    // CentreX, CentreY of the picture measured (0.31 for 31%, see Measuring.Steepness), null with too few strong edges, and how
    // many strong edges it's of
    internal sealed record SharpnessMeasure(int CentreX, int CentreY, double? Steepness, int StrongEdges);

    // The light in the square of Measuring.AroundSize pixels around the sharpness square's centre: the median brightness and
    // that of its brightest tenth, 0 to 255, the share burnt out (a colour at 250 or more) and the share dark (below 25)
    internal sealed record LightMeasure(double Median, double BrightestTenth, double BurntShare, double DarkShare);

    // What's measured of a photo: the size of the picture measured, the shooting time to the hundredth, the exposure, the AF
    // place (or why there's none, and whether that's because it can't be read), the sharpness, the light and the detail
    // energy at the AF place (null without one), and each colour's averages across and down the picture (see
    // Measuring.Averages)
    internal sealed record PhotoMeasures(int Width, int Height, DateTime? Taken, Exposure Exposure, AutofocusPlace? Place, string? WhyNoPlace, bool PlaceUnreadable,
        SharpnessMeasure? Sharpness, LightMeasure? Light, double? Detail, int[][] ColumnAverages, int[][] RowAverages);

    // Measures a photo without the model, as calibrated on the user's judgements of eyes at 200% (see docs/analysis.md): at the
    // picture's own pixels, never resampled, so the measures mean the same look at 100% on every camera
    internal static class Measuring
    {
        // Raised when a measure changes, so the photos measured the older way are measured again; not by every program update
        internal const int Version = 1;

        internal const int SquareSize = 128;
        internal const int AroundSize = 192;
        internal const int Step = 32;
        private const int Reach = 5;
        private const int LeastRise = 24;
        private const int LeastEdges = 12;
        private const double Part = 0.9;
        private const int Border = Reach + 2;
        private const int PatchSize = SquareSize + 2 * Border;

        private const ushort ExposureTimeTag = 0x829A;
        private const ushort FNumberTag = 0x829D;
        private const ushort IsoTag = 0x8827;
        private const ushort IsoSpeedTag = 0x8833;
        private const ushort FocalLengthTag = 0x920A;
        private const ushort SubSecTimeOriginalTag = 0x9291;

        // A photo with a RAW is measured on the RAW's largest JPEG image, the camera's own picture, as its JPG may be edited or
        // cropped; one without on its JPG. A file that can't be read is an IOException, an InvalidDataException, an
        // UnauthorizedAccessException or MetadataExtractor's ImageProcessingException; a picture that can't be decoded an
        // ImageFormatException.
        internal static PhotoMeasures Measure(FileInfo? raw, FileInfo jpg)
        {
            ArgumentNullException.ThrowIfNull(jpg);
            if (raw == null)
            {
                var (jpgTaken, jpgExposure) = TakenAndExposureOf(jpg);
                using var jpgPicture = Image.Load<Rgb24>(jpg.FullName);
                return MeasurePicture(jpgPicture, jpgTaken, jpgExposure, null, "it has no RAW", false);
            }
            using var handle = File.OpenHandle(raw.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
            var file = new FileParts(handle, 256 * 1024);
            var content = RawContent.Read(file, raw.Name, true);
            var (taken, exposure) = TakenAndExposureOf(content.Metadata);
            var (place, whyNoPlace, placeUnreadable) = ReadPlace(file, content);
            var jpeg = content.ReadLargestJpeg(file, out _, out _, out _);
            using var picture = Image.Load<Rgb24>(jpeg);
            return MeasurePicture(picture, taken, exposure, place, whyNoPlace, placeUnreadable);
        }

        // The shooting time alone, to find a renamed photo, read as Measure reads it
        internal static DateTime? ReadTaken(FileInfo? raw, FileInfo jpg)
        {
            ArgumentNullException.ThrowIfNull(jpg);
            if (raw == null) return TakenAndExposureOf(jpg).Taken;
            using var handle = File.OpenHandle(raw.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
            var file = new FileParts(handle, 256 * 1024);
            return TakenAndExposureOf(RawContent.Read(file, raw.Name, true).Metadata).Taken;
        }

        // The AF place by the reader of the RAW's camera, or why there's none; a record that's missing or broken is told as one
        // that can't be read, and the rest is measured
        internal static (AutofocusPlace? Place, string? WhyNone, bool Unreadable) ReadPlace(FileParts file, RawContent content)
        {
            ArgumentNullException.ThrowIfNull(file);
            ArgumentNullException.ThrowIfNull(content);
            var reader = AutofocusReaders.For(content);
            if (reader == null) return (null, $"the AF place of its camera isn't read yet ({AutofocusReaders.CameraOf(content)})", false);
            try
            {
                var place = reader.Read(file, content);
                return (place, place.Box == null ? "the camera recorded no AF area" : null, false);
            }
            catch (InvalidDataException exception)
            {
                return (null, exception.Message, true);
            }
        }

        private static (DateTime? Taken, Exposure Exposure) TakenAndExposureOf(RawMetadata metadata)
        {
            TiffEntry? EntryOf(ushort tag) => metadata.ExifEntries.FirstOrDefault(entry => entry.Tag == tag);
            double? FractionOf(ushort tag) => EntryOf(tag)?.Rationals() is [var value] && double.IsFinite(value) && value > 0 ? value : null;
            long? NumberOf(ushort tag) => EntryOf(tag)?.Numbers() is [var value] && value > 0 ? value : null;
            var iso = NumberOf(IsoTag);
            if (iso == ushort.MaxValue && NumberOf(IsoSpeedTag) is { } isoSpeed) iso = isoSpeed;
            var exposure = new Exposure(FractionOf(ExposureTimeTag), FractionOf(FNumberTag), iso is { } value && value <= int.MaxValue ? (int)value : null, FractionOf(FocalLengthTag));
            return (TakenOf(EntryOf(ExifBlock.DateTimeOriginalTag)?.Text(), EntryOf(SubSecTimeOriginalTag)?.Text()), exposure);
        }

        private static (DateTime? Taken, Exposure Exposure) TakenAndExposureOf(FileInfo jpg)
        {
            var exif = ImageMetadataReader.ReadMetadata(jpg.FullName).OfType<ExifSubIfdDirectory>().FirstOrDefault();
            if (exif == null) return (null, new Exposure(null, null, null, null));
            double? FractionOf(int tag) => exif.TryGetRational(tag, out var value) && value.Denominator != 0 && value.ToDouble() > 0 ? value.ToDouble() : null;
            int? iso = exif.TryGetInt32(ExifDirectoryBase.TagIsoEquivalent, out var number) && number > 0 ? number : null;
            if (iso == ushort.MaxValue && exif.TryGetInt32(ExifDirectoryBase.TagIsoSpeed, out var isoSpeed) && isoSpeed > 0) iso = isoSpeed;
            var exposure = new Exposure(FractionOf(ExifDirectoryBase.TagExposureTime), FractionOf(ExifDirectoryBase.TagFNumber), iso, FractionOf(ExifDirectoryBase.TagFocalLength));
            return (TakenOf(exif.GetString(ExifDirectoryBase.TagDateTimeOriginal), exif.GetString(ExifDirectoryBase.TagSubsecondTimeOriginal)), exposure);
        }

        // The date and time as EXIF writes it, "2024:05:17 06:12:34", and the digits of its fraction of a second, "56" for 0.56
        internal static DateTime? TakenOf(string? date, string? subSecond)
        {
            if (date == null || !DateTime.TryParseExact(date.Trim(), "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var taken)) return null;
            var digits = subSecond?.Trim();
            if (!string.IsNullOrEmpty(digits) && digits.Length <= 7 && digits.All(char.IsAsciiDigit))
                taken = taken.AddTicks(long.Parse(digits.PadRight(7, '0'), CultureInfo.InvariantCulture));
            return taken;
        }

        // The AF place's box is in the camera's pixels, scaled to the picture's, as a camera's largest JPEG may be smaller. An
        // eye is measured in the square at its centre, as calibrated; a face, a head or a body at its sharpest spot, the square
        // moved across it in steps; the AF area alone at its centre.
        internal static PhotoMeasures MeasurePicture(Image<Rgb24> picture, DateTime? taken, Exposure exposure, AutofocusPlace? place, string? whyNoPlace, bool placeUnreadable)
        {
            ArgumentNullException.ThrowIfNull(picture);
            ArgumentNullException.ThrowIfNull(exposure);
            var (columns, rows) = Averages(picture);
            SharpnessMeasure? sharpness = null;
            LightMeasure? light = null;
            double? detail = null;
            if (place?.Box is { } box && place.ImageWidth > 0 && place.ImageHeight > 0)
            {
                double scaleX = (double)picture.Width / place.ImageWidth, scaleY = (double)picture.Height / place.ImageHeight;
                int centreX = (int)Math.Round(box.CentreX * scaleX), centreY = (int)Math.Round(box.CentreY * scaleY);
                int width = Math.Max(1, (int)Math.Round(box.Width * scaleX)), height = Math.Max(1, (int)Math.Round(box.Height * scaleY));
                bool atSharpestSpot = place is { TracksAPart: true, TrackedBox: not null } && place.Tracked != TrackedPart.Eye;
                var xs = atSharpestSpot ? CentresAcross(centreX - width / 2, width) : [centreX];
                var ys = atSharpestSpot ? CentresAcross(centreY - height / 2, height) : [centreY];
                int[] lightAndDetail = [PatchSize, AroundSize, AroundSize + 2];
                var gray = new GrayArea(picture, Covering([xs[0], xs[^1], centreX], lightAndDetail, picture.Width), Covering([ys[0], ys[^1], centreY], lightAndDetail, picture.Height));
                sharpness = Sharpest(gray, xs, ys, centreX, centreY);
                light = LightAround(gray, sharpness.CentreX, sharpness.CentreY);
                detail = DetailAround(gray, sharpness.CentreX, sharpness.CentreY);
            }
            return new PhotoMeasures(picture.Width, picture.Height, taken, exposure, place, whyNoPlace, placeUnreadable, sharpness, light, detail, columns, rows);
        }

        // Each colour's average over every 8 columns and every 8 rows, in tenths (183.4 as 1834), red, green and blue: the picture
        // at an eighth of its size as profiles across and down, to tell the shots of a pose. The last 8 may be fewer.
        internal static (int[][] Columns, int[][] Rows) Averages(Image<Rgb24> picture)
        {
            ArgumentNullException.ThrowIfNull(picture);
            int width = picture.Width, height = picture.Height, across = (width + 7) / 8, down = (height + 7) / 8;
            long[][] columns = [new long[across], new long[across], new long[across]];
            long[][] rows = [new long[down], new long[down], new long[down]];
            picture.ProcessPixelRows(accessor =>
            {
                for (int y = 0; y < accessor.Height; y++)
                {
                    var row = accessor.GetRowSpan(y);
                    long red = 0, green = 0, blue = 0;
                    for (int x = 0; x < row.Length; x++)
                    {
                        var pixel = row[x];
                        columns[0][x >> 3] += pixel.R;
                        columns[1][x >> 3] += pixel.G;
                        columns[2][x >> 3] += pixel.B;
                        red += pixel.R;
                        green += pixel.G;
                        blue += pixel.B;
                    }
                    rows[0][y >> 3] += red;
                    rows[1][y >> 3] += green;
                    rows[2][y >> 3] += blue;
                }
            });
            return (InTenths(columns, width, height), InTenths(rows, height, width));

            static int[][] InTenths(long[][] sums, int length, int crosswise) => sums.Select(colour => colour.Select((sum, at) =>
                (int)Math.Round(10.0 * sum / (Math.Min(8, length - at * 8) * (double)crosswise))).ToArray()).ToArray();
        }

        // The centres of the squares across a side of the box from start, a step apart, each square inside it; its centre alone if
        // it's narrower than a square
        private static int[] CentresAcross(int start, int length)
        {
            if (length <= SquareSize) return [start + length / 2];
            var centres = new List<int>();
            for (int centre = start + SquareSize / 2; centre + SquareSize / 2 <= start + length; centre += Step) centres.Add(centre);
            return centres.ToArray();
        }

        // Where a square of a size around a centre lies in a picture's side: inside it, moved in at its edges, smaller only if the
        // side is
        internal static (int Start, int Length) Place(int centre, int size, int side)
        {
            int length = Math.Min(size, side);
            return (Math.Clamp(centre - size / 2, 0, side - length), length);
        }

        // The part of a side the squares of the sizes around the centres take: the first and the last square's, and the one at
        // the box's centre, which isn't always among them; for the steepness its patch, for the light and the detail their squares
        // too, the detail's a pixel larger
        private static (int Start, int Length) Covering(int[] centres, int[] sizes, int side)
        {
            int start = side, end = 0;
            foreach (var centre in centres)
                foreach (var size in sizes)
                {
                    var (from, length) = Place(centre, size, side);
                    start = Math.Min(start, from);
                    end = Math.Max(end, from + length);
                }
            return (start, end - start);
        }

        // The square of the highest steepness among the centres, the first one of them if several; with none of enough strong
        // edges, the one at the box's centre, which may have them only when it isn't among the centres
        private static SharpnessMeasure Sharpest(GrayArea gray, int[] xs, int[] ys, int centreX, int centreY)
        {
            var (left, width) = Covering([xs[0], xs[^1], centreX], [PatchSize], gray.PictureWidth);
            var (top, height) = Covering([ys[0], ys[^1], centreY], [PatchSize], gray.PictureHeight);
            var edges = new Edges(gray, left, top, width, height);

            SharpnessMeasure? sharpest = null;
            foreach (var y in ys)
                foreach (var x in xs)
                {
                    var measure = edges.SteepnessAround(x, y);
                    if (measure.Steepness != null && (sharpest?.Steepness == null || measure.Steepness > sharpest.Steepness)) sharpest = measure;
                }
            return sharpest ?? edges.SteepnessAround(centreX, centreY);
        }

        private static LightMeasure LightAround(GrayArea gray, int centreX, int centreY)
        {
            var (left, width) = Place(centreX, AroundSize, gray.PictureWidth);
            var (top, height) = Place(centreY, AroundSize, gray.PictureHeight);
            var values = new double[width * height];
            int burnt = 0, dark = 0, count = 0;
            for (int y = top; y < top + height; y++)
                for (int x = left; x < left + width; x++)
                {
                    var value = gray.At(x, y);
                    values[count++] = value;
                    if (gray.BrightestAt(x, y) >= 250) burnt++;
                    if (value < 25) dark++;
                }
            Array.Sort(values);
            return new LightMeasure(Math.Round(Percentile(values, 0.5), 1), Math.Round(Percentile(values, 0.9), 1), Math.Round((double)burnt / count, 4), Math.Round((double)dark / count, 4));
        }

        // The detail energy: the variance of the brightness's Laplacian (each pixel four times against its four neighbours)
        private static double DetailAround(GrayArea gray, int centreX, int centreY)
        {
            var (left, width) = Place(centreX, AroundSize + 2, gray.PictureWidth);
            var (top, height) = Place(centreY, AroundSize + 2, gray.PictureHeight);
            double sum = 0, squares = 0;
            int count = 0;
            for (int y = top + 1; y < top + height - 1; y++)
                for (int x = left + 1; x < left + width - 1; x++)
                {
                    double laplacian = 4.0 * gray.At(x, y) - gray.At(x - 1, y) - gray.At(x + 1, y) - gray.At(x, y - 1) - gray.At(x, y + 1);
                    sum += laplacian;
                    squares += laplacian * laplacian;
                    count++;
                }
            if (count == 0) return 0;
            double mean = sum / count;
            return Math.Round(Math.Max(0, squares / count - mean * mean), 1);
        }

        // Of values in order, interpolated between the two nearest, as numpy's default
        internal static double Percentile(double[] ordered, double part)
        {
            ArgumentNullException.ThrowIfNull(ordered);
            if (ordered.Length == 0) return 0;
            double position = part * (ordered.Length - 1);
            int below = (int)Math.Floor(position), above = (int)Math.Ceiling(position);
            return ordered[below] + (ordered[above] - ordered[below]) * (position - below);
        }

        // The brightness of a part of the picture, a byte a pixel (0.2126 red, 0.7152 green and 0.0722 blue, as calibrated), and
        // each pixel's brightest colour, for the share burnt out
        private sealed class GrayArea
        {
            private readonly byte[] gray;
            private readonly byte[] brightest;
            private readonly int left, top, width;

            public GrayArea(Image<Rgb24> picture, (int Start, int Length) across, (int Start, int Length) down)
            {
                PictureWidth = picture.Width;
                PictureHeight = picture.Height;
                (left, width) = across;
                top = down.Start;
                int height = down.Length;
                gray = new byte[width * height];
                brightest = new byte[width * height];
                picture.ProcessPixelRows(accessor =>
                {
                    for (int y = 0; y < height; y++)
                    {
                        var row = accessor.GetRowSpan(top + y).Slice(left, width);
                        for (int x = 0; x < width; x++)
                        {
                            var pixel = row[x];
                            gray[y * width + x] = (byte)Math.Round(0.2126 * pixel.R + 0.7152 * pixel.G + 0.0722 * pixel.B);
                            brightest[y * width + x] = Math.Max(pixel.R, Math.Max(pixel.G, pixel.B));
                        }
                    }
                });
            }

            public int PictureWidth { get; }

            public int PictureHeight { get; }

            public byte At(int x, int y) => gray[(y - top) * width + x - left];

            public byte BrightestAt(int x, int y) => brightest[(y - top) * width + x - left];
        }

        // How steep the edges are: each strong edge's step from one pixel to the next against the whole rise around it, after a
        // light blur, so 1 would be an edge within a pixel and an ideal one measures 0.375; the noise's weak edges are left out.
        // Worked out once for the part of the picture the squares take, the same as for each square on its own (the prototype's
        // way), as a square leaves out the border its own blur and maxima would differ in.
        private sealed class Edges
        {
            private readonly int left, top, width, height, pictureWidth, pictureHeight;
            private readonly List<(int X, int Y, double Steepness)>[,] cells;

            public Edges(GrayArea gray, int left, int top, int width, int height)
            {
                (this.left, this.top, this.width, this.height) = (left, top, width, height);
                (pictureWidth, pictureHeight) = (gray.PictureWidth, gray.PictureHeight);
                var blurred = new float[width * height];
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        int px = left + x, py = top + y;
                        blurred[y * width + x] = x == 0 || y == 0 || x == width - 1 || y == height - 1 ? gray.At(px, py)
                            : (4f * gray.At(px, py) + 2f * (gray.At(px - 1, py) + gray.At(px + 1, py) + gray.At(px, py - 1) + gray.At(px, py + 1))
                                + gray.At(px - 1, py - 1) + gray.At(px + 1, py - 1) + gray.At(px - 1, py + 1) + gray.At(px + 1, py + 1)) / 16f;
                    }
                var magnitude = new float[width * height];
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        float gx = x == 0 || x == width - 1 ? 0 : (blurred[y * width + x + 1] - blurred[y * width + x - 1]) / 2f;
                        float gy = y == 0 || y == height - 1 ? 0 : (blurred[(y + 1) * width + x] - blurred[(y - 1) * width + x]) / 2f;
                        magnitude[y * width + x] = MathF.Sqrt(gx * gx + gy * gy);
                    }
                var highest = Slide(blurred, width, height, Reach, true);
                var lowest = Slide(blurred, width, height, Reach, false);
                var peaks = Slide(magnitude, width, height, 2, true);

                cells = new List<(int, int, double)>[(width + Step - 1) / Step, (height + Step - 1) / Step];
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        int at = y * width + x;
                        float rise = highest[at] - lowest[at];
                        if (magnitude[at] < peaks[at] - 1e-6f || rise < LeastRise) continue;
                        (cells[x / Step, y / Step] ??= new()).Add((left + x, top + y, magnitude[at] / Math.Max(rise, 1f)));
                    }
            }

            // The steepness in the square around a centre, its patch moved into the picture at its edges
            public SharpnessMeasure SteepnessAround(int centreX, int centreY)
            {
                var (patchLeft, patchWidth) = Place(centreX, PatchSize, pictureWidth);
                var (patchTop, patchHeight) = Place(centreY, PatchSize, pictureHeight);
                int fromX = patchLeft + Border, toX = patchLeft + patchWidth - Border, fromY = patchTop + Border, toY = patchTop + patchHeight - Border;
                var values = new List<double>();
                for (int cellY = Math.Max(0, (fromY - top) / Step); cellY <= Math.Min(cells.GetLength(1) - 1, (toY - 1 - top) / Step); cellY++)
                    for (int cellX = Math.Max(0, (fromX - left) / Step); cellX <= Math.Min(cells.GetLength(0) - 1, (toX - 1 - left) / Step); cellX++)
                        if (cells[cellX, cellY] is { } points)
                            values.AddRange(points.Where(point => point.X >= fromX && point.X < toX && point.Y >= fromY && point.Y < toY).Select(point => point.Steepness));
                values.Sort();
                double? steepness = values.Count >= LeastEdges ? Math.Round(Percentile(values.ToArray(), Part), 4) : null;
                return new SharpnessMeasure(patchLeft + patchWidth / 2, patchTop + patchHeight / 2, steepness, values.Count);
            }

            // Each value's highest (or lowest) within reach across and down, taking only the values inside
            private static float[] Slide(float[] values, int width, int height, int reach, bool highest)
            {
                var across = new float[values.Length];
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        float best = values[y * width + x];
                        for (int dx = Math.Max(0, x - reach); dx <= Math.Min(width - 1, x + reach); dx++)
                            best = highest ? Math.Max(best, values[y * width + dx]) : Math.Min(best, values[y * width + dx]);
                        across[y * width + x] = best;
                    }
                var result = new float[values.Length];
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        float best = across[y * width + x];
                        for (int dy = Math.Max(0, y - reach); dy <= Math.Min(height - 1, y + reach); dy++)
                            best = highest ? Math.Max(best, across[dy * width + x]) : Math.Min(best, across[dy * width + x]);
                        result[y * width + x] = best;
                    }
                return result;
            }
        }
    }
}
