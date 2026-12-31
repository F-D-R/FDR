using System.IO;
using System.Linq;
using AwesomeAssertions;
using FDR.Tools.Library;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class FoundStoreTest : TuningTestBase
    {
        private static readonly KeptFindings Kept = new("a41f", 1, Measuring.Version, new FoundByModel(1, new FoundHead(1000, 800, 177, 5.123, true), [new FoundEye(1040.1, 780.2, 3.4)], true), new FoundBox(1040, 780, 40, 40), [new FoundBox(1000.5, 1600, 300, 200)]);

        private FoundStore NewStore() => new(Path.Combine(tempFolderPath, "work"));

        [Test]
        public void ItsKeptAsItWasFound()
        {
            var nothing = new KeptFindings("b52e", 1, Measuring.Version, null, null, []);
            var store = NewStore();
            store.Load(1).Should().BeEmpty();
            store.Add(Kept);
            store.Add(nothing);

            foreach (var read in new[] { store.Load(1), NewStore().Load(1) })
            {
                read.Keys.Should().BeEquivalentTo("a41f", "b52e");
                read["a41f"].Should().BeEquivalentTo(Kept);
                read["b52e"].Should().BeEquivalentTo(nothing);
            }
        }

        [Test]
        public void AllThatIsComparedIsKept()
        {
            KeptFindings.Of("a41f", 1, new PhotoFindings(6000, 4000, [], Kept.Found, Kept.Measured, Kept.Others, ["Head 5.1, clear"]) { AnimalSize = 640.5 }).Should().Be(Kept with { AnimalSize = 640.5 });
        }

        // The ones of before have none
        [Test]
        public void TheSizeIsKeptIfItsKnown()
        {
            var store = NewStore();
            store.Add(Kept);
            store.Add(Kept with { Sample = "b52e", AnimalSize = 640.5 });

            File.ReadAllLines(store.FilePath).Select(line => line.Contains("animalSize") || line.Contains("hasSize")).Should().Equal(false, true);
            var read = NewStore().Load(1);
            (read["a41f"].AnimalSize, read["a41f"].HasSize, read["b52e"].AnimalSize, read["b52e"].HasSize).Should().Be((null, false, 640.5, true));
        }

        [Test]
        public void OnlyWhatThisVersionFoundCounts()
        {
            var store = NewStore();
            store.Add(Kept);
            store.Add(Kept with { ModelVersion = 2, Others = [] });
            store.Add(Kept with { Sample = "b52e", MeasuringVersion = Measuring.Version - 1 });

            store.Load(1).Values.Should().ContainSingle().Which.Others.Should().HaveCount(1);
            store.Load(2).Values.Should().ContainSingle().Which.Others.Should().BeEmpty();
            store.Load(3).Should().BeEmpty();
        }

        // Found before an eye had to be on its head: within 1.2 times its size, and 200 pixels at most
        [TestCase(100, 1120, 680, true)]
        [TestCase(100, 1120.1, 800, false)]
        [TestCase(100, 1000, 679.9, false)]
        [TestCase(177, 800, 1000, true)]
        [TestCase(177, 799.9, 800, false)]
        public void WhatWasFoundOffTheHeadIsLookedForAgain(int headSize, double x, double y, bool stays)
        {
            var store = NewStore();
            var found = new FoundByModel(1, new FoundHead(1000, 800, headSize, 5.123, true), [new FoundEye(1010, 810, 3.1)], true);
            store.Add(Kept with { Found = found with { Eyes = [new FoundEye(x, y, 3.1)] } });
            store.Add(Kept with { Sample = "b52e", Found = found with { Eyes = [.. found.Eyes, new FoundEye(x, y, 2.9)] } });
            store.Add(Kept with { Sample = "c63d", Found = null });

            store.Load(1).Keys.Should().BeEquivalentTo(stays ? ["a41f", "b52e", "c63d"] : new[] { "c63d" });
        }

        // As when the program was stopped while writing it
        [Test]
        public void ALineThatCantBeReadIsLeftOut()
        {
            var store = NewStore();
            store.Add(Kept);
            File.AppendAllText(store.FilePath, $$"""
                {"sample":"b52e","modelVersion":1,"meas
                {"modelVersion":1,"measuringVersion":{{Measuring.Version}},"others":[]}
                {"sample":"d74c","modelVersion":1,"measuringVersion":{{Measuring.Version}}}
                """);
            NewStore().Add(Kept with { Sample = "c63d" });

            foreach (var read in new[] { store, NewStore() }) read.Load(1).Keys.Should().BeEquivalentTo("a41f", "c63d");
        }

        [Test]
        public void ItCanBeDeleted()
        {
            var store = NewStore();
            store.Add(Kept);
            File.Delete(store.FilePath);

            store.Load(1).Should().BeEmpty();
            store.Add(Kept);
            store.Load(1).Keys.Single().Should().Be("a41f");
        }
    }
}
