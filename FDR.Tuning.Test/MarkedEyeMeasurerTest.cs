using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using FDR.Tools.Library;
using FDR.Tools.Library.Test;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace FDR.Tuning.Test
{
    public class MarkedEyeMeasurerTest : TuningTestBase
    {
        private WorkFolder workFolder = null!;
        private MarkedEyeMeasurer measurer = null!;

        [SetUp]
        public void NewMeasurer()
        {
            WriteConfigurations($$"""{ "FormatVersion": 1, "Variables": { "library": {{Quoted(tempFolderPath)}} }, "Tuning": { "WorkFolder": "<library>/work" } }""");
            var configService = NewConfigService();
            workFolder = new WorkFolder(configService, new TuningSettingsFile(configService));
            measurer = new MarkedEyeMeasurer(workFolder);
        }

        private SampleStore Store => workFolder.Open()!;

        // As the camera wrote it: a bright square on its dark ground at 300 to 400, 200 to 280, and around it nothing up to a far sharp edge
        private FileInfo RawOf(int number, ushort orientation = 1)
        {
            using var picture = new Image<Rgb24>(1200, 800, new Rgb24(40, 40, (byte)(40 + number)));
            picture.ProcessPixelRows(rows =>
            {
                for (var row = 200; row < 280; row++) rows.GetRowSpan(row)[300..400].Fill(new Rgb24(200, 200, 200));
            });
            using var jpeg = new MemoryStream();
            picture.SaveAsJpeg(jpeg);
            var raw = new FileInfo(Path.Combine(NewFolder($"photos{number}"), $"{number}.CR3"));
            File.WriteAllBytes(raw.FullName, TestRaws.Cr3(jpeg.ToArray(), orientation));
            return raw;
        }

        // The eye is at the square's left side
        private EyeToJudge AddMarked(int number, EyeLine? line, SharpnessAnswer word = SharpnessAnswer.Soft, ushort orientation = 1, int x = 300, int y = 240)
        {
            var photo = Store.AddRaw(RawOf(number, orientation), SampleCategory.Animal, null);
            Store.Add(new EarlierEye(photo.Id, x, y));
            Store.Add(new EyeSharpness(photo.Id, x, y, word, default));
            if (line != null) Store.Add(new EyeSize(photo.Id, x, y, line, default));
            return EyeToJudge.Of(Store.Load(), photo.Id)!;
        }

        private static readonly EyeLine Line = new(290, 240, 310, 240);

        private Task<int> MeasureMore() => measurer.MeasureMore(CancellationToken.None);

        // The circle has the radius of 13 pixels, so 26 rows of the side, with an edge on both sides of it
        [TestCase((ushort)1, 300, 240, 290, 240, 310, 240)]
        [TestCase((ushort)3, 900, 560, 910, 560, 890, 560)]
        [TestCase((ushort)6, 560, 300, 560, 290, 560, 310)]
        [TestCase((ushort)8, 240, 900, 240, 910, 240, 890)]
        public async Task ItsMeasuredInTheCircleAroundTheLine(ushort orientation, int x, int y, int fromX, int fromY, int toX, int toY)
        {
            var line = new EyeLine(fromX, fromY, toX, toY);
            var eye = AddMarked(1, line, orientation: orientation, x: x, y: y);

            (await MeasureMore()).Should().Be(0);

            var measured = Store.MarkedEyes.Load().Should().ContainSingle().Which;
            measured.Key.Should().Be((eye.Photo.Id, line));
            measured.Value.Should().BeEquivalentTo(new { Sample = eye.Photo.Id, Line = line, MeasuringVersion = MarkedEye.Version });
            measured.Value.Sharpness.Should().BeEquivalentTo(new { CentreX = 300, CentreY = 240 }, "it's measured in the picture as the camera wrote it");
            measured.Value.Sharpness.StrongEdges.Should().BeInRange(46, 56);
            measured.Value.Sharpness.Steepness.Should().BeGreaterThan(0.4);
        }

        // Up to 15 pixels even a sharp eye has fewer than the large square needs. The circles have the radius of 2.5 and 0.6 pixels, so 4 and 2 rows of the
        // side.
        [TestCase(298.1, 301.9, 8, true)]
        [TestCase(300.05, 300.95, 2, false)]
        public async Task ATinyEyeIsMeasuredFromThreeEdgesOn(double fromX, double toX, int edges, bool isMeasured)
        {
            AddMarked(1, new EyeLine(fromX, 240, toX, 240));

            await MeasureMore();

            var sharpness = Store.MarkedEyes.Load().Values.Single().Sharpness;
            (sharpness.StrongEdges, sharpness.Steepness > 0.4).Should().Be((edges, isMeasured));
        }

        [Test]
        public async Task TheCircleIsAroundTheLineNotTheClick()
        {
            AddMarked(1, new EyeLine(330, 240, 350, 240));

            await MeasureMore();

            Store.MarkedEyes.Load().Values.Single().Sharpness.Should().BeEquivalentTo(new { CentreX = 340, StrongEdges = 0 });
        }

        [Test]
        public async Task OnlyTheEyesJudgedWithALineAreMeasuredAndOnlyOnce()
        {
            var marked = AddMarked(1, Line);
            AddMarked(2, null);
            AddMarked(3, Line, SharpnessAnswer.CantJudge);
            var notTold = AddMarked(4, null);
            Store.Add(new EyeSize(notTold.Photo.Id, 300, 240, null, default));
            AddMarked(5, new EyeLine(300, 240, 300, 240));

            (await MeasureMore()).Should().Be(0);
            (await MeasureMore()).Should().Be(0);

            Store.MarkedEyes.Load().Keys.Should().Equal((marked.Photo.Id, Line));
            File.ReadAllLines(Store.MarkedEyes.FilePath).Should().ContainSingle();
        }

        [Test]
        public async Task AnEyeMarkedAgainIsMeasuredAgain()
        {
            var eye = AddMarked(1, Line);
            await MeasureMore();
            var larger = new EyeLine(280, 240, 320, 240);

            Store.Add(new EyeSize(eye.Photo.Id, 300, 240, larger, default));

            MarkedEyeMeasurer.MissingOf(Store).Should().ContainSingle();
            await MeasureMore();
            var measured = Store.MarkedEyes.Load();
            measured[(eye.Photo.Id, larger)].Sharpness.StrongEdges.Should().BeGreaterThan(measured[(eye.Photo.Id, Line)].Sharpness.StrongEdges + 20);
        }

        [Test]
        public async Task AFewAreMeasuredAtOnceUntilNoneIsLeft()
        {
            for (var number = 1; number <= 14; number++) AddMarked(number, Line);

            (await MeasureMore()).Should().Be(2);
            Store.MarkedEyes.Load().Should().HaveCount(12);
            (await MeasureMore()).Should().Be(0);
            Store.MarkedEyes.Load().Should().HaveCount(14);
        }

        [Test]
        public async Task AnEyeThatCantBeReadIsLeftForTheEnd()
        {
            var eyes = Enumerable.Range(1, 5).Select(number => AddMarked(number, Line)).ToList();
            var broken = MarkedEyeMeasurer.MissingOf(Store)[0].Photo;
            File.WriteAllText(Store.CopyPathOf(broken)!, "no photo");

            (await MeasureMore()).Should().Be(1);

            Store.MarkedEyes.Load().Should().HaveCount(4);
            var measuring = async () => await MeasureMore();
            (await measuring.Should().ThrowAsync<InvalidDataException>()).WithMessage($"The copy of {broken.Name} can't be read: *");
        }

        [Test]
        public async Task ManyThatCantBeReadDontKeepTheRestFromBeingMeasured()
        {
            for (var number = 1; number <= 9; number++) AddMarked(number, Line);
            var missing = MarkedEyeMeasurer.MissingOf(Store);
            foreach (var eye in missing.Take(7)) File.Delete(Store.CopyPathOf(eye.Photo)!);

            (await MeasureMore()).Should().Be(7);

            Store.MarkedEyes.Load().Keys.Select(key => key.Sample).Should().BeEquivalentTo(missing.Skip(7).Select(eye => eye.Photo.Id));
        }

        [Test]
        public async Task WithoutAWorkFolderNothingIsMeasured()
        {
            WriteConfigurations("""{ "FormatVersion": 1 }""");
            var configService = NewConfigService();

            (await new MarkedEyeMeasurer(new WorkFolder(configService, new TuningSettingsFile(configService))).MeasureMore(CancellationToken.None)).Should().Be(0);
        }

        [Test]
        public void OnlyWhatTheMeasuringOfNowTellsCounts()
        {
            var eye = new MarkedEye("a41f", new EyeLine(1.5, 2, 30.25, 4), MarkedEye.Version, new SharpnessMeasure(1, 2, 0.2816, 40));
            var store = new MarkedEyeStore(NewFolder("kept"));
            store.Add(eye);
            store.Add(eye with { Sample = "b52e", Sharpness = new SharpnessMeasure(1, 2, null, 3) });
            store.Add(eye with { MeasuringVersion = MarkedEye.Version - 1, Sharpness = new SharpnessMeasure(9, 9, 0.1, 9) });
            store.Add(eye with { Sample = "earlier", MeasuringVersion = MarkedEye.Version - 1 });
            File.AppendAllText(store.FilePath, $$$"""
                {"sample":"c","measuringVersion":{{{MarkedEye.Version}}},"sharpness":{"centreX":1,"centreY":2,"strongEdges":3}}
                {"sample":"d","measuringVersion":{{{MarkedEye.Version}}},"line":{"fromX":1,"fromY":2,"toX":3,"toY":4}}
                """);

            foreach (var read in new[] { store, new MarkedEyeStore(Path.GetDirectoryName(store.FilePath)!) })
                read.Load().Values.Should().BeEquivalentTo(new List<MarkedEye>() { eye, eye with { Sample = "b52e", Sharpness = new SharpnessMeasure(1, 2, null, 3) } });
        }
    }
}
