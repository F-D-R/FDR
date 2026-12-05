using System;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace FDR.Tools.Library
{
    // Loads the configurations file and hands out its configurations. When the file has changed since (edited by hand, or later
    // saved from the web), it's read again on the next request. A configuration once handed out never changes: a run keeps
    // the one it started with, and the next run gets the new one. The web has one of these as a singleton, the command line
    // creates one for its run.
    //
    // The configurations file is the user's own, so unzipping a new version doesn't overwrite saved changes: the one the app
    // folder's appsettings.json names, by default configurations.json in the system's place for the user's settings, shared by
    // every program of the user on the computer (the command line, the web, every unzipped version). A run can take another one
    // instead (-configfile).
    public sealed class ConfigService
    {
        // The configurations file's name in the system's place
        public const string FileName = "configurations.json";

        // The configurations that come with the program, next to it: copied to the configurations file when there's none yet,
        // never over one
        public const string InitialFileName = "configurations.initial.json";

        // The install's own settings, in the app folder
        public const string SettingsFileName = "appsettings.json";

        // The setting in appsettings.json naming the configurations file, as -configfile names one for a run. Empty for
        // configurations.json in the system's place; a relative path is in the app folder, so "configurations.json" keeps a
        // portable copy's configurations next to the program.
        public const string FileSetting = "ConfigurationsFile";

        private readonly object sync = new();
        private readonly string appFolderPath;
        private readonly string? configFilePath;
        private string? configPath;
        private AppConfig? current;
        private DateTime loadedWriteTime;
        private long loadedLength;

        // The configurations of the app in the given folder, where its appsettings.json and its initial file are: the given
        // configurations file for a run (-configfile), or else the configurations file appsettings.json names
        public ConfigService(string appFolderPath, string? configFilePath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(appFolderPath);
            this.appFolderPath = appFolderPath;
            this.configFilePath = string.IsNullOrWhiteSpace(configFilePath) ? null : Path.GetFullPath(configFilePath);
        }

        // The configurations file. Found when it's first needed, so a broken appsettings.json is reported where the
        // configurations are asked for (the web shows it on the page). Throws like Current.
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

        // The configurations file appsettings.json names. Without appsettings.json there's none: an error rather than the
        // system's place, so a program without its settings, or a test copy without them, never reaches the user's real
        // configurations.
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
                // %APPDATA% on Windows, ~/.config on Linux ($XDG_CONFIG_HOME when that's set); none for e.g. a Linux service
                // without a home folder
                var systemFolderPath = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                if (string.IsNullOrEmpty(systemFolderPath)) throw new DirectoryNotFoundException($"This system has no place for the user's settings, so {FileSetting} has to name the configurations file in {settingsPath}.");
                return Path.Combine(systemFolderPath, "FDR", FileName);
            }
            // An absolute path stays as it is. A folder would get the initial file as a file of its name, or fail as a file.
            filePath = Path.GetFullPath(Path.Combine(appFolderPath, filePath));
            if (Path.EndsInDirectorySeparator(filePath) || Directory.Exists(filePath))
                throw new InvalidDataException($"The settings file {settingsPath} has an error: {FileSetting} names a folder, but it's the configurations file itself, e.g. {Path.Combine(Path.TrimEndingDirectorySeparator(filePath), FileName)}.");
            return filePath;
        }

        // The one setting of appsettings.json read here
        private sealed class Settings
        {
            public string? ConfigurationsFile { get; set; }
        }

        // The configurations file, given the initial file on a first start: the configurations file appsettings.json names gets
        // it. A -configfile is returned as it is, even one that doesn't exist, so a mistyped name doesn't create a configurations
        // file somewhere unexpected (reading it is an error). Without reading the configurations, as the web's ASP.NET Core
        // reads its settings from the file too (its address), and a mistake in a configuration is for the web's pages to show.
        // Throws like ConfigPath, and when there's no initial file.
        public string EnsureConfigFile()
        {
            lock (sync)
            {
                var path = ConfigPath;
                if (configFilePath == null && !File.Exists(path)) CopyInitialFile(path);
                return path;
            }
        }

        // Throws like AppConfig.Load if the file is missing or invalid
        public AppConfig Current
        {
            get
            {
                lock (sync)
                {
                    var path = EnsureConfigFile();

                    // The file's date and size are taken before reading it, so a change made while it's read is seen next time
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

        // The initial file that comes with the program becomes the configurations file. It's copied to a temporary file next to
        // it first and then moved in in one step, which fails if a configurations file has come meanwhile (another program of the
        // user starting at the same moment, from the same initial file), so it never replaces one and no reader sees half a file.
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
                    // The other program's copy is there
                }
            }
            finally
            {
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            }
        }
    }
}
