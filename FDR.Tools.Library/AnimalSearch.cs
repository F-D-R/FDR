using System;
using System.Collections.Generic;
using System.Linq;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace FDR.Tools.Library
{
    // A head the search of the whole picture found: its middle in the upright picture's pixels, the head part's score of it, the
    // square roots of the head's and its animal's areas, and whether it's on another animal than the one the camera focused on
    internal sealed record HeadFound(double X, double Y, double Score, int Size, int BodySize, bool OnAnotherAnimal);

    // The heads in the whole picture (see docs/analysis.md, the model, M7), found as Python found them: six overlapping squares of it
    // looked at closer, in each every clear head on an animal, a head seen in several squares once, the best eight kept.
    internal static class AnimalSearch
    {
        // The score something has to have as an eye for a head the search found to count: of several heads the sharpest decides, so
        // one that isn't a head would easily do it
        internal const double ClearEye = 1.5;

        // Python's numbers, which the tuning tool's rounds may change
        private const double SquareShare = 0.4;
        private const double LeastShareOfTheShorterSide = 0.55;
        private const double ApartInThePicture = 0.03;
        private const double ApartInHeads = 1;
        private const int MostHeads = 8;

        private const int PatchesAcross = AiModelSession.SquareSize / AiModel.PatchSize;

        // Without the clear head already found on the animal the camera focused on, as that one was looked at closer; the others are
        // other animals' then, also where they touch it. With no clear head found on it, one there is its own, seen clearer.
        internal static List<HeadFound> Find(AiModelSession model, Image<Rgb24> upright, AnimalOutline focused, AnimalHead? clearHead)
        {
            ArgumentNullException.ThrowIfNull(model);
            ArgumentNullException.ThrowIfNull(upright);
            ArgumentNullException.ThrowIfNull(focused);
            var heads = new List<HeadFound>();
            foreach (var square in SquaresOf(upright.Width, upright.Height))
            {
                var patches = model.Look(upright, square);
                heads.AddRange(HeadsOf(model.HeadScoresOf(patches), model.OutlineScoresOf(patches), square, upright.Width, upright.Height));
            }
            if (clearHead != null) heads.RemoveAll(head => TheSame(head, clearHead.X, clearHead.Y, clearHead.Size, upright.Width, upright.Height));
            return Merged(heads, upright.Width, upright.Height)
                .Select(head => clearHead == null && focused.HasOnIt(head.X / upright.Width, head.Y / upright.Height) ? head with { BodySize = focused.BodySize } : head with { OnAnotherAnimal = true }).ToList();
        }

        // Three along the picture's longer side and two along the shorter, each overlapping the next
        internal static List<Rectangle> SquaresOf(int width, int height)
        {
            int longer = Math.Max(width, height), shorter = Math.Min(width, height);
            var side = (int)Math.Round(Math.Max(SquareShare * longer, LeastShareOfTheShorterSide * shorter));
            var squares = new List<Rectangle>();
            foreach (var across in new[] { 0, 1 })
                foreach (var along in new[] { 0, 0.5, 1 })
                {
                    int far = (int)Math.Round(along * (longer - side)), near = across * (shorter - side);
                    squares.Add(width > height ? new Rectangle(far, near, side, side) : new Rectangle(near, far, side, side));
                }
            return squares;
        }

        // The clear heads of a square, the best first, on a patch of an animal or touching one. The square's outermost patches are
        // left to the square beside it, as half a head there can look like a whole one.
        internal static List<HeadFound> HeadsOf(double[] headScores, double[] outlineScores, Rectangle square, int width, int height)
        {
            var (pieces, count) = AnimalOutline.PiecesOf(outlineScores.Select(score => score > AnimalOutline.Limit).ToArray(), PatchesAcross, PatchesAcross);
            var sizes = new int[count + 1];
            foreach (var piece in pieces) sizes[piece]++;
            int PieceAt(int at) => AroundOf(at).Select(near => pieces[near]).Where(piece => piece > 0).GroupBy(piece => piece).MaxBy(piece => piece.Count())?.Key ?? 0;

            var patch = (double)square.Width / PatchesAcross;
            double X(int at) => square.X + (at % PatchesAcross + 0.5) * patch;
            double Y(int at) => square.Y + (at / PatchesAcross + 0.5) * patch;
            bool Inside(int at) => at % PatchesAcross is > 0 and < PatchesAcross - 1 && at / PatchesAcross is > 0 and < PatchesAcross - 1 && X(at) > 0 && X(at) < width && Y(at) > 0 && Y(at) < height;

            var left = Enumerable.Range(0, headScores.Length).Where(at => headScores[at] >= AnimalHead.ClearScore && Inside(at) && PieceAt(at) > 0)
                .OrderByDescending(at => headScores[at]).ToList();
            var heads = new List<HeadFound>();
            while (left.Count > 0)
            {
                var best = left[0];
                var size = (int)Math.Round(Math.Sqrt(AnimalHead.PatchesOfTheHead(headScores, best, Inside).Count) * patch);
                var head = new HeadFound(X(best), Y(best), headScores[best], size, (int)Math.Round(Math.Sqrt(sizes[PieceAt(best)]) * patch), false);
                heads.Add(head);
                left.RemoveAll(at => at == best || TheSame(head, X(at), Y(at), 0, width, height));
            }
            return heads;
        }

        // Each head once, by its best score, the best ones
        internal static List<HeadFound> Merged(IEnumerable<HeadFound> heads, int width, int height)
        {
            var kept = new List<HeadFound>();
            foreach (var head in heads.OrderByDescending(head => head.Score))
                if (!kept.Any(earlier => TheSame(earlier, head.X, head.Y, head.Size, width, height))) kept.Add(head);
            return kept.Take(MostHeads).ToList();
        }

        // Whether another place found, with its head's size, is of the same head
        internal static bool TheSame(HeadFound head, double x, double y, int size, int width, int height) =>
            Math.Sqrt(Math.Pow(head.X - x, 2) + Math.Pow(head.Y - y, 2)) <= Math.Max(ApartInThePicture * Math.Max(width, height), ApartInHeads * Math.Max(head.Size, size));

        // The patch and the ones touching it, slanting too
        private static IEnumerable<int> AroundOf(int at)
        {
            int row = at / PatchesAcross, column = at % PatchesAcross;
            for (var y = Math.Max(row - 1, 0); y <= Math.Min(row + 1, PatchesAcross - 1); y++)
                for (var x = Math.Max(column - 1, 0); x <= Math.Min(column + 1, PatchesAcross - 1); x++) yield return y * PatchesAcross + x;
        }
    }
}
