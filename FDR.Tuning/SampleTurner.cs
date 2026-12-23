namespace FDR.Tuning
{
    // Puts the samples right whose photo was offered before the list knew how it's turned
    internal static class SampleTurner
    {
        // The samples turned another way than their photos are in the list
        public static IReadOnlyList<(SamplePhoto Sample, LibraryCandidate Photo)> Find(Samples samples, PhotoLibrary library)
        {
            static string PathOf(string? folder, string name) => $"{folder}/{name}";
            var byPath = samples.Photos.Values.Where(sample => sample.Data != null).ToLookup(sample => PathOf(sample.Folder, sample.Name), PhotoLibrary.FolderComparer);
            return library.Folders.Values.SelectMany(folder => folder.Photos.Where(photo => photo.Error == null).Select(photo => new LibraryCandidate(folder.Folder, photo)))
                .SelectMany(photo => byPath[PathOf(photo.FolderOfFile, photo.FileName)].Where(sample => sample.Data!.Orientation != photo.Photo.Orientation).Select(sample => (sample, photo))).ToList();
        }

        // The small picture is made again from the photo, as it was made upright. False if the file is another photo now.
        public static bool Turn(SampleStore store, SamplePhoto sample, LibraryCandidate photo, string path)
        {
            var prepared = PreparedPhoto.Of(photo, path, null)!;
            if (prepared.Id != sample.Id) return false;
            // An answer given meanwhile can have changed its copy
            var current = store.Load().Photos[sample.Id];
            store.Save(current with { Data = prepared.Data }, current.Copy is { } copy && CopyNames.IsSmallPicture(copy) ? prepared.Picture : null);
            return true;
        }
    }
}
