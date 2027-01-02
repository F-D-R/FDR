using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AwesomeAssertions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    // Which settings the sync with the central configurations file shares, as their Sync marks say (SharedSettings)
    [TestFixture]
    public class SharedSettingsTest
    {
        // Each one, so a new setting is decided on: the folder settings and Measure's each on its own, a limit set as one, as its limits
        // are checked together, an output's shared settings as one
        [Test]
        public void TheSharedSettingsAreListed()
        {
            SharedSettings.Paths.Should().Equal("JpgFolder", "RawFolder", "RateSettings.SharpnessLimits.Eye", "RateSettings.SharpnessLimits.TrackedFaceOrHead", "RateSettings.SharpnessLimits.AutofocusPointsInFocus",
                "RateSettings.SharpnessLimits.EyeSizeCorrection",
                "RateSettings.Poses.LikenessPercent", "RateSettings.Poses.FrameShiftPercent", "RateSettings.Poses.TimeWindowSeconds", "RateSettings.Movements.ShortestSeconds", "RateSettings.Movements.BestPerMovement",
                "RateSettings.ExcelList", "RateSettings.XmpSidecars", "RateSettings.FastStoneMarks");
        }

        // So a new one is decided on too; the named configurations and the variables have their own merge, by name
        [Test]
        public void EveryPropertyAtTheTopIsMarked()
        {
            var marks = typeof(AppConfig).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(property => (property.Name, property.GetCustomAttribute<SyncAttribute>()?.Type)).ToList();

            marks.Should().Equal((nameof(AppConfig.RenameConfigs), SyncType.ByName), (nameof(AppConfig.ResizeConfigs), SyncType.ByName), (nameof(AppConfig.ConvertConfigs), SyncType.ByName),
                (nameof(AppConfig.ImportConfigs), SyncType.ByName), (nameof(AppConfig.Variables), SyncType.ByName), (nameof(AppConfig.JpgFolder), SyncType.EachSettingOnItsOwn),
                (nameof(AppConfig.RawFolder), SyncType.EachSettingOnItsOwn), (nameof(AppConfig.RateSettings), SyncType.EachSettingOnItsOwn),
                (nameof(AppConfig.LibraryDatabaseFile), SyncType.ThisComputersOwn), (nameof(AppConfig.LibraryBackupFolder), SyncType.ThisComputersOwn));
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

            [Sync(SyncType.ThisComputersOwn)]
            public int Own { get; set; }

            public Local Local { get; } = new();

            public static int Static { get; set; }
        }

        private sealed class Inner
        {
            public int Value { get; set; }
        }

        [Sync(SyncType.ThisComputersOwn)]
        private sealed class Local
        {
            public int Value { get; set; }
        }

        // The nearest mark says how a setting is shared: a property's before its class's; a text is a setting, not a group; what's
        // merged by name is left to its own merge, and what's each computer's own isn't shared
        [Test]
        public void ThePropertysMarkOverridesItsClasss()
        {
            SharedSettings.In(typeof(Group)).Should().Equal("Name", "Together", "Apart.First", "Apart.Second", "Whole", "Inner.Value");
        }

        // A setting taken as one leaves out what's each computer's own, in any letter case, e.g. the Excel list's on/off: it's never
        // compared, also when it can't be read, nor written, and a file keeps its own when the rest is written over it. What this
        // version doesn't know of it goes then, as it can't be checked with the rest, as a limit set is written whole.
        [Test]
        public void TheComputersOwnIsLeftOutOfASettingTakenAsOne()
        {
            var file = JObject.Parse("""{ "RateSettings": { "ExcelList": { "write": true, "Name": "list.xlsx", "Unknown": 1 } } }""");
            var unreadable = JObject.Parse("""{ "RateSettings": { "ExcelList": { "Write": "maybe", "write": true, "Name": "list.xlsx" } } }""");
            var empty = new JObject();

            SharedSettings.ValueIn(file, "RateSettings.ExcelList").ToString(Formatting.None).Should().Be("""{"Name":"list.xlsx"}""");
            SharedSettings.ValueIn(unreadable, "RateSettings.ExcelList").ToString(Formatting.None).Should().Be("""{"Name":"list.xlsx"}""");
            SharedSettings.DefaultOf("RateSettings.ExcelList").ToString(Formatting.None).Should().Be("""{"Name":"{pfolder}_measurements.xlsx"}""");
            SharedSettings.SetInto(file, "RateSettings.ExcelList", JObject.Parse("""{ "Name": "other.xlsx" }"""));
            SharedSettings.SetInto(empty, "RateSettings.ExcelList", JObject.Parse("""{ "Name": "other.xlsx" }"""));

            file.ToString(Formatting.None).Should().Be("""{"RateSettings":{"ExcelList":{"write":true,"Name":"other.xlsx"}}}""");
            empty.ToString(Formatting.None).Should().Be("""{"RateSettings":{"ExcelList":{"Name":"other.xlsx"}}}""");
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
