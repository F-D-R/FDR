using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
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

    // A photo taken for a sample, with its file's name and folder at that time. Without a small copy it was deleted before one
    // could be made.
    public sealed record SamplePhoto(string Id, SampleCategory Category, string Name, string? Folder, string? Camera, DateTime? Taken, DateTime Added, string? Copy);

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
    public sealed record Samples(ImmutableDictionary<string, SamplePhoto> Photos, ImmutableList<EarlierAnswer> EarlierAnswers, ImmutableList<LearnedShot> LearnedShots, int UnreadableLines)
    {
        public static readonly Samples None = new(ImmutableDictionary<string, SamplePhoto>.Empty, [], [], 0);

        // A line of a type this version doesn't know stays in the file and is left out here
        internal Samples With(object? line) => line switch
        {
            SamplePhoto photo => this with { Photos = Photos.SetItem(photo.Id, photo) },
            EarlierAnswer answer => this with { EarlierAnswers = EarlierAnswers.Add(answer) },
            LearnedShot shot => this with { LearnedShots = LearnedShots.Add(shot) },
            _ => this
        };
    }
}
