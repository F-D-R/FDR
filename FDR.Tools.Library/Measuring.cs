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
using SixLabors.ImageSharp.Processing;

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
    // CentreX, CentreY of the picture measured (0.31, shown as 310, see Edges), null with too few strong edges, how many strong
    // edges were found, each pixel along an edge counted, and the few of them the steepness is the average of. Those are null without
    // a steepness, and where they aren't kept.
    internal sealed record SharpnessMeasure(int CentreX, int CentreY, double? Steepness, int StrongEdges, DecidingEdge[]? DecidingEdges = null)
    {
        public SharpnessMeasure WithoutDecidingEdges() => this with { DecidingEdges = null };
    }

    // A strong edge the sharpness comes from: its pixel in the picture measured, its steepness, and its direction, one of four (see
    // Edges). The steepness measured is the average of the directions' averages. Kept as [x, y, steepness, direction], as there are many.
    [JsonConverter(typeof(AsArrayConverter))]
    internal sealed record DecidingEdge(int X, int Y, double Steepness, int Direction)
    {
        private sealed class AsArrayConverter : JsonConverter<DecidingEdge>
        {
            public override DecidingEdge ReadJson(JsonReader reader, Type objectType, DecidingEdge? existingValue, bool hasExistingValue, JsonSerializer serializer) =>
                serializer.Deserialize<double[]>(reader) is { Length: 4 } values ? new((int)values[0], (int)values[1], values[2], (int)values[3]) : throw new JsonSerializationException("It isn't an edge.");

            public override void WriteJson(JsonWriter writer, DecidingEdge? edge, JsonSerializer serializer)
            {
                writer.WriteStartArray();
                writer.WriteValue(edge!.X);
                writer.WriteValue(edge.Y);
                writer.WriteValue(edge.Steepness);
                writer.WriteValue(edge.Direction);
                writer.WriteEndArray();
            }
        }
    }

    // The sharpness at the AF points in focus: how many points were measured, in how many squares (a point larger than two
    // squares, e.g. a zone, is split into squares), and the sharpest three squares of enough strong edges, the sharpest first. The
    // deciding edges are kept only with the photo's sharpness.
    internal sealed record PointsMeasure(int Points, int Squares, SharpnessMeasure[] Sharpest);

    // The light in the square of Measuring.AroundSize pixels around the sharpness square's centre: the median brightness and
    // that of its brightest tenth, 0 to 255, the share burnt out (a colour at 250 or more) and the share dark (below 25)
    internal sealed record LightMeasure(double Median, double BrightestTenth, double BurntShare, double DarkShare);

    // What's measured at a spot the AI model takes for an eye: how much it looks like one, the sharpness, the light and the detail
    // energy there
    internal sealed record EyeMeasure(double Score, SharpnessMeasure Sharpness, LightMeasure Light, double Detail);

    // What's measured of the eye itself, on its outline and Measuring.AroundTheEye around it: the sharpness there, null with fewer strong
    // edges than Measuring.LeastEdgesOfAnEye, and the eye's size, the width of a circle as large as the outline alone, in the picture's pixels
    internal sealed record EyeOutlineMeasure(SharpnessMeasure Sharpness, double Size);

    // The animal the AI model found (see AnimalHead): its head's middle and how much that looks like one, the head's and the body's
    // size, and the measures at its eye and at the second spot if there's one. Of the one the camera focused on also whether other
    // animals were seen (null if measured before that was kept), and the heads the search of the whole picture found, the clear ones
    // (see AnimalSearch), null if it wasn't searched; and of those, whether one is on another animal than the camera focused on. The
    // outline is that of the eye, null if measured before it was kept.
    internal sealed record AnimalMeasure(int HeadX, int HeadY, double HeadScore, int HeadSize, int BodySize, EyeMeasure Eye, EyeMeasure? SecondEye,
        bool? OthersSeen = null, AnimalMeasure[]? Others = null, bool? OnAnotherAnimal = null, EyeOutlineMeasure? Outline = null)
    {
        // Whether the eye itself tells the sharpness: not where nothing looks much like an eye, nor with too few edges on it, then the
        // square at the place that looks the most like one does
        [JsonIgnore]
        public bool AtTheOutline => Outline?.Sharpness.Steepness != null && LooksLikeAnEye;

        [JsonIgnore]
        public bool LooksLikeAnEye => Eye.Score >= AnimalHead.EyeToSee;

        [JsonIgnore]
        public SharpnessMeasure Sharpness => AtTheOutline ? Outline!.Sharpness : Eye.Sharpness;

        // Only with the deciding edges of its sharpness, as the other places' are never needed and there can be many heads
        public AnimalMeasure WithItsDecidingEdgesOnly() => this with
        {
            Eye = AtTheOutline ? Eye with { Sharpness = Eye.Sharpness.WithoutDecidingEdges() } : Eye,
            SecondEye = SecondEye == null ? null : SecondEye with { Sharpness = SecondEye.Sharpness.WithoutDecidingEdges() },
            Outline = AtTheOutline || Outline == null ? Outline : Outline with { Sharpness = Outline.Sharpness.WithoutDecidingEdges() }
        };

        // In whole thousandths, by the size of the eye, or of the animal where the eye itself doesn't tell the sharpness. The setting's
        // correction is that of an eye twice as large.
        public int SizeCorrection(int pictureHeight, int eyeSizeCorrection) =>
            AtTheOutline ? EyeSize.CorrectionOf(Outline!.Size, pictureHeight, eyeSizeCorrection) : AnimalSize.CorrectionOf(this, pictureHeight, eyeSizeCorrection);

        // The steepness at its eye, corrected by the size
        public double? CorrectedSteepness(int pictureHeight, int eyeSizeCorrection) =>
            Sharpness.Steepness is { } steepness ? Math.Max(0, Math.Round(steepness + SizeCorrection(pictureHeight, eyeSizeCorrection) / 1000.0, 4)) : null;

        // Another animal's head may tell more where this one's isn't clear, or is under the limit and others were seen beside it. Not
        // searched twice; what wasn't kept whether others were seen may have some.
        public bool NeedsTheSearch(int pictureHeight, int sharpFrom, int eyeSizeCorrection) =>
            Others == null && (HeadScore < AnimalHead.ClearScore || OthersSeen != false && (CorrectedSteepness(pictureHeight, eyeSizeCorrection) is not { } steepness || Levels.ThousandthsOf(steepness) < sharpFrom));

        // The head that decides, the sharpest of the clear ones, or null if there's none; of the others only one with a clear eye
        public AnimalMeasure? Deciding(int pictureHeight, int eyeSizeCorrection) =>
            new[] { this }.Concat((Others ?? []).Where(other => other.Eye.Score >= AnimalSearch.ClearEye)).Where(animal => animal.HeadScore >= AnimalHead.ClearScore)
                .MaxBy(animal => animal.CorrectedSteepness(pictureHeight, eyeSizeCorrection) ?? -1);
    }

    // What's measured of a photo: the size of the picture measured, the shooting time to the hundredth, the exposure, the AF
    // place (or why there's none, and whether that's because it can't be read), the sharpness, the light and the detail
    // energy at the AF place (null without one), what was measured at the AF points in focus if the sharpness was measured
    // there, each colour's averages across and down the picture (see Measuring.Averages), and the animal the AI model found, null
    // without the model or an AF place
    internal sealed record PhotoMeasures(int Width, int Height, DateTime? Taken, Exposure Exposure, AutofocusPlace? Place, string? WhyNoPlace, bool PlaceUnreadable,
        SharpnessMeasure? Sharpness, LightMeasure? Light, double? Detail, int[][] ColumnAverages, int[][] RowAverages, PointsMeasure? Points = null, AnimalMeasure? Animal = null)
    {
        // The animal whose eye, found by the AI model, the photo is judged at, or null if at the AF place: chosen in every run from
        // what's kept of both, so neither the model turned off nor another limit takes measuring again
        [JsonIgnore]
        public AnimalMeasure? JudgedAnimal { get; init; }

        // The setting the animal was chosen by, how much an eye twice as large counts as sharper, in thousandths
        [JsonIgnore]
        public int EyeSizeCorrection { get; init; }

        [JsonIgnore]
        public bool JudgedAtTheEyeFound => JudgedAnimal != null;

        // On the animal the camera focused on, not only on another one
        [JsonIgnore]
        public bool ClearHeadWhereFocused => Animal is { HeadScore: >= AnimalHead.ClearScore };

        // The AI model looked at the photo and found none, not on another animal either
        [JsonIgnore]
        public bool NoClearHead => Animal != null && JudgedAnimal == null;

        [JsonIgnore]
        public SharpnessMeasure? JudgedSharpness => JudgedAnimal != null ? JudgedAnimal.Sharpness : Sharpness;

        // In whole thousandths, so the sharpness measured and the one judged by, as shown, differ by it exactly
        [JsonIgnore]
        public int SizeCorrection => JudgedAnimal?.SizeCorrection(Height, EyeSizeCorrection) ?? 0;

        // What the photo is judged by and compared with the others: the steepness, at the eye found corrected by the size
        [JsonIgnore]
        public double? JudgedSteepness => JudgedAnimal != null ? JudgedAnimal.CorrectedSteepness(Height, EyeSizeCorrection) : Sharpness?.Steepness;

        [JsonIgnore]
        public LightMeasure? JudgedLight => JudgedAnimal != null ? JudgedAnimal.Eye.Light : Light;

        // At an eye found if the model is used and there's a clear head; with the model turned off, as if it had found nothing
        public PhotoMeasures ToJudge(bool withTheModel, int eyeSizeCorrection) =>
            withTheModel ? this with { JudgedAnimal = Animal?.Deciding(Height, eyeSizeCorrection), EyeSizeCorrection = eyeSizeCorrection } : this with { Animal = null, JudgedAnimal = null };

        // A picture smaller than the camera's by more than a tenth, across or down, is a small preview, not the camera's own
        // picture, which the sharpness is calibrated on, as it's a measure of the pixels
        [JsonIgnore]
        public bool OfASmallPreview => Place is { } place && (Width < SmallPreviewShare * place.ImageWidth || Height < SmallPreviewShare * place.ImageHeight);

        private const double SmallPreviewShare = 0.9;
    }

    // Measures a photo at its AF place and, with the AI model, at the eye it finds, as calibrated on the user's judgements of eyes
    // at 200% (see docs/analysis.md): at the picture's own pixels up to the calibration's size, ReferenceHeight rows, as the
    // steepness is a measure of the pixels; a larger picture is measured scaled down to that size, so a camera of more pixels isn't
    // measured softer
    internal static class Measuring
    {
        // The square measured at a place of an upright picture, in its pixels; the turn is the one that made it upright
        internal static RectangleF SquareAt(double x, double y, Size upright, RotateMode turn)
        {
            var scale = ScaleOf(turn is RotateMode.Rotate90 or RotateMode.Rotate270 ? upright.Width : upright.Height);
            (float Start, float Length) Along(double centre, int side)
            {
                var (start, length) = Place((int)Math.Round(centre * scale), PatchSize, (int)Math.Round(side * scale));
                return ((float)((start + Border) / scale), (float)((length - 2 * Border) / scale));
            }
            var (across, down) = (Along(x, upright.Width), Along(y, upright.Height));
            return new RectangleF(across.Start, down.Start, across.Length, down.Length);
        }

        // How much smaller a picture is measured
        internal static double ScaleOf(int pictureHeight) => pictureHeight > ReferenceHeight ? (double)ReferenceHeight / pictureHeight : 1;

        // Raised when a measure changes, so the photos measured the older way are measured again; not by every program update
        internal const int Version = 4;

        internal const int ReferenceHeight = 5464;

        internal const int SquareSize = 128;
        internal const int AroundSize = 192;
        internal const int Step = 32;
        private const int Reach = 5;
        private const int LeastRise = 24;
        private const int Along = 2;
        private const int Beside = 2;
        private const int LeastEdges = 80;

        // What's measured around the eye's outline, in percent of its radius, and the edges that takes at least. Even a sharp eye of up to
        // about 15 pixels has fewer than the square needs.
        internal const int AroundTheEye = 50;
        internal const int LeastEdgesOfAnEye = 20;

        private const int LeastEdgesOfADirection = 6;
        private const double Part = 0.9;
        private const int MostDecidingOfADirection = 10;
        private const int Border = Reach + 2;
        private const int PatchSize = SquareSize + 2 * Border;
        private const int BurntOutFrom = 250;

        private const ushort ExposureTimeTag = 0x829A;
        private const ushort FNumberTag = 0x829D;
        private const ushort IsoTag = 0x8827;
        private const ushort IsoSpeedTag = 0x8833;
        private const ushort FocalLengthTag = 0x920A;
        private const ushort SubSecTimeOriginalTag = 0x9291;

        // A photo with a RAW is measured on the RAW's largest JPEG image, the camera's own picture, as its JPG may be edited or
        // cropped; one without on its JPG. A file that can't be read is an IOException, an InvalidDataException, an
        // UnauthorizedAccessException or MetadataExtractor's ImageProcessingException; a picture that can't be decoded an
        // ImageFormatException. The limit, in thousandths, is that under which an eye isn't sharp, corrected by its size,
        // so the model looks for other animals. What the model saw of the animal is given to seen, to compare photos by it.
        internal static PhotoMeasures Measure(FileInfo? raw, FileInfo jpg, AiModelSession? model = null, int sharpFrom = 0, int eyeSizeCorrection = 0, Action<AnimalPatches>? seen = null)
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
            var measures = MeasurePicture(picture, taken, exposure, place, whyNoPlace, placeUnreadable);
            return model == null || measures.OfASmallPreview ? measures : measures with { Animal = AnimalOf(model, picture, place, AiModelSession.TurnOf(content.Metadata), sharpFrom, eyeSizeCorrection, seen) };
        }

        // The model looks at the picture upright; the places are kept in the picture's own pixels, as the others are
        internal static AnimalMeasure? AnimalOf(AiModelSession model, Image<Rgb24> picture, AutofocusPlace? place, RotateMode turn, int sharpFrom, int eyeSizeCorrection, Action<AnimalPatches>? seen = null)
        {
            using var turned = turn == RotateMode.None ? null : picture.Clone(context => context.Rotate(turn));
            var upright = turned ?? picture;
            var outline = AnimalOutline.Find(model, upright, place, turn);
            if (outline == null) return null;
            var head = AnimalHead.Of(model, upright, outline);
            seen?.Invoke(AnimalPatches.Of(model, outline, head.X, head.Y, head.Score, head.Size));
            var view = new View(picture);
            EyeMeasure MeasuredAt(EyeSpot eye)
            {
                var (sharpness, light, detail) = AtEye(view, picture.Size, eye.X, eye.Y, turn);
                return new EyeMeasure(Math.Round(eye.Score, 2), sharpness, light, detail);
            }
            // Also where nothing looks much like an eye, so it's there when that limit changes
            EyeOutlineMeasure OutlineAt(int x, int y, int size, double[] eyeScores)
            {
                var area = EyeArea.Of(model, upright, x, y, size, eyeScores);
                return new EyeOutlineMeasure(InArea(view, picture.Size, area, [AroundTheEye], LeastEdgesOfAnEye, turn).Single(), Math.Round(2 * area.Radius, 1));
            }
            AnimalMeasure MeasuredHead(int x, int y, double score, int size, int bodySize, EyeSpot eye, EyeSpot? second, double[] eyeScores)
            {
                var (headX, headY) = InPicture(picture.Size, x, y, turn);
                return new AnimalMeasure((int)headX, (int)headY, Math.Round(score, 2), size, bodySize, MeasuredAt(eye), second is { } spot ? MeasuredAt(spot) : null) { Outline = OutlineAt(x, y, size, eyeScores) }.WithItsDecidingEdgesOnly();
            }
            var animal = MeasuredHead(head.X, head.Y, head.Score, head.Size, head.BodySize, head.Eye, head.SecondEye, head.EyeScores) with { OthersSeen = head.OthersSeen };
            if (!animal.NeedsTheSearch(picture.Height, sharpFrom, eyeSizeCorrection)) return animal;
            return animal with
            {
                Others = AnimalSearch.Find(model, upright, outline, animal.HeadScore >= AnimalHead.ClearScore ? head : null).Select(found =>
                {
                    int x = (int)Math.Round(found.X), y = (int)Math.Round(found.Y);
                    var (eye, second, eyeScores) = AnimalHead.EyesAt(model, upright, x, y, found.Size);
                    return MeasuredHead(x, y, found.Score, found.Size, found.BodySize, eye, second, eyeScores) with { OnAnotherAnimal = found.OnAnotherAnimal };
                }).ToArray(),
            };
        }

        // What's measured at an eye, by its middle in the upright picture's pixels. The turn is the one that makes the picture upright.
        internal static (SharpnessMeasure Sharpness, LightMeasure Light, double Detail) AtEye(Image<Rgb24> picture, double x, double y, RotateMode turn)
        {
            ArgumentNullException.ThrowIfNull(picture);
            return AtEye(new View(picture), picture.Size, x, y, turn);
        }

        private static (SharpnessMeasure Sharpness, LightMeasure Light, double Detail) AtEye(View view, Size picture, double x, double y, RotateMode turn)
        {
            var (across, down) = InPicture(picture, x, y, turn);
            var sharpness = AtBox(view, new AutofocusBox((int)Math.Round(across * view.Width / picture.Width), (int)Math.Round(down * view.Height / picture.Height), 1, 1), false);
            var (light, detail) = Around(view, sharpness);
            return (view.InPicture(sharpness), light, detail);
        }

        // The steepness only in the area of an eye the AI model found and as far around it as each of these, in percent of the radius of a circle as large as
        // it. The edges beside burnt-out light are left out: it's cut off at the brightest the picture can show, so its edge looks steep even if it's soft.
        // Null with fewer edges than asked for.
        internal static IReadOnlyList<SharpnessMeasure> InArea(Image<Rgb24> picture, EyeArea area, IReadOnlyList<int> around, int leastEdges, RotateMode turn)
        {
            ArgumentNullException.ThrowIfNull(picture);
            ArgumentNullException.ThrowIfNull(area);
            ArgumentNullException.ThrowIfNull(around);
            return InArea(new View(picture), picture.Size, area, around, leastEdges, turn);
        }

        private static IReadOnlyList<SharpnessMeasure> InArea(View view, Size picture, EyeArea area, IReadOnlyList<int> around, int leastEdges, RotateMode turn)
        {
            var scale = ScaleOf(picture.Height);
            var (across, down) = InPicture(picture, area.Left + area.Width / 2.0, area.Top + area.Height / 2.0, turn);
            var (width, height) = turn is RotateMode.Rotate90 or RotateMode.Rotate270 ? (area.Height, area.Width) : (area.Width, area.Height);
            var distances = around.Select(percent => area.Radius * percent / 100).ToList();
            var distanceTo = area.Distances();
            double DistanceTo(double edgeX, double edgeY)
            {
                var (x, y) = Upright(picture, edgeX * picture.Width / view.Width, edgeY * picture.Height / view.Height, turn);
                return distanceTo(x, y);
            }
            var reach = ((width / 2.0 + distances.Max()) * scale, (height / 2.0 + distances.Max()) * scale);
            return Within(view, (across * view.Width / picture.Width, down * view.Height / picture.Height), reach, DistanceTo, distances, leastEdges);
        }

        // Of the edges whose pixel's middle is within each distance. The place, the reach and the edges are in the view's pixels, and nothing within the
        // largest distance is farther from the centre than the reach.
        private static IReadOnlyList<SharpnessMeasure> Within(View view, (double X, double Y) centre, (double Across, double Down) reach, Func<double, double, double> distanceTo, IReadOnlyList<double> distances, int leastEdges)
        {
            var (across, down) = (PartOf(centre.X, reach.Across, view.Width), PartOf(centre.Y, reach.Down, view.Height));
            var sharpness = new SharpnessMeasure((int)centre.X, (int)centre.Y, null, 0);
            if (across.Length <= 0 || down.Length <= 0) return distances.Select(_ => view.InPicture(sharpness)).ToList();
            var gray = view.Gray(across, down);
            return new Edges(gray).SharpnessWithin(distanceTo, distances, leastEdges, gray, sharpness).Select(view.InPicture).ToList();
        }

        // What's needed of a side, with the border its edges are found with
        private static (int Start, int Length) PartOf(double centre, double reach, int side)
        {
            var start = Math.Max(0, (int)Math.Floor(centre - reach) - Border);
            return (start, Math.Min(side, (int)Math.Ceiling(centre + reach) + Border) - start);
        }

        // A place of the upright picture in the picture's own pixels
        private static (double X, double Y) InPicture(Size picture, double x, double y, RotateMode turn) => turn switch
        {
            RotateMode.Rotate180 => (picture.Width - x, picture.Height - y),
            RotateMode.Rotate90 => (y, picture.Height - x),
            RotateMode.Rotate270 => (picture.Width - y, x),
            _ => (x, y),
        };

        // A place in the picture's own pixels in the upright picture
        private static (double X, double Y) Upright(Size picture, double x, double y, RotateMode turn) => turn switch
        {
            RotateMode.Rotate180 => (picture.Width - x, picture.Height - y),
            RotateMode.Rotate90 => (picture.Height - y, x),
            RotateMode.Rotate270 => (y, picture.Width - x),
            _ => (x, y),
        };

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
            return TakenAndExposureOf(ImageMetadataReader.ReadMetadata(jpg.FullName).OfType<ExifSubIfdDirectory>().FirstOrDefault());
        }

        internal static (DateTime? Taken, Exposure Exposure) TakenAndExposureOf(ExifSubIfdDirectory? exif)
        {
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

        // The AF place's box is in the camera's pixels, scaled to the picture's as measured, as a camera's largest JPEG may be
        // smaller. An eye is measured in the square at its centre, as calibrated; a face, a head or a body at its sharpest spot,
        // the square moved across it in steps; with nothing tracked, at the AF points in focus, their median of the sharpest
        // three squares, as a few points may be on leaves moved by the wind, and the ones at the near or far end of the
        // points' depth softer; with no point in focus either, the AF area at its centre. The light and the detail are measured
        // around the sharpness's square, the middle one of the points'. The places are in the picture's own pixels.
        internal static PhotoMeasures MeasurePicture(Image<Rgb24> picture, DateTime? taken, Exposure exposure, AutofocusPlace? place, string? whyNoPlace, bool placeUnreadable)
        {
            ArgumentNullException.ThrowIfNull(picture);
            ArgumentNullException.ThrowIfNull(exposure);
            var (columns, rows) = Averages(picture);
            SharpnessMeasure? sharpness = null;
            PointsMeasure? points = null;
            LightMeasure? light = null;
            double? detail = null;
            if (place?.Box is { } box && place.ImageWidth > 0 && place.ImageHeight > 0)
            {
                var view = new View(picture);
                double scaleX = (double)view.Width / place.ImageWidth, scaleY = (double)view.Height / place.ImageHeight;
                AutofocusBox Scaled(AutofocusBox camera) => new((int)Math.Round(camera.CentreX * scaleX), (int)Math.Round(camera.CentreY * scaleY),
                    Math.Max(1, (int)Math.Round(camera.Width * scaleX)), Math.Max(1, (int)Math.Round(camera.Height * scaleY)));
                if (place is { TracksAPart: true, TrackedBox: { } trackedBox })
                    sharpness = AtBox(view, Scaled(trackedBox), place.Tracked != TrackedPart.Eye);
                else if (place.PointsInFocus is { Count: > 0 } pointsInFocus)
                    (sharpness, points) = AtPoints(view, pointsInFocus.Select(Scaled).ToList());
                else
                    sharpness = AtBox(view, Scaled(box), false);
                (light, detail) = Around(view, sharpness);
                sharpness = view.InPicture(sharpness);
                if (points != null) points = points with { Sharpest = points.Sharpest.Select(square => view.InPicture(square).WithoutDecidingEdges()).ToArray() };
            }
            return new PhotoMeasures(picture.Width, picture.Height, taken, exposure, place, whyNoPlace, placeUnreadable, sharpness, light, detail, columns, rows, points);
        }

        private static (LightMeasure Light, double Detail) Around(View view, SharpnessMeasure sharpness)
        {
            var gray = view.Gray(Place(sharpness.CentreX, AroundSize + 2, view.Width), Place(sharpness.CentreY, AroundSize + 2, view.Height));
            return (LightAround(gray, sharpness.CentreX, sharpness.CentreY), DetailAround(gray, sharpness.CentreX, sharpness.CentreY));
        }

        // In the square at the box's centre, or at the sharpest spot of the squares across the box
        private static SharpnessMeasure AtBox(View view, AutofocusBox box, bool atSharpestSpot)
        {
            var xs = atSharpestSpot ? CentresAcross(box.CentreX - box.Width / 2, box.Width) : [box.CentreX];
            var ys = atSharpestSpot ? CentresAcross(box.CentreY - box.Height / 2, box.Height) : [box.CentreY];
            var gray = view.Gray(Covering([xs[0], xs[^1], box.CentreX], PatchSize, view.Width), Covering([ys[0], ys[^1], box.CentreY], PatchSize, view.Height));
            return Sharpest(gray, xs, ys, box.CentreX, box.CentreY);
        }

        // Every point in focus, each in its squares: the median of the sharpest three of enough strong edges, the average of two,
        // or the one; with none, the square of the most strong edges, without a value
        private static (SharpnessMeasure Sharpness, PointsMeasure Points) AtPoints(View view, List<AutofocusBox> pointsInFocus)
        {
            var squares = new List<SharpnessMeasure>();
            foreach (var point in pointsInFocus)
                foreach (var y in SquaresAcross(point.CentreY - point.Height / 2, point.Height))
                    foreach (var x in SquaresAcross(point.CentreX - point.Width / 2, point.Width))
                    {
                        var gray = view.Gray(Place(x, PatchSize, view.Width), Place(y, PatchSize, view.Height));
                        squares.Add(new Edges(gray).SteepnessAround(x, y));
                    }
            var sharpest = squares.Where(square => square.Steepness != null).OrderByDescending(square => square.Steepness).Take(3).ToArray();
            var sharpness = sharpest.Length switch
            {
                0 => squares.MaxBy(square => square.StrongEdges)!,
                2 => sharpest[1] with { Steepness = Math.Round((sharpest[0].Steepness!.Value + sharpest[1].Steepness!.Value) / 2, 4), DecidingEdges = [.. sharpest[0].DecidingEdges!, .. sharpest[1].DecidingEdges!] },
                _ => sharpest[sharpest.Length / 2],
            };
            return (sharpness, new PointsMeasure(pointsInFocus.Count, squares.Count, sharpest));
        }

        // The centres of a point's squares across a side: as many as fit, spread evenly, so a point of up to two squares has one
        private static int[] SquaresAcross(int start, int length)
        {
            int count = Math.Max(1, length / SquareSize);
            return Enumerable.Range(0, count).Select(square => start + (2 * square + 1) * length / (2 * count)).ToArray();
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

        // The part of a side the squares of a size around the centres take: the first and the last square's, and the one at the
        // box's centre, which isn't always among them
        private static (int Start, int Length) Covering(int[] centres, int size, int side)
        {
            int start = side, end = 0;
            foreach (var centre in centres)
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
            var edges = new Edges(gray);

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
                    if (gray.BrightestAt(x, y) >= BurntOutFrom) burnt++;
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

        // The picture as it's measured: as it is up to ReferenceHeight rows, a taller one scaled down to that many (bicubic, as
        // checked against the scaled pictures of 80 eyes), only the parts measured, each with a margin, so their edges are as in
        // the whole picture scaled
        private sealed class View
        {
            private readonly Image<Rgb24> picture;
            private readonly double scale;

            public View(Image<Rgb24> picture)
            {
                this.picture = picture;
                scale = ScaleOf(picture.Height);
                Width = scale == 1 ? picture.Width : Math.Max(1, (int)Math.Round(picture.Width * scale));
                Height = scale == 1 ? picture.Height : ReferenceHeight;
            }

            public int Width { get; }

            public int Height { get; }

            // A part of it, in its own pixels
            public GrayArea Gray((int Start, int Length) across, (int Start, int Length) down)
            {
                if (scale == 1) return new GrayArea(picture, (across.Start, down.Start), across, down, Width, Height);
                int margin = (int)Math.Ceiling(3 / scale);
                var (fromX, toX, outLeft, outWidth) = Source(across, picture.Width, Width, margin);
                var (fromY, toY, outTop, outHeight) = Source(down, picture.Height, Height, margin);
                using var part = picture.Clone(context => context.Crop(new Rectangle(fromX, fromY, toX - fromX, toY - fromY)).Resize(outWidth, outHeight, KnownResamplers.Bicubic));
                return new GrayArea(part, (0, 0), (outLeft, outWidth), (outTop, outHeight), Width, Height);
            }

            // The picture's pixels a part needs, with the margin, and where they are in the view
            private (int From, int To, int OutStart, int OutLength) Source((int Start, int Length) part, int side, int viewSide, int margin)
            {
                int from = Math.Max(0, (int)Math.Floor(part.Start / scale) - margin);
                int to = Math.Min(side, (int)Math.Ceiling((part.Start + part.Length) / scale) + margin);
                int outStart = (int)Math.Round(from * scale);
                int outEnd = to == side ? viewSide : (int)Math.Round(to * scale);
                return (from, to, outStart, outEnd - outStart);
            }

            public SharpnessMeasure InPicture(SharpnessMeasure measure) =>
                scale == 1 ? measure : measure with
                {
                    CentreX = (int)Math.Round(measure.CentreX / scale),
                    CentreY = (int)Math.Round(measure.CentreY / scale),
                    DecidingEdges = measure.DecidingEdges?.Select(edge => edge with { X = (int)((edge.X + 0.5) / scale), Y = (int)((edge.Y + 0.5) / scale) }).ToArray()
                };
        }

        // The brightness of a part of the picture as measured, a byte a pixel (0.2126 red, 0.7152 green and 0.0722 blue, as
        // calibrated), and each pixel's brightest colour, for the share burnt out. Read from the source from its pixel From on:
        // the picture, or a part of it scaled down.
        private sealed class GrayArea
        {
            private readonly byte[] gray;
            private readonly byte[] brightest;

            public GrayArea(Image<Rgb24> source, (int X, int Y) from, (int Start, int Length) across, (int Start, int Length) down, int pictureWidth, int pictureHeight)
            {
                PictureWidth = pictureWidth;
                PictureHeight = pictureHeight;
                (Left, Width) = across;
                (Top, Height) = down;
                int width = Width, height = Height, fromX = from.X, fromY = from.Y;
                gray = new byte[width * height];
                brightest = new byte[width * height];
                source.ProcessPixelRows(accessor =>
                {
                    for (int y = 0; y < height; y++)
                    {
                        var row = accessor.GetRowSpan(fromY + y).Slice(fromX, width);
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

            public int Left { get; }

            public int Top { get; }

            public int Width { get; }

            public int Height { get; }

            public byte At(int x, int y) => gray[(y - Top) * Width + x - Left];

            public byte BrightestAt(int x, int y) => brightest[(y - Top) * Width + x - Left];
        }

        // How steep the edges are: each strong edge's step from one pixel to the next against the whole rise around it, so about one
        // over the pixels it takes, an ideal one 0.5; the noise's weak edges are left out. The picture isn't smoothed, as that makes
        // sharp edges softer too: the noise's single steep pixels are left out by their neighbours along the edge. The edges of each
        // direction are measured on their own and averaged, as motion blur leaves those along the movement sharp. A pixel is on an edge
        // if it's the steepest across it, never mind the ones along it: on a curve the soft edges of a movement turn into the sharp
        // ones, and would all be less steep than a neighbour. Worked out once for the part of the picture the squares take, the same as
        // for each square on its own, as a square leaves out the border its own maxima would differ in.
        private sealed class Edges
        {
            private readonly int left, top, pictureWidth, pictureHeight;
            private readonly List<(int X, int Y, double Steepness, int Direction)>[,] cells;

            public Edges(GrayArea gray)
            {
                int width = gray.Width, height = gray.Height;
                (left, top) = (gray.Left, gray.Top);
                (pictureWidth, pictureHeight) = (gray.PictureWidth, gray.PictureHeight);
                var brightness = new float[width * height];
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                        brightness[y * width + x] = gray.At(left + x, top + y);
                var across = new float[width * height];
                var down = new float[width * height];
                var magnitude = new float[width * height];
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        int at = y * width + x;
                        across[at] = x == 0 || x == width - 1 ? 0 : (brightness[at + 1] - brightness[at - 1]) / 2f;
                        down[at] = y == 0 || y == height - 1 ? 0 : (brightness[at + width] - brightness[at - width]) / 2f;
                        magnitude[at] = MathF.Sqrt(across[at] * across[at] + down[at] * down[at]);
                    }
                var highest = Slide(brightness, width, height, Reach, true);
                var lowest = Slide(brightness, width, height, Reach, false);

                cells = new List<(int, int, double, int)>[(width + Step - 1) / Step, (height + Step - 1) / Step];
                for (int y = Border; y < height - Border; y++)
                    for (int x = Border; x < width - Border; x++)
                    {
                        int at = y * width + x;
                        float rise = highest[at] - lowest[at];
                        if (magnitude[at] == 0 || rise < LeastRise) continue;
                        double directionX = across[at] / magnitude[at], directionY = down[at] / magnitude[at];
                        if (!IsSteepestAcross(magnitude, width, x, y, directionX, directionY)) continue;
                        double step = StepAlong(magnitude, width, x, y, directionX, directionY);
                        (cells[x / Step, y / Step] ??= new()).Add((left + x, top + y, step / rise, DirectionOf(across[at], down[at])));
                    }
            }

            // Both of two as steep, as on an edge cut to the pixel
            private static bool IsSteepestAcross(float[] magnitude, int width, int x, int y, double directionX, double directionY)
            {
                // Two as steep can differ a little between the pixels
                var own = magnitude[y * width + x] + 0.001;
                for (int beside = 1; beside <= Beside; beside++)
                    if (Between(magnitude, width, x + beside * directionX, y + beside * directionY) > own || Between(magnitude, width, x - beside * directionX, y - beside * directionY) > own) return false;
                return true;
            }

            // The middle one of the steps at an edge's pixel and at two more along it on both sides, each the highest within a pixel
            // across it, as an edge isn't quite straight; the direction is the one the brightness rises in, across the edge
            private static double StepAlong(float[] magnitude, int width, int x, int y, double directionX, double directionY)
            {
                Span<double> steps = stackalloc double[2 * Along + 1];
                for (int along = -Along; along <= Along; along++)
                {
                    if (along == 0)
                    {
                        steps[Along] = magnitude[y * width + x];
                        continue;
                    }
                    double highest = 0;
                    for (double beside = -1; beside <= 1; beside += 0.5)
                        highest = Math.Max(highest, Between(magnitude, width, x - along * directionY + beside * directionX, y + along * directionX + beside * directionY));
                    steps[along + Along] = highest;
                }
                steps.Sort();
                return steps[Along];
            }

            // Which of four directions the brightness rises or falls in, 45 degrees each: across, down and the two between them
            private static int DirectionOf(double across, double down) => ((int)Math.Round(Math.Atan2(down, across) / (Math.PI / 4)) + 4) % 4;

            // A value between the pixels, by the four around it
            private static double Between(float[] values, int width, double x, double y)
            {
                int left = (int)Math.Floor(x), top = (int)Math.Floor(y), at = top * width + left;
                double partX = x - left, partY = y - top;
                return (values[at] * (1 - partX) + values[at + 1] * partX) * (1 - partY) + (values[at + width] * (1 - partX) + values[at + width + 1] * partX) * partY;
            }

            // The steepness in the square around a centre, its patch moved into the picture at its edges
            public SharpnessMeasure SteepnessAround(int centreX, int centreY)
            {
                var (patchLeft, patchWidth) = Place(centreX, PatchSize, pictureWidth);
                var (patchTop, patchHeight) = Place(centreY, PatchSize, pictureHeight);
                int fromX = patchLeft + Border, toX = patchLeft + patchWidth - Border, fromY = patchTop + Border, toY = patchTop + patchHeight - Border;
                var edges = new List<(int X, int Y, double Steepness, int Direction)>();
                for (int cellY = Math.Max(0, (fromY - top) / Step); cellY <= Math.Min(cells.GetLength(1) - 1, (toY - 1 - top) / Step); cellY++)
                    for (int cellX = Math.Max(0, (fromX - left) / Step); cellX <= Math.Min(cells.GetLength(0) - 1, (toX - 1 - left) / Step); cellX++)
                        if (cells[cellX, cellY] is { } points)
                            edges.AddRange(points.Where(point => point.X >= fromX && point.X < toX && point.Y >= fromY && point.Y < toY));
                return SharpnessOf(edges, LeastEdges, new SharpnessMeasure(patchLeft + patchWidth / 2, patchTop + patchHeight / 2, null, 0));
            }

            // Of the edges whose pixel's middle is within each distance, without the ones with burnt-out light in their rise
            public IReadOnlyList<SharpnessMeasure> SharpnessWithin(Func<double, double, double> distanceTo, IReadOnlyList<double> distances, int leastEdges, GrayArea gray, SharpnessMeasure place)
            {
                var farthest = distances.Max();
                var edges = cells.Cast<List<(int X, int Y, double Steepness, int Direction)>?>().SelectMany(points => points ?? []).Select(edge => (Edge: edge, Distance: distanceTo(edge.X + 0.5, edge.Y + 0.5)))
                    .Where(at => at.Distance <= farthest && !IsBesideBurntOut(gray, at.Edge.X, at.Edge.Y)).ToList();
                return distances.Select(distance => SharpnessOf(edges.Where(at => at.Distance <= distance).Select(at => at.Edge).ToList(), leastEdges, place)).ToList();
            }

            private static bool IsBesideBurntOut(GrayArea gray, int x, int y)
            {
                for (var row = y - Reach; row <= y + Reach; row++)
                    for (var column = x - Reach; column <= x + Reach; column++)
                        if (gray.At(column, row) >= BurntOutFrom) return true;
                return false;
            }

            private static SharpnessMeasure SharpnessOf(List<(int X, int Y, double Steepness, int Direction)> edges, int leastEdges, SharpnessMeasure place)
            {
                var directions = Enumerable.Range(0, 4).Select(direction => edges.Where(edge => edge.Direction == direction).ToList());
                var deciding = directions.Where(direction => direction.Count >= LeastEdgesOfADirection).Select(DecidingOf).ToList();
                if (edges.Count < leastEdges || deciding.Count == 0) return place with { StrongEdges = edges.Count };
                return place with
                {
                    Steepness = Math.Round(deciding.Average(direction => direction.Average(edge => edge.Steepness)), 4),
                    StrongEdges = edges.Count,
                    DecidingEdges = deciding.SelectMany(direction => direction).Select(edge => new DecidingEdge(edge.X, edge.Y, Math.Round(edge.Steepness, 4), edge.Direction)).ToArray()
                };
            }

            // The ones at the limit of the steepest tenth, as many above it as below
            private static List<(int X, int Y, double Steepness, int Direction)> DecidingOf(List<(int X, int Y, double Steepness, int Direction)> direction)
            {
                var ordered = direction.OrderBy(edge => edge.Steepness).ToList();
                double limit = Part * (ordered.Count - 1);
                int below = (int)Math.Floor(limit), above = (int)Math.Ceiling(limit);
                int more = Math.Min(MostDecidingOfADirection / 2, ordered.Count - above) - 1;
                return ordered.GetRange(below - more, above - below + 1 + 2 * more);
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
