using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace FDR.Tools.Library
{
    // The part of a photo that looks like the eye to the AI model, in cells of 4 pixels, whatever shape they make: its close look's patches that look the
    // most like an eye, with their edge cut finer by the photo's colours, as the outline of the animal. Left and Top are the first column's and row's place
    // in the upright picture's pixels, and each row has a letter for each cell. An eye at the look's edge may go on beyond it.
    internal sealed record EyeArea(int Left, int Top, string[] Rows, double Score, bool ReachesTheEdge)
    {
        internal const int CellSize = AnimalOutline.CellSize;

        // Of the best one's score, for the patches it starts from. Lower, and what's around the eye counts as the eye's colours; higher, and a part of the eye
        // is missing.
        private const double PartOfTheBest = 0.6;

        // The same to tell if the look saw it whole: lower, since the patches of a large eye that isn't score less
        private const double PartToTellIfWhole = 0.4;

        // Below the limit, for what the look didn't see
        private const double NotSeen = 9;

        private const char Belongs = '#';
        private const char DoesntBelong = '.';

        private const int PatchesAcross = AiModelSession.CloseSize / AiModel.PatchSize;

        // The square whose colours are looked at has a few patches more on each side
        private const int PatchesOfTheSquare = AiModelSession.SquareSize / AiModel.PatchSize;
        private const int PatchesBefore = (PatchesOfTheSquare - PatchesAcross) / 2;

        [JsonIgnore]
        public int Width => Rows[0].Length * CellSize;

        [JsonIgnore]
        public int Height => Rows.Length * CellSize;

        [JsonIgnore]
        public int Cells => Rows.Sum(row => row.Count(cell => cell == Belongs));

        // Of a circle as large
        [JsonIgnore]
        public double Radius => CellSize * Math.Sqrt(Cells / Math.PI);

        public bool Contains(double x, double y) => IsIn((int)Math.Floor((x - Left) / CellSize), (int)Math.Floor((y - Top) / CellSize));

        // Of its nearest cell, 0 in it
        public double DistanceTo(double x, double y) => Distances()(x, y);

        // The same for many places
        public Func<double, double, double> Distances()
        {
            var edge = Enumerable.Range(0, Rows.Length).SelectMany(row => Enumerable.Range(0, Rows[row].Length).Select(column => (Column: column, Row: row)))
                .Where(at => IsIn(at.Column, at.Row) && !(IsIn(at.Column - 1, at.Row) && IsIn(at.Column + 1, at.Row) && IsIn(at.Column, at.Row - 1) && IsIn(at.Column, at.Row + 1)))
                .Select(at => (X: Left + at.Column * CellSize, Y: Top + at.Row * CellSize)).ToArray();
            return (x, y) => Contains(x, y) ? 0 : Math.Sqrt(edge.Min(cell => Squared(DistanceTo(x, cell.X)) + Squared(DistanceTo(y, cell.Y))));
        }

        private bool IsIn(int column, int row) => row >= 0 && row < Rows.Length && column >= 0 && column < Rows[row].Length && Rows[row][column] == Belongs;

        // Along a side of a cell that starts there
        private static double DistanceTo(double place, int start) => Math.Max(0, Math.Max(start - place, place - (start + CellSize)));

        private static double Squared(double value) => value * value;

        // At the head's place, by the scores of the close look there if it was looked at already. The rest of a large eye is found by one more look, with
        // the eye in its middle.
        internal static EyeArea Of(AiModelSession model, Image<Rgb24> upright, int headX, int headY, int headSize, double[]? scoresThere = null)
        {
            ArgumentNullException.ThrowIfNull(model);
            ArgumentNullException.ThrowIfNull(upright);
            double[] ScoresAt(int x, int y) => model.EyeScoresOf(model.LookClosely(upright, x, y));
            var (x, y, reach) = (headX, headY, AnimalHead.EyeReachOf(headSize));
            var scores = scoresThere ?? ScoresAt(x, y);
            if (MiddleOfALargeOne(scores, x, y, reach, upright.Size) is { } middle)
            {
                (x, y, reach) = (middle.X, middle.Y, AnimalHead.EyeReach);
                scores = ScoresAt(x, y);
            }
            using var square = AiModelSession.SquareOf(upright, SquareAt(x, y));
            return Of(scores, AnimalOutline.ColoursOf(square), x, y, reach, upright.Size);
        }

        // Null if the look saw it whole
        internal static Point? MiddleOfALargeOne(double[] scores, int x, int y, double reach, Size upright)
        {
            ArgumentNullException.ThrowIfNull(scores);
            var seen = SeenBy(PatchesOf(scores, PartToTellIfWhole, x, y, reach, upright));
            if (!ReachesTheEdgeOfTheLook(seen)) return null;
            return new Point(x + (seen.Left + seen.Right) * AiModel.PatchSize / 2 - AiModelSession.CloseSize / 2, y + (seen.Top + seen.Bottom) * AiModel.PatchSize / 2 - AiModelSession.CloseSize / 2);
        }

        // The one the colours are of, for a close look at that place
        internal static Rectangle SquareAt(int x, int y)
        {
            const int Before = AiModelSession.CloseSize / 2 + PatchesBefore * AiModel.PatchSize;
            return new Rectangle(x - Before, y - Before, AiModelSession.SquareSize, AiModelSession.SquareSize);
        }

        // By the scores of a close look at a place, and the colours of the square there
        internal static EyeArea Of(double[] scores, double[] colours, int x, int y, double reach, Size upright)
        {
            ArgumentNullException.ThrowIfNull(scores);
            ArgumentNullException.ThrowIfNull(colours);
            var patches = PatchesOf(scores, PartOfTheBest, x, y, reach, upright);
            var best = scores[AnimalHead.BestEyeOf(scores, reach)];
            var limit = AnimalHead.LeastJoinedTo(best, PartOfTheBest);
            var scoresOfTheSquare = Enumerable.Repeat(limit - NotSeen, PatchesOfTheSquare * PatchesOfTheSquare).ToArray();
            var piece = new bool[scoresOfTheSquare.Length];
            for (var patch = 0; patch < scores.Length; patch++)
            {
                var ofTheSquare = (patch / PatchesAcross + PatchesBefore) * PatchesOfTheSquare + patch % PatchesAcross + PatchesBefore;
                scoresOfTheSquare[ofTheSquare] = scores[patch];
                piece[ofTheSquare] = patches.Contains(patch);
            }
            var square = SquareAt(x, y);
            var ahead = AnimalOutline.AheadOf(piece, PatchesOfTheSquare, PatchesOfTheSquare, new Rectangle(0, 0, square.Width, square.Height), square.Width, square.Height);
            var inside = AnimalOutline.InsideOf(square, upright.Width, upright.Height);
            var cells = AnimalOutline.Cut(colours, AnimalOutline.SpreadOf(scoresOfTheSquare, limit), ahead, inside);
            // Of an eye of one or two patches the spread may leave nothing, nor of one the model sees beyond the photo's edge
            if (cells.Where((cell, at) => cell && ahead[at]).Count() < AnimalOutline.FewestCells) cells = ahead;
            return AreaOf(cells, square, Math.Round(best, 3), ReachesTheEdgeOfTheLook(SeenBy(patches)));
        }

        // An eye has no dents, so what the colours left out between its cells belongs to it too, as most of a dark pupil
        private static EyeArea AreaOf(bool[] cells, Rectangle square, double score, bool reachesTheEdge)
        {
            const int Across = AnimalOutline.CellsAcross;
            var belonging = Enumerable.Range(0, cells.Length).Where(cell => cells[cell]).Select(cell => new Point(cell % Across, cell / Across)).ToList();
            int left = belonging.Min(cell => cell.X), right = belonging.Max(cell => cell.X), top = belonging.Min(cell => cell.Y), bottom = belonging.Max(cell => cell.Y);
            var corners = CornersAround(belonging);
            bool IsBetween(int column, int row) => corners.Zip(corners.Skip(1).Append(corners[0])).All(side => TurnAt(side.First, side.Second, new Point(column, row)) >= 0);
            var rows = Enumerable.Range(top, bottom - top + 1).Select(row => string.Concat(Enumerable.Range(left, right - left + 1).Select(column => IsBetween(column, row) ? Belongs : DoesntBelong))).ToArray();
            return new EyeArea(square.X + left * CellSize, square.Y + top * CellSize, rows, score, reachesTheEdge);
        }

        // Of the smallest shape without dents that has all of them in it, one after the other around it
        private static List<Point> CornersAround(List<Point> places)
        {
            static List<Point> Side(IEnumerable<Point> places)
            {
                var corners = new List<Point>();
                foreach (var place in places)
                {
                    while (corners.Count > 1 && TurnAt(corners[^2], corners[^1], place) <= 0) corners.RemoveAt(corners.Count - 1);
                    corners.Add(place);
                }
                return corners;
            }
            var inOrder = places.OrderBy(place => place.X).ThenBy(place => place.Y).ToList();
            var (there, back) = (Side(inOrder), Side(inOrder.AsEnumerable().Reverse()));
            return [.. there.SkipLast(1), .. back.SkipLast(1)];
        }

        // Above 0 if the third one is on the inner side of the way from the first to the second, 0 if it's on the way
        private static int TurnAt(Point first, Point second, Point third) => (second.X - first.X) * (third.Y - first.Y) - (second.Y - first.Y) * (third.X - first.X);

        // The one that looks the most like an eye and those joined to it that score more than that part of its score
        private static HashSet<int> PatchesOf(double[] scores, double part, int x, int y, double reach, Size upright)
        {
            int left = x - AiModelSession.CloseSize / 2, top = y - AiModelSession.CloseSize / 2;
            bool IsInThePhoto(int patch) =>
                new Rectangle(Point.Empty, upright).Contains(left + patch % PatchesAcross * AiModel.PatchSize + AiModel.PatchSize / 2, top + patch / PatchesAcross * AiModel.PatchSize + AiModel.PatchSize / 2);
            return AnimalHead.PatchesJoinedTo(AnimalHead.BestEyeOf(scores, reach), scores, part, PatchesAcross, IsInThePhoto);
        }

        // In the look's patches
        private static Rectangle SeenBy(HashSet<int> patches) =>
            Rectangle.FromLTRB(patches.Min(patch => patch % PatchesAcross), patches.Min() / PatchesAcross, patches.Max(patch => patch % PatchesAcross) + 1, patches.Max() / PatchesAcross + 1);

        private static bool ReachesTheEdgeOfTheLook(Rectangle seen) => seen.Left == 0 || seen.Top == 0 || seen.Right == PatchesAcross || seen.Bottom == PatchesAcross;
    }
}
