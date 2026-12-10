using System.IO;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using System;
using System.Linq;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;

namespace FDR.Tools.Library
{
    [JsonConverter(typeof(StringEnumConverter))]
    public enum FolderStructure
    {
        [Display(Name = "Date")]
        date,
        [Display(Name = "Year/Date")]
        year_date,
        [Display(Name = "Year/Month/Date")]
        year_month_date,
        [Display(Name = "Year/Month/Day")]
        year_month_day,
        [Display(Name = "Year/Month")]
        year_month
    }

    [JsonConverter(typeof(StringEnumConverter))]
    public enum ImportRuleType
    {
        // The prompt is the web's hint in the rule's empty value
        [Display(Name = "Contains folder", Prompt = "A folder's name, e.g. ???CANON")]
        contains_folder,
        [Display(Name = "Contains file", Prompt = "A file's name, e.g. *.CR3")]
        contains_file,
        [Display(Name = "Volume label", Prompt = "The card's label, e.g. EOS_DIGITAL")]
        volume_label
    }

    public sealed class ImportRule : ConfigPartBase
    {
        public ImportRuleType Type { get; set; }

        public string? Param { get; set; }

        protected override void ValidateOwnSettings()
        {
            if (string.IsNullOrWhiteSpace(Param)) throw new InvalidDataException("Rule parameter cannot be empty!");
            switch (Type)
            {
                case ImportRuleType.contains_folder:
                case ImportRuleType.contains_file:
                case ImportRuleType.volume_label:
                    break;
                default:
                    throw new InvalidDataException("Invalid Type!");
            }
        }
    }

    public sealed class ImportRules : List<ImportRule>
    {
        public bool Evaluate(DirectoryInfo source)
        {
            if (Count == 0) return false;

            foreach (var rule in this)
            {
                switch (rule.Type)
                {
                    case ImportRuleType.volume_label:
                        if (string.Compare(Import.GetVolumeLabel(source.FullName), rule.Param, true) != 0)
                            return false;
                        break;

                    case ImportRuleType.contains_file:
                        if (!Common.GetFiles(source, rule.Param??"*", true).Any())
                            return false;
                        break;

                    case ImportRuleType.contains_folder:
                        //TODO: Common.GetDirectories
                        if (!Directory.GetDirectories(source.FullName, rule.Param??"*", SearchOption.AllDirectories).Any())
                            return false;
                        break;

                    default:
                        throw new NotImplementedException($"Unknown rule type: {rule.Type}");
                }
            }
            return true;
        }
    }

    // The help of the settings comes from the SettingDescription attributes (see SettingHelp): the rule types from their enum
    // ({ImportRuleType}), the action types an import can run from ImportActionTypes, and the ones of them that need no config
    // value from ActionTypesWithoutConfig
    public sealed class ImportConfig : ConfigPartBase
    {
        private const string DEFAULT_FILTER = "*.*";
        internal const string DEFAULT_DATEFORMAT = "yyMMdd";

        [SettingDescription("Name of the import configuration. It helps choosing one during the import wizard.")]
        public string? Name { get; set; }

        // Its name, which the import wizard shows
        public override string? Summary() => Name;

        [DisplayName("Config selection rules")]
        [SettingDescription("Rules that recognize the cards this configuration is for. The import shows next to each card the first configuration whose rules all fit it, and with -auto takes it without asking; a configuration without rules is never chosen by itself. A rule looks for a folder or a file anywhere in the card's DCIM folder, wildcards (*?) allowed, or compares the card's name (its volume label), e.g. EOS_DIGITAL.")]
        [ConfigurationsFileDescription($"Each rule has a \"{nameof(ImportRule.Type)}\", one of {{{nameof(ImportRuleType)}}}, and a \"{nameof(ImportRule.Param)}\", the folder's or the file's name or the volume label. A typical rule list looks like this: [{{\"{nameof(ImportRule.Type)}\":\"{nameof(ImportRuleType.contains_folder)}\", \"{nameof(ImportRule.Param)}\":\"CANONMSC\"}}].")]
        public ImportRules Rules { get; } = new ImportRules();

        [DisplayName("Destination root folder")]
        [SettingDescription("The destination root folder. The import will build the configured folder structure within that. It can have variables of the configurations file's Variables, written as <variable>, e.g. <library>/phone, so the same configuration works on computers that reach the folder by other paths.")]
        public string? DestRoot { get; set; }

        [DisplayName("Destination structure")]
        [SettingDescription("The type of the folder structure. There are one, two and three level deep structures.")]
        public FolderStructure DestStructure { get; set; } = FolderStructure.year_date;

        [DisplayName("Date format")]
        [SettingDescription("Format of the date part of the folder structure.")]
        public string DateFormat { get; set; } = DEFAULT_DATEFORMAT;

        private string? filter;
        [DisplayName("File filter")]
        [SettingDescription("Filter condition for the files to import. Wildcards (*?) are supported. Multiple filters can be defined separated with pipes. Example: \"*.CR3|*.CR2\".")]
        [AllowNull]
        public string FileFilter
        {
            get { return string.IsNullOrWhiteSpace(filter) ? DEFAULT_FILTER : filter; }
            set { filter = value; }
        }

        [DisplayName("Hash")]
        [SettingDescription("Gives each photo and video its hash file as it's copied, taken from the card, so that Verify can later find a copy that differs from the card, and Hash doesn't have to read the copies again. The actions' renames take the hash files along. A photo that's damaged on the card gets none, with a warning, so you can look at it before you format the card.")]
        public bool Hash { get; set; } = true;

        [DisplayName("Convert")]
        [SettingDescription("Makes each RAW's JPG as it's copied (the JPG the camera stored in the RAW, with the RAW's EXIF), so the RAWs don't have to be read again to convert them. The JPG is next to the RAW, with its name, so the actions' renames give both one name, and with {ImportConfig.Hash} it gets its hash file too. A RAW that comes with its own JPG isn't converted; one that can't be converted is copied, with a warning.")]
        public bool Convert { get; set; }

        [SettingDescription("The actions to run on the imported files after the import, in this order.")]
        [ConfigurationsFileDescription($"Each action has a \"{nameof(Action.Type)}\" and a \"{nameof(Action.Config)}\" value. The type determines what kind of action that is. Possible type values are: {{{nameof(ImportActionTypes)}}}. The config value is a named configuration from the appropriate section of the configuration file (configurations.json). The {{{nameof(ActionTypesWithoutConfig)}}} actions don't need a config value. A typical action list looks like this: [{{\"{nameof(Action.Type)}\":\"{nameof(ActionType.rename)}\", \"{nameof(Action.Config)}\":\"some_renameconfig_name\"}}, {{\"{nameof(Action.Type)}\":\"{nameof(ActionType.rename)}\", \"{nameof(Action.Config)}\":\"another_renameconfig_name\"}}].")]
        public List<Action> Actions { get; } = new();

        // The action types an import can run: not an obsolete one (still read, for the validation's message), nor cleanup (see
        // Action.ImportCanRun)
        public static IEnumerable<ActionType> ActionTypesOfImport => Enum.GetValues<ActionType>().Where(type => Common.ObsoleteOf(typeof(ActionType), type.ToString()) == null && Action.ImportCanRun(type));

        // Those types for the Actions text, quoted as the enums' values are: "\"rename\", \"resize\", …"
        private static string ImportActionTypes => string.Join(", ", ActionTypesOfImport.Select(type => $"\"{type}\""));

        // Those of them that need no config value, for the Actions text, e.g. "hash"
        private static string ActionTypesWithoutConfig
        {
            get
            {
                var types = ActionTypesOfImport.Where(type => new Action() { Type = type }.Section == null).Select(type => type.ToString()).ToList();
                return types.Count > 1 ? string.Join(", ", types.SkipLast(1)) + " and " + types[^1] : string.Concat(types);
            }
        }

        // The variables of its settings that take them
        public List<string> VariablesUsed() => DestRoot == null ? [] : AppConfig.VariablesIn(DestRoot);

        // The configurations its actions name, each once, e.g. to copy them with it
        public List<ConfigReference> NamedConfigurations()
        {
            return Actions.Where(action => action.Section != null && action.Config != null).Select(action => new ConfigReference(action.Section!, action.Config!)).Distinct().ToList();
        }

        // A copy for a run, its destination root with this computer's values of its variables; the configuration keeps the
        // variables, e.g. to be saved
        public ImportConfig CopyForRun(AppConfig appConfig)
        {
            ArgumentNullException.ThrowIfNull(appConfig);
            var copy = Clone();
            if (DestRoot != null) copy.DestRoot = DestRootFilledIn(appConfig);
            return copy;
        }

        // Checked as a destination root typed without variables is
        private string DestRootFilledIn(AppConfig appConfig)
        {
            string filledIn;
            try
            {
                filledIn = appConfig.FillInVariables(DestRoot!);
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException($"The destination root folder {ex.Message}", ex);
            }
            if (string.IsNullOrWhiteSpace(filledIn)) throw new InvalidDataException($"The destination root folder \"{DestRoot}\" is empty with its variables filled in.");
            // As the system writes folders, e.g. F:\photos\2024 for <library>/2024, which the run's messages show; one that isn't a
            // full path isn't made one with the program's folder
            return Path.IsPathFullyQualified(filledIn) ? Path.GetFullPath(filledIn) : filledIn;
        }

        // A deep copy: the rules and actions are copied too, so changing the copy never changes the original. It goes through JSON,
        // so it copies exactly what the configurations file holds, including properties added later.
        public ImportConfig Clone()
        {
            return JsonConvert.DeserializeObject<ImportConfig>(JsonConvert.SerializeObject(this))!;
        }

        protected override void ValidateOwnSettings()
        {
            if (string.IsNullOrWhiteSpace(DestRoot)) throw new InvalidDataException("Destination root cannot be empty!");
            if (string.IsNullOrWhiteSpace(DateFormat)) throw new InvalidDataException("Date format cannot be empty!");
            Rules.ForEach(r => r.Validate());
            // Whether the configurations the actions name exist, ValidateNamedConfigurations checks
            Actions.ForEach(a => a.Validate());
            foreach (var action in Actions)
                if (!Action.ImportCanRun(action.Type)) throw new InvalidDataException($"{action.Type.GetDisplayName()} can't be an import's action.");
            switch (DestStructure)
            {
                case FolderStructure.date:
                case FolderStructure.year_date:
                case FolderStructure.year_month:
                case FolderStructure.year_month_date:
                case FolderStructure.year_month_day:
                    break;
                default:
                    throw new InvalidDataException("Invalid DestStructure!");
            }
        }

        // That the variables the destination root has and the configurations the actions name exist in the AppConfig the import
        // runs with. A variable without a value on this computer stops only a run with the import.
        protected override void ValidateNamedConfigurations(AppConfig appConfig)
        {
            try
            {
                DestRootFilledIn(appConfig);
            }
            catch (InvalidDataException error) when (AppConfig.IsVariableWithoutValue(error))
            {
            }
            Actions.ForEach(a => a.Validate(appConfig));
        }
    }
}
