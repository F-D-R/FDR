using System;
using System.ComponentModel.DataAnnotations;

namespace FDR.Tools.Library
{
    // A photo's level, the numbers as the CSV list gives them
    internal enum Level
    {
        [Display(Name = "Trash")]
        Trash = 0,
        [Display(Name = "Soft")]
        Soft = 1,
        [Display(Name = "Sharp")]
        Sharp = 2,
        // Given by the poses (see Poses), not by the sharpness alone
        [Display(Name = "Best")]
        Best = 3,
    }

    // Why a photo has no level, as each folder counts them
    internal enum WhyNoLevel
    {
        [Display(Name = "no AF place")]
        NoPlace,
        [Display(Name = "a small preview only")]
        SmallPreview,
        [Display(Name = "the body tracked")]
        BodyTracked,
        [Display(Name = "the AF area alone")]
        AreaAlone,
        [Display(Name = "too few clear edges")]
        TooFewEdges,
    }

    // A photo's level and whether it's very sharp, or why it has none, and what decided it, for the details
    internal sealed record PhotoLevel(Level? Level, bool VerySharp, WhyNoLevel? WhyNone, string Reason);

    // The levels without the model, from each photo's own sharpness: a tracked eye, face or head by their limits, the AF points
    // in focus by theirs. A body tracked doesn't tell how sharp the eye is, nor the AF area alone where the camera focused, so
    // they get none; they still belong to their pose.
    internal static class Levels
    {
        // A picture smaller than the camera's by more than a tenth, across or down, is a small preview, not the camera's own
        // picture, which the sharpness is calibrated on, as it's a measure of the pixels
        private const double SmallPreviewShare = 0.9;

        internal static PhotoLevel Of(PhotoMeasures measures, RateSettings settings)
        {
            ArgumentNullException.ThrowIfNull(measures);
            ArgumentNullException.ThrowIfNull(settings);
            if (measures.Place is not { } place || measures.Sharpness is not { } sharpness)
                return None(WhyNoLevel.NoPlace, $"no AF place: {measures.WhyNoPlace ?? "none to measure"}");
            if (measures.Width < SmallPreviewShare * place.ImageWidth || measures.Height < SmallPreviewShare * place.ImageHeight)
                return None(WhyNoLevel.SmallPreview, $"the RAW holds only a small preview, {measures.Width}×{measures.Height} pixels of the camera's {place.ImageWidth}×{place.ImageHeight}");

            SharpnessLimits limits;
            string where;
            if (place is { TracksAPart: true, TrackedBox: not null })
            {
                if (place.Tracked == TrackedPart.Body) return None(WhyNoLevel.BodyTracked, "the camera tracked the body, which doesn't tell how sharp the eye is");
                limits = settings.SharpnessLimits.TrackedEyeFaceOrHead;
                where = $"at {place.Tracked.GetDisplayName()}";
            }
            else if (measures.Points != null)
            {
                limits = settings.SharpnessLimits.AutofocusPointsInFocus;
                where = "at the AF points in focus";
            }
            else
                return None(WhyNoLevel.AreaAlone, "only the AF area is recorded, with no AF point in focus, which doesn't tell where the camera focused");

            if (sharpness.Steepness is not { } steepness) return None(WhyNoLevel.TooFewEdges, $"too few clear edges {where} for a sharpness value");
            int thousandths = ThousandthsOf(steepness);
            var value = $"sharpness {thousandths} {where}";
            if (thousandths < limits.TrashBelow) return new PhotoLevel(Level.Trash, false, null, $"{value}, {LimitText(nameof(SharpnessLimits.TrashBelow), limits.TrashBelow.Value)}");
            if (thousandths < limits.SharpFrom) return new PhotoLevel(Level.Soft, false, null, $"{value}, {LimitText(nameof(SharpnessLimits.SharpFrom), limits.SharpFrom)}");
            bool verySharp = thousandths >= limits.VerySharpFrom;
            return new PhotoLevel(Level.Sharp, verySharp, null, $"{value}, {(verySharp ? LimitText(nameof(SharpnessLimits.VerySharpFrom), limits.VerySharpFrom).ToLowerInvariant() : LimitText(nameof(SharpnessLimits.SharpFrom), limits.SharpFrom))}");
        }

        // The steepness in thousandths, as Rate shows it, cut, so the level agrees with the value shown and the limits hold exactly
        // as calibrated; exact for every steepness of four decimals, as it's kept, from 0 to 1
        internal static int ThousandthsOf(double steepness) => (int)(steepness * 1000);

        private static PhotoLevel None(WhyNoLevel why, string reason) => new(null, false, why, reason);

        // E.g. "Sharp from 330"
        private static string LimitText(string limit, int value) => $"{SharpnessLimits.DisplayNameOf(limit)} {value}";
    }
}
