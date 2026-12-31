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
        [Display(Description = "too soft to keep, whatever else is in the photo")]
        Trash,
        [Display(Description = "you'd keep it only for something special in the photo")]
        Soft,
        [Display(Description = "sharp enough to keep")]
        Sharp,
        [Display(Name = "Very sharp", Description = "as sharp as you could wish")]
        VerySharp,
        [Display(Name = "Can't judge", Description = "something soft is in front of the eye, there's no eye to see, or anything else keeps you from judging")]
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

    // A photo taken for a sample, with its file's name and folder, which follow the photo's (see SamplePlaces). The category is only what the
    // ones taken over from before the tool came as; what a photo shows is told by its keywords in the library, or by the user's answer
    // (CategoryGiven). Without a copy it was skipped, or deleted before one could be made.
    public sealed record SamplePhoto(string Id, SampleCategory? Category, string Name, string? Folder, string? Camera, DateTime? Taken, DateTime Added, string? Copy, PhotoData? Data = null)
    {
        // What it was taken from the library for, by its keywords then
        public PhotoGroup? Group { get; init; }

        // A scan often doesn't tell its day, but its folder does
        [JsonIgnore]
        public DateOnly? Day => Taken is { } taken ? DateOnly.FromDateTime(taken) : Folder == null ? null : LibraryFolder.DayOf(Folder);

        [JsonIgnore]
        public bool IsRaw => RawContent.CanRead(Name);

        // As the picture is held, a square one as a lying one
        [JsonIgnore]
        public string Orientation => LibraryPhoto.IsPortraitOf(Data?.Width, Data?.Height, Data?.Orientation) switch { true => LibraryStatistics.Portrait, false => LibraryStatistics.Landscape, _ => LibraryStatistics.NotGiven };
    }

    // Null when a sample without an answer is put back
    public sealed record CategoryGiven(string Sample, CategoryAnswer? Category, DateTime Answered);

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
        // The answers the samples had before they were taken out
        public ImmutableDictionary<string, CategoryAnswer> AnswersBefore { get; private init; } = ImmutableDictionary<string, CategoryAnswer>.Empty;

        // What the user says about what the AI model found, by the sample
        public ImmutableDictionary<string, PhotoFeedback> Feedback { get; private init; } = ImmutableDictionary<string, PhotoFeedback>.Empty;

        // The days the model has learned from
        public IReadOnlySet<DateOnly> LearnedDays => LearnedShots.Select(shot => shot.Day).ToHashSet();

        // The ones to check the model with, by the sample
        public ImmutableDictionary<string, CheckingPhoto> Checking { get; private init; } = ImmutableDictionary<string, CheckingPhoto>.Empty;

        // The user's answers about those, also the ones taken back, and the corrections of what was found in them
        public ImmutableDictionary<string, CheckingAnswers> Answers { get; private init; } = ImmutableDictionary<string, CheckingAnswers>.Empty;

        public ImmutableDictionary<string, FoundCorrection> Corrections { get; private init; } = ImmutableDictionary<string, FoundCorrection>.Empty;

        // The eyes judged before the tool, and how sharp and how large the user finds the ones judged in it
        public ImmutableDictionary<string, EarlierEye> EarlierEyes { get; private init; } = ImmutableDictionary<string, EarlierEye>.Empty;

        // By the sample and the round
        public ImmutableDictionary<string, ImmutableSortedDictionary<int, EyeSharpness>> EyeSharpness { get; private init; } = ImmutableDictionary<string, ImmutableSortedDictionary<int, EyeSharpness>>.Empty;

        // The one the eyes are judged in now
        public int SharpnessRound { get; private init; } = 1;

        public ImmutableDictionary<string, EyeSize> EyeSizes { get; private init; } = ImmutableDictionary<string, EyeSize>.Empty;

        public static readonly Samples None = new(ImmutableDictionary<string, SamplePhoto>.Empty, ImmutableDictionary<string, CategoryAnswer>.Empty, [], [], 0);

        // Taken out by the user, or never taken
        public bool IsSkipped(string id) => Categories.TryGetValue(id, out var category) && category == CategoryAnswer.Skip;

        // A JPG alone isn't one any more: it was cut or put together, or it's a scan. A RAW whose JPG is gone by now is still good.
        public bool IsUsed(SamplePhoto photo) => photo.Copy != null && photo.IsRaw && !IsSkipped(photo.Id);

        // With the answer it had before, if it had one
        internal CategoryGiven PutBack(string id) => new(id, AnswersBefore.TryGetValue(id, out var before) ? before : null, SampleStore.Now);

        // A line of a type this version doesn't know stays in the file and is left out here
        internal Samples With(object? line) => line switch
        {
            SamplePhoto photo => this with { Photos = Photos.SetItem(photo.Id, photo) },
            CategoryGiven { Category: null } given => this with { Categories = Categories.Remove(given.Sample) },
            CategoryGiven { Category: { } category } given => this with
            {
                Categories = Categories.SetItem(given.Sample, category),
                AnswersBefore = category == CategoryAnswer.Skip && Categories.TryGetValue(given.Sample, out var before) && before != category ? AnswersBefore.SetItem(given.Sample, before) : AnswersBefore
            },
            PhotoFeedback feedback => this with { Feedback = feedback.IsTakenBack ? Feedback.Remove(feedback.Sample) : Feedback.SetItem(feedback.Sample, feedback.WithoutPlacesFound()) },
            CheckingPhoto photo => this with { Checking = Checking.SetItem(photo.Sample, photo) },
            // The user's word on what was found goes with the last answer taken back
            CheckingAnswers answers => this with { Answers = Answers.SetItem(answers.Sample, answers), Corrections = answers.IsTakenBack ? Corrections.Remove(answers.Sample) : Corrections },
            FoundCorrection correction => this with { Corrections = Corrections.SetItem(correction.Sample, correction) },
            EyeSharpness eye => this with { EyeSharpness = EyeSharpness.SetItem(eye.Sample, EyeSharpness.GetValueOrDefault(eye.Sample, ImmutableSortedDictionary<int, EyeSharpness>.Empty).SetItem(eye.Round, eye)) },
            SharpnessRound round => this with { SharpnessRound = Math.Max(SharpnessRound, round.Number) },
            EyeSize eye => this with { EyeSizes = EyeSizes.SetItem(eye.Sample, eye) },
            EarlierEye eye => this with { EarlierEyes = EarlierEyes.SetItem(eye.Sample, eye) },
            EarlierAnswer answer => this with { EarlierAnswers = EarlierAnswers.Add(answer) },
            LearnedShot shot => this with { LearnedShots = LearnedShots.Add(shot) },
            _ => this
        };
    }
}
