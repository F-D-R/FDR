using System;
using System.IO;
using NUnit.Framework;
using AwesomeAssertions;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class ImportConfigTest
    {
        [Test]
        public void ImportRuleTests()
        {
            var rule = new ImportRule();
            rule.Should().NotBeNull();
            System.Action validate = () => rule.Validate();

            rule.Param = null;
            validate.Should().Throw<InvalidDataException>("Invalid Param");
            rule.Param = "dummy";
            validate.Should().NotThrow();
        }

        [Test]
        public void ImportConfigTests()
        {
            var appConfig = new AppConfig();
            appConfig.Should().NotBeNull();
            var config = new ImportConfig();
            config.Should().NotBeNull();
            System.Action validate = () => config.Validate();

            config.DestRoot = null;
            validate.Should().Throw<InvalidDataException>("Invalid DestRoot");
            config.DestRoot = "dummy";
            validate.Should().NotThrow();

            config.DateFormat = null!;
            validate.Should().Throw<InvalidDataException>("Invalid DateFormat");
            config.DateFormat = "yyMMdd";
            validate.Should().NotThrow();

            config.FileFilter = null!;
            config.FileFilter.Should().NotBeNullOrWhiteSpace();

            config.Rules.Should().HaveCount(0);
            config.Rules.Add(null!);
            config.Rules.Should().HaveCount(1);
            validate.Should().Throw<NullReferenceException>("Rules with null item");
            config.Rules.Clear();
            config.Rules.Should().HaveCount(0);
            config.Rules.Add(new ImportRule() { Param = null });
            config.Rules.Should().HaveCount(1);
            validate.Should().Throw<InvalidDataException>("Invalid Rule");
            config.Rules.Clear();
            config.Rules.Should().HaveCount(0);
            config.Rules.Add(new ImportRule() { Param = "dummy" });
            config.Rules.Should().HaveCount(1);
            validate.Should().NotThrow();

            // The import config alone checks its actions' names; whether the named configurations exist, the AppConfig checks
            appConfig.ImportConfigs.Add("test", config);
            System.Action validateAll = () => appConfig.Validate();
            config.Actions.Should().HaveCount(0);
            var a = new Action() { Type = ActionType.hash };
            a.Should().NotBeNull();
            config.Actions.Add(a);
            config.Actions.Should().HaveCount(1);
            validate.Should().NotThrow();
            // Cleanup can't be an import's action: right after an import, a missing JPG doesn't mean a culled photo. The message
            // exactly, as WithMessage ignores the letter case.
            a.Type = ActionType.cleanup;
            validate.Should().Throw<InvalidDataException>("Cleanup action in an import").Which.Message.Should().Be("Cleanup can't be an import's action.");
            a.Type = ActionType.rename;
            a.Config = null;
            validate.Should().Throw<InvalidDataException>("Rename action without ActionConfig");
            a.Type = ActionType.rename;
            a.Config = "rename";
            validate.Should().NotThrow();
            validateAll.Should().Throw<InvalidDataException>("Rename action with invalid ActionConfig");
            appConfig.RenameConfigs.Add("rename", new RenameConfig());
            appConfig.RenameConfigs.Should().HaveCount(1);
            validateAll.Should().NotThrow();
            a.Type = ActionType.resize;
            a.Config = null;
            validate.Should().Throw<InvalidDataException>("Resize action without ActionConfig");
            a.Type = ActionType.resize;
            a.Config = "resize";
            validateAll.Should().Throw<InvalidDataException>("Resize action with invalid ActionConfig");
            appConfig.ResizeConfigs.Add("resize", new ResizeConfig() { MaxWidth = 10, MaxHeight = 10 });
            appConfig.ResizeConfigs.Should().HaveCount(1);
            validateAll.Should().NotThrow();
            // The move action is gone, as a rename does it
            a.Type = Enum.Parse<ActionType>("move");
            a.Config = "resize";
            validate.Should().Throw<InvalidDataException>("Obsolete move action").WithMessage("The move action is gone: *");
            config.Actions.Clear();
            config.Actions.Should().HaveCount(0);
            validate.Should().NotThrow();
        }

        [Test]
        public void CloneIsADeepCopy()
        {
            var config = new ImportConfig() { Name = "camera", DestRoot = "dummy", DestStructure = FolderStructure.year_month, DateFormat = "yyyyMMdd", FileFilter = "*.CR3" };
            config.Rules.Add(new ImportRule() { Type = ImportRuleType.contains_folder, Param = "???CANON" });
            config.Actions.Add(new Action() { Type = ActionType.rename, Config = "rename" });

            var clone = config.Clone();

            clone.Should().BeEquivalentTo(config);
            clone.Rules.Should().NotBeSameAs(config.Rules);
            clone.Actions.Should().NotBeSameAs(config.Actions);
            clone.Actions[0].Should().NotBeSameAs(config.Actions[0]);

            // Changing the copy leaves the original as it was
            clone.Actions[0].Config = "other";
            clone.Actions.Clear();
            clone.Rules.Clear();
            config.Actions.Should().ContainSingle().Which.Config.Should().Be("rename");
            config.Rules.Should().ContainSingle().Which.Param.Should().Be("???CANON");
        }
    }
}