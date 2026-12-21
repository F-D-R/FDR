using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace FDR.Tools.Library
{
    // Rate's own settings in the configurations file: not a named configuration, as Rate has one set of them, its defaults for a
    // run. A run takes them whole, so the Rate page can change them for one run. Each step of Rate's plan adds its own settings.
    public sealed class RateSettings
    {
        public SharpnessLimitSets SharpnessLimits { get; } = new();

        public PoseSettings Poses { get; } = new();

        public MovementSettings Movements { get; } = new();

        public CsvListSettings CsvList { get; } = new();

        public XmpSidecarSettings XmpSidecars { get; } = new();

        public FastStoneMarkSettings FastStoneMarks { get; } = new();

        internal void Validate()
        {
            SharpnessLimits.Validate();
            Poses.Validate();
            Movements.Validate();
            CsvList.Validate();
            XmpSidecars.Ratings.Validate();
            FastStoneMarks.Validate();
        }

        internal static void CheckRange(string setting, double value, double least, double most)
        {
            if (value < least || value > most || double.IsNaN(value))
                throw new InvalidDataException(string.Create(CultureInfo.InvariantCulture, $"{nameof(RateSettings)}.{setting}: It has to be from {least} to {most}, not {value}."));
        }
    }

    // A set of limits for each place the sharpness is measured at
    public sealed class SharpnessLimitSets
    {
        // As calibrated on the user's judgements of eyes
        [Display(Name = "Tracked eye, face or head")]
        public SharpnessLimits TrackedEyeFaceOrHead { get; } = new(250, 330, 380);

        // The eye's until calibrated on shots measured at their points, never Trash until then
        [Display(Name = "AF points in focus")]
        public SharpnessLimits AutofocusPointsInFocus { get; } = new(null, 330, 380);

        internal void Validate()
        {
            TrackedEyeFaceOrHead.Validate($"{nameof(RateSettings.SharpnessLimits)}.{nameof(TrackedEyeFaceOrHead)}");
            AutofocusPointsInFocus.Validate($"{nameof(RateSettings.SharpnessLimits)}.{nameof(AutofocusPointsInFocus)}");
        }
    }

    public sealed class PoseSettings
    {
        // Two shots are compared with the frame moved up to this share of the width and of the height: a bird in the middle and
        // one at the side are different compositions, though the pose is the same
        public int FrameShiftPercent { get; set; } = 10;

        // Only shots taken within this time of each other are compared, as the same pose minutes later wasn't found alike
        public int TimeWindowSeconds { get; set; } = 120;

        // Two shots at least this alike are one pose, as splitting a pose is the smaller harm than merging two
        public int LikenessPercent { get; set; } = 90;

        internal void Validate()
        {
            // The colour averages were compared up to 40%; shots more than 2 minutes apart never matched over 0.8
            RateSettings.CheckRange($"{nameof(RateSettings.Poses)}.{nameof(FrameShiftPercent)}", FrameShiftPercent, 0, 40);
            RateSettings.CheckRange($"{nameof(RateSettings.Poses)}.{nameof(TimeWindowSeconds)}", TimeWindowSeconds, 1, 600);
            RateSettings.CheckRange($"{nameof(RateSettings.Poses)}.{nameof(LikenessPercent)}", LikenessPercent, 0, 100);
        }
    }

    public sealed class MovementSettings
    {
        // A run of fast shots at least this long, with 8 shots a second of it, is a movement
        public double ShortestSeconds { get; set; } = 1.5;

        public int BestPerMovement { get; set; } = 3;

        internal void Validate()
        {
            RateSettings.CheckRange($"{nameof(RateSettings.Movements)}.{nameof(ShortestSeconds)}", ShortestSeconds, 0.5, 60);
            RateSettings.CheckRange($"{nameof(RateSettings.Movements)}.{nameof(BestPerMovement)}", BestPerMovement, 0, 10);
        }
    }

    // The CSV list written into each folder rated (see CsvList), its settings shared as one but for its on/off
    [Sync(SyncType.AsOne)]
    public sealed class CsvListSettings
    {
        // Each computer's own, as one may only measure, e.g. a server overnight; off by default, as each output is
        [Sync(SyncType.ThisComputersOwn)]
        public bool Write { get; set; }

        public string Name { get; set; } = "ratings.csv";

        // A folder's separators and the characters Windows refuses in a file name, so every computer can write it
        private static readonly char[] RefusedCharacters = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];

        internal void Validate()
        {
            var setting = $"{nameof(RateSettings)}.{nameof(RateSettings.CsvList)}.{nameof(Name)}";
            if (string.IsNullOrEmpty(Name)) throw new InvalidDataException($"{setting}: It has to be a file name ending with .csv, not empty.");
            if (Name.Any(character => character < ' ' || RefusedCharacters.Contains(character)))
                throw new InvalidDataException($"{setting}: It has to be a file name only, without {string.Join(' ', RefusedCharacters)} or an invisible character, not \"{Name}\".");
            if (Name.StartsWith('.')) throw new InvalidDataException($"{setting}: It can't start with a dot, which would hide the list: \"{Name}\".");
            if (!Name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException($"{setting}: It has to end with .csv, not \"{Name}\".");
        }
    }

    // The ratings written into the RAWs' XMP sidecars (see XmpSidecar), shared as one but for the on/off
    [Sync(SyncType.AsOne)]
    public sealed class XmpSidecarSettings
    {
        // Each computer's own, as the CSV list's
        [Sync(SyncType.ThisComputersOwn)]
        public bool Write { get; set; }

        public XmpRatings Ratings { get; } = new();

        // A rating set by hand or by another program is kept unless this is on; Rate's own are updated either way
        public bool ReplaceRatings { get; set; }

        // Each photo's pose and movement as keywords; off, as keywords go out with exported pictures and mix with the user's own
        public bool PoseKeywords { get; set; }
    }

    // XMP's rating for each level: -1 rejected, 0 no rating, 1 to 5 stars, or empty to leave the photo's rating alone
    public sealed class XmpRatings
    {
        internal const int Lowest = -1;
        internal const int Highest = 5;

        public int? Trash { get; set; } = -1;

        public int? Soft { get; set; } = 1;

        public int? Sharp { get; set; } = 2;

        public int? Best { get; set; } = 3;

        internal int? Of(Level level) => level switch
        {
            Level.Trash => Trash,
            Level.Soft => Soft,
            Level.Sharp => Sharp,
            Level.Best => Best,
            _ => throw new ArgumentOutOfRangeException(nameof(level)),
        };

        // What a level's rating can be set to, as the Rate page offers them: leaving it alone, then from rejected to 5 stars
        public static IReadOnlyList<int?> Choices => [null, .. Enumerable.Range(Lowest, Highest - Lowest + 1).Select(rating => (int?)rating)];

        public static string WordsOf(int? rating) => rating switch
        {
            null => "(leave alone)",
            -1 => "Rejected",
            0 => "No rating",
            1 => "1 star",
            _ => string.Create(CultureInfo.InvariantCulture, $"{rating} stars"),
        };

        internal void Validate()
        {
            foreach (var level in Enum.GetValues<Level>())
                if (Of(level) is { } rating && (rating < Lowest || rating > Highest))
                    throw new InvalidDataException(string.Create(CultureInfo.InvariantCulture,
                        $"{nameof(RateSettings)}.{nameof(RateSettings.XmpSidecars)}.{nameof(XmpSidecarSettings.Ratings)}.{level}: It has to be from {Lowest} to {Highest}, or empty to leave it alone, not {rating}."));
        }
    }

    // The marks written into FastStone Image Viewer's database (see FastStoneDatabase), shared as one but for the on/off and where
    // the database is, as FastStone is installed on each computer
    [Sync(SyncType.AsOne)]
    public sealed class FastStoneMarkSettings
    {
        // Each computer's own, as the CSV list's; Windows only, as FastStone is
        [Sync(SyncType.ThisComputersOwn)]
        public bool Write { get; set; }

        // Empty for FastStone's own place, for whoever is signed in; FastStone can be told to keep its database elsewhere
        [Sync(SyncType.ThisComputersOwn)]
        public string? DatabaseFolder { get; set; } = "";

        public FastStoneMarks Marks { get; } = new();

        public MarkedFiles Files { get; set; } = MarkedFiles.Jpgs;

        // A mark set by hand is kept unless this is on; Rate's own are updated either way
        public bool ReplaceMarks { get; set; }

        internal const string DatabaseFileName = "FSIV.db";

        // FastStone's own place, in the signed-in user's local application data
        internal static readonly string[] OwnFolder = ["FastStone", "FSIV"];

        internal string DatabasePath => Path.Combine(string.IsNullOrEmpty(DatabaseFolder)
            ? Path.Combine([Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), .. OwnFolder]) : DatabaseFolder, DatabaseFileName);

        internal void Validate()
        {
            var setting = $"{nameof(RateSettings)}.{nameof(RateSettings.FastStoneMarks)}";
            // Checked on Windows only, as the setting is used only there, so a file brought over to Linux still loads
            if (OperatingSystem.IsWindows() && !string.IsNullOrEmpty(DatabaseFolder) && !Path.IsPathFullyQualified(DatabaseFolder))
                throw new InvalidDataException($"{setting}.{nameof(DatabaseFolder)}: It has to be a full path, e.g. C:\\FastStone, or empty for FastStone's own place, not \"{DatabaseFolder}\".");
            if (!Enum.IsDefined(Files))
                throw new InvalidDataException($"{setting}.{nameof(Files)}: It has to be one of {string.Join(", ", Enum.GetNames<MarkedFiles>())}, not {(int)Files}.");
            Marks.Validate();
        }
    }

    // Which files FastStone's marks are set on: each photo's JPG, its RAW or both
    [JsonConverter(typeof(StringEnumConverter))]
    public enum MarkedFiles
    {
        [Display(Name = "The JPGs")]
        Jpgs,
        [Display(Name = "The RAWs")]
        Raws,
        [Display(Name = "The JPGs and the RAWs")]
        JpgsAndRaws,
    }

    // FastStone's mark for each level: -1 the tag, 1 to 5 stars, or empty to leave the photo's marks alone. No "no mark", as it
    // would only clear the user's own marks, with the replacing on, which no level needs.
    public sealed class FastStoneMarks
    {
        internal const int Tag = -1;
        internal const int Highest = 5;

        public int? Trash { get; set; } = Tag;

        public int? Soft { get; set; } = 1;

        public int? Sharp { get; set; } = 2;

        public int? Best { get; set; } = 3;

        internal int? Of(Level level) => level switch
        {
            Level.Trash => Trash,
            Level.Soft => Soft,
            Level.Sharp => Sharp,
            Level.Best => Best,
            _ => throw new ArgumentOutOfRangeException(nameof(level)),
        };

        // What a level's mark can be set to, as the Rate page offers them: leaving it alone, the tag, then 1 to 5 stars
        public static IReadOnlyList<int?> Choices => [null, Tag, .. Enumerable.Range(1, Highest).Select(stars => (int?)stars)];

        public static string WordsOf(int? mark) => mark == Tag ? "Tag" : XmpRatings.WordsOf(mark);

        internal void Validate()
        {
            foreach (var level in Enum.GetValues<Level>())
                if (Of(level) is { } mark && !Choices.Contains(mark))
                    throw new InvalidDataException(string.Create(CultureInfo.InvariantCulture,
                        $"{nameof(RateSettings)}.{nameof(RateSettings.FastStoneMarks)}.{nameof(FastStoneMarkSettings.Marks)}.{level}: It has to be {Tag} for the tag, from 1 to {Highest}, or empty to leave it alone, not {mark}."));
        }
    }

    // The limits of the levels by the sharpness, in thousandths as Rate shows the sharpness: Trash below the first, never if it's
    // empty, Sharp from the second, else Soft, and very sharp, which the best of a pose has to be, from the third
    [Sync(SyncType.AsOne)]
    public sealed class SharpnessLimits
    {
        public SharpnessLimits(int? trashBelow, int sharpFrom, int verySharpFrom)
        {
            TrashBelow = trashBelow;
            SharpFrom = sharpFrom;
            VerySharpFrom = verySharpFrom;
        }

        [Display(Name = "Trash below")]
        public int? TrashBelow { get; set; }

        [Display(Name = "Sharp from")]
        public int SharpFrom { get; set; }

        [Display(Name = "Very sharp from")]
        public int VerySharpFrom { get; set; }

        internal void Validate(string setting)
        {
            foreach (var (name, value) in new[] { (nameof(TrashBelow), TrashBelow), (nameof(SharpFrom), (int?)SharpFrom), (nameof(VerySharpFrom), VerySharpFrom) })
                if (value is < 0 or > 1000) throw new InvalidDataException($"{nameof(RateSettings)}.{setting}: {DisplayNameOf(name)} has to be a number from 0 to 1000, not {value}.");
            if (TrashBelow > SharpFrom)
                throw new InvalidDataException($"{nameof(RateSettings)}.{setting}: {DisplayNameOf(nameof(TrashBelow))} ({TrashBelow}) can't be above {DisplayNameOf(nameof(SharpFrom)).ToLowerInvariant()} ({SharpFrom}).");
            if (SharpFrom > VerySharpFrom)
                throw new InvalidDataException($"{nameof(RateSettings)}.{setting}: {DisplayNameOf(nameof(SharpFrom))} ({SharpFrom}) can't be above {DisplayNameOf(nameof(VerySharpFrom)).ToLowerInvariant()} ({VerySharpFrom}).");
        }

        // E.g. "Sharp from"
        internal static string DisplayNameOf(string limit) => typeof(SharpnessLimits).GetProperty(limit)!.GetCustomAttribute<DisplayAttribute>()!.Name!;
    }
}
