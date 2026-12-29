using FDR.Tools.Library;
using Size = SixLabors.ImageSharp.Size;

namespace FDR.Tuning
{
    // A photo of the library read for a sample: its identity, what the sample's line has of it, and its copy, by which it can be measured even after
    // the photo is deleted. Of a CR3 that's its small copy, of an older camera's RAW, which has no AF place that's read, its largest picture.
    internal sealed record PreparedPhoto(string Id, PhotoData Data, string CopyName, byte[] Copy)
    {
        public static PreparedPhoto Of(LibraryCandidate candidate, AppConfig configurations)
        {
            var photo = candidate.Photo;
            var path = candidate.PathOnThisComputer(configurations);
            if (RawContent.FormatOf(path) == RawFormat.Cr3)
            {
                var small = SmallCopy.Of(new FileInfo(path));
                var raw = new FileParts(small.Unzip());
                return new PreparedPhoto(small.Id, PhotoData.Of(photo, TrackedOf(raw, RawContent.Read(raw, path, true))), CopyNames.SmallCopyOf(small.Id), small.Zipped);
            }
            using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
            var file = new FileParts(handle, 256 * 1024);
            var content = RawContent.Read(file, path, true);
            var picture = content.ReadLargestJpeg(file, out _, out _, out _);
            if (content.CrwSize is { } size && photo.Jpg != null) photo = photo with { Orientation = PictureTurn.OfCrw(picture, new Size(size.Width, size.Height), configurations.FillInVariables(photo.Jpg), photo.Orientation) };
            var id = SmallCopy.IdOf(picture);
            return new PreparedPhoto(id, PhotoData.Of(photo, TrackedOf(file, content)), CopyNames.PictureOf(id), picture);
        }

        private static string? TrackedOf(FileParts file, RawContent content) =>
            Measuring.ReadPlace(file, content).Place is { } place && place.Tracked != TrackedPart.NotRecorded ? place.Tracked.ToString() : null;
    }

    // The copies' files, by what's kept of a photo
    internal static class CopyNames
    {
        public static string SmallCopyOf(string id) => id + ".cr3" + SmallCopy.Extension;

        // The camera's largest picture, whole
        public static string PictureOf(string id) => id + ".jpg";

        // Upright already: what was kept of the photos without an animal before the groups
        public static bool IsSmallPicture(string name) => name.EndsWith(".small.jpg", StringComparison.Ordinal);
    }
}
