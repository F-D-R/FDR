using System;
using System.IO;
using NUnit.Framework;
using AwesomeAssertions;
using Newtonsoft.Json;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class RenameConfigTest
    {
        [Test]
        public void RenameConfigTests()
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();
            System.Action validate = () => config.Validate();

            config.FileFilter.Should().NotBeNullOrWhiteSpace("Default FileFilter");
            validate.Should().NotThrow();

            config.FileFilter = null!;
            config.FileFilter.Should().NotBeNullOrWhiteSpace("FileFilter must have default");
            validate.Should().NotThrow();

            config.FileFilter = "*.CR3";
            config.FileFilter.Should().Be("*.CR3");
            validate.Should().NotThrow();

            config.FilenamePattern.Should().NotBeNullOrWhiteSpace("Default FilenamePattern");
            validate.Should().NotThrow();

            config.FilenamePattern = null;
            validate.Should().Throw<InvalidDataException>("FilenamePattern is empty");

            config.FilenamePattern = "{name}";
            validate.Should().NotThrow();
        }

        [Test]
        public void AFolderInThePatternMovesTheFiles()
        {
            // A move is a rename with the folder to move to in front of the name; without a folder the files are only renamed
            var config = new RenameConfig() { FileFilter = "*.CR3", FilenamePattern = "RAW/{name}" };
            System.Action validate = () => config.Validate();

            validate.Should().NotThrow();
            config.FilenamePattern = "../{name}";
            validate.Should().NotThrow();
        }

        [Test]
        public void ResizeAndConvertTakeNoAdditionalFiles()
        {
            // They make a file of each photo on its own, so they never take a photo's other files of its name along; a rename does
            // by default, so the JPG of a RAW gets its new name too
            new RenameConfig().AdditionalFiles.Should().BeTrue();
            new ResizeConfig().AdditionalFiles.Should().BeFalse();
            new ConvertConfig().AdditionalFiles.Should().BeFalse();
        }

        [TestCase(typeof(RenameConfig))]
        [TestCase(typeof(ResizeConfig))]
        [TestCase(typeof(ConvertConfig))]
        public void ARelativeFolderSaysHowToWriteItInThePattern(Type configType)
        {
            // RelativeFolder is gone: a configuration that still has it would put its files somewhere else, so it doesn't run,
            // and the error says how to write it in the pattern. A move configuration with it becomes a rename configuration.
            var config = (RenameConfig)JsonConvert.DeserializeObject("""{ "RelativeFolder": "RAW", "FilenamePattern": "{name}_x", "MaxWidth": 10, "MaxHeight": 10 }""", configType)!;

            System.Action validate = () => config.Validate();

            validate.Should().Throw<InvalidDataException>().WithMessage("RelativeFolder is gone: put its folder in front of the name in FilenamePattern, e.g. FilenamePattern \"RAW/{name}\" instead of RelativeFolder \"RAW\" with \"{name}\".");
        }

        [Test]
        public void TheConfigurationsFileNamesTheConfigurationWithARelativeFolder()
        {
            var settings = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
            File.WriteAllText(settings, """{ "RenameConfigs": { "raw": { "FileFilter": "*.CR3", "RelativeFolder": "RAW" } } }""");
            try
            {
                System.Action load = () => AppConfig.Load(settings);

                load.Should().Throw<InvalidDataException>().WithMessage($"The configurations file {settings} has an error in RenameConfigs \"raw\": RelativeFolder is gone: put its folder in front of the name in FilenamePattern, e.g. FilenamePattern \"RAW/{{name}}\" instead of RelativeFolder \"RAW\" with \"{{name}}\".");
            }
            finally
            {
                File.Delete(settings);
            }
        }

        [TestCase("{name}", false)]
        [TestCase("anything", false)]
        [TestCase("counter", false)]
        [TestCase("...{counter}...", true)]
        [TestCase("...{CoUnTeR}...", true)]
        [TestCase("...{counter:3}...", true)]
        [TestCase("...{COUNTER:auto}...", true)]
        public void NeedsOrderingTests(string filenamePatter, bool result)
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();

            config.FilenamePattern = filenamePatter;
            config.NeedsOrdering().Should().Be(result, config.FilenamePattern);
        }

        [TestCase("{name}", false)]
        [TestCase("anything", false)]
        [TestCase("edate", false)]
        [TestCase("sdate", false)]
        [TestCase("...{edate}...", true)]
        [TestCase("...{sdate}...", true)]
        [TestCase("...{EdAtE}...", true)]
        [TestCase("...{SdAtE}...", true)]
        [TestCase("...{edate:yyMMdd}...", true)]
        [TestCase("...{EDATE:yyMMdd}...", true)]
        [TestCase("...{sdate:yyMMdd}...", true)]
        [TestCase("...{SDATE:yyMMdd}...", true)]
        public void HasExifDateTests(string filenamePatter, bool result)
        {
            var config = new RenameConfig();
            config.Should().NotBeNull();

            config.FilenamePattern = filenamePatter;
            config.HasExifDate().Should().Be(result, config.FilenamePattern);
        }

    }
}