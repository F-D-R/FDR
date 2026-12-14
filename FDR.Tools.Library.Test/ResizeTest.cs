using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using AwesomeAssertions;
using NUnit.Framework.Internal;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Processing;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class ResizeTest : TempFolderTestBase
    {
        [TestCase(ResizeMethod.fit_in, 200, 200, 200, 100, false)]
        [TestCase(ResizeMethod.fit_in, 200, 200, 200, 100, true)]
        [TestCase(ResizeMethod.fit_in, 400, 100, 200, 100, false)]
        [TestCase(ResizeMethod.fit_in, 400, 100, 200, 100, true)]
        [TestCase(ResizeMethod.fit_in, 200, 100, 200, 100, false)]
        [TestCase(ResizeMethod.fit_in, 200, 100, 200, 100, true)]
        [TestCase(ResizeMethod.fit_in, 400, 400, 400, 200, false)]
        [TestCase(ResizeMethod.fit_in, 400, 400, 400, 200, true)]
        [TestCase(ResizeMethod.fit_in, 100, 100, 100, 50, false)]
        [TestCase(ResizeMethod.fit_in, 100, 100, 100, 50, true)]
        [TestCase(ResizeMethod.fit_in, 400, 50, 100, 50, false)]
        [TestCase(ResizeMethod.fit_in, 400, 50, 100, 50, true)]
        [TestCase(ResizeMethod.max_width, 200, 1, 200, 100, false)]
        [TestCase(ResizeMethod.max_width, 200, 1, 200, 100, true)]
        [TestCase(ResizeMethod.max_width, 400, 400, 400, 200, false)]
        [TestCase(ResizeMethod.max_width, 400, 400, 400, 200, true)]
        [TestCase(ResizeMethod.max_width, 100, 100, 100, 50, false)]
        [TestCase(ResizeMethod.max_width, 100, 100, 100, 50, true)]
        [TestCase(ResizeMethod.max_height, 1, 100, 200, 100, false)]
        [TestCase(ResizeMethod.max_height, 1, 100, 200, 100, true)]
        [TestCase(ResizeMethod.max_height, 400, 400, 800, 400, false)]
        [TestCase(ResizeMethod.max_height, 400, 400, 800, 400, true)]
        [TestCase(ResizeMethod.max_height, 50, 50, 100, 50, false)]
        [TestCase(ResizeMethod.max_height, 50, 50, 100, 50, true)]
        [TestCase(ResizeMethod.stretch, 400, 400, 400, 400, false)]
        [TestCase(ResizeMethod.stretch, 400, 400, 400, 400, true)]
        [TestCase(ResizeMethod.stretch, 50, 50, 50, 50, false)]
        [TestCase(ResizeMethod.stretch, 50, 50, 50, 50, true)]
        public void ResizeFileTests(ResizeMethod method, int width, int height, int newWidth, int newHeight, bool clearMetadata)
        {
            var newName = Guid.NewGuid().ToString();

            files.Add(tempFolderPath, Guid.NewGuid().ToString() + ".jpg", tempFolderPath, newName + ".jpg", null, null, null, 200, 100);

            files.CreateFiles();
            files.ForEach(f => File.Exists(f.GetSourcePath()).Should().BeTrue(f.Name));

            var config = new ResizeConfig();
            config.Should().NotBeNull();
            config.FilenamePattern = newName;
            config.ResizeMethod = method;
            config.MaxWidth = width;
            config.MaxHeight = height;
            config.ClearMetadata = clearMetadata;
            System.Action validate = () => config.Validate();
            validate.Should().NotThrow();

            var file = new FileInfo(files[0].GetSourcePath());
            file.Should().NotBeNull();

            new Resize(reporter).ResizeFile(file, files[0].GetDestPath(), config);

            files.ForEach(f => File.Exists(f.GetDestPath()).Should().Be(f.Keep, f.Name));

            var info = Image.Identify(files[0].GetDestPath());
            info.Should().NotBeNull();
            info.Width.Should().Be(newWidth, $"Width should be {newWidth}");
            info.Height.Should().Be(newHeight, $"Height should be {newHeight}");
            var exifProfile = info.Metadata.ExifProfile;
            if (clearMetadata)
                exifProfile.Should().BeNull();
            else
            {
                exifProfile.Should().NotBeNull();
                IExifValue<string>? exif;
                exifProfile.TryGetValue<string>(ExifTag.DateTimeOriginal, out exif).Should().BeTrue();
                exif.Should().NotBeNull();
            }
        }

        [Test]
        public void ResizeFilesInFolderTests()
        {
            var name1 = Guid.NewGuid().ToString();
            var name2 = Guid.NewGuid().ToString();

            files.Add(tempFolderPath, name1 + ".jpg", tempFolderPath, name1 + "_resized.jpg", null, null, null, 200, 100);
            files.Add(tempFolderPath, name2 + ".jpg", tempFolderPath, name2 + "_resized.jpg", null, null, null, 300, 400);

            files.CreateFiles();
            files.ForEach(f => File.Exists(f.GetSourcePath()).Should().BeTrue(f.Name));

            var config = new ResizeConfig();
            config.Should().NotBeNull();
            System.Action validate = () => config.Validate();
            config.FileFilter = "*.jpg";
            config.FilenamePattern = "{name}_resized";
            config.ResizeMethod = ResizeMethod.stretch;
            config.MaxWidth = 50;
            config.MaxHeight = 50;
            config.ClearMetadata = true;
            validate.Should().NotThrow();

            new Resize(reporter).ResizeFilesInFolder(tempFolder, config);

            files.Validate();
            files.ValidateImageSize(50, 50);
        }

        [Test]
        public void ResizeFilesInFolderTests2()
        {
            var name1 = Guid.NewGuid().ToString();
            var name2 = Guid.NewGuid().ToString();

            files.Add(tempFolderPath, name1 + ".jpg", Path.Combine(tempFolderPath, "resized2"), name1 + ".jpg", null, null, null, 200, 100);
            files.Add(tempFolderPath, name2 + ".jpg", Path.Combine(tempFolderPath, "resized2"), name2 + ".jpg", null, null, null, 300, 400);

            files.CreateFiles();
            files.ForEach(f => File.Exists(f.GetSourcePath()).Should().BeTrue(f.Name));

            var config = new ResizeConfig();
            config.Should().NotBeNull();
            System.Action validate = () => config.Validate();
            config.FileFilter = "*.jpg";
            config.FilenamePattern = "resized2/{name}";
            config.ResizeMethod = ResizeMethod.stretch;
            config.MaxWidth = 50;
            config.MaxHeight = 50;
            config.ClearMetadata = true;
            validate.Should().NotThrow();

            new Resize(reporter).ResizeFilesInFolder(tempFolder, config);

            files.Validate();
            files.ValidateImageSize(50, 50);
        }

        [Test]
        public void ResizeFilesInFolderTests3()
        {
            var name1 = Guid.NewGuid().ToString();
            var name2 = Guid.NewGuid().ToString();

            files.Add(tempFolderPath, name1 + ".jpg", Path.Combine(tempFolderPath, "resized3"), name1 + "_small.jpg", null, null, null, 200, 100);
            files.Add(tempFolderPath, name2 + ".jpg", Path.Combine(tempFolderPath, "resized3"), name2 + "_small.jpg", null, null, null, 300, 400);

            files.CreateFiles();
            files.ForEach(f => File.Exists(f.GetSourcePath()).Should().BeTrue(f.Name));

            var config = new ResizeConfig();
            config.Should().NotBeNull();
            System.Action validate = () => config.Validate();
            config.FileFilter = "*.jpg";
            config.FilenamePattern = "resized3/{name}_small";
            config.ResizeMethod = ResizeMethod.stretch;
            config.MaxWidth = 50;
            config.MaxHeight = 50;
            config.ClearMetadata = true;
            validate.Should().NotThrow();

            new Resize(reporter).ResizeFilesInFolder(tempFolder, config);

            files.Validate();
            files.ValidateImageSize(50, 50);
        }

        [Test]
        public void ResizeFilesInFolderWithInvalidImageStopOnErrorFalse()
        {
            // The invalid image comes first, the valid one is still resized
            File.WriteAllText(Path.Combine(tempFolderPath, "aaa.jpg"), "not an image");
            files.Add(tempFolderPath, "bbb.jpg", Path.Combine(tempFolderPath, "resized4"), "bbb.jpg", null, null, null, 200, 100);
            files.CreateFiles();

            var config = new ResizeConfig();
            config.FileFilter = "*.jpg";
            config.FilenamePattern = "resized4/{name}";
            config.ResizeMethod = ResizeMethod.stretch;
            config.MaxWidth = 50;
            config.MaxHeight = 50;
            config.ClearMetadata = true;
            config.StopOnError = false;

            new Resize(reporter).ResizeFilesInFolder(tempFolder, config);

            files.Validate();
            files.ValidateImageSize(50, 50);
            File.Exists(Path.Combine(tempFolderPath, "resized4", "aaa.jpg")).Should().BeFalse();
            reporter.Of(MessageType.Error).Should().ContainSingle().Which.Should().StartWith("Failed to resize aaa.jpg, skipping it: ");
        }

        [Test]
        public void ResizeFilesInFolderWithInvalidImageStopOnErrorTrue()
        {
            // The run stops with the error of the invalid image. The images are resized in parallel,
            // so the ones already started at the same time (here bbb.jpg) can still finish.
            File.WriteAllText(Path.Combine(tempFolderPath, "aaa.jpg"), "not an image");
            files.Add(tempFolderPath, "bbb.jpg", Path.Combine(tempFolderPath, "resized5"), "bbb.jpg", null, null, null, 200, 100);
            files.CreateFiles();

            var config = new ResizeConfig();
            config.FileFilter = "*.jpg";
            config.FilenamePattern = "resized5/{name}";
            config.ResizeMethod = ResizeMethod.stretch;
            config.MaxWidth = 50;
            config.MaxHeight = 50;
            config.ClearMetadata = true;

            System.Action resize = () => new Resize(reporter).ResizeFilesInFolder(tempFolder, config);
            resize.Should().Throw<Exception>();
        }

        [Test]
        public void ResizeFilesInFolderWithTifIntoSubfolder()
        {
            // The TIF is saved as JPG, in the folder given by the pattern like the JPG
            using (var image = new Image<Rgb24>(200, 100))
                image.SaveAsTiff(Path.Combine(tempFolderPath, "aaa.TIF"));
            files.Add(tempFolderPath, "bbb.jpg", Path.Combine(tempFolderPath, "resized6"), "bbbtv.jpg", null, null, null, 200, 100);
            files.CreateFiles();

            var config = new ResizeConfig();
            config.FileFilter = "*.JPG|*.TIF";
            config.FilenamePattern = "resized6/{name}tv";
            config.ResizeMethod = ResizeMethod.stretch;
            config.MaxWidth = 50;
            config.MaxHeight = 50;
            config.ClearMetadata = true;

            new Resize(reporter).ResizeFilesInFolder(tempFolder, config);

            files.Validate();
            files.ValidateImageSize(50, 50);
            File.Exists(Path.Combine(tempFolderPath, "resized6", "aaatv.jpg")).Should().BeTrue();
            File.Exists(Path.Combine(tempFolderPath, "aaatv.jpg")).Should().BeFalse();
        }

        [TestCase("a.TIF", CharacterCasing.unchanged, "a.jpg")]
        [TestCase("a.tif", CharacterCasing.upper, "a.JPG")]
        [TestCase("a.TIF", CharacterCasing.lower, "a.jpg")]
        [TestCase("a.JPEG", CharacterCasing.unchanged, "a.JPG")]
        [TestCase("a.jpeg", CharacterCasing.unchanged, "a.jpg")]
        [TestCase("a.jpeg", CharacterCasing.upper, "a.JPG")]
        [TestCase("a.JPEG", CharacterCasing.lower, "a.jpg")]
        [TestCase("a.JPG", CharacterCasing.unchanged, "a.JPG")]
        [TestCase("a.jpg", CharacterCasing.unchanged, "a.jpg")]
        [TestCase("a.JPG", CharacterCasing.lower, "a.jpg")]
        [TestCase("a.jpg", CharacterCasing.upper, "a.JPG")]
        public void TheResizedJpgsExtensionHasTheConfigurationsCase(string photo, CharacterCasing extensionCase, string resized)
        {
            // A resize makes a JPG of whatever photo it's given, so its extension is .JPG or .jpg: upper makes .JPG, lower .jpg,
            // unchanged keeps a JPG's case and makes .jpg of any other photo, as that has no JPG extension of its own to keep
            var folderPath = Path.Combine(tempFolderPath, Guid.NewGuid().ToString());
            Directory.CreateDirectory(folderPath);
            using (var image = new Image<Rgb24>(20, 10))
            {
                if (Path.GetExtension(photo).Equals(".tif", StringComparison.OrdinalIgnoreCase))
                    image.SaveAsTiff(Path.Combine(folderPath, photo));
                else
                    image.SaveAsJpeg(Path.Combine(folderPath, photo));
            }

            new Resize(reporter).ResizeFilesInFolder(new DirectoryInfo(folderPath), new ResizeConfig() { FileFilter = "*.*", FilenamePattern = "resized/{name}", MaxWidth = 10, MaxHeight = 10, ExtensionCase = extensionCase });

            Directory.GetFiles(Path.Combine(folderPath, "resized")).Select(f => Path.GetFileName(f)).Should().Equal(resized);
        }

        [Test]
        public void ResizeFilesInFolderWithCounter()
        {
            // The files are resized in parallel, but the counter follows the order of the names:
            // aaa (200 wide) gets 1, bbb (300 wide) gets 2, and so on
            var names = new[] { "aaa", "bbb", "ccc", "ddd", "eee", "fff" };
            for (int n = 0; n < names.Length; n++)
                files.Add(tempFolderPath, names[n] + ".jpg", Path.Combine(tempFolderPath, "resized8"), $"{n + 1}.jpg", null, null, null, 200 + 100 * n, 100);
            files.CreateFiles();

            var config = new ResizeConfig();
            config.FileFilter = "*.jpg";
            config.FilenamePattern = "resized8/{counter:1}";
            config.ResizeMethod = ResizeMethod.max_height;
            config.MaxWidth = 1000;
            config.MaxHeight = 50;

            new Resize(reporter).ResizeFilesInFolder(tempFolder, config);

            for (int n = 0; n < names.Length; n++)
                Image.Identify(Path.Combine(tempFolderPath, "resized8", $"{n + 1}.jpg")).Width.Should().Be(100 + 50 * n, names[n]);
        }

        // default keeps what the source JPG has; any other value is what the resized JPG gets
        [TestCase(JpegColorType.YCbCrRatio420, JpgColorType.@default, JpegColorType.YCbCrRatio420)]
        [TestCase(JpegColorType.YCbCrRatio444, JpgColorType.@default, JpegColorType.YCbCrRatio444)]
        [TestCase(JpegColorType.YCbCrRatio420, JpgColorType.ycbcr_444, JpegColorType.YCbCrRatio444)]
        [TestCase(JpegColorType.YCbCrRatio444, JpgColorType.ycbcr_420, JpegColorType.YCbCrRatio420)]
        [TestCase(JpegColorType.YCbCrRatio420, JpgColorType.luminance, JpegColorType.Luminance)]
        public void TheResizedJpgHasTheColorTypeOfTheConfig(JpegColorType source, JpgColorType setting, JpegColorType expected)
        {
            using (var image = new Image<Rgb24>(200, 100, new Rgb24(200, 120, 40)))
                image.SaveAsJpeg(Path.Combine(tempFolderPath, "aaa.jpg"), new JpegEncoder() { ColorType = source });

            new Resize(reporter).ResizeFilesInFolder(tempFolder, new ResizeConfig() { FileFilter = "*.jpg", FilenamePattern = "resized13/{name}", MaxWidth = 50, MaxHeight = 50, JpgColorType = setting });

            Image.Identify(Path.Combine(tempFolderPath, "resized13", "aaa.jpg")).Metadata.GetJpegMetadata().ColorType.Should().Be(expected);
        }

        [Test]
        public void EveryJpgColorTypeIsOneOfTheEncoder()
        {
            // Each value but default is a different one of the encoder's, and every one of the encoder's can be chosen
            Enum.GetValues<JpgColorType>().Where(type => type != JpgColorType.@default).Select(type => Resize.EncoderColorTypeOf(type))
                .Should().BeEquivalentTo(Enum.GetValues<JpegColorType>().Select(type => (JpegColorType?)type));
            Resize.EncoderColorTypeOf(JpgColorType.@default).Should().BeNull();
        }

        // The source's profile calls its red pixels green (see TestColorProfile): kept, they stay red with the profile next to
        // them; converted, they're green in sRGB and the profile is gone. With ClearMetadata the profile is always converted,
        // or the cleared profile would leave the colors wrong.
        [TestCase(ColorProfileHandling.preserve, false, false)]
        [TestCase(ColorProfileHandling.compact, false, false)]
        [TestCase(ColorProfileHandling.convert, false, true)]
        [TestCase(ColorProfileHandling.preserve, true, true)]
        [TestCase(ColorProfileHandling.compact, true, true)]
        [TestCase(ColorProfileHandling.convert, true, true)]
        public void TheColorProfileIsHandledAsConfigured(ColorProfileHandling handling, bool clearMetadata, bool converted)
        {
            using (var image = new Image<Rgb24>(64, 64, new Rgb24(220, 30, 30)))
            {
                image.Metadata.IccProfile = new SixLabors.ImageSharp.Metadata.Profiles.Icc.IccProfile(TestColorProfile.SwappedRedAndGreen());
                image.SaveAsJpeg(Path.Combine(tempFolderPath, "aaa.jpg"), new JpegEncoder() { Quality = 95 });
            }

            new Resize(reporter).ResizeFilesInFolder(tempFolder, new ResizeConfig() { FileFilter = "*.jpg", FilenamePattern = "resized14/{name}", MaxWidth = 32, MaxHeight = 32, ColorProfileHandling = handling, ClearMetadata = clearMetadata });

            using var output = Image.Load<Rgb24>(Path.Combine(tempFolderPath, "resized14", "aaa.jpg"));
            var pixel = output[16, 16];
            (pixel.G > pixel.R).Should().Be(converted, $"the pixel is {pixel}");
            (output.Metadata.IccProfile != null).Should().Be(!converted && !clearMetadata, "a kept profile goes with the image");
        }

        // A camera stores a portrait shot lying, with the orientation saying how to turn it to show it (6 a quarter clockwise,
        // 8 a quarter counterclockwise, 3 upside down). The resized image stands upright without it, so it also stands with its
        // metadata cleared, and it fits the box as it's shown: lying, 120 x 80 would fit 90 x 60 as 90 x 60, shown 60 x 90.
        // Its stored top-left corner is red, to see where the turn took it. The last case is already the box's size once
        // upright, so it isn't resized, only turned.
        [TestCase((ushort)1, 90, 60, 90, 60, false)]
        [TestCase((ushort)1, 90, 60, 90, 60, true)]
        [TestCase((ushort)3, 90, 60, 90, 60, false)]
        [TestCase((ushort)3, 90, 60, 90, 60, true)]
        [TestCase((ushort)6, 90, 60, 40, 60, false)]
        [TestCase((ushort)6, 90, 60, 40, 60, true)]
        [TestCase((ushort)8, 90, 60, 40, 60, false)]
        [TestCase((ushort)8, 90, 60, 40, 60, true)]
        [TestCase((ushort)6, 80, 120, 80, 120, false)]
        public void APhotoIsResizedUprightAsItsOrientationShowsIt(ushort orientation, int maxWidth, int maxHeight, int width, int height, bool clearMetadata)
        {
            using (var image = new Image<Rgb24>(120, 80, new Rgb24(128, 128, 128)))
            {
                for (int y = 0; y < 30; y++)
                    for (int x = 0; x < 30; x++)
                        image[x, y] = new Rgb24(230, 20, 20);
                var exif = new ExifProfile();
                exif.SetValue(ExifTag.Orientation, orientation);
                exif.SetValue(ExifTag.DateTimeOriginal, "2026:01:10 14:13:33");
                image.Metadata.ExifProfile = exif;
                image.SaveAsJpeg(Path.Combine(tempFolderPath, "aaa.jpg"), new JpegEncoder() { Quality = 95 });
            }

            new Resize(reporter).ResizeFilesInFolder(tempFolder, new ResizeConfig() { FileFilter = "*.jpg", FilenamePattern = "resized18/{name}", MaxWidth = maxWidth, MaxHeight = maxHeight, ClearMetadata = clearMetadata });

            using var output = Image.Load<Rgb24>(Path.Combine(tempFolderPath, "resized18", "aaa.jpg"));
            output.Width.Should().Be(width);
            output.Height.Should().Be(height);
            var corners = new[] { (0, 0), (width - 1, 0), (0, height - 1), (width - 1, height - 1) };
            var redCorner = orientation switch { 1 => (0, 0), 3 => (width - 1, height - 1), 6 => (width - 1, 0), _ => (0, height - 1) };
            foreach (var (x, y) in corners)
            {
                var pixel = output[Math.Clamp(x, 2, width - 3), Math.Clamp(y, 2, height - 3)];
                (pixel.R > 180 && pixel.G < 80).Should().Be((x, y) == redCorner, $"the corner at {x}, {y} is {pixel}");
            }
            if (clearMetadata)
                output.Metadata.ExifProfile.Should().BeNull();
            else
            {
                output.Metadata.ExifProfile.Should().NotBeNull();
                var turned = output.Metadata.ExifProfile!.TryGetValue(ExifTag.Orientation, out var left);
                (!turned || left!.Value == 1).Should().BeTrue("a viewer mustn't turn it again");
                output.Metadata.ExifProfile.TryGetValue(ExifTag.DateTimeOriginal, out _).Should().BeTrue("the rest of the EXIF stays");
            }
        }

        [Test]
        public void EveryColorProfileHandlingIsTheDecodersOfTheSameName()
        {
            // As configured without ClearMetadata, every one of the decoder's can be chosen; with it, always convert
            Enum.GetValues<ColorProfileHandling>().Select(handling => Resize.DecoderColorProfileHandlingOf(new ResizeConfig() { ColorProfileHandling = handling }).ToString().ToLowerInvariant())
                .Should().Equal(Enum.GetNames<ColorProfileHandling>());
            Enum.GetNames<SixLabors.ImageSharp.Formats.ColorProfileHandling>().Select(name => name.ToLowerInvariant()).Should().BeEquivalentTo(Enum.GetNames<ColorProfileHandling>());
            Enum.GetValues<ColorProfileHandling>().Select(handling => Resize.DecoderColorProfileHandlingOf(new ResizeConfig() { ColorProfileHandling = handling, ClearMetadata = true }))
                .Should().OnlyContain(handling => handling == SixLabors.ImageSharp.Formats.ColorProfileHandling.Convert);
        }

        // Black and white stripes, one pixel wide, made 3 times smaller: nearest neighbor takes single pixels, so the result stays
        // black and white, while bicubic blends each with its neighbors into gray
        [TestCase(ResizeSampler.nearest_neighbor, false)]
        [TestCase(ResizeSampler.bicubic, true)]
        public void TheResizeUsesTheSamplerOfTheConfig(ResizeSampler sampler, bool gray)
        {
            using (var image = new Image<Rgb24>(90, 90))
            {
                for (int y = 0; y < 90; y++)
                    for (int x = 0; x < 90; x++)
                        image[x, y] = x % 2 == 0 ? new Rgb24(0, 0, 0) : new Rgb24(255, 255, 255);
                image.SaveAsPng(Path.Combine(tempFolderPath, "aaa.png"));
            }

            new Resize(reporter).ResizeFilesInFolder(tempFolder, new ResizeConfig() { FileFilter = "*.png", FilenamePattern = "resized15/{name}", ResizeMethod = ResizeMethod.stretch, MaxWidth = 30, MaxHeight = 30, ResizeSampler = sampler, JpgQuality = 100, JpgColorType = JpgColorType.ycbcr_444 });

            using var output = Image.Load<Rgb24>(Path.Combine(tempFolderPath, "resized15", "aaa.jpg"));
            var grayPixels = 0;
            for (int y = 0; y < 30; y++)
                for (int x = 0; x < 30; x++)
                    if (output[x, y].R is > 64 and < 192) grayPixels++;
            (grayPixels > 450).Should().Be(gray, $"{grayPixels} of the 900 pixels are gray");
        }

        [Test]
        public void EveryResizeSamplerIsTheResizesOfTheSameName()
        {
            // Each value is the known resampler of its name (without the underscores), and every known one can be chosen
            var known = typeof(KnownResamplers).GetProperties().ToDictionary(property => property.Name.ToLowerInvariant(), property => property.GetValue(null));
            Enum.GetNames<ResizeSampler>().Select(name => name.Replace("_", "")).Should().BeEquivalentTo(known.Keys);
            foreach (var sampler in Enum.GetValues<ResizeSampler>())
                Resize.SamplerOf(sampler).Should().BeSameAs(known[sampler.ToString().Replace("_", "")], sampler.ToString());
            Resize.SamplerOf(ResizeSampler.bicubic).Should().BeSameAs(new ResizeOptions().Sampler, "the resize's own default");
        }

        // A step from gray 100 to gray 150, made smaller with the triangle filter, which never overshoots: without
        // sharpening every pixel stays between the two grays, while sharpening makes the step steeper, so its sides overshoot
        [TestCase(Sharpening.none, false)]
        [TestCase(Sharpening.gaussian, true)]
        public void TheResizedImageIsSharpenedAsConfigured(Sharpening sharpening, bool overshoots)
        {
            using (var image = new Image<Rgb24>(64, 32))
            {
                for (int y = 0; y < 32; y++)
                    for (int x = 0; x < 64; x++)
                    {
                        var gray = (byte)(x < 32 ? 100 : 150);
                        image[x, y] = new Rgb24(gray, gray, gray);
                    }
                image.SaveAsPng(Path.Combine(tempFolderPath, "aaa.png"));
            }

            new Resize(reporter).ResizeFilesInFolder(tempFolder, new ResizeConfig() { FileFilter = "*.png", FilenamePattern = "resized16/{name}", ResizeMethod = ResizeMethod.stretch, MaxWidth = 32, MaxHeight = 16, ResizeSampler = ResizeSampler.triangle, Sharpening = sharpening, JpgQuality = 100, JpgColorType = JpgColorType.ycbcr_444 });

            using var output = Image.Load<Rgb24>(Path.Combine(tempFolderPath, "resized16", "aaa.jpg"));
            int lowest = 255, highest = 0;
            for (int x = 0; x < 32; x++)
            {
                lowest = Math.Min(lowest, output[x, 8].R);
                highest = Math.Max(highest, output[x, 8].R);
            }
            (lowest < 95 || highest > 155).Should().Be(overshoots, $"the row goes from {lowest} to {highest}");
        }

        [Test]
        public void ResizeFilesInFolderWithAutoCounter()
        {
            // {counter:auto} has as many digits as the number of files, as in Rename: 12 files get 01 to 12, in the order of the
            // names; the configuration keeps its pattern
            for (int n = 1; n <= 12; n++)
                files.Add(tempFolderPath, $"p{n:D2}.jpg", Path.Combine(tempFolderPath, "resized9"), $"{n:D2}.jpg", null, null, null, 20, 10);
            files.CreateFiles();

            var config = new ResizeConfig();
            config.FileFilter = "*.jpg";
            config.FilenamePattern = "resized9/{counter:auto}";
            config.ResizeMethod = ResizeMethod.stretch;
            config.MaxWidth = 10;
            config.MaxHeight = 5;

            new Resize(reporter).ResizeFilesInFolder(tempFolder, config);

            files.Validate();
            Directory.GetFiles(Path.Combine(tempFolderPath, "resized9")).Should().HaveCount(12);
            config.FilenamePattern.Should().Be("resized9/{counter:auto}");
        }

        [Test]
        public void APhotoMarkedInvalidIsntResized()
        {
            // Its picture may be damaged, which a resized copy would show under a clean name, as a new, whole file: it's skipped
            // with a warning, and keeps its number, so the others get the same names when it's resized after a restore
            files.Add(tempFolderPath, "a.jpg", Path.Combine(tempFolderPath, "resized17"), "1.jpg", null, null, null, 20, 10);
            files.Add(tempFolderPath, "b_invalid.jpg", tempFolderPath, "b_invalid.jpg", null, null, null, 20, 10);
            files.Add(tempFolderPath, "c.jpg", Path.Combine(tempFolderPath, "resized17"), "3.jpg", null, null, null, 20, 10);
            files.CreateFiles();

            new Resize(reporter).ResizeFilesInFolder(tempFolder, new ResizeConfig() { FileFilter = "*.jpg", FilenamePattern = "resized17/{counter:1}", ResizeMethod = ResizeMethod.stretch, MaxWidth = 10, MaxHeight = 5 });

            files.Validate();
            Directory.GetFiles(Path.Combine(tempFolderPath, "resized17")).Select(f => Path.GetFileName(f)).Should().BeEquivalentTo("1.jpg", "3.jpg");
            reporter.Of(MessageType.Warning).Should().Equal("b_invalid.jpg is marked _invalid, so it isn't resized: its picture may be damaged.");
            reporter.Of(MessageType.Error).Should().BeEmpty();
        }

        [Test]
        public void ResizeFilesInFolderInPlaceWithoutForce()
        {
            // Without force the source isn't overwritten
            files.Add(tempFolderPath, "aaa.jpg", tempFolderPath, "aaa.jpg", null, null, null, 200, 100);
            files.CreateFiles();

            var config = new ResizeConfig();
            config.FileFilter = "*.jpg";
            config.FilenamePattern = "{name}";
            config.ResizeMethod = ResizeMethod.stretch;
            config.MaxWidth = 50;
            config.MaxHeight = 50;

            System.Action resize = () => new Resize(reporter).ResizeFilesInFolder(tempFolder, config);
            resize.Should().Throw<IOException>();

            var info = Image.Identify(Path.Combine(tempFolderPath, "aaa.jpg"));
            info.Width.Should().Be(200);
            info.Height.Should().Be(100);
        }

        [Test]
        public void ResizeFilesInFolderInPlaceWithForce()
        {
            // With force the source is replaced by the resized image
            files.Add(tempFolderPath, "aaa.jpg", tempFolderPath, "aaa.jpg", null, null, null, 200, 100);
            files.CreateFiles();

            var config = new ResizeConfig();
            config.FileFilter = "*.jpg";
            config.FilenamePattern = "{name}";
            config.ResizeMethod = ResizeMethod.stretch;
            config.MaxWidth = 50;
            config.MaxHeight = 50;
            config.ClearMetadata = true;

            new Resize(reporter).ResizeFilesInFolder(tempFolder, config, null, true);

            files.ValidateImageSize(50, 50);
        }

        [Test]
        public void ResizeFilesInFolderWithExistingOutputStopOnErrorFalse()
        {
            // The existing output of aaa.jpg is kept, bbb.jpg is still resized
            files.Add(tempFolderPath, "aaa.jpg", Path.Combine(tempFolderPath, "resized7"), "aaa.jpg", null, null, null, 200, 100);
            files.Add(tempFolderPath, "bbb.jpg", Path.Combine(tempFolderPath, "resized7"), "bbb.jpg", null, null, null, 200, 100);
            files.CreateFiles();
            var existingOutput = Path.Combine(tempFolderPath, "resized7", "aaa.jpg");
            Directory.CreateDirectory(Path.GetDirectoryName(existingOutput)!);
            File.WriteAllText(existingOutput, "earlier output");

            var config = new ResizeConfig();
            config.FileFilter = "*.jpg";
            config.FilenamePattern = "resized7/{name}";
            config.ResizeMethod = ResizeMethod.stretch;
            config.MaxWidth = 50;
            config.MaxHeight = 50;
            config.StopOnError = false;

            new Resize(reporter).ResizeFilesInFolder(tempFolder, config);

            File.ReadAllText(existingOutput).Should().Be("earlier output");
            var info = Image.Identify(Path.Combine(tempFolderPath, "resized7", "bbb.jpg"));
            info.Width.Should().Be(50);
            info.Height.Should().Be(50);
            Directory.GetFiles(Path.Combine(tempFolderPath, "resized7")).Select(f => Path.GetFileName(f)).Should().BeEquivalentTo("aaa.jpg", "bbb.jpg");
        }

        [Test]
        public void AnImageThatCantGetItsNameLeavesNothingBehind()
        {
            // A folder has the output's name, which only the end of the resize finds, when the image is written already under its
            // temporary name: the resize fails, and the temporary file is deleted
            files.Add(tempFolderPath, "aaa.jpg", tempFolderPath, "aaa.jpg", null, null, null, 200, 100);
            files.CreateFiles();
            Directory.CreateDirectory(Path.Combine(tempFolderPath, "resized12", "aaa.jpg"));

            new Resize(reporter).ResizeFilesInFolder(tempFolder, new ResizeConfig() { FileFilter = "*.jpg", FilenamePattern = "resized12/{name}", ResizeMethod = ResizeMethod.stretch, MaxWidth = 50, MaxHeight = 50, StopOnError = false });

            reporter.Of(MessageType.Error).Should().ContainSingle().Which.Should().StartWith("Failed to resize aaa.jpg, skipping it: ");
            Directory.GetFiles(Path.Combine(tempFolderPath, "resized12")).Should().BeEmpty();
        }

        [Test]
        public void TheLeftoverOfAResizeCutOffIsReplaced()
        {
            // A resize cut off while it wrote (a lost connection, a crash) left its temporary file, never the output's name: the
            // next run writes over it, gives the output its name, and leaves nothing else
            files.Add(tempFolderPath, "aaa.jpg", Path.Combine(tempFolderPath, "resized10"), "aaa.jpg", null, null, null, 200, 100);
            files.CreateFiles();
            Directory.CreateDirectory(Path.Combine(tempFolderPath, "resized10"));
            File.WriteAllText(Path.Combine(tempFolderPath, "resized10", ".aaa.jpg" + Resize.TemporaryEnd), "cut off");

            new Resize(reporter).ResizeFilesInFolder(tempFolder, new ResizeConfig() { FileFilter = "*.jpg", FilenamePattern = "resized10/{name}", ResizeMethod = ResizeMethod.stretch, MaxWidth = 50, MaxHeight = 50 });

            Directory.GetFiles(Path.Combine(tempFolderPath, "resized10")).Select(f => Path.GetFileName(f)).Should().Equal("aaa.jpg");
            Image.Identify(Path.Combine(tempFolderPath, "resized10", "aaa.jpg")).Width.Should().Be(50);
        }

        [Test]
        public void TheLeftoverOfAResizeCutOffIsntAPhoto()
        {
            // Not even for a resize that takes every file of the folder: a leftover in it isn't resized
            files.Add(tempFolderPath, "aaa.jpg", Path.Combine(tempFolderPath, "resized11"), "aaa.jpg", null, null, null, 200, 100);
            files.CreateFiles();
            File.WriteAllText(Path.Combine(tempFolderPath, ".bbb.jpg" + Resize.TemporaryEnd), "cut off");

            new Resize(reporter).ResizeFilesInFolder(tempFolder, new ResizeConfig() { FileFilter = "*.*", FilenamePattern = "resized11/{name}", ResizeMethod = ResizeMethod.stretch, MaxWidth = 50, MaxHeight = 50 });

            Directory.GetFiles(Path.Combine(tempFolderPath, "resized11")).Select(f => Path.GetFileName(f)).Should().Equal("aaa.jpg");
            reporter.Of(MessageType.Error).Should().BeEmpty();
        }

        [Test]
        public void ResizeFilesInFolderStopsWhenCancelled()
        {
            // Cancelled when the second image starts: the images already being resized finish, no new ones start
            for (int n = 1; n <= 24; n++)
                files.Add(tempFolderPath, $"{n:00}.jpg", Path.Combine(tempFolderPath, "resized9"), $"{n:00}.jpg", null, null, null, 200, 100);
            files.CreateFiles();

            var config = new ResizeConfig();
            config.FileFilter = "*.jpg";
            config.FilenamePattern = "resized9/{name}";
            config.ResizeMethod = ResizeMethod.stretch;
            config.MaxWidth = 50;
            config.MaxHeight = 50;

            using var tokenSource = new CancellationTokenSource();
            reporter.CancelAt(tokenSource, "Resizing file ", 2);
            System.Action resize = () => new Resize(reporter).ResizeFilesInFolder(tempFolder, config, null, false, tokenSource.Token);
            resize.Should().Throw<OperationCanceledException>().WithMessage("Resize cancelled after * of 24 files!*");

            // Fewer images were resized, and every one that was is complete
            var resized = Directory.GetFiles(Path.Combine(tempFolderPath, "resized9"));
            resized.Length.Should().BeLessThan(24);
            foreach (var file in resized)
                Image.Identify(file).Width.Should().Be(50, file);
        }

        [Test]
        public void TheStartLineTellsTheSizeAndThePattern()
        {
            // As Rename's tells its pattern, so the output tells which configuration ran, e.g. of several resizes of a folder: the
            // size as the web shows it next to the configuration's name, and the pattern, quoted as it may hold spaces
            files.Add(tempFolderPath, "a.jpg", Path.Combine(tempFolderPath, "small"), "a.jpg", null, null, null, 200, 100);
            files.CreateFiles();
            var config = new ResizeConfig() { FileFilter = "*.jpg", FilenamePattern = "small/{name}", ResizeMethod = ResizeMethod.max_width, MaxWidth = 100, MaxHeight = 100 };

            new Resize(reporter).ResizeFilesInFolder(tempFolder, config);

            reporter.Of(MessageType.Info).Should().Contain($"Resizing *.jpg files in {tempFolderPath} (Max width 100) to \"small/{{name}}\"");
            files.Validate();
        }
    }
}
