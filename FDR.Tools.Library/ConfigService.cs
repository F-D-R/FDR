using System;
using System.Collections.Generic;
using System.Globalization;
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

    public sealed record WebAddressChange(string? Address, string? LoadedAddress);

    // A variable's new value, none to delete it, saved over its value as it was loaded, none for a new variable or one loaded
    // without a value
    public sealed record VariableChange(string Name, string? Value, string? LoadedValue);

    // The central configurations file to name, none to stop syncing, saved over the one loaded
    public sealed record CentralConfigurationsFileChange(string? Path, string? LoadedPath);

    // The library's file to use, none for the one in the system's place, saved over the setting loaded
    public sealed record LibraryDatabaseFileChange(string? Path, string? LoadedPath);

    // The folder for the library's backup, none for no backup, saved over the setting loaded
    public sealed record LibraryBackupFolderChange(string? Path, string? LoadedPath);

    // A section's configurations, or the variables, in the order to save, saved over the order they were loaded in
    public sealed record ConfigOrderChange(string Section, IReadOnlyList<string> Names, IReadOnlyList<string> LoadedNames);

    // A folder setting's new value (see AppConfig.FolderSettings), saved over its value as it was loaded
    public sealed record FolderSettingChange(string Setting, string Value, string LoadedValue);

    public sealed record ConfigSaveOutcome(List<ConfigChange> ChangedMeanwhile, bool WebAddressChangedMeanwhile, List<VariableChange> VariablesChangedMeanwhile, bool CentralConfigurationsFileChangedMeanwhile)
    {
        public List<ConfigOrderChange> OrdersChangedMeanwhile { get; init; } = [];

        public List<FolderSettingChange> FolderSettingsChangedMeanwhile { get; init; } = [];

        public List<RateSettingChange> RateSettingsChangedMeanwhile { get; init; } = [];

        public bool LibraryDatabaseFileChangedMeanwhile { get; init; }

        public bool LibraryBackupFolderChangedMeanwhile { get; init; }

        // What the change of the library's place did, null without one
        public LibraryPlaceChangeType? LibraryPlaceChange { get; init; }
    }

    // The configurations file as it was before its last save, which the save kept beside it: its configurations when it loads,
    // else its error, and the fingerprints of both files, to tell when bringing it back whether another program changed them
    public sealed record PreviousVersion(string Path, DateTime SavedTime, AppConfig? Configurations, string? Error, string FileFingerprint, string Fingerprint)
    {
        public string SavedTimeText => SavedTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    }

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
        private readonly Platform platform;
        private readonly string appFolderPath;
        private readonly string? configFilePath;
        private string? configPath;
        private AppConfig? current;
        private DateTime loadedWriteTime;
        private long loadedLength;

        public ConfigService(Platform platform, string appFolderPath, string? configFilePath)
        {
            ArgumentNullException.ThrowIfNull(platform);
            ArgumentException.ThrowIfNullOrWhiteSpace(appFolderPath);
            this.platform = platform;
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

        // The program's, which a first start copies, and other installs can copy configurations from
        public string InitialFilePath => Path.Combine(appFolderPath, InitialFileName);

        // A -configfile, which the setting doesn't change
        public string? GivenFilePath => configFilePath;

        private string SettingsPath => Path.Combine(appFolderPath, SettingsFileName);

        // Without appsettings.json it's an error, not the system's place, so a test copy never reaches the user's real file
        private JObject ReadSettings()
        {
            var settingsPath = SettingsPath;
            if (!File.Exists(settingsPath)) throw new FileNotFoundException($"The settings file doesn't exist: {settingsPath}", settingsPath);
            try
            {
                return JObject.Parse(File.ReadAllText(settingsPath, Encoding.UTF8), new JsonLoadSettings() { CommentHandling = CommentHandling.Load });
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"The settings file {settingsPath} isn't valid JSON: {ex.Message}", ex);
            }
        }

        private static string? PathSettingOf(JObject settings, string settingsPath, string setting)
        {
            var value = settings.GetValue(setting, StringComparison.OrdinalIgnoreCase);
            if (value == null || value.Type == JTokenType.Null) return null;
            if (value.Type != JTokenType.String) throw new InvalidDataException($"The settings file {settingsPath} has an error: {setting} has to be a path in quotes.");
            return (string)value!;
        }

        // As written in appsettings.json, e.g. relative, or null without one
        public string? FileSettingValue => PathSettingOf(ReadSettings(), SettingsPath, FileSetting);

        private string SettingsFilePath()
        {
            try
            {
                return PathOfSetting(FileSettingValue);
            }
            catch (ArgumentException ex)
            {
                throw new InvalidDataException($"The settings file {SettingsPath} has an error in {FileSetting}: {ex.Message}", ex);
            }
        }

        // The configurations file the setting names: empty for the one in the system's place, a relative path is in the app folder
        public string PathOfSetting(string? setting)
        {
            if (string.IsNullOrWhiteSpace(setting))
            {
                // None e.g. for a Linux service without a home folder
                var systemFolderPath = platform.ApplicationDataFolderPath;
                if (string.IsNullOrEmpty(systemFolderPath)) throw new DirectoryNotFoundException($"This system has no place for the user's settings, so {FileSetting} has to name the configurations file in {SettingsPath}.");
                return Path.Combine(systemFolderPath, "FDR", FileName);
            }
            return FilePathOf(setting, "the configurations file", FileName);
        }

        private string FilePathOf(string setting, string file, string fileName)
        {
            var filePath = Path.GetFullPath(Path.Combine(appFolderPath, setting));
            if (!Path.EndsInDirectorySeparator(filePath) && !Directory.Exists(filePath)) return filePath;
            var folderPath = Path.TrimEndingDirectorySeparator(filePath);
            throw new ArgumentException($"{folderPath} is a folder, but it has to be {file} itself, e.g. {Path.Combine(folderPath, fileName)}.");
        }

        public const string LibraryFileName = LibraryDatabase.FileName;

        public string LibraryPath => PathOfSetting(nameof(AppConfig.LibraryDatabaseFile), () => LibraryPathOf(Current.LibraryDatabaseFile));

        // Null without a backup folder
        public LibraryBackup? LibraryBackup => PathOfSetting(nameof(AppConfig.LibraryBackupFolder), () => LibraryBackupFolderOf(Current.LibraryBackupFolder)) is { } folder ? new LibraryBackup(LibraryPath, folder) : null;

        public LibraryStart LibraryStart => new(LibraryPath, LibraryBackup);

        private T PathOfSetting<T>(string setting, Func<T> path)
        {
            try
            {
                return path();
            }
            catch (ArgumentException exception)
            {
                throw new InvalidDataException($"The configurations file {ConfigPath} has an error in {setting}: {exception.Message}", exception);
            }
        }

        // The folder the setting names, null for none. Without a look at it, so it never waits for the NAS.
        public static string? LibraryBackupFolderOf(string? setting)
        {
            if (string.IsNullOrWhiteSpace(setting)) return null;
            var path = setting.Trim();
            return Path.IsPathFullyQualified(path) ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)) : throw new ArgumentException($"The database backup folder \"{path}\" isn't a full path: write it with its drive or share.");
        }

        // The library's file the setting names: empty for library.db in the system's place for this computer's own data
        public string LibraryPathOf(string? setting)
        {
            if (string.IsNullOrWhiteSpace(setting))
            {
                if (string.IsNullOrEmpty(platform.LocalApplicationDataFolderPath)) throw new DirectoryNotFoundException("This system has no place for the library database: choose one on the Settings page's General tab.");
                return Path.Combine(platform.LocalApplicationDataFolderPath, "FDR", LibraryDatabase.FileName);
            }
            var path = setting.Trim();
            if (!Path.IsPathFullyQualified(path)) throw new ArgumentException($"The library database \"{path}\" isn't a full path: write it with its drive.");
            return FilePathOf(path, "the library database", LibraryDatabase.FileName);
        }

        // As a setting that can't be read has no library to copy
        private string? LibraryPathIfAny(string? setting)
        {
            try
            {
                return LibraryPathOf(setting);
            }
            catch (Exception exception) when (exception is ArgumentException or IOException)
            {
                return null;
            }
        }

        // What a save would do with the library, for the page while it's typed
        public LibraryPlaceChangeType LibraryPlaceChangeTo(string? setting, string? loadedSetting) => LibraryPlaceChange.TypeOf(LibraryPathIfAny(loadedSetting), LibraryPathOf(setting));

        // The configurations are copied to a new place without a file, under both files' locks, so the copy is a whole saved
        // file, and only when they load, as every write is checked; a file there is used as it is. The old file stays. A
        // -configfile stays in use.
        public void ChangeFileSetting(string? setting)
        {
            setting = string.IsNullOrWhiteSpace(setting) ? "" : setting.Trim();
            lock (sync)
            {
                var newPath = PathOfSetting(setting);
                var settingsPath = SettingsPath;
                var settings = ReadSettings();
                string? oldPath;
                try
                {
                    oldPath = PathOfSetting(PathSettingOf(settings, settingsPath, FileSetting));
                }
                catch (ArgumentException)
                {
                    oldPath = null;
                }

                if (oldPath != null && !PathsAreSame(oldPath, newPath) && File.Exists(oldPath) && !File.Exists(newPath))
                {
                    using (ConfigLock.Take(oldPath, ConfigLock.LeftoverAge))
                    using (ConfigLock.Take(newPath, ConfigLock.LeftoverAge))
                    {
                        if (!File.Exists(newPath))
                        {
                            var content = File.ReadAllBytes(oldPath);
                            try
                            {
                                AppConfig.Parse(TextOf(content), oldPath, AppConfig.ErrorStartOf(oldPath));
                            }
                            catch (InvalidDataException ex)
                            {
                                throw new InvalidDataException($"The configurations can't be copied to {newPath}: {ex.Message}", ex);
                            }
                            WriteWhole(content, newPath);
                        }
                    }
                }

                var property = settings.Properties().FirstOrDefault(found => string.Equals(found.Name, FileSetting, StringComparison.OrdinalIgnoreCase));
                if (property != null)
                    property.Value = setting;
                else
                    settings.Add(FileSetting, setting);
                var temporaryPath = TemporaryPathOf(settingsPath);
                try
                {
                    File.WriteAllText(temporaryPath, settings.ToString(Formatting.Indented), new UTF8Encoding(false));
                    MoveOver(temporaryPath, settingsPath);
                }
                finally
                {
                    if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
                }

                configPath = null;
                current = null;
            }
        }

        // Linux's file names differ in letter case, Windows' don't
        internal static bool PathsAreSame(string first, string second)
        {
            return string.Equals(first, second, OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }

        // Through a temporary file, so the name never points to half a file
        private static void CopyWhole(string sourcePath, string path)
        {
            var temporaryPath = TemporaryPathOf(path);
            try
            {
                File.Copy(sourcePath, temporaryPath);
                File.Move(temporaryPath, path, false);
            }
            finally
            {
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            }
        }

        // The content as it was checked, so a change made meanwhile by hand isn't written unchecked
        private static void WriteWhole(byte[] content, string path)
        {
            var temporaryPath = TemporaryPathOf(path);
            try
            {
                File.WriteAllBytes(temporaryPath, content);
                File.Move(temporaryPath, path, false);
            }
            finally
            {
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            }
        }

        // As File.ReadAllText reads it, with or without a byte order mark
        internal static string TextOf(byte[] content)
        {
            using var reader = new StreamReader(new MemoryStream(content), Encoding.UTF8, true);
            return reader.ReadToEnd();
        }

        private static string FingerprintOf(byte[] content) => Convert.ToHexString(SHA256.HashData(content));

        private static byte[]? ContentIfThere(string path) => File.Exists(path) ? File.ReadAllBytes(path) : null;

        // Where a save keeps the file before it (see Swap)
        public static string BackupPathOf(string path) => path + ".bak";

        // The configurations file's own; null leaves the web the one in appsettings.json or ASP.NET Core's (DefaultWebAddress)
        public string? WebAddress => WebAddressSetting.AddressOf(ReadWhenNotBusy(EnsureConfigFile(), ParseFile));

        // Without the configurations file's own
        public string DefaultWebAddress => WebStart.AddressOf(null, ReadSettings());

        // The configurations file's own, as written; null without one
        public string? CentralConfigurationsFile => ConfigSync.SettingOf(ReadWhenNotBusy(EnsureConfigFile(), ParseFile));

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

        // With the central file the configurations file names, if it names one
        public ConfigSyncOutcome Sync()
        {
            string path;
            try
            {
                path = EnsureConfigFile();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // Reading the configurations tells it
                return new ConfigSyncOutcome(ConfigSyncType.Failed, null, [], [], null, error.Message);
            }
            return ConfigSync.Run(path);
        }

        // Nulls left out, so a setting gone from the program (kept private for its message) isn't written
        private static readonly JsonSerializer writer = JsonSerializer.Create(new JsonSerializerSettings() { NullValueHandling = NullValueHandling.Ignore });

        private static readonly TimeSpan busyPause = TimeSpan.FromMilliseconds(50);
        private const int busyAttempts = 100;

        // Of a configuration as it was loaded, to tell at its save whether another program changed it meanwhile
        public static string Fingerprint(ConfigPartBase configuration)
        {
            var text = JsonOf(configuration).ToString(Formatting.None);
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        }

        // As the configurations file holds it
        internal static JObject JsonOf(ConfigPartBase configuration) => JObject.FromObject(configuration, writer);

        // Replaces only the given entry, so the others and what the program doesn't know stay as they are. A new name is saved
        // with no fingerprint, and only while it's free.
        public ConfigSaveResult Save(string section, string name, ConfigPartBase configuration, string? loadedFingerprint)
        {
            ArgumentNullException.ThrowIfNull(configuration);
            return Save([new ConfigChange(section, name, configuration, loadedFingerprint)]).Count == 0 ? ConfigSaveResult.Saved : ConfigSaveResult.ChangedMeanwhile;
        }

        public List<ConfigChange> Save(IReadOnlyCollection<ConfigChange> changes)
        {
            return Save(changes, null).ChangedMeanwhile;
        }

        public ConfigSaveOutcome Save(IReadOnlyCollection<ConfigChange> changes, WebAddressChange? webAddress)
        {
            return Save(changes, webAddress, []);
        }

        public ConfigSaveOutcome Save(IReadOnlyCollection<ConfigChange> changes, WebAddressChange? webAddress, IReadOnlyCollection<VariableChange> variables)
        {
            return Save(changes, webAddress, variables, null);
        }

        public ConfigSaveOutcome Save(IReadOnlyCollection<ConfigChange> changes, WebAddressChange? webAddress, IReadOnlyCollection<VariableChange> variables, CentralConfigurationsFileChange? centralFile)
        {
            return Save(changes, webAddress, variables, centralFile, []);
        }

        public ConfigSaveOutcome Save(IReadOnlyCollection<ConfigChange> changes, WebAddressChange? webAddress, IReadOnlyCollection<VariableChange> variables, CentralConfigurationsFileChange? centralFile, IReadOnlyCollection<ConfigOrderChange> orders)
        {
            return Save(changes, webAddress, variables, centralFile, orders, []);
        }

        public ConfigSaveOutcome Save(IReadOnlyCollection<ConfigChange> changes, WebAddressChange? webAddress, IReadOnlyCollection<VariableChange> variables, CentralConfigurationsFileChange? centralFile, IReadOnlyCollection<ConfigOrderChange> orders, IReadOnlyCollection<FolderSettingChange> folderSettings)
        {
            return Save(changes, webAddress, variables, centralFile, orders, folderSettings, []);
        }

        public ConfigSaveOutcome Save(IReadOnlyCollection<ConfigChange> changes, WebAddressChange? webAddress, IReadOnlyCollection<VariableChange> variables, CentralConfigurationsFileChange? centralFile, IReadOnlyCollection<ConfigOrderChange> orders, IReadOnlyCollection<FolderSettingChange> folderSettings, IReadOnlyCollection<RateSettingChange> rateSettings)
        {
            return Save(changes, webAddress, variables, centralFile, orders, folderSettings, rateSettings, null, null);
        }

        // The changes go into one write, or none of them: the ones whose entries or variables another program changed meanwhile
        // (a new name taken) are returned then, and so is a web address, a central configurations file, a library's file or backup
        // folder, a folder setting or a setting of Measure's changed meanwhile, and an order of the configurations both know. An entry
        // or variable deleted meanwhile needs no delete, and one added meanwhile comes after the ones ordered. A configuration an
        // import's actions name, or a variable it has, isn't deleted unless the import goes too, so the file never names one it
        // hasn't got.
        public ConfigSaveOutcome Save(IReadOnlyCollection<ConfigChange> changes, WebAddressChange? webAddress, IReadOnlyCollection<VariableChange> variables, CentralConfigurationsFileChange? centralFile, IReadOnlyCollection<ConfigOrderChange> orders, IReadOnlyCollection<FolderSettingChange> folderSettings, IReadOnlyCollection<RateSettingChange> rateSettings, LibraryDatabaseFileChange? libraryDatabaseFile, LibraryBackupFolderChange? libraryBackupFolder)
        {
            ArgumentNullException.ThrowIfNull(changes);
            ArgumentNullException.ThrowIfNull(rateSettings);
            foreach (var rateSetting in rateSettings)
            {
                var field = RateSettingFields.Of(rateSetting.Setting) ?? throw new ArgumentException($"{rateSetting.Setting} isn't a setting of Measure's.", nameof(rateSettings));
                if (!field.Fits(rateSetting.Value) || !field.Fits(rateSetting.LoadedValue)) throw new ArgumentException($"A value given for {rateSetting.Setting} isn't of its type.", nameof(rateSettings));
            }
            if (rateSettings.GroupBy(change => change.Setting).Any(same => same.Count() > 1)) throw new ArgumentException("A save can change a setting of Measure's only once.", nameof(rateSettings));
            ArgumentNullException.ThrowIfNull(variables);
            ArgumentNullException.ThrowIfNull(orders);
            ArgumentNullException.ThrowIfNull(folderSettings);
            foreach (var folderSetting in folderSettings)
                if (AppConfig.FolderNameErrorOf(folderSetting.Setting, folderSetting.Value) is string folderError) throw new ArgumentException(folderError, nameof(folderSettings));
            if (folderSettings.GroupBy(change => change.Setting).Any(same => same.Count() > 1)) throw new ArgumentException("A save can change a folder setting only once.", nameof(folderSettings));
            foreach (var order in orders)
            {
                if (order.Section != nameof(AppConfig.Variables) && !AppConfig.Sections.Contains(order.Section, StringComparer.Ordinal)) throw new ArgumentException($"{order.Section} isn't a section of configurations, nor the variables.", nameof(orders));
                if (order.Names.Distinct(StringComparer.FromComparison(NameComparisonOf(order.Section))).Count() != order.Names.Count) throw new ArgumentException($"An order of {order.Section} names one more than once.", nameof(orders));
            }
            if (orders.GroupBy(order => order.Section).Any(same => same.Count() > 1)) throw new ArgumentException("A save can order a section only once.", nameof(orders));
            foreach (var change in changes)
            {
                var type = AppConfig.ConfigurationTypeOf(change.Section);
                if (change.Configuration == null && change.LoadedFingerprint == null) throw new ArgumentException($"Deleting {change.Name} needs its fingerprint as it was loaded.", nameof(changes));
                if (change.Configuration != null && change.Configuration.GetType() != type) throw new ArgumentException($"A {change.Configuration.GetType().Name} can't be saved into {change.Section}.", nameof(changes));
            }
            if (changes.GroupBy(change => (change.Section, change.Name)).Any(same => same.Count() > 1)) throw new ArgumentException("A save can change an entry only once.", nameof(changes));
            if (variables.GroupBy(change => change.Name, StringComparer.OrdinalIgnoreCase).Any(same => same.Count() > 1)) throw new ArgumentException("A save can change a variable only once, in any letter case.", nameof(variables));
            var address = string.IsNullOrWhiteSpace(webAddress?.Address) ? null : webAddress.Address.Trim();
            var error = WebAddressSetting.ErrorOf(address);
            if (error != null) throw new ArgumentException(error);
            var centralPath = string.IsNullOrWhiteSpace(centralFile?.Path) ? null : centralFile.Path.Trim();
            if (centralPath != null && ConfigSync.SettingErrorOf(centralPath, ConfigPath) is string centralError) throw new ArgumentException(centralError);

            _ = LibraryBackupFolderOf(libraryBackupFolder?.Path);
            // Before the configurations file is locked, as copying a large library takes a while
            using var libraryPlaceChange = libraryDatabaseFile == null ? null : LibraryPlaceChange.Prepare(LibraryPathIfAny(libraryDatabaseFile.LoadedPath), LibraryPathOf(libraryDatabaseFile.Path));

            var path = EnsureConfigFile();
            using (var fileLock = ConfigLock.Take(path, ConfigLock.LeftoverAge))
            {
                var file = ParseFile(path);
                var formatVersion = (int?)file["FormatVersion"] ?? 1;
                if (formatVersion > AppConfig.CurrentFormatVersion) throw AppConfig.NewerFormat(path, formatVersion);

                var ordersChangedMeanwhile = orders.Where(order => OrderChangedMeanwhile(file[order.Section] as JObject, order)).ToList();
                var changedMeanwhile = new List<ConfigChange>();
                var anyChange = false;
                foreach (var change in changes)
                {
                    var entries = file[change.Section] as JObject;
                    var entry = entries?[change.Name];
                    if (change.Configuration == null && entry == null) continue;
                    if (FingerprintOf(entry, AppConfig.ConfigurationTypeOf(change.Section)) != change.LoadedFingerprint)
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
                var variablesChangedMeanwhile = new List<VariableChange>();
                foreach (var change in variables)
                {
                    var entry = (file["Variables"] as JObject)?.Properties().FirstOrDefault(property => string.Equals(property.Name, change.Name, StringComparison.OrdinalIgnoreCase));
                    if (change.Value == null && entry == null) continue;
                    if (ValueOrNone(entry) != ValueOrNone(change.LoadedValue))
                    {
                        variablesChangedMeanwhile.Add(change);
                        continue;
                    }
                    // None deletes it, also one loaded without a value; an empty value is written as none
                    if (change.Value == null)
                    {
                        entry!.Remove();
                        anyChange = true;
                        continue;
                    }
                    var value = AppConfig.IsWithoutValue(change.Value) ? JValue.CreateNull() : new JValue(change.Value);
                    if (entry == null)
                        VariablesOf(file).Add(change.Name, value);
                    else if (JToken.DeepEquals(entry.Value, value))
                        continue;
                    else
                        entry.Value = value;
                    anyChange = true;
                }
                var webAddressChangedMeanwhile = false;
                if (webAddress != null)
                {
                    var savedAddress = WebAddressSetting.AddressOf(file);
                    if (savedAddress != webAddress.LoadedAddress)
                        webAddressChangedMeanwhile = true;
                    else if (savedAddress != address)
                    {
                        WebAddressSetting.SetInto(file, address);
                        anyChange = true;
                    }
                }
                var centralFileChangedMeanwhile = false;
                var centralFileChanged = false;
                if (centralFile != null)
                {
                    var savedCentralPath = ConfigSync.SettingOf(file);
                    if (savedCentralPath != (string.IsNullOrWhiteSpace(centralFile.LoadedPath) ? null : centralFile.LoadedPath.Trim()))
                        centralFileChangedMeanwhile = true;
                    else if (savedCentralPath != centralPath)
                    {
                        ConfigSync.SetInto(file, centralPath);
                        centralFileChanged = anyChange = true;
                    }
                }
                // Whether another program changed it meanwhile
                bool SetPath(string setting, string? path, string? loadedPath)
                {
                    static string? Written(string? path) => string.IsNullOrWhiteSpace(path) ? null : path.Trim();
                    var saved = AppConfig.PathSettingOf(file, setting);
                    if (saved != Written(loadedPath)) return true;
                    if (saved == Written(path)) return false;
                    AppConfig.SetPathSettingInto(file, setting, Written(path));
                    anyChange = true;
                    return false;
                }
                var libraryDatabaseFileChangedMeanwhile = libraryDatabaseFile != null && SetPath(nameof(AppConfig.LibraryDatabaseFile), libraryDatabaseFile.Path, libraryDatabaseFile.LoadedPath);
                var libraryBackupFolderChangedMeanwhile = libraryBackupFolder != null && SetPath(nameof(AppConfig.LibraryBackupFolder), libraryBackupFolder.Path, libraryBackupFolder.LoadedPath);
                foreach (var order in orders)
                    if (file[order.Section] is JObject entries && Ordered(entries, order.Names, NameComparisonOf(order.Section))) anyChange = true;
                // Written only when changed, so a file without the RAW folder's setting keeps having the RAWs in RAW
                var folderSettingsChangedMeanwhile = new List<FolderSettingChange>();
                foreach (var change in folderSettings)
                {
                    var saved = AppConfig.FolderSettingOf(file, change.Setting);
                    if (saved != change.LoadedValue)
                        folderSettingsChangedMeanwhile.Add(change);
                    else if (saved != change.Value)
                    {
                        AppConfig.SetFolderSettingInto(file, change.Setting, change.Value);
                        anyChange = true;
                    }
                }
                // As the folder settings, a setting set back to its default written too, so it stays so when the default changes
                var rateSettingsChangedMeanwhile = new List<RateSettingChange>();
                foreach (var change in rateSettings)
                {
                    var field = RateSettingFields.Of(change.Setting)!;
                    var setting = $"{nameof(AppConfig.RateSettings)}.{change.Setting}";
                    var saved = SharedSettings.ValueIn(file, setting);
                    if (!field.Holds(saved, change.LoadedValue))
                        rateSettingsChangedMeanwhile.Add(change);
                    else if (!field.Holds(saved, change.Value))
                    {
                        SharedSettings.SetInto(file, setting, field.TokenOf(change.Value));
                        anyChange = true;
                    }
                }
                if (changedMeanwhile.Count > 0 || variablesChangedMeanwhile.Count > 0 || webAddressChangedMeanwhile || centralFileChangedMeanwhile || ordersChangedMeanwhile.Count > 0 || folderSettingsChangedMeanwhile.Count > 0 || rateSettingsChangedMeanwhile.Count > 0 || libraryDatabaseFileChangedMeanwhile || libraryBackupFolderChangedMeanwhile || !anyChange)
                    return new ConfigSaveOutcome(changedMeanwhile, webAddressChangedMeanwhile, variablesChangedMeanwhile, centralFileChangedMeanwhile) { OrdersChangedMeanwhile = ordersChangedMeanwhile, FolderSettingsChangedMeanwhile = folderSettingsChangedMeanwhile, RateSettingsChangedMeanwhile = rateSettingsChangedMeanwhile, LibraryDatabaseFileChangedMeanwhile = libraryDatabaseFileChangedMeanwhile, LibraryBackupFolderChangedMeanwhile = libraryBackupFolderChangedMeanwhile };
                RefuseDeletingUsed(file, changes, variables, path);

                AppConfig.RaiseFormatVersion(file);
                if (file["FormatVersion"] == null) file.AddFirst(new JProperty("FormatVersion", 1));

                // Checked whole as it's loaded, so no save leaves a file that can't be loaded, nor makes it the backup
                var text = TextOf(file);
                AppConfig.Parse(text, path, $"With the changes, the configurations file {path} would have an error");
                // Before the write, so a write that fails leaves the next sync joining rather than merging with the old base
                if (centralFileChanged) ConfigSync.ForgetLastSync(path);
                WriteUnderLock(text, path, fileLock, true);
                libraryPlaceChange?.Keep();
            }
            return new ConfigSaveOutcome([], false, [], false) { LibraryPlaceChange = libraryPlaceChange?.Type };
        }

        internal static string TextOf(JObject file) => file.ToString(Formatting.Indented);

        // Configurations named exactly, as actions name them; variables in any letter case, as the runs fill them in
        private static StringComparison NameComparisonOf(string section) => section == nameof(AppConfig.Variables) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        // Of the ones both know, as one added or deleted meanwhile changes no order
        private static bool OrderChangedMeanwhile(JObject? entries, ConfigOrderChange order)
        {
            var comparer = StringComparer.FromComparison(NameComparisonOf(order.Section));
            var names = entries?.Properties().Select(entry => entry.Name).ToList() ?? [];
            return !names.Where(name => order.LoadedNames.Contains(name, comparer)).SequenceEqual(order.LoadedNames.Where(name => names.Contains(name, comparer)), comparer);
        }

        // The ones named in that order, the others after them as they were; whether that moved any
        private static bool Ordered(JObject entries, IReadOnlyList<string> names, StringComparison comparison)
        {
            var ordered = names.Select(name => entries.Property(name, comparison)).OfType<JProperty>().Concat(entries.Properties()).Distinct().ToList();
            if (ordered.SequenceEqual(entries.Properties())) return false;
            entries.RemoveAll();
            foreach (var entry in ordered) entries.Add(entry);
            return true;
        }

        // Written beside it and swapped in, so no reader sees half a file, under the lock the caller holds; the file before it
        // kept as the backup unless it's to be left without one
        internal static void WriteUnderLock(string text, string path, ConfigLock fileLock, bool keepBackup)
        {
            var temporaryPath = TemporaryPathOf(path);
            try
            {
                File.WriteAllText(temporaryPath, text, new UTF8Encoding(false));
                if (File.Exists(path))
                    Swap(temporaryPath, path, fileLock, keepBackup);
                else
                {
                    if (!fileLock.IsStillOwn()) throw new IOException($"Another program took over saving {path} meanwhile, so this save gave up.");
                    File.Move(temporaryPath, path, false);
                }
            }
            finally
            {
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            }
        }

        internal static JObject ParseFile(string path) => ParseFile(path, AppConfig.ErrorStartOf(path));

        internal static JObject ParseFile(string path, string errorStart)
        {
            try
            {
                return JObject.Parse(File.ReadAllText(path, Encoding.UTF8), new JsonLoadSettings() { CommentHandling = CommentHandling.Load });
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"{errorStart}: {ex.Message}", ex);
            }
        }

        // A value that isn't a text as the file has it, so it never matches a loaded one
        // An empty value as none, as the program reads it
        private static string? ValueOrNone(JProperty? entry) => ValueOrNone(entry?.Value is JValue value ? (string?)value : entry?.Value.ToString(Formatting.None));

        private static string? ValueOrNone(string? value) => AppConfig.IsWithoutValue(value) ? null : value;

        // After the format version, before the settings that use them
        private static JObject VariablesOf(JObject file)
        {
            if (file["Variables"] is JObject variables) return variables;
            variables = new JObject();
            file.Remove("Variables");
            var formatVersion = file.Property("FormatVersion");
            if (formatVersion != null)
                formatVersion.AddAfterSelf(new JProperty("Variables", variables));
            else
                file.AddFirst(new JProperty("Variables", variables));
            return variables;
        }

        // Checked on the file as it would be written, so an import added by the same save, or by another program meanwhile, counts too
        private static void RefuseDeletingUsed(JObject file, IEnumerable<ConfigChange> changes, IEnumerable<VariableChange> variables, string path)
        {
            var deleted = changes.Where(change => change.Configuration == null).ToList();
            var deletedVariables = variables.Where(change => change.Value == null).ToList();
            if (deleted.Count == 0 && deletedVariables.Count == 0) return;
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
                var users = result.ImportConfigsUsing(change.Section, change.Name).ToList();
                if (users.Count == 0) continue;
                var type = change.Section.Substring(0, change.Section.Length - "Configs".Length).ToLowerInvariant();
                throw new InvalidOperationException($"The {type} configuration \"{change.Name}\" can't be deleted, as {UsedBy(users)}.");
            }
            foreach (var change in deletedVariables)
            {
                var users = result.ImportConfigsUsingVariable(change.Name).ToList();
                if (users.Count > 0) throw new InvalidOperationException($"The variable \"{change.Name}\" can't be deleted, as {UsedBy(users)}.");
            }
        }

        internal static string UsedBy(List<string> imports)
        {
            var names = imports.Select(name => $"\"{name}\"").ToList();
            return names.Count == 1 ? $"the import configuration {names[0]} uses it" : $"the import configurations {string.Join(", ", names.Take(names.Count - 1))} and {names[^1]} use it";
        }

        // One step, so the name always points to a whole file. A reader keeps it from being replaced for a moment.
        private static void Swap(string temporaryPath, string path, ConfigLock fileLock, bool keepBackup)
        {
            for (var attempt = 1; ; attempt++)
            {
                if (!fileLock.IsStillOwn()) throw new IOException($"Another program took over saving {path} meanwhile, so this save gave up.");
                try
                {
                    File.Replace(temporaryPath, path, keepBackup ? BackupPathOf(path) : null);
                    return;
                }
                catch (IOException) when (attempt < busyAttempts && File.Exists(path))
                {
                    Thread.Sleep(busyPause);
                }
            }
        }

        // Windows doesn't write a file over one another program has open, e.g. a reader, or a virus scanner for a moment after
        // it was written
        internal static void MoveOver(string temporaryPath, string path)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    File.Move(temporaryPath, path, true);
                    return;
                }
                catch (Exception error) when ((error is IOException or UnauthorizedAccessException) && attempt < busyAttempts && File.Exists(path))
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

        internal static string TemporaryPathOf(string path) => $"{path}.{Guid.NewGuid():N}.tmp";

        // A save's swap can catch a reader, and the lock file tells it's a save. Windows' swap leaves the name free for a moment,
        // and the save may have given its lock back by the time the reader looks, so a file that's back is read again.
        internal static T ReadWhenNotBusy<T>(string path, Func<string, T> read)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return read(path);
                }
                catch (IOException error) when (attempt < busyAttempts && (File.Exists(ConfigLock.PathOf(path)) || (error is FileNotFoundException && File.Exists(path))))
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
                        current = ReadWhenNotBusy(path, AppConfig.Load);
                        loadedWriteTime = file.LastWriteTimeUtc;
                        loadedLength = file.Length;
                    }
                    return current;
                }
            }
        }

        // Null without one. Read as the configurations file is, but never used in its place: only the Settings page brings it
        // back (the user's call).
        public PreviousVersion? FindPreviousVersion()
        {
            var path = ConfigPath;
            var backupPath = BackupPathOf(path);
            var file = ReadWhenNotBusy(path, ContentIfThere);
            var backup = ContentIfThere(backupPath);
            if (file == null || backup == null) return null;
            AppConfig? configurations = null;
            string? error = null;
            try
            {
                configurations = AppConfig.Parse(TextOf(backup), backupPath, AppConfig.ErrorStartOf(backupPath));
            }
            catch (InvalidDataException ex)
            {
                error = ex.Message;
            }
            return new PreviousVersion(backupPath, File.GetLastWriteTime(backupPath), configurations, error, FingerprintOf(file), FingerprintOf(backup));
        }

        // For a configurations file with an error, where its previous version can be brought back, if it loads
        public string? NoteOnPreviousVersion()
        {
            try
            {
                ReadWhenNotBusy(ConfigPath, AppConfig.Load);
                return null;
            }
            catch (InvalidDataException ex) when (!AppConfig.IsNewerFormat(ex))
            {
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                return null;
            }
            try
            {
                var previous = FindPreviousVersion();
                if (previous?.Configurations == null) return null;
                return $"The web's Settings page can bring back the previous version, from {previous.SavedTimeText}.";
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                return null;
            }
        }

        // Under the lock, as a save: the previous version becomes the configurations file again, and the file before it the
        // backup, so nothing is lost. Nothing is done when another program changed either file since they were found. The next
        // sync joins the central file again, as the previous version may be the file before a sync that brought the other
        // computers' changes, which a merge would take back on the NAS too (the user's call).
        public ConfigSaveResult BringBackPreviousVersion(string fileFingerprint, string previousFingerprint)
        {
            var path = ConfigPath;
            var backupPath = BackupPathOf(path);
            using (var fileLock = ConfigLock.Take(path, ConfigLock.LeftoverAge))
            {
                var file = ContentIfThere(path);
                var backup = ContentIfThere(backupPath);
                if (file == null || backup == null || FingerprintOf(file) != fileFingerprint || FingerprintOf(backup) != previousFingerprint) return ConfigSaveResult.ChangedMeanwhile;
                AppConfig.Parse(TextOf(backup), backupPath, AppConfig.ErrorStartOf(backupPath));
                File.Delete(ConfigSync.LastSyncedPathOf(path));
                var temporaryPath = TemporaryPathOf(path);
                try
                {
                    File.WriteAllBytes(temporaryPath, backup);
                    Swap(temporaryPath, path, fileLock, true);
                }
                finally
                {
                    if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
                }
            }
            return ConfigSaveResult.Saved;
        }

        // Under the lock, looking again: a save's swap can leave the name free for a moment, which is no first start
        private void CopyInitialFile(string path)
        {
            var initialPath = InitialFilePath;
            if (!File.Exists(initialPath)) throw new FileNotFoundException($"There's no configurations file {path}, and no initial file {initialPath} to start it from!", path);

            using (ConfigLock.Take(path, ConfigLock.LeftoverAge))
            {
                if (!File.Exists(path)) CopyWhole(initialPath, path);
            }
        }
    }
}
