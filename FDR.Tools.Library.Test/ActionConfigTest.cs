using System;
using System.IO;
using NUnit.Framework;
using FluentAssertions;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class ActionConfigTest
    {
        [Test]
        public void ActionClassTests()
        {
            var appConfig = new AppConfig();
            appConfig.Should().NotBeNull();
            var config = new Action(appConfig);
            config.Should().NotBeNull();
            System.Action validate = () => config.Validate();

            config.Type = ActionType.hash;
            config.Config = null;
            validate.Should().NotThrow();

            config.Type = ActionType.rehash;
            config.Config = null;
            validate.Should().NotThrow();

            config.Type = (ActionType)9999;
            config.Config = null;
            validate.Should().Throw<NotImplementedException>("Invalid action type");

            config.Type = ActionType.rename;
            config.Config = null;
            validate.Should().Throw<InvalidDataException>("Missing rename config name").WithMessage("The rename action has no Config! Set it to the name of one of the RenameConfigs.");
            config.Type = ActionType.rename;
            config.Config = "dummy";
            validate.Should().Throw<InvalidDataException>("Missing rename config").WithMessage("The rename action's Config \"dummy\" isn't one of the RenameConfigs! Add it there, or correct the name.");
            appConfig.RenameConfigs.Add("dummy", new RenameConfig());
            appConfig.RenameConfigs.Should().HaveCount(1);
            validate.Should().NotThrow();

            config.Type = ActionType.resize;
            config.Config = null;
            validate.Should().Throw<InvalidDataException>("Missing resize config name");
            config.Type = ActionType.resize;
            config.Config = "dummy";
            validate.Should().Throw<InvalidDataException>("Missing resize config").WithMessage("*\"dummy\" isn't one of the ResizeConfigs*");
            appConfig.ResizeConfigs.Add("dummy", new ResizeConfig());
            appConfig.ResizeConfigs.Should().HaveCount(1);
            validate.Should().NotThrow();

            config.Type = ActionType.move;
            config.Config = null;
            validate.Should().Throw<InvalidDataException>("Missing move config name");
            config.Type = ActionType.move;
            config.Config = "dummy";
            validate.Should().Throw<InvalidDataException>("Missing move config").WithMessage("*\"dummy\" isn't one of the MoveConfigs*");
            appConfig.MoveConfigs.Add("dummy", new MoveConfig());
            appConfig.MoveConfigs.Should().HaveCount(1);
            validate.Should().NotThrow();

            config = new Action();     // without AppConfig
            config.Should().NotBeNull();
            validate = () => config.Validate();

            config.Type = ActionType.hash;
            validate.Should().NotThrow();

            config.Type = ActionType.rehash;
            validate.Should().NotThrow();

            config.Type = ActionType.rename;
            config.Config = "dummy";
            validate.Should().Throw<InvalidDataException>("Missing rename config");

            config.Type = ActionType.resize;
            config.Config = "dummy";
            validate.Should().Throw<InvalidDataException>("Missing resize config");

            config.Type = ActionType.move;
            config.Config = "dummy";
            validate.Should().Throw<InvalidDataException>("Missing move config");
        }

        [Test]
        public void ActionsTests()
        {
            var appConfig = new AppConfig();
            appConfig.Should().NotBeNull();
            System.Action validate = () => appConfig.Validate();
            validate.Should().NotThrow();

            var actions = new Actions(appConfig);
            actions.Should().NotBeNull();
            actions.Should().HaveCount(0);

            var a = new Action() { Type = ActionType.hash };
            a.Should().NotBeNull();
            actions.Add(a);
            a = new Action() { Type = ActionType.rehash };
            a.Should().NotBeNull();
            actions.Add(a);
            actions.Should().HaveCount(2);
            validate.Should().NotThrow();
        }
    }
}