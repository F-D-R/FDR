namespace FDR.Tuning
{
    // Where the eye is that the user judged before the tool, found again by the picture shown then. The places are in the upright picture's pixels.
    public sealed record EarlierEye(string Sample, int X, int Y);

    // How sharp the user finds the eye shown at that place
    public sealed record EyeSharpness(string Sample, int X, int Y, SharpnessAnswer Sharpness, DateTime Given)
    {
        // The lines from before the rounds don't tell it
        public int Round { get; init; } = 1;
    }

    // The sharpness is the word that counts of the ones of all rounds, null as long as it isn't judged
    public sealed record EyeToJudge(SamplePhoto Photo, int X, int Y, SharpnessAnswer? Sharpness)
    {
        // By the rounds
        public IReadOnlyList<EyeSharpness> Words { get; init; } = [];

        // Null as long as the user hasn't said anything about it
        public EyeSize? Size { get; init; }

        // The word is a level
        public bool IsJudged => Sharpness is not (null or SharpnessAnswer.CantJudge);

        // The one the user clicked on the page Questions, the first of two, else the one of before the tool. An eye clicked elsewhere since is another one,
        // so it's to be judged and marked again. In the order of the photos' identities, which come from their pictures, so the kinds and the days are mixed.
        internal static IReadOnlyList<EyeToJudge> AllOf(Samples samples)
        {
            ArgumentNullException.ThrowIfNull(samples);
            return samples.Answers.Values.Select(answers => answers.Sample).Union(samples.EarlierEyes.Keys).Order(StringComparer.Ordinal).Select(sample => Of(samples, sample)).OfType<EyeToJudge>().ToList();
        }

        internal static EyeToJudge? Of(Samples samples, string sample)
        {
            if (samples.Photos.GetValueOrDefault(sample) is not { } photo || !samples.IsUsed(photo)) return null;
            var clicked = samples.Answers.GetValueOrDefault(sample)?.Eye;
            var earlier = samples.EarlierEyes.GetValueOrDefault(sample);
            if ((clicked?.X ?? earlier?.X) is not { } x || (clicked?.Y ?? earlier?.Y) is not { } y) return null;
            var words = samples.EyeSharpness.GetValueOrDefault(sample)?.Values.Where(word => word.X == x && word.Y == y).ToList() ?? [];
            return new EyeToJudge(photo, x, y, SharpnessRounds.WordOf(words))
            {
                Words = words,
                Size = samples.EyeSizes.GetValueOrDefault(sample) is { } size && size.X == x && size.Y == y ? size : null
            };
        }
    }
}
