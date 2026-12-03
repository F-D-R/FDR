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
        // The appsettings.json next to the program. AppContext.BaseDirectory, unlike the assembly's location, works in a single-file publish too.
        public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "appsettings.json");

        // Which file to load is the ConfigService's decision (appsettings.json or a -configfile), so a path is always given and always checked
        public static AppConfig Load(string configPath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(configPath);
            if (!File.Exists(configPath)) throw new FileNotFoundException($"Config file not found! ({configPath})", configPath);
            AppConfig? appConfig;
            try
            {
                appConfig = JsonConvert.DeserializeObject<AppConfig>(File.ReadAllText(configPath, Encoding.UTF8));
            }
            catch (JsonException ex)
            {
                // What the reader can't take, broken JSON or a value of the wrong type (e.g. an action type that doesn't exist), is
                // an error of the file like the ones the validation finds; the reader's message says where it is
                throw new InvalidDataException($"The settings file {configPath} has an error: {ex.Message}", ex);
            }
            appConfig ??= new AppConfig();
            try
            {
                appConfig.Validate();
            }
            catch (InvalidDataException ex)
            {
                // Says which file to correct: appsettings.json or another -configfile
                throw new InvalidDataException($"The settings file {configPath} has an error in {ex.Message}", ex);
            }
            return appConfig;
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
        // An error names the section and the configuration, so it can be found in the settings file.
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
        // What a configuration can check alone. First what's gone from the program but still read from the settings file,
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
        // private, so only the settings file's reader sees it, not the help or the web), or of an enum setting's value; null if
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
