using FDR.Tools.Library;

namespace FDR.Tuning
{
    // A photo read for the wizard: what a sample's line has of it, its picture to show, and where the photo itself is or was
    internal sealed record PreparedPhoto(string Id, string Name, string? Folder, string? Camera, DateTime? Taken, PhotoData Data, byte[] Picture, string? Path)
    {
        public DateOnly? Day => Taken is { } taken ? DateOnly.FromDateTime(taken) : Folder == null ? null : LibraryFolder.DayOf(Folder);

        // A photo of the library. Null when what the camera tracked isn't as wanted, which is only seen here; without a wish it's
        // read all the same, as the sample keeps it.
        public static PreparedPhoto? Of(LibraryCandidate candidate, string path, bool? isTracked)
        {
            var photo = candidate.Photo;
            string? tracked = null;
            string id;
            byte[] picture;
            if (photo.IsRaw)
            {
                using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
                var file = new FileParts(handle, 256 * 1024);
                var content = RawContent.Read(file, path, true);
                tracked = TrackedOf(file, content);
                if (!Fits(tracked, isTracked)) return null;
                picture = content.ReadLargestJpeg(file, out _, out _, out _);
                id = SmallCopy.IdOf(picture);
            }
            else
            {
                if (!Fits(null, isTracked)) return null;
                picture = File.ReadAllBytes(path);
                id = PhotoPicture.IdOfJpg(picture);
            }
            return new PreparedPhoto(id, candidate.FileName, candidate.FolderOfFile, photo.Camera, photo.Taken, PhotoData.Of(photo, tracked), PhotoPicture.SmallOf(picture, photo.Orientation), path);
        }

        // A sample, from its copy. A small copy has all the photo's data, which the ones taken over from before the tool don't
        // have on their lines.
        public static PreparedPhoto Of(SamplePhoto sample, string copyPath, string? path)
        {
            var data = sample.Data;
            byte[] picture;
            if (copyPath.EndsWith(SmallCopy.Extension, StringComparison.OrdinalIgnoreCase))
            {
                var raw = SmallCopy.Unzip(copyPath);
                var file = new FileParts(raw);
                var content = RawContent.Read(file, sample.Name, true);
                data ??= PhotoData.Of(LibraryReader.ReadWhole(new LibraryPhoto(sample.Name, 0, default, false, null, null, null, null, null, null, null, null, null, null, null), raw), TrackedOf(file, content));
                picture = content.ReadLargestJpeg(file, out _, out _, out _);
            }
            else
                picture = File.ReadAllBytes(copyPath);
            // A small picture is upright already
            var orientation = CopyNames.IsSmallPicture(copyPath) ? 1 : data?.Orientation;
            return new PreparedPhoto(sample.Id, sample.Name, sample.Folder, sample.Camera, sample.Taken, data ?? new PhotoData(null, null, null, null, null, null, null, null, null), PhotoPicture.SmallOf(picture, orientation), path);
        }

        // What's kept of the photo: of an animal what it can be measured by, a RAW's small copy, or without the AF place an older
        // camera's own picture; of anything else the picture shown. An animal's needs the photo itself.
        public (string Name, byte[] Copy) CopyFor(CategoryAnswer answer)
        {
            if (!SampleCategories.IsAnimal(answer)) return (CopyNames.SmallPictureOf(Id), Picture);
            if (Path == null || !File.Exists(Path)) throw new InvalidDataException($"Of an animal more is kept than of the others, for which the photo itself is needed, and {Path ?? Name} isn't there any more.");
            string id;
            (string Name, byte[] Copy) kept;
            switch (RawContent.CanRead(Path) ? RawContent.FormatOf(Path) : null)
            {
                case RawFormat.Cr3:
                    var small = SmallCopy.Of(new FileInfo(Path));
                    (id, kept) = (small.Id, (Id + ".cr3" + SmallCopy.Extension, small.Zipped));
                    break;
                case null:
                    var jpg = File.ReadAllBytes(Path);
                    (id, kept) = (PhotoPicture.IdOfJpg(jpg), (CopyNames.PictureOf(Id), jpg));
                    break;
                default:
                    using (var handle = File.OpenHandle(Path, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess))
                    {
                        var file = new FileParts(handle, 256 * 1024);
                        var largest = RawContent.Read(file, Path, false).ReadLargestJpeg(file, out _, out _, out _);
                        (id, kept) = (SmallCopy.IdOf(largest), (CopyNames.PictureOf(Id), largest));
                    }
                    break;
            }
            return id == Id ? kept : throw new InvalidDataException($"{Path} is another photo now, so it can't be kept.");
        }

        private static string? TrackedOf(FileParts file, RawContent content) =>
            Measuring.ReadPlace(file, content).Place is { } place && place.Tracked != TrackedPart.NotRecorded ? place.Tracked.ToString() : null;

        private static bool Fits(string? tracked, bool? isWanted) => isWanted == null || IsTracked(tracked) == isWanted;

        internal static bool IsTracked(string? tracked) => tracked != null && tracked != nameof(TrackedPart.Nothing);
    }

    // The copies' files, by what's kept of a photo
    internal static class CopyNames
    {
        private const string SmallPictureEnd = ".small.jpg";

        public static string SmallPictureOf(string id) => id + SmallPictureEnd;

        // The camera's largest picture, whole
        public static string PictureOf(string id) => id + ".jpg";

        public static bool IsSmallPicture(string name) => name.EndsWith(SmallPictureEnd, StringComparison.Ordinal);
    }
}
