using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using FDR.Tools.Library;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace FDR.Tuning
{
    // What the user is asked about the samples, each on pages of its own
    [JsonConverter(typeof(StringEnumConverter), typeof(SnakeCaseNamingStrategy))]
    public enum Wizard
    {
        Category,
        HeadAndEye,
        Sharpness,
        Outline
    }

    // How sharp the eye is
    [JsonConverter(typeof(StringEnumConverter), typeof(SnakeCaseNamingStrategy))]
    public enum SharpnessAnswer
    {
        Trash,
        Soft,
        Sharp,
        [Display(Name = "Very sharp")]
        VerySharp,
        [Display(Name = "Can't judge")]
        CantJudge
    }

    // What the user says a photo shows, by its main subject, in the page's order
    [JsonConverter(typeof(StringEnumConverter), typeof(SnakeCaseNamingStrategy))]
    public enum CategoryAnswer
    {
        Bird,
        Mammal,
        [Display(Name = "Other animal")]
        OtherAnimal,
        Landscape,
        People,
        Buildings,
        Vehicles,
        Plants,
        [Display(Name = "Something else")]
        SomethingElse,
        Skip
    }

    // The main data of a photo, as its copy needn't have them. The size is the picture's as it lies in the file, before the
    // orientation (EXIF's, 1 to 8) turns it. Tracked is what the camera tracked, a TrackedPart, or null if its RAWs don't tell.
    public sealed record PhotoData(int? Width, int? Height, int? Orientation, string? Lens, int? Iso, double? Aperture, double? Shutter, double? FocalLength, string? Tracked)
    {
        public static PhotoData Of(LibraryPhoto photo, string? tracked) =>
            new(photo.Width, photo.Height, photo.Orientation, photo.Lens, photo.Iso, photo.Aperture, photo.Shutter, photo.FocalLength, tracked);

        internal static PhotoData Of(PhotoInfo info, string? tracked) =>
            new(info.Width, info.Height, info.Orientation, info.Lens, info.Iso, info.Aperture, info.ShutterSpeed, info.FocalLength, tracked);
    }

    // A photo taken for a sample, with its file's name and folder at that time. The category is only what the ones taken over from
    // before the tool came as; what a photo shows is the user's answer (CategoryGiven). Without a copy it was skipped, or deleted
    // before one could be made.
    public sealed record SamplePhoto(string Id, SampleCategory? Category, string Name, string? Folder, string? Camera, DateTime? Taken, DateTime Added, string? Copy, PhotoData? Data = null)
    {
        // A scan often doesn't tell its day, but its folder does
        [JsonIgnore]
        public DateOnly? Day => Taken is { } taken ? DateOnly.FromDateTime(taken) : Folder == null ? null : LibraryFolder.DayOf(Folder);

        [JsonIgnore]
        public bool IsRaw => RawContent.CanRead(Name);
    }

    public sealed record CategoryGiven(string Sample, CategoryAnswer Category, DateTime Answered);

    // An answer from before the tool, kept beside the ones given in it but not shown there: its value is the wizard's (a
    // SharpnessAnswer, or the points of an outline, in the upright picture's pixels). Sharpness is the measure then, and Picture
    // the picture judged, where the photo is gone.
    public sealed record EarlierAnswer(string Sample, Wizard Wizard, JToken Value, DateOnly Answered, int? Round, double? Sharpness, string? Picture);

    // The camera's AF area where it was on an eye, in the upright picture's pixels: not the user's answer
    public sealed record CameraEye(int X, int Y, int Size);

    // A shot today's head and eye finders were learned from. Without a sample its photo is gone, but its day still counts, as the
    // finders know that shoot, so it can't tell how they do on a new one.
    public sealed record LearnedShot(string Name, DateOnly Day, string? Sample, CameraEye? Eye);

    // Everything the samples' file holds, as it was when it was read
    public sealed record Samples(ImmutableDictionary<string, SamplePhoto> Photos, ImmutableDictionary<string, CategoryAnswer> Categories, ImmutableList<EarlierAnswer> EarlierAnswers,
        ImmutableList<LearnedShot> LearnedShots, int UnreadableLines)
    {
        public static readonly Samples None = new(ImmutableDictionary<string, SamplePhoto>.Empty, ImmutableDictionary<string, CategoryAnswer>.Empty, [], [], 0);

        // Taken out by the user, or never taken
        public bool IsSkipped(string id) => Categories.TryGetValue(id, out var category) && category == CategoryAnswer.Skip;

        // A line of a type this version doesn't know stays in the file and is left out here
        internal Samples With(object? line) => line switch
        {
            SamplePhoto photo => this with { Photos = Photos.SetItem(photo.Id, photo) },
            CategoryGiven given => this with { Categories = Categories.SetItem(given.Sample, given.Category) },
            EarlierAnswer answer => this with { EarlierAnswers = EarlierAnswers.Add(answer) },
            LearnedShot shot => this with { LearnedShots = LearnedShots.Add(shot) },
            _ => this
        };
    }
}
