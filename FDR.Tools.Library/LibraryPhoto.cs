using System;
using System.IO;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace FDR.Tools.Library
{
    // A file of the library that can be shown, or named
    public sealed record PhotoFile(long ID, PictureFolder Folder, string Name, long? Size, DateTime? Modified)
    {
        // As it was at the last update (see LibraryPhoto)
        public string? Version => Size is { } size && Modified is { } modified ? LibraryPhoto.VersionOf(size, modified) : null;

        internal static PhotoFile Of(LibraryFile file, string root) => new(file.ID, new PictureFolder(root, file.Folder), file.Name, file.Size, file.Modified);
    }

    // A photo of the library as the web shows it: a JPG, the JPG that Convert would make of a RAW, or one made of a phone's HEIC,
    // which most browsers can't show
    public sealed class LibraryPhoto
    {
        // The longest side of a small copy, in pixels
        public const int SmallSide = 480;

        // The user may rename or delete the photo while it's shown
        private const FileShare Sharing = FileShare.ReadWrite | FileShare.Delete;

        private readonly FileInfo file;

        private LibraryPhoto(FileInfo file)
        {
            this.file = file;
            Version = VersionOf(file.Length, file.LastWriteTimeUtc);
        }

        public string Path => file.FullName;

        public string Version { get; }

        // Another one after an edit, so a browser can keep the picture of each
        public static string VersionOf(long size, DateTime modified) => $"{size:x}-{modified.Ticks:x}";

        // By its number in the library, and its name, as the number may be another file's by now
        public static LibraryPhoto Find(string libraryPath, AppConfig configurations, long id, string name)
        {
            var place = LibraryDatabase.Read(libraryPath, database => database.PlaceOf(id));
            if (place is not { } found || found.Name != name) throw new FileNotFoundException("Not in the library anymore, reload the page");
            var root = new LibraryFolders(configurations).FolderOf(found.Root);
            if (root.Path == null) throw new InvalidDataException(root.Problem);
            var file = new FileInfo(root.PathOf(found.Folder, found.Name));
            if (file.Exists) return new LibraryPhoto(file);
            throw Directory.Exists(root.Path) ? new FileNotFoundException("Not there anymore, update the library") : new DirectoryNotFoundException($"{root.Path} can't be reached");
        }

        // In its own size
        public Stream Open() => Raw.IsJpg(file.Name) ? OpenFile() : new MemoryStream(HeicContent.CanRead(file.Name) ? JpgOfHeic() : JpgOfRaw(int.MaxValue));

        // Upright, and without its EXIF, as that can have the place it was taken at
        public byte[] SmallCopy()
        {
            if (HeicContent.CanRead(file.Name))
            {
                using var ofHeic = HeicContent.SmallPictureOf(ReadFile());
                if (!IsLarge(ofHeic.Size)) return JpgOf(ofHeic, 80);
                using var smaller = ofHeic.Clone(context => context.Resize(new ResizeOptions() { Size = new Size(SmallSide, SmallSide), Mode = ResizeMode.Max }));
                return JpgOf(smaller, 80);
            }
            var jpg = Raw.IsJpg(file.Name) ? ReadFile() : JpgOfRaw(SmallSide);
            try
            {
                var options = IsLarge(Image.Identify(jpg).Size) ? new DecoderOptions() { TargetSize = new Size(SmallSide, SmallSide) } : new DecoderOptions();
                using var picture = Image.Load<Rgb24>(options, jpg);
                picture.Mutate(context => context.AutoOrient());
                picture.Metadata.ExifProfile = null;
                picture.Metadata.XmpProfile = null;
                picture.Metadata.IptcProfile = null;
                return JpgOf(picture, 80);
            }
            catch (ImageFormatException exception)
            {
                throw new InvalidDataException(exception.Message, exception);
            }
        }

        private static bool IsLarge(Size size) => Math.Max(size.Width, size.Height) > SmallSide;

        private static byte[] JpgOf(Image picture, int quality)
        {
            using var jpg = new MemoryStream();
            picture.SaveAsJpeg(jpg, new JpegEncoder() { Quality = quality });
            return jpg.ToArray();
        }

        private byte[] JpgOfHeic()
        {
            using var picture = HeicContent.PictureOf(ReadFile());
            return JpgOf(picture, 90);
        }

        private FileStream OpenFile() => new(file.FullName, FileMode.Open, FileAccess.Read, Sharing);

        private byte[] ReadFile()
        {
            using var stream = OpenFile();
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            return bytes;
        }

        private byte[] JpgOfRaw(int side)
        {
            using var handle = File.OpenHandle(file.FullName, FileMode.Open, FileAccess.Read, Sharing, FileOptions.RandomAccess);
            return Conversion.JpgOf(new FileParts(handle), file.Name, true, side);
        }
    }
}
