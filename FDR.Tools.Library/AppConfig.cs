using System.Linq;
using System.Collections.Generic;
using Newtonsoft.Json;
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
        // The configurations file's format version, independent of the program's. Raised only for a change an older program
        // would misread: a setting renamed or removed, a value's meaning changed, the structure reshaped. A new optional setting
        // with a default doesn't raise it. A file without one is in the first format, as every file was before it came.
        public const int CurrentFormatVersion = 1;

        // Which file to load is the ConfigService's decision (the one appsettings.json names or a -configfile), so a path is
        // always given and always checked
        public static AppConfig Load(string configPath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(configPath);
            if (!File.Exists(configPath)) throw new FileNotFoundException($"The configurations file {configPath} doesn't exist!", configPath);
            var text = File.ReadAllText(configPath, Encoding.UTF8);
            AppConfig? appConfig;
            try
            {
                // The format first: a newer one may be shaped differently, so reading the rest would only fail without saying why
                var formatVersion = JsonConvert.DeserializeObject<FormatVersionOnly>(text)?.FormatVersion ?? 1;
                if (formatVersion > CurrentFormatVersion)
                    throw new InvalidDataException($"The configurations file {configPath} was saved by a newer version, in format {formatVersion}, and this version reads up to format {CurrentFormatVersion}. Update to a newer version to use it.");
                if (formatVersion < 1)
                    throw new InvalidDataException($"The configurations file {configPath} has an error: FormatVersion is {formatVersion}, but the formats start at 1.");
                appConfig = JsonConvert.DeserializeObject<AppConfig>(text);
            }
            catch (JsonException ex)
            {
                // What the reader can't take, broken JSON or a value of the wrong type (e.g. an action type that doesn't exist), is
                // an error of the file like the ones the validation finds; the reader's message says where it is
                throw new InvalidDataException($"The configurations file {configPath} has an error: {ex.Message}", ex);
            }
            appConfig ??= new AppConfig();
            try
            {
                appConfig.Validate();
            }
            catch (InvalidDataException ex)
            {
                // Says which file to correct: the one appsettings.json names or a -configfile
                throw new InvalidDataException($"The configurations file {configPath} has an error in {ex.Message}", ex);
            }
            return appConfig;
        }

        // Only the format version, read before the rest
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
