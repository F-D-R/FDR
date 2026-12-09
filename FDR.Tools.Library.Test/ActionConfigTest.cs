using System;
using System.IO;
using NUnit.Framework;
using AwesomeAssertions;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class ActionConfigTest
    {
        [Test]
        public void ActionClassTests()
        {
            // An action is plain data: Validate() checks what it can alone, Validate(appConfig) also that its configuration exists
            var appConfig = new AppConfig();
            var config = new Action();
            config.Should().NotBeNull();
            System.Action validate = () => config.Validate();
            System.Action validateIn = () => config.Validate(appConfig);

            config.Type = ActionType.hash;
            config.Config = null;
            validate.Should().NotThrow();
            validateIn.Should().NotThrow();

            config.Type = ActionType.cleanup;
            config.Config = null;
            validate.Should().NotThrow();
            validateIn.Should().NotThrow();

            config.Type = (ActionType)9999;
            config.Config = null;
            validate.Should().Throw<NotImplementedException>("Invalid action type");

            config.Type = ActionType.rename;
            config.Config = null;
            validate.Should().Throw<InvalidDataException>("Missing rename config name").WithMessage("The rename action has no Config! Set it to the name of one of the RenameConfigs.");
            config.Config = "dummy";
            validate.Should().NotThrow("the action alone can't know whether the configuration exists");
            validateIn.Should().Throw<InvalidDataException>("Missing rename config").WithMessage("The rename action's Config \"dummy\" isn't one of the RenameConfigs! Add it there, or correct the name.");
            appConfig.RenameConfigs.Add("dummy", new RenameConfig());
            validateIn.Should().NotThrow();

            config.Type = ActionType.resize;
            config.Config = null;
            validate.Should().Throw<InvalidDataException>("Missing resize config name");
            config.Config = "dummy";
            validateIn.Should().Throw<InvalidDataException>("Missing resize config").WithMessage("*\"dummy\" isn't one of the ResizeConfigs*");
            appConfig.ResizeConfigs.Add("dummy", new ResizeConfig());
            validateIn.Should().NotThrow();

            // The move action is gone, as a rename does it: it's still read from a settings file, for the message
            config.Type = Enum.Parse<ActionType>("move");
            config.Config = "dummy";
            validate.Should().Throw<InvalidDataException>("Obsolete move action").WithMessage("The move action is gone: *");
            validateIn.Should().Throw<InvalidDataException>("Obsolete move action").WithMessage("The move action is gone: *");

            config.Type = ActionType.convert;
            config.Config = null;
            validate.Should().Throw<InvalidDataException>("Missing convert config name").WithMessage("The convert action has no Config! Set it to the name of one of the ConvertConfigs.");
            config.Config = "dummy";
            validateIn.Should().Throw<InvalidDataException>("Missing convert config").WithMessage("*\"dummy\" isn't one of the ConvertConfigs*");
            appConfig.ConvertConfigs.Add("dummy", new ConvertConfig());
            validateIn.Should().NotThrow();
        }

        [Test]
        public void ActionsTests()
        {
            // AppConfig.Validate checks that the configurations an import's actions name exist
            var appConfig = new AppConfig();
            System.Action validate = () => appConfig.Validate();
            validate.Should().NotThrow();

            var import = new ImportConfig() { DestRoot = "dummy" };
            import.Actions.Add(new Action() { Type = ActionType.hash });
            appConfig.ImportConfigs.Add("import", import);
            validate.Should().NotThrow();

            import.Actions.Add(new Action() { Type = ActionType.rename, Config = "rename" });
            validate.Should().Throw<InvalidDataException>().WithMessage("ImportConfigs \"import\": The rename action's Config \"rename\" isn't one of the RenameConfigs!*");
            appConfig.RenameConfigs.Add("rename", new RenameConfig());
            validate.Should().NotThrow();
        }

        [Test]
        public void AnActionsTextIsItsTypeWithItsConfiguration()
        {
            new Action() { Type = ActionType.rename, Config = "photos" }.ToString().Should().Be("Rename with photos");
            new Action() { Type = ActionType.resize, Config = "small" }.ToString().Should().Be("Resize with small");
            new Action() { Type = ActionType.convert, Config = "jpg" }.ToString().Should().Be("Convert with jpg");
            new Action() { Type = ActionType.hash }.ToString().Should().Be("Hash");
            new Action() { Type = ActionType.hash, Config = "ignored" }.ToString().Should().Be("Hash", "a hash takes no configuration");
        }
    }
}