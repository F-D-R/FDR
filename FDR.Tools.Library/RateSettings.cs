using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FDR.Tools.Library
{
    // Rate's own settings in the configurations file: not a named configuration, as Rate has one set of them, its defaults for a
    // run. A run takes them whole, so the Rate page can change them for one run. Each step of Rate's plan adds its own settings.
    public sealed class RateSettings
    {
        public SharpnessLimitSets SharpnessLimits { get; } = new();

        public PoseSettings Poses { get; } = new();

        public MovementSettings Movements { get; } = new();

        internal void Validate()
        {
            SharpnessLimits.Validate();
            Poses.Validate();
            Movements.Validate();
        }

        // Shared with the other computers through the central configurations file, as none of them depends on the computer: each
        // setting of a group on its own, as Poses.LikenessPercent changed here and Poses.TimeWindowSeconds there are both kept, but
        // a class marked so as one (e.g. SharpnessLimits.TrackedEyeFaceOrHead)
        internal static readonly IReadOnlyList<string> Shared = SharedIn(typeof(RateSettings)).ToList();

        // As the nearest mark says, the property's before its class's
        internal static IEnumerable<string> SharedIn(Type group, string start = "")
        {
            foreach (var property in group.GetProperties())
            {
                var type = property.PropertyType;
                var sync = (property.GetCustomAttribute<SyncAttribute>() ?? type.GetCustomAttribute<SyncAttribute>())?.Type ?? SyncType.EachSettingOnItsOwn;
                if (sync == SyncType.EachSettingOnItsOwn && type.IsClass && type != typeof(string))
                    foreach (var setting in SharedIn(type, $"{start}{property.Name}.")) yield return setting;
                else
                    yield return start + property.Name;
            }
        }

        // As the program reads it, e.g. Poses.LikenessPercent, a missing one as its default; one that can't be read as the file has
        // it, which the check of the merged file then names
        internal static JToken SettingOf(JObject file, string setting)
        {
            var names = setting.Split('.');
            var settings = new RateSettings();
            JToken? written = file.GetValue(nameof(AppConfig.RateSettings), StringComparison.OrdinalIgnoreCase);
            foreach (var name in names) written = (written as JObject)?.GetValue(name, StringComparison.OrdinalIgnoreCase);
            if (written != null)
            {
                var given = written.DeepClone();
                foreach (var name in names.Reverse()) given = new JObject(new JProperty(name, given));
                try
                {
                    JsonConvert.PopulateObject(given.ToString(), settings);
                }
                catch (JsonException)
                {
                    return written.DeepClone();
                }
            }
            object value = settings;
            foreach (var name in names) value = value.GetType().GetProperty(name)!.GetValue(value)!;
            return JToken.FromObject(value);
        }

        internal static JToken DefaultOf(string setting) => SettingOf(new JObject(), setting);

        // Over the one the file has in any letter case, else added, with its groups, which take the place of what isn't a group
        internal static void SetSettingInto(JObject file, string setting, JToken value)
        {
            var names = setting.Split('.');
            var group = file;
            foreach (var name in names.SkipLast(1).Prepend(nameof(AppConfig.RateSettings))) group = GroupIn(group, name);
            var property = PropertyIn(group, names[^1]);
            if (property != null)
                property.Value = value.DeepClone();
            else
                group.Add(names[^1], value.DeepClone());
        }

        private static JObject GroupIn(JObject file, string name)
        {
            var property = PropertyIn(file, name);
            if (property?.Value is JObject group) return group;
            group = new JObject();
            if (property != null)
                property.Value = group;
            else
                file.Add(name, group);
            return group;
        }

        private static JProperty? PropertyIn(JObject group, string name) => group.Properties().FirstOrDefault(property => string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase));

        internal static void CheckRange(string setting, double value, double least, double most)
        {
            if (value < least || value > most || double.IsNaN(value))
                throw new InvalidDataException(string.Create(CultureInfo.InvariantCulture, $"{nameof(RateSettings)}.{setting}: It has to be from {least} to {most}, not {value}."));
        }
    }

    internal enum SyncType
    {
        EachSettingOnItsOwn,
        // For settings checked against each other: changed one on each side, they could make an error
        AsOne,
    }

    // How the sync shares a class's settings, or a property's, which overrides its class's
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Property)]
    internal sealed class SyncAttribute(SyncType type) : Attribute
    {
        public SyncType Type { get; } = type;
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
