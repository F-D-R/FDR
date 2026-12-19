using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using AwesomeAssertions;
using System.Threading;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class ActionsTest : TempFolderTestBase
    {
        private string rawFolderPath = null!;
        private CancellationToken token = new();

        [OneTimeSetUp]
        public override void OneTimeSetUp()
        {
            base.OneTimeSetUp();

            rawFolderPath = Path.Combine(tempFolderPath, "RAW");
        }

        [SetUp]
        public override void SetUp()
        {
            base.SetUp();

            // TearDown deletes the folders after each test
            Directory.CreateDirectory(rawFolderPath);
        }

        [Test]
        public void ActionsTests()
        {
            var appConfig = new AppConfig();
            appConfig.Should().NotBeNull();
            appConfig.RenameConfigs.Add("rename", new RenameConfig() { FileFilter = "*.CR3|*.CR2|*.CRW|*.DNG", FilenamePattern = "dest_{counter:3}" });
            appConfig.RenameConfigs.Should().HaveCount(1);
            appConfig.RenameConfigs.Add("raw", new RenameConfig() { FileFilter = "*.CR3|*.CR2|*.CRW|*.DNG", FilenamePattern = "RAW/{name}", AdditionalFiles = false });
            appConfig.RenameConfigs.Should().HaveCount(2);

            var actions = new List<Action>();
            actions.Add(new Action() { Type = ActionType.hash });
            actions.Add(new Action() { Type = ActionType.rename, Config = "rename" });
            actions.Add(new Action() { Type = ActionType.rename, Config = "raw" });
            actions.Add(new Action() { Type = ActionType.hash });
            actions.Add(new Action() { Type = ActionType.cleanup });
            actions.Should().HaveCount(5);

            files.Add(tempFolderPath, "01.jpg", tempFolderPath, "dest_004.jpg", new DateTime(2022, 1, 4));
            files.Add(tempFolderPath, "02.jpg", tempFolderPath, "dest_003.jpg", new DateTime(2022, 1, 3));
            files.Add(tempFolderPath, "03.jpg", tempFolderPath, "dest_002.jpg", new DateTime(2022, 1, 2));
            files.Add(tempFolderPath, "04.jpg", tempFolderPath, "dest_001.jpg", new DateTime(2022, 1, 1));
            files.Add(tempFolderPath, "01.crw", rawFolderPath, "dest_004.crw", new DateTime(2022, 1, 4));
            files.Add(tempFolderPath, "02.cr2", rawFolderPath, "dest_003.cr2", new DateTime(2022, 1, 3));
            files.Add(tempFolderPath, "03.cr3", rawFolderPath, "dest_002.cr3", new DateTime(2022, 1, 2));
            files.Add(tempFolderPath, "04.dng", rawFolderPath, "dest_001.dng", new DateTime(2022, 1, 1));
            files.CreateFiles();

            files.Add(tempFolderPath, ".01.jpg.md5", false);
            files.Add(tempFolderPath, ".02.jpg.md5", false);
            files.Add(tempFolderPath, ".03.jpg.md5", false);
            files.Add(tempFolderPath, ".04.jpg.md5", false);
            files.Add(tempFolderPath, ".dest_004.jpg.md5");
            files.Add(tempFolderPath, ".dest_003.jpg.md5");
            files.Add(tempFolderPath, ".dest_002.jpg.md5");
            files.Add(tempFolderPath, ".dest_001.jpg.md5");

            files.Add(tempFolderPath, ".01.crw.md5", false);
            files.Add(tempFolderPath, ".02.cr2.md5", false);
            files.Add(tempFolderPath, ".03.cr3.md5", false);
            files.Add(tempFolderPath, ".04.dng.md5", false);
            files.Add(rawFolderPath, ".dest_004.crw.md5");
            files.Add(rawFolderPath, ".dest_003.cr2.md5");
            files.Add(rawFolderPath, ".dest_002.cr3.md5");
            files.Add(rawFolderPath, ".dest_001.dng.md5");

            var runner = new ActionRunner(appConfig, reporter);
            actions.ForEach(a => runner.Run(a, tempFolder, token));

            files.ValidateExistance();
        }

        [Test]
        public void ACleanupActionDeletes()
        {
            // A cleanup action (of the action sets, planned to run on their own, as an import refuses it) cleans up for real, it
            // doesn't simulate: the culled RAW goes, as the other RAW's JPG tells their type converted
            files.Add(tempFolderPath, "keep.jpg", true);
            files.Add(rawFolderPath, "keep.cr3", true);
            files.Add(rawFolderPath, "culled.cr3", false);
            files.CreateFiles();

            new ActionRunner(new AppConfig(), reporter).Run(new Action() { Type = ActionType.cleanup }, tempFolder, token);

            files.ValidateExistance();
        }

        // With the JPG and RAW folders of the configurations it runs with, as the command: here the RAWs beside their JPGs
        [Test]
        public void ACleanupActionTakesTheFoldersOfTheConfigurations()
        {
            files.Add(tempFolderPath, "keep.jpg", true);
            files.Add(tempFolderPath, "keep.cr3", true);
            files.Add(tempFolderPath, "culled.cr3", false);
            files.CreateFiles();

            new ActionRunner(new AppConfig() { RawFolder = "" }, reporter).Run(new Action() { Type = ActionType.cleanup }, tempFolder, token);

            files.ValidateExistance();
        }

        [Test]
        public void ResizeActionWithTheImportsList()
        {
            // An import runs its actions with its own list of the files; the resize merges the folder's listing into it (as Hash
            // does), so each photo is listed and resized once, into the folder of the pattern
            var appConfig = new AppConfig();
            appConfig.ResizeConfigs.Add("small", new ResizeConfig() { FileFilter = "*.jpg", FilenamePattern = "small/{name}", ResizeMethod = ResizeMethod.max_height, MaxWidth = 1000, MaxHeight = 50, ClearMetadata = true });
            var smallFolderPath = Path.Combine(tempFolderPath, "small");
            var first = files.Add(tempFolderPath, "01.jpg", smallFolderPath, "01.jpg", null, null, null, 200, 100);
            var second = files.Add(tempFolderPath, "02.jpg", smallFolderPath, "02.jpg", null, null, null, 200, 100);
            files.CreateFiles();
            var allFiles = new List<ExifFile>() { new ExifFile(first), new ExifFile(second) };

            new ActionRunner(appConfig, reporter).Run(new Action() { Type = ActionType.resize, Config = "small" }, tempFolder, token, allFiles);

            files.ValidateImageSize(100, 50);
            Directory.GetFiles(smallFolderPath).Select(f => Path.GetFileName(f)).Should().BeEquivalentTo("01.jpg", "02.jpg");
            allFiles.Should().HaveCount(2, "the folder's listing adds no second entry for a photo the list has");
            reporter.Of(MessageType.Error).Should().BeEmpty();
        }

        [Test]
        public void ConvertActionBeforeTheMoveOfTheRaws()
        {
            // As an import runs them: the conversion puts each JPG next to its RAW, leaving the camera's JPG of a RAW+JPG pair as it
            // is, and gives the JPG it makes its hash file; then a rename without the additional files takes only the RAWs into the
            // RAW folder
            var appConfig = new AppConfig();
            appConfig.ConvertConfigs.Add("jpg", new ConvertConfig() { ExtensionCase = CharacterCasing.upper });
            appConfig.RenameConfigs.Add("raw", new RenameConfig() { FileFilter = "*.CR3", FilenamePattern = "RAW/{name}", ExtensionCase = CharacterCasing.upper, AdditionalFiles = false });
            File.WriteAllBytes(Path.Combine(tempFolderPath, "a.CR3"), TestRaws.Cr3(TestRaws.Jpeg(64, 48), TestRaws.Jpeg(32, 24), TestRaws.Jpeg(16, 12)));
            File.WriteAllBytes(Path.Combine(tempFolderPath, "b.CR3"), TestRaws.Cr3(TestRaws.Jpeg(64, 48), TestRaws.Jpeg(32, 24), TestRaws.Jpeg(16, 12)));
            File.WriteAllText(Path.Combine(tempFolderPath, "b.JPG"), "the camera's");
            var runner = new ActionRunner(appConfig, reporter);

            runner.Run(new Action() { Type = ActionType.convert, Config = "jpg" }, tempFolder, token, new List<ExifFile>());
            runner.Run(new Action() { Type = ActionType.rename, Config = "raw" }, tempFolder, token, new List<ExifFile>());

            Directory.GetFiles(tempFolderPath).Select(f => Path.GetFileName(f)).Should().BeEquivalentTo("a.JPG", ".a.JPG.md5", "b.JPG");
            Directory.GetFiles(rawFolderPath).Select(f => Path.GetFileName(f)).Should().BeEquivalentTo("a.CR3", "b.CR3");
            File.ReadAllText(Path.Combine(tempFolderPath, "b.JPG")).Should().Be("the camera's");
            reporter.Of(MessageType.Error).Should().BeEmpty();
        }
    }
}
