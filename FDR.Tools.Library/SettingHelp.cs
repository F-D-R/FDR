using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Newtonsoft.Json;

namespace FDR.Tools.Library
{
    // A setting's help text, on its property. Without configurations it's the text for every configuration that has the
    // setting; with them, the text for those configuration classes only (not their subclasses), where it takes the place of the
    // general one. A configuration that has the property but no text for it (only other configurations' texts) doesn't use the
    // setting, so its help leaves it out. In the text, {X} stands for the quoted values of the enum X, but its obsolete ones, or for
    // the text of the configuration's static property X (e.g. a list worked out from an enum); {E.v} for the enum E's value v and
    // {C.S} for the configuration class C's setting S, in quotes, each as the help's form shows it (see SettingHelpForm).
    [AttributeUsage(AttributeTargets.Property, AllowMultiple = true, Inherited = true)]
    public sealed class SettingDescriptionAttribute : Attribute
    {
        public SettingDescriptionAttribute(string description, params Type[] configurations)
        {
            Description = description;
            Configurations = configurations;
        }

        public string Description { get; }

        public IReadOnlyList<Type> Configurations { get; }
    }

    // What the command line's help adds to a setting's text: how the configurations file writes it (e.g. a list, which the web edits
    // in its own way). It takes the {…} of a SettingDescription.
    [AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
    public sealed class ConfigurationsFileDescriptionAttribute : Attribute
    {
        public ConfigurationsFileDescriptionAttribute(string description)
        {
            Description = description;
        }

        public string Description { get; }
    }

    // Where a setting's help is shown: the command line's, which tells how to write the configurations file, names the settings
    // and their values as the file writes them; the web's, next to its fields, as the fields show them
    public enum SettingHelpForm
    {
        ConfigurationsFile,
        Web
    }

    // The help of a configuration's settings, from its properties, so it can't fall behind them: each setting the configuration
    // uses with its text (see SettingDescriptionAttribute) and its default, from a new configuration; in the configurations file's
    // form also how the file writes it (ConfigurationsFileDescriptionAttribute) and an enum's possible values, which the web's
    // dropdown shows. There's no default to tell when there's no value, an empty text or list, or a number left at 0 (it must be
    // given). The base classes' settings come first, each class's in the order it declares them.
    public static class SettingHelp
    {
        public static Dictionary<string, string> DescriptionsOf<T>(SettingHelpForm form) where T : ConfigPartBase, new()
        {
            var defaults = new T();
            var descriptions = new Dictionary<string, string>();
            var properties = typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .OrderBy(property => Depth(RootOf(property).DeclaringType!)).ThenBy(property => RootOf(property).MetadataToken);
            foreach (var property in properties)
            {
                var texts = Attribute.GetCustomAttributes(property, typeof(SettingDescriptionAttribute), true).Cast<SettingDescriptionAttribute>().ToList();
                var text = texts.FirstOrDefault(t => t.Configurations.Contains(typeof(T))) ?? texts.FirstOrDefault(t => t.Configurations.Count == 0);
                if (text == null) continue;

                var description = WithValues(text.Description, typeof(T), form);
                if (form == SettingHelpForm.ConfigurationsFile)
                {
                    if (property.GetCustomAttribute<ConfigurationsFileDescriptionAttribute>(true) is ConfigurationsFileDescriptionAttribute file) description += " " + WithValues(file.Description, typeof(T), form);
                    if (property.PropertyType.IsEnum) description += $" Possible values: {ValuesOf(property.PropertyType, form)}.";
                }
                if (DefaultOf(property.GetValue(defaults), form) is string value) description += " " + value;
                descriptions.Add(property.Name, description);
            }
            return descriptions;
        }

        // One setting's text, e.g. for its tooltip on the web
        public static string DescriptionOf<T>(string setting, SettingHelpForm form) where T : ConfigPartBase, new()
        {
            return DescriptionsOf<T>(form)[setting];
        }

        // {X} in a text: the values of the enum X, or the configuration's static text X; {E.v} an enum's value, {C.S} a setting,
        // which must be there, so a misspelt one fails the tests. Anything else in braces (e.g. a pattern placeholder like {name} in
        // an example) stays as it is.
        private static string WithValues(string text, Type configuration, SettingHelpForm form)
        {
            text = Regex.Replace(text, @"\{([A-Za-z]+)\.([A-Za-z0-9_]+)\}", match => $"\"{NameOf(match.Groups[1].Value, match.Groups[2].Value, form)}\"");
            return Regex.Replace(text, @"\{([A-Za-z]+)\}", match =>
            {
                var name = match.Groups[1].Value;
                if (TypeNamed(name) is Type type && type.IsEnum) return ValuesOf(type, form);
                return configuration.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) as string ?? match.Value;
            });
        }

        // An enum's value or a configuration's setting: in the file by the name it writes, on the web by the name its field shows
        private static string NameOf(string typeName, string memberName, SettingHelpForm form)
        {
            var type = TypeNamed(typeName) ?? throw new InvalidOperationException($"No {typeName} for {{{typeName}.{memberName}}} in a setting's help");
            if (type.IsEnum)
            {
                if (!Enum.TryParse(type, memberName, false, out var value) || value!.ToString() != memberName) throw new InvalidOperationException($"No value {memberName} in {typeName} for a setting's help");
                return form == SettingHelpForm.Web ? ((Enum)value).GetDisplayName() : memberName;
            }
            var setting = type.GetProperty(memberName, BindingFlags.Public | BindingFlags.Instance) ?? throw new InvalidOperationException($"No setting {memberName} in {typeName} for a setting's help");
            return form == SettingHelpForm.Web ? setting.GetCustomAttribute<DisplayNameAttribute>(true)?.DisplayName ?? memberName : memberName;
        }

        private static Type? TypeNamed(string name)
        {
            return typeof(SettingHelp).Assembly.GetType($"{typeof(SettingHelp).Namespace}.{name}");
        }

        private static string ValuesOf(Type enumType, SettingHelpForm form)
        {
            var values = Enum.GetValues(enumType).Cast<Enum>().Where(value => Common.ObsoleteOf(enumType, value.ToString()) == null);
            return string.Join(", ", values.Select(value => $"\"{(form == SettingHelpForm.Web ? value.GetDisplayName() : value.ToString())}\""));
        }

        // The default as a sentence: in the file's form as the file writes it, on the web a checkbox on or off and an enum's value by
        // its name in the dropdown
        private static string? DefaultOf(object? value, SettingHelpForm form)
        {
            if (form == SettingHelpForm.Web && value is bool on) return on ? "On by default." : "Off by default.";
            if (form == SettingHelpForm.Web && value is Enum member) return $"Default is \"{member.GetDisplayName()}\".";
            return WrittenOf(value) is string written ? $"Default is {written}." : null;
        }

        private static string? WrittenOf(object? value)
        {
            return value switch
            {
                null => null,
                string text when text.Length == 0 => null,
                string => JsonConvert.SerializeObject(value),
                IEnumerable => null,
                int or long or float or double or decimal when Convert.ToDouble(value) == 0 => null,
                _ => JsonConvert.SerializeObject(value)
            };
        }

        // Where a property is declared first (an override's base declaration), as it's ordered by that
        private static PropertyInfo RootOf(PropertyInfo property)
        {
            return property.GetMethod!.GetBaseDefinition().DeclaringType!.GetProperty(property.Name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)!;
        }

        private static int Depth(Type type)
        {
            return type.BaseType == null ? 0 : 1 + Depth(type.BaseType);
        }
    }
}
