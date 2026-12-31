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
    // best spot apart from the first, if it scores nearly as well: the other eye, or another part of a large one. Other animals are
    // seen as other pieces of the first look, or by another clear head in the square, where two animals touch.
    internal sealed record AnimalHead(int X, int Y, double Score, int Size, int BodySize, EyeSpot Eye, EyeSpot? SecondEye, bool OthersSeen)
    {
        // The score a head has to have to count, Python's, until the tuning tool's rounds set it
        internal const double ClearScore = 2.5;

        // The score of a spot that looks much like an eye. Under it there's mostly no eye to see, as of an animal asleep, and its outline is that
        // of something else. A first value, too few of them were seen to set it well.
        internal const double EyeToSee = 1;

        // How far from the head's place its eye can be, across and down: in its own sizes, as beyond that it was another animal's or no eye at
        // all in the user's answers, and in pixels, as the close look isn't larger
        private const double EyeReachInHeads = 1.2;
        internal const double EyeReach = 200;

        // Python's numbers, which the tuning tool's rounds may change
        private const double AnimalShare = 0.15;
        private const double HeadPart = 0.4;
        private const double LeastJoined = 0.3;
        private const double RefinedWithin = 45;
        private const double RefinedScores = 1.5;
        private const double EyesApart = 70;
        private const double SecondWithin = 1;
        private const double SecondLeast = 0.5;

        private const int PatchesAcross = AiModelSession.SquareSize / AiModel.PatchSize;
        private const int ClosePatchesAcross = AiModelSession.CloseSize / AiModel.PatchSize;

        // The close look's scores as an eye, for the outline of the eye
        public double[] EyeScores { get; private init; } = [];

        // The eye is looked for around an unclear head too, so its measures are there when the limit changes
        internal static AnimalHead Of(AiModelSession model, Image<Rgb24> upright, AnimalOutline outline)
        {
            ArgumentNullException.ThrowIfNull(model);
            ArgumentNullException.ThrowIfNull(upright);
            ArgumentNullException.ThrowIfNull(outline);
            var scores = model.HeadScoresOf(outline.SquarePatches);
            var (x, y, score, size) = HeadOf(scores, outline.Cells, outline.Square, outline.Picture.Width, outline.Picture.Height);
            var (eye, secondEye, eyeScores) = EyesAt(model, upright, x, y, size);
            var othersSeen = outline.Others.Count > 0 || OtherHeadsOf(model, outline, scores, x, y, size).Any();
            return new AnimalHead(x, y, score, size, outline.BodySize, eye, secondEye, othersSeen) { EyeScores = eyeScores };
        }

        // The other clear heads in the outline's square than the one at the place, by the square's head scores
        internal static IEnumerable<HeadFound> OtherHeadsOf(AiModelSession model, AnimalOutline outline, double[] scores, int x, int y, int size) =>
            AnimalSearch.HeadsOf(scores, model.OutlineScoresOf(outline.SquarePatches), outline.Square, outline.Picture.Width, outline.Picture.Height)
                .Where(head => !AnimalSearch.TheSame(head, x, y, size, outline.Picture.Width, outline.Picture.Height));

        // The head alone, without looking for its eye
        internal static (int X, int Y, double Score, int Size) HeadOf(AiModelSession model, AnimalOutline outline)
        {
            ArgumentNullException.ThrowIfNull(model);
            ArgumentNullException.ThrowIfNull(outline);
            return HeadOf(model.HeadScoresOf(outline.SquarePatches), outline.Cells, outline.Square, outline.Picture.Width, outline.Picture.Height);
        }

        // Of a head at the place, in the upright picture looked at closely there
        internal static (EyeSpot Eye, EyeSpot? Second, double[] Scores) EyesAt(AiModelSession model, Image<Rgb24> upright, int headX, int headY, int headSize)
        {
            var scores = model.EyeScoresOf(model.LookClosely(upright, headX, headY));
            var (eye, second) = EyesOf(scores, headX, headY, headSize);
            return (eye, second, scores);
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
            var patch = (double)square.Width / PatchesAcross;
            return ((int)Math.Round(square.X + (best % PatchesAcross + 0.5) * patch), (int)Math.Round(square.Y + (best / PatchesAcross + 0.5) * patch), scores[best],
                (int)Math.Round(Math.Sqrt(PatchesOfTheHead(scores, best, at => allowed[at]).Count) * patch));
        }

        internal static HashSet<int> PatchesOfTheHead(double[] scores, int best, Func<int, bool> allowed) => PatchesJoinedTo(best, scores, HeadPart, PatchesAcross, allowed);

        // What a patch has to score more than, to be joined to one with that score
        internal static double LeastJoinedTo(double best, double part) => Math.Max(part * best, LeastJoined);

        // The best patch and those joined to it, across or down, that score a part of its score
        internal static HashSet<int> PatchesJoinedTo(int best, double[] scores, double part, int across, Func<int, bool> allowed)
        {
            var least = LeastJoinedTo(scores[best], part);
            var joined = new HashSet<int> { best };
            var waiting = new Stack<int>([best]);
            while (waiting.Count > 0)
                foreach (var next in NeighboursOf(waiting.Pop(), across))
                    if (allowed(next) && scores[next] > least && joined.Add(next)) waiting.Push(next);
            return joined;
        }

        // The best patch of the close look near its middle, its place refined by its neighbours scoring nearly as well, and the
        // second one by its patch's centre
        internal static (EyeSpot Eye, EyeSpot? Second) EyesOf(double[] scores, int headX, int headY, int headSize)
        {
            double Apart(int one, int other) => Math.Sqrt(Math.Pow(Across(one) - Across(other), 2) + Math.Pow(Down(one) - Down(other), 2));

            var reach = EyeReachOf(headSize);
            var near = NearTheMiddle(scores.Length, reach).ToList();
            var best = BestEyeOf(scores, reach);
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

        internal static double EyeReachOf(int headSize) => Math.Min(EyeReach, EyeReachInHeads * headSize);

        // Of the close look within the reach of its middle
        internal static int BestEyeOf(double[] scores, double reach) => NearTheMiddle(scores.Length, reach).MaxBy(at => scores[at]);

        private static IEnumerable<int> NearTheMiddle(int patches, double reach) => Enumerable.Range(0, patches).Where(at => Math.Max(Math.Abs(Across(at)), Math.Abs(Down(at))) <= reach);

        // From the close look's middle to a patch's
        private static double Across(int at) => Offset(at % ClosePatchesAcross);

        private static double Down(int at) => Offset(at / ClosePatchesAcross);

        private static double Offset(int patch) => (patch + 0.5) * AiModel.PatchSize - AiModelSession.CloseSize / 2.0;

        // The patches with a share of the outline, and the ones touching them across or down
        private static bool[] BesideOrOn(bool[] outline)
        {
            var pixels = new int[PatchesAcross * PatchesAcross];
            for (var y = 0; y < AiModelSession.SquareSize; y++)
                for (var x = 0; x < AiModelSession.SquareSize; x++)
                    if (outline[y / AnimalOutline.CellSize * AnimalOutline.CellsAcross + x / AnimalOutline.CellSize]) pixels[y / AiModel.PatchSize * PatchesAcross + x / AiModel.PatchSize]++;
            var on = pixels.Select(count => count > AnimalShare * AiModel.PatchSize * AiModel.PatchSize).ToArray();
            return on.Select((animal, at) => animal || NeighboursOf(at, PatchesAcross).Any(next => on[next])).ToArray();
        }

        private static IEnumerable<int> NeighboursOf(int at, int across)
        {
            if (at >= across) yield return at - across;
            if (at < across * (across - 1)) yield return at + across;
            if (at % across > 0) yield return at - 1;
            if (at % across < across - 1) yield return at + 1;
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
