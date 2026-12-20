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
        // As calibrated on the user's judgements of eyes
        [Display(Name = "Tracked eye, face or head")]
        public SharpnessLimits TrackedEyeFaceOrHeadLimits { get; } = new(250, 330, 380);

        // The eye's until calibrated on shots measured at their points, never Trash until then
        [Display(Name = "AF points in focus")]
        public SharpnessLimits AutofocusPointsInFocusLimits { get; } = new(null, 330, 380);

        // Two shots are compared with the frame moved up to this share of the width and of the height: a bird in the middle and
        // one at the side are different compositions, though the pose is the same
        public int PoseFrameShiftPercent { get; set; } = 10;

        // Only shots taken within this time of each other are compared, as the same pose minutes later wasn't found alike
        public int PoseTimeWindowSeconds { get; set; } = 120;

        // Two shots at least this alike are one pose, as splitting a pose is the smaller harm than merging two
        public int PoseLikenessPercent { get; set; } = 90;

        // A run of fast shots at least this long, with 8 shots a second of it, is a movement
        public double ShortestMovementSeconds { get; set; } = 1.5;

        public int BestPerMovement { get; set; } = 3;

        internal void Validate()
        {
            TrackedEyeFaceOrHeadLimits.Validate(nameof(TrackedEyeFaceOrHeadLimits));
            AutofocusPointsInFocusLimits.Validate(nameof(AutofocusPointsInFocusLimits));
            // The colour averages were compared up to 40%; shots more than 2 minutes apart never matched over 0.8
            CheckRange(nameof(PoseFrameShiftPercent), PoseFrameShiftPercent, 0, 40);
            CheckRange(nameof(PoseTimeWindowSeconds), PoseTimeWindowSeconds, 1, 600);
            CheckRange(nameof(PoseLikenessPercent), PoseLikenessPercent, 0, 100);
            CheckRange(nameof(ShortestMovementSeconds), ShortestMovementSeconds, 0.5, 60);
            CheckRange(nameof(BestPerMovement), BestPerMovement, 0, 10);
        }

        // Shared with the other computers through the central configurations file, as none of them depends on the computer
        internal static readonly IReadOnlyList<string> Shared = typeof(RateSettings).GetProperties().Select(property => property.Name).ToList();

        // As the program reads it, a missing one as its default; one that can't be read as the file has it, which the check of the
        // merged file then names
        internal static JToken SettingOf(JObject file, string setting)
        {
            var settings = new RateSettings();
            var written = (file.GetValue(nameof(AppConfig.RateSettings), StringComparison.OrdinalIgnoreCase) as JObject)?.GetValue(setting, StringComparison.OrdinalIgnoreCase);
            if (written != null)
            {
                try
                {
                    JsonConvert.PopulateObject(new JObject(new JProperty(setting, written.DeepClone())).ToString(), settings);
                }
                catch (JsonException)
                {
                    return written.DeepClone();
                }
            }
            return JToken.FromObject(typeof(RateSettings).GetProperty(setting)!.GetValue(settings)!);
        }

        internal static JToken DefaultOf(string setting) => SettingOf(new JObject(), setting);

        // Over the one the file has in any letter case, else after the file's Rate settings, which it gets when it has none
        internal static void SetSettingInto(JObject file, string setting, JToken value)
        {
            var section = file.Properties().FirstOrDefault(property => string.Equals(property.Name, nameof(AppConfig.RateSettings), StringComparison.OrdinalIgnoreCase));
            if (section?.Value is not JObject settings)
            {
                settings = new JObject();
                if (section != null)
                    section.Value = settings;
                else
                    file.Add(nameof(AppConfig.RateSettings), settings);
            }
            var property = settings.Properties().FirstOrDefault(property => string.Equals(property.Name, setting, StringComparison.OrdinalIgnoreCase));
            if (property != null)
                property.Value = value.DeepClone();
            else
                settings.Add(setting, value.DeepClone());
        }

        private static void CheckRange(string setting, double value, double least, double most)
        {
            if (value < least || value > most || double.IsNaN(value))
                throw new InvalidDataException(string.Create(CultureInfo.InvariantCulture, $"{nameof(RateSettings)}.{setting}: It has to be from {least} to {most}, not {value}."));
        }
    }

    // The limits of the levels by the sharpness, in thousandths as Rate shows the sharpness: Trash below the first, never if it's
    // empty, Sharp from the second, else Soft, and very sharp, which the best of a pose has to be, from the third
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
