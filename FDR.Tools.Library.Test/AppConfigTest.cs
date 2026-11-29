using System;
using System.IO;
using NUnit.Framework;
using AwesomeAssertions;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class AppConfigTest
    {
        [Test]
        public void AppConfigTests()
        {
            var config = new AppConfig();
            config.Should().NotBeNull();
            System.Action validate = () => config.Validate();
            validate.Should().NotThrow();

            config.RenameConfigs.Should().HaveCount(0);
            var rename = new RenameConfig();
            rename.Should().NotBeNull();
            rename.FileFilter = "*.jpg";
            rename.FilenamePattern = "{name}";
            rename.FilenameCase = CharacterCasing.unchanged;
            rename.ExtensionCase = CharacterCasing.lower;
            config.RenameConfigs.Add("rename", rename);
            config.RenameConfigs.Should().HaveCount(1);
            validate.Should().NotThrow();
            rename.FilenamePattern = null;
            validate.Should().Throw<InvalidDataException>("Rename config's FilenamePattern is empty");
            config.RenameConfigs.Clear();
            config.RenameConfigs.Should().HaveCount(0);
            validate.Should().NotThrow();

            config.ResizeConfigs.Should().HaveCount(0);
            var resize = new ResizeConfig();
            resize.Should().NotBeNull();
            resize.FileFilter = "*.jpg";
            resize.FilenamePattern = "{name}";
            resize.FilenameCase = CharacterCasing.unchanged;
            resize.ExtensionCase = CharacterCasing.lower;
            resize.ResizeMethod = ResizeMethod.fit_in;
            resize.MaxWidth = 100;
            resize.MaxHeight = 100;
            config.ResizeConfigs.Add("resize", resize);
            config.ResizeConfigs.Should().HaveCount(1);
            validate.Should().NotThrow();
            resize.FilenamePattern = null;
            validate.Should().Throw<InvalidDataException>("Resize config's FilenamePattern is empty");
            config.ResizeConfigs.Clear();
            config.ResizeConfigs.Should().HaveCount(0);
            validate.Should().NotThrow();

            config.ImportConfigs.Should().HaveCount(0);
            var import = new ImportConfig();
            import.Should().NotBeNull();
            config.ImportConfigs.Add("import", import);
            config.ImportConfigs.Should().HaveCount(1);
            validate.Should().Throw<InvalidDataException>();
            import.DestRoot = "dummy";
            validate.Should().NotThrow();
            config.ImportConfigs.Clear();
            config.ImportConfigs.Should().HaveCount(0);
            validate.Should().NotThrow();
        }

        [Test]
        public void ErrorsNameTheConfigAndTheFile()
        {
            // An import action that names a rename config which doesn't exist (a typo in the settings file)
            var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString() + ".json");
            File.WriteAllText(file, "{ \"RenameConfigs\": { \"r\": { \"FilenamePattern\": \"{name}\" } }, \"ImportConfigs\": { \"camera\": { \"DestRoot\": \"dummy\", \"Actions\": [ { \"Type\": \"rename\", \"Config\": \"typo\" } ] } } }");
            try
            {
                System.Action load = () => AppConfig.Load(file);
                load.Should().Throw<InvalidDataException>().WithMessage($"The settings file {file} has an error in ImportConfigs \"camera\": The rename action's Config \"typo\" isn't one of the RenameConfigs! Add it there, or correct the name.");
            }
            finally
            {
                File.Delete(file);
            }
        }
    }
}