using FDR.Tools.Library;

namespace FDR.Tuning
{
    // A picture of the library with its RAW, whose own picture the found places fit, not its JPG, which may be cropped
    public sealed record PhotoToLookAt(string Name, DateTime? Taken, PhotoFile Raw);

    // The pictures the AI model can look at: it starts from where the camera focused, which is only read from some cameras' RAWs
    internal static class PhotosToLookAt
    {
        // Their names, and the models as the library has them
        public static IReadOnlyList<(string Name, string Model)> Cameras { get; } = AutofocusReaders.All.SelectMany(reader => reader.Cameras).Select(camera => (camera.Name, camera.Model)).ToList();

        public static IReadOnlyList<string> CameraNames { get; } = Cameras.Select(camera => camera.Name).ToList();

        private static readonly HashSet<string> Models = Cameras.Select(camera => camera.Model).ToHashSet(StringComparer.OrdinalIgnoreCase);

        public static bool IsOfItsCameras(string? camera) => camera != null && Models.Contains(camera);

        // Without the pictures of these names
        public static LibraryPictures Among(LibraryPictures pictures, IReadOnlySet<string> without) =>
            new(pictures.All.Where(picture => IsOfItsCameras(picture.Camera) && !without.Contains(picture.ID) && picture.FileTypes?.Contains("RAW", StringComparison.Ordinal) == true).ToList(), []) { Roots = pictures.Roots };

        // The feedback on the library's photos, by their picture. The last one counts if two of its RAWs have some.
        public static IReadOnlyDictionary<string, PhotoFeedback> FeedbackOf(Samples samples, PhotoLibrary library) =>
            samples.Feedback.Values.OrderBy(feedback => feedback.Given).Select(feedback => (Picture: samples.Photos.TryGetValue(feedback.Sample, out var sample) ? library.Find(sample)?.Photo.PictureID : null, Feedback: feedback))
                .Where(one => one.Picture != null).GroupBy(one => one.Picture!, one => one.Feedback).ToDictionary(picture => picture.Key, picture => picture.Last());

        // The pictures to check the model with, which the user mustn't see with what it finds before answering about them
        public static IReadOnlySet<string> ForCheckingOf(Samples samples, PhotoLibrary library) =>
            new CheckingSet(samples).Photos.Select(sample => library.Find(sample)?.Photo.PictureID).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);

        // In the order of the names, without the ones that have no RAW any more
        public static IReadOnlyList<PhotoToLookAt> Read(string libraryPath, IReadOnlyList<string> pictureIDs) => LibraryDatabase.ReadAsItIs(libraryPath, database =>
        {
            var photos = new List<PhotoToLookAt>();
            database.InTransaction(() =>
            {
                var roots = database.Roots().ToDictionary(root => root.ID, root => root.Path);
                foreach (var id in pictureIDs)
                    if (LibraryContent.BestFirst(database.FilesOf(id).Where(file => file.MissingSince == null && RawContent.CanRead(file.Name))).FirstOrDefault() is { } raw)
                        photos.Add(new PhotoToLookAt(id, database.Picture(id)?.Info.Captured, PhotoFile.Of(raw, roots[raw.RootID])));
            }, true);
            return photos;
        }) ?? [];
    }
}
