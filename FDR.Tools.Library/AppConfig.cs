using System.Linq;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.IO;
using System.Reflection;
using System.Text;
using System;

namespace FDR.Tools.Library
{
    public interface IValidatable
    {
        public void Validate();
    }

    public sealed class AppConfig : IValidatable
    {
        // Raised only for a change an older program would misread, not for a new optional setting
        public const int CurrentFormatVersion = 1;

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
            AppConfig? appConfig;
            try
            {
                // A newer format may be shaped differently, so reading the rest would fail without saying why
                var formatVersion = JsonConvert.DeserializeObject<FormatVersionOnly>(text)?.FormatVersion ?? 1;
                if (formatVersion > CurrentFormatVersion) throw NewerFormat(configPath, formatVersion);
                if (formatVersion < 1)
                    throw new InvalidDataException($"{errorStart}: FormatVersion is {formatVersion}, but the formats start at 1.");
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

        // The configurations are plain data: none of them knows the AppConfig it's in. Whatever runs an import's actions gets
        // the AppConfig and looks up the configurations the actions name (see ActionRunner).
        public Dictionary<string, RenameConfig> RenameConfigs { get; } = new();

        public Dictionary<string, ResizeConfig> ResizeConfigs { get; } = new();

        public Dictionary<string, ConvertConfig> ConvertConfigs { get; } = new();

        public Dictionary<string, ImportConfig> ImportConfigs { get; } = new();

        // The import configurations whose actions name the configuration, e.g. to warn before it's overwritten
        public IEnumerable<string> ImportConfigsUsing(string section, string name)
        {
            return ImportConfigs.Where(import => import.Value.Actions.Any(action => action.Section == section && action.Config == name)).Select(import => import.Key);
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
            ValidateSection(RenameConfigs, nameof(RenameConfigs));
            ValidateSection(ResizeConfigs, nameof(ResizeConfigs));
            ValidateSection(ConvertConfigs, nameof(ConvertConfigs));
            ValidateSection(ImportConfigs, nameof(ImportConfigs));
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
