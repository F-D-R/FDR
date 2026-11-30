using System.IO;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using System;
using System.Linq;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel;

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
        [Display(Name = "Contains folder")]
        contains_folder,
        [Display(Name = "Contains file")]
        contains_file,
        [Display(Name = "Volume label")]
        volume_label
    }

    public sealed class ImportRule : IValidatable
    {
        public ImportRuleType Type { get; set; }

        public string? Param { get; set; }

        public void Validate()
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

    public sealed class ImportConfig : ConfigPartBase
    {
        public static Dictionary<string, string> GetImportConfigAttributeList()
        {
            // The action types come from their enum, so the help lists every type there is, and the ones without a config value
            var actionTypes = string.Join(", ", Enum.GetNames<ActionType>().Select(name => $"\"{name}\""));
            var actionTypesWithoutConfig = Enum.GetValues<ActionType>().Where(type => new Action() { Type = type }.Section == null).Select(type => type.ToString()).ToList();
            var actionTypesWithoutConfigText = actionTypesWithoutConfig.Count > 1 ? string.Join(", ", actionTypesWithoutConfig.SkipLast(1)) + " and " + actionTypesWithoutConfig[^1] : string.Concat(actionTypesWithoutConfig);

            var attributes = new Dictionary<string, string>()
            {
                { nameof(Name), "Name of the import configuration. It helps choosing one during the import wizard." },
                { nameof(Rules), $"List of rules, which can determine the suitable import configuration automatically based on the memory card content. Each rule has a \"Type\" and a \"Param\" value. The type determines what kind of checks the rule will test within the DCIM folder of the memory card. Possible type values are: \"{nameof(ImportRuleType.contains_folder)}\", \"{nameof(ImportRuleType.contains_file)}\", \"{nameof(ImportRuleType.volume_label)}\". The param value is the name of the file, folder or volume label. Wildcards (*?) are supported for the file and folder names. A typical rule list looks like this: [{{\"{nameof(ImportRule.Type)}\":\"{nameof(ImportRuleType.contains_folder)}\", \"{nameof(ImportRule.Param)}\":\"CANONMSC\"}}]." },
                { nameof(DestRoot), "The destination root folder. The import will build the configured folder structure within that." },
                { nameof(DestStructure), $"The type of the folder structure. There are one, two and three level deep structures. Possible values are: \"{nameof(FolderStructure.date)}\", \"{nameof(FolderStructure.year_date)}\", \"{nameof(FolderStructure.year_month)}\", \"{nameof(FolderStructure.year_month_date)}\", \"{nameof(FolderStructure.year_month_day)}\". Default is \"{nameof(FolderStructure.year_date)}\"." },
                { nameof(DateFormat), $"Format of the date part of the folder structure. Default is \"{DEFAULT_DATEFORMAT}\"." },
                { nameof(FileFilter), "Filter condition for the files to import. Wildcards (*?) are supported. Multiple filters can be defined separated with pipes. Example: \"*.CR3|*.CR2\"." },
                { nameof(Actions), $"Defines a list of actions, which will be executed in the given order after the import of the files. Each action has a \"Type\" and a \"Config\" value. The type determines what kind of action that is. Possible type values are: {actionTypes}. The config value is a named configuration from the appropriate section of the configuration file (appsettings.json). The {actionTypesWithoutConfigText} actions don't need a config value. A typical action list looks like this: [{{\"{nameof(Action.Type)}\":\"{nameof(ActionType.rename)}\", \"{nameof(Action.Config)}\":\"some_renameconfig_name\"}}, {{\"{nameof(Action.Type)}\":\"{nameof(ActionType.move)}\", \"{nameof(Action.Config)}\":\"some_moveconfig_name\"}}]." }
            };
            return attributes;
        }

        private const string DEFAULT_FILTER = "*.*";
        private const string DEFAULT_DATEFORMAT = "yyMMdd";

        public string? Name { get; set; }

        public ImportRules Rules { get; } = new ImportRules();

        [DisplayName("Destination root folder")]
        public string? DestRoot { get; set; }

        [DisplayName("Destination structure")]
        public FolderStructure DestStructure { get; set; } = FolderStructure.year_date;

        [DisplayName("Date format")]
        public string DateFormat { get; set; } = DEFAULT_DATEFORMAT;

        private string? filter;
        [DisplayName("File filter")]
        public string FileFilter
        {
            get { return string.IsNullOrWhiteSpace(filter) ? DEFAULT_FILTER : filter; }
            set { filter = value; }
        }

        public List<Action> Actions { get; } = new();

        // A deep copy: the rules and actions are copied too, so changing the copy never changes the original. It goes through JSON,
        // so it copies exactly what the settings file holds, including properties added later.
        public ImportConfig Clone()
        {
            return JsonConvert.DeserializeObject<ImportConfig>(JsonConvert.SerializeObject(this))!;
        }

        public override void Validate()
        {
            if (string.IsNullOrWhiteSpace(DestRoot)) throw new InvalidDataException("Destination root cannot be empty!");
            if (string.IsNullOrWhiteSpace(DateFormat)) throw new InvalidDataException("Date format cannot be empty!");
            Rules.ForEach(r => r.Validate());
            // Whether the configurations the actions name exist, Validate(appConfig) checks
            Actions.ForEach(a => a.Validate());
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

        // Also checks that the configurations the actions name exist in the AppConfig the import runs with
        public override void Validate(AppConfig appConfig)
        {
            base.Validate(appConfig);
            Actions.ForEach(a => a.Validate(appConfig));
        }
    }
}
