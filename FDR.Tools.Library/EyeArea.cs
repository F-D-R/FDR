using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace FDR.Tools.Library
{
    // The part of a photo that looks like the eye to the AI model, in blocks, its close look's patches: the one that looks the most like an eye and those
    // joined to it, across or down, that look nearly as much like one, whatever shape they make. Left and Top are its first column's and row's place in
    // the upright picture's pixels, and each row has a letter for each block. An area at the look's edge may go on beyond it.
    internal sealed record EyeArea(int Left, int Top, string[] Rows, double Score, bool ReachesTheEdge)
    {
        internal const int BlockSize = AiModel.PatchSize;

        // Of the best one's score. Lower, and it goes on along the beak; higher, and the rim of a large eye is missing.
        private const double PartOfTheBest = 0.4;

        private const char Belongs = '#';
        private const char DoesntBelong = '.';

        private const int BlocksAcross = AiModelSession.CloseSize / BlockSize;

        [JsonIgnore]
        public int Width => Rows[0].Length * BlockSize;

        [JsonIgnore]
        public int Height => Rows.Length * BlockSize;

        [JsonIgnore]
        public int Blocks => Rows.Sum(row => row.Count(block => block == Belongs));

        public bool Contains(double x, double y)
        {
            int column = (int)Math.Floor((x - Left) / BlockSize), row = (int)Math.Floor((y - Top) / BlockSize);
            return row >= 0 && row < Rows.Length && column >= 0 && column < Rows[row].Length && Rows[row][column] == Belongs;
        }

        // Of its nearest block, 0 in it
        public double DistanceTo(double x, double y) =>
            Rows.SelectMany((blocks, row) => blocks.Select((block, column) => (block, Column: column, Row: row))).Where(at => at.block == Belongs).Min(at => Math.Sqrt(
                Math.Pow(DistanceTo(x, Left + at.Column * BlockSize), 2) + Math.Pow(DistanceTo(y, Top + at.Row * BlockSize), 2)));

        // Along a side of a block that starts there
        private static double DistanceTo(double place, int start) => Math.Max(0, Math.Max(start - place, place - (start + BlockSize)));

        // At the head's place. The rest of a large eye is found by one more look, with the eye in its middle.
        internal static EyeArea Of(AiModelSession model, Image<Rgb24> upright, int headX, int headY)
        {
            ArgumentNullException.ThrowIfNull(model);
            ArgumentNullException.ThrowIfNull(upright);
            EyeArea At(int x, int y) => Of(model.EyeScoresOf(model.LookClosely(upright, x, y)), x, y, upright.Size);
            var area = At(headX, headY);
            return area.ReachesTheEdge ? At(area.Left + area.Width / 2, area.Top + area.Height / 2) : area;
        }

        // By the scores of a close look at a place
        internal static EyeArea Of(double[] scores, int x, int y, Size upright)
        {
            ArgumentNullException.ThrowIfNull(scores);
            int left = x - AiModelSession.CloseSize / 2, top = y - AiModelSession.CloseSize / 2;
            bool IsInThePhoto(int block) => new Rectangle(Point.Empty, upright).Contains(left + block % BlocksAcross * BlockSize + BlockSize / 2, top + block / BlocksAcross * BlockSize + BlockSize / 2);
            var best = AnimalHead.BestEyeOf(scores);
            var blocks = AnimalHead.PatchesJoinedTo(best, scores, PartOfTheBest, BlocksAcross, IsInThePhoto);
            int firstColumn = blocks.Min(block => block % BlocksAcross), lastColumn = blocks.Max(block => block % BlocksAcross), firstRow = blocks.Min() / BlocksAcross, lastRow = blocks.Max() / BlocksAcross;
            var rows = Enumerable.Range(firstRow, lastRow - firstRow + 1)
                .Select(row => string.Concat(Enumerable.Range(firstColumn, lastColumn - firstColumn + 1).Select(column => blocks.Contains(row * BlocksAcross + column) ? Belongs : DoesntBelong))).ToArray();
            return new EyeArea(left + firstColumn * BlockSize, top + firstRow * BlockSize, rows, Math.Round(scores[best], 3),
                firstColumn == 0 || firstRow == 0 || lastColumn == BlocksAcross - 1 || lastRow == BlocksAcross - 1);
        }
    }
}
