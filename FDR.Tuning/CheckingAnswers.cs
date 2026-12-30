using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;

namespace FDR.Tuning
{
    // Whether the head or the eye can be seen
    [JsonConverter(typeof(StringEnumConverter), typeof(SnakeCaseNamingStrategy))]
    public enum PartSeen
    {
        Visible,
        NotVisible,
        // Only of an eye that has to be there but can't be made out, as in a silhouette
        NotSure
    }

    // With the middle of it where the user clicked, in the upright picture's pixels
    public sealed record PartPlace(PartSeen Seen, int? X = null, int? Y = null)
    {
        [JsonIgnore]
        public bool IsWhole => (X != null) == (Seen == PartSeen.Visible) && (Y != null) == (Seen == PartSeen.Visible);
    }

    // What the user says about a photo to check the AI model with, before seeing what the model finds. One without an answer yet is null, and with none
    // at all they were taken back. The head and the eye are of the animal the photo should be judged by, and the sharpness is the eye's, or the head's if
    // the eye can't be seen. Of a photo without an animal that's the only answer.
    public sealed record CheckingAnswers(string Sample, PartPlace? Head, PartPlace? Eye, SharpnessAnswer? Sharpness, bool? HasOtherAnimals, WithoutAnimalAnswer? WithoutAnimal, DateTime Given)
    {
        // Changed after all were given, so after the user had seen what the model found
        public bool ChangedLater { get; init; }

        private bool IsWithoutAnswersOnAnAnimal => Head == null && Eye == null && Sharpness == null && HasOtherAnimals == null;

        private bool HasAPlace => Head?.Seen == PartSeen.Visible || Eye?.Seen == PartSeen.Visible;

        [JsonIgnore]
        public bool IsTakenBack => IsWithoutAnswersOnAnAnimal && WithoutAnimal == null;

        // Nothing is left to ask
        [JsonIgnore]
        public bool AreAllGiven => WithoutAnimal != null || Head != null && Eye != null && HasOtherAnimals != null && (Sharpness != null || !HasAPlace);

        // In the order they're asked, each only with the ones before it. A head that can't be seen has no eye that can be.
        [JsonIgnore]
        public bool AreWhole => (WithoutAnimal == null || IsWithoutAnswersOnAnAnimal) && Head?.IsWhole != false && Head?.Seen != PartSeen.NotSure && Eye?.IsWhole != false
            && (Eye == null || Head != null) && (Head?.Seen != PartSeen.NotVisible || Eye?.Seen is null or PartSeen.NotVisible)
            && (Sharpness == null || Eye != null && HasAPlace) && (HasOtherAnimals == null || Eye != null && (Sharpness != null || !HasAPlace));

        // In place of the ones before
        internal CheckingAnswers After(CheckingAnswers? before) => this with { ChangedLater = before is { AreAllGiven: true } or { ChangedLater: true } };
    }
}
