using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using Newtonsoft.Json;

namespace FDR.Tools.Library
{
    // What the camera tracked at the shot, by its tracking record
    internal enum TrackedPart
    {
        [Display(Name = "not recorded")]
        NotRecorded,
        [Display(Name = "nothing")]
        Nothing,
        [Display(Name = "the eye")]
        Eye,
        [Display(Name = "the face")]
        Face,
        [Display(Name = "the head")]
        Head,
        [Display(Name = "the body")]
        Body,
    }

    // What the camera detected at the shot, by its tracking record
    internal enum DetectedSubject
    {
        [Display(Name = "not recorded")]
        NotRecorded,
        [Display(Name = "nothing detected")]
        Nothing,
        [Display(Name = "a person")]
        Person,
        [Display(Name = "an animal")]
        Animal,
        [Display(Name = "a vehicle")]
        Vehicle,
    }

    // The camera's focus mode, in the words that fit every maker's (Canon's One-Shot is single AF, its Servo continuous AF)
    internal enum FocusMode
    {
        [Display(Name = "focus mode not recorded")]
        NotRecorded,
        [Display(Name = "single AF")]
        Single,
        [Display(Name = "continuous AF")]
        Continuous,
        [Display(Name = "AF switching from single to continuous as the subject moves")]
        SingleOrContinuous,
        [Display(Name = "manual focus")]
        Manual,
    }

    // What a camera's RAWs tell of where it focused, for the help
    [Flags]
    internal enum AutofocusFeatures
    {
        None = 0,
        [Display(Name = "the AF area")]
        Area = 1,
        [Display(Name = "the AF points in focus")]
        PointsInFocus = 2,
        [Display(Name = "the AF area mode")]
        AreaMode = 4,
        [Display(Name = "the focus mode")]
        FocusMode = 8,
        [Display(Name = "what the camera detected and tracked, with its box")]
        Tracking = 16,
    }

    // A box in the picture, by its centre and its size, in pixels from the picture's top left corner
    internal sealed record AutofocusBox(int CentreX, int CentreY, int Width, int Height);

    // Where the camera focused, as its RAW records it, in the pixels of the camera's picture of ImageWidth by ImageHeight, in
    // the sensor's orientation (as the JPG made of the RAW is, before the orientation tag turns it). Both boxes are kept, so
    // the choice of the place can change without reading the RAWs again. The AF points in focus, each its box (a zone recorded
    // as one point is one), none if the camera recorded only points selected, or null if it doesn't record them, aren't kept
    // with the measurements, which keep what was measured at them.
    internal sealed record AutofocusPlace(int ImageWidth, int ImageHeight, AutofocusBox? Area, string? AreaMode, FocusMode FocusMode,
        TrackedPart Tracked, DetectedSubject Subject, AutofocusBox? TrackedBox, [property: JsonIgnore] IReadOnlyList<AutofocusBox>? PointsInFocus = null)
    {
        // The box of what the camera tracked, else the AF area
        [JsonIgnore]
        public AutofocusBox? Box => TracksAPart && TrackedBox != null ? TrackedBox : Area;

        [JsonIgnore]
        public bool TracksAPart => Tracked is TrackedPart.Eye or TrackedPart.Face or TrackedPart.Head or TrackedPart.Body;
    }

    // A camera a reader knows: its make and model as its RAWs give them, and its name as the help shows it
    internal sealed record AutofocusCamera(string Make, string Model, string Name);

    // Reads where the camera focused from the RAWs of the cameras it knows: a model, or models that record it alike. What it
    // tells is in its features; what a camera doesn't record stays null or NotRecorded in the place.
    internal interface IAutofocusReader
    {
        IReadOnlyList<AutofocusCamera> Cameras { get; }

        AutofocusFeatures Features { get; }

        // A RAW of one of its cameras, read with its metadata; a record it needs that's missing or broken is an
        // InvalidDataException
        AutofocusPlace Read(FileParts file, RawContent content);
    }

    internal static class AutofocusReaders
    {
        internal static readonly IReadOnlyList<IAutofocusReader> All = [new CanonR5MarkIIAutofocusReader(), new CanonR5AutofocusReader()];

        // The reader of the RAW's camera, by its make and model in any letter case, or null if none knows it
        internal static IAutofocusReader? For(RawContent content)
        {
            ArgumentNullException.ThrowIfNull(content);
            var make = TextOf(content, ExifBlock.MakeTag);
            var model = TextOf(content, ExifBlock.ModelTag);
            return All.FirstOrDefault(reader => reader.Cameras.Any(camera =>
                string.Equals(camera.Make, make, StringComparison.OrdinalIgnoreCase) && string.Equals(camera.Model, model, StringComparison.OrdinalIgnoreCase)));
        }

        // The RAW's camera, as its make and model say, for the messages
        internal static string CameraOf(RawContent content)
        {
            ArgumentNullException.ThrowIfNull(content);
            var make = TextOf(content, ExifBlock.MakeTag) ?? "";
            var model = TextOf(content, ExifBlock.ModelTag) ?? "";
            var camera = model.StartsWith(make, StringComparison.OrdinalIgnoreCase) ? model : $"{make} {model}".Trim();
            return camera.Length > 0 ? camera : "a camera that doesn't name itself";
        }

        // The cameras whose AF place is read, each with what its RAWs tell, for the help
        internal static string Description => string.Join("; ", All.Select(reader =>
            $"{string.Join(", ", reader.Cameras.Select(camera => camera.Name))} ({ListOf(Enum.GetValues<AutofocusFeatures>().Where(feature => feature != AutofocusFeatures.None && reader.Features.HasFlag(feature)).Select(feature => feature.GetDisplayName()).ToList())})"));

        private static string? TextOf(RawContent content, ushort tag) => content.Metadata.ImageEntries.FirstOrDefault(entry => entry.Tag == tag)?.Text();

        // E.g. "76, 20 and 12"
        internal static string ListOf(List<string> items) => items.Count <= 1 ? string.Join("", items) : $"{string.Join(", ", items.Take(items.Count - 1))} and {items[^1]}";
    }
}
