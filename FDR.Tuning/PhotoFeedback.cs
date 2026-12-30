using System.ComponentModel.DataAnnotations;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;

namespace FDR.Tuning
{
    // What the user says about the head or the eye that the AI model found
    [JsonConverter(typeof(StringEnumConverter), typeof(SnakeCaseNamingStrategy))]
    public enum PartAnswer
    {
        Right,
        Wrong,
        [Display(Name = "Not visible")]
        NotVisible,
        // Only of an eye that has to be there but can't be made out, as in a silhouette, so the place found may be right: nothing to learn from
        [Display(Name = "Not sure")]
        NotSure,
        // Found on another animal than the one the photo is judged by, whose head and eye the user clicks: a mistake of choosing the animal, not of
        // finding its head or its eye
        [Display(Name = "Wrong animal")]
        WrongAnimal
    }

    // With the middle of it where the user clicked, in the upright picture's pixels, which stays true for a later version of the model. A wrong one is
    // without it if the user can't tell where it is. A right one only has to be near enough, so it has it only if the user clicked it too.
    public sealed record PartFeedback(PartAnswer Answer, int? X = null, int? Y = null)
    {
        [JsonIgnore]
        public bool IsWhole => (X == null) == (Y == null) && Answer switch { PartAnswer.Right or PartAnswer.Wrong => true, PartAnswer.WrongAnimal => X != null, _ => X == null };
    }

    // What a photo without an animal shows
    [JsonConverter(typeof(StringEnumConverter), typeof(SnakeCaseNamingStrategy))]
    public enum WithoutAnimalAnswer
    {
        Person,
        Neither
    }

    // What the user says about what the AI model found in a photo, which is kept too. A part without an answer is null, and with none at all the
    // feedback was taken back. Of a photo without an animal that's the only answer.
    public sealed record PhotoFeedback(string Sample, PartFeedback? Head, PartFeedback? Eye, bool? HasOtherAnimals, WithoutAnimalAnswer? WithoutAnimal, FoundByModel Found, DateTime Given)
    {
        private bool IsWithoutAnswersOnAnAnimal => Head == null && Eye == null && HasOtherAnimals == null;

        [JsonIgnore]
        public bool IsTakenBack => IsWithoutAnswersOnAnAnimal && WithoutAnimal == null;

        [JsonIgnore]
        public bool IsWhole => Head?.IsWhole != false && Head?.Answer != PartAnswer.NotSure && Eye?.IsWhole != false && IsOnOneAnimal && (WithoutAnimal == null || IsWithoutAnswersOnAnAnimal);

        // Both answers are on the animal the model found, or on the right one
        private bool IsOnOneAnimal => Head?.Answer == PartAnswer.WrongAnimal ? Eye?.Answer is not (PartAnswer.Right or PartAnswer.Wrong) : Eye?.Answer != PartAnswer.WrongAnimal;

        // The first ones have the place the model found at "Right", as if the user had clicked it
        internal PhotoFeedback WithoutPlacesFound()
        {
            static PartFeedback? Without(PartFeedback? part, double x, double y) =>
                part is { Answer: PartAnswer.Right } && part.X == RoundedAsThen(x) && part.Y == RoundedAsThen(y) ? new PartFeedback(PartAnswer.Right) : part;
            static int RoundedAsThen(double place) => (int)Math.Round(place, MidpointRounding.AwayFromZero);

            return this with { Head = Without(Head, Found.Head.X, Found.Head.Y), Eye = Found.Eyes is [var eye, ..] ? Without(Eye, eye.X, eye.Y) : Eye };
        }
    }
}
