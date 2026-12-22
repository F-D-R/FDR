using System;
using System.Collections.Generic;
using System.Linq;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace FDR.Tools.Library
{
    // A spot that looks like an eye, by its centre in the upright picture's pixels, and the eye part's score of it
    internal readonly record struct EyeSpot(double X, double Y, double Score);

    // The head of the animal the camera focused on and its eye (see docs/analysis.md, the model, M5), found as Python found them: the
    // outline's square scored for the head, then the pixels around the head looked at closely for the eye. The places are in the
    // upright picture's pixels; the sizes are the square roots of the areas, a body size of 0 unknown. The second eye is the next
    // best spot apart from the first, if it scores nearly as well: the other eye, or another part of a large one.
    internal sealed record AnimalHead(int X, int Y, double Score, int Size, int BodySize, EyeSpot Eye, EyeSpot? SecondEye)
    {
        // The score a head has to have to count, Python's, until the tuning tool's rounds set it
        internal const double ClearScore = 2.5;

        // Python's numbers, which the tuning tool's rounds may change
        private const double AnimalShare = 0.15;
        private const double HeadPart = 0.4;
        private const double HeadLeast = 0.3;
        private const double EyeReach = 200;
        private const double RefinedWithin = 45;
        private const double RefinedScores = 1.5;
        private const double EyesApart = 70;
        private const double SecondWithin = 1;
        private const double SecondLeast = 0.5;

        private const int PatchesAcross = AiModelSession.SquareSize / AiModel.PatchSize;
        private const int ClosePatchesAcross = AiModelSession.CloseSize / AiModel.PatchSize;

        // Null without an AF place. The eye is looked for around an unclear head too, so its measures are there when the limit
        // changes.
        internal static AnimalHead? Find(AiModelSession model, Image<Rgb24> upright, AutofocusPlace? place, RotateMode turn)
        {
            var outline = AnimalOutline.Find(model, upright, place, turn);
            if (outline == null) return null;
            var (x, y, score, size) = HeadOf(model.HeadScoresOf(outline.SquarePatches), outline.Cells, outline.Square, upright.Width, upright.Height);
            var (eye, secondEye) = EyesOf(model.EyeScoresOf(model.LookClosely(upright, x, y)), x, y);
            return new AnimalHead(x, y, score, size, outline.BodySize, eye, secondEye);
        }

        // The best patch on the outline or right beside it; if none there is clear, of the whole square within the photo, as the
        // outline may have missed the head. Its size is that of the patches joined to it that score a part of its score.
        internal static (int X, int Y, double Score, int Size) HeadOf(double[] scores, bool[] outline, Rectangle square, int width, int height)
        {
            var allowed = BesideOrOn(outline);
            var best = BestOf(scores, allowed);
            if (best < 0 || scores[best] < ClearScore)
            {
                allowed = AnimalOutline.InsideOf(square, width, height, AiModel.PatchSize);
                best = BestOf(scores, allowed);
            }
            var least = Math.Max(HeadPart * scores[best], HeadLeast);
            var head = new HashSet<int> { best };
            var waiting = new Stack<int>([best]);
            while (waiting.Count > 0)
                foreach (var next in NeighboursOf(waiting.Pop()))
                    if (allowed[next] && scores[next] > least && head.Add(next)) waiting.Push(next);
            var patch = (double)square.Width / PatchesAcross;
            return ((int)Math.Round(square.X + (best % PatchesAcross + 0.5) * patch), (int)Math.Round(square.Y + (best / PatchesAcross + 0.5) * patch), scores[best],
                (int)Math.Round(Math.Sqrt(head.Count) * patch));
        }

        // The best patch of the close look near its middle, its place refined by its neighbours scoring nearly as well, and the
        // second one by its patch's centre
        internal static (EyeSpot Eye, EyeSpot? Second) EyesOf(double[] scores, int headX, int headY)
        {
            double Offset(int patch) => (patch + 0.5) * AiModel.PatchSize - AiModelSession.CloseSize / 2.0;
            double Across(int at) => Offset(at % ClosePatchesAcross);
            double Down(int at) => Offset(at / ClosePatchesAcross);
            double Apart(int one, int other) => Math.Sqrt(Math.Pow(Across(one) - Across(other), 2) + Math.Pow(Down(one) - Down(other), 2));

            var near = Enumerable.Range(0, scores.Length).Where(at => Math.Max(Math.Abs(Across(at)), Math.Abs(Down(at))) <= EyeReach).ToList();
            var best = near.MaxBy(at => scores[at]);
            double weights = 0, x = 0, y = 0;
            foreach (var at in near.Where(at => Apart(at, best) < RefinedWithin))
            {
                var weight = Math.Max(scores[at] - scores[best] + RefinedScores, 0);
                weights += weight;
                x += weight * Across(at);
                y += weight * Down(at);
            }
            var apart = near.Where(at => Apart(at, best) >= EyesApart && scores[at] >= scores[best] - SecondWithin && scores[at] >= SecondLeast).ToList();
            EyeSpot? second = null;
            if (apart.Count > 0)
            {
                var at = apart.MaxBy(at => scores[at]);
                second = new EyeSpot(headX + Across(at), headY + Down(at), scores[at]);
            }
            return (new EyeSpot(headX + x / weights, headY + y / weights, scores[best]), second);
        }

        // The patches with a share of the outline, and the ones touching them across or down
        private static bool[] BesideOrOn(bool[] outline)
        {
            var pixels = new int[PatchesAcross * PatchesAcross];
            for (var y = 0; y < AiModelSession.SquareSize; y++)
                for (var x = 0; x < AiModelSession.SquareSize; x++)
                    if (outline[y / AnimalOutline.CellSize * AnimalOutline.CellsAcross + x / AnimalOutline.CellSize]) pixels[y / AiModel.PatchSize * PatchesAcross + x / AiModel.PatchSize]++;
            var on = pixels.Select(count => count > AnimalShare * AiModel.PatchSize * AiModel.PatchSize).ToArray();
            return on.Select((animal, at) => animal || NeighboursOf(at).Any(next => on[next])).ToArray();
        }

        private static IEnumerable<int> NeighboursOf(int at)
        {
            if (at >= PatchesAcross) yield return at - PatchesAcross;
            if (at < PatchesAcross * (PatchesAcross - 1)) yield return at + PatchesAcross;
            if (at % PatchesAcross > 0) yield return at - 1;
            if (at % PatchesAcross < PatchesAcross - 1) yield return at + 1;
        }

        // The first of the largest among the allowed, -1 with none
        private static int BestOf(double[] scores, bool[] allowed)
        {
            var best = -1;
            for (var at = 0; at < scores.Length; at++)
                if (allowed[at] && (best < 0 || scores[at] > scores[best])) best = at;
            return best;
        }
    }
}
