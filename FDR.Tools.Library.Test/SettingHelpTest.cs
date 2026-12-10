using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using AwesomeAssertions;

namespace FDR.Tools.Library.Test
{
    // The help of the configurations' settings comes from their properties: the text, the possible values of an enum and the
    // default of a new configuration
    [TestFixture]
    public class SettingHelpTest
    {
        [Test]
        public void ResizeLeavesOutTheSettingsItDoesntUse()
        {
            // Resize resizes each photo on its own (no additional files) and only in the folder itself (not recursive), so its
            // help doesn't offer them, while Rename uses both
            SettingHelp.DescriptionsOf<ResizeConfig>(SettingHelpForm.ConfigurationsFile).Keys.Should().NotContain(new[] { nameof(ResizeConfig.AdditionalFiles), nameof(ResizeConfig.Recursive) })
                .And.Contain(new[] { nameof(ResizeConfig.FileFilter), nameof(ResizeConfig.FilenamePattern), nameof(ResizeConfig.StopOnError), nameof(ResizeConfig.JpgQuality) });
            SettingHelp.DescriptionsOf<RenameConfig>(SettingHelpForm.ConfigurationsFile).Keys.Should().Contain(new[] { nameof(RenameConfig.AdditionalFiles), nameof(RenameConfig.Recursive) });
            // The folder goes in front of the name in the pattern: there is no RelativeFolder any more
            SettingHelp.DescriptionsOf<RenameConfig>(SettingHelpForm.ConfigurationsFile).Keys.Concat(SettingHelp.DescriptionsOf<ResizeConfig>(SettingHelpForm.ConfigurationsFile).Keys).Concat(SettingHelp.DescriptionsOf<ConvertConfig>(SettingHelpForm.ConfigurationsFile).Keys).Should().NotContain("RelativeFolder");
        }

        [Test]
        public void TheDefaultIsTheConfigurationsOwn()
        {
            // As written in the settings file: a text and a value of an enum in quotes, a number and true or false without
            SettingHelp.DescriptionsOf<RenameConfig>(SettingHelpForm.ConfigurationsFile)[nameof(RenameConfig.AdditionalFiles)].Should().EndWith(" Default is true.");
            SettingHelp.DescriptionsOf<ResizeConfig>(SettingHelpForm.ConfigurationsFile)[nameof(ResizeConfig.FileFilter)].Should().EndWith(" Default is \"*.JPG\".");
            SettingHelp.DescriptionsOf<RenameConfig>(SettingHelpForm.ConfigurationsFile)[nameof(RenameConfig.FileFilter)].Should().EndWith(" Default is \"*.*\".");
            SettingHelp.DescriptionsOf<ResizeConfig>(SettingHelpForm.ConfigurationsFile)[nameof(ResizeConfig.JpgQuality)].Should().EndWith(" Default is 90.");
            SettingHelp.DescriptionsOf<ResizeConfig>(SettingHelpForm.ConfigurationsFile)[nameof(ResizeConfig.ResizeMethod)].Should().EndWith(" Default is \"fit_in\".");
            SettingHelp.DescriptionsOf<ImportConfig>(SettingHelpForm.ConfigurationsFile)[nameof(ImportConfig.DateFormat)].Should().EndWith(" Default is \"yyMMdd\".");
            SettingHelp.DescriptionsOf<ImportConfig>(SettingHelpForm.ConfigurationsFile)[nameof(ImportConfig.Hash)].Should().Contain("hash file").And.EndWith(" Default is true.");
            SettingHelp.DescriptionsOf<ImportConfig>(SettingHelpForm.ConfigurationsFile)[nameof(ImportConfig.Convert)].Should().Contain("JPG").And.EndWith(" Default is false.");
            // Nothing to say without a default: a setting that must be given, or a list that starts empty
            SettingHelp.DescriptionsOf<ResizeConfig>(SettingHelpForm.ConfigurationsFile)[nameof(ResizeConfig.MaxWidth)].Should().NotContain("Default is");
            SettingHelp.DescriptionsOf<ImportConfig>(SettingHelpForm.ConfigurationsFile)[nameof(ImportConfig.DestRoot)].Should().NotContain("Default is");
            SettingHelp.DescriptionsOf<ImportConfig>(SettingHelpForm.ConfigurationsFile)[nameof(ImportConfig.Actions)].Should().NotContain("Default is");
        }

        [Test]
        public void AnEnumSettingListsEveryValue()
        {
            // In the enum's order, so a new value is in the help too
            SettingHelp.DescriptionsOf<ResizeConfig>(SettingHelpForm.ConfigurationsFile)[nameof(ResizeConfig.ResizeMethod)].Should().Contain("Possible values: \"fit_in\", \"max_width\", \"max_height\", \"stretch\".");
            SettingHelp.DescriptionsOf<ResizeConfig>(SettingHelpForm.ConfigurationsFile)[nameof(ResizeConfig.Sharpening)].Should().Contain("Possible values: \"none\", \"gaussian\".").And.EndWith(" Default is \"none\".");
            SettingHelp.DescriptionsOf<ResizeConfig>(SettingHelpForm.ConfigurationsFile)[nameof(ResizeConfig.SharpeningSigma)].Should().EndWith(" Default is 3.0.");
            SettingHelp.DescriptionsOf<ResizeConfig>(SettingHelpForm.ConfigurationsFile)[nameof(ResizeConfig.ResizeSampler)].Should().Contain("Possible values: \"bicubic\", \"box\",").And.EndWith(" Default is \"bicubic\".");
            SettingHelp.DescriptionsOf<ResizeConfig>(SettingHelpForm.ConfigurationsFile)[nameof(ResizeConfig.ColorProfileHandling)].Should().Contain("Possible values: \"preserve\", \"compact\", \"convert\".").And.EndWith(" Default is \"preserve\".");
            SettingHelp.DescriptionsOf<ResizeConfig>(SettingHelpForm.ConfigurationsFile)[nameof(ResizeConfig.JpgColorType)].Should().Contain("Possible values: \"default\", \"ycbcr_444\",").And.EndWith(" Default is \"default\".");
            SettingHelp.DescriptionsOf<ImportConfig>(SettingHelpForm.ConfigurationsFile)[nameof(ImportConfig.DestStructure)].Should().Contain("Possible values: " + string.Join(", ", Enum.GetNames<FolderStructure>().Select(name => $"\"{name}\"")) + ".");
            SettingHelp.DescriptionsOf<ImportConfig>(SettingHelpForm.ConfigurationsFile)[nameof(ImportConfig.Rules)].Should().Contain(string.Join(", ", Enum.GetNames<ImportRuleType>().Select(name => $"\"{name}\"")));
        }

        [Test]
        public void TheWebNamesSettingsAndValuesAsItsFieldsShowThem()
        {
            // Its tooltips are next to its fields: a setting by its label, a value by its name in the dropdown, a checkbox on or off,
            // and no list of the values, which the dropdown shows. The command line's help names them as the configurations file
            // writes them.
            var web = SettingHelp.DescriptionsOf<ResizeConfig>(SettingHelpForm.Web);
            var file = SettingHelp.DescriptionsOf<ResizeConfig>(SettingHelpForm.ConfigurationsFile);

            web[nameof(ResizeConfig.ColorProfileHandling)].Should().Contain("\"Clear metadata\"").And.Contain("\"Convert to sRGB\"").And.NotContain(nameof(ResizeConfig.ClearMetadata)).And.EndWith(" Default is \"Preserve\".");
            file[nameof(ResizeConfig.ColorProfileHandling)].Should().Contain($"\"{nameof(ResizeConfig.ClearMetadata)}\"").And.Contain("\"convert\"").And.EndWith(" Default is \"preserve\".");
            web[nameof(ResizeConfig.ResizeSampler)].Should().Contain("\"Lanczos 3\"").And.NotContain("lanczos3").And.NotContain("Possible values").And.EndWith(" Default is \"Bicubic\".");
            web[nameof(ResizeConfig.Sharpening)].Should().Contain("\"Sharpening sigma\"").And.NotContain(nameof(ResizeConfig.SharpeningSigma));
            web[nameof(ResizeConfig.ClearMetadata)].Should().EndWith(" Off by default.");
            web[nameof(ResizeConfig.JpgQuality)].Should().EndWith(" Default is 90.");
            SettingHelp.DescriptionsOf<ImportConfig>(SettingHelpForm.Web)[nameof(ImportConfig.Hash)].Should().EndWith(" On by default.");
        }

        [Test]
        public void OnlyTheCommandLineShowsHowTheFileWritesTheRules()
        {
            // The web edits the rules in its popup, where a rule's type is a dropdown: the JSON of the configurations file and its
            // names of the types are for the command line's help, which adds them to the text the web shows
            var web = SettingHelp.DescriptionOf<ImportConfig>(nameof(ImportConfig.Rules), SettingHelpForm.Web);
            var file = SettingHelp.DescriptionOf<ImportConfig>(nameof(ImportConfig.Rules), SettingHelpForm.ConfigurationsFile);

            web.Should().Contain("DCIM").And.NotContain("[{").And.NotContain(nameof(ImportRuleType.contains_folder)).And.NotContain($"\"{nameof(ImportRule.Param)}\"");
            file.Should().StartWith(web).And.Contain($"[{{\"{nameof(ImportRule.Type)}\":\"{nameof(ImportRuleType.contains_folder)}\", \"{nameof(ImportRule.Param)}\":\"CANONMSC\"}}]");
        }

        [Test]
        public void NoWebTextNamesSettingsOrValuesAsTheFileWritesThem()
        {
            // In none of the texts: a setting's name of more words (e.g. ClearMetadata) where its label differs, an enum's value as
            // the file writes it in quotes where its name in the dropdown differs, or one that looks like a value of the file even
            // without them (e.g. lanczos3, robidoux_sharp), true or false, a list of the values, JSON
            Check<RenameConfig>();
            Check<ResizeConfig>();
            Check<ConvertConfig>();
            Check<ImportConfig>();

            static void Check<T>() where T : ConfigPartBase, new()
            {
                var properties = typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance);
                var settings = properties.Where(property => Regex.IsMatch(property.Name, "^[A-Z][a-z]+[A-Z]") && property.GetCustomAttribute<DisplayNameAttribute>()?.DisplayName != property.Name).Select(property => property.Name).ToList();
                var values = properties.Select(property => property.PropertyType).Where(type => type.IsEnum).Append(typeof(ImportRuleType)).Append(typeof(ActionType)).Distinct()
                    .SelectMany(type => Enum.GetValues(type).Cast<Enum>()).Where(value => value.GetDisplayName() != value.ToString()).Select(value => value.ToString()).ToList();
                foreach (var (setting, text) in SettingHelp.DescriptionsOf<T>(SettingHelpForm.Web))
                {
                    text.Should().NotContainAny(new[] { "(true)", "(false)", "Possible values", "[{" }, $"{typeof(T).Name}.{setting} is shown on the web");
                    foreach (var name in settings) text.Should().NotMatchRegex($@"\b{name}\b", $"{typeof(T).Name}.{setting} is shown on the web");
                    foreach (var value in values)
                    {
                        text.Should().NotContain($"\"{value}\"", $"{typeof(T).Name}.{setting} is shown on the web");
                        if (value.Any(character => character == '_' || char.IsDigit(character))) text.Should().NotMatchRegex($@"\b{value}\b", $"{typeof(T).Name}.{setting} is shown on the web");
                    }
                }
            }
        }

        [Test]
        public void ACommandsOwnTextTakesThePlaceOfTheGeneralOne()
        {
            // Resize doesn't rename: its texts speak of resizing
            var resize = SettingHelp.DescriptionsOf<ResizeConfig>(SettingHelpForm.ConfigurationsFile);
            resize[nameof(ResizeConfig.StopOnError)].Should().Contain("resiz").And.NotContain("renam");
            resize[nameof(ResizeConfig.FilenamePattern)].Should().Contain("resized").And.NotContain("rename");
            SettingHelp.DescriptionsOf<RenameConfig>(SettingHelpForm.ConfigurationsFile)[nameof(RenameConfig.AdditionalFiles)].Should().Contain("renamed");
        }

        [Test]
        public void ARenamesTextsTellHowToMove()
        {
            // A move is a rename into another folder: the pattern says how, and the files of the same name going along (a RAW's
            // JPG) can be turned off
            var rename = SettingHelp.DescriptionsOf<RenameConfig>(SettingHelpForm.ConfigurationsFile);
            rename[nameof(RenameConfig.FilenamePattern)].Should().Contain("folder").And.Contain("\"RAW/{name}\"");
            rename[nameof(RenameConfig.AdditionalFiles)].Should().Contain("RAW");
        }

        [Test]
        public void EverySettingHasAText()
        {
            // Each property the settings file can set, in the order of the classes from the base, except the two Resize and Convert
            // don't use
            Settings<RenameConfig>().Should().Equal(SettingHelp.DescriptionsOf<RenameConfig>(SettingHelpForm.ConfigurationsFile).Keys);
            Settings<ResizeConfig>().Except(new[] { nameof(ResizeConfig.AdditionalFiles), nameof(ResizeConfig.Recursive) }).Should().Equal(SettingHelp.DescriptionsOf<ResizeConfig>(SettingHelpForm.ConfigurationsFile).Keys);
            Settings<ConvertConfig>().Except(new[] { nameof(ConvertConfig.AdditionalFiles), nameof(ConvertConfig.Recursive) }).Should().Equal(SettingHelp.DescriptionsOf<ConvertConfig>(SettingHelpForm.ConfigurationsFile).Keys);
            Settings<ImportConfig>().Should().Equal(SettingHelp.DescriptionsOf<ImportConfig>(SettingHelpForm.ConfigurationsFile).Keys);
            foreach (var texts in new[] { SettingHelp.DescriptionsOf<RenameConfig>(SettingHelpForm.ConfigurationsFile), SettingHelp.DescriptionsOf<ResizeConfig>(SettingHelpForm.ConfigurationsFile), SettingHelp.DescriptionsOf<ConvertConfig>(SettingHelpForm.ConfigurationsFile), SettingHelp.DescriptionsOf<ImportConfig>(SettingHelpForm.ConfigurationsFile) })
                texts.Values.Should().OnlyContain(text => text.Length > 0 && text.EndsWith('.'));

            // A setting is a public property with a setter, or a list (Rules, Actions); the base classes' come first
            static IEnumerable<string> Settings<T>() => typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(property => property.CanWrite || typeof(IList).IsAssignableFrom(property.PropertyType))
                .OrderBy(property => Depth(property.GetMethod!.GetBaseDefinition().DeclaringType!)).ThenBy(property => RootOf(property).MetadataToken)
                .Select(property => property.Name);

            static int Depth(Type type) => type.BaseType == null ? 0 : 1 + Depth(type.BaseType);

            static PropertyInfo RootOf(PropertyInfo property) => property.GetMethod!.GetBaseDefinition().DeclaringType!.GetProperty(property.Name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)!;
        }

        [Test]
        public void TheActionsTextListsTheActionTypesAnImportRuns()
        {
            // The types of the enum an import runs, not cleanup (see Action.ImportCanRun), and the ones of them that need no config
            // value. An obsolete one (move, as a rename does it) is still read, for the validation's message, but not offered, not
            // even in the example.
            var help = SettingHelp.DescriptionsOf<ImportConfig>(SettingHelpForm.ConfigurationsFile)[nameof(ImportConfig.Actions)];

            help.Should().Contain("Possible type values are: \"rename\", \"resize\", \"hash\", \"convert\".").And.NotContain("move").And.NotContain("cleanup");
            help.Should().Contain(" The hash actions don't need a config value.");
        }

        [Test]
        public void TheResizeHelpShowsTheResizeTexts()
        {
            var reporter = new RecordingReporter();

            Resize.ShowResizeHelp(reporter);

            var lines = reporter.Of(MessageType.Info);
            lines.Should().Contain(line => line.TrimStart().StartsWith($"\"{nameof(ResizeConfig.JpgQuality)}\""));
            lines.Should().NotContain(line => line.TrimStart().StartsWith($"\"{nameof(ResizeConfig.Recursive)}\""));
            // A resize makes a JPG of any photo, so its extension case speaks of .JPG and .jpg, not of the photo's extension
            SettingHelp.DescriptionsOf<ResizeConfig>(SettingHelpForm.ConfigurationsFile)[nameof(ResizeConfig.ExtensionCase)].Should().Contain("\"unchanged\" keeps a JPG's case");
        }

        [Test]
        public void ConvertsTextsSpeakOfItsJpgs()
        {
            // Convert names its JPGs as a move does, but each RAW on its own and only in the folder itself, so its help leaves out
            // AdditionalFiles and Recursive; its texts speak of converting and of the JPGs
            var convert = SettingHelp.DescriptionsOf<ConvertConfig>(SettingHelpForm.ConfigurationsFile);
            convert.Keys.Should().NotContain(new[] { nameof(ConvertConfig.AdditionalFiles), nameof(ConvertConfig.Recursive) }).And.Contain(nameof(ConvertConfig.CopyExif));
            convert[nameof(ConvertConfig.StopOnError)].Should().Contain("convert").And.NotContain("renam");
            convert[nameof(ConvertConfig.FilenamePattern)].Should().Contain("JPGs made from the RAWs").And.NotContain("rename");
            convert[nameof(ConvertConfig.ExtensionCase)].Should().Contain(".JPG");
            convert[nameof(ConvertConfig.FileFilter)].Should().EndWith(" Default is \"*.CR3|*.CR2|*.CRW|*.DNG|*.NEF|*.ARW\".");
            convert[nameof(ConvertConfig.CopyExif)].Should().EndWith(" Default is true.");
            convert[nameof(ConvertConfig.Hash)].Should().Contain("hash file").And.EndWith(" Default is true.");
        }

        [Test]
        public void TheConvertHelpShowsTheConvertTexts()
        {
            var reporter = new RecordingReporter();

            Conversion.ShowConvertHelp(reporter);

            var lines = reporter.Of(MessageType.Info);
            lines.Should().Contain(line => line.TrimStart().StartsWith($"\"{nameof(ConvertConfig.CopyExif)}\""));
            lines.Should().NotContain(line => line.TrimStart().StartsWith($"\"{nameof(ConvertConfig.Recursive)}\""));
        }
    }
}
