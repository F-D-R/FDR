using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FDR.Tools.Library
{
    public enum ConfigSaveResult { Saved, ChangedMeanwhile }

    // One change of a save of several: the configuration to save under the name (a new name with no fingerprint), or none to
    // delete the entry as it was loaded
    public sealed record ConfigChange(string Section, string Name, ConfigPartBase? Configuration, string? LoadedFingerprint);

    // Hands out the configurations, reading the file again when it has changed. A configuration once handed out never changes,
    // so a run keeps the one it started with.
    public sealed class ConfigService
    {
        public const string FileName = "configurations.json";

        public const string InitialFileName = "configurations.initial.json";

        public const string SettingsFileName = "appsettings.json";

        // In appsettings.json: empty for configurations.json in the system's place, a relative path is in the app folder
        public const string FileSetting = "ConfigurationsFile";

        private readonly object sync = new();
        private readonly string appFolderPath;
        private readonly string? configFilePath;
        private string? configPath;
        private AppConfig? current;
        private DateTime loadedWriteTime;
        private long loadedLength;

        public ConfigService(string appFolderPath, string? configFilePath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(appFolderPath);
            this.appFolderPath = appFolderPath;
            this.configFilePath = string.IsNullOrWhiteSpace(configFilePath) ? null : Path.GetFullPath(configFilePath);
        }

        // Found when first needed, so the web shows a broken appsettings.json on its pages
        public string ConfigPath
        {
            get
            {
                lock (sync)
                {
                    return configPath ??= configFilePath ?? SettingsFilePath();
                }
            }
        }

        // Without appsettings.json it's an error, not the system's place, so a test copy never reaches the user's real file
        private string SettingsFilePath()
        {
            var settingsPath = Path.Combine(appFolderPath, SettingsFileName);
            if (!File.Exists(settingsPath)) throw new FileNotFoundException($"The settings file doesn't exist: {settingsPath}", settingsPath);
            string? filePath;
            try
            {
                filePath = JsonConvert.DeserializeObject<Settings>(File.ReadAllText(settingsPath, Encoding.UTF8))?.ConfigurationsFile;
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"The settings file {settingsPath} isn't valid JSON: {ex.Message}", ex);
            }

            if (string.IsNullOrWhiteSpace(filePath))
            {
                // None e.g. for a Linux service without a home folder
                var systemFolderPath = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                if (string.IsNullOrEmpty(systemFolderPath)) throw new DirectoryNotFoundException($"This system has no place for the user's settings, so {FileSetting} has to name the configurations file in {settingsPath}.");
                return Path.Combine(systemFolderPath, "FDR", FileName);
            }
            filePath = Path.GetFullPath(Path.Combine(appFolderPath, filePath));
            if (Path.EndsInDirectorySeparator(filePath) || Directory.Exists(filePath))
                throw new InvalidDataException($"The settings file {settingsPath} has an error: {FileSetting} names a folder, but it's the configurations file itself, e.g. {Path.Combine(Path.TrimEndingDirectorySeparator(filePath), FileName)}.");
            return filePath;
        }

        private sealed class Settings
        {
            public string? ConfigurationsFile { get; set; }
        }

        // Copies the initial file on a first start, without reading the configurations (the web reads its settings from the
        // file too). A -configfile is never created, so a mistyped name stays an error.
        public string EnsureConfigFile()
        {
            lock (sync)
            {
                var path = ConfigPath;
                if (configFilePath == null && !File.Exists(path)) CopyInitialFile(path);
                return path;
            }
        }

        // Nulls left out, so a setting gone from the program (kept private for its message) isn't written
        private static readonly JsonSerializer writer = JsonSerializer.Create(new JsonSerializerSettings() { NullValueHandling = NullValueHandling.Ignore });

        private static readonly TimeSpan busyPause = TimeSpan.FromMilliseconds(50);
        private const int busyAttempts = 100;

        // Of a configuration as it was loaded, to tell at its save whether another program changed it meanwhile
        public static string Fingerprint(ConfigPartBase configuration)
        {
            var text = JObject.FromObject(configuration, writer).ToString(Formatting.None);
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        }

        // Replaces only the given entry, so the others and what the program doesn't know stay as they are. A new name is saved
        // with no fingerprint, and only while it's free.
        public ConfigSaveResult Save(string section, string name, ConfigPartBase configuration, string? loadedFingerprint)
        {
            ArgumentNullException.ThrowIfNull(configuration);
            return Save([new ConfigChange(section, name, configuration, loadedFingerprint)]).Count == 0 ? ConfigSaveResult.Saved : ConfigSaveResult.ChangedMeanwhile;
        }

        // The changes go into one write, or none of them: the ones whose entries another program changed meanwhile (a new name
        // taken) are returned then. An entry deleted meanwhile needs no delete. A configuration an import's actions name isn't
        // deleted unless the import goes too, so the file never names a configuration it hasn't got.
        public List<ConfigChange> Save(IReadOnlyCollection<ConfigChange> changes)
        {
            ArgumentNullException.ThrowIfNull(changes);
            foreach (var change in changes)
            {
                var type = ConfigurationTypeOf(change.Section);
                if (change.Configuration == null && change.LoadedFingerprint == null) throw new ArgumentException($"Deleting {change.Name} needs its fingerprint as it was loaded.", nameof(changes));
                if (change.Configuration != null && change.Configuration.GetType() != type) throw new ArgumentException($"A {change.Configuration.GetType().Name} can't be saved into {change.Section}.", nameof(changes));
            }
            if (changes.GroupBy(change => (change.Section, change.Name)).Any(same => same.Count() > 1)) throw new ArgumentException("A save can change an entry only once.", nameof(changes));

            var path = EnsureConfigFile();
            using (var fileLock = ConfigLock.Take(path, ConfigLock.LeftoverAge))
            {
                JObject file;
                try
                {
                    file = JObject.Parse(File.ReadAllText(path, Encoding.UTF8), new JsonLoadSettings() { CommentHandling = CommentHandling.Load });
                }
                catch (JsonException ex)
                {
                    throw new InvalidDataException($"The configurations file {path} has an error: {ex.Message}", ex);
                }
                var formatVersion = (int?)file["FormatVersion"] ?? 1;
                if (formatVersion > AppConfig.CurrentFormatVersion) throw AppConfig.NewerFormat(path, formatVersion);

                var changedMeanwhile = new List<ConfigChange>();
                var anyChange = false;
                foreach (var change in changes)
                {
                    var entries = file[change.Section] as JObject;
                    var entry = entries?[change.Name];
                    if (change.Configuration == null && entry == null) continue;
                    if (FingerprintOf(entry, ConfigurationTypeOf(change.Section)) != change.LoadedFingerprint)
                    {
                        changedMeanwhile.Add(change);
                        continue;
                    }
                    if (change.Configuration == null)
                        entries!.Remove(change.Name);
                    else
                    {
                        if (entries == null)
                        {
                            entries = new JObject();
                            file[change.Section] = entries;
                        }
                        entries[change.Name] = JObject.FromObject(change.Configuration, writer);
                    }
                    anyChange = true;
                }
                if (changedMeanwhile.Count > 0 || !anyChange) return changedMeanwhile;
                RefuseDeletingUsed(file, changes, path);

                if (file["FormatVersion"] == null) file.AddFirst(new JProperty("FormatVersion", AppConfig.CurrentFormatVersion));
                var temporaryPath = TemporaryPathOf(path);
                try
                {
                    File.WriteAllText(temporaryPath, file.ToString(Formatting.Indented), new UTF8Encoding(false));
                    Swap(temporaryPath, path, fileLock);
                }
                finally
                {
                    if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
                }
            }
            return [];
        }

        // Checked on the file as it would be written, so an import added by the same save, or by another program meanwhile, counts too
        private static void RefuseDeletingUsed(JObject file, IEnumerable<ConfigChange> changes, string path)
        {
            var deleted = changes.Where(change => change.Configuration == null).ToList();
            if (deleted.Count == 0) return;
            AppConfig result;
            try
            {
                result = file.ToObject<AppConfig>()!;
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"The configurations file {path} has an error: {ex.Message}", ex);
            }
            foreach (var change in deleted)
            {
                var users = result.ImportConfigsUsing(change.Section, change.Name).Select(name => $"\"{name}\"").ToList();
                if (users.Count == 0) continue;
                var type = change.Section.Substring(0, change.Section.Length - "Configs".Length).ToLowerInvariant();
                var usedBy = users.Count == 1 ? $"the import configuration {users[0]} uses it" : $"the import configurations {string.Join(", ", users.Take(users.Count - 1))} and {users[^1]} use it";
                throw new InvalidOperationException($"The {type} configuration \"{change.Name}\" can't be deleted, as {usedBy}.");
            }
        }

        // One step, so the name always points to a whole file. A reader keeps it from being replaced for a moment.
        private static void Swap(string temporaryPath, string path, ConfigLock fileLock)
        {
            for (var attempt = 1; ; attempt++)
            {
                if (!fileLock.IsStillOwn()) throw new IOException($"Another program took over saving {path} meanwhile, so this save gave up.");
                try
                {
                    File.Replace(temporaryPath, path, path + ".bak");
                    return;
                }
                catch (IOException) when (attempt < busyAttempts && File.Exists(path))
                {
                    Thread.Sleep(busyPause);
                }
            }
        }

        private static string? FingerprintOf(JToken? entry, Type type)
        {
            if (entry == null) return null;
            try
            {
                return Fingerprint((ConfigPartBase)entry.ToObject(type)!);
            }
            catch (JsonException)
            {
                return entry.ToString(Formatting.None);
            }
        }

        private static Type ConfigurationTypeOf(string section)
        {
            var type = typeof(AppConfig).GetProperty(section)?.PropertyType;
            if (type == null || !type.IsGenericType || type.GetGenericTypeDefinition() != typeof(Dictionary<,>)) throw new ArgumentException($"{section} isn't a section of configurations.", nameof(section));
            return type.GetGenericArguments()[1];
        }

        private static string TemporaryPathOf(string path) => $"{path}.{Guid.NewGuid():N}.tmp";

        // A save's swap can catch a reader, and the lock file tells it's a save
        private static AppConfig LoadWhenNotBusy(string path)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return AppConfig.Load(path);
                }
                catch (IOException) when (attempt < busyAttempts && File.Exists(ConfigLock.PathOf(path)))
                {
                    Thread.Sleep(busyPause);
                }
            }
        }

        public AppConfig Current
        {
            get
            {
                lock (sync)
                {
                    var path = EnsureConfigFile();

                    // Taken before reading, so a change made while it's read is seen next time
                    var file = new FileInfo(path);
                    if (current == null || !file.Exists || file.LastWriteTimeUtc != loadedWriteTime || file.Length != loadedLength)
                    {
                        current = LoadWhenNotBusy(path);
                        loadedWriteTime = file.LastWriteTimeUtc;
                        loadedLength = file.Length;
                    }
                    return current;
                }
            }
        }

        // Under the lock, looking again: a save's swap can leave the name free for a moment, which is no first start
        private void CopyInitialFile(string path)
        {
            var initialPath = Path.Combine(appFolderPath, ConfigService.InitialFileName);
            if (!File.Exists(initialPath)) throw new FileNotFoundException($"There's no configurations file {path}, and no initial file {initialPath} to start it from!", path);

            using (ConfigLock.Take(path, ConfigLock.LeftoverAge))
            {
                if (File.Exists(path)) return;
                var temporaryPath = TemporaryPathOf(path);
                try
                {
                    File.Copy(initialPath, temporaryPath);
                    File.Move(temporaryPath, path, false);
                }
                finally
                {
                    if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
                }
            }
        }
    }
}
