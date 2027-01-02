using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;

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
    internal sealed record PhotoLevel(Level? Level, bool VerySharp, WhyNoLevel? WhyNone, string Reason)
    {
        // Trash as its burst shows a head and it doesn't, whatever was measured of it
        public bool HeadMissing { get; init; }

        // Only such a level can be compared with another photo's
        public bool IsBySharpness => Level != null && !HeadMissing;
    }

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

        // The longest pause between two shots of a burst; nobody turns from an animal to a landscape that fast
        internal const int LongestPauseInABurstSeconds = 2;

        // The folder's levels, null for a photo not measured. No clear head alone doesn't make a photo Trash, as a landscape has none either, but in a burst
        // that shows one where the camera focused the animal was photographed, and its head is hidden, cut off or blurred. One beside that place doesn't
        // tell it, e.g. a bird flying through the photos of a child.
        internal static List<PhotoLevel?> OfFolder(IReadOnlyList<PhotoMeasures?> measures, RateSettings settings)
        {
            ArgumentNullException.ThrowIfNull(measures);
            var levels = measures.Select(measure => measure != null ? Of(measure, settings) : null).ToList();
            foreach (var burst in BurstsOf(measures).Where(burst => burst.Any(photo => measures[photo]!.ClearHeadWhereFocused)))
                foreach (var photo in burst.Where(photo => measures[photo]!.NoClearHead))
                    levels[photo] = new PhotoLevel(Level.Trash, false, null, "no clear head, though another photo of its burst shows one") { HeadMissing = true };
            return levels;
        }

        // The photos by their places in the list, those of each size on their own, as another size is another camera's
        private static List<List<int>> BurstsOf(IReadOnlyList<PhotoMeasures?> measures)
        {
            var bursts = new List<List<int>>();
            foreach (var ofASize in Enumerable.Range(0, measures.Count).Where(photo => measures[photo]?.Taken != null).GroupBy(photo => (measures[photo]!.Width, measures[photo]!.Height)))
            {
                DateTime? last = null;
                foreach (var photo in ofASize.OrderBy(photo => measures[photo]!.Taken))
                {
                    var taken = measures[photo]!.Taken!.Value;
                    if (last == null || taken - last > TimeSpan.FromSeconds(LongestPauseInABurstSeconds)) bursts.Add([]);
                    bursts[^1].Add(photo);
                    last = taken;
                }
            }
            return bursts;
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

        // The steepness in thousandths, as Measure shows it, cut, so the level agrees with the value shown and the limits hold exactly
        // as calibrated; exact for every steepness of four decimals, as it's kept, from 0 to 1
        internal static int ThousandthsOf(double steepness) => (int)(steepness * 1000);

        private static PhotoLevel None(WhyNoLevel why, string reason) => new(null, false, why, reason);

        // E.g. "Sharp from 300"
        private static string LimitText(string limit, int value) => $"{SharpnessLimits.DisplayNameOf(limit)} {value}";
    }
}
