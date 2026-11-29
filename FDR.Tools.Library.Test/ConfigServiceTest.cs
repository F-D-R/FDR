using System;
using System.IO;
using NUnit.Framework;
using AwesomeAssertions;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class ConfigServiceTest
    {
        private string file;

        [SetUp]
        public void SetUp()
        {
            file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString() + ".json");
        }

        [TearDown]
        public void TearDown()
        {
            if (File.Exists(file)) File.Delete(file);
        }

        private void WriteConfig(string renameConfigName, DateTime lastWriteUtc)
        {
            File.WriteAllText(file, $"{{ \"RenameConfigs\": {{ \"{renameConfigName}\": {{ \"FilenamePattern\": \"{{name}}\" }} }} }}");
            File.SetLastWriteTimeUtc(file, lastWriteUtc);
        }

        [Test]
        public void HandsOutTheSameConfigurationWhileTheFileIsUnchanged()
        {
            WriteConfig("first", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            var service = new ConfigService(file);

            var config = service.Current;

            config.RenameConfigs.Should().ContainKey("first");
            service.Current.Should().BeSameAs(config);
        }

        [Test]
        public void ReadsTheFileAgainWhenItHasChanged()
        {
            WriteConfig("first", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            var service = new ConfigService(file);
            var first = service.Current;

            // Edited by hand while the web runs
            WriteConfig("second", new DateTime(2026, 1, 1, 0, 0, 1, DateTimeKind.Utc));
            var second = service.Current;

            second.Should().NotBeSameAs(first);
            second.RenameConfigs.Should().ContainKey("second").And.NotContainKey("first");
            first.RenameConfigs.Should().ContainKey("first").And.NotContainKey("second", "a configuration once handed out doesn't change");
        }

        [Test]
        public void MissingFile()
        {
            var service = new ConfigService(file);
            System.Action current = () => _ = service.Current;
            current.Should().Throw<FileNotFoundException>();
        }

        [Test]
        public void DefaultIsTheSettingsFileNextToTheProgram()
        {
            new ConfigService().ConfigPath.Should().Be(Path.Combine(AppContext.BaseDirectory, "appsettings.json"));
            new ConfigService(" ").ConfigPath.Should().Be(AppConfig.DefaultPath);
        }
    }
}
