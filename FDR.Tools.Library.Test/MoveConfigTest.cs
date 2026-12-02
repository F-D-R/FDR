using System;
using System.IO;
using NUnit.Framework;
using AwesomeAssertions;
using Newtonsoft.Json;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class MoveConfigTest
    {
        [Test]
        public void MoveConfigTests()
        {
            // The folder to move to is in front of the name in the pattern
            var config = new MoveConfig() { FilenamePattern = "RAW/{name}" };
            System.Action validate = () => config.Validate();

            validate.Should().NotThrow();

            config.FileFilter = null;
            config.FileFilter.Should().NotBeNullOrWhiteSpace();

            config.FileFilter = "*.CR3";
            validate.Should().NotThrow();

            // Without a folder the files are only renamed, which is allowed
            config.FilenamePattern = "{name}";
            validate.Should().NotThrow();
        }

        [TestCase(typeof(MoveConfig))]
        [TestCase(typeof(ResizeConfig))]
        [TestCase(typeof(ConvertConfig))]
        public void ARelativeFolderSaysHowToWriteItInThePattern(Type configType)
        {
            // RelativeFolder is gone: a configuration that still has it would put its files somewhere else, so it doesn't run,
            // and the error gives the pattern to write instead
            var config = (MoveConfig)JsonConvert.DeserializeObject("""{ "RelativeFolder": "RAW", "FilenamePattern": "{name}_x", "MaxWidth": 10, "MaxHeight": 10 }""", configType)!;

            System.Action validate = () => config.Validate();

            validate.Should().Throw<InvalidDataException>().WithMessage("RelativeFolder is gone: put the folder in front of the name in FilenamePattern, as \"RAW/{name}_x\".");
        }

        [Test]
        public void TheSettingsFileNamesTheConfigurationWithARelativeFolder()
        {
            var settings = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
            File.WriteAllText(settings, """{ "MoveConfigs": { "raw": { "FileFilter": "*.CR3", "RelativeFolder": "RAW" } } }""");
            try
            {
                System.Action load = () => AppConfig.Load(settings);

                load.Should().Throw<InvalidDataException>().WithMessage($"The settings file {settings} has an error in MoveConfigs \"raw\": RelativeFolder is gone: put the folder in front of the name in FilenamePattern, as \"RAW/{{name}}\".");
            }
            finally
            {
                File.Delete(settings);
            }
        }
    }
}
