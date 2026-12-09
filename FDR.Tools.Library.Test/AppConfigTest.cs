using System;
using System.IO;
using NUnit.Framework;
using AwesomeAssertions;
using Newtonsoft.Json;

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
            // An import action that names a rename config which doesn't exist (a typo in the configurations file)
            var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString() + ".json");
            File.WriteAllText(file, "{ \"RenameConfigs\": { \"r\": { \"FilenamePattern\": \"{name}\" } }, \"ImportConfigs\": { \"camera\": { \"DestRoot\": \"dummy\", \"Actions\": [ { \"Type\": \"rename\", \"Config\": \"typo\" } ] } } }");
            try
            {
                System.Action load = () => AppConfig.Load(file);
                load.Should().Throw<InvalidDataException>().WithMessage($"The configurations file {file} has an error in ImportConfigs \"camera\": The rename action's Config \"typo\" isn't one of the RenameConfigs! Add it there, or correct the name.");
            }
            finally
            {
                File.Delete(file);
            }
        }

        [Test]
        public void AnImportsCleanupActionStopsTheConfigurationsFile()
        {
            // Right after an import, a missing JPG doesn't mean a culled photo, so Cleanup would delete RAWs nobody has seen: the
            // configurations file names the import to correct, before anything is copied
            var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString() + ".json");
            File.WriteAllText(file, """{ "ImportConfigs": { "camera": { "DestRoot": "dummy", "Actions": [ { "Type": "hash" }, { "Type": "cleanup" } ] } } }""");
            try
            {
                System.Action load = () => AppConfig.Load(file);
                load.Should().Throw<InvalidDataException>().WithMessage($"The configurations file {file} has an error in ImportConfigs \"camera\": Cleanup can't be an import's action.");
            }
            finally
            {
                File.Delete(file);
            }
        }

        [Test]
        public void AnImportsMoveActionSaysWhatToWriteInstead()
        {
            // A configurations file from before: the move action is gone, as a rename does it (its MoveConfigs section is ignored), and the
            // message says how to write it as a rename
            var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString() + ".json");
            File.WriteAllText(file, """{ "MoveConfigs": { "raw": { "FileFilter": "*.CR3", "FilenamePattern": "RAW/{name}" } }, "ImportConfigs": { "camera": { "DestRoot": "dummy", "Actions": [ { "Type": "move", "Config": "raw" } ] } } }""");
            try
            {
                System.Action load = () => AppConfig.Load(file);
                load.Should().Throw<InvalidDataException>().WithMessage($"The configurations file {file} has an error in ImportConfigs \"camera\": The move action is gone: move its configuration from MoveConfigs into RenameConfigs with \"AdditionalFiles\": false, as a move's default was, and make the action a rename.");
            }
            finally
            {
                File.Delete(file);
            }
        }

        // A setting gone from the program, or a value gone from an enum setting: still read from a configurations file, so the validation
        // stops with the attribute's message, which says what to write instead. Without them, or with a value that isn't gone, a
        // configuration is valid; a blank text is no value.
        [TestCase("""{ "Shape": "square" }""", "square is gone: use round.")]
        [TestCase("""{ "Old": "x" }""", "Old is gone: use New.")]
        [TestCase("""{ "Shape": "round" }""", null)]
        [TestCase("""{ "Old": "  " }""", null)]
        [TestCase("""{ }""", null)]
        public void AnObsoleteSettingOrValueSaysWhatToWriteInstead(string json, string message)
        {
            var config = JsonConvert.DeserializeObject<ObsoleteTestConfig>(json)!;

            System.Action validate = () => config.Validate();

            if (message == null)
                validate.Should().NotThrow();
            else
                validate.Should().Throw<InvalidDataException>().WithMessage(message);
        }

        // No configuration can skip the check of what's gone: Validate runs it before the configuration's own checks, and
        // Validate(appConfig) runs Validate before the checks of the configurations it names, whatever the configuration's
        // overrides do (the test configuration's call no base). Validate itself can't be overridden.
        [TestCase("""{ "Old": "x", "FailOwnCheck": true, "FailNamedCheck": true }""", "Old is gone: use New.")]
        [TestCase("""{ "FailOwnCheck": true, "FailNamedCheck": true }""", "Own check")]
        [TestCase("""{ "FailNamedCheck": true }""", "Named check")]
        public void NoConfigurationSkipsTheCheckOfWhatsGone(string json, string message)
        {
            var config = JsonConvert.DeserializeObject<ObsoleteTestConfig>(json)!;

            System.Action validate = () => config.Validate(new AppConfig());

            validate.Should().Throw<InvalidDataException>().WithMessage(message);
        }

        public enum ObsoleteTestShape
        {
            round,
            [Obsolete("square is gone: use round.", true)]
            square
        }

        private sealed class ObsoleteTestConfig : ConfigPartBase
        {
            public ObsoleteTestShape Shape { get; set; }

            [Obsolete("Old is gone: use New.", true)]
            [JsonProperty]
            private string? Old { get; set; }

            public bool FailOwnCheck { get; set; }

            public bool FailNamedCheck { get; set; }

            protected override void ValidateOwnSettings()
            {
                if (FailOwnCheck) throw new InvalidDataException("Own check");
            }

            protected override void ValidateNamedConfigurations(AppConfig appConfig)
            {
                if (FailNamedCheck) throw new InvalidDataException("Named check");
            }
        }

        // What the JSON reader can't take (a value of the wrong type, e.g. an action type that doesn't exist, or broken JSON)
        // fails before the validation: its error is reported as one of the configurations file, with the reader's place in it
        [TestCase("{ \"ImportConfigs\": { \"camera\": { \"DestRoot\": \"dummy\", \"Actions\": [ { \"Type\": \"copy\" } ] } } }", "*has an error: Error converting value \"copy\" to type*Path 'ImportConfigs.camera.Actions[0].Type', line 1, position *")]
        [TestCase("{ \"RenameConfigs\": { \"r\": { \"FilenamePattern\": \"{name}\" }", "*has an error: *line 1, position *")]
        public void WhatTheJsonReaderCantTakeNamesTheFile(string json, string message)
        {
            var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString() + ".json");
            File.WriteAllText(file, json);
            try
            {
                System.Action load = () => AppConfig.Load(file);
                load.Should().Throw<InvalidDataException>().WithMessage($"The configurations file {file} " + message.TrimStart('*'));
            }
            finally
            {
                File.Delete(file);
            }
        }

        [TestCase("""{ "RenameConfigs": { "r": { "FilenamePattern": "{name}" } } }""")]
        [TestCase("""{ "FormatVersion": 1, "RenameConfigs": { "r": { "FilenamePattern": "{name}" } } }""")]
        public void AFileInTheCurrentFormatLoads(string json)
        {
            var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString() + ".json");
            File.WriteAllText(file, json);
            try
            {
                AppConfig.Load(file).RenameConfigs.Should().ContainKey("r");
            }
            finally
            {
                File.Delete(file);
            }
        }

        [TestCase("")]
        [TestCase(""", "RenameConfigs": [ "reshaped" ]""")]
        public void AFileInANewerFormatSaysToUpdate(string rest)
        {
            var newer = AppConfig.CurrentFormatVersion + 1;
            var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString() + ".json");
            File.WriteAllText(file, $$"""{ "FormatVersion": {{newer}}{{rest}} }""");
            try
            {
                System.Action load = () => AppConfig.Load(file);
                // Told from a broken file, whose previous version the Settings page offers
                load.Should().Throw<InvalidDataException>().WithMessage($"The configurations file {file} was saved by a newer version, in format {newer}, and this version reads up to format {AppConfig.CurrentFormatVersion}. Update to a newer version to use it.")
                    .Where(error => AppConfig.IsNewerFormat(error));
            }
            finally
            {
                File.Delete(file);
            }
        }

        [Test]
        public void TheImportConfigurationsUsingAConfigurationAreTheOnesWhoseActionsNameIt()
        {
            var config = JsonConvert.DeserializeObject<AppConfig>("""
                {
                  "ImportConfigs": {
                    "card": { "Actions": [ { "Type": "rename", "Config": "raw" }, { "Type": "resize", "Config": "small" } ] },
                    "phone": { "Actions": [ { "Type": "hash" }, { "Type": "rename", "Config": "raw" } ] },
                    "drone": { "Actions": [ { "Type": "convert", "Config": "raw" }, { "Type": "rename", "Config": "Raw" } ] }
                  }
                }
                """)!;

            config.ImportConfigsUsing(nameof(AppConfig.RenameConfigs), "raw").Should().Equal("card", "phone");
            config.ImportConfigsUsing(nameof(AppConfig.ResizeConfigs), "small").Should().Equal("card");
            config.ImportConfigsUsing(nameof(AppConfig.ResizeConfigs), "raw").Should().BeEmpty();
        }

        [Test]
        public void ACopyWithChangesHasTheChangedConfigurationsAndKeepsTheOthers()
        {
            var config = JsonConvert.DeserializeObject<AppConfig>("""
                {
                  "RenameConfigs": { "raw": { "FilenamePattern": "RAW/{name}" }, "numbers": { "FilenamePattern": "{counter:3}" } },
                  "ResizeConfigs": { "small": { "MaxWidth": 800, "MaxHeight": 800 } },
                  "ConvertConfigs": { "jpg": { "FilenamePattern": "{name}" } },
                  "ImportConfigs": { "card": { "Actions": [ { "Type": "rename", "Config": "raw" } ] } },
                  "Variables": { "library": "/photos" }
                }
                """)!;
            var raw = config.RenameConfigs["raw"];
            var edited = new RenameConfig() { FilenamePattern = "RAWS/{name}" };
            var added = new ResizeConfig() { MaxWidth = 1600, MaxHeight = 1600 };

            var copy = config.With([new ConfigChange(nameof(AppConfig.RenameConfigs), "raw", edited, null), new ConfigChange(nameof(AppConfig.ResizeConfigs), "large", added, null), new ConfigChange(nameof(AppConfig.ConvertConfigs), "jpg", null, "any")]);

            copy.RenameConfigs.Keys.Should().Equal("raw", "numbers");
            copy.RenameConfigs["raw"].Should().BeSameAs(edited);
            copy.RenameConfigs["numbers"].Should().BeSameAs(config.RenameConfigs["numbers"]);
            copy.ResizeConfigs.Keys.Should().Equal("small", "large");
            copy.ResizeConfigs["large"].Should().BeSameAs(added);
            copy.ConvertConfigs.Should().BeEmpty();
            copy.ImportConfigs["card"].Should().BeSameAs(config.ImportConfigs["card"]);
            copy.Variables.Should().Equal(config.Variables);
            config.RenameConfigs["raw"].Should().BeSameAs(raw);
            config.ResizeConfigs.Keys.Should().Equal("small");
            config.ConvertConfigs.Keys.Should().Equal("jpg");
        }

        [Test]
        public void ACopyWithChangesRefusesAConfigurationOfAnotherSection()
        {
            var config = new AppConfig();

            System.Action resizeAsRename = () => config.With([new ConfigChange(nameof(AppConfig.RenameConfigs), "small", new ResizeConfig(), null)]);
            System.Action variables = () => config.With([new ConfigChange(nameof(AppConfig.Variables), "library", new RenameConfig(), null)]);

            resizeAsRename.Should().Throw<ArgumentException>().WithMessage("A ResizeConfig can't be put into RenameConfigs.*");
            variables.Should().Throw<ArgumentException>().WithMessage("Variables isn't a section of configurations.*");
        }

        [TestCase("0", "*has an error: FormatVersion is 0, but the formats start at 1.")]
        [TestCase("-1", "*has an error: FormatVersion is -1, but the formats start at 1.")]
        [TestCase("\"one\"", "*has an error: *FormatVersion*")]
        public void AFormatVersionBelowTheFirstOrNotANumberIsAnError(string version, string message)
        {
            var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString() + ".json");
            File.WriteAllText(file, $$"""{ "FormatVersion": {{version}} }""");
            try
            {
                System.Action load = () => AppConfig.Load(file);
                load.Should().Throw<InvalidDataException>().WithMessage($"The configurations file {file} " + message.TrimStart('*'));
            }
            finally
            {
                File.Delete(file);
            }
        }
    }
}