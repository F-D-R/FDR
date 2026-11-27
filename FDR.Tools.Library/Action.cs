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
        [Display(Name = "Move")]
        move,
        [Display(Name = "Resize")]
        resize,
        [Display(Name = "Hash")]
        hash,
        [Display(Name = "Rehash")]
        rehash,
        [Display(Name = "Cleanup")]
        cleanup
    }

    public sealed class Action : ConfigPartBase
    {
        public Action() { }

        public Action(AppConfig? appConfig) : base(appConfig) { }

        public ActionType Type { get; set; }

        public string? Config { get; set; }

        public void Do(DirectoryInfo folder, CancellationToken token, List<ExifFile>? allFiles = null)
        {
            Validate();

            switch (Type)
            {
                case ActionType.rename:
                    RenameConfig? renameConfig;
                    if (AppConfig == null || !AppConfig.RenameConfigs.TryGetValue(Config??"", out renameConfig)) throw new ArgumentOutOfRangeException(nameof(Config));
                    Rename.RenameFilesInFolder(folder, renameConfig, allFiles);
                    break;

                case ActionType.move:
                    MoveConfig? moveConfig;
                    if (AppConfig == null || !AppConfig.MoveConfigs.TryGetValue(Config??"", out moveConfig)) throw new ArgumentOutOfRangeException(nameof(Config));
                    Rename.MoveFilesInFolder(folder, moveConfig, allFiles);
                    break;

                case ActionType.resize:
                    ResizeConfig? resizeConfig;
                    if (AppConfig == null || !AppConfig.ResizeConfigs.TryGetValue(Config??"", out resizeConfig)) throw new ArgumentOutOfRangeException(nameof(Config));
                    Resize.ResizeFilesInFolder(folder, resizeConfig, allFiles, false, token);
                    break;

                case ActionType.hash:
                    Verify.HashFolder(folder, false, allFiles, token);
                    break;

                case ActionType.rehash:
                    Verify.HashFolder(folder, true, allFiles, token);
                    break;

                case ActionType.cleanup:
                    Raw.CleanupFolder(folder, token);
                    break;

                default:
                    break;
            }
        }

        public override void Validate()
        {
            base.Validate();

            switch (Type)
            {
                case ActionType.rename:
                    ValidateConfig(nameof(AppConfig.RenameConfigs), name => AppConfig!.RenameConfigs.ContainsKey(name));
                    break;

                case ActionType.move:
                    ValidateConfig(nameof(AppConfig.MoveConfigs), name => AppConfig!.MoveConfigs.ContainsKey(name));
                    break;

                case ActionType.resize:
                    ValidateConfig(nameof(AppConfig.ResizeConfigs), name => AppConfig!.ResizeConfigs.ContainsKey(name));
                    break;

                case ActionType.hash:
                case ActionType.rehash:
                case ActionType.cleanup:
                    //Nothing to validate
                    break;

                default:
                    throw new NotImplementedException("Invalid ActionType: " + Type.ToString());
            }
        }

        // The rename, move and resize actions name a configuration of their kind, which has to exist. The messages say what to correct.
        private void ValidateConfig(string section, Func<string, bool> exists)
        {
            if (AppConfig == null) throw new InvalidDataException("Application config cannot be empty!");
            if (string.IsNullOrWhiteSpace(Config)) throw new InvalidDataException($"The {Type} action has no Config! Set it to the name of one of the {section}.");
            if (!exists(Config)) throw new InvalidDataException($"The {Type} action's Config \"{Config}\" isn't one of the {section}! Add it there, or correct the name.");
        }
    }

    public sealed class Actions : ConfigListBase<Action>
    {
        public Actions(AppConfig? appConfig) : base(appConfig) { }

        internal override AppConfig? AppConfig
        {
            get => base.AppConfig;
            set
            {
                if (base.AppConfig == null && value != null)
                    this.ForEach(a => a.AppConfig = value);
                base.AppConfig = value;
            }
        }
    }
}
