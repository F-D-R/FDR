using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using Newtonsoft.Json;
using SixLabors.ImageSharp;

namespace FDR.Tools.Library
{
    // How alike the heads of two photos are, the photos by their numbers in the measurements: on average and in their least alike
    // tenth, both null if the photos couldn't be laid on each other
    internal sealed record HeadLikeness(int First, int Other, double? Average, double? LeastAlikeTenth)
    {
        // The trials' limits, until the tuning tool sets them. The average misses what only a small part of the head does, like
        // opening the beak.
        internal const double AlikeFrom = 0.87;
        internal const double LeastAlikeTenthFrom = 0.80;

        // Only a difference seen splits a pose
        [JsonIgnore]
        public bool Different => Average < AlikeFrom || LeastAlikeTenth < LeastAlikeTenthFrom;
    }

    // What the AI model saw of a photo's animals in the closer square, as two photos are compared by it (see docs/analysis.md, the
    // model, M8): the patches of the animals and of the head with those touching them, a byte a number, about 270 KB a photo. Held in
    // memory while a folder is measured, never kept. The places are in the upright picture's pixels.
    internal sealed class AnimalPatches
    {
        // Python's numbers, which the tuning tool's rounds may change
        private const double HeadReach = 0.9;
        private const double HeadOnTheAnimal = 0.6;
        private const double SmallestHeadInPatches = 2;
        private const float LikenessOfTheBackground = 0.1f;

        internal const int PatchesAcross = AiModelSession.SquareSize / AiModel.PatchSize;

        private readonly Rectangle square;
        private readonly int[] placeOf;
        private readonly sbyte[] numbers;
        private readonly float[] lengths;

        internal AnimalPatches(Rectangle square, float[] patches, bool[] animal, int headX, int headY, int headSize, bool headClear)
        {
            ArgumentNullException.ThrowIfNull(patches);
            ArgumentNullException.ThrowIfNull(animal);
            this.square = square;
            var size = Math.Max(headSize, SmallestHeadInPatches * PatchSize);
            double FromTheHead(int at) => Math.Sqrt(Math.Pow(X(at) - headX, 2) + Math.Pow(Y(at) - headY, 2));
            var all = Enumerable.Range(0, PatchesAcross * PatchesAcross);
            Animal = all.Where(at => animal[at] || FromTheHead(at) < HeadOnTheAnimal * size).ToArray();
            var head = all.Where(at => FromTheHead(at) < HeadReach * size).ToArray();
            Head = headClear ? head : [];

            var used = Animal.Concat(head).ToHashSet();
            var held = all.Where(at => Around(at % PatchesAcross, at / PatchesAcross).Any(used.Contains)).ToArray();
            placeOf = new int[PatchesAcross * PatchesAcross];
            Array.Fill(placeOf, -1);
            numbers = new sbyte[held.Length * AiModel.NumbersOfAPatch];
            lengths = new float[held.Length];
            for (var place = 0; place < held.Length; place++)
            {
                placeOf[held[place]] = place;
                var patch = patches.AsSpan(held[place] * AiModel.NumbersOfAPatch, AiModel.NumbersOfAPatch);
                float largest = 0;
                foreach (var number in patch) largest = Math.Max(largest, Math.Abs(number));
                if (largest == 0) continue;
                var rounded = numbers.AsSpan(place * AiModel.NumbersOfAPatch, AiModel.NumbersOfAPatch);
                for (var number = 0; number < patch.Length; number++) rounded[number] = (sbyte)MathF.Round(patch[number] / largest * sbyte.MaxValue);
                lengths[place] = MathF.Sqrt(Dot(rounded, rounded));
            }
        }

        // The patches of the animals in the square, and those of the head, none without a clear one
        internal int[] Animal { get; }

        internal int[] Head { get; }

        internal double PatchSize => (double)square.Width / PatchesAcross;

        internal long Bytes => numbers.Length;

        internal static AnimalPatches Of(AiModelSession model, AnimalOutline outline, int headX, int headY, double headScore, int headSize)
        {
            ArgumentNullException.ThrowIfNull(model);
            ArgumentNullException.ThrowIfNull(outline);
            var scores = model.OutlineScoresOf(outline.SquarePatches);
            // The outline's cell under a patch's middle
            static int CellAt(int patch) => (int)((patch + 0.5) * AiModel.PatchSize / AnimalOutline.CellSize);
            var animal = scores.Select((score, at) => score > AnimalOutline.Limit || outline.Cells[CellAt(at / PatchesAcross) * AnimalOutline.CellsAcross + CellAt(at % PatchesAcross)]).ToArray();
            return new AnimalPatches(outline.Square, outline.SquarePatches, animal, headX, headY, headSize, headScore >= AnimalHead.ClearScore);
        }

        // Of a photo measured in an earlier run, looked at again; null if its AF place isn't read
        internal static AnimalPatches? Of(AiModelSession model, FileInfo raw)
        {
            if (AnimalOutline.Of(model, raw) is not { } outline) return null;
            var (x, y, score, size) = AnimalHead.HeadOf(model, outline);
            return Of(model, outline, x, y, score, size);
        }

        // The middle of a patch
        internal double X(int at) => square.X + (at % PatchesAcross + 0.5) * PatchSize;

        internal double Y(int at) => square.Y + (at / PatchesAcross + 0.5) * PatchSize;

        // The patches around the one a place is in and that one, those outside the square left out
        internal IEnumerable<int> AroundOf(double x, double y) =>
            Around((int)Math.Round((x - square.X) / PatchSize - 0.5), (int)Math.Round((y - square.Y) / PatchSize - 0.5));

        private static IEnumerable<int> Around(int column, int row)
        {
            for (var y = Math.Max(row - 1, 0); y <= Math.Min(row + 1, PatchesAcross - 1); y++)
                for (var x = Math.Max(column - 1, 0); x <= Math.Min(column + 1, PatchesAcross - 1); x++) yield return y * PatchesAcross + x;
        }

        // How alike a patch is to one of another photo, 1 if they're the same; what isn't held is the background's
        internal float LikenessTo(int at, AnimalPatches other, int otherAt)
        {
            int place = placeOf[at], otherPlace = other.placeOf[otherAt];
            if (place < 0 || otherPlace < 0 || lengths[place] == 0 || other.lengths[otherPlace] == 0) return LikenessOfTheBackground;
            return Dot(numbers.AsSpan(place * AiModel.NumbersOfAPatch, AiModel.NumbersOfAPatch), other.numbers.AsSpan(otherPlace * AiModel.NumbersOfAPatch, AiModel.NumbersOfAPatch))
                / (lengths[place] * other.lengths[otherPlace]);
        }

        // In whole numbers, which takes a quarter of the time: two products of bytes fit in 16 bits, as the smallest is -127
        private static int Dot(ReadOnlySpan<sbyte> first, ReadOnlySpan<sbyte> other)
        {
            var vectors = MemoryMarshal.Cast<sbyte, Vector<sbyte>>(first);
            var otherVectors = MemoryMarshal.Cast<sbyte, Vector<sbyte>>(other);
            var sum = Vector<int>.Zero;
            for (var at = 0; at < vectors.Length; at++)
            {
                Vector.Widen(vectors[at], out var low, out var high);
                Vector.Widen(otherVectors[at], out var otherLow, out var otherHigh);
                Vector.Widen(low * otherLow + high * otherHigh, out var lowSum, out var highSum);
                sum += lowSum + highSum;
            }
            var total = Vector.Sum(sum);
            for (var at = vectors.Length * Vector<sbyte>.Count; at < first.Length; at++) total += first[at] * other[at];
            return total;
        }
    }

    // Two photos laid on each other by their animals' patches, and their heads compared at the same place, as in the trials
    internal static class HeadComparison
    {
        // Raised when the comparison changes, so the photos are compared again
        internal const int Version = 1;

        // Python's numbers, which the tuning tool's rounds may change
        private const double LeastAlikeToMatch = 0.5;
        private const int FewestMatches = 8;
        private const int FewestFitting = 6;
        private const int Tries = 400;
        private const double FitsWithinPatches = 1.2;
        private const double SmallestScale = 0.5;
        private const double LargestScale = 2;
        private const int FewestCompared = 4;

        // The heads slide this much of a patch around the place the photos were laid at, to where they're the most alike: without
        // that, a head laid a patch aside looked turned (see docs/analysis.md)
        private static readonly double[] slides = [-0.5, 0, 0.5];

        // Null if the photos can't be laid on each other or their heads aren't in both squares
        internal static (double Average, double LeastAlikeTenth)? Compared(AnimalPatches first, AnimalPatches other)
        {
            ArgumentNullException.ThrowIfNull(first);
            ArgumentNullException.ThrowIfNull(other);
            if (LaidOn(first, other) is not { } laid) return null;
            double[]? best = null;
            foreach (var down in slides)
                foreach (var across in slides)
                {
                    double shiftAcross = laid.Across + across * other.PatchSize, shiftDown = laid.Down + down * other.PatchSize;
                    var likenesses = first.Head.Select(at => At(first, at, other, first.X(at) * laid.Scale + shiftAcross, first.Y(at) * laid.Scale + shiftDown))
                        .Concat(other.Head.Select(at => At(other, at, first, (other.X(at) - shiftAcross) / laid.Scale, (other.Y(at) - shiftDown) / laid.Scale)))
                        .OfType<float>().Select(likeness => (double)likeness).Order().ToArray();
                    if (likenesses.Length >= FewestCompared && (best == null || likenesses.Average() > best.Average())) best = likenesses;
                }
            return best == null ? null : (Math.Round(best.Average(), 3), Math.Round(Measuring.Percentile(best, 0.1), 3));
        }

        // How a place in the first photo comes to the same one in the other: the scale and the shift most of the matching patches
        // agree on, those each the other's most alike one. No turning, as the camera is held the same way.
        internal static (double Scale, double Across, double Down)? LaidOn(AnimalPatches first, AnimalPatches other)
        {
            ArgumentNullException.ThrowIfNull(first);
            ArgumentNullException.ThrowIfNull(other);
            var matches = Matches(first, other);
            if (matches.Count < FewestMatches) return null;
            var within = FitsWithinPatches * (first.PatchSize + other.PatchSize) / 2;
            var (most, bestTry) = (0, (Scale: 0.0, Across: 0.0, Down: 0.0));
            // The pairs of matches tried are spread evenly over all of them, not drawn at random, so the same photos always compare
            // the same
            long pairs = (long)matches.Count * (matches.Count - 1) / 2, tries = Math.Min(Tries, pairs);
            for (var number = 0; number < tries; number++)
            {
                var (one, another) = PairAt(number * pairs / tries, matches.Count);
                var laid = Fitted([matches[one], matches[another]]);
                if (laid.Scale is <= SmallestScale or >= LargestScale) continue;
                var agreeing = 0;
                foreach (var match in matches)
                    if (Agrees(match, laid)) agreeing++;
                if (agreeing > most) (most, bestTry) = (agreeing, laid);
            }
            if (most < FewestFitting) return null;
            return Fitted(matches.Where(match => Agrees(match, bestTry)).ToList());

            bool Agrees((double X, double Y, double OtherX, double OtherY) match, (double Scale, double Across, double Down) laid)
            {
                double across = laid.Scale * match.X + laid.Across - match.OtherX, down = laid.Scale * match.Y + laid.Down - match.OtherY;
                return across * across + down * down < within * within;
            }
        }

        // The pair of a number among all pairs of a count: the first with each after it, then the second with each after it
        internal static (int One, int Another) PairAt(long number, int count)
        {
            var one = 0;
            for (; number >= count - 1 - one; one++) number -= count - 1 - one;
            return (one, one + 1 + (int)number);
        }

        // The scale and the shift with the smallest squares of what's left
        private static (double Scale, double Across, double Down) Fitted(IReadOnlyList<(double X, double Y, double OtherX, double OtherY)> matches)
        {
            double x = matches.Average(match => match.X), y = matches.Average(match => match.Y), otherX = matches.Average(match => match.OtherX), otherY = matches.Average(match => match.OtherY);
            var together = matches.Sum(match => (match.X - x) * (match.OtherX - otherX) + (match.Y - y) * (match.OtherY - otherY));
            var alone = matches.Sum(match => Math.Pow(match.X - x, 2) + Math.Pow(match.Y - y, 2));
            var scale = alone > 0 ? together / alone : 0;
            return (scale, otherX - scale * x, otherY - scale * y);
        }

        private static List<(double X, double Y, double OtherX, double OtherY)> Matches(AnimalPatches first, AnimalPatches other)
        {
            var bestOfFirst = new (float Likeness, int At)[first.Animal.Length];
            var bestOfOther = new (float Likeness, int At)[other.Animal.Length];
            Array.Fill(bestOfFirst, (float.NegativeInfinity, -1));
            Array.Fill(bestOfOther, (float.NegativeInfinity, -1));
            for (var at = 0; at < first.Animal.Length; at++)
                for (var otherAt = 0; otherAt < other.Animal.Length; otherAt++)
                {
                    var likeness = first.LikenessTo(first.Animal[at], other, other.Animal[otherAt]);
                    if (likeness > bestOfFirst[at].Likeness) bestOfFirst[at] = (likeness, otherAt);
                    if (likeness > bestOfOther[otherAt].Likeness) bestOfOther[otherAt] = (likeness, at);
                }
            return Enumerable.Range(0, first.Animal.Length).Where(at => bestOfFirst[at].Likeness > LeastAlikeToMatch && bestOfOther[bestOfFirst[at].At].At == at)
                .Select(at => (first.X(first.Animal[at]), first.Y(first.Animal[at]), other.X(other.Animal[bestOfFirst[at].At]), other.Y(other.Animal[bestOfFirst[at].At]))).ToList();
        }

        // The likeness of a patch to the most alike one at the place in the other photo or right beside it, as the grids lie
        // differently; null where the other's square doesn't reach
        private static float? At(AnimalPatches first, int at, AnimalPatches other, double x, double y)
        {
            float? best = null;
            foreach (var otherAt in other.AroundOf(x, y))
            {
                var likeness = first.LikenessTo(at, other, otherAt);
                if (best == null || likeness > best) best = likeness;
            }
            return best;
        }
    }
}
