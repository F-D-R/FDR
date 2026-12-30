namespace FDR.Tuning
{
    // A sample to check the AI model with
    public sealed record CheckingPhoto(string Sample, DateTime Chosen);

    // The samples that tell how often the AI model is right, so nothing is learned from them or from the photos taken close to them
    internal sealed class CheckingSet
    {
        private readonly HashSet<DateOnly> days;
        private readonly SortedSet<DateTime> times;

        public CheckingSet(Samples samples)
        {
            Photos = samples.Checking.Keys.Select(sample => samples.Photos.GetValueOrDefault(sample)).OfType<SamplePhoto>().Where(samples.IsUsed).OrderByDescending(photo => photo.Taken).ThenBy(photo => photo.Id, StringComparer.Ordinal).ToList();
            days = Photos.Select(photo => photo.Day).OfType<DateOnly>().ToHashSet();
            times = new SortedSet<DateTime>(Photos.Select(photo => photo.Taken).OfType<DateTime>());
        }

        // The newest first
        public IReadOnlyList<SamplePhoto> Photos { get; }

        // Without its time a photo may be close to any of its day
        public bool CanLearnFrom(DateOnly? day, DateTime? taken) => taken == null ? day is not { } ofDay || !days.Contains(ofDay) : !IsCloseToOne(times, taken.Value);

        // Not one that was taken out, or that the user has already seen with what the model finds
        internal static bool CanTake(Samples samples, string sample) => !samples.IsSkipped(sample) && !samples.Feedback.ContainsKey(sample) && !samples.Checking.ContainsKey(sample);

        // A copy, to choose more
        public SortedSet<DateTime> TimesToKeepAwayFrom() => new(times);

        internal static bool IsCloseToOne(SortedSet<DateTime> times, DateTime taken) =>
            times.GetViewBetween(taken - AnimalKinds.Between + TimeSpan.FromTicks(1), taken + AnimalKinds.Between - TimeSpan.FromTicks(1)).Count > 0;
    }
}
