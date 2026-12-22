using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using AwesomeAssertions;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace FDR.Tools.Library.Test
{
    // The look at a square of a photo, with the tiny model the tests make, never the real one: its patches are their own pixels,
    // so what a look gives is worked out here; and the picture it looks at
    public class AiModelSessionTest : TempFolderTestBase
    {
        private const int Patches = 48;
        private const int Numbers = 384;

        private static readonly Rgb24 Grey = new(124, 116, 104);

        private string ModelFolder => Path.Combine(tempFolderPath, "Model");

        private AiModelState TinyModelFolder(float[] places, int numbers = Numbers, IReadOnlyDictionary<string, byte[]>? more = null)
        {
            var contents = new Dictionary<string, byte[]> { [AiModel.ModelFileName] = TestModelFolders.TinyModel(numbers), ["head.bin"] = TestModelFolders.HeadFile(places) };
            foreach (var (name, content) in more ?? new Dictionary<string, byte[]>()) contents[name] = content;
            TestModelFolders.Write(TestPlatform, ModelFolder, null, null, contents);
            var model = AiModel.Check(TestPlatform, ModelFolder);
            model.Type.Should().Be(AiModelStateType.Installed);
            return model;
        }

        private static float[] RandomPlaces(int seed, int places = Patches * Patches)
        {
            var random = new Random(seed);
            return Enumerable.Range(0, places * Numbers).Select(_ => (float)(random.NextDouble() * 0.1 - 0.05)).ToArray();
        }

        private static Image<Rgb24> RandomPicture(int width, int height, int seed)
        {
            var random = new Random(seed);
            var picture = new Image<Rgb24>(width, height);
            picture.ProcessPixelRows(rows =>
            {
                for (var y = 0; y < rows.Height; y++)
                    foreach (ref var pixel in rows.GetRowSpan(y)) pixel = new Rgb24((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256));
            });
            return picture;
        }

        // As the tiny model hands a patch's pixels on: its number k is colour k % 3 of its pixel k / 3, counted along the patch's
        // rows, scaled with the colour averages and spreads DINOv2 was trained with; then at length 1, the place's average taken
        // off, at length 1 again
        private static float[] Expected(Image<Rgb24> square, float[] places)
        {
            float[] averages = [0.485f, 0.456f, 0.406f];
            float[] spreads = [0.229f, 0.224f, 0.225f];
            int columns = square.Width / 14, rows = square.Height / 14;
            var patches = new float[columns * rows * Numbers];
            for (var row = 0; row < rows; row++)
                for (var column = 0; column < columns; column++)
                {
                    var place = row * columns + column;
                    var patch = patches.AsSpan(place * Numbers, Numbers);
                    for (var number = 0; number < Numbers; number++)
                    {
                        var pixel = square[column * 14 + number / 3 % 14, row * 14 + number / 3 / 14];
                        var color = (number % 3) switch { 0 => pixel.R, 1 => pixel.G, _ => pixel.B };
                        patch[number] = (color / 255f - averages[number % 3]) / spreads[number % 3];
                    }
                    ToLengthOne(patch);
                    for (var number = 0; number < Numbers; number++) patch[number] -= places[place * Numbers + number];
                    ToLengthOne(patch);
                }
            return patches;

            static void ToLengthOne(Span<float> numbers)
            {
                var length = (float)Math.Sqrt(numbers.ToArray().Sum(number => (double)number * number));
                for (var at = 0; at < numbers.Length; at++) numbers[at] /= length;
            }
        }

        // The summary, of 1,000s, isn't a patch
        [Test]
        public void ALookGivesEachPatchAsTheModelDescribesItWithThePlaceCorrectionTakenOff()
        {
            var places = RandomPlaces(1);
            using var model = AiModelSession.Open(TestPlatform, TinyModelFolder(places));
            using var picture = RandomPicture(900, 700, 2);
            var square = new Rectangle(100, 50, 600, 600);

            var patches = model.Look(picture, square);

            using var pixels = AiModelSession.SquareOf(picture, square);
            var expected = Expected(pixels, places);
            patches.Should().HaveCount(expected.Length);
            patches.Zip(expected, (number, wanted) => Math.Abs(number - wanted)).Max().Should().BeLessThan(1e-6f);
        }

        // The outline's first look: the frame's 72 x 48 patches, or 48 x 72 upright, with the frame's place correction of its shape
        [TestCase(1200, 800, false)]
        [TestCase(800, 1200, true)]
        public void ALookAtTheWholeFrameTakesOffTheFramesPlaceCorrection(int width, int height, bool portrait)
        {
            var (landscapePlaces, portraitPlaces) = (RandomPlaces(3, 72 * 48), RandomPlaces(4, 72 * 48));
            var frame = MemoryMarshal.AsBytes(landscapePlaces.Concat(portraitPlaces).ToArray().AsSpan()).ToArray();
            using var model = AiModelSession.Open(TestPlatform, TinyModelFolder(RandomPlaces(1), Numbers, new Dictionary<string, byte[]> { ["frame.bin"] = frame }));
            using var picture = RandomPicture(width, height, 2);

            var patches = model.LookAtFrame(picture);

            using var pixels = AiModelSession.FrameOf(picture);
            var expected = Expected(pixels, portrait ? portraitPlaces : landscapePlaces);
            patches.Should().HaveCount(72 * 48 * Numbers);
            patches.Zip(expected, (number, wanted) => Math.Abs(number - wanted)).Max().Should().BeLessThan(1e-6f);
        }

        // Halved first, then resized, as the helper that made the outline's learning set did; a photo of other proportions
        // squeezed to the size
        [TestCase(1500, 1000, 1008, 672)]
        [TestCase(1000, 1500, 672, 1008)]
        [TestCase(1600, 1200, 1008, 672)]
        [TestCase(1200, 1600, 672, 1008)]
        public void TheWholeFrameIsHalvedThenResizedBicubic(int width, int height, int frameWidth, int frameHeight)
        {
            using var picture = RandomPicture(width, height, 5);

            using var frame = AiModelSession.FrameOf(picture);

            using var expected = picture.Clone(context => context.Resize(width / 2, height / 2, KnownResamplers.Box).Resize(frameWidth, frameHeight, KnownResamplers.Bicubic));
            (frame.Width, frame.Height).Should().Be((frameWidth, frameHeight));
            var (framePixels, expectedPixels) = (new Rgb24[frameWidth * frameHeight], new Rgb24[frameWidth * frameHeight]);
            frame.CopyPixelDataTo(framePixels);
            expected.CopyPixelDataTo(expectedPixels);
            framePixels.Should().Equal(expectedPixels);
        }

        // The pixels around the head at the photo's full size, 287 to each side, with eye.bin's place correction, which follows its
        // finder
        [Test]
        public void ACloseLookTakesOffTheEyesPlaceCorrection()
        {
            var places = RandomPlaces(4, 41 * 41);
            var numbers = new float[AiModel.Finder + places.Length];
            places.CopyTo(numbers, AiModel.Finder);
            using var model = AiModelSession.Open(TestPlatform, TinyModelFolder(RandomPlaces(1), Numbers, new Dictionary<string, byte[]> { ["eye.bin"] = MemoryMarshal.AsBytes(numbers.AsSpan()).ToArray() }));
            using var picture = RandomPicture(900, 700, 2);

            var patches = model.LookClosely(picture, 400, 300);

            using var pixels = picture.Clone(context => context.Crop(new Rectangle(113, 13, 574, 574)));
            var expected = Expected(pixels, places);
            patches.Should().HaveCount(expected.Length);
            patches.Zip(expected, (number, wanted) => Math.Abs(number - wanted)).Max().Should().BeLessThan(1e-6f);
        }

        // A stopped run's looks waiting for their turn don't start, and tell it with the run's own token, which the loop takes for
        // the stop
        [Test]
        public void AStoppedRunsModelDoesntLook()
        {
            using var stop = new CancellationTokenSource();
            using var model = AiModelSession.Open(TestPlatform, TinyModelFolder(RandomPlaces(1)), stop.Token);
            using var picture = RandomPicture(700, 700, 2);
            model.LookClosely(picture, 300, 300);

            stop.Cancel();

            model.Invoking(stopped => stopped.LookClosely(picture, 300, 300)).Should().Throw<OperationCanceledException>().Which.CancellationToken.Should().Be(stop.Token);
        }

        [Test]
        public void TheSessionTellsTheModelsVersion()
        {
            var folder = TinyModelFolder(RandomPlaces(1));
            using var model = AiModelSession.Open(TestPlatform, folder with { Version = 7 });

            model.Version.Should().Be(7);
        }

        // Each finder's 384 weights and its bias
        [TestCase("outline.bin")]
        [TestCase("head.bin")]
        [TestCase("eye.bin")]
        public void EachPartScoresEachPatch(string name)
        {
            var random = new Random(6);
            var outline = Enumerable.Range(0, Numbers + 1).Select(_ => (float)(random.NextDouble() - 0.5)).ToArray();
            var patches = Enumerable.Range(0, 3 * Numbers).Select(_ => (float)(random.NextDouble() - 0.5)).ToArray();
            var content = new byte[AiModel.LearnedFiles[name]];
            MemoryMarshal.AsBytes(outline.AsSpan()).CopyTo(content);
            using var model = AiModelSession.Open(TestPlatform, TinyModelFolder(RandomPlaces(1), Numbers, new Dictionary<string, byte[]> { [name] = content }));

            var scores = name switch { "outline.bin" => model.OutlineScoresOf(patches), "head.bin" => model.HeadScoresOf(patches), _ => model.EyeScoresOf(patches) };

            var expected = Enumerable.Range(0, 3).Select(place => outline[Numbers] + Enumerable.Range(0, Numbers).Sum(number => (double)patches[place * Numbers + number] * outline[number])).ToArray();
            scores.Should().BeEquivalentTo(expected, options => options.Using<double>(context => context.Subject.Should().BeApproximately(context.Expectation, 1e-9)).WhenTypeIs<double>());
        }

        [Test]
        public void AModelGivingAnotherNumberOfNumbersIsRefused()
        {
            using var model = AiModelSession.Open(TestPlatform, TinyModelFolder(RandomPlaces(1), 380));
            using var picture = RandomPicture(100, 100, 2);

            FluentActions.Invoking(() => model.Look(picture, new Rectangle(0, 0, 100, 100)))
                .Should().Throw<InvalidDataException>().WithMessage("model.onnx gave 875900 numbers for 672 x 672 pixels; it has to give 885120.");
        }

        [Test]
        public void OnlyAnInstalledModelIsOpened()
        {
            var model = AiModel.Check(TestPlatform, ModelFolder);

            FluentActions.Invoking(() => AiModelSession.Open(TestPlatform, model))
                .Should().Throw<ArgumentException>().WithMessage($"The AI model can't be opened: Not installed in {ModelFolder}.*");
        }

        // As at a run's end
        [Test]
        public void AClosedModelDoesntLook()
        {
            var model = AiModelSession.Open(TestPlatform, TinyModelFolder(RandomPlaces(1)));
            using var picture = RandomPicture(100, 100, 2);

            model.Dispose();
            model.Dispose();

            FluentActions.Invoking(() => model.Look(picture, new Rectangle(0, 0, 100, 100))).Should().Throw<ObjectDisposedException>();
            FluentActions.Invoking(() => model.LookAtFrame(picture)).Should().Throw<ObjectDisposedException>();
        }

        // The test run's, loaded at its start from the test project's package, serves every model folder after it, as every
        // folder's has to be the same version
        [Test]
        public void OnnxRuntimeIsTheLibraryLoadedFirst()
        {
            using (AiModelSession.Open(TestPlatform, TinyModelFolder(RandomPlaces(1)))) { }

            AiModel.RuntimeLoadedFrom.Should().Be(OnnxRuntimeSetUp.RuntimePath);
            var loaded = NativeLibrary.Load(OnnxRuntimeSetUp.RuntimePath);
            NativeLibrary.Free(loaded);
            (AiModel.RuntimeFor("onnxruntime"), AiModel.RuntimeFor("onnxruntime_providers_shared")).Should().Be((loaded, IntPtr.Zero));
        }

        // Where a model folder's is looked for, on each system
        [TestCase(true, "onnxruntime.dll")]
        [TestCase(false, "libonnxruntime.so")]
        public void OnnxRuntimeIsTheModelFolders(bool windows, string name)
        {
            AiModel.RuntimePathOf(TestPlatformOn(windows), ModelFolder).Should().Be(Path.Combine(ModelFolder, name));
        }

        private static Image<Rgb24> Quarters(int width, int height, Rgb24 topLeft, Rgb24 topRight, Rgb24 bottomLeft, Rgb24 bottomRight)
        {
            var picture = new Image<Rgb24>(width, height);
            picture.ProcessPixelRows(rows =>
            {
                for (var y = 0; y < rows.Height; y++)
                {
                    var row = rows.GetRowSpan(y);
                    for (var x = 0; x < row.Length; x++) row[x] = y < height / 2 ? x < width / 2 ? topLeft : topRight : x < width / 2 ? bottomLeft : bottomRight;
                }
            });
            return picture;
        }

        private static readonly Rgb24 Red = new(255, 0, 0);
        private static readonly Rgb24 Green = new(0, 255, 0);
        private static readonly Rgb24 Blue = new(0, 0, 255);
        private static readonly Rgb24 White = new(255, 255, 255);

        [Test]
        public void ASquareIsCutWhereAskedAndResized()
        {
            using var picture = Quarters(400, 300, Red, Green, Blue, White);

            using var square = AiModelSession.SquareOf(picture, new Rectangle(100, 50, 200, 200));

            (square.Width, square.Height).Should().Be((672, 672));
            (square[100, 100], square[572, 100], square[100, 572], square[572, 572]).Should().Be((Red, Green, Blue, White));
        }

        // As the squares the head finder was learned on were made
        [Test]
        public void ASquareIsResizedBicubic()
        {
            using var picture = RandomPicture(500, 400, 3);

            using var square = AiModelSession.SquareOf(picture, new Rectangle(120, 30, 350, 350));

            using var expected = picture.Clone(context => context.Crop(new Rectangle(120, 30, 350, 350)).Resize(672, 672, KnownResamplers.Bicubic));
            var (squarePixels, expectedPixels) = (new Rgb24[672 * 672], new Rgb24[672 * 672]);
            square.CopyPixelDataTo(squarePixels);
            expected.CopyPixelDataTo(expectedPixels);
            squarePixels.Should().Equal(expectedPixels);
        }

        // Half of a square of 200 pixels beyond each edge, at 672 / 200 = 3.36 times the size
        [TestCase(-100, 50, 168, 336, 504, 336)]
        [TestCase(50, -100, 336, 168, 336, 504)]
        [TestCase(200, 50, 504, 336, 168, 336)]
        [TestCase(50, 200, 336, 504, 336, 168)]
        public void WhatLiesBeyondTheEdgeIsTheModelsAverageGrey(int left, int top, int outsideX, int outsideY, int insideX, int insideY)
        {
            using var picture = new Image<Rgb24>(300, 300, Green);

            using var square = AiModelSession.SquareOf(picture, new Rectangle(left, top, 200, 200));

            (square[outsideX, outsideY], square[insideX, insideY]).Should().Be((Grey, Green));
        }

        // 100 x 50 pixels at 3.36 times the size: 336 x 168 from (168, 252)
        [Test]
        public void ASquareLargerThanThePhotoHasItInTheMiddle()
        {
            using var picture = new Image<Rgb24>(100, 50, Green);

            using var square = AiModelSession.SquareOf(picture, new Rectangle(-50, -75, 200, 200));

            (square[336, 336], square[169, 253], square[502, 418]).Should().Be((Green, Green, Green));
            (square[100, 100], square[166, 250], square[506, 422], square[600, 600]).Should().Be((Grey, Grey, Grey, Grey));
        }

        [Test]
        public void ASquareBesideThePhotoIsAllGrey()
        {
            using var picture = new Image<Rgb24>(300, 300, Green);

            using var square = AiModelSession.SquareOf(picture, new Rectangle(500, 500, 100, 100));

            var colors = new HashSet<Rgb24>();
            square.ProcessPixelRows(rows =>
            {
                for (var y = 0; y < rows.Height; y++) foreach (var pixel in rows.GetRowSpan(y)) colors.Add(pixel);
            });
            colors.Should().Equal(Grey);
        }

        [TestCase(100, 50)]
        [TestCase(0, 0)]
        public void OnlyASquareIsLookedAt(int width, int height)
        {
            using var picture = new Image<Rgb24>(300, 300, Green);

            FluentActions.Invoking(() => AiModelSession.SquareOf(picture, new Rectangle(0, 0, width, height))).Should().Throw<ArgumentException>().WithMessage("Not a square: *");
        }

        // The RAW's largest JPEG, red on its left, blue on its right, as the camera wrote it; turned right (6) the left comes on
        // top, turned left (8) at the bottom; a mirrored one (2) is left as it is
        [TestCase(1, 64, 48, 8, 24, 56, 24)]
        [TestCase(2, 64, 48, 8, 24, 56, 24)]
        [TestCase(3, 64, 48, 56, 24, 8, 24)]
        [TestCase(6, 48, 64, 24, 8, 24, 56)]
        [TestCase(8, 48, 64, 24, 56, 24, 8)]
        public void TheRawsPictureIsTurnedUprightAsTheCameraRecordedIt(int orientation, int width, int height, int redX, int redY, int blueX, int blueY)
        {
            byte[] full;
            using (var halves = Quarters(64, 48, Red, Blue, Red, Blue))
            using (var stream = new MemoryStream())
            {
                halves.SaveAsJpeg(stream);
                full = stream.ToArray();
            }
            var raw = Path.Combine(tempFolderPath, "photo.cr3");
            File.WriteAllBytes(raw, TestRaws.Cr3(full, (ushort)orientation));

            using var picture = AiModelSession.UprightPictureOf(new FileInfo(raw));

            (picture.Width, picture.Height).Should().Be((width, height));
            picture[redX, redY].R.Should().BeGreaterThan(200);
            picture[redX, redY].B.Should().BeLessThan(60);
            picture[blueX, blueY].B.Should().BeGreaterThan(200);
            picture[blueX, blueY].R.Should().BeLessThan(60);
        }

        [Test]
        public void APictureWithoutAnOrientationIsUpright()
        {
            AiModelSession.TurnOf(new RawMetadata()).Should().Be(RotateMode.None);
        }
    }
}
