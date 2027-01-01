using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    // The levels, from each photo's own sharpness and the limits of its place, or why it has none
    [TestFixture]
    public class LevelsTest
    {
        private static readonly AutofocusBox SomeBox = new(4000, 3000, 100, 100);

        private static AutofocusPlace Tracked(TrackedPart part) => new(8192, 5464, SomeBox, null, FocusMode.Continuous, part, DetectedSubject.Animal, SomeBox);

        private static readonly AutofocusPlace NothingTracked = new(8192, 5464, SomeBox, null, FocusMode.Single, TrackedPart.Nothing, DetectedSubject.Nothing, null);

        private static readonly PointsMeasure SomePoints = new(1, 16, []);

        private static PhotoMeasures Measured(AutofocusPlace? place, double? steepness, PointsMeasure? points = null, int width = 8192, int height = 5464) =>
            new(width, height, null, new Exposure(null, null, null, null), place, place == null ? "it has no RAW" : null, false,
                place?.Box == null ? null : new SharpnessMeasure(4000, 3000, steepness, 50), null, null, [[]], [[]], points);

        // In thousandths, cut, as shown, so each limit is as calibrated: 0.2299 is 229, Trash, and 0.2999 is 299, Soft
        [TestCase("Eye", 0.2299, "Trash", false, "sharpness 229 at the eye, Trash below 230")]
        [TestCase("Eye", 0.2300, "Soft", false, "sharpness 230 at the eye, Sharp from 300")]
        [TestCase("Eye", 0.2999, "Soft", false, "sharpness 299 at the eye, Sharp from 300")]
        [TestCase("Eye", 0.3000, "Sharp", false, "sharpness 300 at the eye, Sharp from 300")]
        [TestCase("Eye", 0.3399, "Sharp", false, "sharpness 339 at the eye, Sharp from 300")]
        [TestCase("Eye", 0.3400, "Sharp", true, "sharpness 340 at the eye, very sharp from 340")]
        // A face and a head have their own, as they measure sharper than their eye
        [TestCase("Face", 0.2399, "Trash", false, "sharpness 239 at the face, Trash below 240")]
        [TestCase("Head", 0.2400, "Soft", false, "sharpness 240 at the head, Sharp from 330")]
        [TestCase("Head", 0.3299, "Soft", false, "sharpness 329 at the head, Sharp from 330")]
        [TestCase("Face", 0.3300, "Sharp", false, "sharpness 330 at the face, Sharp from 330")]
        [TestCase("Head", 0.3799, "Sharp", false, "sharpness 379 at the head, Sharp from 330")]
        [TestCase("Face", 0.3800, "Sharp", true, "sharpness 380 at the face, very sharp from 380")]
        public void ATrackedPartHasItsLimits(string part, double steepness, string level, bool verySharp, string reason)
        {
            Levels.Of(Measured(Tracked(System.Enum.Parse<TrackedPart>(part)), steepness), new RateSettings()).Should().Be(new PhotoLevel(System.Enum.Parse<Level>(level), verySharp, null, reason));
        }

        // The eye the AI model found has the tracked eye's limits, whatever the camera tracked, here the body; the size here changes nothing
        [TestCase(0.2299, "Trash", false, "sharpness 229 at the eye the AI model found, Trash below 230")]
        [TestCase(0.3000, "Sharp", false, "sharpness 300 at the eye the AI model found, Sharp from 300")]
        [TestCase(0.3400, "Sharp", true, "sharpness 340 at the eye the AI model found, very sharp from 340")]
        [TestCase(null, null, false, "too few clear edges at the eye the AI model found for a sharpness value")]
        public void TheEyeTheModelFoundHasTheTrackedEyesLimits(double? steepness, string? level, bool verySharp, string reason)
        {
            var eye = new EyeMeasure(3, new SharpnessMeasure(4000, 3000, steepness, 50), new LightMeasure(100, 200, 0, 0), 100);
            var measures = AtTheEyeFound(steepness, 350, 1400);

            Levels.Of(measures, new RateSettings()).Should().Be(new PhotoLevel(level == null ? null : System.Enum.Parse<Level>(level), verySharp, level == null ? WhyNoLevel.TooFewEdges : null, reason));
        }

        private static PhotoMeasures AtTheEyeFound(double? steepness, int headSize, int bodySize, int width = 8192, int height = 5464)
        {
            var eye = new EyeMeasure(3, new SharpnessMeasure(4000, 3000, steepness, 50), new LightMeasure(100, 200, 0, 0), 100);
            var animal = new AnimalMeasure(4000, 3000, 3, headSize, bodySize, eye, null);
            return Measured(Tracked(TrackedPart.Body), 0.2, null, width, height) with { Animal = animal, JudgedAnimal = animal, EyeSizeCorrection = 25 };
        }

        // Another animal's eye has the same limits, and the reason tells it
        [Test]
        public void TheReasonTellsAnotherAnimalsEye()
        {
            var measures = AtTheEyeFound(0.2850, 700, 2800);

            Levels.Of(measures with { JudgedAnimal = measures.Animal! with { OnAnotherAnimal = true } }, new RateSettings()).Reason
                .Should().Be("sharpness 300 at the eye the AI model found on another animal, 285 before the correction for the animal's size, Sharp from 300");
            Levels.Of(measures with { JudgedAnimal = measures.Animal! with { OnAnotherAnimal = false } }, new RateSettings()).Reason.Should().StartWith("sharpness 300 at the eye the AI model found, ");
        }

        // There the animal's size counts first, 15 more for one twice as large and 15 less for one half as large, both numbers in the
        // reason, the measured one cut as it's shown; never below 0
        [TestCase(0.2850, 700, 2800, "Sharp", false, "sharpness 300 at the eye the AI model found, 285 before the correction for the animal's size, Sharp from 300")]
        [TestCase(0.2849, 700, 2800, "Soft", false, "sharpness 299 at the eye the AI model found, 284 before the correction for the animal's size, Sharp from 300")]
        [TestCase(0.3250, 700, 2800, "Sharp", true, "sharpness 340 at the eye the AI model found, 325 before the correction for the animal's size, very sharp from 340")]
        [TestCase(0.2449, 175, 700, "Trash", false, "sharpness 229 at the eye the AI model found, 244 before the correction for the animal's size, Trash below 230")]
        // Exactly on a limit, though 0.215 + 0.015 is a hair under 0.23 as the computer works it out
        [TestCase(0.2150, 700, 2800, "Soft", false, "sharpness 230 at the eye the AI model found, 215 before the correction for the animal's size, Sharp from 300")]
        [TestCase(0.3550, 175, 700, "Sharp", true, "sharpness 340 at the eye the AI model found, 355 before the correction for the animal's size, very sharp from 340")]
        [TestCase(0.0100, 175, 700, "Trash", false, "sharpness 0 at the eye the AI model found, 10 before the correction for the animal's size, Trash below 230")]
        [TestCase(0.2850, 700, 0, "Soft", false, "sharpness 285 at the eye the AI model found, Sharp from 300")]
        [TestCase(null, 700, 2800, null, false, "too few clear edges at the eye the AI model found for a sharpness value")]
        public void TheAnimalsSizeCountsAtTheEyeFound(double? steepness, int headSize, int bodySize, string? level, bool verySharp, string reason)
        {
            Levels.Of(AtTheEyeFound(steepness, headSize, bodySize), new RateSettings())
                .Should().Be(new PhotoLevel(level == null ? null : System.Enum.Parse<Level>(level), verySharp, level == null ? WhyNoLevel.TooFewEdges : null, reason));
        }

        private static PhotoMeasures AtTheEyesOutline(double? steepness, double size, double eyeScore = 3, double? inTheSquare = 0.1, int width = 8192, int height = 5464)
        {
            var measures = AtTheEyeFound(inTheSquare, 700, 2800, width, height);
            var animal = measures.Animal! with { Eye = measures.Animal!.Eye with { Score = eyeScore }, Outline = new EyeOutlineMeasure(new SharpnessMeasure(4010, 3010, steepness, 30), size) };
            return measures with { Animal = animal, JudgedAnimal = animal };
        }

        // At the eye's outline its own size counts, 25 more for an eye twice as large, and nothing of the square around it nor of the animal
        [TestCase(0.2750, 170, "Sharp", false, "sharpness 300 at the eye the AI model found, 275 before the correction for the eye's size, Sharp from 300")]
        [TestCase(0.2749, 170, "Soft", false, "sharpness 299 at the eye the AI model found, 274 before the correction for the eye's size, Sharp from 300")]
        [TestCase(0.2549, 42.5, "Trash", false, "sharpness 229 at the eye the AI model found, 254 before the correction for the eye's size, Trash below 230")]
        [TestCase(0.3400, 85, "Sharp", true, "sharpness 340 at the eye the AI model found, very sharp from 340")]
        [TestCase(0.0100, 42.5, "Trash", false, "sharpness 0 at the eye the AI model found, 10 before the correction for the eye's size, Trash below 230")]
        public void TheEyesOwnSizeCountsAtItsOutline(double steepness, double size, string level, bool verySharp, string reason)
        {
            Levels.Of(AtTheEyesOutline(steepness, size), new RateSettings()).Should().Be(new PhotoLevel(System.Enum.Parse<Level>(level), verySharp, null, reason));
        }

        // As the setting says, where the eye itself is measured and where it isn't; with 0 no size counts, nor is it told
        [TestCase(3, 40, "Sharp", "sharpness 330 at the eye the AI model found, 290 before the correction for the eye's size, Sharp from 300")]
        [TestCase(3, 0, "Soft", "sharpness 290 at the eye the AI model found, Sharp from 300")]
        [TestCase(0.5, 40, "Sharp", "sharpness 309 at the eye the AI model found, 285 before the correction for the animal's size, Sharp from 300")]
        [TestCase(0.5, 0, "Soft", "sharpness 285 at the eye the AI model found, Sharp from 300")]
        public void TheSettingTellsHowMuchTheSizeCounts(double eyeScore, int eyeSizeCorrection, string level, string reason)
        {
            var judged = AtTheEyesOutline(0.2900, 170, eyeScore, 0.2850).ToJudge(true, eyeSizeCorrection);

            Levels.Of(judged, new RateSettings()).Should().Be(new PhotoLevel(System.Enum.Parse<Level>(level), false, null, reason));
        }

        // Which of the animals decides too: the small eye measured a little sharper, or the large one once the size counts
        [TestCase(0, "sharpness 320 at the eye the AI model found, Sharp from 300")]
        [TestCase(40, "sharpness 310 at the eye the AI model found on another animal, Sharp from 300")]
        public void TheSettingTellsWhichAnimalDecides(int eyeSizeCorrection, string reason)
        {
            var measures = AtTheEyesOutline(0.3200, 42.5);
            var another = AtTheEyesOutline(0.3100, 85).Animal! with { OnAnotherAnimal = true };

            Levels.Of((measures with { Animal = measures.Animal! with { Others = [another] } }).ToJudge(true, eyeSizeCorrection), new RateSettings()).Reason.Should().Be(reason);
        }

        // Where nothing looks much like an eye, or the eye has too few edges, the square and the animal's size count instead, and with
        // too few edges in the square too there's no level
        [TestCase(0.4, 1.0, 0.2850, "sharpness 400 at the eye the AI model found, very sharp from 340")]
        [TestCase(0.4, 0.99, 0.2850, "sharpness 300 at the eye the AI model found, 285 before the correction for the animal's size, Sharp from 300")]
        [TestCase(null, 3, 0.2850, "sharpness 300 at the eye the AI model found, 285 before the correction for the animal's size, Sharp from 300")]
        [TestCase(null, 3, null, "too few clear edges at the eye the AI model found for a sharpness value")]
        [TestCase(0.4, 0.99, null, "too few clear edges at the eye the AI model found for a sharpness value")]
        public void WithoutAnEyeToMeasureTheSquareAndTheAnimalsSizeCount(double? steepness, double eyeScore, double? inTheSquare, string reason)
        {
            Levels.Of(AtTheEyesOutline(steepness, 85, eyeScore, inTheSquare), new RateSettings()).Reason.Should().Be(reason);
        }

        // As the animal's size
        [Test]
        public void TheEyesSizeCountsInThePixelsMeasured()
        {
            var place = Tracked(TrackedPart.Body) with { ImageWidth = 16384, ImageHeight = 10928 };
            Levels.Of(AtTheEyesOutline(0.2850, 170, 3, 0.1, 16384, 10928) with { Place = place }, new RateSettings()).Reason.Should().Be("sharpness 285 at the eye the AI model found, Sharp from 300");
        }

        // Of the measurements kept, a photo of a larger picture has its animal's size in that picture's pixels
        [Test]
        public void TheAnimalsSizeCountsInThePixelsMeasured()
        {
            var place = Tracked(TrackedPart.Body) with { ImageWidth = 16384, ImageHeight = 10928 };
            Levels.Of(AtTheEyeFound(0.2850, 700, 2800, 16384, 10928) with { Place = place }, new RateSettings()).Reason.Should().Be("sharpness 285 at the eye the AI model found, Sharp from 300");
        }

        // Judged at the camera's place, whether the head isn't clear or the model is turned off, it doesn't count
        [TestCase(true)]
        [TestCase(false)]
        public void TheAnimalsSizeDoesntCountAtTheCamerasPlace(bool withTheModel)
        {
            var measures = Measured(Tracked(TrackedPart.Eye), 0.2850) with { Animal = AtTheEyeFound(0.2850, 700, 2800).Animal! with { HeadScore = withTheModel ? 1 : 3 } };

            var judged = measures.ToJudge(withTheModel, 25);

            (judged.SizeCorrection, judged.JudgedSteepness).Should().Be((0, 0.2850));
            Levels.Of(judged, new RateSettings()).Reason.Should().Be("sharpness 285 at the eye, Sharp from 300");
        }

        // Their own limits, never Trash by default; 0.345 is 345, though 0.345 × 10000 is a hair under 3450 as the computer works
        // it out, and the fourth decimal is cut, not rounded
        [TestCase(0.0, "Soft", false, "sharpness 0 at the AF points in focus, Sharp from 300")]
        [TestCase(0.345, "Sharp", true, "sharpness 345 at the AF points in focus, very sharp from 340")]
        [TestCase(0.3000, "Sharp", false, "sharpness 300 at the AF points in focus, Sharp from 300")]
        [TestCase(0.3399, "Sharp", false, "sharpness 339 at the AF points in focus, Sharp from 300")]
        [TestCase(0.3400, "Sharp", true, "sharpness 340 at the AF points in focus, very sharp from 340")]
        public void ThePointsInFocusHaveTheirOwnLimits(double steepness, string level, bool verySharp, string reason)
        {
            Levels.Of(Measured(NothingTracked, steepness, SomePoints), new RateSettings()).Should().Be(new PhotoLevel(System.Enum.Parse<Level>(level), verySharp, null, reason));
        }

        // Each place's limits as set: the eye's without Trash, a face's and a head's and the points' with it
        [Test]
        public void TheLimitsAreTheSettings()
        {
            var settings = new RateSettings();
            (settings.SharpnessLimits.Eye.TrashBelow, settings.SharpnessLimits.Eye.SharpFrom, settings.SharpnessLimits.Eye.VerySharpFrom) = (null, 200, 300);
            (settings.SharpnessLimits.TrackedFaceOrHead.TrashBelow, settings.SharpnessLimits.TrackedFaceOrHead.SharpFrom, settings.SharpnessLimits.TrackedFaceOrHead.VerySharpFrom) = (110, 120, 130);
            (settings.SharpnessLimits.AutofocusPointsInFocus.TrashBelow, settings.SharpnessLimits.AutofocusPointsInFocus.SharpFrom, settings.SharpnessLimits.AutofocusPointsInFocus.VerySharpFrom) = (150, 220, 350);

            Levels.Of(Measured(Tracked(TrackedPart.Eye), 0.01), settings).Should().Be(new PhotoLevel(Level.Soft, false, null, "sharpness 10 at the eye, Sharp from 200"));
            Levels.Of(Measured(Tracked(TrackedPart.Eye), 0.30), settings).Should().Be(new PhotoLevel(Level.Sharp, true, null, "sharpness 300 at the eye, very sharp from 300"));
            Levels.Of(Measured(Tracked(TrackedPart.Face), 0.10), settings).Should().Be(new PhotoLevel(Level.Trash, false, null, "sharpness 100 at the face, Trash below 110"));
            Levels.Of(Measured(Tracked(TrackedPart.Head), 0.11), settings).Should().Be(new PhotoLevel(Level.Soft, false, null, "sharpness 110 at the head, Sharp from 120"));
            Levels.Of(Measured(Tracked(TrackedPart.Head), 0.13), settings).Should().Be(new PhotoLevel(Level.Sharp, true, null, "sharpness 130 at the head, very sharp from 130"));
            Levels.Of(Measured(NothingTracked, 0.14, SomePoints), settings).Should().Be(new PhotoLevel(Level.Trash, false, null, "sharpness 140 at the AF points in focus, Trash below 150"));
            Levels.Of(Measured(NothingTracked, 0.21, SomePoints), settings).Should().Be(new PhotoLevel(Level.Soft, false, null, "sharpness 210 at the AF points in focus, Sharp from 220"));
        }

        // A body tracked, the AF area alone (no point in focus, or a part tracked without its box), no AF place, or too few clear
        // edges where the level would come from: no level, and why
        [Test]
        public void WithoutAPlaceThatTellsTheSharpnessNoLevel()
        {
            var settings = new RateSettings();
            var noBox = NothingTracked with { Area = null };
            var eyeWithoutBox = Tracked(TrackedPart.Eye) with { TrackedBox = null };

            Levels.Of(Measured(Tracked(TrackedPart.Body), 0.38), settings).Should().Be(new PhotoLevel(null, false, WhyNoLevel.BodyTracked, "the camera tracked the body, which doesn't tell how sharp the eye is"));
            Levels.Of(Measured(NothingTracked, 0.38), settings).Should().Be(new PhotoLevel(null, false, WhyNoLevel.AreaAlone, "only the AF area is recorded, with no AF point in focus, which doesn't tell where the camera focused"));
            Levels.Of(Measured(eyeWithoutBox, 0.38), settings).WhyNone.Should().Be(WhyNoLevel.AreaAlone);
            Levels.Of(Measured(null, null), settings).Should().Be(new PhotoLevel(null, false, WhyNoLevel.NoPlace, "no AF place: it has no RAW"));
            Levels.Of(Measured(noBox, null) with { WhyNoPlace = "the camera recorded no AF area" }, settings).Should().Be(new PhotoLevel(null, false, WhyNoLevel.NoPlace, "no AF place: the camera recorded no AF area"));
            Levels.Of(Measured(Tracked(TrackedPart.Head), null), settings).Should().Be(new PhotoLevel(null, false, WhyNoLevel.TooFewEdges, "too few clear edges at the head for a sharpness value"));
            Levels.Of(Measured(NothingTracked, null, SomePoints), settings).Should().Be(new PhotoLevel(null, false, WhyNoLevel.TooFewEdges, "too few clear edges at the AF points in focus for a sharpness value"));
        }

        // A picture smaller than the camera's by more than a tenth, across or down, is a small preview: 0.9 × 8192 is 7372.8 and
        // 0.9 × 5464 is 4917.6
        [TestCase(7372, 5464, true)]
        [TestCase(8192, 4917, true)]
        [TestCase(7373, 4918, false)]
        [TestCase(1024, 683, true)]
        public void ASmallPreviewHasNoLevel(int width, int height, bool small)
        {
            var level = Levels.Of(Measured(Tracked(TrackedPart.Eye), 0.38, null, width, height), new RateSettings());

            if (small)
                level.Should().Be(new PhotoLevel(null, false, WhyNoLevel.SmallPreview, $"the RAW holds only a small preview, {width}×{height} pixels of the camera's 8192×5464"));
            else
                level.Level.Should().Be(Level.Sharp);
        }

        private static readonly DateTime Start = new(2026, 8, 23, 6, 25, 50);

        private static readonly PhotoLevel TrashWithoutAHead = new(Level.Trash, false, null, "no clear head, though another photo of its burst shows one") { HeadMissing = true };

        // A photo with a clear head, sharp at its eye, so many seconds after the first
        private static PhotoMeasures WithAHead(double seconds) => AtTheEyeFound(0.3200, 350, 1400) with { Taken = Start.AddSeconds(seconds) };

        // One the model looked at and found no clear head in, sharp at the AF points in focus unless told otherwise
        private static PhotoMeasures WithoutAHead(double seconds, PhotoMeasures? measures = null) =>
            (measures ?? Measured(NothingTracked, 0.39, SomePoints)) with { Taken = Start.AddSeconds(seconds), Animal = AtTheEyeFound(0.5, 20, 30).Animal! with { HeadScore = 2.49 }, JudgedAnimal = null };

        private static List<PhotoLevel?> OfFolder(params PhotoMeasures?[] measures) => Levels.OfFolder(measures, new RateSettings());

        // Whatever the camera tracked and however sharp it is there, also where the photo had no level
        [Test]
        public void APhotoWithoutAHeadInABurstThatShowsOneIsTrash()
        {
            var photos = new[]
            {
                Measured(NothingTracked, 0.39, SomePoints), Measured(NothingTracked, 0.39), Measured(NothingTracked, null, SomePoints),
                Measured(Tracked(TrackedPart.Eye), 0.39), Measured(Tracked(TrackedPart.Face), 0.1), Measured(Tracked(TrackedPart.Head), 0.25), Measured(Tracked(TrackedPart.Body), 0.45),
            };

            var levels = OfFolder([.. photos.Select((photo, at) => WithoutAHead(at / 10.0, photo)), WithAHead(0.8)]);

            levels[..^1].Should().OnlyContain(level => level == TrashWithoutAHead);
            levels[^1].Should().Be(Levels.Of(WithAHead(0.8), new RateSettings()));
        }

        // No more than 2 seconds from one shot to the next, before or after, whatever their order in the list
        [TestCase(new[] { 0.0, 2.0 }, 1)]
        [TestCase(new[] { 0.0, 2.01 }, 0)]
        [TestCase(new[] { 0.0, -2.0 }, 1)]
        [TestCase(new[] { 0.0, -2.01 }, 0)]
        [TestCase(new[] { 0.0, 1.9, 3.8, 5.7 }, 3)]
        [TestCase(new[] { 0.0, 5.7, 1.9, 3.8 }, 3)]
        [TestCase(new[] { 0.0, 1.9, 4.0, 5.7 }, 1)]
        [TestCase(new[] { 0.0, 0.0 }, 1)]
        public void ABurstLastsWhileThePausesAreShort(double[] seconds, int trash)
        {
            var levels = OfFolder([.. seconds.Select((second, at) => at == 0 ? WithAHead(second) : WithoutAHead(second))]);

            levels.Count(level => level == TrashWithoutAHead).Should().Be(trash);
            levels[1..].Where(level => level != TrashWithoutAHead).Should().OnlyContain(level => level == Levels.Of(WithoutAHead(0), new RateSettings()));
        }

        // A landscape has no head either, so without one in its burst a photo is judged where the camera focused
        [Test]
        public void ABurstWithoutAHeadIsJudgedAtItsAutofocusPlaces()
        {
            var levels = OfFolder(WithoutAHead(0), WithoutAHead(0.1), WithoutAHead(0.2, Measured(Tracked(TrackedPart.Body), 0.45)), WithAHead(10), WithoutAHead(20));

            levels.Select(level => (level!.Level, level.VerySharp, level.WhyNone, level.HeadMissing)).Should().Equal((Level.Sharp, true, null, false), (Level.Sharp, true, null, false),
                (null, false, WhyNoLevel.BodyTracked, false), (Level.Sharp, false, null, false), (Level.Sharp, true, null, false));
        }

        // The photos the model didn't look at don't tell whether they have a head, nor one without a time whose burst it's of, nor one of another size, as another camera's;
        // and one judged at another animal's head has one
        [Test]
        public void OnlyAPhotoTheModelLookedAtInTheSameBurstIsTrashWithoutAHead()
        {
            var notLookedAt = WithoutAHead(0.1) with { Animal = null };
            var withoutATime = WithoutAHead(0) with { Taken = null };
            var ofAnotherCamera = WithoutAHead(0.1, Measured(NothingTracked, 0.39, SomePoints, 6720, 4480));
            var ofAnotherShape = WithoutAHead(0.1) with { Height = WithAHead(0).Height - 8 };
            var anotherAnimalsHead = WithoutAHead(0.1) with { JudgedAnimal = WithAHead(0).Animal! with { OnAnotherAnimal = true } };

            OfFolder(WithAHead(0), notLookedAt, withoutATime, ofAnotherCamera, ofAnotherShape, anotherAnimalsHead, null).Select(level => level?.HeadMissing).Should().Equal(false, false, false, false, false, false, null);
            OfFolder(WithAHead(0) with { Taken = null }, withoutATime).Select(level => level!.HeadMissing).Should().Equal(false, false);
            OfFolder(WithAHead(0) with { JudgedAnimal = null, Animal = null }, WithoutAHead(0.1)).Select(level => level!.HeadMissing).Should().Equal(false, false);
        }

        // A bird flying through the photos of a child doesn't make them photos of an animal: the clear head has to be where the camera focused
        [Test]
        public void AHeadOnlyBesideWhereTheCameraFocusedDoesntMakeTheOthersTrash()
        {
            var sharp = WithAHead(0);
            var onAnother = sharp.Animal! with { OnAnotherAnimal = true };

            OfFolder(sharp with { JudgedAnimal = onAnother, Animal = onAnother with { HeadScore = 2.49, OnAnotherAnimal = null } }, WithoutAHead(1)).Select(level => level!.HeadMissing).Should().Equal(false, false);
            OfFolder(sharp with { JudgedAnimal = onAnother, Animal = onAnother with { HeadScore = 2.5, OnAnotherAnimal = null } }, WithoutAHead(1)).Select(level => level!.HeadMissing).Should().Equal(false, true);
        }
    }
}
