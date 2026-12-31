using System.Security.Cryptography;
using System.Text;

namespace FDR.Tuning
{
    // The user started it
    public sealed record SharpnessRound(int Number, DateTime Started);

    // The user judges the same eyes in several rounds without seeing what they said before, as an eye between two words often gets the other one the next
    // time. The word in the middle counts.
    internal static class SharpnessRounds
    {
        // Null without a word. Of two in the middle it's the later one, until another round decides.
        public static SharpnessAnswer? WordOf(IEnumerable<EyeSharpness> words) => MiddleOf(words).MaxBy(word => word.Round)?.Sharpness;

        // With two words the same a third one changes nothing
        public static bool IsSettled(IReadOnlyCollection<EyeSharpness> words) => words.Count >= 2 && MiddleOf(words).DistinctBy(word => word.Sharpness).Count() == 1;

        public static bool IsAskedIn(int round, IEnumerable<EyeSharpness> words) => !IsSettled(words.Where(word => word.Round < round).ToList());

        // Another order in each round, so an eye isn't known by the ones beside it
        public static string PlaceIn(int round, string sample) => round == 1 ? sample : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{round} {sample}")));

        // "Can't judge" isn't on the scale, so it's in the middle only if it was said as often as all the levels, or more often
        private static List<EyeSharpness> MiddleOf(IEnumerable<EyeSharpness> words)
        {
            var levels = words.Where(word => word.Sharpness != SharpnessAnswer.CantJudge).OrderBy(word => word.Sharpness).ToList();
            var others = words.Where(word => word.Sharpness == SharpnessAnswer.CantJudge).ToList();
            if (others.Count > levels.Count) return others;
            var middle = levels.Skip((levels.Count - 1) / 2).Take(2 - levels.Count % 2);
            return others.Count == levels.Count ? [.. others, .. middle] : middle.ToList();
        }
    }
}
