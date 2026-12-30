namespace FDR.Tuning
{
    // Which group the samples are in, and the photos of the library there could be more of
    internal sealed class SampleGroups
    {
        private readonly Samples samples;
        private readonly PhotoLibrary library;
        private readonly CheckingSet checking;

        public SampleGroups(Samples samples, PhotoLibrary library)
        {
            this.samples = samples;
            this.library = library;
            checking = new CheckingSet(samples);
        }

        // By its picture's keywords, and only where they say nothing, or the photo is gone, by the user's answer in the tool, or by what it was taken for.
        // Null if nothing tells it.
        public PhotoGroup? Of(SamplePhoto photo) =>
            library.Find(photo)?.Photo.Group ?? (samples.Categories.TryGetValue(photo.Id, out var answer) ? PhotoGroups.Of(answer) : null) ?? photo.Group;

        public bool CanLearnFrom(SamplePhoto photo) => checking.CanLearnFrom(photo.Day, photo.Taken);

        // To learn from, with a group, a RAW and a JPG, and no sample yet, nor one that was taken out. A RAW alone is mostly one whose JPG the user deleted while
        // culling.
        public IEnumerable<LibraryCandidate> FindMore()
        {
            var known = samples.Photos.Values.Select(library.Find).OfType<LibraryCandidate>().ToHashSet(ReferenceEqualityComparer.Instance);
            return library.Photos.Where(photo => photo.Photo.Group != null && photo.Photo.Jpg != null && photo.Photo.Error == null && !known.Contains(photo) && checking.CanLearnFrom(photo.Day, photo.Photo.Taken));
        }
    }

    // The samples of a number on the Samples page; null is any. The orientation is one of LibraryStatistics.
    public sealed record SampleChoice(PhotoGroup? Group, string? Camera, string? Orientation)
    {
        // The ones taken last first, then the newest day, each in the order it was taken
        internal IReadOnlyList<SamplePhoto> Of(Samples samples, SampleGroups groups) => InOrder(samples.Photos.Values.Where(photo => samples.IsUsed(photo) && groups.CanLearnFrom(photo)
            && (Camera == null || photo.Camera == Camera) && (Orientation == null || photo.Orientation == Orientation)
            && groups.Of(photo) is { } group && (Group == null || group == Group)));

        internal IReadOnlyList<LibraryCandidate> MoreOf(SampleGroups groups) => groups.FindMore().Where(photo =>
            (Camera == null || photo.Photo.Camera == Camera) && (Orientation == null || photo.Photo.ShownAs == Orientation) && (Group == null || photo.Photo.Group == Group)).ToList();

        internal static IReadOnlyList<SamplePhoto> TakenOutOf(Samples samples) => InOrder(samples.Photos.Values.Where(photo => photo.Copy != null && samples.IsSkipped(photo.Id)));

        private static List<SamplePhoto> InOrder(IEnumerable<SamplePhoto> photos) =>
            photos.OrderByDescending(photo => photo.Added).ThenByDescending(photo => photo.Day ?? DateOnly.MinValue).ThenBy(photo => photo.Taken).ThenBy(photo => photo.Name, StringComparer.Ordinal).ThenBy(photo => photo.Id, StringComparer.Ordinal).ToList();
    }
}
