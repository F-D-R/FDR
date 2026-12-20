using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace FDR.Tools.Library
{
    // Measurements of a format only a newer version knows. They're left as they are: never overwritten, never set aside.
    public sealed class NewerMeasurementsFileException : IOException
    {
        public NewerMeasurementsFileException(int format) : base($"they're of format {format}, which only a newer version can read")
        {
        }
    }

    // A photo's measurements as the file keeps them: its measured file (the RAW, or the JPG of a photo without one) by its name,
    // size and last change, its hash from its hash file if it had one, when it was measured, in which way (Measuring.Version)
    // and with which model (none yet), and when it was found gone, if it is
    internal sealed record MeasuredPhoto(string File, long Size, DateTime LastChange, string? Hash, DateTime Measured, int MeasuringVersion, string? Model, DateTime? Gone,
        PhotoMeasures Measures);

    // The measurements of a folder of photos, a hidden file in it, beside ratings.csv. Rate takes a photo's from it while its file
    // hasn't changed, finds a renamed one in it, and keeps those of the photos gone (deleted while culling), as what was deleted
    // beside what was kept is what a better model learns from. Gzipped JSON: a photo's colour averages take about 5 KB.
    internal static class MeasurementsFile
    {
        internal const string FileName = ".ratings.json.gz";
        internal const int CurrentFormat = 1;

        private sealed record Content(int Format, string? Program, List<MeasuredPhoto>? Photos);

        private static readonly JsonSerializer serializer = JsonSerializer.Create(new JsonSerializerSettings()
        {
            ContractResolver = new CamelCasePropertyNamesContractResolver(),
            NullValueHandling = NullValueHandling.Ignore,
            DateTimeZoneHandling = DateTimeZoneHandling.RoundtripKind,
            Converters = { new StringEnumConverter(new CamelCaseNamingStrategy()) }
        });

        // The version that wrote the file, without the commit
        internal static string ProgramVersion => (typeof(MeasurementsFile).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "").Split('+')[0];

        internal static string PathIn(DirectoryInfo folder)
        {
            ArgumentNullException.ThrowIfNull(folder);
            return Path.Combine(folder.FullName, FileName);
        }

        // The photos' measurements, or null if the folder has none yet. A file of a newer format is a
        // NewerMeasurementsFileException, one that can't be read as measurements an InvalidDataException.
        internal static List<MeasuredPhoto>? Read(DirectoryInfo folder)
        {
            var path = PathIn(folder);
            if (!File.Exists(path)) return null;
            try
            {
                string text;
                using (var reader = new StreamReader(new GZipStream(File.OpenRead(path), CompressionMode.Decompress), Encoding.UTF8))
                    text = reader.ReadToEnd();
                var json = JToken.Parse(text) as JObject ?? throw new InvalidDataException("It isn't a file of measurements.");
                var format = json.Value<int?>("format") ?? 0;
                if (format > CurrentFormat) throw new NewerMeasurementsFileException(format);
                var content = json.ToObject<Content>(serializer);
                if (format < 1 || content?.Photos == null) throw new InvalidDataException("It isn't a file of measurements.");
                if (content.Photos.Any(photo => photo?.File == null || photo.Measures?.Exposure == null || photo.Measures.ColumnAverages == null || photo.Measures.RowAverages == null))
                    throw new InvalidDataException("A photo has no file or no measurements.");
                return content.Photos;
            }
            catch (Exception exception) when (exception is JsonException or FormatException or InvalidCastException or ArgumentException)
            {
                throw new InvalidDataException(exception.Message, exception);
            }
        }

        // Whole into a temporary file first, which then takes the old one's place, so a run stopped while writing never leaves a
        // broken file
        internal static void Write(DirectoryInfo folder, IEnumerable<MeasuredPhoto> photos)
        {
            ArgumentNullException.ThrowIfNull(photos);
            var path = PathIn(folder);
            var temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
            try
            {
                var content = new Content(CurrentFormat, ProgramVersion, photos.OrderBy(photo => photo.File, StringComparer.OrdinalIgnoreCase).ToList());
                using (var writer = new StreamWriter(new GZipStream(new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None), CompressionLevel.Optimal), new UTF8Encoding(false)))
                    serializer.Serialize(writer, content);
                File.SetAttributes(temporaryPath, File.GetAttributes(temporaryPath) | FileAttributes.Hidden);
                ConfigService.MoveOver(temporaryPath, path);
            }
            finally
            {
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            }
        }

        // A file that can't be read is kept under another name, so nothing is lost: ".ratings-unreadable-20261220-101500.json.gz",
        // with a number after it if one of that second is there
        internal static string SetAside(DirectoryInfo folder)
        {
            var path = PathIn(folder);
            var name = $".ratings-unreadable-{DateTime.Now:yyyyMMdd-HHmmss}";
            var asidePath = Path.Combine(folder.FullName, name + ".json.gz");
            for (int number = 2; File.Exists(asidePath); number++) asidePath = Path.Combine(folder.FullName, $"{name}-{number}.json.gz");
            File.Move(path, asidePath);
            return asidePath;
        }
    }
}
