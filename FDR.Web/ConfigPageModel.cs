using FDR.Tools.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Newtonsoft.Json;

namespace FDR.Web
{
    // A command page's predefined configurations: selecting one, and saving the page's settings into it (Save) or under a new
    // name (Save as). This part is what the shared views need, without the configuration's type.
    public abstract class ConfigPageModel : PageModel
    {
        protected readonly ConfigService ConfigService;

        protected ConfigPageModel(ConfigService configService)
        {
            ConfigService = configService;
        }

        public AppConfig? AppConfig { get; set; }

        // What the sync with the central configurations file did, on a page load or right after a save; not before a run,
        // which runs the configuration the page loaded (the user's call)
        public List<ConfigSyncMessage> SyncMessages { get; protected set; } = [];

        [BindProperty]
        public string? ConfigKey { get; set; }

        // Of the configuration as the page loaded it, so a save can tell whether it was changed meanwhile
        [BindProperty]
        public string? LoadedFingerprint { get; set; }

        [BindProperty]
        public string? SaveAsName { get; set; }

        public string? SavedName { get; protected set; }

        public bool ChangedMeanwhile { get; protected set; }

        public bool DeletedMeanwhile { get; protected set; }

        public bool NothingToSave { get; protected set; }

        // The configurations a save wrote along with the page's, e.g. the ones an import's actions name, edited on the Import page
        public List<ConfigChange> SavedAlong { get; protected set; } = [];

        // For the message of a save, e.g. ' and the rename configuration "raw"'
        public virtual string SavedAlongText => "";

        // e.g. "rename", for the texts
        public abstract string TypeName { get; }

        public abstract string Section { get; }

        // The name of the page's configuration property, which its fields in the form start with
        public abstract string ConfigPropertyName { get; }

        // Whether the settings the page shows aren't the selected configuration as saved, e.g. after a refused run, so Save
        // starts out usable
        public abstract bool SettingsDifferFromSaved();

        public string PageName => PageContext.ActionDescriptor.ViewEnginePath;

        // For the overwrite's question: the imports that will use the new settings too
        public string? ImportConfigsUsingSelectedText
        {
            get
            {
                if (AppConfig == null || ConfigKey == null) return null;
                var names = AppConfig.ImportConfigsUsing(Section, ConfigKey).Select(name => $"\"{name}\"").ToList();
                if (names.Count == 0) return null;
                if (names.Count == 1) return $"The import configuration {names[0]} uses it, so its imports will use the new settings too.";
                return $"The import configurations {string.Join(", ", names.Take(names.Count - 1))} and {names[^1]} use it, so their imports will use the new settings too.";
            }
        }
    }

    public abstract class ConfigPageModel<TConfig> : ConfigPageModel where TConfig : ConfigPartBase, new()
    {
        protected ConfigPageModel(ConfigService configService) : base(configService)
        {
        }

        protected abstract TConfig Config { get; set; }

        protected abstract Dictionary<string, TConfig> ConfigsOf(AppConfig appConfig);

        public override bool SettingsDifferFromSaved()
        {
            // A page loaded by its address shows the configuration as saved, unless it was filled in from a run
            if (!Request.HasFormContentType || Find(ConfigKey) is not KeyValuePair<string, TConfig> selected) return false;

            // The posted settings onto a copy, as a save takes them; from the page's bound configuration, as binding them again
            // would add the page's errors again. The top-level ones, and the ones sent apart (an import's rules and actions), which
            // differ from the saved ones if they can't be taken, e.g. an action without its configuration yet
            var config = WithSentSettings(selected.Value);
            if (TakeSettingsSentApart(config) != null) return true;
            return ConfigService.Fingerprint(config) != ConfigService.Fingerprint(selected.Value);
        }

        // The posted settings onto a copy of the configuration; the ones the page didn't send stay the configuration's
        private TConfig WithSentSettings(TConfig configuration)
        {
            var config = Copy(configuration);
            foreach (var property in typeof(TConfig).GetProperties())
                if (property.CanWrite && Request.Form.ContainsKey($"{ConfigPropertyName}.{property.Name}")) property.SetValue(config, property.GetValue(Config));
            return config;
        }

        // The page's load by its address, so the configurations are synced first. Filled in as the run it names was started, or
        // with a copy of the configuration it names, for the page to change; the default one for none or an unknown name.
        protected async Task LoadPageAsync(Runs runs, Operation operation)
        {
            var filledIn = await this.FillInAsync(runs, operation);
            SyncMessages = ConfigSync.MessagesOf(ConfigService.Sync());
            AppConfig = this.LoadSettings(ConfigService);
            var selected = Find(filledIn ? ConfigKey : Request.Query["config"]);
            ConfigKey = selected?.Key;
            if (!filledIn) Config = selected == null ? new TConfig() : Copy(selected.Value.Value);
            else if (selected != null) Config = WithSentSettings(selected.Value.Value);
            // The run's stays, so a save tells whether the configuration was changed since
            if (selected == null) LoadedFingerprint = null;
            else if (!filledIn) LoadedFingerprint = ConfigService.Fingerprint(selected.Value.Value);
        }

        public async Task<IActionResult> OnPostSaveAsync()
        {
            IgnoreOtherFields();
            AppConfig = this.LoadSettings(ConfigService);
            if (string.IsNullOrEmpty(ConfigKey))
            {
                ModelState.AddModelError(string.Empty, $"Select the {TypeName} configuration to save into, or use Save as.");
                return Page();
            }
            return await Save(ConfigKey, LoadedFingerprint, false);
        }

        public async Task<IActionResult> OnPostSaveAsAsync()
        {
            IgnoreOtherFields();
            AppConfig = this.LoadSettings(ConfigService);
            var name = SaveAsName?.Trim();
            if (string.IsNullOrEmpty(name))
                ModelState.AddModelError(nameof(SaveAsName), "Give the new configuration a name.");
            else if (name.Contains('|'))
                ModelState.AddModelError(nameof(SaveAsName), "A name can't contain \"|\".");
            else if (Find(name) is KeyValuePair<string, TConfig> taken)
                ModelState.AddModelError(nameof(SaveAsName), Taken(taken.Key));
            else
                return await Save(name, null, true);
            return Page();
        }

        // In a letter case of its own it would still be the same name for the pages, which look names up in any case
        private string Taken(string name) => $"There's a {TypeName} configuration named \"{name}\" already. Choose another name, or select it and save.";

        private async Task<IActionResult> Save(string name, string? fingerprint, bool isNewName)
        {
            // Without the configurations there's nothing to keep the settings the page doesn't send from; the error is shown
            if (AppConfig == null) return Page();

            if (await BindOntoSelectedAsync() is not TConfig config) return Page();
            if (ReasonNotToSave(config) is string reason)
            {
                ModelState.AddModelError(string.Empty, reason);
                return Page();
            }
            if (isNewName) PrepareCopy(config);
            Config = config;

            // Saving rewrites the file and its backup, which an unchanged configuration shouldn't cost
            var selected = Find(ConfigKey);
            var along = ChangesSavedAlong();
            if (!isNewName && selected != null && along.Count == 0 && ConfigService.Fingerprint(config) == ConfigService.Fingerprint(selected.Value.Value))
            {
                NothingToSave = true;
                ModelState.Remove(nameof(LoadedFingerprint));
                LoadedFingerprint = ConfigService.Fingerprint(selected.Value.Value);
                return Page();
            }

            // With the configurations saved along, which it may name, so a save can't leave the file naming one it doesn't have
            try
            {
                Config.Validate(along.Count == 0 ? AppConfig : AppConfig.With(along));
            }
            catch (InvalidDataException ex)
            {
                ModelState.AddModelError(ConfigPropertyName, ex.Message);
                return Page();
            }

            // In one write with the configurations saved along, or none of them
            List<ConfigChange> changedMeanwhile;
            try
            {
                changedMeanwhile = ConfigService.Save([new ConfigChange(Section, name, Config, fingerprint), .. along]);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                ModelState.AddModelError(string.Empty, $"The {TypeName} configuration \"{name}\" couldn't be saved: {ex.Message}");
                return Page();
            }
            var result = changedMeanwhile.Any(change => change.Section == Section && change.Name == name) ? ConfigSaveResult.ChangedMeanwhile : ConfigSaveResult.Saved;
            var alongChangedMeanwhile = changedMeanwhile.Where(change => change.Section != Section || change.Name != name).ToList();

            // So the change reaches the central file at once
            if (changedMeanwhile.Count == 0) SyncMessages = ConfigSync.MessagesOf(ConfigService.Sync());
            AppConfig = this.LoadSettings(ConfigService);
            if (alongChangedMeanwhile.Count > 0) TakeChangedMeanwhileAlong(alongChangedMeanwhile);
            if (result == ConfigSaveResult.ChangedMeanwhile && isNewName)
            {
                ModelState.AddModelError(nameof(SaveAsName), Taken(name));
                return Page();
            }
            if (result == ConfigSaveResult.Saved && alongChangedMeanwhile.Count > 0) return Page();

            var saved = Find(name);
            ModelState.Remove(nameof(LoadedFingerprint));
            LoadedFingerprint = saved == null ? null : ConfigService.Fingerprint(saved.Value.Value);
            if (result == ConfigSaveResult.ChangedMeanwhile)
            {
                if (saved != null)
                {
                    ChangedMeanwhile = true;
                    return Page();
                }
                // Saved again as a new one, as the dropdown can't select it any more
                DeletedMeanwhile = true;
                ModelState.Remove(nameof(ConfigKey));
                ModelState.Remove(nameof(SaveAsName));
                ConfigKey = null;
                SaveAsName = name;
                return Page();
            }
            ModelState.Remove(nameof(ConfigKey));
            ModelState.Remove(nameof(SaveAsName));
            ConfigKey = name;
            SaveAsName = null;
            SavedName = name;
            SavedAlong = along.ToList();
            // The page shows the configuration as saved, e.g. with the name a copy got
            foreach (var key in ModelState.Keys.Where(key => key.StartsWith(ConfigPropertyName + ".", StringComparison.Ordinal)).ToList())
                ModelState.Remove(key);
            return Page();
        }

        // Configurations a save writes along with the page's, in the same write, e.g. the ones an import's actions name, edited on
        // the Import page
        protected virtual IReadOnlyList<ConfigChange> ChangesSavedAlong() => [];

        // Why settings that can run can't be saved yet, e.g. an import's action whose configuration has no name yet; none if they can
        protected virtual string? ReasonNotToSave(TConfig config) => null;

        // The ones of them another program changed since the page loaded them, so nothing was saved, for the page to say so; the
        // configurations are loaded again
        protected virtual void TakeChangedMeanwhileAlong(IReadOnlyList<ConfigChange> changes)
        {
        }

        // For a configuration saved under a new name, before it's checked and saved
        protected virtual void PrepareCopy(TConfig config)
        {
        }

        // The form sends only the settings the page shows, so they go onto a copy of the selected configuration: the others stay
        // as they were saved, e.g. the settings a newer version wrote. Null if they aren't valid.
        protected async Task<TConfig?> BindOntoSelectedAsync()
        {
            var config = Find(ConfigKey) is KeyValuePair<string, TConfig> selected ? Copy(selected.Value) : new TConfig();
            // Its answer counts the configurations file's error too
            await TryUpdateModelAsync(config, ConfigPropertyName);
            if (TakeSettingsSentApart(config) is string error) ModelState.AddModelError(string.Empty, error);
            return this.FormIsValid() ? config : null;
        }

        // The settings a page sends in a field of its own rather than as the configuration's fields (an import's rules and
        // actions, which the binding can't empty), onto the configuration; the error if they can't be taken
        protected virtual string? TakeSettingsSentApart(TConfig config) => null;

        // Only the configuration's own fields count for a save, not e.g. the folder to run on
        private void IgnoreOtherFields()
        {
            foreach (var key in ModelState.Keys.Where(key => !key.StartsWith(ConfigPropertyName + ".", StringComparison.Ordinal)).ToList())
                ModelState.Remove(key);
        }

        // The dropdown offers only existing names, so an unknown name (from a typed URL) simply gets the default configuration
        protected KeyValuePair<string, TConfig>? Find(string? key)
        {
            if (AppConfig == null || string.IsNullOrWhiteSpace(key)) return null;
            foreach (var config in ConfigsOf(AppConfig))
                if (string.Equals(config.Key, key, StringComparison.OrdinalIgnoreCase)) return config;
            return null;
        }

        // Through its JSON, which keeps the settings a newer version wrote
        private static TConfig Copy(TConfig config) => JsonConvert.DeserializeObject<TConfig>(JsonConvert.SerializeObject(config))!;
    }
}
