using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace FDR.Tools.Library
{
    // A box the camera focused on, by its centre and its size, in parts of the upright picture's width and height
    internal readonly record struct OutlineSeed(double CentreX, double CentreY, double Width, double Height);

    // A few colour groups, as the colour cut weighs a cell's colour by them: each its centre, its spread and its share
    internal sealed record ColourGroups(double[] Centres, double[] Spreads, double[] Shares);

    // The outline of the animal the camera focused on (see docs/analysis.md, the model, M4), found as Python's improved outline
    // found it: the whole frame's patches scored animal or background, the piece under the camera's AF place, a
    // square around it looked at closer, there the edge cut finer by colour in cells of 4 pixels, holes filled.
    public sealed class AnimalOutline
    {
        // The square's cells, 168 x 168
        internal const int CellSize = 4;
        internal const int CellsAcross = AiModelSession.SquareSize / CellSize;

        // Python's numbers, which the tuning tool's outline rounds may change
        internal const double Limit = 0.1;
        private const double SquareAroundPiece = 1.35;
        private const int SmallestSquare = 900;
        private const int ScoreSpread = 7;
        private const int NearCells = (int)(2.5 * AiModel.PatchSize / CellSize);
        private const int Rounds = 3;
        private const int GroupsInside = 5;
        private const int GroupsAround = 6;
        private const double ScoreWeight = 3;
        internal const int FewestCells = 8;

        // A smaller piece of the first look is hardly an animal: none of them had a head in the photos tried
        private const int FewestPatchesOfAnother = 3;

        private AnimalOutline(Rectangle square, float[] squarePatches, IReadOnlyList<OutlineSeed> seeds, bool[] framePiece, IReadOnlyList<Rectangle> others, int frameColumns, int frameRows, bool[] cells, Size picture)
        {
            Square = square;
            SquarePatches = squarePatches;
            Seeds = seeds;
            FramePiece = framePiece;
            Others = others;
            FrameColumns = frameColumns;
            FrameRows = frameRows;
            Cells = cells;
            Picture = picture;
            BodySize = (int)Math.Round(Math.Sqrt((double)cells.Count(cell => cell) / cells.Length) * square.Width);
        }

        // The closer square in the upright picture's pixels
        public Rectangle Square { get; }

        // The closer look's patches, as AiModelSession.Look gives them, which the head finder reads too
        public float[] SquarePatches { get; }

        internal IReadOnlyList<OutlineSeed> Seeds { get; }

        // The first look's piece, row after row of the frame's patches
        public bool[] FramePiece { get; }

        // The boxes of the first look's other pieces, which may be other animals, in its patches
        internal IReadOnlyList<Rectangle> Others { get; }

        public int FrameColumns { get; }

        public int FrameRows { get; }

        // The outline in the square, row after row of its cells
        public bool[] Cells { get; }

        // The upright picture's size
        internal Size Picture { get; }

        // The square root of the outline's area in the photo's pixels
        public int BodySize { get; }

        // Of a RAW, from its largest JPEG and its AF place; null if its AF place isn't read
        public static AnimalOutline? Of(AiModelSession model, FileInfo raw)
        {
            ArgumentNullException.ThrowIfNull(raw);
            using var handle = File.OpenHandle(raw.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
            var file = new FileParts(handle, 256 * 1024);
            var content = RawContent.Read(file, raw.Name, true);
            var place = Measuring.ReadPlace(file, content).Place;
            using var picture = AiModelSession.UprightPictureOf(file, content);
            return Find(model, picture, place, AiModelSession.TurnOf(content.Metadata));
        }

        internal static AnimalOutline? Find(AiModelSession model, Image<Rgb24> upright, AutofocusPlace? place, RotateMode turn)
        {
            ArgumentNullException.ThrowIfNull(model);
            ArgumentNullException.ThrowIfNull(upright);
            var seeds = place == null ? [] : SeedsOf(place, turn);
            if (seeds.Count == 0) return null;
            var portrait = upright.Height > upright.Width;
            int columns = (portrait ? AiModelSession.FrameShortSide : AiModelSession.FrameLongSide) / AiModel.PatchSize;
            int rows = (portrait ? AiModelSession.FrameLongSide : AiModelSession.FrameShortSide) / AiModel.PatchSize;
            var frameScores = model.OutlineScoresOf(model.LookAtFrame(upright));
            var piece = PieceOf(frameScores, SeedPatchesOf(seeds, columns, rows), columns, rows);
            var square = SquareAround(piece, columns, rows, upright.Width, upright.Height);
            var patches = model.Look(upright, square);
            double[] colours;
            using (var pixels = AiModelSession.SquareOf(upright, square)) colours = ColoursOf(pixels);
            var cells = Filled(Cut(colours, SpreadOf(model.OutlineScoresOf(patches)), AheadOf(piece, columns, rows, square, upright.Width, upright.Height), InsideOf(square, upright.Width, upright.Height)));
            return new AnimalOutline(square, patches, seeds, piece, OthersIn(frameScores, piece, columns, rows), columns, rows, cells, upright.Size);
        }

        // The first look's pieces that may be other animals than the one chosen
        internal static List<Rectangle> OthersIn(double[] scores, bool[] piece, int columns, int rows)
        {
            var (labels, _) = PiecesOf(scores.Select((score, at) => score > Limit && !piece[at]).ToArray(), columns, rows);
            return labels.Index().Where(patch => patch.Item > 0).GroupBy(patch => patch.Item, patch => patch.Index).Where(patches => patches.Count() >= FewestPatchesOfAnother)
                .Select(patches => Rectangle.FromLTRB(patches.Min(at => at % columns), patches.Min(at => at / columns), patches.Max(at => at % columns) + 1, patches.Max(at => at / columns) + 1)).ToList();
        }

        // Whether a place, in parts of the picture's width and height, is on the first look's piece or on a patch touching it
        internal bool HasOnIt(double x, double y)
        {
            int column = (int)Math.Clamp(x * FrameColumns, 0, FrameColumns - 1), row = (int)Math.Clamp(y * FrameRows, 0, FrameRows - 1);
            for (var nearRow = Math.Max(row - 1, 0); nearRow <= Math.Min(row + 1, FrameRows - 1); nearRow++)
                for (var nearColumn = Math.Max(column - 1, 0); nearColumn <= Math.Min(column + 1, FrameColumns - 1); nearColumn++)
                    if (FramePiece[nearRow * FrameColumns + nearColumn]) return true;
            return false;
        }

        // The box of what the camera tracked, as the AF place takes it; else the points in focus; else the AF area. Turned as
        // the picture is, from the AF's picture, in the sensor's orientation.
        internal static List<OutlineSeed> SeedsOf(AutofocusPlace place, RotateMode turn)
        {
            ArgumentNullException.ThrowIfNull(place);
            IReadOnlyList<AutofocusBox> boxes = place.TracksAPart && place.TrackedBox != null ? [place.TrackedBox]
                : place.PointsInFocus is { Count: > 0 } pointsInFocus ? pointsInFocus
                : place.Area != null ? [place.Area] : [];
            return boxes.Select(box =>
            {
                double x = (double)box.CentreX / place.ImageWidth, y = (double)box.CentreY / place.ImageHeight;
                double width = (double)box.Width / place.ImageWidth, height = (double)box.Height / place.ImageHeight;
                return turn switch
                {
                    RotateMode.Rotate180 => new OutlineSeed(1 - x, 1 - y, width, height),
                    RotateMode.Rotate90 => new OutlineSeed(1 - y, x, height, width),
                    RotateMode.Rotate270 => new OutlineSeed(y, 1 - x, height, width),
                    _ => new OutlineSeed(x, y, width, height),
                };
            }).ToList();
        }

        // The patches whose centres lie in a seed, and the one at each seed's centre, so a small box has one too
        internal static bool[] SeedPatchesOf(IReadOnlyList<OutlineSeed> seeds, int columns, int rows)
        {
            var seeded = new bool[columns * rows];
            foreach (var seed in seeds)
            {
                double left = (seed.CentreX - seed.Width / 2) * columns, right = (seed.CentreX + seed.Width / 2) * columns;
                double top = (seed.CentreY - seed.Height / 2) * rows, bottom = (seed.CentreY + seed.Height / 2) * rows;
                for (var row = 0; row < rows; row++)
                    for (var column = 0; column < columns; column++)
                        if (column + 0.5 >= left && column + 0.5 <= right && row + 0.5 >= top && row + 0.5 <= bottom) seeded[row * columns + column] = true;
                seeded[(int)Math.Clamp(seed.CentreY * rows, 0, rows - 1) * columns + (int)Math.Clamp(seed.CentreX * columns, 0, columns - 1)] = true;
            }
            return seeded;
        }

        // Of the touching patches scoring above the limit, the piece with the most score above it under the seeds; with none
        // under them the nearest to their middle; with no piece at all the best seeded patch alone
        internal static bool[] PieceOf(double[] scores, bool[] seeded, int columns, int rows)
        {
            var (labels, count) = PiecesOf(scores.Select(score => score > Limit).ToArray(), columns, rows);
            if (count == 0)
            {
                var alone = new bool[scores.Length];
                alone[BestIndex(scores.Select((score, at) => seeded[at] ? score : -9).ToArray())] = true;
                return alone;
            }
            var evidence = new double[count + 1];
            for (var at = 0; at < scores.Length; at++)
                if (labels[at] > 0 && seeded[at]) evidence[labels[at]] += Math.Max(scores[at] - Limit, 0);
            var chosen = 1 + BestIndex(evidence[1..]);
            if (evidence[chosen] <= 0)
            {
                var seededPlaces = Enumerable.Range(0, seeded.Length).Where(at => seeded[at]).ToList();
                double middleRow = seededPlaces.Average(at => at / columns), middleColumn = seededPlaces.Average(at => at % columns);
                var nearest = Enumerable.Range(0, labels.Length).Where(at => labels[at] > 0)
                    .MinBy(at => Math.Sqrt(Math.Pow(at / columns - middleRow, 2) + Math.Pow(at % columns - middleColumn, 2)));
                chosen = labels[nearest];
            }
            return labels.Select(label => label == chosen).ToArray();
        }

        // 1.35 times the piece's longer side, at least 900 pixels, at most the photo's longer side, centred on the piece and
        // moved inside the photo where it fits, else centred on it
        internal static Rectangle SquareAround(bool[] piece, int columns, int rows, int width, int height)
        {
            var places = Enumerable.Range(0, piece.Length).Where(at => piece[at]).ToList();
            double left = (double)places.Min(at => at % columns) / columns * width, right = (double)(places.Max(at => at % columns) + 1) / columns * width;
            double top = (double)places.Min(at => at / columns) / rows * height, bottom = (double)(places.Max(at => at / columns) + 1) / rows * height;
            var side = Math.Min(Math.Max(SquareAroundPiece * Math.Max(right - left, bottom - top), SmallestSquare), Math.Max(width, height));
            double x = (left + right - side) / 2, y = (top + bottom - side) / 2;
            x = side <= width ? Math.Min(Math.Max(x, 0), width - side) : (width - side) / 2;
            y = side <= height ? Math.Min(Math.Max(y, 0), height - side) : (height - side) / 2;
            return new Rectangle((int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(side), (int)Math.Round(side));
        }

        // The square's colours in CIELAB, as Python worked them out from sRGB, each cell's the average of its pixels'
        internal static double[] ColoursOf(Image<Rgb24> square)
        {
            var colours = new double[CellsAcross * CellsAcross * 3];
            square.ProcessPixelRows(rows =>
            {
                for (var y = 0; y < CellsAcross * CellSize; y++)
                {
                    var row = rows.GetRowSpan(y);
                    for (var x = 0; x < CellsAcross * CellSize; x++)
                    {
                        var (l, a, b) = LabOf(row[x]);
                        var cell = (y / CellSize * CellsAcross + x / CellSize) * 3;
                        colours[cell] += l;
                        colours[cell + 1] += a;
                        colours[cell + 2] += b;
                    }
                }
            });
            for (var at = 0; at < colours.Length; at++) colours[at] /= CellSize * CellSize;
            return colours;
        }

        internal static (double L, double A, double B) LabOf(Rgb24 pixel)
        {
            static double Linear(byte value)
            {
                var part = value / 255.0;
                return part > 0.04045 ? Math.Pow((part + 0.055) / 1.055, 2.4) : part / 12.92;
            }
            static double F(double value) => value > 0.008856 ? Math.Cbrt(value) : 7.787 * value + 16.0 / 116;
            double r = Linear(pixel.R), g = Linear(pixel.G), b = Linear(pixel.B);
            var x = F((0.4124 * r + 0.3576 * g + 0.1805 * b) / 0.9505);
            var y = F(0.2126 * r + 0.7152 * g + 0.0722 * b);
            var z = F((0.0193 * r + 0.1192 * g + 0.9505 * b) / 1.089);
            return (116 * y - 16, 500 * (x - y), 200 * (y - z));
        }

        // The square's patch scores less the limit, spread over its pixels, blurred over a patch, each cell's their average
        internal static double[] SpreadOf(double[] squareScores, double limit = Limit)
        {
            const int Pixels = AiModelSession.SquareSize;
            var patches = Pixels / AiModel.PatchSize;
            var values = new double[Pixels * Pixels];
            for (var y = 0; y < Pixels; y++)
                for (var x = 0; x < Pixels; x++) values[y * Pixels + x] = squareScores[y / AiModel.PatchSize * patches + x / AiModel.PatchSize] - limit;
            return CellsOf(Blurred(values, Pixels, Pixels, ScoreSpread), Pixels);
        }

        // The average over the cells of 4 x 4
        internal static double[] CellsOf(double[] values, int size)
        {
            var across = size / CellSize;
            var cells = new double[across * across];
            for (var y = 0; y < across * CellSize; y++)
                for (var x = 0; x < across * CellSize; x++) cells[y / CellSize * across + x / CellSize] += values[y * size + x];
            for (var at = 0; at < cells.Length; at++) cells[at] /= CellSize * CellSize;
            return cells;
        }

        // The average within the given distance down and across, the edge's value repeated beyond it
        internal static double[] Blurred(double[] values, int width, int height, int distance)
        {
            var down = new double[values.Length];
            for (var x = 0; x < width; x++)
            {
                var sum = 0.0;
                for (var step = -distance; step <= distance; step++) sum += values[Math.Clamp(step, 0, height - 1) * width + x];
                for (var y = 0; y < height; y++)
                {
                    down[y * width + x] = sum / (2 * distance + 1);
                    sum += values[Math.Min(y + distance + 1, height - 1) * width + x] - values[Math.Max(y - distance, 0) * width + x];
                }
            }
            var across = new double[values.Length];
            for (var y = 0; y < height; y++)
            {
                var sum = 0.0;
                for (var step = -distance; step <= distance; step++) sum += down[y * width + Math.Clamp(step, 0, width - 1)];
                for (var x = 0; x < width; x++)
                {
                    across[y * width + x] = sum / (2 * distance + 1);
                    sum += down[y * width + Math.Min(x + distance + 1, width - 1)] - down[y * width + Math.Max(x - distance, 0)];
                }
            }
            return across;
        }

        // The first look's piece seen in the square's cells
        internal static bool[] AheadOf(bool[] piece, int columns, int rows, Rectangle square, int width, int height)
        {
            var ahead = new bool[CellsAcross * CellsAcross];
            for (var cellRow = 0; cellRow < CellsAcross; cellRow++)
                for (var cellColumn = 0; cellColumn < CellsAcross; cellColumn++)
                {
                    var row = (int)Math.Floor((square.Y + (cellRow + 0.5) / CellsAcross * square.Width) / height * rows);
                    var column = (int)Math.Floor((square.X + (cellColumn + 0.5) / CellsAcross * square.Width) / width * columns);
                    ahead[cellRow * CellsAcross + cellColumn] = row >= 0 && row < rows && column >= 0 && column < columns && piece[row * columns + column];
                }
            return ahead;
        }

        // The square's cells, or its patches, more than half within the photo, by their pixels' centres
        internal static bool[] InsideOf(Rectangle square, int width, int height, int size = CellSize)
        {
            const int Pixels = AiModelSession.SquareSize;
            var count = Pixels / size;
            bool Within(int pixel, int start, int end)
            {
                var at = start + (pixel + 0.5) / Pixels * square.Width;
                return at > 0 && at < end;
            }
            var inside = new bool[count * count];
            for (var row = 0; row < count; row++)
                for (var column = 0; column < count; column++)
                {
                    int down = 0, across = 0;
                    for (var step = 0; step < size; step++)
                    {
                        if (Within(row * size + step, square.Y, height)) down++;
                        if (Within(column * size + step, square.X, width)) across++;
                    }
                    inside[row * count + column] = down * across > size * size / 2;
                }
            return inside;
        }

        // From the spread scores' piece most within the first look's, in three rounds: the colour groups of the cells inside
        // against those of the cells just around, with the score, decide each cell near the outline
        internal static bool[] Cut(double[] colours, double[] spread, bool[] ahead, bool[] inside)
        {
            var cells = spread.Length;
            var outline = Best(Enumerable.Range(0, cells).Select(at => spread[at] > 0 && inside[at]).ToArray(), spread, ahead);
            for (var round = 0; round < Rounds; round++)
            {
                var near = Near(outline);
                var animal = Enumerable.Range(0, cells).Where(at => outline[at] && spread[at] > 0).ToList();
                var around = Enumerable.Range(0, cells).Where(at => near[at] && !outline[at] && inside[at]).ToList();
                if (animal.Count < FewestCells || around.Count < FewestCells) break;
                var animalGroups = ColourGroupsOf(ColoursAt(colours, animal), GroupsInside);
                var aroundGroups = ColourGroupsOf(ColoursAt(colours, around), GroupsAround);
                var weighed = new double[cells];
                for (var at = 0; at < cells; at++)
                {
                    var likelier = Math.Clamp(DensityOf(colours, at, animalGroups) - DensityOf(colours, at, aroundGroups), -4, 4);
                    weighed[at] = likelier + ScoreWeight * Math.Clamp(spread[at], -1.5, 1.5);
                }
                var decided = Blurred(weighed, CellsAcross, CellsAcross, 1);
                var next = Best(Enumerable.Range(0, cells).Select(at => decided[at] > 0 && inside[at] && near[at]).ToArray(), spread, ahead);
                if (next.Count(cell => cell) < FewestCells) break;
                outline = next;
            }
            return outline;
        }

        // Of several pieces, the one with the most score within the first look's piece, if any has some
        internal static bool[] Best(bool[] mask, double[] scores, bool[] ahead)
        {
            var (labels, count) = PiecesOf(mask, CellsAcross, CellsAcross);
            if (count < 2) return mask;
            var weights = new double[count + 1];
            for (var at = 0; at < mask.Length; at++)
                if (labels[at] > 0 && ahead[at]) weights[labels[at]] += Math.Max(scores[at], 0);
            var chosen = 1 + BestIndex(weights[1..]);
            return weights[chosen] > 0 ? labels.Select(label => label == chosen).ToArray() : mask;
        }

        // The cells within 2.5 patches of the outline, across, down or slanting
        private static bool[] Near(bool[] outline)
        {
            var near = new bool[outline.Length];
            for (var at = 0; at < outline.Length; at++)
            {
                if (!outline[at]) continue;
                int row = at / CellsAcross, column = at % CellsAcross;
                for (var y = Math.Max(row - NearCells, 0); y <= Math.Min(row + NearCells, CellsAcross - 1); y++)
                    for (var x = Math.Max(column - NearCells, 0); x <= Math.Min(column + NearCells, CellsAcross - 1); x++) near[y * CellsAcross + x] = true;
            }
            return near;
        }

        private static double[] ColoursAt(double[] colours, List<int> cells) => cells.SelectMany(at => new[] { colours[at * 3], colours[at * 3 + 1], colours[at * 3 + 2] }).ToArray();

        // Python's k-means, but started from colours spread by lightness rather than picked by chance: the colours in order of
        // lightness, each group from an even step along it
        internal static ColourGroups ColourGroupsOf(double[] colours, int wanted)
        {
            var count = colours.Length / 3;
            var groups = Math.Min(wanted, count);
            var order = Enumerable.Range(0, count).OrderBy(at => colours[at * 3]).ToArray();
            var centres = new double[groups * 3];
            for (var group = 0; group < groups; group++) Array.Copy(colours, order[(int)((group + 0.5) * count / groups)] * 3, centres, group * 3, 3);
            int[] members = new int[count];
            void Assign()
            {
                for (var at = 0; at < count; at++)
                {
                    var (nearest, smallest) = (0, double.PositiveInfinity);
                    for (var group = 0; group < groups; group++)
                    {
                        var distance = SquaredDistance(colours, at * 3, centres, group * 3);
                        if (distance < smallest) (nearest, smallest) = (group, distance);
                    }
                    members[at] = nearest;
                }
            }
            for (var round = 0; round < 8; round++)
            {
                Assign();
                for (var group = 0; group < groups; group++)
                {
                    var mine = Enumerable.Range(0, count).Where(at => members[at] == group).ToList();
                    if (mine.Count == 0) continue;
                    for (var channel = 0; channel < 3; channel++) centres[group * 3 + channel] = mine.Average(at => colours[at * 3 + channel]);
                }
            }
            Assign();
            var spreads = new double[groups];
            var shares = new double[groups];
            for (var group = 0; group < groups; group++)
            {
                var mine = Enumerable.Range(0, count).Where(at => members[at] == group).ToList();
                var spread = mine.Count > 3 ? Enumerable.Range(0, 3).Average(channel =>
                {
                    var average = mine.Average(at => colours[at * 3 + channel]);
                    return mine.Average(at => Math.Pow(colours[at * 3 + channel] - average, 2));
                }) : 25;
                spreads[group] = Math.Max(spread, 9);
                shares[group] = Math.Max((double)mine.Count / count, 1e-3);
            }
            return new ColourGroups(centres, spreads, shares);
        }

        // How likely the cell's colour is by the groups, as a logarithm
        internal static double DensityOf(double[] colours, int cell, ColourGroups groups)
        {
            var sum = 0.0;
            for (var group = 0; group < groups.Spreads.Length; group++)
                sum += groups.Shares[group] * Math.Exp(-SquaredDistance(colours, cell * 3, groups.Centres, group * 3) / 2 / groups.Spreads[group]) / Math.Pow(groups.Spreads[group], 1.5);
            return Math.Log(sum + 1e-9);
        }

        private static double SquaredDistance(double[] one, int oneAt, double[] other, int otherAt)
        {
            var sum = 0.0;
            for (var channel = 0; channel < 3; channel++) sum += Math.Pow(one[oneAt + channel] - other[otherAt + channel], 2);
            return sum;
        }

        // The background not joined to the square's edge is inside the animal
        internal static bool[] Filled(bool[] outline)
        {
            var reached = new bool[outline.Length];
            var waiting = new Stack<int>();
            for (var at = 0; at < outline.Length; at++)
            {
                int row = at / CellsAcross, column = at % CellsAcross;
                if (!outline[at] && (row == 0 || row == CellsAcross - 1 || column == 0 || column == CellsAcross - 1)) { reached[at] = true; waiting.Push(at); }
            }
            while (waiting.Count > 0)
            {
                var at = waiting.Pop();
                int row = at / CellsAcross, column = at % CellsAcross;
                foreach (var next in new[] { row > 0 ? at - CellsAcross : -1, row < CellsAcross - 1 ? at + CellsAcross : -1, column > 0 ? at - 1 : -1, column < CellsAcross - 1 ? at + 1 : -1 })
                    if (next >= 0 && !outline[next] && !reached[next]) { reached[next] = true; waiting.Push(next); }
            }
            return reached.Select(cell => !cell).ToArray();
        }

        // The pieces of touching places, across, down or slanting, numbered from 1 in the order their first place comes
        internal static (int[] Labels, int Count) PiecesOf(bool[] mask, int width, int height)
        {
            var labels = new int[mask.Length];
            var count = 0;
            var waiting = new Stack<int>();
            for (var start = 0; start < mask.Length; start++)
            {
                if (!mask[start] || labels[start] > 0) continue;
                labels[start] = ++count;
                waiting.Push(start);
                while (waiting.Count > 0)
                {
                    var at = waiting.Pop();
                    int row = at / width, column = at % width;
                    for (var y = Math.Max(row - 1, 0); y <= Math.Min(row + 1, height - 1); y++)
                        for (var x = Math.Max(column - 1, 0); x <= Math.Min(column + 1, width - 1); x++)
                            if (mask[y * width + x] && labels[y * width + x] == 0) { labels[y * width + x] = count; waiting.Push(y * width + x); }
                }
            }
            return (labels, count);
        }

        // The first of the largest
        private static int BestIndex(double[] values)
        {
            var best = 0;
            for (var at = 1; at < values.Length; at++)
                if (values[at] > values[best]) best = at;
            return best;
        }
    }
}
