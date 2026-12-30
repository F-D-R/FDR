using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FDR.Tools.Library
{
    internal enum SyncType
    {
        EachSettingOnItsOwn,
        // For settings checked against each other: changed one on each side, they could make an error
        AsOne,
        // Entries added, deleted and renamed, merged by their own code (see ConfigMerge)
        ByName,
        // Never shared, e.g. whether an output is written, as one computer may only measure
        ThisComputersOwn,
    }

    // How the sync shares a class's settings, or a property's, which overrides its class's
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Property)]
    internal sealed class SyncAttribute(SyncType type, string? reason = null) : Attribute
    {
        public SyncType Type { get; } = type;

        // Why a setting is each computer's own, as the pages tell it, e.g. "FastStone is installed on each computer"
        public string? Reason { get; } = reason;
    }

    // A class each of whose properties has to say how it's synced, as one without a mark would be shared, e.g. a folder of this
    // computer's reaching the others
    [AttributeUsage(AttributeTargets.Class)]
    internal sealed class EveryPropertyMarkedForSyncAttribute : Attribute
    {
    }

    // The settings shared with the other computers through the central configurations file, each by its path in the file, e.g.
    // RateSettings.Poses.LikenessPercent, as the Sync marks of the configurations' classes say
    internal static class SharedSettings
    {
        // Worked out on each use, so a property without a mark stops each sync, before anything is written, with the sync's warning
        internal static IReadOnlyList<string> Paths => In(typeof(AppConfig)).ToList();

        // As the nearest mark says, the property's before its class's: a group's settings each on its own, e.g.
        // RateSettings.Poses.LikenessPercent changed here and RateSettings.Poses.TimeWindowSeconds there are both kept
        internal static IEnumerable<string> In(Type group, string start = "")
        {
            bool everyPropertyMarked = group.GetCustomAttribute<EveryPropertyMarkedForSyncAttribute>() != null;
            foreach (var property in group.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                var type = property.PropertyType;
                var mark = property.GetCustomAttribute<SyncAttribute>();
                if (mark == null && everyPropertyMarked)
                    throw new InvalidDataException($"The setting {start}{property.Name} has no mark telling the sync whether it's shared, so this version can't sync the configurations safely.");
                var sync = SyncOf(property);
                if (sync is SyncType.ByName or SyncType.ThisComputersOwn) continue;
                if (sync == SyncType.EachSettingOnItsOwn && type.IsClass && type != typeof(string))
                    foreach (var setting in In(type, $"{start}{property.Name}.")) yield return setting;
                else
                    yield return start + property.Name;
            }
        }

        // As the program reads it, a missing one as its default; one that can't be read as the file has it, which the check of the
        // merged file then names
        internal static JToken ValueIn(JObject file, string setting)
        {
            var names = setting.Split('.');
            var configurations = new AppConfig();
            JToken? written = file;
            foreach (var name in names) written = (written as JObject)?.GetValue(name, StringComparison.OrdinalIgnoreCase);
            if (written != null)
            {
                var given = written.DeepClone();
                foreach (var name in names.Reverse()) given = new JObject(new JProperty(name, given));
                try
                {
                    JsonConvert.PopulateObject(given.ToString(), configurations);
                }
                catch (JsonException)
                {
                    return WithoutTheComputersOwn(written.DeepClone(), setting);
                }
            }
            object? value = configurations;
            foreach (var name in names) value = value!.GetType().GetProperty(name)!.GetValue(value);
            return value == null ? JValue.CreateNull() : WithoutTheComputersOwn(JToken.FromObject(value), setting);
        }

        internal static JToken DefaultOf(string setting) => ValueIn(new JObject(), setting);

        // Over the one the file has in any letter case, else added, with its groups, which take the place of what isn't a group; a
        // setting taken as one keeps the file's own, e.g. the Excel list's on/off
        internal static void SetInto(JObject file, string setting, JToken value)
        {
            var names = setting.Split('.');
            var group = file;
            foreach (var name in names.SkipLast(1)) group = GroupIn(group, name);
            var property = PropertyIn(group, names[^1]);
            var written = value.DeepClone();
            if (written is JObject shared && property?.Value is JObject before)
                written = new JObject(before.Properties().Where(entry => IsTheComputersOwn(entry, setting)).Select(entry => entry.DeepClone()).Concat(shared.Properties().Select(entry => entry.DeepClone())));
            if (property != null)
                property.Value = written;
            else
                group.Add(names[^1], written);
        }

        // A text as it is, e.g. a folder's name, any other as JSON
        internal static string TextOf(JToken value) => value.Type == JTokenType.String ? (string)value! : value.ToString(Formatting.None);

        // The property the setting is read into, e.g. SharpnessLimits for a limit set
        internal static Type? TypeOf(string setting)
        {
            Type? type = typeof(AppConfig);
            foreach (var name in setting.Split('.')) type = type?.GetProperty(name)?.PropertyType;
            return type;
        }

        // As the nearest mark says, the property's before its class's
        private static SyncType SyncOf(PropertyInfo property) =>
            (property.GetCustomAttribute<SyncAttribute>() ?? property.PropertyType.GetCustomAttribute<SyncAttribute>())?.Type ?? SyncType.EachSettingOnItsOwn;

        private static bool IsTheComputersOwn(JProperty entry, string setting) =>
            TypeOf(setting)?.GetProperties(BindingFlags.Public | BindingFlags.Instance).Any(property => SyncOf(property) == SyncType.ThisComputersOwn && string.Equals(property.Name, entry.Name, StringComparison.OrdinalIgnoreCase)) == true;

        // A setting taken as one is compared and written without what's each computer's own, in any letter case
        private static JToken WithoutTheComputersOwn(JToken value, string setting)
        {
            if (value is JObject group)
                foreach (var entry in group.Properties().Where(entry => IsTheComputersOwn(entry, setting)).ToList()) entry.Remove();
            return value;
        }

        private static JObject GroupIn(JObject file, string name)
        {
            var property = PropertyIn(file, name);
            if (property?.Value is JObject group) return group;
            group = new JObject();
            if (property != null)
                property.Value = group;
            else
                file.Add(name, group);
            return group;
        }

        private static JProperty? PropertyIn(JObject group, string name) => group.Properties().FirstOrDefault(property => string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase));
    }
}
