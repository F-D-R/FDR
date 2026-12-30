using System.IO;
using AwesomeAssertions;
using FDR.Tools.Library;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class MeasuredEyeStoreTest : TuningTestBase
    {
        private static readonly MeasuredEye Eye = new("a41f", 1040, 780, Measuring.Version, new SharpnessMeasure(1041, 781, 0.2816, 152), new LightMeasure(40, 62, 0.0007, 0.143), 29.2);

        private MeasuredEyeStore NewStore() => new(Path.Combine(tempFolderPath, "work"));

        [Test]
        public void ItsKeptAsItWasMeasured()
        {
            var tooEven = Eye with { Sample = "b52e", Sharpness = new SharpnessMeasure(1, 2, null, 3) };
            var store = NewStore();
            store.Add(Eye);
            store.Add(tooEven);

            foreach (var read in new[] { store, NewStore() }) read.Load().Values.Should().BeEquivalentTo([Eye, tooEven]);
        }

        [Test]
        public void EachPlaceIsAnotherEye()
        {
            var store = NewStore();
            store.Add(Eye);
            store.Add(Eye with { X = 1 });
            store.Add(Eye with { Y = 2 });
            store.Add(Eye with { Detail = 30 });

            store.Load().Keys.Should().BeEquivalentTo([("a41f", 1040, 780), ("a41f", 1, 780), ("a41f", 1040, 2)]);
            store.Load()[("a41f", 1040, 780)].Detail.Should().Be(30, "the last one counts");
        }

        [Test]
        public void OnlyWhatTheMeasuringOfNowTellsCounts()
        {
            var store = NewStore();
            store.Add(Eye);
            store.Add(Eye with { MeasuringVersion = Measuring.Version - 1, Detail = 1 });
            store.Add(Eye with { Sample = "b52e", MeasuringVersion = Measuring.Version - 1 });

            store.Load().Values.Should().Equal(Eye);
        }

        [Test]
        public void ALineWithoutAllOfItIsLeftOut()
        {
            var store = NewStore();
            store.Add(Eye);
            File.AppendAllText(store.FilePath, $$$"""
                {"x":1,"y":2,"measuringVersion":{{{Measuring.Version}}},"sharpness":{"centreX":1,"centreY":2,"strongEdges":3},"light":{"median":1.0}}
                {"sample":"b","x":1,"y":2,"measuringVersion":{{{Measuring.Version}}},"light":{"median":1.0}}
                {"sample":"c","x":1,"y":2,"measuringVersion":{{{Measuring.Version}}},"sharpness":{"centreX":1,"centreY":2,"strongEdges":3}}
                {"sample":"d","x":1,"y":2,"meas
                """);

            store.Load().Values.Should().Equal(Eye);
        }
    }
}
