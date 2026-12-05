using System;
using System.Collections;
using System.Collections.Generic;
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
    // the text of the configuration's static property X (e.g. a list worked out from an enum).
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

    // The help of a configuration's settings, from its properties, so it can't fall behind them: each setting the configuration
    // uses with its text (see SettingDescriptionAttribute), for an enum its possible values, and its default, from a new
    // configuration, as the configurations file writes it. There's no default to tell when there's no value, an empty text or list, or
    // a number left at 0 (it must be given). The base classes' settings come first, each class's in the order it declares them.
    public static class SettingHelp
    {
        public static Dictionary<string, string> DescriptionsOf<T>() where T : ConfigPartBase, new()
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

                var description = WithValues(text.Description, typeof(T));
                if (property.PropertyType.IsEnum) description += $" Possible values: {Quoted(property.PropertyType)}.";
                if (DefaultOf(property.GetValue(defaults)) is string value) description += $" Default is {value}.";
                descriptions.Add(property.Name, description);
            }
            return descriptions;
        }

        // One setting's text, e.g. for its tooltip on the web
        public static string DescriptionOf<T>(string setting) where T : ConfigPartBase, new()
        {
            return DescriptionsOf<T>()[setting];
        }

        // {X} in a text: the values of the enum X, or the configuration's static text X; anything else in braces (e.g. a pattern
        // placeholder like {name} in an example) stays as it is
        private static string WithValues(string text, Type configuration)
        {
            return Regex.Replace(text, @"\{([A-Za-z]+)\}", match =>
            {
                var name = match.Groups[1].Value;
                if (typeof(SettingHelp).Assembly.GetType($"{typeof(SettingHelp).Namespace}.{name}") is Type type && type.IsEnum) return Quoted(type);
                return configuration.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) as string ?? match.Value;
            });
        }

        private static string Quoted(Type enumType)
        {
            return string.Join(", ", Enum.GetNames(enumType).Where(name => Common.ObsoleteOf(enumType, name) == null).Select(name => $"\"{name}\""));
        }

        private static string? DefaultOf(object? value)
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
