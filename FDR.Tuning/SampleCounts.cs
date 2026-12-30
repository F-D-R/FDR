using FDR.Tools.Library;

namespace FDR.Tuning
{
    // How many samples, and of how many shooting days: the photos of one day are much alike
    public sealed record SampleCount(int Samples, int Days)
    {
        // Fewer of a kind than this are marked
        public const int Few = 10;

        // How many more photos of the kind the library has
        public int More { get; init; }

        public bool IsFew => Samples < Few;

        // Even with all the library has
        public bool IsFewWithMore => Samples + More < Few;

        internal static SampleCount Of(IReadOnlyCollection<SamplePhoto> photos) => new(photos.Count, photos.Select(photo => photo.Day).OfType<DateOnly>().Distinct().Count());
    }

    // A camera's samples of a group, by how the picture is held
    public sealed record CameraCount(SampleCount Lying, SampleCount Standing);

    // Null is all the groups together. All has the ones whose picture size isn't known too, which no camera's numbers have.
    public sealed record GroupCount(PhotoGroup? Group, IReadOnlyList<CameraCount> Cameras, SampleCount All);

    // The samples to learn from by their group, the camera and how the picture is held, to see what's missing
    public sealed record SampleCounts(IReadOnlyList<string> Cameras, bool HasOtherCameras, IReadOnlyList<GroupCount> Groups, GroupCount All, int WithoutSize, int WithoutRaw, int WithoutGroup, int NotToLearnFrom, IReadOnlyList<(string Value, SampleCount Count)> Tracked, int TakenOut)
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

        internal static SampleCounts Of(Samples samples, PhotoLibrary library)
        {
            ArgumentNullException.ThrowIfNull(samples);
            var groups = new SampleGroups(samples, library);
            var all = samples.Photos.Values.Where(samples.IsUsed).ToLookup(groups.CanLearnFrom);
            var used = all[true].Select(photo => (Photo: photo, Group: groups.Of(photo))).ToList();
            var photos = used.Where(one => one.Group != null).ToList();
            var others = groups.FindMore().ToList();
            // In the order they were first used. With samples of fewer cameras, or none yet, the library's fill the rest.
            var cameras = photos.Select(one => (one.Photo.Camera, one.Photo.Day, IsSample: true)).Concat(others.Select(photo => (photo.Photo.Camera, photo.Day, IsSample: false))).Where(one => one.Camera != null).GroupBy(one => one.Camera!)
                .OrderByDescending(camera => camera.Count(one => one.IsSample)).ThenByDescending(camera => camera.Count()).ThenBy(camera => camera.Key, StringComparer.Ordinal).Take(MostCameras)
                .OrderBy(camera => camera.Min(one => one.Day) ?? DateOnly.MaxValue).ThenBy(camera => camera.Key, StringComparer.Ordinal).Select(camera => camera.Key).ToList();
            string? ColumnOf(string? camera) => camera != null && cameras.Contains(camera) ? camera : null;
            var hasOthers = photos.Any(one => ColumnOf(one.Photo.Camera) == null);
            var more = others.GroupBy(photo => (photo.Photo.Group, Camera: ColumnOf(photo.Photo.Camera), photo.Photo.ShownAs)).ToDictionary(kind => kind.Key, kind => kind.Count());

            GroupCount CountOf(PhotoGroup? group)
            {
                var ofGroup = photos.Where(one => group == null || one.Group == group).Select(one => one.Photo).ToList();
                SampleCount OfKind(string? camera, string orientation) => SampleCount.Of(ofGroup.Where(photo => ColumnOf(photo.Camera) == camera && photo.Orientation == orientation).ToList()) with
                {
                    More = more.Where(kind => (group == null || kind.Key.Group == group) && kind.Key.Camera == camera && kind.Key.ShownAs == orientation).Sum(kind => kind.Value)
                };
                var columns = cameras.Select(string? (camera) => camera);
                if (hasOthers) columns = columns.Append(null);
                return new GroupCount(group, columns.Select(camera => new CameraCount(OfKind(camera, LibraryStatistics.Landscape), OfKind(camera, LibraryStatistics.Portrait))).ToList(),
                    SampleCount.Of(ofGroup) with { More = more.Where(kind => group == null || kind.Key.Group == group).Sum(kind => kind.Value) });
            }

            return new SampleCounts(
                cameras,
                hasOthers,
                Enum.GetValues<PhotoGroup>().Select(group => CountOf(group)).ToList(),
                CountOf(null),
                photos.Count(one => one.Photo.Orientation == LibraryStatistics.NotGiven),
                samples.Photos.Values.Count(photo => photo.Copy != null && !photo.IsRaw && !samples.IsSkipped(photo.Id)),
                used.Count - photos.Count,
                all[false].Count(photo => !samples.Checking.ContainsKey(photo.Id)),
                photos.GroupBy(one => one.Photo.Data?.Tracked ?? "Not recorded").Select(tracked => (tracked.Key, SampleCount.Of(tracked.Select(one => one.Photo).ToList()))).OrderByDescending(tracked => tracked.Item2.Samples).ThenBy(tracked => tracked.Key, StringComparer.Ordinal).ToList(),
                SampleChoice.TakenOutOf(samples).Count);
        }
    }
}
