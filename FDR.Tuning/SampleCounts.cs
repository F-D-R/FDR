using FDR.Tools.Library;

namespace FDR.Tuning
{
    // How many samples, and of how many shooting days: the photos of one day are much alike
    public sealed record SampleCount(int Samples, int Days)
    {
        internal static SampleCount Of(IReadOnlyCollection<SamplePhoto> photos) => new(photos.Count, photos.Select(photo => photo.Day).OfType<DateOnly>().Distinct().Count());
    }

    // A camera's samples of a category, by how the picture is held
    public sealed record CameraCount(SampleCount Lying, SampleCount Standing);

    // Null is all the categories together. All has the ones whose picture size isn't known too, which no camera's numbers have.
    public sealed record CategoryCount(CategoryAnswer? Category, IReadOnlyList<CameraCount> Cameras, SampleCount All);

    // The samples whose category the user gave, by what they show, the camera and how the picture is held, to see what's missing
    public sealed record SampleCounts(IReadOnlyList<string> Cameras, bool HasOtherCameras, IReadOnlyList<CategoryCount> Categories, CategoryCount All, int WithoutSize, int WithoutRaw, IReadOnlyList<(string Value, SampleCount Count)> Tracked, int NotChecked, int Skipped, int SkippedWithCopy)
    {
        // The ones with the most samples have numbers of their own, the rest are together
        internal const int MostCameras = 5;

        // The day of the user's first photo with each, which stays even if that day's photos are deleted
        public static readonly IReadOnlyDictionary<string, DateOnly> FirstPhotos = new Dictionary<string, DateOnly>()
        {
            ["Canon EOS 10D"] = new(2004, 1, 7),
            ["Canon EOS 40D"] = new(2007, 10, 19),
            ["Canon EOS 6D"] = new(2014, 10, 14),
            ["Canon EOS R5"] = new(2022, 6, 3),
            ["Canon EOS R5m2"] = new(2024, 9, 18)
        };

        // Fewer samples of a kind than this are marked
        public const int Few = 10;

        public static SampleCounts Of(Samples samples)
        {
            ArgumentNullException.ThrowIfNull(samples);
            var withCategory = samples.Photos.Values.Where(photo => photo.Copy != null && samples.Categories.ContainsKey(photo.Id) && !samples.IsSkipped(photo.Id)).ToList();
            // A JPG alone isn't offered any more: it was cut or put together, or it's a scan. A RAW whose JPG is gone by now is still good.
            var photos = withCategory.Where(photo => photo.IsRaw).ToList();
            // In the order they were first used
            var cameras = photos.Where(photo => photo.Camera != null).GroupBy(photo => photo.Camera!).OrderByDescending(camera => camera.Count()).ThenBy(camera => camera.Key, StringComparer.Ordinal).Take(MostCameras)
                .OrderBy(camera => camera.Min(photo => photo.Day) ?? DateOnly.MaxValue).ThenBy(camera => camera.Key, StringComparer.Ordinal).Select(camera => camera.Key).ToList();
            var hasOthers = photos.Any(photo => photo.Camera == null || !cameras.Contains(photo.Camera));

            CategoryCount CountOf(CategoryAnswer? category)
            {
                var ofCategory = photos.Where(photo => category == null || samples.Categories[photo.Id] == category).ToList();
                CameraCount OfCamera(Func<SamplePhoto, bool> isOfCamera)
                {
                    var byStanding = ofCategory.Where(isOfCamera).ToLookup(IsStanding);
                    return new CameraCount(SampleCount.Of(byStanding[false].ToList()), SampleCount.Of(byStanding[true].ToList()));
                }
                var ofCameras = cameras.Select(camera => OfCamera(photo => photo.Camera == camera));
                if (hasOthers) ofCameras = ofCameras.Append(OfCamera(photo => photo.Camera == null || !cameras.Contains(photo.Camera)));
                return new CategoryCount(category, ofCameras.ToList(), SampleCount.Of(ofCategory));
            }

            return new SampleCounts(
                cameras,
                hasOthers,
                Enum.GetValues<CategoryAnswer>().Where(category => category != CategoryAnswer.Skip).Select(category => CountOf(category)).ToList(),
                CountOf(null),
                photos.Count(photo => IsStanding(photo) == null),
                withCategory.Count - photos.Count,
                photos.GroupBy(photo => photo.Data?.Tracked ?? "Not recorded").Select(tracked => (tracked.Key, SampleCount.Of(tracked.ToList()))).OrderByDescending(tracked => tracked.Item2.Samples).ThenBy(tracked => tracked.Key, StringComparer.Ordinal).ToList(),
                samples.Photos.Values.Count(photo => IsToCheck(samples, photo)),
                samples.Photos.Keys.Count(samples.IsSkipped),
                samples.Photos.Values.Count(photo => photo.Copy != null && samples.IsSkipped(photo.Id)));
        }

        // Taken over from before the tool, and still to be seen by the user; one whose photo was gone by then can't be shown
        internal static bool IsToCheck(Samples samples, SamplePhoto photo) => photo.Copy != null && !samples.Categories.ContainsKey(photo.Id);

        // With an answer, and a copy to show. A JPG alone isn't used any more, so it's only here to be taken back when it was skipped.
        internal static bool IsAnswered(Samples samples, SamplePhoto photo) =>
            photo.Copy != null && samples.Categories.TryGetValue(photo.Id, out var category) && (photo.IsRaw || category == CategoryAnswer.Skip);

        private static bool? IsStanding(SamplePhoto photo) => LibraryPhoto.IsPortraitOf(photo.Data?.Width, photo.Data?.Height, photo.Data?.Orientation);
    }
}
