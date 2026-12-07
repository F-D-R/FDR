using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FDR.Tools.Library
{
    // A configuration both sides changed differently: the central one keeps the name, this computer's is kept beside it
    public sealed record KeptBoth(string Section, string Name, string NameOfThisComputers);

    // A configuration one side deleted, kept as import configurations kept use it
    public sealed record DeleteDropped(string Section, string Name, List<string> UsedBy);

    public sealed record ConfigMergeOutcome(JObject Local, JObject Central, List<KeptBoth> KeptBoth, List<DeleteDropped> DeletesDropped);

    // This computer's configurations file and the central one, each compared with the central file as of the last sync,
    // configuration by configuration, so what one side changed reaches the other
    public static class ConfigMerge
    {
        // Each computer's own: its web address, its values of the variables, and the format its program writes
        private static readonly string[] NeverSynced = ["FormatVersion", "Kestrel", nameof(AppConfig.Variables)];

        public static ConfigMergeOutcome Merge(JObject local, JObject lastSynced, JObject central, string computer)
        {
            ArgumentNullException.ThrowIfNull(local);
            ArgumentNullException.ThrowIfNull(lastSynced);
            ArgumentNullException.ThrowIfNull(central);
            ArgumentException.ThrowIfNullOrWhiteSpace(computer);
            var keptBoth = new List<KeptBoth>();
            var namesInOtherCapitals = new List<NameInOtherCapitals>();
            // Settings are read in any letter case, as the program reads them
            var merged = new OrderedDictionary<string, JToken?>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in new[] { central, local, lastSynced }.SelectMany(file => file.Properties()).Select(property => property.Name))
            {
                if (IsNeverSynced(name) || merged.ContainsKey(name)) continue;
                var (localValue, lastSyncedValue, centralValue) = (ValueOf(local, name), ValueOf(lastSynced, name), ValueOf(central, name));
                // Sections of named configurations, also those of a newer version
                merged[name] = new[] { localValue, lastSyncedValue, centralValue }.All(value => value is null or JObject)
                    ? MergeSection(name, localValue as JObject, lastSyncedValue as JObject, centralValue as JObject, computer, keptBoth, namesInOtherCapitals)
                    : ThreeWay(localValue, lastSyncedValue, centralValue).Value?.DeepClone();
            }
            UseCentralNames(merged, namesInOtherCapitals);
            var deletesDropped = KeepWhatImportsUse(merged, lastSynced);
            return new ConfigMergeOutcome(Assembled(local, merged), Assembled(central, merged), keptBoth, deletesDropped);
        }

        private static bool IsNeverSynced(string name) => NeverSynced.Contains(name, StringComparer.OrdinalIgnoreCase);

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
        private static List<(string Import, JObject Action, string Section, string Name)> NamedConfigurations(OrderedDictionary<string, JToken?> merged)
        {
            var named = new List<(string Import, JObject Action, string Section, string Name)>();
            if (!merged.TryGetValue(nameof(AppConfig.ImportConfigs), out var imports) || imports is not JObject importConfigs) return named;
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
        private static void UseCentralNames(OrderedDictionary<string, JToken?> merged, List<NameInOtherCapitals> namesInOtherCapitals)
        {
            foreach (var (_, action, section, name) in NamedConfigurations(merged))
            {
                var other = namesInOtherCapitals.Find(other => string.Equals(other.Section, section, StringComparison.OrdinalIgnoreCase) && other.Name == name);
                if (other != null) action.Property(nameof(Action.Config), StringComparison.OrdinalIgnoreCase)!.Value = other.CentralName;
            }
        }

        // A configuration an import configuration kept still uses isn't deleted, so the merged file loads. It's one deleted on
        // one side and unchanged on the other, or deleted on both, so it's taken from the last synced file.
        private static List<DeleteDropped> KeepWhatImportsUse(OrderedDictionary<string, JToken?> merged, JObject lastSynced)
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
                if (!merged.TryGetValue(section, out var configs) || configs is not JObject sectionConfigs || sectionConfigs.ContainsKey(name)) continue;
                if ((ValueOf(lastSynced, section) as JObject)?[name] is not JToken deleted) continue;
                sectionConfigs.Add(name, deleted.DeepClone());
                deletesDropped.Add(new DeleteDropped(section, name, [import]));
            }
            return deletesDropped;
        }

        // The file with the merged settings, each under the file's own spelling, and its own settings never synced
        private static JObject Assembled(JObject file, OrderedDictionary<string, JToken?> merged)
        {
            var assembled = new JObject();
            var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in file.Properties())
            {
                if (IsNeverSynced(property.Name)) assembled.Add(property.Name, property.Value.DeepClone());
                else if (written.Add(property.Name) && merged[property.Name] is JToken value) assembled.Add(property.Name, value.DeepClone());
            }
            foreach (var (name, value) in merged)
                if (!written.Contains(name) && value != null) assembled.Add(name, value.DeepClone());
            return assembled;
        }
    }
}
