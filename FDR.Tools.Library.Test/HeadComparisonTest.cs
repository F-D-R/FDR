using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using NUnit.Framework;
using SixLabors.ImageSharp;

namespace FDR.Tools.Library.Test
{
    // Two photos of a made-up animal, whose patches change smoothly over it as DINOv2's do, laid on each other and their heads compared
    [TestFixture]
    public class HeadComparisonTest
    {
        private const int Across = AnimalPatches.PatchesAcross;
        private const double HeadX = 0.4;
        private const double HeadY = -0.5;

        // Where the animal is in the picture and how large, half its width; the square the model looked at, and what's different of
        // the head: all of it, or only the beak's part, as much as given of the head's width
        private sealed record Shot(int X, int Y, double Size, Rectangle Square)
        {
            public double Changed { get; init; }
            // How far the head is from its usual place on the body, across
            public int HeadMoved { get; init; }
            public bool HeadClear { get; init; } = true;
            public double HeadSize => 0.6 * Size;
            public int PixelX => (int)(X + HeadX * Size) + HeadMoved;
            public int PixelY => (int)(Y + HeadY * Size);
        }

        private static readonly Rectangle Square = new(1000, 800, 960, 960);
        private static readonly Shot First = new(1480, 1280, 240, Square);

        private static readonly float[][] anchors = Randoms(1, 17 * 17);
        private static readonly float[][] otherAnchors = Randoms(2, 17 * 17);
        private static readonly float[] background = Randoms(3, 1)[0];

        private static float[][] Randoms(int seed, int count)
        {
            var random = new Random(seed);
            return Enumerable.Range(0, count).Select(_ => Enumerable.Range(0, AiModel.NumbersOfAPatch).Select(_ => (float)(random.NextDouble() + random.NextDouble() - 1)).ToArray()).ToArray();
        }

        // The numbers at a place of the animal, -1 to 1 across and down: the anchors' around it, the nearer the more
        private static float[] At(float[][] anchors, double u, double v)
        {
            var numbers = new float[AiModel.NumbersOfAPatch];
            for (var anchor = 0; anchor < anchors.Length; anchor++)
            {
                double across = anchor % 17 / 8.0 - 1 - u, down = anchor / 17 / 8.0 - 1 - v;
                var weight = (float)Math.Exp(-(across * across + down * down) / (2 * 0.12 * 0.12));
                if (weight < 0.001) continue;
                for (var number = 0; number < numbers.Length; number++) numbers[number] += weight * anchors[anchor][number];
            }
            return numbers;
        }

        private static AnimalPatches PatchesOf(Shot shot)
        {
            var patches = new List<float>();
            var animal = new bool[Across * Across];
            for (var at = 0; at < animal.Length; at++)
            {
                double side = (double)shot.Square.Width / Across, x = shot.Square.X + (at % Across + 0.5) * side, y = shot.Square.Y + (at / Across + 0.5) * side;
                double u = (x - shot.X) / shot.Size, v = (y - shot.Y) / shot.Size;
                animal[at] = u * u + v * v < 1;
                var headSize = shot.HeadSize / shot.Size;
                var changed = Math.Abs(v - HeadY) < headSize && HeadX - u > headSize * (0.9 - 1.8 * shot.Changed) && HeadX - u < headSize;
                var headMoved = shot.HeadMoved / shot.Size;
                if (Math.Pow(u - headMoved - HeadX, 2) + Math.Pow(v - HeadY, 2) < headSize * headSize) u -= headMoved;
                patches.AddRange(!animal[at] ? background : At(changed ? otherAnchors : anchors, u, v));
            }
            return new AnimalPatches(shot.Square, [.. patches], animal, shot.PixelX, shot.PixelY, (int)shot.HeadSize, shot.HeadClear);
        }

        private static HeadLikeness? Compared(Shot first, Shot other) =>
            HeadComparison.Compared(PatchesOf(first), PatchesOf(other)) is { } likeness ? new HeadLikeness(1, 2, likeness.Average, likeness.LeastAlikeTenth) : null;

        [Test]
        public void ThePhotoAgainIsAlike()
        {
            Compared(First, First).Should().Be(new HeadLikeness(1, 2, 1, 1));
        }

        // The animal elsewhere in the picture, elsewhere in the square, half a patch aside in it, larger, or the square larger
        [TestCase(1980, 980, 240, 1500, 500, 960)]
        [TestCase(1480, 1280, 240, 900, 860, 960)]
        [TestCase(1490, 1270, 240, 1000, 800, 960)]
        [TestCase(1480, 1280, 340, 1000, 800, 960)]
        [TestCase(1480, 1280, 240, 760, 560, 1440)]
        public void TheSameAnimalIsLaidOnTheOtherAndItsHeadIsAlike(int x, int y, double size, int left, int top, int side)
        {
            var other = new Shot(x, y, size, new Rectangle(left, top, side, side));

            var laid = HeadComparison.LaidOn(PatchesOf(First), PatchesOf(other))!.Value;

            // The head's place in the first photo comes to its place in the other, within half a patch
            laid.Scale.Should().BeApproximately(size / First.Size, 0.05);
            (laid.Scale * First.PixelX + laid.Across).Should().BeApproximately(other.PixelX, side / Across / 2.0);
            (laid.Scale * First.PixelY + laid.Down).Should().BeApproximately(other.PixelY, side / Across / 2.0);
            Compared(First, other)!.Different.Should().BeFalse();
            Compared(other, First)!.Different.Should().BeFalse();
        }

        // A head moved a little on the body, as with the neck stretched, is the same head: it's looked for up to half a patch, of 20
        // pixels here, beyond the ones beside its place, where this one would be under both limits
        [Test]
        public void TheSameHeadALittleAsideIsAlike()
        {
            Compared(First, First with { HeadMoved = -50 })!.Different.Should().BeFalse();
        }

        // Another head on the same body, and only the beak's part of it, which the average misses
        [Test]
        public void AnotherHeadIsDifferentAlsoWhereOnlyAPartOfItIs()
        {
            var turned = Compared(First, First with { Changed = 1 })!;
            turned.Average.Should().BeLessThan(0.6);
            turned.Different.Should().BeTrue();

            var beak = Compared(First, First with { Changed = 0.2 })!;
            beak.Average.Should().BeGreaterThan(HeadLikeness.AlikeFrom);
            beak.LeastAlikeTenth.Should().BeLessThan(HeadLikeness.LeastAlikeTenthFrom);
            beak.Different.Should().BeTrue();
        }

        // The body isn't compared, only used to lay the photos on each other
        [Test]
        public void AnotherPlaceThanTheHeadDoesntCount()
        {
            var patches = PatchesOf(First with { HeadClear = false });
            HeadComparison.Compared(patches, patches).Should().BeNull("there's no clear head in either");
            // The first's clear head is compared at the same place of the other, where the model saw none
            Compared(First, First with { Changed = 1, HeadClear = false })!.Different.Should().BeTrue();
            Compared(First with { Changed = 1, HeadClear = false }, First)!.Different.Should().BeTrue();
            Compared(First, First with { HeadClear = false })!.Different.Should().BeFalse();
        }

        // Nothing of the other's is alike, or there's no patch to compare, as the animal is only a few patches large
        [Test]
        public void PhotosThatCantBeLaidOnEachOtherAreNotCompared()
        {
            var nothing = new AnimalPatches(Square, Enumerable.Repeat(background, Across * Across).SelectMany(patch => patch).ToArray(), new bool[Across * Across], 1480, 1280, 10, true);
            HeadComparison.Compared(PatchesOf(First), nothing).Should().BeNull();
            HeadComparison.LaidOn(nothing, PatchesOf(First)).Should().BeNull();
            // More than twice as large, which isn't the same animal at the same time
            HeadComparison.LaidOn(PatchesOf(First with { Size = 150 }), PatchesOf(First with { Size = 400 })).Should().BeNull();
        }

        // The patch a place is in and those around it, at the square's corner without those outside it
        [Test]
        public void APlaceHasThePatchItsInAndThoseAroundIt()
        {
            var patches = PatchesOf(First);

            patches.AroundOf(patches.X(5 * Across + 7), patches.Y(5 * Across + 7)).Should().Equal(4 * Across + 6, 4 * Across + 7, 4 * Across + 8, 5 * Across + 6, 5 * Across + 7, 5 * Across + 8, 6 * Across + 6, 6 * Across + 7, 6 * Across + 8);
            patches.AroundOf(Square.X + 19, Square.Y + 1).Should().Equal(0, 1, Across, Across + 1);
            patches.AroundOf(Square.X - 100, Square.Y).Should().BeEmpty();
        }

        [TestCase(0.87, 0.80, false)]
        [TestCase(0.869, 0.95, true)]
        [TestCase(0.95, 0.799, true)]
        [TestCase(null, null, false)]
        public void AHeadIsDifferentUnderEitherLimit(double? average, double? leastAlikeTenth, bool different)
        {
            new HeadLikeness(1, 2, average, leastAlikeTenth).Different.Should().Be(different);
        }

        [TestCase(2)]
        [TestCase(7)]
        public void EveryPairOfMatchesHasItsNumber(int count)
        {
            var pairs = Enumerable.Range(0, count * (count - 1) / 2).Select(number => HeadComparison.PairAt(number, count)).ToList();

            pairs.Should().OnlyHaveUniqueItems().And.OnlyContain(pair => pair.One >= 0 && pair.One < pair.Another && pair.Another < count);
        }

        // The animal's, the head's and those touching them, a byte a number
        [Test]
        public void OnlyTheAnimalsPatchesAreHeld()
        {
            var animal = new bool[Across * Across];
            animal[20 * Across + 20] = true;
            var patches = new AnimalPatches(Square, Enumerable.Repeat(1f, Across * Across * AiModel.NumbersOfAPatch).ToArray(), animal, 1000 + 40 * 20 + 10, 800 + 5 * 20 + 10, 0, true);

            // A head smaller than two patches counts as that: its middle, the four beside it and the four at its corners; the
            // animal's own patches are the one given and the head's middle with the four beside it
            patches.Head.Should().HaveCount(9);
            patches.Animal.Should().HaveCount(6);
            patches.Bytes.Should().Be((9 + 25) * AiModel.NumbersOfAPatch);
        }
    }
}
