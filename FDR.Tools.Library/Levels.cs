using System;
using System.ComponentModel.DataAnnotations;

namespace FDR.Tools.Library
{
    // A photo's level, the numbers as the Excel list gives them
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

    // The levels from each photo's own sharpness: the eye the AI model found, corrected by its size, and a tracked eye by the
    // eye's limits, a tracked face or head and the AF points in focus each by theirs. A body tracked doesn't tell how sharp the eye is,
    // nor the AF area alone where the camera focused, so they get none; they still belong to their pose.
    internal static class Levels
    {
        // The eye the photo is judged at, as every message and list says it, or null if it isn't at one the AI model found
        internal static string? EyeFoundOf(PhotoMeasures measures)
        {
            ArgumentNullException.ThrowIfNull(measures);
            return measures.JudgedAnimal is not { } animal ? null : animal.OnAnotherAnimal == true ? "the eye the AI model found on another animal" : "the eye the AI model found";
        }

        // What the sharpness is corrected by at the eye the AI model found, as every message says it
        internal static string SizeOf(AnimalMeasure animal)
        {
            ArgumentNullException.ThrowIfNull(animal);
            return animal.AtTheOutline ? "the eye's size" : "the animal's size";
        }

        internal static PhotoLevel Of(PhotoMeasures measures, RateSettings settings)
        {
            ArgumentNullException.ThrowIfNull(measures);
            ArgumentNullException.ThrowIfNull(settings);
            if (measures.Place is not { } place || measures.JudgedSharpness is not { } sharpness)
                return None(WhyNoLevel.NoPlace, $"no AF place: {measures.WhyNoPlace ?? "none to measure"}");
            if (measures.OfASmallPreview)
                return None(WhyNoLevel.SmallPreview, $"the RAW holds only a small preview, {measures.Width}×{measures.Height} pixels of the camera's {place.ImageWidth}×{place.ImageHeight}");

            SharpnessLimits limits;
            string where;
            if (EyeFoundOf(measures) is { } eyeFound)
            {
                limits = settings.SharpnessLimits.Eye;
                where = $"at {eyeFound}";
            }
            else if (place is { TracksAPart: true, TrackedBox: not null })
            {
                if (place.Tracked == TrackedPart.Body) return None(WhyNoLevel.BodyTracked, "the camera tracked the body, which doesn't tell how sharp the eye is");
                limits = place.Tracked == TrackedPart.Eye ? settings.SharpnessLimits.Eye : settings.SharpnessLimits.TrackedFaceOrHead;
                where = $"at {place.Tracked.GetDisplayName()}";
            }
            else if (measures.Points != null)
            {
                limits = settings.SharpnessLimits.AutofocusPointsInFocus;
                where = "at the AF points in focus";
            }
            else
                return None(WhyNoLevel.AreaAlone, "only the AF area is recorded, with no AF point in focus, which doesn't tell where the camera focused");

            if (sharpness.Steepness is not { } measured || measures.JudgedSteepness is not { } steepness) return None(WhyNoLevel.TooFewEdges, $"too few clear edges {where} for a sharpness value");
            int thousandths = ThousandthsOf(steepness);
            var value = $"sharpness {thousandths} {where}" + (measures.SizeCorrection != 0 ? $", {ThousandthsOf(measured)} before the correction for {SizeOf(measures.JudgedAnimal!)}" : "");
            if (thousandths < limits.TrashBelow) return new PhotoLevel(Level.Trash, false, null, $"{value}, {LimitText(nameof(SharpnessLimits.TrashBelow), limits.TrashBelow.Value)}");
            if (thousandths < limits.SharpFrom) return new PhotoLevel(Level.Soft, false, null, $"{value}, {LimitText(nameof(SharpnessLimits.SharpFrom), limits.SharpFrom)}");
            bool verySharp = thousandths >= limits.VerySharpFrom;
            return new PhotoLevel(Level.Sharp, verySharp, null, $"{value}, {(verySharp ? LimitText(nameof(SharpnessLimits.VerySharpFrom), limits.VerySharpFrom).ToLowerInvariant() : LimitText(nameof(SharpnessLimits.SharpFrom), limits.SharpFrom))}");
        }

        // The steepness in thousandths, as Rate shows it, cut, so the level agrees with the value shown and the limits hold exactly
        // as calibrated; exact for every steepness of four decimals, as it's kept, from 0 to 1
        internal static int ThousandthsOf(double steepness) => (int)(steepness * 1000);

        private static PhotoLevel None(WhyNoLevel why, string reason) => new(null, false, why, reason);

        // E.g. "Sharp from 300"
        private static string LimitText(string limit, int value) => $"{SharpnessLimits.DisplayNameOf(limit)} {value}";
    }
}
