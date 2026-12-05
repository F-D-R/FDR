using System;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace FDR.Tools.Library
{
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
                        current = AppConfig.Load(path);
                        loadedWriteTime = file.LastWriteTimeUtc;
                        loadedLength = file.Length;
                    }
                    return current;
                }
            }
        }

        // Moved in in one step, which never replaces a file another program copied meanwhile, and no reader sees half a file
        private void CopyInitialFile(string path)
        {
            var initialPath = Path.Combine(appFolderPath, ConfigService.InitialFileName);
            if (!File.Exists(initialPath)) throw new FileNotFoundException($"There's no configurations file {path}, and no initial file {initialPath} to start it from!", path);

            var folderPath = Path.GetDirectoryName(path)!;
            Directory.CreateDirectory(folderPath);
            var temporaryPath = Path.Combine(folderPath, $"{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
            try
            {
                File.Copy(initialPath, temporaryPath);
                try
                {
                    File.Move(temporaryPath, path, false);
                }
                catch (IOException) when (File.Exists(path))
                {
                }
            }
            finally
            {
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            }
        }
    }
}
