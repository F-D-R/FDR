using FDR.Tools.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Newtonsoft.Json;

namespace FDR.Web.Pages
{
    // A tab of configurations: its title, its section in the configurations file, and its type for the texts (e.g. "rename")
    public sealed record ConfigTab(string Title, string Section, string TypeName);

    // The settings on tabs: General, then one per type of configuration, where they're duplicated and deleted. The changes stay
    // on the page until Save writes them all at once, or Cancel drops them.
    public class SettingsModel : PageModel
    {
        private readonly ConfigService ConfigService;
        private readonly IConfiguration Configuration;

        public SettingsModel(ConfigService configService, IConfiguration configuration)
        {
            ConfigService = configService;
            Configuration = configuration;
        }

        // In the menu's order
        public static readonly IReadOnlyList<ConfigTab> ConfigTabs =
        [
            new("Import", nameof(AppConfig.ImportConfigs), "import"),
            new("Convert", nameof(AppConfig.ConvertConfigs), "convert"),
            new("Rename", nameof(AppConfig.RenameConfigs), "rename"),
            new("Resize", nameof(AppConfig.ResizeConfigs), "resize"),
        ];

        public const string GeneralTab = "general";

        public AppConfig? AppConfig { get; set; }

        [BindProperty(SupportsGet = true)]
        public string? Tab { get; set; }

        public string ActiveTab => ConfigTabs.Any(tab => tab.TypeName == Tab) ? Tab! : GeneralTab;

        // What the page changed, as PageChanges' JSON
        [BindProperty]
        public string? Changes { get; set; }

        public bool Saved { get; private set; }

        public string? ConfigurationsFile
        {
            get
            {
                try
                {
                    return ConfigService.ConfigPath;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
                {
                    return null;
                }
            }
        }

        // As the web took them when it started: the configurations file's Kestrel endpoints, else ASP.NET Core's default
        public IReadOnlyList<string> WebAddresses
        {
            get
            {
                var addresses = Configuration.GetSection("Kestrel:Endpoints").GetChildren().Select(endpoint => endpoint["Url"]).OfType<string>().ToList();
                if (addresses.Count == 0 && Configuration["urls"] is string urls) addresses = urls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
                return addresses.Count > 0 ? addresses : ["http://localhost:5000"];
            }
        }

        public static IReadOnlyDictionary<string, ConfigPartBase> EntriesOf(AppConfig appConfig, string section)
        {
            return section switch
            {
                nameof(AppConfig.ImportConfigs) => appConfig.ImportConfigs.ToDictionary(entry => entry.Key, entry => (ConfigPartBase)entry.Value),
                nameof(AppConfig.ConvertConfigs) => appConfig.ConvertConfigs.ToDictionary(entry => entry.Key, entry => (ConfigPartBase)entry.Value),
                nameof(AppConfig.RenameConfigs) => appConfig.RenameConfigs.ToDictionary(entry => entry.Key, entry => (ConfigPartBase)entry.Value),
                nameof(AppConfig.ResizeConfigs) => appConfig.ResizeConfigs.ToDictionary(entry => entry.Key, entry => (ConfigPartBase)entry.Value),
                _ => throw new ArgumentException($"{section} isn't a section of configurations.", nameof(section))
            };
        }

        public void OnGet()
        {
            AppConfig = this.LoadSettings(ConfigService);
        }

        public IActionResult OnPostSave()
        {
            AppConfig = this.LoadSettings(ConfigService);
            // Without the configurations the error is shown, and nothing is saved
            if (AppConfig == null) return Page();

            PageChanges? changes = null;
            try
            {
                changes = JsonConvert.DeserializeObject<PageChanges>(Changes ?? "");
            }
            catch (JsonException)
            {
            }
            if (changes == null || changes.Deletes.Concat(changes.Duplicates).Any(change => TabOf(change.Section) == null || change.Name == null || change.Fingerprint == null))
                return NotSaved("Nothing was saved, as the page's changes couldn't be read.");

            var saving = changes.Deletes.Select(delete => new ConfigChange(delete.Section!, delete.Name!, null, delete.Fingerprint)).ToList();
            var meanwhile = new List<string>();
            var newNames = new List<(string Section, string Name)>();
            var importNames = AppConfig.ImportConfigs.Values.Select(import => import.Name).ToList();
            foreach (var duplicate in changes.Duplicates)
            {
                var tab = TabOf(duplicate.Section)!;
                var entries = EntriesOf(AppConfig, tab.Section);
                var newName = duplicate.NewName?.Trim();
                if (string.IsNullOrEmpty(newName) || newName.Contains('|') || newNames.Contains((tab.Section, newName), SameName))
                    return NotSaved($"Nothing was saved, as a copy of the {tab.TypeName} configuration \"{duplicate.Name}\" had no name it could get.");
                if (entries.Keys.Any(name => string.Equals(name, newName, StringComparison.OrdinalIgnoreCase)))
                {
                    meanwhile.Add($"took the name \"{newName}\" for a {tab.TypeName} configuration");
                    continue;
                }
                newNames.Add((tab.Section, newName));
                if (!entries.TryGetValue(duplicate.Name!, out var source))
                {
                    meanwhile.Add($"deleted the {tab.TypeName} configuration \"{duplicate.Name}\"");
                    continue;
                }
                if (ConfigService.Fingerprint(source) != duplicate.Fingerprint)
                {
                    meanwhile.Add($"changed the {tab.TypeName} configuration \"{duplicate.Name}\"");
                    continue;
                }

                // Through its JSON, which keeps the settings a newer version wrote
                var copy = (ConfigPartBase)JsonConvert.DeserializeObject(JsonConvert.SerializeObject(source), source.GetType())!;
                if (copy is ImportConfig import)
                {
                    import.Name = ImportModel.NameOfCopy(import.Name, importNames);
                    importNames.Add(import.Name);
                }
                saving.Add(new ConfigChange(tab.Section, newName, copy, null));
            }
            if (meanwhile.Count > 0) return NotSavedMeanwhile(meanwhile);
            if (saving.Count == 0) return Page();

            List<ConfigChange> changedMeanwhile;
            try
            {
                changedMeanwhile = ConfigService.Save(saving);
            }
            catch (InvalidOperationException ex)
            {
                return NotSaved($"Nothing was saved. {ex.Message}");
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                return NotSaved($"The changes couldn't be saved: {ex.Message}");
            }
            if (changedMeanwhile.Count > 0)
                return NotSavedMeanwhile(changedMeanwhile.Select(change => change.Configuration == null
                    ? $"changed the {TabOf(change.Section)!.TypeName} configuration \"{change.Name}\""
                    : $"took the name \"{change.Name}\" for a {TabOf(change.Section)!.TypeName} configuration").ToList());

            Saved = true;
            return ShowAsSaved();
        }

        private static readonly IEqualityComparer<(string Section, string Name)> SameName = new SameNameComparer();

        private sealed class SameNameComparer : IEqualityComparer<(string Section, string Name)>
        {
            public bool Equals((string Section, string Name) x, (string Section, string Name) y) => x.Section == y.Section && string.Equals(x.Name, y.Name, StringComparison.OrdinalIgnoreCase);

            public int GetHashCode((string Section, string Name) entry) => HashCode.Combine(entry.Section, entry.Name.ToUpperInvariant());
        }

        private static ConfigTab? TabOf(string? section) => ConfigTabs.FirstOrDefault(tab => tab.Section == section);

        private IActionResult NotSavedMeanwhile(List<string> what)
        {
            var whatText = what.Count == 1 ? what[0] : $"{string.Join(", ", what.Take(what.Count - 1))} and {what[^1]}";
            return NotSaved($"Nothing was saved, as another program meanwhile {whatText}. The page shows the configurations as they are now: make the changes again.");
        }

        // The page shows the configurations as they are in the file now, without its changes
        private IActionResult NotSaved(string message)
        {
            ModelState.AddModelError(string.Empty, message);
            return ShowAsSaved();
        }

        private IActionResult ShowAsSaved()
        {
            AppConfig = this.LoadSettings(ConfigService);
            ModelState.Remove(nameof(Changes));
            Changes = null;
            return Page();
        }

        // Sent by the page's script on Save
        public sealed class PageChanges
        {
            public List<PageChange> Deletes { get; set; } = [];

            // Name and Fingerprint are of the configuration copied
            public List<PageChange> Duplicates { get; set; } = [];
        }

        public sealed class PageChange
        {
            public string? Section { get; set; }

            public string? Name { get; set; }

            public string? Fingerprint { get; set; }

            public string? NewName { get; set; }
        }
    }
}
