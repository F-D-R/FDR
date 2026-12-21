using System;
using System.IO;
using AwesomeAssertions;
using FDR.Tools.Library;
using NUnit.Framework;

namespace FDR.Web.Test
{
    // Guard 1's hold, on a file of the test's own: no save, write or delete can change the file or its backup
    public class RealConfigurationsFileLockTest
    {
        private string tempFolderPath = "";

        [SetUp]
        public void CreateTheFolder()
        {
            tempFolderPath = Path.Combine(Path.GetTempPath(), "FDR.Web.Test_" + Guid.NewGuid());
            Directory.CreateDirectory(tempFolderPath);
        }

        [TearDown]
        public void DeleteTheFolder()
        {
            if (Directory.Exists(tempFolderPath)) Directory.Delete(tempFolderPath, true);
        }

        [Test]
        public void NothingCanChangeAHeldFile()
        {
            if (!OperatingSystem.IsWindows()) Assert.Ignore("Only Windows refuses to change a file another program holds open.");
            var path = Path.Combine(tempFolderPath, ConfigService.FileName);
            var backupPath = ConfigService.BackupPathOf(path);
            File.WriteAllText(path, """{ "FormatVersion": 1, "RenameConfigs": { "held": { "FilenamePattern": "{name}" } } }""");
            File.WriteAllText(backupPath, """{ "FormatVersion": 1 }""");
            var content = File.ReadAllBytes(path);
            var backup = File.ReadAllBytes(backupPath);

            using (RealConfigurationsFileLock.HoldForReadingOnly(path))
            using (RealConfigurationsFileLock.HoldForReadingOnly(backupPath))
            {
                var save = () => new ConfigService(new Platform(true, Path.Combine(tempFolderPath, "ApplicationData"), Path.Combine(tempFolderPath, "LocalApplicationData")), tempFolderPath, path).Save([new ConfigChange(nameof(AppConfig.RenameConfigs), "new", new RenameConfig() { FilenamePattern = "new_{name}" }, null)]);
                var write = () => File.WriteAllText(path, "{}");
                var delete = () => File.Delete(backupPath);

                save.Should().Throw<IOException>();
                write.Should().Throw<IOException>();
                delete.Should().Throw<IOException>();
            }

            File.ReadAllBytes(path).Should().Equal(content);
            File.ReadAllBytes(backupPath).Should().Equal(backup);
        }
    }
}
