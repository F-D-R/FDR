using System.IO.Compression;
using System.Security.Cryptography;
using FDR.Tools.Library;

namespace FDR.Tuning
{
    // What's kept of an animal's photo, as culling can delete the photo itself: its RAW with only the raw image data blanked,
    // zipped. It's a RAW still, a tenth of its size or less, so it's measured as the photo is, with the camera's AF records.
    // The id is the photo's own, by its picture, whatever its file and its folder are called.
    public sealed record SmallCopy(string Id, string Camera, DateTime? Taken, byte[] Zipped)
    {
        public const string Extension = ".gz";

        // The RAW is only read, and not its raw image data. One that can't be read is an IOException, an
        // UnauthorizedAccessException or an InvalidDataException.
        public static SmallCopy Of(FileInfo raw)
        {
            ArgumentNullException.ThrowIfNull(raw);
            // The cameras whose AF place is read write these, with all but the raw image data and the timed metadata before the
            // end of the largest JPEG
            if (RawContent.FormatOf(raw.Name) != RawFormat.Cr3) throw new InvalidDataException($"{raw.Name} isn't a CR3, and only a CR3's small copy can be kept.");
            using var handle = File.OpenHandle(raw.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
            var file = new FileParts(handle, 256 * 1024);
            var content = RawContent.Read(file, raw.Name, true);
            var jpeg = content.ReadLargestJpeg(file, out _, out _, out _);
            var area = content.JpegAreas.First(area => area.Length >= jpeg.Length && file.Read(area.Offset, jpeg.Length).SequenceEqual(jpeg));

            var kept = new byte[file.Length];
            var end = area.Offset + area.Length;
            file.Read(0, checked((int)end)).CopyTo(kept);
            foreach (var (offset, length) in content.TimedMetadata) file.Read(offset, checked((int)length)).CopyTo(kept.AsSpan(checked((int)offset)));

            var id = IdOf(jpeg);
            var keptFile = new FileParts(kept);
            if (IdOf(RawContent.Read(keptFile, raw.Name, true).ReadLargestJpeg(keptFile, out _, out _, out _)) != id) throw new InvalidDataException($"{raw.Name} has another structure than expected, so its small copy wouldn't be the same photo.");
            using var zipped = new MemoryStream();
            using (var zip = new GZipStream(zipped, CompressionLevel.Optimal)) zip.Write(kept);
            return new SmallCopy(id, AutofocusReaders.CameraOf(content), TakenOf(content), zipped.ToArray());
        }

        // The picture's SHA-256, as much of it as tells the photos apart
        public static string IdOf(byte[] picture) => Convert.ToHexStringLower(SHA256.HashData(picture).AsSpan(0, 8));

        public byte[] Unzip() => Unzip(new MemoryStream(Zipped));

        public static byte[] Unzip(string copyPath) => Unzip(File.OpenRead(copyPath));

        private static byte[] Unzip(Stream zipped)
        {
            using var zip = new GZipStream(zipped, CompressionMode.Decompress);
            using var raw = new MemoryStream();
            zip.CopyTo(raw);
            return raw.ToArray();
        }

        // The RAW again, as Measuring reads files
        public static void Unzip(string copyPath, string rawPath)
        {
            using var zip = new GZipStream(File.OpenRead(copyPath), CompressionMode.Decompress);
            using var raw = File.Create(rawPath);
            zip.CopyTo(raw);
        }

        private static DateTime? TakenOf(RawContent content) =>
            Measuring.TakenOf(content.Metadata.ExifEntries.FirstOrDefault(entry => entry.Tag == ExifBlock.DateTimeOriginalTag)?.Text(), null);
    }
}
