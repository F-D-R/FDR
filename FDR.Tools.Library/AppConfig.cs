using System.Linq;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using System;

namespace FDR.Tools.Library
{
    public interface IValidatable
    {
        public void Validate();
    }

    [EveryPropertyMarkedForSync]
    public sealed class AppConfig : IValidatable
    {
        // Raised only for a change an older program would misread, not for a new optional setting. Format 2: a variable can be
        // without a value, e.g. a folder's a sync brought, which an older program takes for an error of the file. Format 3: JPG
        // and RAW folders other than the folder itself and RAW, which an older program's Cleanup doesn't follow.
        public const int CurrentFormatVersion = 3;

        public static AppConfig Load(string configPath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(configPath);
            if (!File.Exists(configPath)) throw new FileNotFoundException($"The configurations file {configPath} doesn't exist!", configPath);
            return Parse(File.ReadAllText(configPath, Encoding.UTF8), configPath, ErrorStartOf(configPath));
        }

        internal static string ErrorStartOf(string configPath) => $"The configurations file {configPath} has an error";

        // A configurations file's text, read and checked whole as Load does it, e.g. a file as a save would write it, whose
        // errors start with words of their own
        internal static AppConfig Parse(string text, string configPath, string errorStart)
        {
            FormatVersionOf(text, configPath, errorStart);
            AppConfig? appConfig;
            try
            {
                appConfig = JsonConvert.DeserializeObject<AppConfig>(text);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"{errorStart}: {ex.Message}", ex);
            }
            appConfig ??= new AppConfig();
            try
            {
                appConfig.Validate();
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException($"{errorStart} in {ex.Message}", ex);
            }
            return appConfig;
        }

        // Checked first, as a newer format may be shaped differently, so reading the rest would fail without saying why
        internal static int FormatVersionOf(string text, string configPath, string errorStart)
        {
            int formatVersion;
            try
            {
                formatVersion = JsonConvert.DeserializeObject<FormatVersionOnly>(text)?.FormatVersion ?? 1;
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"{errorStart}: {ex.Message}", ex);
            }
            if (formatVersion > CurrentFormatVersion) throw NewerFormat(configPath, formatVersion);
            if (formatVersion < 1)
                throw new InvalidDataException($"{errorStart}: FormatVersion is {formatVersion}, but the formats start at 1.");
            return formatVersion;
        }

        private const string NewerFormatMark = "NewerFormat";

        internal static InvalidDataException NewerFormat(string configPath, int formatVersion)
        {
            var error = new InvalidDataException($"The configurations file {configPath} was saved by a newer version, in format {formatVersion}, and this version reads up to format {CurrentFormatVersion}. Update to a newer version to use it.");
            error.Data[NewerFormatMark] = formatVersion;
            return error;
        }

        // A newer version's file isn't broken, as a newer program reads it, so its previous version isn't offered in its place
        public static bool IsNewerFormat(Exception exception)
        {
            return exception is InvalidDataException && exception.Data.Contains(NewerFormatMark);
        }

        private sealed class FormatVersionOnly
        {
            public int? FormatVersion { get; set; }
        }

        // To the lowest format that has what the file holds, so the older programs still read one that needs no newer format. A
        // file without a format version is of format 1.
        internal static void RaiseFormatVersion(JObject file)
        {
            ArgumentNullException.ThrowIfNull(file);
            // A RAW folder raw is RAW to an older program too, as Cleanup ignores the letter case
            var needed = FolderSettings.Any(setting => !string.Equals(FolderSettingOf(file, setting), DefaultOf(setting), StringComparison.OrdinalIgnoreCase)) ? 3
                : (file.GetValue(nameof(Variables), StringComparison.OrdinalIgnoreCase) as JObject)?.Properties().Any(variable => variable.Value.Type == JTokenType.Null) == true ? 2 : 1;
            var formatVersion = file.Property("FormatVersion");
            if (formatVersion == null)
            {
                if (needed > 1) file.AddFirst(new JProperty("FormatVersion", needed));
            }
            else if (formatVersion.Value.Type == JTokenType.Integer && (int)formatVersion.Value < needed)
                formatVersion.Value = needed;
        }

        // The configurations are plain data: none of them knows the AppConfig it's in. Whatever runs an import's actions gets
        // the AppConfig and looks up the configurations the actions name (see ActionRunner).
        [Sync(SyncType.ByName)]
        public Dictionary<string, RenameConfig> RenameConfigs { get; } = new();

        [Sync(SyncType.ByName)]
        public Dictionary<string, ResizeConfig> ResizeConfigs { get; } = new();

        [Sync(SyncType.ByName)]
        public Dictionary<string, ConvertConfig> ConvertConfigs { get; } = new();

        [Sync(SyncType.ByName)]
        public Dictionary<string, ImportConfig> ImportConfigs { get; } = new();

        // Named values, e.g. "library" with the folder this computer reaches the photos at: a setting that takes variables has
        // <library> filled in with it, so the configurations can be the same on computers that differ in such values; only their
        // names are shared
        [Sync(SyncType.ByName)]
        public Dictionary<string, string?> Variables { get; } = new();

        // Where the JPGs and the RAWs are within a folder of photos: one folder's name, matched in any letter case, or empty for the
        // folder itself. A file without the RAW folder's setting has the RAWs in RAW, as before the setting; none in the file is
        // empty.
        [Display(Name = "JPG folder")]
        [Sync(SyncType.EachSettingOnItsOwn)]
        public string JpgFolder { get => jpgFolder; set => jpgFolder = value ?? ""; }

        private string jpgFolder = "";

        [Display(Name = "RAW folder")]
        [Sync(SyncType.EachSettingOnItsOwn)]
        public string RawFolder { get => rawFolder; set => rawFolder = value ?? ""; }

        private string rawFolder = "RAW";

        public static readonly IReadOnlyList<string> FolderSettings = [nameof(JpgFolder), nameof(RawFolder)];

        [Sync(SyncType.EachSettingOnItsOwn)]
        public RateSettings RateSettings { get; } = new();

        // Empty for the one in the system's place (see ConfigService.LibraryPath)
        [Sync(SyncType.ThisComputersOwn)]
        public string? LibraryDatabaseFile { get; set; }

        // Empty for no backup of the library's file
        [Sync(SyncType.ThisComputersOwn)]
        public string? LibraryBackupFolder { get; set; }

        // As written, without the spaces around it; null without one
        internal static string? PathSettingOf(JObject file, string setting)
        {
            return (file.GetValue(setting, StringComparison.OrdinalIgnoreCase) as JValue)?.Value is string path && !string.IsNullOrWhiteSpace(path) ? path.Trim() : null;
        }

        // In any letter case, as it's read; a new one after the format version
        internal static void SetPathSettingInto(JObject file, string setting, string? path)
        {
            var property = file.Properties().FirstOrDefault(found => string.Equals(found.Name, setting, StringComparison.OrdinalIgnoreCase));
            if (path == null)
                property?.Remove();
            else if (property != null)
                property.Value = path;
            else if (file.Property("FormatVersion") is JProperty formatVersion)
                formatVersion.AddAfterSelf(new JProperty(setting, path));
            else
                file.AddFirst(new JProperty(setting, path));
        }

        public const string FolderSettingsDescription = "Where the JPGs and the RAWs are within each folder of photos: the name of a folder inside it, e.g. RAW, or empty for the folder itself. Cleanup deletes the RAWs whose JPG was deleted from the JPG folder. " + RawFolderEmptyDescription + " Shared with your other computers through the central configurations file; any other than the JPGs in the folder itself and the RAWs in RAW needs this version or a newer one on each of them.";

        // What Cleanup deletes then, for its help and the Settings page
        public const string RawFolderEmptyDescription = "With the RAW folder empty, every folder with RAWs is a RAW folder, so a RAW without its JPG is deleted in any of them, also where a camera saved JPGs for only some of its RAWs.";

        // E.g. "RAW folder"
        public static string DisplayNameOf(string folderSetting) => PropertyOfFolderSetting(folderSetting).GetCustomAttribute<DisplayAttribute>()!.Name!;

        // As a file without the setting has it
        public static string DefaultOf(string folderSetting) => (string)PropertyOfFolderSetting(folderSetting).GetValue(new AppConfig())!;

        // As the file has it, in the property's name in any letter case, as it's read
        internal static string FolderSettingOf(JObject file, string folderSetting)
        {
            var value = file.GetValue(folderSetting, StringComparison.OrdinalIgnoreCase);
            return value == null ? DefaultOf(folderSetting) : value.Type == JTokenType.Null ? "" : value.ToString();
        }

        // Over the one the file has in any letter case, else after the file's settings
        internal static void SetFolderSettingInto(JObject file, string folderSetting, string value)
        {
            var property = file.Properties().FirstOrDefault(property => string.Equals(property.Name, folderSetting, StringComparison.OrdinalIgnoreCase));
            if (property != null)
                property.Value = value;
            else
                file.Add(folderSetting, value);
        }

        private static PropertyInfo PropertyOfFolderSetting(string folderSetting)
        {
            if (!FolderSettings.Contains(folderSetting, StringComparer.Ordinal)) throw new ArgumentException($"{folderSetting} isn't a folder setting.", nameof(folderSetting));
            return typeof(AppConfig).GetProperty(folderSetting)!;
        }

        private static readonly char[] NotInFolderNames = ['/', '\\', ':', '*', '?', '"', '<', '>', '|'];

        // A name both Windows and Linux take for a folder, as the computers can share the configurations; null for an empty one
        public static string? FolderNameErrorOf(string folderSetting, string? name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var displayName = DisplayNameOf(folderSetting);
            if (name.IndexOfAny(NotInFolderNames) >= 0 || name.Any(char.IsControl))
                return $"The {displayName} has to be one folder's name, without any of {string.Join(" ", NotInFolderNames)}.";
            if (name.Trim() != name || name.EndsWith('.')) return $"The {displayName} can't start or end with a space, nor end with a dot.";
            // As the commands going through the folders below skip them
            if (Common.IsHiddenByName(name)) return $"The {displayName} can't start with a dot, as such a folder is hidden.";
            if (Common.IsSystemFolder(name)) return $"The {displayName} can't be {name}, the system's own folder.";
            return null;
        }

        // An empty value, or one of spaces only, is none, as one emptied on the Settings page was saved before: a run filled
        // <library>/2024 in as /2024
        public static bool IsWithoutValue(string? value) => string.IsNullOrWhiteSpace(value);

        [OnDeserialized]
        private void TakeEmptyValuesForNone(StreamingContext context)
        {
            foreach (var name in Variables.Where(variable => IsWithoutValue(variable.Value)).Select(variable => variable.Key).ToList()) Variables[name] = null;
        }

        private const string WithoutValueMark = "VariableWithoutValue";

        // The variables found in any letter case. "<" and ">" are only a variable's: Windows file names can't have them, so no
        // folder's name is taken for one.
        public string FillInVariables(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            var found = new List<(int Start, int End, KeyValuePair<string, string?> Variable)>();
            foreach (var (start, end, name) in BracketsOf(text))
            {
                if (name == null) throw new InvalidDataException($"\"{text}\" has a \"<\" or \">\" that isn't part of a variable, written as <variable>.");
                var variable = Variables.FirstOrDefault(entry => string.Equals(entry.Key, name, StringComparison.OrdinalIgnoreCase));
                if (variable.Key == null) throw new InvalidDataException($"\"{text}\" has the variable \"{name}\", which isn't one of the Variables! Add it there, or correct the name.");
                found.Add((start, end, variable));
            }
            // After the text's other errors, as the file's check passes a variable without a value
            var withoutValue = found.Select(bracket => bracket.Variable).FirstOrDefault(variable => IsWithoutValue(variable.Value)).Key;
            if (withoutValue != null)
            {
                var error = new InvalidDataException($"\"{text}\" has the variable \"{withoutValue}\", which has no value on this computer: set it on the Settings page's Variables tab.");
                error.Data[WithoutValueMark] = withoutValue;
                throw error;
            }
            var filledIn = new StringBuilder();
            var position = 0;
            foreach (var (start, end, variable) in found)
            {
                filledIn.Append(text, position, start - position).Append(variable.Value);
                position = end;
            }
            return filledIn.Append(text, position, text.Length - position).ToString();
        }

        // Also where another error has it inside: a variable without a value stops only what fills it in, e.g. a run of the
        // import that has it, not the file's check
        public static bool IsVariableWithoutValue(Exception exception)
        {
            for (var error = exception; error != null; error = error.InnerException)
                if (error is InvalidDataException && error.Data.Contains(WithoutValueMark)) return true;
            return false;
        }

        // The variables the text has, each once in any letter case, its errors left out
        public static List<string> VariablesIn(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            return BracketsOf(text).Select(bracket => bracket.Name).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        // A picked folder written with the variable whose folder holds it, e.g. <library>/2024, so the setting works on every computer
        // with its own value: the variable the setting had before, if it holds the folder, else the closest one, then "/", which
        // Windows takes too. Folders are compared by whole names, in any letter case where the file system ignores it; a folder no
        // variable holds is written as it is.
        public string FolderWrittenWithVariable(string folder, string? before)
        {
            ArgumentNullException.ThrowIfNull(folder);
            var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var names = NamesOf(folder);
            var hadBefore = before == null ? [] : VariablesIn(before);
            var holding = Variables.Where(variable => variable.Value != null && (Path.IsPathFullyQualified(variable.Value) || IsDrive(variable.Value)))
                .Select(variable => (variable.Key, variable.Value, Names: NamesOf(variable.Value!)))
                .Where(variable => variable.Names.Count <= names.Count && variable.Names.Select((name, index) => string.Equals(name, names[index], comparison)).All(same => same))
                .OrderByDescending(variable => hadBefore.Contains(variable.Key, StringComparer.OrdinalIgnoreCase))
                .ThenByDescending(variable => variable.Names.Count)
                .FirstOrDefault();
            if (holding.Key == null) return folder;
            var rest = names.Skip(holding.Names.Count).ToList();
            // F: alone is the drive's current folder, so its root gets the "/"
            if (rest.Count == 0 && IsDrive(holding.Value!)) rest.Add("");
            return string.Join("/", rest.Prepend($"<{holding.Key}>"));

            // A drive written without its "\", e.g. F:, which has its folders as F:\ has
            static bool IsDrive(string value) => OperatingSystem.IsWindows() && value.Length == 2 && char.IsAsciiLetter(value[0]) && value[1] == ':';

            // The names of a path's folders, a final separator, also a root's (C:\ or /), adding none
            static List<string> NamesOf(string path)
            {
                char[] separators = [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar];
                return path.TrimEnd(separators).Split(separators).ToList();
            }
        }

        // Each "<" or ">" of the text: a variable's, from its "<" to after its ">", with its name, or another, with none
        private static IEnumerable<(int Start, int End, string? Name)> BracketsOf(string text)
        {
            for (var open = text.IndexOfAny(['<', '>']); open >= 0; )
            {
                var close = text[open] == '<' ? text.IndexOf('>', open + 1) : -1;
                var name = close < 0 ? "" : text[(open + 1)..close];
                var end = close < 0 ? open + 1 : close + 1;
                yield return (open, end, IsVariableName(name) ? name : null);
                open = text.IndexOfAny(['<', '>'], end);
            }
        }

        public const string VariableNameRule = "A variable's name has only letters, digits, \"-\" and \"_\".";

        private static bool IsVariableName(string name) => name.Length > 0 && name.All(character => char.IsLetterOrDigit(character) || character == '-' || character == '_');

        // The import configurations as a run takes them when it starts: copies with their destination roots in this computer's
        // folders. One with a variable that has no value on this computer keeps its variables, so only a run with it stops (see
        // Import).
        public Dictionary<string, ImportConfig> ImportConfigsForRun()
        {
            return ImportConfigs.ToDictionary(entry => entry.Key, entry => CopyForRun(entry.Value), ImportConfigs.Comparer);

            ImportConfig CopyForRun(ImportConfig import)
            {
                try
                {
                    return import.CopyForRun(this);
                }
                catch (InvalidDataException error) when (IsVariableWithoutValue(error))
                {
                    return import.Clone();
                }
            }
        }

        public IEnumerable<string> ImportConfigsUsingVariable(string name)
        {
            return ImportConfigs.Where(import => import.Value.VariablesUsed().Contains(name, StringComparer.OrdinalIgnoreCase)).Select(import => import.Key);
        }

        // The import configurations whose actions name the configuration, e.g. to warn before it's overwritten
        public IEnumerable<string> ImportConfigsUsing(string section, string name)
        {
            return ImportConfigs.Where(import => import.Value.Actions.Any(action => action.Section == section && action.Config == name)).Select(import => import.Key);
        }

        // A copy with the changes made, e.g. for a run with configurations edited on a page but not saved yet; the configurations
        // not changed are the same objects
        public AppConfig With(IReadOnlyCollection<ConfigChange> changes)
        {
            ArgumentNullException.ThrowIfNull(changes);
            foreach (var change in changes)
                if (!Sections.Contains(change.Section, StringComparer.Ordinal)) throw new ArgumentException($"{change.Section} isn't a section of configurations.", nameof(changes));
            var copy = new AppConfig();
            CopyWith(RenameConfigs, copy.RenameConfigs, nameof(RenameConfigs), changes);
            CopyWith(ResizeConfigs, copy.ResizeConfigs, nameof(ResizeConfigs), changes);
            CopyWith(ConvertConfigs, copy.ConvertConfigs, nameof(ConvertConfigs), changes);
            CopyWith(ImportConfigs, copy.ImportConfigs, nameof(ImportConfigs), changes);
            foreach (var (name, value) in Variables) copy.Variables.Add(name, value);
            copy.JpgFolder = JpgFolder;
            copy.RawFolder = RawFolder;
            return copy;
        }

        private static void CopyWith<T>(Dictionary<string, T> entries, Dictionary<string, T> copy, string section, IReadOnlyCollection<ConfigChange> changes) where T : ConfigPartBase
        {
            foreach (var (name, configuration) in entries) copy.Add(name, configuration);
            foreach (var change in changes.Where(change => change.Section == section))
            {
                if (change.Configuration == null)
                    copy.Remove(change.Name);
                else if (change.Configuration.GetType() == typeof(T))
                    copy[change.Name] = (T)change.Configuration;
                else
                    throw new ArgumentException($"A {change.Configuration.GetType().Name} can't be put into {section}.", nameof(changes));
            }
        }

        // The sections of configurations, in the order the Settings page's tabs show them
        public static readonly IReadOnlyList<string> Sections = [nameof(ImportConfigs), nameof(ConvertConfigs), nameof(RenameConfigs), nameof(ResizeConfigs)];

        // E.g. RenameConfig for RenameConfigs
        public static Type ConfigurationTypeOf(string section)
        {
            var type = typeof(AppConfig).GetProperty(section)?.PropertyType;
            if (type == null || !type.IsGenericType || type.GetGenericTypeDefinition() != typeof(Dictionary<,>)) throw new ArgumentException($"{section} isn't a section of configurations.", nameof(section));
            return type.GetGenericArguments()[1];
        }

        public IReadOnlyDictionary<string, ConfigPartBase> EntriesOf(string section)
        {
            return section switch
            {
                nameof(ImportConfigs) => ImportConfigs.ToDictionary(entry => entry.Key, entry => (ConfigPartBase)entry.Value),
                nameof(ConvertConfigs) => ConvertConfigs.ToDictionary(entry => entry.Key, entry => (ConfigPartBase)entry.Value),
                nameof(RenameConfigs) => RenameConfigs.ToDictionary(entry => entry.Key, entry => (ConfigPartBase)entry.Value),
                nameof(ResizeConfigs) => ResizeConfigs.ToDictionary(entry => entry.Key, entry => (ConfigPartBase)entry.Value),
                _ => throw new ArgumentException($"{section} isn't a section of configurations.", nameof(section))
            };
        }

        public void Validate()
        {
            foreach (var folderSetting in FolderSettings)
                if (FolderNameErrorOf(folderSetting, (string)PropertyOfFolderSetting(folderSetting).GetValue(this)!) is string error) throw new InvalidDataException($"{folderSetting}: {error}");
            ValidateVariables();
            RateSettings.Validate();
            ValidateSection(RenameConfigs, nameof(RenameConfigs));
            ValidateSection(ResizeConfigs, nameof(ResizeConfigs));
            ValidateSection(ConvertConfigs, nameof(ConvertConfigs));
            ValidateSection(ImportConfigs, nameof(ImportConfigs));
        }

        // A variable's value is checked where it's filled in, as each setting checks its own; one without a value stops only what
        // fills it in
        private void ValidateVariables()
        {
            var names = new List<string>();
            foreach (var (name, value) in Variables)
            {
                try
                {
                    if (!IsVariableName(name)) throw new InvalidDataException(VariableNameRule);
                    var same = names.FirstOrDefault(other => string.Equals(other, name, StringComparison.OrdinalIgnoreCase));
                    if (same != null) throw new InvalidDataException($"It's the variable \"{same}\" in other capitals.");
                }
                catch (InvalidDataException ex)
                {
                    throw new InvalidDataException($"{nameof(Variables)} \"{name}\": {ex.Message}", ex);
                }
                names.Add(name);
            }
        }

        // Each configuration is checked in this AppConfig (an import's actions name configurations of the other sections).
        // An error names the section and the configuration, so it can be found in the configurations file.
        private void ValidateSection<T>(Dictionary<string, T> configs, string section) where T : ConfigPartBase
        {
            foreach (var config in configs)
            {
                try
                {
                    config.Value.Validate(this);
                }
                catch (InvalidDataException ex)
                {
                    throw new InvalidDataException($"{section} \"{config.Key}\": {ex.Message}", ex);
                }
            }
        }
    }

    public abstract class ConfigPartBase : IValidatable
    {
        // Settings this version doesn't know, e.g. a newer version's, written back when the configuration is saved
        [JsonExtensionData]
        private IDictionary<string, JToken>? OtherSettings { get; set; }

        // What a configuration can check alone. First what's gone from the program but still read from the configurations file,
        // marked [Obsolete] with a message that says what to write instead: a setting it has a value for, or the value of an
        // enum setting. It stops with that message, rather than run without the setting or the value. Not virtual, so no
        // configuration can skip it: its own checks come after.
        public void Validate()
        {
            if (ObsoleteSetting() is ObsoleteAttribute obsolete) throw new InvalidDataException(obsolete.Message);
            ValidateOwnSettings();
        }

        // The configuration's own checks of its settings
        protected abstract void ValidateOwnSettings();

        // What tells the configuration apart from the others of its section at a glance: the web shows it next to its name (in
        // the dropdowns, the Settings page's tabs, an import's actions). None for a part of a configuration (a rule, an action).
        public virtual string? Summary() => null;

        // The Obsolete attribute of a setting gone that has a value (not null or blank text: one gone is kept nullable, and
        // private, so only the configurations file's reader sees it, not the help or the web), or of an enum setting's value; null if
        // none. The getters of the other properties aren't called.
        private ObsoleteAttribute? ObsoleteSetting()
        {
            for (var type = GetType(); type != null && type != typeof(ConfigPartBase); type = type.BaseType)
            {
                foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (property.GetMethod == null || property.GetIndexParameters().Length > 0) continue;
                    var enumType = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
                    if (property.GetCustomAttribute<ObsoleteAttribute>() is ObsoleteAttribute obsolete)
                    {
                        var value = property.GetValue(this);
                        if (value != null && !(value is string text && string.IsNullOrWhiteSpace(text))) return obsolete;
                    }
                    else if (enumType.IsEnum && property.GetValue(this) is object value && Common.ObsoleteOf(enumType, value.ToString()!) is ObsoleteAttribute valueObsolete)
                        return valueObsolete;
                }
            }
            return null;
        }

        // Also checks what depends on the AppConfig the configuration is used in, after Validate(): not virtual either
        public void Validate(AppConfig appConfig)
        {
            ArgumentNullException.ThrowIfNull(appConfig);
            Validate();
            ValidateNamedConfigurations(appConfig);
        }

        // That the configurations the configuration names exist in the AppConfig. Most configurations name none.
        protected virtual void ValidateNamedConfigurations(AppConfig appConfig) { }
    }
}
