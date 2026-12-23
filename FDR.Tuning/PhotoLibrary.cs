using System.Collections.Immutable;
using System.Globalization;
using FDR.Tools.Library;
using Newtonsoft.Json;

namespace FDR.Tuning
{
    // A photo of the library: a RAW with its JPGs, or a JPG without a RAW. Its name is its file's in its folder of photos, a RAW's
    // with the RAW folder, e.g. RAW/photo.CR3; the length and the time the file was changed tell whether it has to be read again.
    // The size is the picture's as it lies in the file, before the orientation (EXIF's, 1 to 8) turns it. What the file doesn't
    // tell is null, and all of it with an error.
    public sealed record LibraryPhoto(string Name, long Length, DateTime Changed, [property: JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] bool HasJpg,
        DateTime? Taken, string? Camera, string? Lens, int? Width, int? Height, int? Orientation, int? Iso, double? Aperture, double? Shutter, double? FocalLength, string? Error)
    {
        [JsonIgnore]
        public bool IsRaw => RawContent.CanRead(Name);

        // Whether it's higher than wide as it's shown
        internal static bool? IsPortraitOf(int? width, int? height, int? orientation) => width == null || height == null ? null : orientation is >= 5 ? width > height : height > width;
    }

    // A folder of photos, written as the settings' folders are, with a variable, and the version of the reader that read it
    public sealed record LibraryFolder(string Folder, DateTime Read, IReadOnlyList<LibraryPhoto> Photos, [property: JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] int Version = 0)
    {
        [JsonIgnore]
        public DateOnly? Day => DayOf(Folder);

        // As the folders are named, e.g. 2024/240517_Somewhere, or one of a folder in it: its own name's or the closest one's above
        internal static DateOnly? DayOf(string folder)
        {
            foreach (var name in folder.Split('/', '\\').Reverse())
                if (name.Length >= 6 && (name.Length == 6 || !char.IsAsciiDigit(name[6])) && DateOnly.TryParseExact(name.AsSpan(0, 6), "yyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                    return day;
            return null;
        }
    }

    // The library as the list has it
    public sealed record PhotoLibrary(ImmutableDictionary<string, LibraryFolder> Folders, int UnreadableLines)
    {
        internal static readonly StringComparer FolderComparer = OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

        public static readonly PhotoLibrary None = new(ImmutableDictionary.Create<string, LibraryFolder>(FolderComparer), 0);

        // The photos that can be samples, and the only ones counted. A RAW alone is mostly one whose JPG the user deleted while
        // culling, a JPG alone a picture that was cut or put together, or a scan of film.
        public PhotoLibrary WithRawAndJpg() => this with
        {
            Folders = Folders.Values.Select(folder => folder with { Photos = folder.Photos.Where(photo => photo.IsRaw && photo.HasJpg).ToList() }).Where(folder => folder.Photos.Count > 0)
                .ToImmutableDictionary(folder => folder.Folder, FolderComparer)
        };
    }

    // The list of the library's photos in the work folder, a line for each folder, a later one counting over an earlier one; one
    // without photos says the folder is gone. Unlike the answers it can be made again, so the lines left behind can go.
    public sealed class LibraryList
    {
        public const string FileName = "library.jsonl";

        private readonly object sync = new();
        private readonly JsonLinesFile file;
        private PhotoLibrary library = PhotoLibrary.None;
        private int lines;

        public LibraryList(string workFolderPath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(workFolderPath);
            WorkFolderPath = workFolderPath;
            file = new JsonLinesFile(FilePath);
        }

        public string WorkFolderPath { get; }

        public string FilePath => Path.Combine(WorkFolderPath, FileName);

        public PhotoLibrary Load()
        {
            lock (sync)
            {
                if (file.IsAsRead) return library;
                var folders = PhotoLibrary.None.Folders.ToBuilder();
                var read = 0;
                var unreadable = file.Read(line =>
                {
                    using var reader = new JsonTextReader(new StringReader(line));
                    var folder = JsonLinesFile.Serializer.Deserialize<LibraryFolder>(reader);
                    if (folder?.Folder == null || folder.Photos == null) throw new JsonSerializationException("It isn't a folder of the library.");
                    if (folder.Photos.Count > 0) folders[folder.Folder] = folder;
                    else folders.Remove(folder.Folder);
                    read++;
                });
                lines = read + unreadable;
                return library = new PhotoLibrary(folders.ToImmutable(), unreadable);
            }
        }

        public void Save(LibraryFolder folder)
        {
            ArgumentNullException.ThrowIfNull(folder);
            lock (sync)
            {
                Load();
                file.Append(TextOf(folder));
                lines++;
                library = library with { Folders = folder.Photos.Count > 0 ? library.Folders.SetItem(folder.Folder, folder) : library.Folders.Remove(folder.Folder) };
            }
        }

        // Leaves out the lines a later one counts over, and the ones that can't be read
        public void Tidy()
        {
            lock (sync)
            {
                if (Load().Folders.Count == lines) return;
                file.Replace(library.Folders.Values.OrderByDescending(folder => folder.Folder, StringComparer.Ordinal).Select(TextOf));
                lines = library.Folders.Count;
                library = library with { UnreadableLines = 0 };
            }
        }

        private static string TextOf(LibraryFolder folder)
        {
            using var text = new StringWriter(CultureInfo.InvariantCulture);
            JsonLinesFile.Serializer.Serialize(text, folder);
            return text.ToString();
        }
    }
}
