using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FDR.Tools.Library
{
    // A setting of Rate's (see RateSettings), e.g. Poses.LikenessPercent, saved over its value as it was loaded; each value as the
    // setting's type has it, null for an empty one
    public sealed record RateSettingChange(string Setting, object? Value, object? LoadedValue);

    // A value a setting can be chosen from, e.g. -1 as "Rejected", as the page's text
    public sealed record RateSettingChoice(string Text, string Words);

    // One of Rate's settings as the pages show it, all from its property's marks
    public sealed class RateSettingField
    {
        private readonly PropertyInfo[] properties;

        internal RateSettingField(PropertyInfo[] properties)
        {
            this.properties = properties;
            var property = properties[^1];
            Setting = string.Join('.', properties.Select(each => each.Name));
            Name = RateSettingFields.NameOf(property);
            Unit = property.GetCustomAttribute<UnitAttribute>()?.Unit;
            Type = property.PropertyType;
            if (property.GetCustomAttribute<RangeAttribute>() is { } range)
            {
                Least = Convert.ToDouble(range.Minimum, CultureInfo.InvariantCulture);
                Most = Convert.ToDouble(range.Maximum, CultureInfo.InvariantCulture);
            }
            Folder = property.GetCustomAttribute<FolderSettingAttribute>() != null;
            if (property.GetCustomAttribute<SyncAttribute>() is { Type: SyncType.ThisComputersOwn } own)
                ThisComputersOwnHelp = $"Kept for this computer alone, not shared through the central configurations file, as {own.Reason}.";
            WindowsOnlyNote = properties.Select(each => each.DeclaringType!.GetCustomAttribute<WindowsOnlyAttribute>()?.Note).LastOrDefault(note => note != null);
            Choices = ChoicesOf(property);
            Help = $"{property.GetCustomAttribute<DisplayAttribute>()?.Description} Default: {WordsOf(ValueIn(new RateSettings()))}.";
        }

        // Under RateSettings, e.g. Poses.LikenessPercent
        public string Setting { get; }

        // E.g. "Likeness"
        public string Name { get; }

        public string? Unit { get; }

        // E.g. "Likeness [%]"
        public string Label => Unit == null ? Name : $"{Name} [{Unit}]";

        // E.g. "Same pose, likeness", as errors and messages name it
        public string FullName => RateSettingFields.FullNameOf(Setting);

        // What it does, and its default
        public string Help { get; }

        public Type Type { get; }

        public bool IsNumber => (Nullable.GetUnderlyingType(Type) ?? Type) is var type && (type == typeof(int) || type == typeof(double));

        public bool IsWholeNumber => (Nullable.GetUnderlyingType(Type) ?? Type) == typeof(int);

        // A number that can be left empty, e.g. Trash below, never Trash then
        public bool CanBeEmpty => Nullable.GetUnderlyingType(Type) != null && Choices.Count == 0;

        public double? Least { get; }

        public double? Most { get; }

        public bool Folder { get; }

        // Why it's this computer's own, for one the central configurations file doesn't share; else null
        public string? ThisComputersOwnHelp { get; }

        // For a setting used on Windows only, e.g. "FastStone's marks are for Windows only, as FastStone is."; else null
        public string? WindowsOnlyNote { get; }

        // The values offered, for one chosen from a list; else empty
        public IReadOnlyList<RateSettingChoice> Choices { get; }

        public string TextIn(RateSettings settings) => TextOf(ValueIn(settings));

        public object? ValueIn(RateSettings settings)
        {
            object? value = settings;
            foreach (var property in properties) value = property.GetValue(value);
            return value;
        }

        internal void SetIn(RateSettings settings, object? value)
        {
            object group = settings;
            foreach (var property in properties.SkipLast(1)) group = property.GetValue(group)!;
            properties[^1].SetValue(group, value);
        }

        // On Windows only for a setting used only there, as a save elsewhere keeps it; its group's on/off while it's on, so a
        // file brought over can be turned off
        public bool CanBeChanged(RateSettings settings, bool windows) =>
            WindowsOnlyNote == null || windows || (ThisComputersOwnHelp != null && Type == typeof(bool) && Equals(ValueIn(settings), true));

        // E.g. a list of files by its name, empty for null
        public string TextOf(object? value) => value is bool on ? (on ? "true" : "false") : Convert.ToString(value, CultureInfo.InvariantCulture)!;

        // The value the page's text stands for, else null with the error, naming the setting as the page does
        public object? ValueOf(string? text, out string? error)
        {
            error = null;
            var given = text?.Trim() ?? "";
            var type = Nullable.GetUnderlyingType(Type) ?? Type;
            if (given.Length == 0 && type != Type) return null;
            if (type == typeof(string)) return given;
            if (type == typeof(bool) && bool.TryParse(given, out var on)) return on;
            if (IsNumber && given.Length == 0)
            {
                error = $"{FullName}: it has to be a number, not empty.";
                return null;
            }
            if (type == typeof(int))
            {
                if (int.TryParse(given, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var whole)) return whole;
                error = $"{FullName}: it has to be a whole number, not \"{given}\".";
                return null;
            }
            if (type == typeof(double))
            {
                if (double.TryParse(given, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)) return number;
                error = $"{FullName}: it has to be a number, not \"{given}\".";
                return null;
            }
            if (type.IsEnum && Enum.GetNames(type).Contains(given, StringComparer.Ordinal)) return Enum.Parse(type, given);
            error = $"{FullName}: it can't be \"{given}\".";
            return null;
        }

        // Of the setting's type, or null for one that can be empty
        internal bool Fits(object? value) => value == null ? Type != (Nullable.GetUnderlyingType(Type) ?? Type) || Type == typeof(string) : value.GetType() == (Nullable.GetUnderlyingType(Type) ?? Type);

        // As the file has it, e.g. a list of files by its name
        internal JToken TokenOf(object? value) => value == null ? JValue.CreateNull() : JToken.FromObject(value);

        // Whether the file's value is this one: one that can't be read is no value
        internal bool Holds(JToken written, object? value)
        {
            try
            {
                return Equals(written.ToObject(Type), value);
            }
            catch (Exception ex) when (ex is JsonException || ex is ArgumentException || ex is FormatException || ex is InvalidCastException || ex is OverflowException)
            {
                return false;
            }
        }

        private static IReadOnlyList<RateSettingChoice> ChoicesOf(PropertyInfo property)
        {
            if (property.DeclaringType == typeof(XmpRatings))
                return XmpRatings.Choices.Select(rating => new RateSettingChoice(TextOfChoice(rating), XmpRatings.WordsOf(rating))).ToList();
            if (property.DeclaringType == typeof(FastStoneMarks))
                return FastStoneMarks.Choices.Select(mark => new RateSettingChoice(TextOfChoice(mark), FastStoneMarks.WordsOf(mark))).ToList();
            if (property.PropertyType.IsEnum)
                return Enum.GetValues(property.PropertyType).Cast<Enum>().Select(choice => new RateSettingChoice(choice.ToString(), DisplayNameOf(choice))).ToList();
            return [];
        }

        private static string TextOfChoice(int? value) => value == null ? "" : value.Value.ToString(CultureInfo.InvariantCulture);

        private static string DisplayNameOf(Enum choice) =>
            choice.GetType().GetField(choice.ToString())!.GetCustomAttribute<DisplayAttribute>()?.Name ?? choice.ToString();

        // As the help says the default, e.g. "10%", "120 s", "off", "the JPGs"
        internal string WordsOf(object? value)
        {
            var text = TextOf(value);
            if (Choices.FirstOrDefault(choice => choice.Text == text) is { } chosen) return value is Enum ? RateSettingFields.LowerFirst(chosen.Words) : chosen.Words;
            return value switch
            {
                null or "" => "empty",
                bool on => on ? "on" : "off",
                string => text,
                _ => Unit == null ? text : Unit == "%" ? $"{text}%" : $"{text} {Unit}",
            };
        }
    }

    // Rate's settings in the order RateSettings has them, its groups' first part the sections the pages show
    public static class RateSettingFields
    {
        public static IReadOnlyList<RateSettingField> All { get; } = FieldsIn(typeof(RateSettings), []).ToList();

        public static RateSettingField? Of(string setting) => All.FirstOrDefault(field => field.Setting == setting);

        // Of a setting or a group, e.g. "Rating limits" for SharpnessLimits, "Tracked eye, face or head" for its first set
        public static string NameOf(string setting) => NameOf(PropertiesOf(setting)[^1]);

        public static string? DescriptionOf(string setting) => PropertiesOf(setting)[^1].GetCustomAttribute<DisplayAttribute>()?.Description;

        // Of an output, e.g. "CSV" for the CSV list, as the Rate page lists the ones turned on
        public static string? ShortNameOf(string setting) => PropertiesOf(setting)[^1].GetCustomAttribute<DisplayAttribute>()?.ShortName;

        // E.g. "Rating limits, tracked eye, face or head" for a limit set, its section's name first
        public static string FullNameOf(string setting)
        {
            var properties = PropertiesOf(setting);
            return string.Join(", ", properties.Select((property, index) => index == 0 ? NameOf(property) : LowerFirst(NameOf(property))));
        }

        // Every error the settings would have with the changes, each naming its setting as the page does, e.g. "Same pose, likeness: it
        // has to be from 0 to 100, not 120."
        public static IReadOnlyList<string> ErrorsWith(RateSettings settings, IEnumerable<RateSettingChange> changes) => With(settings, changes).Errors().Select(PageTextOf).ToList();

        // A copy of the settings with the changes, unchecked, e.g. for a run of its own, the settings themselves left as they are
        public static RateSettings With(RateSettings settings, IEnumerable<RateSettingChange> changes)
        {
            ArgumentNullException.ThrowIfNull(settings);
            ArgumentNullException.ThrowIfNull(changes);
            var changed = JsonConvert.DeserializeObject<RateSettings>(JsonConvert.SerializeObject(settings))!;
            foreach (var change in changes) (Of(change.Setting) ?? throw new ArgumentException($"{change.Setting} isn't a setting of Rate's.", nameof(changes))).SetIn(changed, change.Value);
            return changed;
        }

        // E.g. "RateSettings.Poses.LikenessPercent: It has to be…" as "Same pose, likeness: it has to be…"
        internal static string PageTextOf(string error)
        {
            var colon = error.IndexOf(": ", StringComparison.Ordinal);
            var setting = error[(nameof(RateSettings).Length + 1)..colon];
            return $"{FullNameOf(setting)}: {LowerFirst(error[(colon + 2)..])}";
        }

        // But for an abbreviation, e.g. "AF points in focus"
        internal static string LowerFirst(string text) =>
            text.Length > 1 && char.IsUpper(text[1]) ? text : string.Concat(char.ToLowerInvariant(text[0]).ToString(), text.AsSpan(1));

        internal static string NameOf(PropertyInfo property) => property.GetCustomAttribute<DisplayAttribute>()?.Name ?? property.Name;

        private static PropertyInfo[] PropertiesOf(string setting)
        {
            var properties = new List<PropertyInfo>();
            var type = typeof(RateSettings);
            foreach (var name in setting.Split('.'))
            {
                var property = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance) ?? throw new ArgumentException($"{setting} isn't a setting of Rate's.", nameof(setting));
                properties.Add(property);
                type = property.PropertyType;
            }
            return [.. properties];
        }

        // A group is a class read whole, e.g. a limit set; a setting is one the file sets
        private static IEnumerable<RateSettingField> FieldsIn(Type group, PropertyInfo[] path)
        {
            foreach (var property in group.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.CanWrite) yield return new RateSettingField([.. path, property]);
                else
                    foreach (var field in FieldsIn(property.PropertyType, [.. path, property])) yield return field;
            }
        }
    }
}
