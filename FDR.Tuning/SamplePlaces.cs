using FDR.Tools.Library;

namespace FDR.Tuning
{
    // Gives the samples whose photo was renamed or moved since its new name and folder
    internal static class SamplePlaces
    {
        private const int ReadsAtATime = 8;

        // How many of them were found. The photos of the same camera and second are read, as only its picture tells a photo for sure.
        public static int Follow(SampleStore store, PhotoLibrary library, AppConfig configurations)
        {
            var found = 0;
            Parallel.ForEach(FindMoved(store.Load(), library), new ParallelOptions() { MaxDegreeOfParallelism = ReadsAtATime }, moved =>
            {
                if (moved.Photos.FirstOrDefault(photo => IdOf(photo, configurations) == moved.Sample.Id) is not { } photo) return;
                // An answer given meanwhile can have changed its copy
                store.Save(store.Load().Photos[moved.Sample.Id] with { Name = photo.FileName, Folder = photo.FolderOfFile }, null);
                Interlocked.Increment(ref found);
            });
            return found;
        }

        // The samples that aren't where they were, with the photos they can be
        internal static IReadOnlyList<(SamplePhoto Sample, IReadOnlyList<LibraryCandidate> Photos)> FindMoved(Samples samples, PhotoLibrary library)
        {
            var moved = new List<SamplePhoto>();
            var inPlace = new HashSet<LibraryCandidate>();
            foreach (var sample in samples.Photos.Values.Where(sample => sample.IsRaw && sample.Taken != null))
            {
                if (library.Find(sample) is { } there) inPlace.Add(there);
                else moved.Add(sample);
            }
            if (moved.Count == 0) return [];
            var others = library.Photos.Where(photo => photo.Photo.Taken != null && !inPlace.Contains(photo)).ToLookup(photo => (photo.Photo.Camera, PhotoLibrary.SecondOf(photo.Photo.Taken!.Value)));
            return moved.Select(sample => (sample, (IReadOnlyList<LibraryCandidate>)others[(sample.Camera, PhotoLibrary.SecondOf(sample.Taken!.Value))].ToList())).Where(one => one.Item2.Count > 0).ToList();
        }

        // Null if it can't be read: then it's looked at again with the library's next change
        private static string? IdOf(LibraryCandidate photo, AppConfig configurations)
        {
            try
            {
                var path = photo.PathOnThisComputer(configurations);
                using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
                var file = new FileParts(handle, 256 * 1024);
                return SmallCopy.IdOf(RawContent.Read(file, path, false).ReadLargestJpeg(file, out _, out _, out _));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                return null;
            }
        }
    }
}
