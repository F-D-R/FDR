using FDR.Tools.Library;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FDR.Tuning
{
    // The samples in the work folder: a text file with a JSON object on each line, and the small copies and pictures beside it.
    // A later line counts over an earlier one of the same (see JsonLinesFile).
    public sealed class SampleStore
    {
        public const string FileName = "samples.jsonl";
        public const string CopiesFolderName = "copies";
        public const string PicturesFolderName = "pictures";

        private const string TypeName = "type";

        private static readonly IReadOnlyDictionary<string, Type> LineTypes = new Dictionary<string, Type>()
        {
            ["photo"] = typeof(SamplePhoto),
            ["category"] = typeof(CategoryGiven),
            ["feedback"] = typeof(PhotoFeedback),
            ["chosen_for_checking"] = typeof(CheckingPhoto),
            ["checking_answers"] = typeof(CheckingAnswers),
            ["found_correction"] = typeof(FoundCorrection),
            ["eye_sharpness"] = typeof(EyeSharpness),
            ["sharpness_round"] = typeof(SharpnessRound),
            ["eye_size"] = typeof(EyeSize),
            ["earlier_answer"] = typeof(EarlierAnswer),
            ["earlier_eye"] = typeof(EarlierEye),
            ["learned"] = typeof(LearnedShot)
        };

        private readonly object sync = new();
        private readonly JsonLinesFile file;
        private Samples samples = Samples.None;

        public SampleStore(string workFolderPath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(workFolderPath);
            WorkFolderPath = workFolderPath;
            file = new JsonLinesFile(FilePath);
            Found = new FoundStore(workFolderPath);
            MeasuredEyes = new MeasuredEyeStore(workFolderPath);
            MarkedEyes = new MarkedEyeStore(workFolderPath);
            FoundEyes = new FoundEyeAreaStore(workFolderPath);
        }

        public string WorkFolderPath { get; }

        public string FilePath => Path.Combine(WorkFolderPath, FileName);

        // What the AI model found in the samples
        public FoundStore Found { get; }

        internal MeasuredEyeStore MeasuredEyes { get; }

        internal MarkedEyeStore MarkedEyes { get; }

        internal FoundEyeAreaStore FoundEyes { get; }

        public string CopiesFolderPath => Path.Combine(WorkFolderPath, CopiesFolderName);

        public string PicturesFolderPath => Path.Combine(WorkFolderPath, PicturesFolderName);

        public Samples Load()
        {
            lock (sync)
            {
                if (file.IsAsRead) return samples;
                var read = Samples.None;
                var unreadable = file.Read(line => read = read.With(Parse(line)));
                return samples = read with { UnreadableLines = unreadable };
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

        // A photo with its copy, if it has a new one: that first, so the file names no copy that isn't there, and the one it
        // replaces last
        public void Save(SamplePhoto photo, byte[]? copy)
        {
            ArgumentNullException.ThrowIfNull(photo);
            if (copy != null) WriteFile(Path.Combine(CopiesFolderPath, photo.Copy!), copy);
            var before = Load().Photos.GetValueOrDefault(photo.Id);
            Append(photo);
            if (before?.Copy is { } old && old != photo.Copy) File.Delete(Path.Combine(CopiesFolderPath, old));
        }

        public void Add(CategoryGiven given) => Append(given);

        public void Add(PhotoFeedback feedback) => Append(feedback);

        public void Add(CheckingPhoto photo) => Append(photo);

        public void Add(CheckingAnswers answers) => Append(answers);

        public void Add(FoundCorrection correction) => Append(correction);

        public void Add(EyeSharpness sharpness) => Append(sharpness);

        public void Add(SharpnessRound round) => Append(round);

        public void Add(EyeSize size) => Append(size);

        // The copies of the samples taken out: until then one can be put back, even if the photo itself is gone
        public void DeleteCopiesOfTakenOut()
        {
            var samples = Load();
            foreach (var photo in samples.Photos.Values.Where(photo => photo.Copy != null && samples.IsSkipped(photo.Id))) Save(photo with { Copy = null }, null);
        }

        public string? CopyPathOf(SamplePhoto photo) => photo.Copy == null ? null : Path.Combine(CopiesFolderPath, photo.Copy);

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

        public void Add(EarlierEye eye) => Append(eye);

        public void Add(LearnedShot shot) => Append(shot);

        internal static DateTime Now => new(DateTime.Now.Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond);

        internal static object? Parse(string text)
        {
            var line = JObject.Parse(text);
            return (string?)line[TypeName] is { } name && LineTypes.TryGetValue(name, out var type) ? line.ToObject(type, JsonLinesFile.Serializer) : null;
        }

        internal static string TextOf(object line)
        {
            var text = JObject.FromObject(line, JsonLinesFile.Serializer);
            text.AddFirst(new JProperty(TypeName, LineTypes.Single(type => type.Value == line.GetType()).Key));
            return text.ToString(Formatting.None);
        }

        private void Append(object line)
        {
            lock (sync)
            {
                Load();
                file.Append(TextOf(line));
                samples = samples.With(line);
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
