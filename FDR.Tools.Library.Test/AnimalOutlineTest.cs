using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using AwesomeAssertions;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace FDR.Tools.Library.Test
{
    // The outline of the animal the camera focused on, with the tiny model the tests make, whose patches are their own pixels,
    // and an outline part taking red for the animal and green for the background; no place corrections
    public class AnimalOutlineTest : TempFolderTestBase
    {
        private const int Cells = 168;

        private static readonly Rgb24 Red = new(255, 0, 0);
        private static readonly Rgb24 Green = new(0, 255, 0);
        private static readonly Rgb24 Blue = new(0, 0, 255);

        private AiModelSession RedAnimalModel()
        {
            var outline = Enumerable.Range(0, AiModel.Finder).Select(number => number == AiModel.NumbersOfAPatch ? 0f : (number % 3) switch { 0 => 0.1f, 1 => -0.1f, _ => 0f }).ToArray();
            var folder = Path.Combine(tempFolderPath, "Model");
            TestModelFolders.Write(TestPlatform, folder, null, null, new Dictionary<string, byte[]> { [AiModel.ModelFileName] = TestModelFolders.TinyModel(), ["outline.bin"] = MemoryMarshal.AsBytes(outline.AsSpan()).ToArray() });
            return AiModelSession.Open(TestPlatform, AiModel.Check(TestPlatform, folder));
        }

        // Green, with red animals
        private static Image<Rgb24> Field(int width, int height, params Rectangle[] animals)
        {
            var picture = new Image<Rgb24>(width, height, Green);
            picture.ProcessPixelRows(rows =>
            {
                for (var y = 0; y < rows.Height; y++)
                {
                    var row = rows.GetRowSpan(y);
                    foreach (var animal in animals.Where(animal => y >= animal.Top && y < animal.Bottom))
                        for (var x = animal.Left; x < animal.Right; x++) row[x] = Red;
                }
            });
            return picture;
        }

        private static AutofocusBox BoxAround(int centreX, int centreY) => new(centreX, centreY, 100, 100);

        private static AutofocusPlace PlaceOf(int width, int height, AutofocusBox? area, IReadOnlyList<AutofocusBox>? pointsInFocus = null) =>
            new(width, height, area, null, FocusMode.NotRecorded, TrackedPart.NotRecorded, DetectedSubject.NotRecorded, null, pointsInFocus);

        private static int[] PlacesOf(bool[] mask) => Enumerable.Range(0, mask.Length).Where(at => mask[at]).ToArray();

        private static bool[] MaskOf(int columns, int rows, int left, int top, int right, int bottom)
        {
            var mask = new bool[columns * rows];
            for (var row = top; row <= bottom; row++)
                for (var column = left; column <= right; column++) mask[row * columns + column] = true;
            return mask;
        }

        // The seeds

        private static readonly AutofocusBox Area = new(1000, 500, 400, 200);
        private static readonly AutofocusBox Tracked = new(3000, 1500, 200, 100);

        // The tracked box when the camera tracked a part, as Measure's AF place takes it; else the AF points in focus, if there are
        // any; else the AF area
        [TestCase("Eye", true, 2, "tracked")]
        [TestCase("Face", true, 2, "tracked")]
        [TestCase("Head", true, 2, "tracked")]
        [TestCase("Body", true, 2, "tracked")]
        [TestCase("Eye", false, 2, "points")]
        [TestCase("Nothing", true, 2, "points")]
        [TestCase("NotRecorded", false, 2, "points")]
        [TestCase("NotRecorded", false, 0, "area")]
        [TestCase("NotRecorded", false, -1, "area")]
        public void TheSeedsAreTheTrackedBoxElseThePointsInFocusElseTheArea(string tracked, bool withTrackedBox, int points, string expected)
        {
            var twoPoints = new AutofocusBox[] { new(500, 1000, 100, 100), new(700, 1000, 100, 100) };
            var pointsInFocus = points < 0 ? null : twoPoints[..points];
            var place = new AutofocusPlace(4000, 2000, Area, null, FocusMode.NotRecorded, Enum.Parse<TrackedPart>(tracked), DetectedSubject.NotRecorded, withTrackedBox ? Tracked : null, pointsInFocus);

            var seeds = AnimalOutline.SeedsOf(place, RotateMode.None);

            seeds.Should().Equal(expected switch
            {
                "tracked" => new[] { new OutlineSeed(0.75, 0.75, 0.05, 0.05) },
                "points" => new[] { new OutlineSeed(0.125, 0.5, 0.025, 0.05), new OutlineSeed(0.175, 0.5, 0.025, 0.05) },
                _ => new[] { new OutlineSeed(0.25, 0.25, 0.1, 0.1) },
            });
        }

        // A red box at the AF area of the camera's picture, in the sensor's orientation, is at the seed once the picture is turned;
        // the AF's picture twice as large as the camera's JPEG
        [TestCase(RotateMode.None, 0.25, 0.25, 0.1, 0.2)]
        [TestCase(RotateMode.Rotate180, 0.75, 0.75, 0.1, 0.2)]
        [TestCase(RotateMode.Rotate90, 0.75, 0.25, 0.2, 0.1)]
        [TestCase(RotateMode.Rotate270, 0.25, 0.75, 0.2, 0.1)]
        public void TheSeedsAreTurnedWithThePicture(RotateMode turn, double centreX, double centreY, double width, double height)
        {
            var place = PlaceOf(800, 400, new AutofocusBox(200, 100, 80, 80));
            using var picture = Field(400, 200, new Rectangle(80, 30, 40, 40));
            picture.Mutate(context => context.Rotate(turn));

            var seeds = AnimalOutline.SeedsOf(place, turn);

            seeds.Should().Equal(new OutlineSeed(centreX, centreY, width, height));
            var red = new List<(int X, int Y)>();
            picture.ProcessPixelRows(rows =>
            {
                for (var y = 0; y < rows.Height; y++)
                {
                    var row = rows.GetRowSpan(y);
                    for (var x = 0; x < row.Length; x++) if (row[x] == Red) red.Add((x, y));
                }
            });
            int left = red.Min(pixel => pixel.X), right = red.Max(pixel => pixel.X) + 1, top = red.Min(pixel => pixel.Y), bottom = red.Max(pixel => pixel.Y) + 1;
            ((left + right) / 2.0 / picture.Width, (top + bottom) / 2.0 / picture.Height, (double)(right - left) / picture.Width, (double)(bottom - top) / picture.Height).Should().Be((centreX, centreY, width, height));
        }

        // 64 x 32 patches: the box's edges on the centres 12.5 and 20.5 across, between them down, from 12 to 20
        [Test]
        public void ThePatchesWhoseCentresLieInASeedAreSeeded()
        {
            var seeded = AnimalOutline.SeedPatchesOf([new OutlineSeed(33.0 / 128, 0.5, 0.125, 0.25)], 64, 32);

            PlacesOf(seeded).Should().Equal(from row in Enumerable.Range(12, 8) from column in Enumerable.Range(12, 9) select row * 64 + column);
        }

        // Smaller than a patch, between their centres; at the frame's edges
        [TestCase(0.3, 0.6, 19, 19)]
        [TestCase(1.0, 1.0, 63, 31)]
        [TestCase(0.0, 0.0, 0, 0)]
        public void ATinySeedSeedsThePatchAtItsCentre(double centreX, double centreY, int column, int row)
        {
            var seeded = AnimalOutline.SeedPatchesOf([new OutlineSeed(centreX, centreY, 0.001, 0.001)], 64, 32);

            PlacesOf(seeded).Should().Equal(row * 64 + column);
        }

        [Test]
        public void SeveralSeedsSeedTheirPatchesAll()
        {
            var seeded = AnimalOutline.SeedPatchesOf([new OutlineSeed(0.3, 0.6, 0.001, 0.001), new OutlineSeed(0.0, 0.0, 0.001, 0.001)], 64, 32);

            PlacesOf(seeded).Should().Equal(0, 19 * 64 + 19);
        }

        // As other cameras' RAWs, until their AF places are read; or a camera that recorded no place
        [Test]
        public void WithoutAnAfPlaceThereIsNoOutline()
        {
            using var model = RedAnimalModel();
            using var picture = Field(3024, 2016, new Rectangle(840, 588, 840, 588));

            AnimalOutline.Find(model, picture, null, RotateMode.None).Should().BeNull();
            AnimalOutline.Find(model, picture, PlaceOf(3024, 2016, null), RotateMode.None).Should().BeNull();
            AnimalOutline.Find(model, picture, PlaceOf(3024, 2016, null, []), RotateMode.None).Should().BeNull();
        }

        // The first look's piece

        private static double[] ScoresOf(int columns, int rows, params (int Column, int Row, double Score)[] given)
        {
            var scores = Enumerable.Repeat(-1.0, columns * rows).ToArray();
            foreach (var (column, row, score) in given) scores[row * columns + column] = score;
            return scores;
        }

        private static bool[] SeedsAt(int columns, int rows, params (int Column, int Row)[] given)
        {
            var seeded = new bool[columns * rows];
            foreach (var (column, row) in given) seeded[row * columns + column] = true;
            return seeded;
        }

        // Of 0.5 a patch less the limit of 0.1, piece A's 4 patches against B's 2 of 0.9: the score under the seeds counts, not
        // the piece's size or score
        [TestCase(false, "B")]
        [TestCase(true, "A")]
        public void ThePieceWithTheMostScoreUnderTheSeedsIsTheAnimal(bool moreOfA, string expected)
        {
            var scores = ScoresOf(10, 6, (1, 1, 0.5), (2, 1, 0.5), (1, 2, 0.5), (2, 2, 0.5), (6, 1, 0.9), (7, 1, 0.9));
            var seeded = moreOfA ? SeedsAt(10, 6, (1, 1), (2, 1), (1, 2), (6, 1)) : SeedsAt(10, 6, (1, 1), (6, 1));

            var piece = AnimalOutline.PieceOf(scores, seeded, 10, 6);

            PlacesOf(piece).Should().Equal(expected == "A" ? new[] { 11, 12, 21, 22 } : new[] { 16, 17 });
        }

        // A's 3 seeded patches of 0.15 have 0.15 above the limit, B's one of 0.3 has 0.2
        [Test]
        public void TheScoreAboveTheLimitCounts()
        {
            var scores = ScoresOf(10, 6, (1, 1, 0.15), (2, 1, 0.15), (3, 1, 0.15), (7, 1, 0.3));

            var piece = AnimalOutline.PieceOf(scores, SeedsAt(10, 6, (1, 1), (2, 1), (3, 1), (7, 1)), 10, 6);

            PlacesOf(piece).Should().Equal(17);
        }

        // Touching at a corner they're one; a patch at the limit isn't the animal's and doesn't join
        [Test]
        public void PatchesTouchingAcrossDownOrSlantingAreOnePiece()
        {
            var scores = ScoresOf(10, 6, (1, 1, 0.5), (2, 2, 0.5), (3, 2, 0.1), (4, 2, 0.5));

            var piece = AnimalOutline.PieceOf(scores, SeedsAt(10, 6, (1, 1)), 10, 6);

            PlacesOf(piece).Should().Equal(11, 22);
        }

        // The seeds' middle 6, 3.5: B at 8, 4 is nearer than A at 1, 1
        [Test]
        public void WithNoPieceUnderTheSeedsTheNearestIsTheAnimal()
        {
            var scores = ScoresOf(10, 6, (1, 1, 0.9), (8, 4, 0.5));

            var piece = AnimalOutline.PieceOf(scores, SeedsAt(10, 6, (6, 3), (6, 4)), 10, 6);

            PlacesOf(piece).Should().Equal(48);
        }

        [Test]
        public void WithNoPieceAtAllTheBestSeededPatchIsTheAnimal()
        {
            var scores = ScoresOf(10, 6, (3, 3, 0.05), (4, 3, 0.08), (8, 0, 0.09));

            var piece = AnimalOutline.PieceOf(scores, SeedsAt(10, 6, (3, 3), (4, 3)), 10, 6);

            PlacesOf(piece).Should().Equal(34);
        }

        // Another piece of at least 3 patches above the limit, joined to each other, slanting too; not the animal's own, though it's
        // larger, nor two smaller ones. Each by its box: left, top, width and height.
        [TestCase(new[] { 6, 16, 27 }, new[] { 6, 0, 2, 3 })]
        [TestCase(new[] { 6, 16, 27, 53, 54, 55, 56 }, new[] { 6, 0, 2, 3, 3, 5, 4, 1 })]
        [TestCase(new[] { 6, 16 }, new int[0])]
        [TestCase(new[] { 6, 16, 8, 18 }, new int[0])]
        [TestCase(new int[0], new int[0])]
        public void AnotherPieceOfThreePatchesIsAnotherAnimal(int[] places, int[] boxes)
        {
            var piece = Enumerable.Range(0, 60).Select(at => at is 1 or 11 or 21 or 31).ToArray();
            var scores = Enumerable.Range(0, 60).Select(at => piece[at] || places.Contains(at) ? 0.11 : 0.1).ToArray();

            AnimalOutline.OthersIn(scores, piece, 10, 6).Should().Equal(boxes.Chunk(4).Select(box => new Rectangle(box[0], box[1], box[2], box[3])));
        }

        // On a patch of it or one touching it, slanting too: the animal has the patches 32 to 39 across of 72 and 21 to 26 down of 48
        [TestCase(0.5, 0.5, true)]
        [TestCase(0.431, 0.417, true)]
        [TestCase(0.569, 0.583, true)]
        [TestCase(0.430, 0.5, false)]
        [TestCase(0.570, 0.5, false)]
        [TestCase(0.5, 0.416, false)]
        [TestCase(0.5, 0.584, false)]
        public void APlaceIsOnTheAnimalOrRightBesideIt(double x, double y, bool onIt)
        {
            using var model = RedAnimalModel();
            using var picture = Field(3024, 2016, new Rectangle(32 * 42, 21 * 42, 8 * 42, 6 * 42));

            AnimalOutline.Find(model, picture, PlaceOf(3024, 2016, BoxAround(1512, 1008)), RotateMode.None)!.HasOnIt(x, y).Should().Be(onIt);
        }

        // The closer square, of a photo of 3000 x 2000 in 60 x 40 patches of 50 pixels
        [TestCase(20, 15, 39, 24, 825, 325, 1350)]
        [TestCase(30, 20, 30, 20, 1075, 575, 900)]
        [TestCase(0, 0, 59, 39, 0, -500, 3000)]
        [TestCase(0, 15, 9, 24, 0, 550, 900)]
        [TestCase(50, 15, 59, 24, 2100, 550, 900)]
        [TestCase(25, 0, 34, 9, 1050, 0, 900)]
        [TestCase(25, 30, 34, 39, 1050, 1100, 900)]
        public void TheSquareIsAThirdLargerThanThePieceAtLeast900AtMostThePhotoAndWithinIt(int left, int top, int right, int bottom, int x, int y, int side)
        {
            AnimalOutline.SquareAround(MaskOf(60, 40, left, top, right, bottom), 60, 40, 3000, 2000).Should().Be(new Rectangle(x, y, side, side));
        }

        [Test]
        public void ASquareWiderThanAPortraitPhotoHasItInTheMiddle()
        {
            AnimalOutline.SquareAround(MaskOf(40, 60, 0, 0, 39, 59), 40, 60, 2000, 3000).Should().Be(new Rectangle(-500, 0, 3000, 3000));
        }

        // The closer look's colour cut

        private static bool[] AllCells(bool value) => Enumerable.Repeat(value, Cells * Cells).ToArray();

        // The cells of a rectangle but its corners, which the colour cut's blur rounds off, as Python's does
        private static int[] RoundedOff(int left, int top, int right, int bottom)
        {
            var cells = MaskOf(Cells, Cells, left, top, right, bottom);
            foreach (var (column, row) in new[] { (left, top), (right, top), (left, bottom), (right, bottom) }) cells[row * Cells + column] = false;
            return PlacesOf(cells);
        }

        private static (int First, int Last) RowSpanOf(bool[] cells, int row)
        {
            var places = Enumerable.Range(0, Cells).Where(column => cells[row * Cells + column]).ToList();
            return (places.First(), places.Last());
        }

        private static (int First, int Last) ColumnSpanOf(bool[] cells, int column)
        {
            var places = Enumerable.Range(0, Cells).Where(row => cells[row * Cells + column]).ToList();
            return (places.First(), places.Last());
        }

        // Each patch scored 1 if more than half of it is red, else -1; or by how much of it is red
        private static double[] PatchScoresOf(Image<Rgb24> square, bool byShare)
        {
            var scores = new double[48 * 48];
            square.ProcessPixelRows(rows =>
            {
                for (var y = 0; y < rows.Height; y++)
                {
                    var row = rows.GetRowSpan(y);
                    for (var x = 0; x < row.Length; x++) if (row[x] == Red) scores[y / 14 * 48 + x / 14] += 1.0 / 196;
                }
            });
            return scores.Select(share => byShare ? 2 * share - 1 : share > 0.5 ? 1 : -1).ToArray();
        }

        // The red animal's edges within the patches; the patches' scores alone outline it a cell too far or too short on a side,
        // the colours tell the cell; as Python's colour cut does
        [TestCase(104, 456, 144, 500, false)]
        [TestCase(104, 452, 152, 500, true)]
        public void TheColourCutFollowsTheAnimalToTheCell(int left, int right, int top, int bottom, bool byShare)
        {
            using var square = Field(672, 672, Rectangle.FromLTRB(left, top, right, bottom));
            var spread = AnimalOutline.SpreadOf(PatchScoresOf(square, byShare));

            var outline = AnimalOutline.Filled(AnimalOutline.Cut(AnimalOutline.ColoursOf(square), spread, AllCells(true), AllCells(true)));

            (RowSpanOf(outline, 80), ColumnSpanOf(outline, 70)).Should().Be(((left / 4, right / 4 - 1), (top / 4, bottom / 4 - 1)));
            var scoresAlone = spread.Select(score => score > 0).ToArray();
            (RowSpanOf(scoresAlone, 80), ColumnSpanOf(scoresAlone, 70)).Should().NotBe(((left / 4, right / 4 - 1), (top / 4, bottom / 4 - 1)));
            PlacesOf(outline).Should().Equal(RoundedOff(left / 4, top / 4, right / 4 - 1, bottom / 4 - 1));
        }

        // The red on whole patches, from 112, 154 to 448, 490, the scores sure of a patch more on each side: they outweigh the
        // colours by a cell, as in Python's colour cut, where the colours alone would follow the red
        [Test]
        public void WhereTheScoresAreSureTheyOutweighTheColours()
        {
            using var square = Field(672, 672, Rectangle.FromLTRB(112, 154, 448, 490));
            var scores = Enumerable.Repeat(-1.0, 48 * 48).ToArray();
            for (var row = 10; row < 36; row++)
                for (var column = 7; column < 33; column++) scores[row * 48 + column] = 1;

            var outline = AnimalOutline.Filled(AnimalOutline.Cut(AnimalOutline.ColoursOf(square), AnimalOutline.SpreadOf(scores), AllCells(true), AllCells(true)));

            PlacesOf(outline).Should().Equal(RoundedOff(27, 37, 112, 123));
        }

        // A hole on whole patches, from 266, 308 to 294, 336: the colours cut it out, the filling puts it back
        [Test]
        public void AHoleInTheAnimalIsFilled()
        {
            using var square = Field(672, 672, Rectangle.FromLTRB(104, 144, 266, 500), Rectangle.FromLTRB(294, 144, 456, 500), Rectangle.FromLTRB(266, 144, 294, 308), Rectangle.FromLTRB(266, 336, 294, 500));
            var cut = AnimalOutline.Cut(AnimalOutline.ColoursOf(square), AnimalOutline.SpreadOf(PatchScoresOf(square, false)), AllCells(true), AllCells(true));

            var outline = AnimalOutline.Filled(cut);

            cut[80 * Cells + 70].Should().BeFalse();
            PlacesOf(outline).Should().Equal(RoundedOff(26, 36, 113, 124));
        }

        // Noise on the colours, as photos have; without chance
        [Test]
        public void TheColourCutIsTheSameEveryTime()
        {
            using var square = Field(672, 672, Rectangle.FromLTRB(104, 144, 456, 500));
            var spread = AnimalOutline.SpreadOf(PatchScoresOf(square, true));
            var random = new Random(7);
            square.ProcessPixelRows(rows =>
            {
                for (var y = 0; y < rows.Height; y++)
                    foreach (ref var pixel in rows.GetRowSpan(y))
                        pixel = new Rgb24((byte)Math.Clamp(pixel.R + random.Next(-60, 60), 0, 255), (byte)Math.Clamp(pixel.G + random.Next(-60, 60), 0, 255), (byte)random.Next(0, 120));
            });
            var colours = AnimalOutline.ColoursOf(square);

            var first = AnimalOutline.Cut(colours, spread, AllCells(true), AllCells(true));
            var second = AnimalOutline.Cut(colours, spread, AllCells(true), AllCells(true));

            second.Should().Equal(first);
            first.Count(cell => cell).Should().BeGreaterThan(5000);
        }

        // Scored cells in a red area whose scores are a little below the limit: 8 grow into the red by its colour, 7 are too few
        // to learn the colours from and are kept as they are
        [TestCase(7)]
        [TestCase(8)]
        public void FewerThanEightCellsAreKeptAsTheScoresHaveThem(int scored)
        {
            using var square = Field(672, 672, Rectangle.FromLTRB(256, 256, 304, 304));
            var spread = Enumerable.Repeat(-1.0, Cells * Cells).ToArray();
            for (var row = 60; row < 80; row++)
                for (var column = 60; column < 80; column++) spread[row * Cells + column] = -0.1;
            var scoredCells = Enumerable.Range(0, scored).Select(cell => (68 + cell / 4) * Cells + 68 + cell % 4).ToArray();
            foreach (var cell in scoredCells) spread[cell] = 1;

            var outline = AnimalOutline.Cut(AnimalOutline.ColoursOf(square), spread, AllCells(true), AllCells(true));

            if (scored < 8)
                PlacesOf(outline).Should().Equal(scoredCells);
            else
            {
                PlacesOf(outline).Should().HaveCountGreaterThan(50);
                PlacesOf(outline).Should().BeSubsetOf(PlacesOf(MaskOf(Cells, Cells, 64, 64, 75, 75)));
            }
        }

        // By patches as the head takes them: of a square 343 pixels left of the photo, the 25th patch across is half in it, which
        // isn't more than half
        [Test]
        public void ThePatchesMoreThanHalfInThePhotoAreInside()
        {
            var inside = AnimalOutline.InsideOf(new Rectangle(-343, 0, 672, 672), 1000, 336, 14);

            PlacesOf(inside).Should().Equal(from row in Enumerable.Range(0, 24) from column in Enumerable.Range(25, 23) select row * 48 + column);
        }

        // A square partly beyond the photo's edge: the red there is never the animal's
        [Test]
        public void TheOutlineStaysWithinThePhoto()
        {
            using var square = Field(672, 672, Rectangle.FromLTRB(104, 144, 456, 500));
            var inside = AnimalOutline.InsideOf(new Rectangle(-300, 0, 672, 672), 1000, 1000);

            var outline = AnimalOutline.Filled(AnimalOutline.Cut(AnimalOutline.ColoursOf(square), AnimalOutline.SpreadOf(PatchScoresOf(square, false)), AllCells(true), inside));

            RowSpanOf(outline, 80).Should().Be((75, 113));
        }

        // Several pieces: the one with the most score within the first look's piece; none within it, all; one, as it is
        [Test]
        public void OfSeveralPiecesTheOneMostWithinTheFirstLooksIsTheAnimal()
        {
            var mask = MaskOf(Cells, Cells, 10, 10, 19, 19).Zip(MaskOf(Cells, Cells, 50, 50, 54, 54), (one, other) => one || other).ToArray();
            var scores = Enumerable.Repeat(1.0, Cells * Cells).ToArray();

            PlacesOf(AnimalOutline.Best(mask, scores, MaskOf(Cells, Cells, 52, 0, 167, 167))).Should().Equal(PlacesOf(MaskOf(Cells, Cells, 50, 50, 54, 54)));
            PlacesOf(AnimalOutline.Best(mask, scores, MaskOf(Cells, Cells, 0, 0, 51, 167))).Should().Equal(PlacesOf(MaskOf(Cells, Cells, 10, 10, 19, 19)));
            AnimalOutline.Best(mask, scores, AllCells(false)).Should().Equal(mask);
            AnimalOutline.Best(mask, Enumerable.Repeat(-1.0, Cells * Cells).ToArray(), AllCells(true)).Should().Equal(mask);
            var one = MaskOf(Cells, Cells, 10, 10, 19, 19);
            AnimalOutline.Best(one, scores, AllCells(false)).Should().Equal(one);
        }

        // A hole joined to the outside only at a corner is a hole; a bay open to the square's edge isn't
        [Test]
        public void TheBackgroundNotJoinedToTheSquaresEdgeIsFilled()
        {
            var ring = MaskOf(Cells, Cells, 10, 10, 20, 20);
            for (var row = 11; row <= 19; row++)
                for (var column = 11; column <= 19; column++) ring[row * Cells + column] = false;
            ring[20 * Cells + 20] = false;
            var bay = MaskOf(Cells, Cells, 0, 100, 30, 120);
            for (var row = 105; row <= 115; row++)
                for (var column = 0; column <= 25; column++) bay[row * Cells + column] = false;
            var mask = ring.Zip(bay, (one, other) => one || other).ToArray();

            var filled = AnimalOutline.Filled(mask);

            var expected = MaskOf(Cells, Cells, 10, 10, 20, 20).Zip(bay, (one, other) => one || other).ToArray();
            expected[20 * Cells + 20] = false;
            PlacesOf(filled).Should().Equal(PlacesOf(expected));
        }

        // A photo of 7200 x 4800 in patches of 100 pixels, the square at a pixel of the photo a pixel of its own, so the cells'
        // centres are 4 apart, none on a patch's edge; beyond the photo's edge they're in none
        [Test]
        public void TheFirstLooksPieceIsSeenInTheSquaresCells()
        {
            var piece = new bool[72 * 48];
            piece[5 * 72 + 10] = piece[0] = true;

            var ahead = AnimalOutline.AheadOf(piece, 72, 48, new Rectangle(901, 401, 672, 672), 7200, 4800);
            var atCorner = AnimalOutline.AheadOf(piece, 72, 48, new Rectangle(-399, -399, 672, 672), 7200, 4800);

            PlacesOf(ahead).Should().Equal(PlacesOf(MaskOf(Cells, Cells, 25, 25, 49, 49)));
            PlacesOf(atCorner).Should().Equal(PlacesOf(MaskOf(Cells, Cells, 100, 100, 124, 124)));
        }

        // The square's pixels at the photo's: 102 beyond the left edge, so cell 25's pixels 100 to 103 half in the photo; a pixel
        // beyond the right edge, the last cell three quarters within; 100 beyond the bottom, cell 142 the last within
        [Test]
        public void TheCellsMoreThanHalfWithinThePhotoAreInside()
        {
            var inside = AnimalOutline.InsideOf(new Rectangle(-102, 0, 672, 672), 569, 572);

            PlacesOf(inside).Should().Equal(PlacesOf(MaskOf(Cells, Cells, 26, 0, 167, 142)));
        }

        // The helpers, as Python's

        [TestCase(255, 0, 0, 53.2329, 80.1053, 67.2228)]
        [TestCase(0, 255, 0, 87.7370, -86.1884, 83.1861)]
        [TestCase(0, 0, 255, 32.3026, 79.1936, -107.8537)]
        [TestCase(255, 255, 255, 100.0, 0.0, 0.0)]
        [TestCase(0, 0, 0, 0.0, 0.0, 0.0)]
        [TestCase(124, 116, 104, 49.2225, 0.8890, 7.7409)]
        [TestCase(10, 200, 30, 70.5018, -70.5181, 64.9454)]
        [TestCase(1, 2, 3, 0.5099, -0.1224, -0.4706)]
        public void ColoursAreTakenInCielab(int red, int green, int blue, double l, double a, double b)
        {
            var (labL, labA, labB) = AnimalOutline.LabOf(new Rgb24((byte)red, (byte)green, (byte)blue));

            labL.Should().BeApproximately(l, 1e-3);
            labA.Should().BeApproximately(a, 1e-3);
            labB.Should().BeApproximately(b, 1e-3);
        }

        // A cell's the average of its pixels' colours, not the colour of their average: in each of its rows a red pixel and three
        // blue ones
        [Test]
        public void ACellsColourIsTheAverageOfItsPixels()
        {
            using var square = Field(672, 672);
            square.ProcessPixelRows(rows =>
            {
                for (var y = 0; y < 4; y++)
                {
                    rows.GetRowSpan(y)[..4].Fill(Blue);
                    rows.GetRowSpan(y)[0] = Red;
                }
            });

            var colours = AnimalOutline.ColoursOf(square);

            var (red, blue, green) = (AnimalOutline.LabOf(Red), AnimalOutline.LabOf(Blue), AnimalOutline.LabOf(Green));
            double[] expected = [(red.L + 3 * blue.L) / 4, (red.A + 3 * blue.A) / 4, (red.B + 3 * blue.B) / 4, green.L, green.A, green.B];
            colours[..6].Zip(expected, (colour, wanted) => Math.Abs(colour - wanted)).Max().Should().BeLessThan(1e-9);
            colours.Should().HaveCount(Cells * Cells * 3);
        }

        // 8 x 8 and 10 x 10 values of 10 a row: the cells of the top left 8 x 8
        [TestCase(8, 13.5, 17.5, 45.5, 49.5)]
        [TestCase(10, 16.5, 20.5, 56.5, 60.5)]
        public void CellsAreTheAveragesOfFourByFour(int size, double topLeft, double topRight, double bottomLeft, double bottomRight)
        {
            var values = Enumerable.Range(0, size * size).Select(at => (double)(at / size * size + at % size)).ToArray();

            AnimalOutline.CellsOf(values, size).Should().Equal(topLeft, topRight, bottomLeft, bottomRight);
        }

        [TestCase(1)]
        [TestCase(3)]
        public void TheBlurIsTheAverageWithinTheDistanceTheEdgeRepeated(int distance)
        {
            var random = new Random(8);
            var values = Enumerable.Range(0, 7 * 5).Select(_ => random.NextDouble()).ToArray();

            var blurred = AnimalOutline.Blurred(values, 7, 5, distance);

            var expected = Enumerable.Range(0, values.Length).Select(at => (
                from down in Enumerable.Range(-distance, 2 * distance + 1)
                from across in Enumerable.Range(-distance, 2 * distance + 1)
                select values[Math.Clamp(at / 7 + down, 0, 4) * 7 + Math.Clamp(at % 7 + across, 0, 6)]).Average()).ToArray();
            blurred.Zip(expected, (value, wanted) => Math.Abs(value - wanted)).Max().Should().BeLessThan(1e-12);
        }

        // A patch of 1 among -1s, less the limit, spread over its pixels and blurred over a patch: Python's numbers around it
        [TestCase(0, 0, -1.1)]
        [TestCase(71, 36, 0.46055555555553207)]
        [TestCase(70, 35, -0.2977777777778011)]
        [TestCase(73, 38, -0.6000000000000227)]
        [TestCase(68, 33, -1.0800000000000223)]
        [TestCase(75, 40, -1.099444444444467)]
        [TestCase(167, 167, -1.1)]
        public void ThePatchScoresAreSpreadOverTheCells(int row, int column, double expected)
        {
            var scores = Enumerable.Repeat(-1.0, 48 * 48).ToArray();
            scores[20 * 48 + 10] = 1;

            var spread = AnimalOutline.SpreadOf(scores);

            spread.Should().HaveCount(Cells * Cells);
            spread[row * Cells + column].Should().BeApproximately(expected, 1e-9);
        }

        // Three groups of four by lightness, given mixed: each group from one of them, whose spread is at least 9, and 25 for a
        // group of three or fewer; a fourth group wanted of three colours is none
        [Test]
        public void TheColourGroupsStartAlongTheLightness()
        {
            double[][] colours = [[0, 0, 0], [50, 0, 0], [90, -6, 0], [10, 0, 0], [52, 0, 0], [90, -2, 0], [20, 0, 0], [54, 0, 0], [90, 2, 0], [30, 0, 0], [56, 0, 0], [90, 6, 0]];

            var groups = AnimalOutline.ColourGroupsOf(colours.SelectMany(colour => colour).ToArray(), 3);
            var few = AnimalOutline.ColourGroupsOf([0, 0, 0, 10, 0, 0, 20, 0, 0], 4);

            groups.Centres.Should().Equal(15, 0, 0, 53, 0, 0, 90, 0, 0);
            groups.Spreads.Should().Equal(125.0 / 3, 9, 9);
            groups.Shares.Should().Equal(1.0 / 3, 1.0 / 3, 1.0 / 3);
            few.Centres.Should().Equal(0, 0, 0, 10, 0, 0, 20, 0, 0);
            few.Spreads.Should().Equal(25, 25, 25);
            few.Shares.Should().Equal(1.0 / 3, 1.0 / 3, 1.0 / 3);
        }

        [Test]
        public void HowLikelyAColourIsIsWeighedOverTheGroups()
        {
            var groups = new ColourGroups([50, 0, 0, 60, 0, 0], [9, 25], [0.75, 0.25]);

            AnimalOutline.DensityOf([50, 0, 0, 55, 3, -4], 0, groups).Should().BeApproximately(-3.57382193, 1e-8);
            AnimalOutline.DensityOf([50, 0, 0, 55, 3, -4], 1, groups).Should().BeApproximately(-6.00642163, 1e-8);
        }

        // The whole outline

        // The red animal on whole patches of the frame's: 42 pixels each, or 37 1/3 x 42 of a 4:3 photo squeezed
        [TestCase(3024, 2016, 840, 588, 840, 588, 72, 48, 693, 315, 1134)]
        [TestCase(2016, 3024, 504, 756, 504, 756, 48, 72, 246, 624, 1021)]
        [TestCase(2688, 2016, 672, 504, 672, 504, 72, 48, 554, 302, 907)]
        public void TheAnimalIsOutlinedInThePhoto(int width, int height, int left, int top, int animalWidth, int animalHeight, int columns, int rows, int x, int y, int side)
        {
            using var model = RedAnimalModel();
            var animal = new Rectangle(left, top, animalWidth, animalHeight);
            using var picture = Field(width, height, animal);

            var outline = AnimalOutline.Find(model, picture, PlaceOf(width, height, BoxAround(left + animalWidth / 2, top + animalHeight / 2)), RotateMode.None)!;

            (outline.FrameColumns, outline.FrameRows).Should().Be((columns, rows));
            var patch = (double)width / columns;
            PlacesOf(outline.FramePiece).Should().Equal(PlacesOf(MaskOf(columns, rows, (int)Math.Round(left / patch), top / 42, (int)Math.Round((left + animalWidth) / patch) - 1, (top + animalHeight) / 42 - 1)));
            outline.Square.Should().Be(new Rectangle(x, y, side, side));
            outline.SquarePatches.Should().HaveCount(48 * 48 * AiModel.NumbersOfAPatch);
            outline.Cells.Should().HaveCount(Cells * Cells);
            outline.BodySize.Should().BeCloseTo((int)Math.Round(Math.Sqrt(animalWidth * animalHeight)), 10);
        }

        // Where nothing scores animal, the outline is empty, its body size 0, the square kept for the head: around the first of the
        // AF box's patches, from 1470, 966, as all score alike
        [Test]
        public void WhereNothingScoresAnimalTheOutlineIsEmpty()
        {
            using var model = RedAnimalModel();
            using var picture = Field(3024, 2016);

            var outline = AnimalOutline.Find(model, picture, PlaceOf(3024, 2016, BoxAround(1512, 1008)), RotateMode.None)!;

            outline.Cells.Should().NotContain(true);
            outline.BodySize.Should().Be(0);
            outline.Square.Should().Be(new Rectangle(1041, 537, 900, 900));
        }

        // Two animals: the one under the AF points in focus, else under the AF area, else the one nearest to the AF area
        [TestCase("points", 1533, 147, 1134)]
        [TestCase("area", 180, 432, 900)]
        [TestCase("nearest", 180, 432, 900)]
        public void TheAnimalAtTheAfPlaceIsOutlined(string seeds, int x, int y, int side)
        {
            using var model = RedAnimalModel();
            using var picture = Field(3024, 2016, new Rectangle(420, 588, 420, 588), new Rectangle(1680, 420, 840, 588));
            var place = seeds switch
            {
                "points" => PlaceOf(3024, 2016, BoxAround(630, 882), [BoxAround(2100, 714), BoxAround(2200, 714)]),
                "area" => PlaceOf(3024, 2016, BoxAround(630, 882)),
                _ => PlaceOf(3024, 2016, BoxAround(1000, 1500)),
            };

            var outline = AnimalOutline.Find(model, picture, place, RotateMode.None)!;

            outline.Square.Should().Be(new Rectangle(x, y, side, side));
        }

        // A small animal at the AF area, 168 pixels square, its square of 900 reaching into a larger one beside it, whose part
        // there scores more than the small one: the closer look keeps to the first look's piece
        [Test]
        public void OfTwoAnimalsInTheSquareTheOneOfTheFirstLookIsOutlined()
        {
            using var model = RedAnimalModel();
            using var picture = Field(3024, 2016, new Rectangle(1260, 840, 168, 168), new Rectangle(1680, 756, 420, 420));

            var outline = AnimalOutline.Find(model, picture, PlaceOf(3024, 2016, BoxAround(1344, 924)), RotateMode.None)!;

            outline.Square.Should().Be(new Rectangle(894, 474, 900, 900));
            outline.BodySize.Should().BeCloseTo(168, 10);
            PlacesOf(outline.Cells).Should().OnlyContain(cell => cell % Cells < 100);
        }

        // A tall animal from the photo's top to its bottom, its square larger than the photo's height: what lies beyond the edges
        // is grey, which the tiny model scores as animal, but isn't the photo's
        [Test]
        public void AnAnimalAtThePhotosEdgesIsOutlinedWithinThePhoto()
        {
            using var model = RedAnimalModel();
            using var picture = Field(3024, 2016, new Rectangle(840, 0, 840, 2016));

            var outline = AnimalOutline.Find(model, picture, PlaceOf(3024, 2016, BoxAround(1260, 1008)), RotateMode.None)!;

            outline.Square.Should().Be(new Rectangle(0, -353, 2722, 2722));
            outline.BodySize.Should().BeCloseTo(1301, 20);
        }

        // An R5 Mark II's CR3, turned 180 degrees, its AF point in focus on the large animal, where the small one would be if the
        // AF point weren't turned with the picture: in the upright picture the large one from 1764, 1008 to 2604, 1596
        [Test]
        public void TheOutlineOfARawIsFoundAtItsAfPlace()
        {
            using var model = RedAnimalModel();
            byte[] full;
            using (var picture = Field(3024, 2016, new Rectangle(420, 420, 840, 588), new Rectangle(1974, 1092, 420, 420)))
            using (var stream = new MemoryStream())
            {
                picture.SaveAsJpeg(stream, new JpegEncoder { Quality = 95 });
                full = stream.ToArray();
            }
            var autofocusInfo = TestCanonAutofocus.AutofocusInfo(3024, 2016, TestCanonAutofocus.FlexibleZoneThree, 1053, 1, new TestCanonAutofocus.Point(-672, 294, 100, 100, true, true));
            var raw = Path.Combine(tempFolderPath, "animal.cr3");
            File.WriteAllBytes(raw, TestCanonAutofocus.Cr3(full, TestCanonAutofocus.MakerNote(TestCanonAutofocus.Servo, autofocusInfo), null));

            var outline = AnimalOutline.Of(model, new FileInfo(raw))!;

            outline.Square.Should().Be(new Rectangle(1617, 735, 1134, 1134));
            outline.BodySize.Should().BeCloseTo(703, 10);
        }

        [Test]
        public void TheRawOfACameraWhoseAfPlaceIsntReadHasNoOutline()
        {
            using var model = RedAnimalModel();
            var raw = Path.Combine(tempFolderPath, "animal.cr3");
            File.WriteAllBytes(raw, TestRaws.Cr3(TestRaws.Jpeg(3024, 2016, Red), 1));

            AnimalOutline.Of(model, new FileInfo(raw)).Should().BeNull();
        }
    }
}
