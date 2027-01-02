using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace FDR.Tools.Library
{
    // Measure's own settings in the configurations file: not a named configuration, as Measure has one set of them, its defaults for a
    // run. A run takes them whole, so the Measure page can change them for one run. Each step of Measure's plan adds its own settings.
    public sealed class RateSettings
    {
        [Display(Name = "AI model", ShortName = "AI model")]
        public AiModelSettings AiModel { get; } = new();

        [Display(Name = "Sharpness limits")]
        public SharpnessLimitSets SharpnessLimits { get; } = new();

        [Display(Name = "Same pose")]
        public PoseSettings Poses { get; } = new();

        [Display(Name = "Movement sequences")]
        public MovementSettings Movements { get; } = new();

        [Display(Name = "Excel list", ShortName = "Excel")]
        public ExcelListSettings ExcelList { get; } = new();

        [Display(Name = "XMP sidecars", ShortName = "XMP")]
        public XmpSidecarSettings XmpSidecars { get; } = new();

        [Display(Name = "FastStone's marks", ShortName = "FastStone")]
        public FastStoneMarkSettings FastStoneMarks { get; } = new();

        internal void Validate()
        {
            if (Errors().FirstOrDefault() is { } error) throw new InvalidDataException(error);
        }

        // Every error, each naming its setting by its path, e.g. "RateSettings.Poses.LikenessPercent: It has to be from 0 to 100,
        // not 120.", so a page can show them all
        internal IEnumerable<string> Errors() =>
            AiModel.Errors().Concat(SharpnessLimits.Errors()).Concat(RangeErrorsOf(SharpnessLimits, nameof(SharpnessLimits))).Concat(RangeErrorsOf(Poses, nameof(Poses))).Concat(RangeErrorsOf(Movements, nameof(Movements)))
                .Concat(ExcelList.Errors()).Concat(XmpSidecars.Ratings.Errors()).Concat(FastStoneMarks.Errors());

        // As the settings' Range marks give them
        private static IEnumerable<string> RangeErrorsOf(object group, string path)
        {
            foreach (var property in group.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.GetCustomAttribute<RangeAttribute>() is not { } range) continue;
                var value = Convert.ToDouble(property.GetValue(group), CultureInfo.InvariantCulture);
                var least = Convert.ToDouble(range.Minimum, CultureInfo.InvariantCulture);
                var most = Convert.ToDouble(range.Maximum, CultureInfo.InvariantCulture);
                if (value < least || value > most || double.IsNaN(value))
                    yield return string.Create(CultureInfo.InvariantCulture, $"{nameof(RateSettings)}.{path}.{property.Name}: It has to be from {least} to {most}, not {value}.");
            }
        }
    }

    // The unit a setting's number is in, which the pages show after its name
    [AttributeUsage(AttributeTargets.Property)]
    internal sealed class UnitAttribute(string unit) : Attribute
    {
        public string Unit { get; } = unit;
    }

    // A setting naming a folder, which the pages give the folder selector
    [AttributeUsage(AttributeTargets.Property)]
    internal sealed class FolderSettingAttribute : Attribute
    {
    }

    // Settings used on Windows only, which the pages grey out elsewhere with the note
    [AttributeUsage(AttributeTargets.Class)]
    internal sealed class WindowsOnlyAttribute(string note) : Attribute
    {
        public string Note { get; } = note;
    }

    // A set of limits for each place the sharpness is measured at
    public sealed class SharpnessLimitSets
    {
        // As calibrated on the user's judgements of eyes
        [Display(Name = "Eye", Description = "For the photos whose sharpness is measured at an eye, the one the AI model found or the camera tracked. At the one the AI model found, its size counts too, as the setting below the limits tells.")]
        public SharpnessLimits Eye { get; } = new(230, 300, 340);

        // As calibrated on the user's judgements of faces and heads
        [Display(Name = "Tracked face or head", Description = "For the photos whose sharpness is measured where the camera tracked a face or a head. These usually measure sharper than their eye, so the limits are higher.")]
        public SharpnessLimits TrackedFaceOrHead { get; } = new(240, 330, 380);

        // The eye's until calibrated on shots measured at their points, never Trash until then
        [Display(Name = "AF points in focus", Description = "For the photos whose sharpness is measured at the camera's AF points in focus, as it tracked no eye, face or head.")]
        public SharpnessLimits AutofocusPointsInFocus { get; } = new(null, 300, 340);

        // Of the size of the animal too, where the eye itself can't be measured
        [Display(Name = "An eye twice as large counts as sharper by", Description = "For the eye the AI model found, as the same blur shows less on a large eye than on a small one. An eye of 85 pixels stays as measured; each time the size doubles the sharpness gets this much more, and each time it halves this much less. 0 turns it off. In thousandths.")]
        [Unit("‰")]
        [Range(0, 50)]
        public int EyeSizeCorrection { get; set; } = EyeSize.DefaultCorrection;

        internal IEnumerable<string> Errors() =>
            Eye.Errors($"{nameof(RateSettings.SharpnessLimits)}.{nameof(Eye)}")
                .Concat(TrackedFaceOrHead.Errors($"{nameof(RateSettings.SharpnessLimits)}.{nameof(TrackedFaceOrHead)}"))
                .Concat(AutofocusPointsInFocus.Errors($"{nameof(RateSettings.SharpnessLimits)}.{nameof(AutofocusPointsInFocus)}"));
    }

    public sealed class PoseSettings
    {
        // Splitting a pose is the smaller harm than merging two
        [Display(Name = "Likeness", Description = "Two photos at least this alike are of the same pose, with the AI model only if the animal's head is alike too. A higher value splits poses more often, a lower one merges different poses.")]
        [Unit("%")]
        [Range(0, 100)]
        public int LikenessPercent { get; set; } = 90;

        // A bird in the middle and one at the side are different compositions, though the pose is the same. The colour averages
        // were compared up to 40%.
        [Display(Name = "Max frame shift", Description = "Two photos are compared with the frame moved up to this share of its width and height, so the same pose a little aside is found alike. A higher value finds more photos alike, a bird in the middle and one at the side too.")]
        [Unit("%")]
        [Range(0, 40)]
        public int FrameShiftPercent { get; set; } = 10;

        // The same pose minutes later wasn't found alike; shots more than 2 minutes apart never matched over 0.8
        [Display(Name = "Time window", Description = "Only photos taken within this time of each other can be of the same pose.")]
        [Unit("s")]
        [Range(1, 600)]
        public int TimeWindowSeconds { get; set; } = 120;
    }

    public sealed class MovementSettings
    {
        [Display(Name = "Shortest burst", Description = "A run of fast shots at least this long, about 8 a second, is a movement, e.g. a take-off, whose poses follow each other quickly.")]
        [Unit("s")]
        [Range(0.5, 60)]
        public double ShortestSeconds { get; set; } = 1.5;

        [Display(Name = "Best per movement", Description = "How many of a movement's photos can be Best, the sharpest of their poses.")]
        [Range(0, 10)]
        public int BestPerMovement { get; set; } = 3;
    }

    // The Excel list written into each folder measured (see MeasurementsWorkbook), its settings shared as one but for its on/off
    [Sync(SyncType.AsOne)]
    public sealed class ExcelListSettings
    {
        // Off by default, as each output is
        [Display(Name = "Create Excel list", Description = "Writes an Excel file into each folder measured: a row for each photo, with its sharpness, pose, movement and level.")]
        [Sync(SyncType.ThisComputersOwn, OutputsReason)]
        public bool Write { get; set; }

        // By default with the folder's name, as Excel can't open two files of the same name at once
        [Display(Name = "File name", Description = "The list's file name, ending with .xlsx. {pfolder} in it is the name of the folder the list is for, and {pfolder:0,6} the first 6 characters of that. With different names Excel can open the lists of several folders at once.")]
        public string Name { get; set; } = "{pfolder}_measurements.xlsx";

        // Rename's placeholder of the folder's name, or of a part of it
        private static readonly Regex FolderPlaceholder = new($@"\{{{Rename.PFOLDER}(?::\s*([0-9]{{1,4}})\s*,\s*([1-9][0-9]{{0,3}})\s*)?\}}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // The list's name in the folder, none of the folder's at the top of a drive; an ArgumentException if a part starts after the
        // end of the folder's name
        internal string NameIn(DirectoryInfo folder)
        {
            ArgumentNullException.ThrowIfNull(folder);
            var folderName = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder.FullName));
            return FolderPlaceholder.Replace(Name, match => match.Groups[1].Success ? Rename.PartOf(folderName, match.Value, Rename.PFOLDER, [match.Groups[1].Value, match.Groups[2].Value]) : folderName);
        }

        // Why the outputs' on/offs are each computer's own
        internal const string OutputsReason = "one computer may only measure, e.g. a server overnight, and another write the outputs";

        // A folder's separators and the characters Windows refuses in a file name, so every computer can write it
        private static readonly char[] RefusedCharacters = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];

        internal IEnumerable<string> Errors()
        {
            var setting = $"{nameof(RateSettings)}.{nameof(RateSettings.ExcelList)}.{nameof(Name)}";
            var ownText = FolderPlaceholder.Replace(Name ?? "", "");
            if (string.IsNullOrEmpty(Name)) yield return $"{setting}: It has to be a file name ending with .xlsx, not empty.";
            else if (ownText.Contains('{') || ownText.Contains('}'))
                yield return $"{setting}: It can have {{ and }} only as {{{Rename.PFOLDER}}}, the folder's name, or as a part of it, e.g. {{{Rename.PFOLDER}:0,6}}, its first 6 characters, not \"{Name}\".";
            else if (ownText.Any(character => character < ' ' || RefusedCharacters.Contains(character)))
                yield return $"{setting}: It has to be a file name only, without {string.Join(' ', RefusedCharacters)} or an invisible character, not \"{Name}\".";
            else if (Name.StartsWith('.')) yield return $"{setting}: It can't start with a dot, which would hide the list: \"{Name}\".";
            else if (!Name.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) yield return $"{setting}: It has to end with .xlsx, not \"{Name}\".";
        }
    }

    // The ratings written into the RAWs' XMP sidecars (see XmpSidecar), shared as one but for the on/off
    [Sync(SyncType.AsOne)]
    public sealed class XmpSidecarSettings
    {
        [Display(Name = "Write XMP sidecars for the RAWs", Description = "Writes each RAW's rating into its XMP sidecar, <name>.xmp beside it, which Lightroom and other programs read.")]
        [Sync(SyncType.ThisComputersOwn, ExcelListSettings.OutputsReason)]
        public bool Write { get; set; }

        [Display(Name = "Ratings", Description = "The rating each level's photos get: Rejected, No rating, 1 to 5 stars, or (leave alone) to leave their ratings as they are.")]
        public XmpRatings Ratings { get; } = new();

        // A rating set by hand or by another program is kept unless this is on; Measure's own are updated either way
        [Display(Name = "Replace ratings already set", Description = "Replaces the ratings set by hand or by another program; off, they're kept. Measure's own ratings are updated either way.")]
        public bool ReplaceRatings { get; set; }

        // Each photo's pose and movement as keywords; off, as keywords go out with exported pictures and mix with the user's own
        [Display(Name = "Poses as keywords", Description = "Writes each photo's pose and movement as keywords under Measure, e.g. Measure|Pose 012 and Measure|Movement 03.")]
        public bool PoseKeywords { get; set; }
    }

    // XMP's rating for each level: -1 rejected, 0 no rating, 1 to 5 stars, or empty to leave the photo's rating alone
    public sealed class XmpRatings
    {
        internal const int Lowest = -1;
        internal const int Highest = 5;

        [Display(Name = "Trash", Description = "The Trash photos' rating.")]
        public int? Trash { get; set; } = -1;

        [Display(Name = "Soft", Description = "The Soft photos' rating.")]
        public int? Soft { get; set; } = 1;

        [Display(Name = "Sharp", Description = "The Sharp photos' rating.")]
        public int? Sharp { get; set; } = 2;

        [Display(Name = "Best", Description = "The Best photos' rating.")]
        public int? Best { get; set; } = 3;

        internal int? Of(Level level) => level switch
        {
            Level.Trash => Trash,
            Level.Soft => Soft,
            Level.Sharp => Sharp,
            Level.Best => Best,
            _ => throw new ArgumentOutOfRangeException(nameof(level)),
        };

        // What a level's rating can be set to, as the Measure page offers them: leaving it alone, then from rejected to 5 stars
        public static IReadOnlyList<int?> Choices => [null, .. Enumerable.Range(Lowest, Highest - Lowest + 1).Select(rating => (int?)rating)];

        public static string WordsOf(int? rating) => rating switch
        {
            null => "(leave alone)",
            -1 => "Rejected",
            0 => "No rating",
            1 => "1 star",
            _ => string.Create(CultureInfo.InvariantCulture, $"{rating} stars"),
        };

        internal IEnumerable<string> Errors() =>
            Enum.GetValues<Level>().Where(level => Of(level) is { } rating && (rating < Lowest || rating > Highest)).Select(level => string.Create(CultureInfo.InvariantCulture,
                $"{nameof(RateSettings)}.{nameof(RateSettings.XmpSidecars)}.{nameof(XmpSidecarSettings.Ratings)}.{level}: It has to be from {Lowest} to {Highest}, or empty to leave it alone, not {Of(level)}."));
    }

    // The marks written into FastStone Image Viewer's database (see FastStoneDatabase), shared as one but for the on/off and where
    // the database is, as FastStone is installed on each computer
    [Sync(SyncType.AsOne)]
    [WindowsOnly("FastStone's marks are for Windows only, as FastStone is.")]
    public sealed class FastStoneMarkSettings
    {
        [Display(Name = "Set FastStone's marks", Description = "Sets each photo's mark in FastStone Image Viewer's database, so the culling there starts with them. FastStone has to be closed while Measure runs.")]
        [Sync(SyncType.ThisComputersOwn, ExcelListSettings.OutputsReason)]
        public bool Write { get; set; }

        // Empty for FastStone's own place, for whoever is signed in; FastStone can be told to keep its database elsewhere
        [Display(Name = "Database folder", Description = "The folder of FastStone's database, FSIV.db, where FastStone was told to keep it. Empty: FastStone's own place, %LOCALAPPDATA%\\FastStone\\FSIV.")]
        [Sync(SyncType.ThisComputersOwn, "FastStone is installed on each computer")]
        [FolderSetting]
        public string? DatabaseFolder { get; set; } = "";

        [Display(Name = "Files", Description = "Which files of each photo get the mark. The JPGs are its modified ones too, e.g. a crop, but those are never marked as Trash, and a panorama gets no mark.")]
        public MarkedFiles Files { get; set; } = MarkedFiles.Jpgs;

        [Display(Name = "Marks", Description = "The mark each level's photos get: the tag, 1 to 5 stars, or (leave alone) to leave their marks as they are.")]
        public FastStoneMarks Marks { get; } = new();

        // A mark set by hand is kept unless this is on; Measure's own are updated either way
        [Display(Name = "Replace marks already set", Description = "Replaces the marks set by hand; off, they're kept. Measure's own marks are updated either way.")]
        public bool ReplaceMarks { get; set; }

        public const string DatabaseFileName = "FSIV.db";

        // FastStone's own place, in the signed-in user's local application data
        internal static readonly string[] OwnFolder = ["FastStone", "FSIV"];

        // Where Measure looks for the database, as the Settings page shows it
        public static string DatabaseFolderOf(Platform platform, string? databaseFolder) => string.IsNullOrEmpty(databaseFolder)
            ? Path.Combine([platform.LocalApplicationDataFolderPath, .. OwnFolder]) : databaseFolder;

        internal string DatabasePathOn(Platform platform) => Path.Combine(DatabaseFolderOf(platform, DatabaseFolder), DatabaseFileName);

        internal IEnumerable<string> Errors()
        {
            var setting = $"{nameof(RateSettings)}.{nameof(RateSettings.FastStoneMarks)}";
            // Checked on Windows only, as the setting is used only there, so a file brought over to Linux still loads
            if (OperatingSystem.IsWindows() && !string.IsNullOrEmpty(DatabaseFolder) && !Path.IsPathFullyQualified(DatabaseFolder))
                yield return $"{setting}.{nameof(DatabaseFolder)}: It has to be a full path, e.g. C:\\FastStone, or empty for FastStone's own place, not \"{DatabaseFolder}\".";
            if (!Enum.IsDefined(Files))
                yield return $"{setting}.{nameof(Files)}: It has to be one of {string.Join(", ", Enum.GetNames<MarkedFiles>())}, not {(int)Files}.";
            foreach (var error in Marks.Errors()) yield return error;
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

        [Display(Name = "Trash", Description = "The Trash photos' mark.")]
        public int? Trash { get; set; } = Tag;

        [Display(Name = "Soft", Description = "The Soft photos' mark.")]
        public int? Soft { get; set; } = 1;

        [Display(Name = "Sharp", Description = "The Sharp photos' mark.")]
        public int? Sharp { get; set; } = 2;

        [Display(Name = "Best", Description = "The Best photos' mark.")]
        public int? Best { get; set; } = 3;

        internal int? Of(Level level) => level switch
        {
            Level.Trash => Trash,
            Level.Soft => Soft,
            Level.Sharp => Sharp,
            Level.Best => Best,
            _ => throw new ArgumentOutOfRangeException(nameof(level)),
        };

        // What a level's mark can be set to, as the Measure page offers them: leaving it alone, the tag, then 1 to 5 stars
        public static IReadOnlyList<int?> Choices => [null, Tag, .. Enumerable.Range(1, Highest).Select(stars => (int?)stars)];

        public static string WordsOf(int? mark) => mark == Tag ? "Tag" : XmpRatings.WordsOf(mark);

        internal IEnumerable<string> Errors() =>
            Enum.GetValues<Level>().Where(level => Of(level) is { } mark && !Choices.Contains(mark)).Select(level => string.Create(CultureInfo.InvariantCulture,
                $"{nameof(RateSettings)}.{nameof(RateSettings.FastStoneMarks)}.{nameof(FastStoneMarkSettings.Marks)}.{level}: It has to be {Tag} for the tag, from 1 to {Highest}, or empty to leave it alone, not {Of(level)}."));
    }

    // The limits of the levels by the sharpness, in thousandths as Measure shows the sharpness: Trash below the first, never if it's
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

        [Display(Name = "Trash below", Description = "A photo less sharp than this is Trash; empty, never. In thousandths.")]
        [Unit("‰")]
        [Range(0, 1000)]
        public int? TrashBelow { get; set; }

        [Display(Name = "Sharp from", Description = "A photo at least this sharp is Sharp, a less sharp one Soft. In thousandths.")]
        [Unit("‰")]
        [Range(0, 1000)]
        public int SharpFrom { get; set; }

        [Display(Name = "Very sharp from", Description = "The sharpest photo of a pose is Best if it's at least this sharp; otherwise it stays Sharp or Soft. In thousandths.")]
        [Unit("‰")]
        [Range(0, 1000)]
        public int VerySharpFrom { get; set; }

        // The limits out of their range first, as the order of a limit given wrong says little
        internal IEnumerable<string> Errors(string setting)
        {
            var outOfRange = new[] { (nameof(TrashBelow), TrashBelow), (nameof(SharpFrom), (int?)SharpFrom), (nameof(VerySharpFrom), VerySharpFrom) }
                .Where(limit => limit.Item2 < Least(limit.Item1) || limit.Item2 > Most(limit.Item1))
                .Select(limit => $"{nameof(RateSettings)}.{setting}: {DisplayNameOf(limit.Item1)} has to be a number from {Least(limit.Item1)} to {Most(limit.Item1)}, not {limit.Item2}.").ToList();
            if (outOfRange.Count > 0) return outOfRange;
            if (TrashBelow > SharpFrom)
                return [$"{nameof(RateSettings)}.{setting}: {DisplayNameOf(nameof(TrashBelow))} ({TrashBelow}) can't be above {DisplayNameOf(nameof(SharpFrom)).ToLowerInvariant()} ({SharpFrom})."];
            if (SharpFrom > VerySharpFrom)
                return [$"{nameof(RateSettings)}.{setting}: {DisplayNameOf(nameof(SharpFrom))} ({SharpFrom}) can't be above {DisplayNameOf(nameof(VerySharpFrom)).ToLowerInvariant()} ({VerySharpFrom})."];
            return [];
        }

        // E.g. "Sharp from"
        internal static string DisplayNameOf(string limit) => typeof(SharpnessLimits).GetProperty(limit)!.GetCustomAttribute<DisplayAttribute>()!.Name!;

        private static int Least(string limit) => (int)typeof(SharpnessLimits).GetProperty(limit)!.GetCustomAttribute<RangeAttribute>()!.Minimum;

        private static int Most(string limit) => (int)typeof(SharpnessLimits).GetProperty(limit)!.GetCustomAttribute<RangeAttribute>()!.Maximum;
    }
}
