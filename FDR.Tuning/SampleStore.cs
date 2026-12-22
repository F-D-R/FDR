using System.Text;
using FDR.Tools.Library;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace FDR.Tuning
{
    // The samples in the work folder: a text file with a JSON object on each line, and the small copies and pictures beside it.
    // Lines are only added at the end, each written at once, so a lost connection costs the last one at most, and a later line
    // counts over an earlier one of the same.
    public sealed class SampleStore
    {
        public const string FileName = "samples.jsonl";
        public const string CopiesFolderName = "copies";
        public const string PicturesFolderName = "pictures";

        private const string TypeName = "type";
        private const int BusyAttempts = 100;

        private static readonly TimeSpan busyPause = TimeSpan.FromMilliseconds(50);

        private static readonly IReadOnlyDictionary<string, Type> LineTypes = new Dictionary<string, Type>()
        {
            ["photo"] = typeof(SamplePhoto),
            ["earlier_answer"] = typeof(EarlierAnswer),
            ["learned"] = typeof(LearnedShot)
        };

        private static readonly JsonSerializer serializer = JsonSerializer.Create(new JsonSerializerSettings()
        {
            ContractResolver = new CamelCasePropertyNamesContractResolver(),
            NullValueHandling = NullValueHandling.Ignore
        });

        private readonly object sync = new();
        private Samples samples = Samples.None;
        private long readLength = -1;

        public SampleStore(string workFolderPath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(workFolderPath);
            WorkFolderPath = workFolderPath;
        }

        public string WorkFolderPath { get; }

        public string FilePath => Path.Combine(WorkFolderPath, FileName);

        public string CopiesFolderPath => Path.Combine(WorkFolderPath, CopiesFolderName);

        public string PicturesFolderPath => Path.Combine(WorkFolderPath, PicturesFolderName);

        // Read again when another program added to the file; as it only grows, its length tells
        public Samples Load()
        {
            lock (sync)
            {
                var file = new FileInfo(FilePath);
                var length = file.Exists ? file.Length : 0;
                if (length == readLength) return samples;
                var read = Samples.None;
                if (length > 0)
                {
                    using var stream = OpenWhenNotBusy(FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var reader = new StreamReader(stream, Encoding.UTF8);
                    for (var line = reader.ReadLine(); line != null; line = reader.ReadLine())
                    {
                        if (string.IsNullOrWhiteSpace(line)) continue;
                        try
                        {
                            read = read.With(Parse(line));
                        }
                        catch (JsonException)
                        {
                            read = read with { UnreadableLines = read.UnreadableLines + 1 };
                        }
                    }
                }
                readLength = length;
                return samples = read;
            }
        }

        // Keeps a RAW's small copy, then its line, so the file names no copy that isn't there. A photo that's a sample already is
        // left as it is. The folder is written as the settings' folders are, with a variable.
        public SamplePhoto AddRaw(FileInfo raw, SampleCategory category, string? folder)
        {
            var copy = SmallCopy.Of(raw);
            lock (sync)
            {
                if (Load().Photos.TryGetValue(copy.Id, out var known)) return known;
                var photo = new SamplePhoto(copy.Id, category, raw.Name, folder, copy.Camera, copy.Taken, Now, copy.Id + raw.Extension.ToLowerInvariant() + SmallCopy.Extension);
                WriteFile(Path.Combine(CopiesFolderPath, photo.Copy!), copy.Zipped);
                Append(photo);
                return photo;
            }
        }

        // Of a photo that's gone: the picture left of it is its identity too
        public SamplePhoto AddGone(byte[] picture, SampleCategory category, string name)
        {
            var id = SmallCopy.IdOf(picture);
            lock (sync)
            {
                if (Load().Photos.TryGetValue(id, out var known)) return known;
                var photo = new SamplePhoto(id, category, name, null, null, null, Now, null);
                Append(photo);
                return photo;
            }
        }

        // Its file's name, for the line that has it
        public string AddPicture(byte[] picture)
        {
            var name = SmallCopy.IdOf(picture) + ".jpg";
            WriteFile(Path.Combine(PicturesFolderPath, name), picture);
            return name;
        }

        public void Add(EarlierAnswer answer) => Append(answer);

        public void Add(LearnedShot shot) => Append(shot);

        private static DateTime Now => new(DateTime.Now.Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond);

        internal static object? Parse(string text)
        {
            var line = JObject.Parse(text);
            return (string?)line[TypeName] is { } name && LineTypes.TryGetValue(name, out var type) ? line.ToObject(type, serializer) : null;
        }

        internal static string TextOf(object line)
        {
            var text = JObject.FromObject(line, serializer);
            text.AddFirst(new JProperty(TypeName, LineTypes.Single(type => type.Value == line.GetType()).Key));
            return text.ToString(Formatting.None);
        }

        private void Append(object line)
        {
            lock (sync)
            {
                Load();
                Directory.CreateDirectory(WorkFolderPath);
                using var stream = OpenWhenNotBusy(FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
                // Else another program added to it just now, so it's read again
                var isAsRead = stream.Length == readLength;
                // A line cut off by a lost connection stays alone, not glued to this one
                var separator = "";
                if (stream.Length > 0)
                {
                    stream.Seek(-1, SeekOrigin.End);
                    if (stream.ReadByte() != '\n') separator = "\n";
                }
                stream.Seek(0, SeekOrigin.End);
                stream.Write(Encoding.UTF8.GetBytes(separator + TextOf(line) + "\n"));
                stream.Flush(true);
                samples = samples.With(line);
                readLength = isAsRead ? stream.Length : -1;
            }
        }

        // A NAS refuses the opening now and then, about one in a hundred, for a moment after the file was closed
        private FileStream OpenWhenNotBusy(FileMode mode, FileAccess access, FileShare share)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return new FileStream(FilePath, mode, access, share);
                }
                catch (IOException error) when (attempt < BusyAttempts && error is not (FileNotFoundException or DirectoryNotFoundException))
                {
                    Thread.Sleep(busyPause);
                }
            }
        }

        // Whole or not at all, under a name of its own until then
        private static void WriteFile(string path, byte[] bytes)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
            try
            {
                File.WriteAllBytes(temporaryPath, bytes);
                ConfigService.MoveOver(temporaryPath, path);
            }
            finally
            {
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            }
        }
    }
}
