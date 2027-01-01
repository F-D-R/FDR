using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class PosesTest
    {
        private static readonly DateTime Start = new(2025, 6, 7, 18, 0, 0);

        // A picture of 800×480 pixels, so 100 averages across and 60 down, a 900 high bump in each colour's averages across and
        // down at a pose's place, on a background of its own, moved as the frame moved; the values as the analysis's port takes
        // them (the scratchpad's poses-ref/ref.py)
        private static int[] Curve(int length, int seed, int bumpAt) =>
            Enumerable.Range(0, length).Select(at => 500 + (seed * at * at + 7 * at + seed) % 211 + (Math.Abs(at - bumpAt) <= 2 ? 900 : 0)).ToArray();

        private static int[] Moved(int[] curve, int by) => Enumerable.Range(0, curve.Length).Select(at => curve[Math.Clamp(at - by, 0, curve.Length - 1)]).ToArray();

        private sealed record Shot(double Seconds)
        {
            public int Seed { get; init; } = 3;
            public int BumpAt { get; init; } = 40;
            public int DownBumpAt { get; init; } = 25;
            public int MovedAcross { get; init; }
            public int MovedDown { get; init; }
            public double? Steepness { get; init; } = 0.4;
            public int X { get; init; } = 400;
            public int Y { get; init; } = 240;
            public double Bright { get; init; } = 200;
            public double Burnt { get; init; }
            public int Width { get; init; } = 800;
            public int Height { get; init; } = 480;
            public bool Timed { get; init; } = true;
            public bool Flat { get; init; }
            public int Slope { get; init; }
        }

        private static PhotoMeasures Measures(Shot shot)
        {
            int across = shot.Width / 8, down = shot.Height / 8;
            return new PhotoMeasures(shot.Width, shot.Height, shot.Timed ? Start.AddSeconds(shot.Seconds) : null, new Exposure(null, null, null, null),
                new AutofocusPlace(shot.Width, shot.Height, null, null, FocusMode.Continuous, TrackedPart.Eye, DetectedSubject.Animal, new AutofocusBox(shot.X, shot.Y, 40, 40)), null, false,
                new SharpnessMeasure(shot.X, shot.Y, shot.Steepness, 50), new LightMeasure(100, shot.Bright, shot.Burnt, 0), 100,
                Enumerable.Range(0, 3).Select(colour => shot.Flat ? Enumerable.Repeat(500, across).ToArray() : Moved(Curve(across, shot.Seed + colour, shot.BumpAt).Select((value, at) => value + shot.Slope * at).ToArray(), shot.MovedAcross)).ToArray(),
                Enumerable.Range(0, 3).Select(colour => shot.Flat ? Enumerable.Repeat(500, down).ToArray() : Moved(Curve(down, shot.Seed + 10 + colour, shot.DownBumpAt), shot.MovedDown)).ToArray());
        }

        private static PhotoLevel Sharp(bool verySharp = true) => new(Level.Sharp, verySharp, null, "sharp");
        private static readonly PhotoLevel BodyTracked = new(null, false, WhyNoLevel.BodyTracked, "body");

        private static PosesFound Found(IEnumerable<(Shot Shot, PhotoLevel? Level)> shots, RateSettings? settings = null)
        {
            var list = shots.ToList();
            return Poses.Find(list.Select(item => (PhotoMeasures?)Measures(item.Shot)).ToList(), list.Select(item => item.Level).ToList(), settings ?? new RateSettings(), CancellationToken.None);
        }

        private static PosesFound Found(params Shot[] shots) => Found(shots.Select(shot => (shot, (PhotoLevel?)Sharp())));

        private static IEnumerable<int?> PosesOf(PosesFound found) => found.Photos.Select(photo => photo?.Pose);

        // As the analysis compared them: each colour's averages minus their moving average and mean, slid up to the limit, the best
        // match divided by both curves' size, the lower of across and down; the values from the analysis's own code, ported
        [TestCase(0, 0, 3, 40, 10, 1.0, 0, 0)]
        [TestCase(7, 3, 3, 40, 10, 0.9939, 7, 3)]
        [TestCase(10, 0, 3, 40, 10, 0.9913, 10, 0)]
        [TestCase(12, 0, 3, 40, 10, 0.1785, 10, 0)]
        [TestCase(12, 0, 3, 40, 15, 0.9897, 12, 0)]
        [TestCase(0, -6, 3, 40, 10, 0.9925, 0, -6)]
        [TestCase(0, 0, 3, 70, 10, 0.1378, 0, 0)]
        [TestCase(0, 0, 5, 40, 10, 0.8585, 0, 0)]
        public void TwoShotsAreComparedAsTheAnalysisDid(int movedAcross, int movedDown, int seed, int bumpAt, int shiftPercent, double likeness, int shiftAcross, int shiftDown)
        {
            var (found, foundAcross, foundDown) = Poses.Compared(Measures(new Shot(0)), Measures(new Shot(0) { Seed = seed, BumpAt = bumpAt, MovedAcross = movedAcross, MovedDown = movedDown }), shiftPercent);

            found.Should().BeApproximately(likeness, 0.00005);
            (foundAcross, foundDown).Should().Be((shiftAcross, shiftDown));
        }

        // Each colour's mean taken off too, which tells on a picture growing lighter across: 0.9852 without
        [Test]
        public void AShotsMeanIsTakenOffAsTheAnalysisDid()
        {
            var (likeness, shiftAcross, shiftDown) = Poses.Compared(Measures(new Shot(0) { Slope = 60 }), Measures(new Shot(0) { Slope = 60, MovedAcross = -5 }), 10);

            likeness.Should().BeApproximately(0.9830, 0.00005);
            (shiftAcross, shiftDown).Should().Be((-5, 0));
        }

        // Two pictures without any change in their colours, e.g. with the lens cap on, can't be told apart, so they're alike; one
        // with changes isn't like them
        [Test]
        public void TwoFlatPicturesAreAlike()
        {
            Poses.Compared(Measures(new Shot(0) { Flat = true }), Measures(new Shot(0) { Flat = true }), 10).Should().Be((1.0, 0, 0));
            Poses.Compared(Measures(new Shot(0) { Flat = true }), Measures(new Shot(0)), 10).Should().Be((0.0, 0, 0));
            Poses.Compared(Measures(new Shot(0)), Measures(new Shot(0) { Flat = true }), 10).Should().Be((0.0, 0, 0));
        }

        // Shots of the same pose are one, the frame moved as far as the setting, the camera's AF place moved with it; others aren't
        [Test]
        public void ShotsAlikeAreOnePose()
        {
            var found = Found(new Shot(0), new Shot(1) { MovedAcross = 7, MovedDown = 3, X = 456, Y = 264 }, new Shot(2) { BumpAt = 70 }, new Shot(3) { MovedAcross = 12, X = 496 });

            PosesOf(found).Should().Equal(1, 1, 2, 3);
            found.PoseCount.Should().Be(3);
        }

        [TestCase(10, 2)]
        [TestCase(15, 1)]
        public void TheFrameMovedFartherThanTheSettingIsAnotherPose(int shiftPercent, int poses)
        {
            var settings = new RateSettings { Poses = { FrameShiftPercent = shiftPercent } };

            Found([(new Shot(0), Sharp()), (new Shot(1) { MovedAcross = 12, X = 496 }, Sharp())], settings).PoseCount.Should().Be(poses);
        }

        // Down as far as the setting too: 11% of 60 averages is 6, 12% is 7
        [TestCase(11, 2)]
        [TestCase(12, 1)]
        public void TheFrameMovedDownFartherThanTheSettingIsAnotherPose(int shiftPercent, int poses)
        {
            var settings = new RateSettings { Poses = { FrameShiftPercent = shiftPercent } };

            Found([(new Shot(0), Sharp()), (new Shot(1) { MovedDown = 7, Y = 296 }, Sharp())], settings).PoseCount.Should().Be(poses);
        }

        // The likeness is the lower of across and down: alike across only isn't the same pose
        [Test]
        public void ShotsAlikeAcrossButNotDownAreTwoPoses()
        {
            Found(new Shot(0), new Shot(1) { MovedDown = 12, Y = 336 }).PoseCount.Should().Be(2);
        }

        [TestCase(120, 120, 1)]
        [TestCase(120, 120.01, 2)]
        [TestCase(60, 60, 1)]
        [TestCase(60, 61, 2)]
        public void OnlyShotsWithinTheSettingsTimeAreCompared(int windowSeconds, double apart, int poses)
        {
            var settings = new RateSettings { Poses = { TimeWindowSeconds = windowSeconds } };

            Found([(new Shot(0), Sharp()), (new Shot(apart), Sharp())], settings).PoseCount.Should().Be(poses);
            Found([(new Shot(0) { Steepness = 0.3 }, Sharp()), (new Shot(apart), Sharp())], settings).PoseCount.Should().Be(poses);
        }

        // Another background, 0.8585 alike
        [TestCase(85, 1)]
        [TestCase(86, 2)]
        [TestCase(100, 2)]
        public void ShotsAreOnePoseFromTheSettingsLikeness(int likenessPercent, int poses)
        {
            var settings = new RateSettings { Poses = { LikenessPercent = likenessPercent } };

            Found([(new Shot(0), Sharp()), (new Shot(1) { Seed = 5 }, Sharp())], settings).PoseCount.Should().Be(poses);
        }

        // The same shot again is alike at any setting, the whole of it
        [Test]
        public void TheSameShotAgainIsOnePoseAtAnyLikeness()
        {
            var settings = new RateSettings { Poses = { LikenessPercent = 100 } };
            var again = new[] { new Shot(0), new Shot(1), new Shot(2) { Seed = 7, BumpAt = 20, DownBumpAt = 50 }, new Shot(3) { Seed = 7, BumpAt = 20, DownBumpAt = 50 } };

            PosesOf(Found(again.Select(shot => (shot, (PhotoLevel?)Sharp())), settings)).Should().Equal(1, 1, 2, 2);
        }

        // The frame moved 56 pixels across and 24 down, the AF place moved with it within 1/80 of the width, 10 pixels; any further
        // is another moment, e.g. the head turned
        [TestCase(456, 264, 1)]
        [TestCase(466, 264, 1)]
        [TestCase(446, 264, 1)]
        [TestCase(456, 274, 1)]
        [TestCase(464, 270, 1)]
        [TestCase(467, 264, 2)]
        [TestCase(456, 253, 2)]
        [TestCase(464, 271, 2)]
        public void AShotJoinsWithItsAfPlaceOnTheSameSpotOnly(int x, int y, int poses)
        {
            Found(new Shot(0), new Shot(1) { MovedAcross = 7, MovedDown = 3, X = x, Y = y }).PoseCount.Should().Be(poses);
        }

        // A shot without a level, e.g. the body tracked, joins by the frame alone, as a pose founded by one does
        [Test]
        public void AShotWithoutALevelJoinsByTheFrameAlone()
        {
            Found([(new Shot(0), Sharp()), (new Shot(1) { X = 700, Y = 50 }, BodyTracked)]).PoseCount.Should().Be(1);
            Found([(new Shot(0) { X = 700, Y = 50 }, BodyTracked), (new Shot(1), BodyTracked)]).PoseCount.Should().Be(1);
        }

        // Each pose gathers around its sharpest shot not in one yet, with the shots alike to that one: a slowly turning bird isn't
        // one pose by a chain of shots each alike to the next
        [TestCase(0.40, 0.35, 0.30, new[] { 1, 1, 2 })]
        [TestCase(0.35, 0.40, 0.30, new[] { 1, 1, 1 })]
        [TestCase(0.30, 0.35, 0.40, new[] { 1, 2, 2 })]
        public void APoseGathersAroundItsSharpestShotWithoutChains(double first, double second, double third, int[] poses)
        {
            var found = Found(new Shot(0) { Steepness = first }, new Shot(1) { MovedAcross = 7, X = 456, Steepness = second }, new Shot(2) { MovedAcross = 14, X = 512, Steepness = third });

            PosesOf(found).Should().Equal(poses.Cast<int?>());
        }

        // The photos with a level found poses before those without one, however sharp, and those without a sharpness value last
        [Test]
        public void ThePhotosWithALevelFoundPosesFirst()
        {
            var shots = new Shot[] { new(0) { Steepness = 0.50 }, new(1) { MovedAcross = 7, X = 456, Steepness = 0.30 }, new(2) { MovedAcross = 14, X = 512, Steepness = 0.20 } };

            PosesOf(Found([(shots[0], BodyTracked), (shots[1], Sharp()), (shots[2], Sharp())])).Should().Equal(1, 1, 1);
            PosesOf(Found([(shots[0], Sharp()), (shots[1], Sharp()), (shots[2], Sharp())])).Should().Equal(1, 1, 2);
            PosesOf(Found([(shots[0] with { Steepness = null }, BodyTracked), (shots[1], BodyTracked), (shots[2], BodyTracked)])).Should().Equal(1, 1, 1);
        }

        // Where each photo is judged at the eye the AI model found, by the sharpness and the light there, not at the AF place, whose
        // sharpness is the other way round here and whose light is all the same, darker
        [Test]
        public void ThePhotosJudgedAtTheEyeFoundAreComparedByIt()
        {
            static PhotoMeasures AtTheEyeFound(Shot shot)
            {
                var measures = Measures(shot);
                var eye = new EyeMeasure(3, measures.Sharpness!, measures.Light!, 100);
                return measures with { Sharpness = measures.Sharpness! with { Steepness = 0.6 - shot.Steepness }, Light = new LightMeasure(100, 120, 0, 0), JudgedAnimal = new AnimalMeasure(400, 240, 3, 50, 200, eye, null) };
            }
            static PosesFound FoundAtTheEyes(params Shot[] shots) =>
                Poses.Find(shots.Select(shot => (PhotoMeasures?)AtTheEyeFound(shot)).ToList(), shots.Select(_ => (PhotoLevel?)Sharp()).ToList(), new RateSettings(), CancellationToken.None);

            PosesOf(FoundAtTheEyes(new Shot(0) { Steepness = 0.50 }, new Shot(1) { MovedAcross = 7, X = 456, Steepness = 0.30 }, new Shot(2) { MovedAcross = 14, X = 512, Steepness = 0.20 })).Should().Equal(1, 1, 2);
            FoundAtTheEyes(new Shot(0) { Steepness = 0.45, Bright = 100 }, new Shot(1) { Steepness = 0.40 }, new Shot(2) { Steepness = 0.35 }).Photos.Select(photo => photo!.Best)
                .Should().Equal(null, BestType.SharpestOfThePoseInItsLight, null);
        }

        // Corrected by the animal's size there: the photo measured less sharp comes first if its animal is as much larger
        [Test]
        public void ThePhotosJudgedAtTheEyeFoundAreComparedAfterTheSizeCorrection()
        {
            static PhotoMeasures OfSize(Shot shot, int bodySize)
            {
                var measures = Measures(shot);
                return measures with { JudgedAnimal = new AnimalMeasure(400, 240, 3, 700, bodySize, new EyeMeasure(3, measures.Sharpness!, measures.Light!, 100), null), EyeSizeCorrection = 25 };
            }
            static PosesFound FoundOfSizes(params (Shot Shot, int BodySize)[] shots) =>
                Poses.Find(shots.Select(shot => (PhotoMeasures?)OfSize(shot.Shot, shot.BodySize)).ToList(), shots.Select(_ => (PhotoLevel?)Sharp()).ToList(), new RateSettings(), CancellationToken.None);
            BestType?[] BestOf(int firstSize, int secondSize) =>
                FoundOfSizes((new Shot(0) { Steepness = 0.40 }, firstSize), (new Shot(1) { Steepness = 0.41 }, secondSize)).Photos.Select(photo => photo!.Best).ToArray();
            int?[] PosesOfSizes(int firstSize, int lastSize) =>
                PosesOf(FoundOfSizes((new Shot(0) { Steepness = 0.40 }, firstSize), (new Shot(1) { MovedAcross = 7, X = 456, Steepness = 0.30 }, 700), (new Shot(2) { MovedAcross = 14, X = 512, Steepness = 0.41 }, lastSize))).ToArray();

            BestOf(700, 700).Should().Equal(null, BestType.SharpestOfThePose);
            BestOf(2800, 700).Should().Equal(BestType.SharpestOfThePose, null);
            PosesOfSizes(700, 700).Should().Equal(1, 2, 2);
            PosesOfSizes(2800, 700).Should().Equal(1, 1, 2);
        }

        // Neither of other sizes, e.g. another camera's, nor without a shooting time
        [Test]
        public void ShotsOfOtherSizesOrWithoutAShootingTimeAreNeverOnePose()
        {
            Found(new Shot(0), new Shot(1) { Width = 808 }).PoseCount.Should().Be(2);
            Found(new Shot(0), new Shot(1) { Height = 488 }).PoseCount.Should().Be(2);
            Found(new Shot(0), new Shot(1) { Timed = false }).PoseCount.Should().Be(2);
            Found(new Shot(0) { Timed = false }, new Shot(1)).PoseCount.Should().Be(2);
        }

        // In the order of their first shot, not of the photos', those without a shooting time last; a photo not measured has none
        [Test]
        public void ThePosesAreNumberedInTheOrderOfTheirFirstShot()
        {
            var shots = new[] { new Shot(10) { BumpAt = 70 }, new Shot(5), new Shot(0) { BumpAt = 70, Steepness = 0.30 }, new Shot(20) { Timed = false } };
            var outOfOrder = new[] { new Shot(10) { BumpAt = 70 }, new Shot(5), new Shot(12) { BumpAt = 70, Steepness = 0.30 }, new Shot(20) { Timed = false } };

            PosesOf(Numbered(shots)).Should().Equal(1, 2, 1, 3, null);
            PosesOf(Numbered(outOfOrder)).Should().Equal(2, 1, 2, 3, null);
        }

        private static PosesFound Numbered(Shot[] shots)
        {
            var measures = shots.Select(shot => (PhotoMeasures?)Measures(shot)).Append(null).ToList();
            return Poses.Find(measures, measures.Select(measure => measure == null ? null : (PhotoLevel?)Sharp()).ToList(), new RateSettings(), CancellationToken.None);
        }

        // A run of shots, e.g. a flight, by default each of another pose: the bumps 12 averages apart across, 8 down, farther than
        // the frame may move
        private static (int Across, int Down) AnotherPose(int at) => (10 + 12 * (at % 7), 5 + 8 * (at / 7));

        private static IEnumerable<Shot> Run(double from, int shots, double seconds, Func<int, (int Across, int Down)>? poseAt = null) =>
            Enumerable.Range(0, shots).Select(at => new Shot(from + Math.Round(seconds * at / (shots - 1), 2)) { BumpAt = (poseAt ?? AnotherPose)(at).Across, DownBumpAt = (poseAt ?? AnotherPose)(at).Down });

        [Test]
        public void ARunOfFastShotsIsAMovement()
        {
            var found = Found(Run(0, 12, 1.5).Prepend(new Shot(-5)).Append(new Shot(5)).ToArray());

            found.Movements.Should().ContainSingle();
            found.Movements[0].Photos.Should().Equal(Enumerable.Range(1, 12));
            found.Movements[0].Seconds.Should().Be(1.5);
            found.Photos.Select(photo => photo!.Movement).Should().Equal(new int?[] { null }.Concat(Enumerable.Repeat<int?>(1, 12)).Append(null));
        }

        // The shots in their order of time, not of the photos
        [Test]
        public void AMovementsShotsAreInTheirOrderOfTime()
        {
            var found = Found(Run(0, 12, 1.5).Reverse().ToArray());

            found.Movements.Should().ContainSingle().Which.Photos.Should().Equal(Enumerable.Range(0, 12).Reverse());
            found.Movements[0].Seconds.Should().Be(1.5);
        }

        // As long as the setting, with 8 shots a second of it
        [TestCase(12, 1.5, 1.5, 1)]
        [TestCase(11, 1.5, 1.5, 0)]
        [TestCase(12, 1.49, 1.5, 0)]
        [TestCase(8, 1, 1, 1)]
        [TestCase(7, 1, 1, 0)]
        [TestCase(16, 2, 2, 1)]
        [TestCase(16, 1.99, 2, 0)]
        public void AMovementIsAsLongAsTheSettingWith8ShotsASecond(int shots, double seconds, double shortest, int movements)
        {
            var settings = new RateSettings { Movements = { ShortestSeconds = shortest } };

            Found(Run(0, shots, seconds).Select(shot => (shot, (PhotoLevel?)Sharp())), settings).Movements.Should().HaveCount(movements);
        }

        // A burst of a still bird isn't one, its shots being of one pose
        [Test]
        public void ABurstOfOnePoseIsntAMovement()
        {
            Found(Run(0, 12, 1.5, at => (40, 25)).ToArray()).Movements.Should().BeEmpty();
        }

        // A shot moving fast has at least 4 others within a second: 16 shots half a second apart, the first two and the last two
        // with fewer
        [Test]
        public void AShotMovingFastHasAtLeast4OthersWithinASecond()
        {
            var found = Found(Run(0, 16, 7.5).ToArray());

            found.Movements.Should().ContainSingle().Which.Photos.Should().Equal(Enumerable.Range(2, 12));
        }

        // A shot moving fast has at least half of its neighbours within a second of other poses: two poses by twos (the second
        // shot's 8 neighbours 4 of the other), not every fourth shot of another pose
        [Test]
        public void AShotWithHalfOfItsNeighboursOfOtherPosesIsMovingFast()
        {
            Found(Run(0, 12, 1.5, at => at % 4 < 2 ? (10, 5) : (70, 45)).ToArray()).Movements.Should().ContainSingle();
            Found(Run(0, 12, 1.5, at => at % 4 < 3 ? (10, 5) : (70, 45)).ToArray()).Movements.Should().BeEmpty();
        }

        // A pause of more than 3 seconds ends a movement
        [TestCase(3.0, 1)]
        [TestCase(3.01, 2)]
        public void APauseOfMoreThan3SecondsEndsAMovement(double pause, int movements)
        {
            Found(Run(0, 12, 1.5).Concat(Run(1.5 + pause, 12, 1.5)).ToArray()).Movements.Should().HaveCount(movements);
        }

        // Up to the setting's number of its sharpest very sharp shots, each of another pose; no Best of a pose among its shots
        [TestCase(3, new[] { 0, 2, 4 })]
        [TestCase(2, new[] { 0, 2 })]
        [TestCase(0, new int[0])]
        public void AMovementsBestAreItsSharpestOfOtherPoses(int bestPerMovement, int[] best)
        {
            var shots = Run(0, 12, 1.5, at => AnotherPose(at == 1 ? 0 : at)).Select((shot, at) => shot with { Steepness = 0.50 - at / 100.0 }).ToList();
            var levels = shots.Select((shot, at) => (PhotoLevel?)Sharp(at != 3)).ToList();
            var settings = new RateSettings { Movements = { BestPerMovement = bestPerMovement } };

            var found = Found(shots.Zip(levels), settings);

            found.Photos[1]!.Pose.Should().Be(found.Photos[0]!.Pose);
            found.Photos.Select((photo, at) => (photo, at)).Where(item => item.photo!.Best != null).Select(item => item.at).Should().Equal(best);
            found.Photos.Where(photo => photo!.Best != null).Should().OnlyContain(photo => photo!.Best == BestType.OneOfTheSharpestOfTheMovement);
        }

        // A shot that's Trash as its head is missing is as one without a level: it joins by the frame alone, founds no pose before those with a level, and its
        // sharpness and its light, at whatever the camera focused on, don't keep another from being the best
        [Test]
        public void AShotWhoseHeadIsMissingIsAsOneWithoutALevelInItsPose()
        {
            var headMissing = new PhotoLevel(Level.Trash, false, null, "no clear head") { HeadMissing = true };
            var shots = new Shot[] { new(0) { Steepness = 0.50 }, new(1) { MovedAcross = 7, X = 456, Steepness = 0.40 }, new(2) { MovedAcross = 14, X = 512, Steepness = 0.35 } };

            PosesOf(Found([(new Shot(0), Sharp()), (new Shot(1) { X = 700, Y = 50 }, headMissing)])).Should().Equal(1, 1);
            PosesOf(Found([(new Shot(0) { X = 700, Y = 50 }, headMissing), (new Shot(1), Sharp())])).Should().Equal(1, 1);
            PosesOf(Found([(shots[0], headMissing), (shots[1], Sharp()), (shots[2], Sharp())])).Should().Equal(1, 1, 1);
            Found([(new Shot(0) { Steepness = 0.45 }, Sharp()), (new Shot(1) { Steepness = 0.60 }, headMissing)]).Photos.Select(photo => photo!.Best).Should().Equal(BestType.SharpestOfThePose, null);
            Found([(new Shot(0) { Steepness = 0.45, Bright = 170 }, Sharp()), (new Shot(1) { Steepness = 0.40, Bright = 170 }, Sharp()), (new Shot(2) { Steepness = 0.60, Bright = 250 }, headMissing),
                (new Shot(3) { Steepness = 0.60, Bright = 250 }, headMissing), (new Shot(4) { Steepness = 0.60, Bright = 250 }, headMissing)]).Photos.Select(photo => photo!.Best).Should().Equal(BestType.SharpestOfThePose, null, null, null, null);
        }

        // Its head isn't there to compare, so the model needn't look at either shot again for it
        [Test]
        public void TheHeadsArentComparedWithAShotWhoseHeadIsMissing()
        {
            var headMissing = new PhotoLevel(Level.Trash, false, null, "no clear head") { HeadMissing = true };

            List<(int, int)> Compared(PhotoLevel second)
            {
                var measures = new[] { Measures(new Shot(0)), Measures(new Shot(1)), Measures(new Shot(2)) };
                PhotoLevel?[] levels = [Sharp(), second, Sharp()];
                return [.. Poses.PairsToCompare(measures, levels, new RateSettings(), Poses.AlikePairs(measures, levels, new RateSettings(), default)).Select(pair => (pair.First, pair.Other))];
            }

            Compared(Sharp()).Should().Equal((0, 1), (0, 2), (1, 2));
            Compared(headMissing).Should().Equal((0, 2));
        }

        // The best of a pose is its sharpest shot, only if very sharp; never one without a level
        [Test]
        public void ThePosesSharpestVerySharpShotIsItsBest()
        {
            var shots = new[] { new Shot(0) { Steepness = 0.40 }, new Shot(1) { Steepness = 0.45 }, new Shot(2) { Steepness = 0.60 } };

            var found = Found([(shots[0], Sharp()), (shots[1], Sharp()), (shots[2], BodyTracked)]);
            var notVerySharp = Found([(shots[0], Sharp()), (shots[1], Sharp(false)), (shots[2], BodyTracked)]);
            var noLevel = Found([(shots[0], BodyTracked), (shots[1], BodyTracked)]);

            found.Photos.Select(photo => photo!.Best).Should().Equal(null, BestType.SharpestOfThePose, null);
            notVerySharp.Photos.Should().OnlyContain(photo => photo!.Best == null);
            noLevel.Photos.Should().OnlyContain(photo => photo!.Best == null);
        }

        // In its pose's usual light: its brightest tenth no more than 25 below the median of the pose's photos with a level (not
        // those without one), and no more than 15% burnt out; with none so, the sharpest
        [TestCase(175, 0.15, 0, "SharpestOfThePose")]
        [TestCase(174, 0, 1, "SharpestOfThePoseInItsLight")]
        [TestCase(200, 0.16, 1, "SharpestOfThePoseInItsLight")]
        public void ThePosesBestHasItsUsualLight(double bright, double burnt, int best, string type)
        {
            var shots = new (Shot, PhotoLevel?)[] { (new Shot(0) { Steepness = 0.45, Bright = bright, Burnt = burnt }, Sharp()), (new Shot(1) { Steepness = 0.40 }, Sharp()),
                (new Shot(2) { Steepness = 0.35 }, Sharp()), (new Shot(3) { Steepness = 0.30, Bright = 100 }, BodyTracked), (new Shot(4) { Steepness = 0.30, Bright = 100 }, BodyTracked) };

            var found = Found(shots);

            found.Photos.Select((photo, at) => (photo, at)).Where(item => item.photo!.Best != null).Should().ContainSingle()
                .Which.Should().Be((found.Photos[best], best));
            found.Photos[best]!.Best.Should().Be(Enum.Parse<BestType>(type));
        }

        // The median of an even number of brightest tenths is the middle two's average, 190 here, so 165 is the least: 170 is in
        // the pose's usual light, 160 isn't
        [TestCase(170, 0, "SharpestOfThePose")]
        [TestCase(160, 1, "SharpestOfThePoseInItsLight")]
        public void ThePosesUsualLightIsTheMedianOfItsShots(double bright, int best, string type)
        {
            var found = Found(new Shot(0) { Steepness = 0.45, Bright = bright }, new Shot(1) { Steepness = 0.40, Bright = 240 }, new Shot(2) { Steepness = 0.35, Bright = 180 },
                new Shot(3) { Steepness = 0.30, Bright = 200 });

            found.Photos.Select(photo => photo!.Best).Should().Equal(Enumerable.Range(0, 4).Select(at => at == best ? Enum.Parse<BestType>(type) : (BestType?)null));
        }

        [Test]
        public void WithNoneInThePosesUsualLightTheSharpestIsBest()
        {
            var found = Found(new Shot(0) { Steepness = 0.45, Burnt = 0.2 }, new Shot(1) { Steepness = 0.40, Burnt = 0.2 });

            found.Photos.Select(photo => photo!.Best).Should().Equal(BestType.SharpestOfThePose, null);
        }

        // The best of a pose in its usual light has to be very sharp, though a sharper one isn't in its light
        [Test]
        public void ThePosesBestInItsLightHasToBeVerySharpToo()
        {
            var found = Found([(new Shot(0) { Steepness = 0.45, Bright = 100 }, Sharp()), (new Shot(1) { Steepness = 0.40 }, Sharp(false)), (new Shot(2) { Steepness = 0.35 }, Sharp(false))]);

            found.Photos.Should().OnlyContain(photo => photo!.Best == null);
        }

        // A pose's shots in a movement don't take part in its best
        [Test]
        public void APosesBestIsOfItsShotsOutsideMovements()
        {
            var run = Run(10, 12, 1.5, at => at == 0 ? (40, 25) : AnotherPose(at)).ToList();
            run[0] = run[0] with { Steepness = 0.60 };
            var before = new Shot(0) { Steepness = 0.45 };
            var levels = Enumerable.Repeat((PhotoLevel?)Sharp(), 13).ToList();
            var settings = new RateSettings { Movements = { BestPerMovement = 0 } };

            var found = Found(run.Prepend(before).Zip(levels), settings);

            found.Photos[1]!.Pose.Should().Be(found.Photos[0]!.Pose);
            found.Photos[1]!.Movement.Should().Be(1);
            found.Photos[0]!.Best.Should().Be(BestType.SharpestOfThePose);
            found.Photos[1]!.Best.Should().BeNull();
        }

        private static PosesFound FoundWithHeads(Shot[] shots, Func<int, int, bool> headsDiffer, RateSettings? settings = null) =>
            Poses.Find(shots.Select(shot => (PhotoMeasures?)Measures(shot)).ToList(), shots.Select(_ => (PhotoLevel?)Sharp()).ToList(), settings ?? new RateSettings(), CancellationToken.None, null, headsDiffer);

        // The shots alike whose head is different from the founder's found another pose, the sharpest of them first, or join another
        // one they're alike; the pairs that would be of one pose without the heads are told
        [Test]
        public void AShotWithAnotherHeadIsOfAnotherPose()
        {
            Shot[] shots = [new(0) { Steepness = 0.40 }, new(1) { Steepness = 0.35 }, new(2) { Steepness = 0.38 }, new(3) { Steepness = 0.36 }];

            var found = FoundWithHeads(shots, (first, other) => first % 2 != other % 2);

            PosesOf(found).Should().Equal(1, 2, 1, 2);
            found.Photos.Select(photo => photo!.Best).Should().Equal(BestType.SharpestOfThePose, null, null, BestType.SharpestOfThePose);
            found.OtherHeads.Select(pair => (pair.First, pair.Other)).Should().Equal((0, 1), (0, 3), (1, 2), (2, 3));
            Found(shots).OtherHeads.Should().BeEmpty();
        }

        // The heads only split: shots of other frames stay apart whatever their heads, and aren't asked about. Two shots that both
        // join the founder are of its pose, though their heads differ from each other's a little more.
        [Test]
        public void TheHeadsNeverJoinShotsNorSplitThoseThatJoinTheFounder()
        {
            var asked = new List<(int, int)>();
            Shot[] shots = [new(0) { Steepness = 0.40 }, new(1), new(2), new(3) { BumpAt = 70 }];

            var found = FoundWithHeads(shots, (first, other) =>
            {
                lock (asked) asked.Add((first, other));
                return (first, other) == (1, 2);
            });

            PosesOf(found).Should().Equal(1, 1, 1, 2);
            found.OtherHeads.Should().BeEmpty();
            asked.Should().BeEquivalentTo([(0, 1), (0, 2), (1, 2)]);
        }

        // A movement and its Best are found by the frame alone, whatever the heads of its shots
        [Test]
        public void TheHeadsDontSplitAMovementsPoses()
        {
            // Each two shots after each other of one pose
            var shots = Run(0, 24, 2, at => AnotherPose(at / 2)).ToArray();

            var found = FoundWithHeads(shots, (_, _) => true);

            found.Should().BeEquivalentTo(Found(shots));
            found.Movements.Should().ContainSingle().Which.Photos.Should().HaveCount(24);
        }

        // Two shots of a movement of different poses are both its Best, also when a split outside it brings them into one pose
        [Test]
        public void AMovementsBestAreOfOtherPosesByTheFrame()
        {
            static Shot At(double seconds, double steepness, int across, int down) => new(seconds) { Steepness = steepness, MovedAcross = across, MovedDown = down, X = 400 + 8 * across, Y = 240 + 8 * down };
            // The second is alike the first and the two of the movement, which are alike neither the first nor each other
            Shot[] shots = [At(0, 0.45, 0, 0), At(1, 0.44, 8, 0), .. Run(60, 24, 2, AnotherPose), At(60.5, 0.43, 16, -4), At(61.5, 0.42, 16, 4)];

            var found = FoundWithHeads(shots, (first, other) => (first, other) == (0, 1));

            found.OtherHeads.Should().ContainSingle();
            (found.Photos[26]!.Pose, found.Photos[27]!.Pose).Should().Be((found.Photos[1]!.Pose, found.Photos[1]!.Pose));
            found.Photos[26]!.Movement.Should().Be(1);
            found.Photos[26]!.Best.Should().Be(BestType.OneOfTheSharpestOfTheMovement);
            found.Photos[27]!.Best.Should().Be(BestType.OneOfTheSharpestOfTheMovement);
        }

        // The pairs whose heads are compared: from 80% alike on, so a likeness set above that needs no new ones, or from the setting
        // if it's lower, but none with a shot of a movement
        [TestCase(90, 0.4, 3)]
        [TestCase(80, 0.4, 3)]
        [TestCase(100, 0.4, 3)]
        public void TheHeadsOfTheShotsAlikeFrom80PercentAreCompared(int likenessPercent, double steepness, int pairs)
        {
            var settings = new RateSettings();
            settings.Poses.LikenessPercent = likenessPercent;
            // The second is 85.85% alike to the first two
            Shot[] shots = [new(0) { Steepness = steepness }, new(1), new(2) { Seed = 5 }, new(3) { BumpAt = 70 }, .. Run(60, 24, 2, at => AnotherPose(at / 2))];
            var measures = shots.Select(shot => (PhotoMeasures?)Measures(shot)).ToList();
            var levels = shots.Select(_ => (PhotoLevel?)Sharp()).ToList();

            var alike = Poses.AlikePairs(measures, levels, settings, CancellationToken.None);
            var compared = Poses.PairsToCompare(measures, levels, settings, alike);

            compared.Where(pair => pair.First < 4).Select(pair => (pair.First, pair.Other)).Should().Equal((0, 1), (0, 2), (1, 2));
            compared.Should().HaveCount(pairs);
            alike.Count.Should().BeGreaterThan(pairs + 8);
        }

        // A setting under 80% has the shots less alike compared too
        [Test]
        public void ALowerLikenessHasMoreHeadsCompared()
        {
            var measures = new[] { new Shot(0), new Shot(1) { BumpAt = 70 } }.Select(shot => (PhotoMeasures?)Measures(shot)).ToList();
            List<PhotoLevel?> levels = [Sharp(), Sharp()];
            var settings = new RateSettings();
            Poses.AlikePairs(measures, levels, settings, CancellationToken.None).Should().BeEmpty();

            settings.Poses.LikenessPercent = 10;

            Poses.AlikePairs(measures, levels, settings, CancellationToken.None).Should().ContainSingle().Which.Likeness.Should().BeApproximately(0.1378, 0.0001);
        }
    }
}
