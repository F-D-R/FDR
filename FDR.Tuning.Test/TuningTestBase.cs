using System;
using System.IO;
using System.Threading;
using FDR.Tools.Library;
using FDR.Tools.Library.Test;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using SixLabors.ImageSharp.PixelFormats;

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
            // The category wizard can still be reading its next page
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    Directory.Delete(tempFolderPath, true);
                    return;
                }
                catch (Exception exception) when (attempt < 100 && exception is (IOException or UnauthorizedAccessException) and not DirectoryNotFoundException)
                {
                    Thread.Sleep(50);
                }
            }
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

        // An R5 Mark II's CR3, of a picture of its own colour, whose camera tracked an animal's eye
        protected FileInfo NewRaw(string folder, string name, byte red = 100)
        {
            var path = Path.Combine(NewFolder(folder), name);
            File.WriteAllBytes(path, RawOf(red));
            return new FileInfo(path);
        }

        protected static byte[] RawOf(byte red) => TestCanonAutofocus.Cr3(TestRaws.Jpeg(1200, 800, new Rgb24(red, 80, 60)), TestCanonAutofocus.MakerNote(),
            TestCanonAutofocus.TimedMetadata(TestCanonAutofocus.Animal, TestCanonAutofocus.Eye, 5000, 3000, 200, 200));

        protected static string Quoted(string text) => JsonConvert.ToString(text);
    }
}
