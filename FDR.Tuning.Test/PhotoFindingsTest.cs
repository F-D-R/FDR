using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using AwesomeAssertions;
using FDR.Tools.Library;
using FDR.Tools.Library.Test;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace FDR.Tuning.Test
{
    // The made-up animal in RAWs of the R5 Mark II, taken with the camera upside down, as the test RAWs are
    public class PhotoFindingsTest : TuningTestBase
    {
        private const double MiddleX = TestAnimals.Width / 2.0;
        private const double MiddleY = TestAnimals.Height / 2.0;

        private AiModelSession model = null!;

        [SetUp]
        public void OpenTheModel() => OpenTheModel(0.5f);

        // With a smaller weight the heads look less like one
        private void OpenTheModel(float headWeight)
        {
            model?.Dispose();
            var folder = Path.Combine(tempFolderPath, $"Model {headWeight}");
            TestAnimals.WriteModelFolder(TestPlatform, folder, headWeight);
            model = AiModelSession.Open(TestPlatform, AiModel.CheckBeforeUse(TestPlatform, folder), null, null, CancellationToken.None);
        }

        [TearDown]
        public void CloseTheModel() => model?.Dispose();

        private static readonly byte[] TrackedInTheMiddle = TestCanonAutofocus.TimedMetadata(TestCanonAutofocus.Animal, TestCanonAutofocus.Eye, TestCanonAutofocus.ImageWidth / 2, TestCanonAutofocus.ImageHeight / 2, 400, 300);

        private string RawOf(Image<Rgb24> upright, byte[] makerNote, byte[]? timedMetadata)
        {
            using var stream = new MemoryStream();
            using (upright)
            {
                upright.Mutate(context => context.Rotate(RotateMode.Rotate180));
                upright.SaveAsJpeg(stream, new JpegEncoder() { Quality = 100 });
            }
            var path = Path.Combine(tempFolderPath, "240517_001.CR3");
            File.WriteAllBytes(path, TestCanonAutofocus.Cr3(stream.ToArray(), makerNote, timedMetadata));
            return path;
        }

        [Test]
        public void ThePlacesAreInTheUprightPicture()
        {
            // Left and above of the middle as the sensor has it, so right and below in the upright picture
            var tracked = TestCanonAutofocus.TimedMetadata(TestCanonAutofocus.Animal, TestCanonAutofocus.Eye, 3300, 2500, 400, 300);

            var findings = PhotoFindings.Of(model, RawOf(TestAnimals.Picture(true, true), TestCanonAutofocus.MakerNote(), tracked));

            (findings.Width, findings.Height).Should().Be((TestAnimals.Width, TestAnimals.Height));
            var focus = findings.Focus.Should().ContainSingle().Subject;
            focus.X.Should().BeApproximately(TestAnimals.Width * (1 - 3300.0 / TestCanonAutofocus.ImageWidth), 0.01);
            focus.Y.Should().BeApproximately(TestAnimals.Height * (1 - 2500.0 / TestCanonAutofocus.ImageHeight), 0.01);
            focus.Width.Should().BeApproximately(TestAnimals.Width * 400.0 / TestCanonAutofocus.ImageWidth, 0.01);
            focus.Height.Should().BeApproximately(TestAnimals.Height * 300.0 / TestCanonAutofocus.ImageHeight, 0.01);
            TestAnimals.Head.Contains(findings.Found!.Head.X, findings.Found.Head.Y).Should().BeTrue();
            findings.Found.Head.Size.Should().BeInRange(100, 200);
            findings.Found.Head.IsClear.Should().BeTrue();
            findings.Found.Eyes.Should().HaveCount(2);
            TestAnimals.Eye.Contains((int)findings.Found.Eyes[0].X, (int)findings.Found.Eyes[0].Y).Should().BeTrue();
            TestAnimals.SecondSpot.Contains((int)findings.Found.Eyes[1].X, (int)findings.Found.Eyes[1].Y).Should().BeTrue();
            findings.Found.Eyes[0].Score.Should().BeGreaterThan(findings.Found.Eyes[1].Score);
        }

        [Test]
        public void TheAnimalFocusedOnIsLookedAtNotTheOther()
        {
            var middle = new Point(TestAnimals.Another[0].Place.X + TestAnimals.Another[0].Place.Width / 2, TestAnimals.Another[0].Place.Y + TestAnimals.Another[0].Place.Height / 2);
            var tracked = TestCanonAutofocus.TimedMetadata(TestCanonAutofocus.Animal, TestCanonAutofocus.Eye,
                (ushort)(TestCanonAutofocus.ImageWidth * (TestAnimals.Width - middle.X) / TestAnimals.Width), (ushort)(TestCanonAutofocus.ImageHeight * (TestAnimals.Height - middle.Y) / TestAnimals.Height), 400, 300);

            var findings = PhotoFindings.Of(model, RawOf(TestAnimals.Picture(true, false, TestAnimals.Another), TestCanonAutofocus.MakerNote(), tracked));

            TestAnimals.Another[0].Place.Contains(findings.Found!.Head.X, findings.Found.Head.Y).Should().BeTrue();
        }

        // Of the drawn animal the head is 140 pixels large and the body about 550
        [Test]
        public void TheAnimalsSizeIsTold()
        {
            PhotoFindings.Of(model, RawOf(TestAnimals.Picture(true, true), TestCanonAutofocus.MakerNote(), TrackedInTheMiddle)).AnimalSize.Should().BeInRange(230, 330);
        }

        // The same upright picture of 6,000 rows is measured smaller if the camera had these rows, and not if it was turned
        [Test]
        public void TheSizeIsInThePixelsMeasured()
        {
            PhotoFindings FindingsOf(RotateMode toTheCameras, ushort orientation, double across, double down)
            {
                using var upright = new Image<Rgb24>(TestAnimals.Width, 6000, new Rgb24(0, 255, 0));
                using var animal = TestAnimals.Picture();
                upright.Mutate(context => context.DrawImage(animal, new Point(0, 2500), 1).Rotate(toTheCameras));
                using var stream = new MemoryStream();
                upright.SaveAsJpeg(stream, new JpegEncoder() { Quality = 100 });
                var tracked = TestCanonAutofocus.TimedMetadata(TestCanonAutofocus.Animal, TestCanonAutofocus.Eye, (ushort)(TestCanonAutofocus.ImageWidth * across), (ushort)(TestCanonAutofocus.ImageHeight * down), 400, 300);
                return PhotoFindings.Of(model, new FileParts(TestRaws.Cr3(TestCanonAutofocus.R5MarkII, stream.ToArray(), TestCanonAutofocus.MakerNote(), tracked, orientation)), "240517_001.CR3");
            }

            var upsideDown = FindingsOf(RotateMode.Rotate180, 3, 0.5, 0.5);
            var turned = FindingsOf(RotateMode.Rotate270, 6, 0.5, 0.5);

            (turned.Width, turned.Height).Should().Be((TestAnimals.Width, 6000));
            (upsideDown.Width, upsideDown.Height).Should().Be((TestAnimals.Width, 6000));
            turned.AnimalSize.Should().BeInRange(200, 400);
            (upsideDown.AnimalSize / turned.AnimalSize).Should().BeApproximately(Measuring.ReferenceHeight / 6000.0, 0.01);
        }

        // The questions are answered on these, as the photos can be gone
        [Test]
        public void ASamplesCopyGivesTheSame()
        {
            var path = RawOf(TestAnimals.Picture(true, true, TestAnimals.Another), TestCanonAutofocus.MakerNote(), TrackedInTheMiddle);
            var copy = new FileParts(SmallCopy.Of(new FileInfo(path)).Unzip());

            PhotoFindings.Of(model, copy, "240517_001.CR3").Should().BeEquivalentTo(PhotoFindings.Of(model, path));
        }

        private static IEnumerable<TestCaseData> Kept()
        {
            yield return new TestCaseData(TestAnimals.Picture(true, true, TestAnimals.Another), TestCanonAutofocus.MakerNote(), TrackedInTheMiddle).SetArgDisplayNames("two animals");
            yield return new TestCaseData(TestAnimals.Picture(false), TestCanonAutofocus.MakerNote(), TestCanonAutofocus.TimedMetadata(TestCanonAutofocus.Animal, TestCanonAutofocus.Eye, 3300, 2500, 400, 300)).SetArgDisplayNames("without a head");
        }

        // So the results and the photos they're of always show the same
        [TestCaseSource(nameof(Kept))]
        public void WhatWasKeptGivesTheSameWithoutTheModel(Image<Rgb24> picture, byte[] makerNote, byte[] timedMetadata)
        {
            var path = RawOf(picture, makerNote, timedMetadata);
            var findings = PhotoFindings.Of(model, path);

            PhotoFindings.Of(KeptFindings.Of("a41f", model.Version, findings), new FileParts(File.ReadAllBytes(path)), "240517_001.CR3").Should().BeEquivalentTo(findings, options => options.WithStrictOrdering());
        }

        // Its orientation is turned by 90 degrees
        [Test]
        public void WithoutAFocusPlaceTheKeptOneIsTheSameToo()
        {
            var raw = TestRaws.Cr3(TestRaws.Jpeg(90, 60), 6);
            var findings = PhotoFindings.Of(model, new FileParts(raw), "240517_002.CR3");
            (findings.Width, findings.Height).Should().Be((60, 90));

            PhotoFindings.Of(KeptFindings.Of("a41f", model.Version, findings), new FileParts(raw), "240517_002.CR3").Should().BeEquivalentTo(findings);
        }

        [Test]
        public void WhatWasFoundIsToldInWords()
        {
            var findings = PhotoFindings.Of(model, RawOf(TestAnimals.Picture(true, true, TestAnimals.Another), TestCanonAutofocus.MakerNote(), TrackedInTheMiddle));

            findings.About.Should().HaveCount(4);
            findings.About[0].Should().Be("The camera tracked the eye of an animal");
            findings.About[1].Should().MatchRegex(@"^Head \d\.\d, clear$");
            findings.About[2].Should().MatchRegex(@"^Eye \d\.\d and \d\.\d$");
            findings.About[3].Should().Be("Maybe other animals");
        }

        // One apart from it in the first look, larger than the animal's red as a patch with some of it counts, and a head on its body, as of one that
        // touches it
        [TestCase(true)]
        [TestCase(false)]
        public void WhatIsTakenForAnotherAnimalHasABox(bool isApart)
        {
            var findings = PhotoFindings.Of(model, RawOf(TestAnimals.Picture(true, false, isApart ? TestAnimals.Another : TestAnimals.AnotherHeadOnTheBody), TestCanonAutofocus.MakerNote(), TrackedInTheMiddle));

            findings.Found!.OthersSeen.Should().BeTrue();
            var place = isApart ? TestAnimals.Another[0].Place : TestAnimals.EyeOnTheBody;
            findings.Others.Should().NotBeEmpty().And.AllSatisfy(other =>
            {
                other.X.Should().BeApproximately(place.X + place.Width / 2.0, 30);
                other.Y.Should().BeApproximately(place.Y + place.Height / 2.0, 30);
                other.Width.Should().BeInRange(isApart ? 200 : 20, isApart ? 280 : 70);
                other.Height.Should().BeInRange(isApart ? 200 : 20, isApart ? 280 : 70);
            });
        }

        [Test]
        public void TheMeasuredSquareIsAroundTheEye()
        {
            var findings = PhotoFindings.Of(model, RawOf(TestAnimals.Picture(true, true), TestCanonAutofocus.MakerNote(), TrackedInTheMiddle));

            var eye = findings.Found!.Eyes[0];
            findings.Measured!.X.Should().BeApproximately(eye.X, 1);
            findings.Measured.Y.Should().BeApproximately(eye.Y, 1);
            (findings.Measured.Width, findings.Measured.Height).Should().Be((128, 128));
        }

        [Test]
        public void WhatIsKeptWithTheFeedbackIsRounded()
        {
            var findings = PhotoFindings.Of(model, RawOf(TestAnimals.Picture(true, true), TestCanonAutofocus.MakerNote(), TrackedInTheMiddle));

            findings.Found!.ModelVersion.Should().Be(model.Version).And.BePositive();
            findings.Found.OthersSeen.Should().BeFalse();
            findings.Others.Should().BeEmpty();
            findings.Found.Head.Score.Should().Be(Math.Round(findings.Found.Head.Score, 3)).And.NotBe(Math.Round(findings.Found.Head.Score, 1));
            findings.Found.Eyes.Should().AllSatisfy(eye => (eye.X, eye.Y, eye.Score).Should().Be((Math.Round(eye.X, 1), Math.Round(eye.Y, 1), Math.Round(eye.Score, 3))));
        }

        [Test]
        public void AHeadThatIsntClearIsShownAsOne()
        {
            OpenTheModel(0.3f);

            var findings = PhotoFindings.Of(model, RawOf(TestAnimals.Picture(), TestCanonAutofocus.MakerNote(), TrackedInTheMiddle));

            findings.Found!.Head.Score.Should().BeInRange(1.5, 2.49);
            findings.Found.Head.IsClear.Should().BeFalse();
            findings.About[1].Should().EndWith(", not clear (clear from 2.5)");
            findings.About.Should().NotContain("Maybe other animals");
        }

        private static IEnumerable<TestCaseData> OtherStarts()
        {
            // The box of what it tracked before stays in it
            var nothingTracked = TestCanonAutofocus.TimedMetadata(0, TestCanonAutofocus.Nothing, 3000, 1000, 400, 300);
            yield return new TestCaseData(Info(new TestCanonAutofocus.Point(0, 0, 200, 200, true, true)), nothingTracked, "1 AF point in focus", new[] { (MiddleX, MiddleY) }).SetArgDisplayNames("a point");
            yield return new TestCaseData(Info(new TestCanonAutofocus.Point(0, 0, 200, 200, true, true), new TestCanonAutofocus.Point(819, 0, 200, 200, true, true)), nothingTracked, "2 AF points in focus",
                new[] { (MiddleX, MiddleY), (MiddleX - TestAnimals.Width * 819.0 / TestCanonAutofocus.ImageWidth, MiddleY) }).SetArgDisplayNames("two points");
            yield return new TestCaseData(TestCanonAutofocus.MakerNote(), TestCanonAutofocus.TimedMetadata(0, TestCanonAutofocus.Eye, TestCanonAutofocus.ImageWidth / 2, TestCanonAutofocus.ImageHeight / 2, 400, 300), "The camera tracked the eye", new[] { (MiddleX, MiddleY) }).SetArgDisplayNames("tracked, but not told what");

            static byte[] Info(params TestCanonAutofocus.Point[] points) => TestCanonAutofocus.MakerNote(TestCanonAutofocus.Servo, TestCanonAutofocus.AutofocusInfo(TestCanonAutofocus.FlexibleZoneThree, 1053, points.Length, points));
        }

        [TestCaseSource(nameof(OtherStarts))]
        public void WhatTheModelStartsFromIsTold(byte[] makerNote, byte[] timedMetadata, string text, (double X, double Y)[] places)
        {
            var findings = PhotoFindings.Of(model, RawOf(TestAnimals.Picture(), makerNote, timedMetadata));

            findings.About[0].Should().Be(text);
            findings.Focus.Select(focus => (Math.Round(focus.X), Math.Round(focus.Y))).Should().BeEquivalentTo(places.Select(place => (Math.Round(place.X), Math.Round(place.Y))));
        }

        // As of another camera, whose focus place isn't read
        [Test]
        public void WithoutAFocusPlaceNothingIsLookedFor()
        {
            var path = Path.Combine(tempFolderPath, "240517_002.CR3");
            File.WriteAllBytes(path, TestRaws.Cr3(TestRaws.Jpeg(90, 60), 6));

            var findings = PhotoFindings.Of(model, path);

            (findings.Width, findings.Height).Should().Be((60, 90));
            findings.Focus.Should().BeEmpty();
            findings.Found.Should().BeNull();
            findings.Others.Should().BeEmpty();
            findings.About.Should().ContainSingle().Which.Should().StartWith("The model has nowhere to start from: ").And.NotEndWith(": ");
        }
    }
}
