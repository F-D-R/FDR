using System;
using System.IO;
using FDR.Tools.Library;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    // A temp folder for each test, with made-up configurations of its own
    public abstract class TuningTestBase
    {
        protected string tempFolderPath = "";

        protected string ConfigurationsFilePath => Path.Combine(tempFolderPath, ConfigService.FileName);

        // Both of the system's places in the test's own folder, so no test reaches the user's real files
        protected Platform TestPlatform => new(OperatingSystem.IsWindows(), Path.Combine(tempFolderPath, "ApplicationData"), Path.Combine(tempFolderPath, "LocalApplicationData"));

        protected ConfigService NewConfigService() => new(TestPlatform, tempFolderPath, ConfigurationsFilePath);

        [SetUp]
        public void MakeTheFolder()
        {
            tempFolderPath = Path.Combine(Path.GetTempPath(), "FDR.Tuning.Test_" + Guid.NewGuid());
            Directory.CreateDirectory(tempFolderPath);
        }

        [TearDown]
        public void DeleteTheFolder()
        {
            Directory.Delete(tempFolderPath, true);
        }

        protected void WriteConfigurations(string json) => File.WriteAllText(ConfigurationsFilePath, json);

        protected JObject TheConfigurationsFile => JObject.Parse(File.ReadAllText(ConfigurationsFilePath));

        protected string NewFolder(params string[] names)
        {
            var path = Path.Combine([tempFolderPath, .. names]);
            Directory.CreateDirectory(path);
            return path;
        }

        // Configurations with these variables
        protected static AppConfig ConfigurationsWith(params (string Name, string? Value)[] variables)
        {
            var configurations = new AppConfig();
            foreach (var (name, value) in variables) configurations.Variables[name] = value;
            return configurations;
        }

        protected static string Quoted(string text) => JsonConvert.ToString(text);
    }
}
