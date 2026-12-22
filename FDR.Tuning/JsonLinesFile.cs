using System.Text;
using FDR.Tools.Library;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace FDR.Tuning
{
    // A text file of the work folder with a JSON object on each line. Lines are only added at the end, each written at once, so a
    // lost connection costs the last one at most. Its user keeps what was read, and holds a lock of its own around the calls.
    internal sealed class JsonLinesFile
    {
        internal static readonly JsonSerializer Serializer = JsonSerializer.Create(new JsonSerializerSettings()
        {
            ContractResolver = new CamelCasePropertyNamesContractResolver(),
            NullValueHandling = NullValueHandling.Ignore,
            CheckAdditionalContent = true
        });

        private const int BusyAttempts = 100;

        private static readonly TimeSpan busyPause = TimeSpan.FromMilliseconds(50);

        private readonly string path;
        private long readLength = -1;

        public JsonLinesFile(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            this.path = path;
        }

        // Whether another program added to it since; as it only grows, its length tells
        public bool IsAsRead => Length == readLength;

        private long Length => new FileInfo(path) is { Exists: true } file ? file.Length : 0;

        // Gives each line, and tells how many of them can't be read (a JsonException)
        public int Read(Action<string> each)
        {
            ArgumentNullException.ThrowIfNull(each);
            var unreadable = 0;
            var length = Length;
            if (length > 0)
            {
                using var stream = OpenWhenNotBusy(FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                for (var line = reader.ReadLine(); line != null; line = reader.ReadLine())
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    try
                    {
                        each(line);
                    }
                    catch (JsonException)
                    {
                        unreadable++;
                    }
                }
            }
            readLength = length;
            return unreadable;
        }

        public void Append(string line)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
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
            stream.Write(Encoding.UTF8.GetBytes(separator + line + "\n"));
            stream.Flush(true);
            readLength = isAsRead ? stream.Length : -1;
        }

        // Every line anew, whole or not at all: only for what can be made again
        public void Replace(IEnumerable<string> lines)
        {
            ArgumentNullException.ThrowIfNull(lines);
            var temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
            try
            {
                using (var writer = new StreamWriter(temporaryPath, false, new UTF8Encoding(false)) { NewLine = "\n" })
                    foreach (var line in lines) writer.WriteLine(line);
                var length = new FileInfo(temporaryPath).Length;
                ConfigService.MoveOver(temporaryPath, path);
                readLength = length;
            }
            finally
            {
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            }
        }

        // A NAS refuses the opening now and then, about one in a hundred, for a moment after the file was closed
        private FileStream OpenWhenNotBusy(FileMode mode, FileAccess access, FileShare share)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return new FileStream(path, mode, access, share);
                }
                catch (IOException error) when (attempt < BusyAttempts && error is not (FileNotFoundException or DirectoryNotFoundException))
                {
                    Thread.Sleep(busyPause);
                }
            }
        }
    }
}
