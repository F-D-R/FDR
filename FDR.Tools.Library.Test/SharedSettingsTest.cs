using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    // Which settings the sync with the central configurations file shares, as their Sync marks say (SharedSettings)
    [TestFixture]
    public class SharedSettingsTest
    {
        // Each one, so a new setting is decided on: the folder settings and Rate's each on its own, a limit set as one, as its limits
        // are checked together
        [Test]
        public void TheSharedSettingsAreListed()
        {
            SharedSettings.Paths.Should().Equal("JpgFolder", "RawFolder", "RateSettings.SharpnessLimits.TrackedEyeFaceOrHead", "RateSettings.SharpnessLimits.AutofocusPointsInFocus",
                "RateSettings.Poses.FrameShiftPercent", "RateSettings.Poses.TimeWindowSeconds", "RateSettings.Poses.LikenessPercent", "RateSettings.Movements.ShortestSeconds", "RateSettings.Movements.BestPerMovement");
        }

        // So a new one is decided on too; the named configurations and the variables have their own merge, by name
        [Test]
        public void EveryPropertyAtTheTopIsMarked()
        {
            var marks = typeof(AppConfig).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(property => (property.Name, property.GetCustomAttribute<SyncAttribute>()?.Type)).ToList();

            marks.Should().Equal((nameof(AppConfig.RenameConfigs), SyncType.ByName), (nameof(AppConfig.ResizeConfigs), SyncType.ByName), (nameof(AppConfig.ConvertConfigs), SyncType.ByName),
                (nameof(AppConfig.ImportConfigs), SyncType.ByName), (nameof(AppConfig.Variables), SyncType.ByName), (nameof(AppConfig.JpgFolder), SyncType.EachSettingOnItsOwn),
                (nameof(AppConfig.RawFolder), SyncType.EachSettingOnItsOwn), (nameof(AppConfig.RateSettings), SyncType.EachSettingOnItsOwn));
            marks.Where(mark => mark.Type == SyncType.ByName).Select(mark => mark.Name).Should().BeEquivalentTo(AppConfig.Sections.Append(nameof(AppConfig.Variables)));
            typeof(AppConfig).GetCustomAttribute<EveryPropertyMarkedForSyncAttribute>().Should().NotBeNull();
        }

        [Sync(SyncType.AsOne)]
        private sealed class Together
        {
            public int First { get; set; }

            public int Second { get; set; }
        }

        private sealed class Group
        {
            public string Name { get; set; } = "";

            public Together Together { get; } = new();

            [Sync(SyncType.EachSettingOnItsOwn)]
            public Together Apart { get; } = new();

            [Sync(SyncType.AsOne)]
            public Inner Whole { get; } = new();

            public Inner Inner { get; } = new();

            [Sync(SyncType.ByName)]
            public Dictionary<string, Inner> Named { get; } = new();

            public static int Static { get; set; }
        }

        private sealed class Inner
        {
            public int Value { get; set; }
        }

        // The nearest mark says how a setting is shared: a property's before its class's; a text is a setting, not a group; what's
        // merged by name is left to its own merge
        [Test]
        public void ThePropertysMarkOverridesItsClasss()
        {
            SharedSettings.In(typeof(Group)).Should().Equal("Name", "Together", "Apart.First", "Apart.Second", "Whole", "Inner.Value");
        }

        [EveryPropertyMarkedForSync]
        private sealed class Root
        {
            [Sync(SyncType.EachSettingOnItsOwn)]
            public Inner Marked { get; } = new();

            [Sync(SyncType.ByName)]
            public Dictionary<string, Inner> Named { get; } = new();

            public Together Unmarked { get; } = new();
        }

        private sealed class Outer
        {
            public Root Inside { get; } = new();
        }

        [EveryPropertyMarkedForSync]
        private sealed class MarkedRoot
        {
            [Sync(SyncType.EachSettingOnItsOwn)]
            public Inner Marked { get; } = new();

            [Sync(SyncType.AsOne)]
            public Together Together { get; } = new();
        }

        // Rather caught late than spoil the configurations: the sync stops before anything is written, as it does for any file it
        // can't read, with its usual warning. Its own class's mark isn't the property's, and only the marked class's properties
        // need one.
        [Test]
        public void APropertyWithoutAMarkStopsTheSync()
        {
            FluentActions.Invoking(() => SharedSettings.In(typeof(Root)).ToList()).Should().Throw<InvalidDataException>()
                .WithMessage("The setting Unmarked has no mark telling the sync whether it's shared, so this version can't sync the configurations safely.");
            FluentActions.Invoking(() => SharedSettings.In(typeof(Outer)).ToList()).Should().Throw<InvalidDataException>()
                .WithMessage("The setting Inside.Unmarked has no mark *");
            SharedSettings.In(typeof(MarkedRoot)).Should().Equal("Marked.Value", "Together");
        }
    }
}
