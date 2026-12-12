using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;

namespace FDR.Tools.Library
{
    public enum ConfigOfferType { New, Changed }

    // A configuration's section and name, e.g. one an import's action runs
    public sealed record ConfigReference(string Section, string Name);

    // A setting whose value differs, as the pages show it: none where it isn't set, and a list (e.g. an import's actions) without
    // its values
    public sealed record SettingDifference(string Setting, string? ValueHere, string? ValueInFile, bool IsList);

    // A variable an import configuration has and this computer hasn't, which comes with it: with the value it has there, but
    // without a folder's full path
    public sealed record MissingVariable(string Name, string? Value, bool IsFolderPathLeftBehind);

    // A configuration of the other file that can be copied: missing here, or different here with the settings that differ. An
    // import configuration names the configurations it uses, and the variables missing here.
    public sealed record ConfigOffer(string Section, string Name, ConfigPartBase Configuration, ConfigOfferType Type, IReadOnlyList<SettingDifference> Differences, IReadOnlyList<ConfigReference> Uses, IReadOnlyList<MissingVariable> MissingVariables);

    public sealed record ConfigComparison(List<ConfigOffer> Offers, int SameCount);

    // Copying configurations from another configurations file, e.g. the initial one of a later version (the Settings page)
    public static class ConfigCopy
    {
        // Checked as the configurations file is loaded, its format version too, as every save checks the file whole
        public static AppConfig LoadFile(string path)
        {
            var file = AppConfig.Load(path);
            if (AppConfig.Sections.All(section => file.EntriesOf(section).Count == 0)) throw new InvalidDataException($"There are no configurations to copy in {path}.");
            return file;
        }

        // Names compared exactly, as an import's actions name the configurations
        public static ConfigComparison Compare(AppConfig file, AppConfig here)
        {
            var offers = new List<ConfigOffer>();
            var sameCount = 0;
            foreach (var section in AppConfig.Sections)
            {
                var entriesHere = here.EntriesOf(section);
                foreach (var (name, configuration) in file.EntriesOf(section))
                {
                    var uses = configuration is ImportConfig import ? import.NamedConfigurations() : [];
                    var missingVariables = configuration is ImportConfig importWithVariables ? MissingVariablesOf(importWithVariables, file, here) : [];
                    if (!entriesHere.TryGetValue(name, out var configurationHere))
                        offers.Add(new ConfigOffer(section, name, configuration, ConfigOfferType.New, [], uses, missingVariables));
                    else if (ConfigService.Fingerprint(configurationHere) == ConfigService.Fingerprint(configuration))
                        sameCount++;
                    else
                        offers.Add(new ConfigOffer(section, name, configuration, ConfigOfferType.Changed, DifferencesOf(configurationHere, configuration), uses, missingVariables));
                }
            }
            return new ConfigComparison(offers, sameCount);
        }

        // In any letter case, as a run fills them in, and written as the file's Variables have them
        private static List<MissingVariable> MissingVariablesOf(ImportConfig import, AppConfig file, AppConfig here)
        {
            var missing = new List<MissingVariable>();
            foreach (var used in import.VariablesUsed())
            {
                if (here.Variables.Keys.Any(name => string.Equals(name, used, StringComparison.OrdinalIgnoreCase))) continue;
                var (name, value) = file.Variables.FirstOrDefault(variable => string.Equals(variable.Key, used, StringComparison.OrdinalIgnoreCase));
                var isFolderPath = value != null && ConfigMerge.IsFullPath(value);
                missing.Add(new MissingVariable(name ?? used, isFolderPath ? null : value, isFolderPath));
            }
            return missing;
        }

        // As the configurations file holds them, so a setting this version doesn't know counts too
        private static List<SettingDifference> DifferencesOf(ConfigPartBase here, ConfigPartBase inFile)
        {
            var jsonHere = ConfigService.JsonOf(here);
            var jsonInFile = ConfigService.JsonOf(inFile);
            var differences = new List<SettingDifference>();
            foreach (var name in jsonInFile.Properties().Concat(jsonHere.Properties()).Select(property => property.Name).Distinct())
            {
                var valueHere = jsonHere[name];
                var valueInFile = jsonInFile[name];
                if (JToken.DeepEquals(valueHere, valueInFile)) continue;
                var property = inFile.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
                var setting = property?.GetCustomAttribute<DisplayNameAttribute>()?.DisplayName ?? name;
                if (valueHere is JContainer || valueInFile is JContainer)
                    differences.Add(new SettingDifference(setting, null, null, true));
                else
                    differences.Add(new SettingDifference(setting, TextOf(valueHere, property), TextOf(valueInFile, property), false));
            }
            return differences;
        }

        // As the pages show the value: an enum's by its display name, yes or no for a switch
        private static string? TextOf(JToken? value, PropertyInfo? property)
        {
            if (value is not JValue { Value: object raw }) return null;
            var enumType = property == null ? null : Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            if (enumType != null && enumType.IsEnum && Enum.TryParse(enumType, Convert.ToString(raw, CultureInfo.InvariantCulture), out var enumValue)) return ((Enum)enumValue!).GetDisplayName();
            if (raw is bool switchValue) return switchValue ? "yes" : "no";
            return Convert.ToString(raw, CultureInfo.InvariantCulture);
        }
    }
}
