using System.ComponentModel.DataAnnotations;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;

namespace FDR.Tuning
{
    // How what the AI model found is, by the user's answers
    [JsonConverter(typeof(StringEnumConverter), typeof(SnakeCaseNamingStrategy))]
    public enum FoundResult
    {
        Right,
        Wrong,
        // On another animal than the one the photo should be judged by, or on a reflection
        [Display(Name = "Wrong animal")]
        WrongAnimal,
        // There's a head, but none was clear for the model, so Measure wouldn't use it
        [Display(Name = "Not found")]
        NotFound,
        // There are other animals, but the model saw none of them
        Missed,
        // What the model saw as other animals isn't one, or only a very blurred one
        [Display(Name = "Seen without need")]
        SeenWithoutNeed
    }

    // The user's own word on what the model found, where the answers tell it wrong, or can't, as for the wrong animal. A part without one is null. It only
    // counts while the model finds the same places: the head and the eye, or the boxes it took for other animals, which are kept with the word on those.
    public sealed record FoundCorrection(string Sample, FoundByModel Found, FoundResult? Head, FoundResult? Eye, DateTime Given)
    {
        public FoundResult? Others { get; init; }

        public IReadOnlyList<FoundBox>? OtherBoxes { get; init; }

        internal bool IsOf(FoundByModel found) => (Found.Head.X, Found.Head.Y) == (found.Head.X, found.Head.Y) && Found.Eyes.FirstOrDefault() == found.Eyes.FirstOrDefault();

        internal bool IsOf(IReadOnlyList<FoundBox> others) => OtherBoxes?.SequenceEqual(others) == true;

        // With the ones before on the other parts
        internal FoundCorrection After(FoundCorrection? before)
        {
            var all = before?.IsOf(Found) == true ? this with { Head = Head ?? before.Head, Eye = Eye ?? before.Eye } : this;
            return Others == null ? all with { Others = before?.Others, OtherBoxes = before?.OtherBoxes } : all;
        }
    }

    // What the model found in a photo beside the user's answers on it. The head is null if it can't be told which animal's it should be, the eye if there's
    // nothing to compare it with, and the others if there's no animal. About tells in words what can't be corrected.
    public sealed record FoundComparison(FoundResult? Head, FoundResult? Eye, FoundResult? Others, bool CanCorrectHead, bool CanCorrectEye, bool CanCorrectOthers, IReadOnlyList<string> About)
    {
        // At the user's first right eyes the middle was at most this part of the head's size from the measured square
        private const double FromTheSquare = 0.15;

        // What's wrong about the others, which is both if the model only saw something else than the real ones. Empty where they aren't compared.
        internal IReadOnlyList<FoundResult> OthersInDetail { get; private init; } = [];

        // Null without anything found, or while answers are missing
        internal static FoundComparison? Of(CheckingAnswers answers, PhotoFindings findings, FoundCorrection? correction) => Of(answers, findings.Found, findings.Measured, findings.Others, correction);

        internal static FoundComparison? Of(CheckingAnswers answers, KeptFindings findings, FoundCorrection? correction) => Of(answers, findings.Found, findings.Measured, findings.Others, correction);

        private static FoundComparison? Of(CheckingAnswers answers, FoundByModel? found, FoundBox? measured, IReadOnlyList<FoundBox> otherBoxes, FoundCorrection? correction)
        {
            if (found == null || measured == null || !answers.AreAllGiven) return null;
            var ofThePlaces = correction?.IsOf(found) == true ? correction : null;
            var canCorrectHead = answers.Head?.Seen == PartSeen.Visible && found.Head.IsClear;
            FoundResult? head = answers.CantTellWhich ? null : canCorrectHead && ofThePlaces?.Head is { } correctedHead ? correctedHead : HeadOf(answers.Head, found.Head);
            // The eye of another animal says nothing about finding this one's
            var canCorrectEye = answers.Eye?.Seen == PartSeen.Visible && head != FoundResult.WrongAnimal;
            FoundResult? eye = !canCorrectEye ? null : ofThePlaces?.Eye ?? (IsAtTheEye(answers.Eye!, found, measured) || answers.OtherEye is { } other && IsAtTheEye(other, found, measured) ? FoundResult.Right : FoundResult.Wrong);
            // That both say there are some doesn't tell whether the model means the real ones, or only a reflection
            var canCorrectOthers = answers.AreOthersThere == true && found.OthersSeen && otherBoxes.Count > 0;
            FoundResult? others = answers.AreOthersThere is not { } hasOthers ? null : hasOthers != found.OthersSeen ? FoundResult.Wrong
                : canCorrectOthers && correction?.IsOf(otherBoxes) == true ? correction.Others : FoundResult.Right;
            return new FoundComparison(head, eye, others, canCorrectHead, canCorrectEye, canCorrectOthers, TextsOf(answers, found, head, canCorrectHead, canCorrectOthers ? null : others).ToList()) { OthersInDetail = DetailsOf(others, answers.AreOthersThere == true, found.OthersSeen).ToList() };
        }

        private static IEnumerable<FoundResult> DetailsOf(FoundResult? others, bool areThere, bool areSeen)
        {
            if (others == FoundResult.Right) yield return FoundResult.Right;
            if (others != FoundResult.Wrong) yield break;
            if (areThere) yield return FoundResult.Missed;
            if (areSeen) yield return FoundResult.SeenWithoutNeed;
        }

        // The circle that's drawn has the head's area
        private static FoundResult HeadOf(PartPlace? given, FoundHead found) => given?.Seen != PartSeen.Visible ? found.IsClear ? FoundResult.Wrong : FoundResult.Right
            : !found.IsClear ? FoundResult.NotFound : Distance(given, found.X, found.Y) <= found.Size / Math.Sqrt(Math.PI) ? FoundResult.Right : FoundResult.Wrong;

        // Whether the edge of the eye can be in the square that's measured
        private static bool IsAtTheEye(PartPlace given, FoundByModel found, FoundBox measured) =>
            found.Eyes is [var eye, ..] && Distance(given, eye.X, eye.Y) <= measured.Width / 2 + FromTheSquare * found.Head.Size;

        private static double Distance(PartPlace given, double x, double y) => Math.Sqrt(Math.Pow(given.X!.Value - x, 2) + Math.Pow(given.Y!.Value - y, 2));

        private static IEnumerable<string> TextsOf(CheckingAnswers answers, FoundByModel found, FoundResult? head, bool canCorrectHead, FoundResult? others)
        {
            if (head == null) yield return "Head and eye: not compared, as you can't tell which animal counts";
            else if (!canCorrectHead) yield return $"Head: {(answers.Head?.Seen == PartSeen.Visible ? "it isn't clear for the model" : head == FoundResult.Right ? "right, there's no clear one for the model" : "wrong, there's a clear one for the model")}";
            if (others is { } result) yield return $"Other animals: {(result == FoundResult.Right ? "right" : found.OthersSeen ? "wrong, the model saw some" : "wrong, the model saw none")}";
        }
    }
}
