using System;
using System.IO;
using AwesomeAssertions;
using NUnit.Framework;
using static FDR.Tools.Library.Test.TestCanonAutofocus;

namespace FDR.Tools.Library.Test
{
    // Where the camera focused, as Measure reads it from a RAW: the reader of its camera, the Canon EOS R5 Mark II's AF info,
    // focus mode and tracking record, and the Canon EOS R5's AF info and focus mode
    [TestFixture]
    public class AutofocusTest
    {
        private static readonly AutofocusBox AfInfoBox = new(4955, 3079, 227, 227);

        private static RawContent ContentOf(byte[] raw) => RawContent.Read(new FileParts(raw), "photo.CR3", true);

        private static AutofocusPlace Read(byte[] raw)
        {
            var file = new FileParts(raw);
            var content = RawContent.Read(file, "photo.CR3", true);
            var reader = AutofocusReaders.For(content);
            reader.Should().NotBeNull();
            return reader!.Read(file, content);
        }

        // Its places are from the picture's centre with y upwards, so 859, -347 is 4955, 3079 from the top left. With no timed
        // metadata the tracking isn't recorded, and the AF area is the place.
        [Test]
        public void TheAfAreaIsReadFromTheAfInfo()
        {
            var place = Read(Cr3(MakerNote(), null));

            place.Should().BeEquivalentTo(new AutofocusPlace(ImageWidth, ImageHeight, AfInfoBox, "Flexible Zone AF 3", FocusMode.Continuous, TrackedPart.NotRecorded, DetectedSubject.NotRecorded, null, [AfInfoBox]));
            place.Box.Should().Be(AfInfoBox);
        }

        // The box of what the camera tracked, an eye of its own size where the AF info's box is a fixed one, is the place; the
        // AF area is kept beside it
        [TestCase(Eye, "Eye")]
        [TestCase(Face, "Face")]
        [TestCase((byte)2, "Head")]
        [TestCase((byte)3, "Body")]
        public void TheBoxOfWhatTheCameraTrackedIsThePlace(byte tracked, string part)
        {
            var place = Read(Cr3(MakerNote(), TimedMetadata(Animal, tracked, 4956, 3101, 156, 158)));

            place.Should().BeEquivalentTo(new AutofocusPlace(ImageWidth, ImageHeight, AfInfoBox, "Flexible Zone AF 3", FocusMode.Continuous, Enum.Parse<TrackedPart>(part), DetectedSubject.Animal, new AutofocusBox(4956, 3101, 156, 158), [AfInfoBox]));
            place.Box.Should().Be(new AutofocusBox(4956, 3101, 156, 158));
        }

        // Nothing tracked, or a part tracked without a box, leaves the AF area the place
        [TestCase((byte)0, (ushort)156)]
        [TestCase(Nothing, (ushort)156)]
        [TestCase((byte)6, (ushort)156)]
        [TestCase(Eye, (ushort)0)]
        public void WithoutATrackedBoxTheAfAreaIsThePlace(byte tracked, ushort width)
        {
            var place = Read(Cr3(MakerNote(), TimedMetadata(Animal, tracked, 4956, 3101, width, 156)));

            place.Tracked.Should().Be(tracked == Eye ? TrackedPart.Eye : TrackedPart.Nothing);
            place.Box.Should().Be(AfInfoBox);
        }

        [TestCase((byte)0, "Nothing")]
        [TestCase((byte)4, "Nothing")]
        [TestCase((byte)5, "Person")]
        [TestCase((byte)6, "Animal")]
        [TestCase((byte)7, "Animal")]
        [TestCase((byte)8, "Animal")]
        [TestCase((byte)9, "Vehicle")]
        [TestCase((byte)10, "Nothing")]
        public void WhatTheCameraDetected(byte subject, string expected)
        {
            Read(Cr3(MakerNote(), TimedMetadata(subject, Eye, 4956, 3101, 156, 156))).Subject.Should().Be(Enum.Parse<DetectedSubject>(expected));
        }

        // Canon's focus modes, the live view's and the movies' alike
        [TestCase((short)0, "Single")]
        [TestCase((short)1, "Continuous")]
        [TestCase((short)2, "SingleOrContinuous")]
        [TestCase((short)3, "Manual")]
        [TestCase((short)4, "Single")]
        [TestCase((short)5, "Continuous")]
        [TestCase((short)6, "Manual")]
        [TestCase((short)16, "Manual")]
        [TestCase((short)256, "Single")]
        [TestCase((short)257, "Continuous")]
        [TestCase((short)258, "SingleOrContinuous")]
        [TestCase((short)512, "NotRecorded")]
        [TestCase((short)519, "Continuous")]
        [TestCase((short)-1, "NotRecorded")]
        public void TheFocusMode(short focusMode, string expected)
        {
            var autofocusInfo = AutofocusInfo(FlexibleZoneThree, 1053, 1, new Point(859, -347, 227, 227, true, true));

            Read(Cr3(MakerNote(focusMode, autofocusInfo), null)).FocusMode.Should().Be(Enum.Parse<FocusMode>(expected));
        }

        // As Canon names them; one not known yet by its number
        [TestCase((ushort)0, "AF off (manual focus)")]
        [TestCase((ushort)2, "Single-point AF")]
        [TestCase((ushort)22, "Whole Area AF")]
        [TestCase((ushort)3, "AF area mode 3")]
        public void TheAfAreaMode(ushort areaMode, string expected)
        {
            var autofocusInfo = AutofocusInfo(areaMode, 1053, 1, new Point(859, -347, 227, 227, true, true));

            Read(Cr3(MakerNote(Servo, autofocusInfo), null)).AreaMode.Should().Be(expected);
        }

        // Several points in focus make one box around them; a point beyond the valid ones doesn't count, nor one selected but not
        // in focus. The second point is at 5096, 2232 from the top left.
        [Test]
        public void TheAfAreaIsTheBoxAroundTheValidPointsInFocus()
        {
            var autofocusInfo = AutofocusInfo(FlexibleZoneThree, 61, 3,
                new Point(0, 0, 100, 100, true, true), new Point(1000, 500, 200, 100, true, false), new Point(-2000, 0, 100, 100, false, true), new Point(3000, 2000, 100, 100, true, true));

            Read(Cr3(MakerNote(Servo, autofocusInfo), null)).Area.Should().Be(new AutofocusBox(4621, 2482, 1150, 600));
        }

        // Each valid point in focus is kept with its box, as Measure measures at each of them; the first is at the picture's centre,
        // the second at 5096, 2232 from the top left
        [Test]
        public void EachValidPointInFocusIsKeptWithItsBox()
        {
            var autofocusInfo = AutofocusInfo(FlexibleZoneThree, 61, 3,
                new Point(0, 0, 100, 100, true, true), new Point(1000, 500, 200, 100, true, false), new Point(-2000, 0, 100, 100, false, true), new Point(3000, 2000, 100, 100, true, true));

            Read(Cr3(MakerNote(Servo, autofocusInfo), null)).PointsInFocus.Should().Equal(new AutofocusBox(4096, 2732, 100, 100), new AutofocusBox(5096, 2232, 200, 100));
        }

        // With none in focus, the ones selected; with none selected either, no AF area and no place
        [Test]
        public void WithNoPointInFocusTheOnesSelectedAreTheAfArea()
        {
            var selected = AutofocusInfo(FlexibleZoneThree, 61, 2, new Point(0, 0, 100, 100, false, true), new Point(1000, 500, 200, 100, false, false));
            var neither = AutofocusInfo(FlexibleZoneThree, 61, 2, new Point(0, 0, 100, 100, false, false), new Point(1000, 500, 200, 100, false, false));

            var selectedPlace = Read(Cr3(MakerNote(Servo, selected), null));
            selectedPlace.Area.Should().Be(new AutofocusBox(4096, 2732, 100, 100));
            selectedPlace.PointsInFocus.Should().BeEmpty();
            var place = Read(Cr3(MakerNote(Servo, neither), TimedMetadata(Animal, Nothing, 4956, 3101, 156, 156)));
            place.Area.Should().BeNull();
            place.Box.Should().BeNull();
            place.PointsInFocus.Should().BeEmpty();
        }

        // By its make and model, in any letter case; another camera's RAW, with the same records, has no reader yet
        [Test]
        public void OnlyTheCamerasOfAReaderAreRead()
        {
            AutofocusReaders.For(ContentOf(TestRaws.Cr3("CANON EOS R5M2", MakerNote(), null))).Should().BeOfType<CanonR5MarkIIAutofocusReader>();
            AutofocusReaders.For(ContentOf(TestRaws.Cr3("canon eos r5", MakerNote(), null))).Should().BeOfType<CanonR5AutofocusReader>();
            var other = ContentOf(TestRaws.Cr3("Canon EOS R6", MakerNote(), null));
            AutofocusReaders.For(other).Should().BeNull();
            AutofocusReaders.CameraOf(other).Should().Be("Canon EOS R6");
        }

        // The R5's AF info and focus mode as the R5 Mark II's; it records no tracking, so a camera info in its timed metadata
        // isn't read as one, and the AF area is the place
        [Test]
        public void TheR5sAfAreaIsReadFromTheAfInfo()
        {
            var place = Read(TestRaws.Cr3(R5, MakerNote(), TimedMetadata(Animal, Eye, 4956, 3101, 156, 156)));

            place.Should().BeEquivalentTo(new AutofocusPlace(ImageWidth, ImageHeight, AfInfoBox, "Flexible Zone AF 3", FocusMode.Continuous, TrackedPart.NotRecorded, DetectedSubject.NotRecorded, null, [AfInfoBox]));
            place.Box.Should().Be(AfInfoBox);
        }

        // Each valid point in focus with its box, the box around them the AF area; with none in focus, the ones selected
        [Test]
        public void TheR5sPointsInFocusAreKeptWithTheirBoxes()
        {
            var inFocus = AutofocusInfo(FlexibleZoneThree, 61, 3,
                new Point(0, 0, 100, 100, true, true), new Point(1000, 500, 200, 100, true, false), new Point(-2000, 0, 100, 100, false, true), new Point(3000, 2000, 100, 100, true, true));
            var selected = AutofocusInfo(FlexibleZoneThree, 61, 2, new Point(0, 0, 100, 100, false, true), new Point(1000, 500, 200, 100, false, false));

            var place = Read(TestRaws.Cr3(R5, MakerNote(Servo, inFocus), null));
            place.PointsInFocus.Should().Equal(new AutofocusBox(4096, 2732, 100, 100), new AutofocusBox(5096, 2232, 200, 100));
            place.Area.Should().Be(new AutofocusBox(4621, 2482, 1150, 600));
            var selectedPlace = Read(TestRaws.Cr3(R5, MakerNote(Servo, selected), null));
            selectedPlace.Area.Should().Be(new AutofocusBox(4096, 2732, 100, 100));
            selectedPlace.PointsInFocus.Should().BeEmpty();
        }

        [Test]
        public void TheR5sMissingMakerNoteIsAnInvalidDataException()
        {
            FluentActions.Invoking(() => Read(TestRaws.Cr3(R5, new byte[100], null))).Should().Throw<InvalidDataException>().WithMessage("Its maker note can't be found.");
        }

        // A record it needs that's missing or broken
        [Test]
        public void ABrokenRecordIsAnInvalidDataException()
        {
            var autofocusInfo = AutofocusInfo(FlexibleZoneThree, 1053, 1, new Point(859, -347, 227, 227, true, true));
            var cutShort = autofocusInfo[..^200];
            var withoutAutofocusInfo = new TestTiff(true).Directory("maker note", null, (0x0001, 3, new ushort[49])).ToArray();
            var recordTooLong = TimedMetadata(Animal, Eye, 4956, 3101, 156, 156);
            BitConverter.GetBytes(10_000u).CopyTo(recordTooLong, 0);
            var partTooLong = TimedMetadata(Animal, Eye, 4956, 3101, 156, 156);
            BitConverter.GetBytes(10_000u).CopyTo(partTooLong, 24 + 12);

            FluentActions.Invoking(() => Read(Cr3(MakerNote(Servo, cutShort), null))).Should().Throw<InvalidDataException>().WithMessage("Its AF info is cut short.");
            FluentActions.Invoking(() => Read(Cr3(withoutAutofocusInfo, null))).Should().Throw<InvalidDataException>().WithMessage("Its maker note has no AF info.");
            FluentActions.Invoking(() => Read(Cr3(new byte[100], null))).Should().Throw<InvalidDataException>().WithMessage("Its maker note can't be found.");
            FluentActions.Invoking(() => Read(Cr3(MakerNote(), TimedMetadata(new byte[100])))).Should().Throw<InvalidDataException>().WithMessage("Its AF tracking record is cut short.");
            FluentActions.Invoking(() => Read(Cr3(MakerNote(), recordTooLong))).Should().Throw<InvalidDataException>().WithMessage("Its timed metadata doesn't chain (at byte *).");
            FluentActions.Invoking(() => Read(Cr3(MakerNote(), partTooLong))).Should().Throw<InvalidDataException>().WithMessage("Its timed metadata doesn't chain (at byte *).");
        }

        // Only with its metadata, as a conversion that copies no EXIF doesn't need them
        [Test]
        public void ACr3sMakerNoteAndTimedMetadataAreReadWithItsMetadata()
        {
            var raw = Cr3(MakerNote(), TimedMetadata(Animal, Eye, 4956, 3101, 156, 156));

            var withMetadata = RawContent.Read(new FileParts(raw), "photo.CR3", true);
            withMetadata.MakerNote.Should().NotBeNull();
            withMetadata.TimedMetadata.Should().ContainSingle();
            var withoutMetadata = RawContent.Read(new FileParts(raw), "photo.CR3", false);
            withoutMetadata.MakerNote.Should().BeNull();
            withoutMetadata.TimedMetadata.Should().BeEmpty();
        }

        // From the readers: the cameras and what their RAWs tell
        [Test]
        public void TheHelpNamesTheCamerasReadAndWhatTheyTell()
        {
            CommandHelp.DescriptionOf(Operation.Measure).Should().Contain(
                "The AF place is read from the RAWs of: Canon EOS R5 Mark II (the AF area, the AF points in focus, the AF area mode, the focus mode and what the camera detected and tracked, with its box); Canon EOS R5 (the AF area, the AF points in focus, the AF area mode and the focus mode).");
        }
    }
}
