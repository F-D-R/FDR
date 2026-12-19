using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.IO;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace FDR.Tools.Library
{
    [JsonConverter(typeof(StringEnumConverter))]
    public enum ActionType
    {
        [Display(Name = "Rename")]
        rename,
        // Gone, as a rename with a folder in front of the name does it; keeps its place, so the other types keep their numbers
        [Obsolete("The move action is gone: move its configuration from MoveConfigs into RenameConfigs with \"AdditionalFiles\": false, as a move's default was, and make the action a rename.", true)]
        move,
        [Display(Name = "Resize")]
        resize,
        [Display(Name = "Hash")]
        hash,
        [Display(Name = "Cleanup")]
        cleanup,
        [Display(Name = "Convert")]
        convert
    }

    // An action of an import: its type, and for rename, resize and convert the name of a configuration of that kind.
    // It's plain data; ActionRunner runs it with the AppConfig that holds the named configurations.
    public sealed class Action : ConfigPartBase
    {
        public ActionType Type { get; set; }

        public string? Config { get; set; }

        // The section of AppConfig the action's Config names, or null if the action needs no configuration
        internal string? Section => SectionOf(Type);

        // The section of AppConfig whose configurations an action of this type names, or null if it needs none
        public static string? SectionOf(ActionType type) => type switch
        {
            ActionType.rename => nameof(AppConfig.RenameConfigs),
            ActionType.resize => nameof(AppConfig.ResizeConfigs),
            ActionType.convert => nameof(AppConfig.ConvertConfigs),
            ActionType.hash or ActionType.cleanup => null,
            _ => throw new NotImplementedException("Invalid ActionType: " + type.ToString())
        };

        // As the web lists it: "Rename with RawFDR", or the type alone, e.g. "Hash", which takes no configuration
        public override string ToString() => Section == null ? Type.GetDisplayName() : $"{Type.GetDisplayName()} with {Config}";

        // Whether an import can run an action of this type. Cleanup can't: right after an import, a missing JPG doesn't mean a
        // culled photo, so it would delete RAWs nobody has seen yet. The type stays, as the actions aren't the import's alone:
        // the action sets, planned to run on their own, take it.
        internal static bool ImportCanRun(ActionType type)
        {
            return type != ActionType.cleanup;
        }

        // What can be checked without the AppConfig: a Config for the actions that need one (a type that's gone stopped the
        // validation already)
        protected override void ValidateOwnSettings()
        {
            var section = Section;
            if (section != null && string.IsNullOrWhiteSpace(Config))
                throw new InvalidDataException($"The {Type} action has no Config! Set it to the name of one of the {section}.");
        }

        // That the configuration the action names exists in the AppConfig it runs with. The message says what to correct.
        protected override void ValidateNamedConfigurations(AppConfig appConfig)
        {
            var exists = Type switch
            {
                ActionType.rename => appConfig.RenameConfigs.ContainsKey(Config!),
                ActionType.resize => appConfig.ResizeConfigs.ContainsKey(Config!),
                ActionType.convert => appConfig.ConvertConfigs.ContainsKey(Config!),
                _ => true
            };
            if (!exists)
                throw new InvalidDataException($"The {Type} action's Config \"{Config}\" isn't one of the {Section}! Add it there, or correct the name.");
        }
    }

    // Runs an import's actions. The rename, resize and convert actions name a configuration, which it takes from the AppConfig
    // it got.
    // The operations it runs report through its IReporter.
    public sealed class ActionRunner
    {
        private readonly AppConfig appConfig;
        private readonly IReporter reporter;

        public ActionRunner(AppConfig appConfig, IReporter reporter)
        {
            ArgumentNullException.ThrowIfNull(appConfig);
            ArgumentNullException.ThrowIfNull(reporter);
            this.appConfig = appConfig;
            this.reporter = reporter;
        }

        // With this computer's values of its destination root's variables
        public ImportConfig CopyForRun(ImportConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);
            return config.CopyForRun(appConfig);
        }

        // Checks an import configuration with the configurations its actions name, so the import can stop before copying anything
        public void Validate(ImportConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);
            config.Validate(appConfig);
        }

        public void Run(Action action, DirectoryInfo folder, CancellationToken token, List<ExifFile>? allFiles = null)
        {
            ArgumentNullException.ThrowIfNull(action);
            action.Validate(appConfig);

            switch (action.Type)
            {
                case ActionType.rename:
                    new Rename(reporter).RenameFilesInFolder(folder, appConfig.RenameConfigs[action.Config!], allFiles, false, token);
                    break;

                case ActionType.resize:
                    new Resize(reporter).ResizeFilesInFolder(folder, appConfig.ResizeConfigs[action.Config!], allFiles, false, token);
                    break;

                case ActionType.convert:
                    new Conversion(reporter).ConvertFilesInFolder(folder, appConfig.ConvertConfigs[action.Config!], allFiles, token);
                    break;

                case ActionType.hash:
                    new Verify(reporter).HashFolder(folder, allFiles, token);
                    break;

                case ActionType.cleanup:
                    new Raw(reporter, appConfig).CleanupFolder(folder, false, token);
                    break;
            }
        }
    }
}
