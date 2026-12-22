using System.Security.Cryptography;
using System.Text;
using FDR.Tools.Library;

namespace FDR.Tuning
{
    // About one shooting day in four is kept for checking only: what's learned is tried on photos of a day it never saw, as the
    // photos of one day are alike. The day itself tells, so it stays so whatever is added, except the days of the samples from
    // before the tool: the AI model was learned from those.
    internal sealed class CheckingDays
    {
        private readonly HashSet<DateOnly> before;

        public CheckingDays(Samples samples)
        {
            before = samples.Photos.Values.Where(photo => photo.Category != null).Select(photo => photo.Day).OfType<DateOnly>().Concat(samples.LearnedShots.Select(shot => shot.Day)).ToHashSet();
        }

        public bool IsForChecking(SamplePhoto photo) => photo.Day is { } day && !before.Contains(day) && IsOneInFour(day);

        internal static bool IsOneInFour(DateOnly day) => SHA256.HashData(Encoding.ASCII.GetBytes(day.ToString("O", System.Globalization.CultureInfo.InvariantCulture)))[0] % 4 == 0;
    }

    public sealed record SampleCount(string Value, int ForLearning, int ForChecking)
    {
        public int All => ForLearning + ForChecking;
    }

    // The samples whose category the user gave, by what they show and by each property on its own, to see what's missing
    public sealed record SampleCounts(IReadOnlyList<SampleCount> Categories, IReadOnlyList<(string Property, IReadOnlyList<SampleCount> Counts)> Properties, int NotChecked, int Skipped, int SkippedWithCopy)
    {
        public static SampleCounts Of(Samples samples)
        {
            ArgumentNullException.ThrowIfNull(samples);
            var days = new CheckingDays(samples);
            var checkedOnes = samples.Photos.Values.Where(photo => photo.Copy != null && samples.Categories.ContainsKey(photo.Id) && !samples.IsSkipped(photo.Id)).Select(photo => (Photo: photo, IsForChecking: days.IsForChecking(photo))).ToList();

            SampleCount CountOf(string value, IReadOnlyCollection<(SamplePhoto Photo, bool IsForChecking)> photos)
            {
                var forChecking = photos.Count(photo => photo.IsForChecking);
                return new SampleCount(value, photos.Count - forChecking, forChecking);
            }
            (string, IReadOnlyList<SampleCount>) By(string property, Func<SamplePhoto, string> valueOf) =>
                (property, checkedOnes.GroupBy(photo => valueOf(photo.Photo)).Select(group => CountOf(group.Key, group.ToList())).OrderByDescending(count => count.All).ThenBy(count => count.Value, StringComparer.Ordinal).ToList());

            return new SampleCounts(
                Enum.GetValues<CategoryAnswer>().Where(category => category != CategoryAnswer.Skip).Select(category => CountOf(category.GetDisplayName(), checkedOnes.Where(photo => samples.Categories[photo.Photo.Id] == category).ToList())).ToList(),
                [
                    By(LibraryProperty.Camera.GetDisplayName(), photo => photo.Camera ?? LibraryStatistics.NotGiven),
                    By(LibraryProperty.Orientation.GetDisplayName(), photo => LibraryStatistics.OrientationOf(photo.Data?.Width, photo.Data?.Height, photo.Data?.Orientation)),
                    By(LibraryProperty.PictureSize.GetDisplayName(), photo => LibraryStatistics.PictureSizeOf(photo.Data?.Width, photo.Data?.Height)),
                    By("What the camera tracked", photo => photo.Data?.Tracked ?? "Not recorded")
                ],
                samples.Photos.Values.Count(photo => IsToCheck(samples, photo)),
                samples.Photos.Keys.Count(samples.IsSkipped),
                samples.Photos.Values.Count(photo => photo.Copy != null && samples.IsSkipped(photo.Id)));
        }

        // Taken over from before the tool, and still to be seen by the user; one whose photo was gone by then can't be shown
        internal static bool IsToCheck(Samples samples, SamplePhoto photo) => photo.Copy != null && !samples.Categories.ContainsKey(photo.Id);
    }
}
