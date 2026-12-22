using System.Security.Cryptography;
using System.Text;
using FDR.Tools.Library;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FDR.Tuning
{
    // The fingerprint tells at the save whether another program changed the settings meanwhile
    public sealed record LoadedTuningSettings(TuningSettings Settings, string Fingerprint);

    // The tool's settings, a section of their own in the configurations file: the programs leave it as it is, and don't share it
    // with the other computers
    public sealed class TuningSettingsFile
    {
        public const string Section = "Tuning";

        private readonly ConfigService configService;

        public TuningSettingsFile(ConfigService configService)
        {
            ArgumentNullException.ThrowIfNull(configService);
            this.configService = configService;
        }

        public LoadedTuningSettings Load()
        {
            var path = configService.EnsureConfigFile();
            var section = SectionOf(ConfigService.ReadWhenNotBusy(path, ConfigService.ParseFile));
            try
            {
                return new LoadedTuningSettings(section?.Value.ToObject<TuningSettings>() ?? new TuningSettings(), FingerprintOf(section));
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"{AppConfig.ErrorStartOf(path)} in {Section}: {ex.Message}", ex);
            }
        }

        // False, with nothing written, when another program changed the settings since they were loaded. Only the tool's own
        // settings are written, so the rest of the file, and what this version doesn't know of the section, stay as they are.
        public bool Save(TuningSettings settings, string loadedFingerprint)
        {
            ArgumentNullException.ThrowIfNull(settings);
            var path = configService.EnsureConfigFile();
            using var fileLock = ConfigLock.Take(path, ConfigLock.LeftoverAge);
            var file = ConfigService.ParseFile(path);
            var section = SectionOf(file);
            if (FingerprintOf(section) != loadedFingerprint) return false;

            var values = section?.Value as JObject ?? new JObject();
            var before = values.DeepClone();
            foreach (var setting in JObject.FromObject(settings).Properties()) values[setting.Name] = setting.Value;
            if (section != null && JToken.DeepEquals(values, before)) return true;
            if (section == null) file.Add(Section, values);
            else section.Value = values;

            // Checked whole, as the programs' own saves are, so no save leaves a file they can't load
            var text = ConfigService.TextOf(file);
            AppConfig.Parse(text, path, $"With the changes, the configurations file {path} would have an error");
            ConfigService.WriteUnderLock(text, path, fileLock, true);
            return true;
        }

        private static JProperty? SectionOf(JObject file) => file.Property(Section, StringComparison.OrdinalIgnoreCase);

        private static string FingerprintOf(JProperty? section) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(section?.Value.ToString(Formatting.None) ?? "")));
    }
}
