using System.ComponentModel.DataAnnotations;
using System.IO;
using System.Reflection;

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

        internal void Validate()
        {
            TrackedEyeFaceOrHeadLimits.Validate(nameof(TrackedEyeFaceOrHeadLimits));
            AutofocusPointsInFocusLimits.Validate(nameof(AutofocusPointsInFocusLimits));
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
