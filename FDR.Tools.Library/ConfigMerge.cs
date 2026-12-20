using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FDR.Tools.Library
{
    // A configuration both sides changed differently: the central one keeps the name, this computer's is kept beside it
    public sealed record KeptBoth(string Section, string Name, string NameOfThisComputers);

    // A configuration or a variable (its section Variables) one side deleted, kept as import configurations kept use it
    public sealed record DeleteDropped(string Section, string Name, List<string> UsedBy);

    // A folder setting this computer had its own value of, which the central file's took the place of
    public sealed record FolderSettingReplaced(string Setting, string Value, string ValueOfThisComputers);

    // One of Rate's settings this computer had its own value of, which the central file's took the place of, each as JSON
    public sealed record RateSettingReplaced(string Setting, string Value, string ValueOfThisComputers);

    public sealed record ConfigMergeOutcome(JObject Local, JObject Central, List<KeptBoth> KeptBoth, List<DeleteDropped> DeletesDropped)
    {
        // The variables this computer got without a value, which it needs before a run that fills them in
        public List<string> VariablesWithoutValue { get; init; } = [];

        public List<FolderSettingReplaced> FolderSettingsReplaced { get; init; } = [];

        public List<RateSettingReplaced> RateSettingsReplaced { get; init; } = [];
    }

    // This computer's configurations file and the central one, each compared with the central file as of the last sync,
    // configuration by configuration, so what one side changed reaches the other; variable by variable, but only their names;
    // the folder settings and Rate's settings.
    // Each file keeps its own order (the user's call), a new configuration at its end.
    public static class ConfigMerge
    {
        public static ConfigMergeOutcome Merge(JObject local, JObject lastSynced, JObject central, string computer) => Merge(local, lastSynced, central, computer, true);

        // A first sync takes the central file as it is, its order too (the user's call): this computer's file as of the last sync
        // is the file itself, so what it has the central file hasn't is deleted, which the caller keeps aside
        public static ConfigMergeOutcome Join(JObject local, JObject central, string computer) => Merge(local, local, central, computer, false);

        private static ConfigMergeOutcome Merge(JObject local, JObject lastSynced, JObject central, string computer, bool keepLocalOrder)
        {
            ArgumentNullException.ThrowIfNull(local);
            ArgumentNullException.ThrowIfNull(lastSynced);
            ArgumentNullException.ThrowIfNull(central);
            ArgumentException.ThrowIfNullOrWhiteSpace(computer);
            var keptBoth = new List<KeptBoth>();
            var namesInOtherCapitals = new List<NameInOtherCapitals>();
            // Only the configurations, the variables' names, the folder settings and Rate's settings are shared. The rest belongs to
            // the computer: ASP.NET Core's settings (the web's address, its allowed hosts, its logging), the variables' values, the
            // central file's place, the format its program writes; and a newer version's settings are shared by the newer versions,
            // which know them.
            var merged = new OrderedDictionary<string, JObject>(StringComparer.OrdinalIgnoreCase);
            foreach (var section in AppConfig.Sections)
            {
                var (localSection, lastSyncedSection, centralSection) = (ValueOf(local, section), ValueOf(lastSynced, section), ValueOf(central, section));
                if (localSection == null && lastSyncedSection == null && centralSection == null) continue;
                merged[section] = MergeSection(section, localSection as JObject, lastSyncedSection as JObject, centralSection as JObject, computer, keptBoth, namesInOtherCapitals);
            }
            UseCentralNames(merged, namesInOtherCapitals);
            var deletesDropped = KeepWhatImportsUse(merged, lastSynced);
            var (localVariables, centralVariables, withoutValue) = MergeVariables(local, lastSynced, central, merged, deletesDropped);
            var mergedLocal = keepLocalOrder ? InOrderOf(local, merged, keptBoth, namesInOtherCapitals) : merged;
            var (assembledLocal, assembledCentral) = (Assembled(local, mergedLocal, localVariables), Assembled(central, merged, centralVariables));
            var folderSettingsReplaced = MergeFolderSettings(local, lastSynced, central, assembledLocal, assembledCentral, !keepLocalOrder);
            var rateSettingsReplaced = MergeRateSettings(local, lastSynced, central, assembledLocal, assembledCentral, !keepLocalOrder);
            return new ConfigMergeOutcome(assembledLocal, assembledCentral, keptBoth, deletesDropped)
            {
                VariablesWithoutValue = withoutValue,
                FolderSettingsReplaced = folderSettingsReplaced,
                RateSettingsReplaced = rateSettingsReplaced
            };
        }

        // As the program reads them, a missing one as its default, which a file keeps while it has that value. Changed on both
        // sides, the central one is taken, as a configuration keeps its name there; joining takes the central file's. Either way
        // this computer's own value is told, as it decides what Cleanup deletes.
        private static List<FolderSettingReplaced> MergeFolderSettings(JObject local, JObject lastSynced, JObject central, JObject mergedLocal, JObject mergedCentral, bool joining)
        {
            var replaced = new List<FolderSettingReplaced>();
            foreach (var setting in AppConfig.FolderSettings)
            {
                var (here, before, there) = (AppConfig.FolderSettingOf(local, setting), AppConfig.FolderSettingOf(lastSynced, setting), AppConfig.FolderSettingOf(central, setting));
                var value = here == before ? there : there == before ? here : there;
                if (here != value && (joining || here != before)) replaced.Add(new FolderSettingReplaced(setting, value, here));
                if (here != value) AppConfig.SetFolderSettingInto(mergedLocal, setting, value);
                if (there != value) AppConfig.SetFolderSettingInto(mergedCentral, setting, value);
            }
            return replaced;
        }

        // As the folder settings, each setting whole, a limit set's limits together, as they're checked together: changed one on
        // each side, they could make an error
        private static List<RateSettingReplaced> MergeRateSettings(JObject local, JObject lastSynced, JObject central, JObject mergedLocal, JObject mergedCentral, bool joining)
        {
            var replaced = new List<RateSettingReplaced>();
            foreach (var setting in RateSettings.Shared)
            {
                var (here, before, there) = (RateSettings.SettingOf(local, setting), RateSettings.SettingOf(lastSynced, setting), RateSettings.SettingOf(central, setting));
                var value = JToken.DeepEquals(here, before) ? there : JToken.DeepEquals(there, before) ? here : there;
                if (!JToken.DeepEquals(here, value) && (joining || !JToken.DeepEquals(here, before)))
                    replaced.Add(new RateSettingReplaced(setting, value.ToString(Formatting.None), here.ToString(Formatting.None)));
                if (!JToken.DeepEquals(here, value)) RateSettings.SetSettingInto(mergedLocal, setting, value);
                if (!JToken.DeepEquals(there, value)) RateSettings.SetSettingInto(mergedCentral, setting, value);
            }
            return replaced;
        }

        // The merged configurations in the file's order: each where the file has it, one kept twice with the central one first,
        // then the rest as merged, i.e. the new ones in the central file's order
        private static OrderedDictionary<string, JObject> InOrderOf(JObject file, OrderedDictionary<string, JObject> merged, List<KeptBoth> keptBoth, List<NameInOtherCapitals> namesInOtherCapitals)
        {
            var ordered = new OrderedDictionary<string, JObject>(StringComparer.OrdinalIgnoreCase);
            foreach (var (section, configs) in merged)
            {
                var sectionOrdered = new JObject();
                foreach (var name in (ValueOf(file, section) as JObject)?.Properties().Select(config => config.Name) ?? [])
                {
                    if (keptBoth.Find(kept => kept.Section == section && kept.Name == name) is KeptBoth kept)
                    {
                        Take(namesInOtherCapitals.Find(other => other.Section == section && other.Name == name)?.CentralName ?? name);
                        Take(kept.NameOfThisComputers);
                    }
                    else Take(name);
                }
                foreach (var config in configs.Properties()) Take(config.Name);
                ordered[section] = sectionOrdered;

                void Take(string name)
                {
                    if (sectionOrdered.Property(name) == null && configs.Property(name) is JProperty config) sectionOrdered.Add(name, config.Value.DeepClone());
                }
            }
            return ordered;
        }

        // The value a computer that hasn't the variable starts with; a value is never synced after (the user's call). A folder's
        // full path starts without one, as each computer reaches its folders by its own; copying an import configuration from a
        // file brings its variables so too.
        internal static JToken StartingValueOf(JToken value)
        {
            ArgumentNullException.ThrowIfNull(value);
            return value.Type == JTokenType.String && IsFullPath((string)value!) ? JValue.CreateNull() : value.DeepClone();
        }

        // As any system writes it
        internal static bool IsFullPath(string text) => text.StartsWith('\\') || text.StartsWith('/') || text.Length >= 2 && char.IsAsciiLetter(text[0]) && text[1] == ':';

        // The variables a new central file starts with; null without any
        internal static JObject? StartingVariablesOf(JObject file)
        {
            ArgumentNullException.ThrowIfNull(file);
            if (VariablesIn(file) is not JObject variables) return null;
            var starting = new JObject();
            foreach (var variable in variables.Properties()) starting.Add(variable.Name, StartingValueOf(variable.Value));
            return starting;
        }

        private static JObject? VariablesIn(JObject file) => ValueOf(file, nameof(AppConfig.Variables)) as JObject;

        private static JProperty? VariableOf(JObject? variables, string name) => variables?.Properties().FirstOrDefault(variable => string.Equals(variable.Name, name, StringComparison.OrdinalIgnoreCase));

        // Names in any letter case, as the runs fill them in. One added on one side reaches the other, with the value it starts
        // with there, and one deleted on one side is deleted on the other, unless a merged import configuration has it; a
        // variable both sides have keeps each side's value. Null for a file that has none and gets none.
        private static (JObject? Local, JObject? Central, List<string> WithoutValue) MergeVariables(JObject local, JObject lastSynced, JObject central, OrderedDictionary<string, JObject> merged, List<DeleteDropped> deletesDropped)
        {
            var (localVariables, lastSyncedVariables, centralVariables) = (VariablesIn(local), VariablesIn(lastSynced), VariablesIn(central));
            var mergedLocal = (JObject?)localVariables?.DeepClone() ?? new JObject();
            var mergedCentral = (JObject?)centralVariables?.DeepClone() ?? new JObject();
            var withoutValue = new List<string>();
            var names = new[] { localVariables, centralVariables, lastSyncedVariables }.SelectMany(variables => variables?.Properties() ?? []).Select(variable => variable.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var name in names)
            {
                var (here, before, there) = (VariableOf(localVariables, name), VariableOf(lastSyncedVariables, name), VariableOf(centralVariables, name));
                // On both sides each keeps its value; deleted on both, it's gone
                if ((here == null) == (there == null)) continue;
                List<string> usedBy = before == null ? [] : ImportsHaving(merged, name);
                if (here != null)
                {
                    if (before != null && usedBy.Count == 0)
                    {
                        mergedLocal.Remove(here.Name);
                        continue;
                    }
                    var added = before ?? here;
                    mergedCentral.Add(added.Name, StartingValueOf(added.Value));
                    if (before != null) deletesDropped.Add(new DeleteDropped(nameof(AppConfig.Variables), before.Name, usedBy));
                }
                else
                {
                    if (before != null && usedBy.Count == 0)
                    {
                        mergedCentral.Remove(there!.Name);
                        continue;
                    }
                    mergedLocal.Add(there!.Name, there.Value.DeepClone());
                    if (there.Value.Type == JTokenType.Null) withoutValue.Add(there.Name);
                    if (before != null) deletesDropped.Add(new DeleteDropped(nameof(AppConfig.Variables), there.Name, usedBy));
                }
            }
            return (localVariables != null || mergedLocal.Count > 0 ? mergedLocal : null, centralVariables != null || mergedCentral.Count > 0 ? mergedCentral : null, withoutValue);
        }

        // The merged import configurations that have the variable; one the program can't read has none, as the whole file's check
        // tells what's wrong with it
        private static List<string> ImportsHaving(OrderedDictionary<string, JObject> merged, string name)
        {
            var imports = new List<string>();
            if (!merged.TryGetValue(nameof(AppConfig.ImportConfigs), out var importConfigs)) return imports;
            foreach (var import in importConfigs.Properties())
            {
                try
                {
                    if (import.Value.ToObject<ImportConfig>()?.VariablesUsed().Contains(name, StringComparer.OrdinalIgnoreCase) == true) imports.Add(import.Name);
                }
                catch (Exception error) when (error is JsonException or NotImplementedException or ArgumentException)
                {
                    // Not an import configuration this version can read
                }
            }
            return imports;
        }

        // Settings are read in any letter case, as the program reads them
        private static JToken? ValueOf(JObject file, string name) => file.GetValue(name, StringComparison.OrdinalIgnoreCase);

        // The merged value, null if deleted, and whether both sides changed it differently, when the central one is taken
        private static (JToken? Value, bool BothChanged) ThreeWay(JToken? local, JToken? lastSynced, JToken? central)
        {
            if (JToken.DeepEquals(local, central) || JToken.DeepEquals(local, lastSynced)) return (central, false);
            if (JToken.DeepEquals(central, lastSynced)) return (local, false);
            // A change wins over a delete
            if (local == null) return (central, false);
            if (central == null) return (local, false);
            return (central, true);
        }

        private sealed class Entry(string name, JToken value, bool isInCentral, bool isCopy)
        {
            public string Name { get; } = name;
            public JToken Value { get; } = value;
            public bool IsInCentral { get; } = isInCentral;
            public bool IsCopy { get; set; } = isCopy;
        }

        private sealed record NameInOtherCapitals(string Section, string Name, string CentralName);

        // Names compared exactly, as actions name configurations
        private static JObject MergeSection(string section, JObject? local, JObject? lastSynced, JObject? central, string computer, List<KeptBoth> keptBoth, List<NameInOtherCapitals> namesInOtherCapitals)
        {
            local ??= new JObject();
            lastSynced ??= new JObject();
            central ??= new JObject();
            var entries = new List<Entry>();
            foreach (var name in central.Properties().Concat(local.Properties()).Concat(lastSynced.Properties()).Select(property => property.Name).Distinct(StringComparer.Ordinal))
            {
                var (localEntry, centralEntry) = (local[name], central[name]);
                var (value, bothChanged) = ThreeWay(localEntry, lastSynced[name], centralEntry);
                if (value == null) continue;
                entries.Add(new Entry(name, value, centralEntry != null, false));
                if (bothChanged) entries.Add(new Entry(name, localEntry!, false, true));
            }
            // One the central file hasn't, named as one it has in other capitals, would be the same configuration to the pages
            var namesInCentral = entries.Where(entry => entry.IsInCentral).Select(entry => entry.Name).ToList();
            foreach (var entry in entries.Where(entry => !entry.IsInCentral && !entry.IsCopy))
            {
                var centralName = namesInCentral.Find(name => string.Equals(name, entry.Name, StringComparison.OrdinalIgnoreCase));
                if (centralName == null) continue;
                entry.IsCopy = true;
                namesInOtherCapitals.Add(new NameInOtherCapitals(section, entry.Name, centralName));
            }

            var taken = new HashSet<string>(entries.Where(entry => !entry.IsCopy).Select(entry => entry.Name), StringComparer.OrdinalIgnoreCase);
            var merged = new JObject();
            foreach (var entry in entries)
            {
                var value = entry.Value.DeepClone();
                if (!entry.IsCopy)
                {
                    merged.Add(entry.Name, value);
                    continue;
                }
                var copyName = $"{entry.Name} ({computer})";
                for (var number = 2; taken.Contains(copyName); number++) copyName = $"{entry.Name} ({computer} {number})";
                taken.Add(copyName);
                // An import configuration's name is what the pages and the runs show
                if (string.Equals(section, nameof(AppConfig.ImportConfigs), StringComparison.OrdinalIgnoreCase)
                    && value is JObject import && import.Property(nameof(ImportConfig.Name), StringComparison.OrdinalIgnoreCase) is { Value.Type: JTokenType.String } shownName)
                    shownName.Value = (string)shownName.Value! + copyName[entry.Name.Length..];
                merged.Add(copyName, value);
                keptBoth.Add(new KeptBoth(section, entry.Name, copyName));
            }
            return merged;
        }

        // The configurations the merged import configurations' actions name, each with its action; an action the program can't
        // read names none, as the whole file's check tells what's wrong with it
        private static List<(string Import, JObject Action, string Section, string Name)> NamedConfigurations(OrderedDictionary<string, JObject> merged)
        {
            var named = new List<(string Import, JObject Action, string Section, string Name)>();
            if (!merged.TryGetValue(nameof(AppConfig.ImportConfigs), out var importConfigs)) return named;
            foreach (var import in importConfigs.Properties())
            {
                if ((import.Value as JObject)?.GetValue(nameof(ImportConfig.Actions), StringComparison.OrdinalIgnoreCase) is not JArray actions) continue;
                foreach (var action in actions.OfType<JObject>())
                {
                    try
                    {
                        if (action.ToObject<Action>() is { Section: string section, Config: string name }) named.Add((import.Name, action, section, name));
                    }
                    catch (Exception error) when (error is JsonException or NotImplementedException)
                    {
                        // A type gone, or not one at all
                    }
                }
            }
            return named;
        }

        // An import configuration naming one kept under the computer's name takes the central one, the same name to the pages,
        // as when both sides changed it
        private static void UseCentralNames(OrderedDictionary<string, JObject> merged, List<NameInOtherCapitals> namesInOtherCapitals)
        {
            foreach (var (_, action, section, name) in NamedConfigurations(merged))
            {
                var other = namesInOtherCapitals.Find(other => string.Equals(other.Section, section, StringComparison.OrdinalIgnoreCase) && other.Name == name);
                if (other != null) action.Property(nameof(Action.Config), StringComparison.OrdinalIgnoreCase)!.Value = other.CentralName;
            }
        }

        // A configuration an import configuration kept still uses isn't deleted, so the merged file loads. It's one deleted on
        // one side and unchanged on the other, or deleted on both, so it's taken from the last synced file.
        private static List<DeleteDropped> KeepWhatImportsUse(OrderedDictionary<string, JObject> merged, JObject lastSynced)
        {
            var deletesDropped = new List<DeleteDropped>();
            foreach (var (import, _, section, name) in NamedConfigurations(merged))
            {
                var dropped = deletesDropped.Find(delete => delete.Section == section && delete.Name == name);
                if (dropped != null)
                {
                    if (!dropped.UsedBy.Contains(import)) dropped.UsedBy.Add(import);
                    continue;
                }
                if (!merged.TryGetValue(section, out var sectionConfigs) || sectionConfigs.ContainsKey(name)) continue;
                if ((ValueOf(lastSynced, section) as JObject)?[name] is not JToken deleted) continue;
                sectionConfigs.Add(name, deleted.DeepClone());
                deletesDropped.Add(new DeleteDropped(section, name, [import]));
            }
            return deletesDropped;
        }

        // The file with the merged configurations and variables, each section under the file's own spelling, and its own other
        // settings; new variables after the format version, before the settings that use them
        private static JObject Assembled(JObject file, OrderedDictionary<string, JObject> merged, JObject? variables)
        {
            var assembled = new JObject();
            var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in file.Properties())
            {
                if (variables != null && string.Equals(property.Name, nameof(AppConfig.Variables), StringComparison.OrdinalIgnoreCase))
                {
                    if (written.Add(property.Name)) assembled.Add(property.Name, variables.DeepClone());
                }
                else if (!merged.TryGetValue(property.Name, out var section)) assembled.Add(property.Name, property.Value.DeepClone());
                else if (written.Add(property.Name)) assembled.Add(property.Name, section.DeepClone());
            }
            if (variables != null && !written.Contains(nameof(AppConfig.Variables)))
            {
                if (assembled.Property("FormatVersion") is JProperty formatVersion)
                    formatVersion.AddAfterSelf(new JProperty(nameof(AppConfig.Variables), variables.DeepClone()));
                else
                    assembled.AddFirst(new JProperty(nameof(AppConfig.Variables), variables.DeepClone()));
            }
            foreach (var (name, section) in merged)
                if (!written.Contains(name)) assembled.Add(name, section.DeepClone());
            return assembled;
        }
    }
}
