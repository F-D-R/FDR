using System;
using System.IO;
using AwesomeAssertions;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.Metadata.Profiles.Iptc;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace FDR.Tools.Library.Test
{
    [Platform("Win")]
    public class LibraryPhotoTest : TempFolderTestBase
    {
        private static readonly Rgb24 Red = new(200, 20, 20);
        private static readonly Rgb24 Blue = new(20, 20, 200);
        private static readonly Rgb24 Green = new(20, 200, 20);

        private AppConfig configurations = null!;

        public override void SetUp()
        {
            base.SetUp();
            configurations = new AppConfig();
            configurations.Variables["library"] = tempFolderPath;
        }

        private string LibraryPath => Path.Combine(tempFolderPath, "library.db");

        private string FolderPath => Path.Combine(tempFolderPath, "Photos", "2024", "RAW");

        private string PathOf(string name) => Path.Combine(FolderPath, name);

        // Into the library's folder 2024/RAW, with its content if it has one. Returns its number in the library.
        private long Add(string name, byte[]? content)
        {
            Directory.CreateDirectory(FolderPath);
            if (content != null) File.WriteAllBytes(PathOf(name), content);
            using var database = LibraryDatabase.Open(LibraryPath);
            var file = new LibraryFile() { PictureID = "240517_001", RootID = 1, Folder = "2024/RAW", Name = name };
            database.InTransaction(() =>
            {
                if (database.Roots().Count == 0) database.AddRoot("<library>/Photos");
                database.Save(new LibraryPicture(file.PictureID));
                database.Save(file);
            });
            return file.ID;
        }

        private LibraryPhoto Find(long id, string name) => LibraryPhoto.Find(LibraryPath, configurations, id, name);

        private LibraryPhoto PhotoOf(string name, byte[] content) => Find(Add(name, content), name);

        private static byte[] AllOf(LibraryPhoto photo)
        {
            using var stream = photo.Open();
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            return bytes.ToArray();
        }

        // Red on its left and blue on its right, with an EXIF, an XMP, an IPTC and a color profile
        private static byte[] RedAndBlue(int width, int height, ushort orientation = 1)
        {
            using var image = new Image<Rgb24>(width, height, Red);
            image.ProcessPixelRows(rows =>
            {
                for (var y = 0; y < rows.Height; y++) rows.GetRowSpan(y)[(width / 2)..].Fill(Blue);
            });
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.Orientation, orientation);
            exif.SetValue(ExifTag.GPSLatitudeRef, "N");
            image.Metadata.ExifProfile = exif;
            image.Metadata.XmpProfile = new("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"></x:xmpmeta>"u8.ToArray());
            var iptc = new IptcProfile();
            iptc.SetValue(IptcTag.City, "a place");
            image.Metadata.IptcProfile = iptc;
            image.Metadata.IccProfile = new(AdobeRgbProfile.Bytes);
            using var stream = new MemoryStream();
            image.SaveAsJpeg(stream);
            return stream.ToArray();
        }

        private static bool Is(Rgb24 color, Rgb24 expected) => Math.Abs(color.R - expected.R) < 40 && Math.Abs(color.G - expected.G) < 40 && Math.Abs(color.B - expected.B) < 40;

        [TestCase(1500, 1000, 1, 480, 320)]
        [TestCase(1000, 1500, 1, 320, 480)]
        [TestCase(1500, 1000, 6, 320, 480)]
        [TestCase(1000, 400, 1, 480, 192)]
        [TestCase(400, 1000, 1, 192, 480)]
        [TestCase(480, 320, 1, 480, 320)]
        [TestCase(300, 200, 1, 300, 200)]
        [TestCase(300, 200, 6, 200, 300)]
        public void ASmallCopyIsUprightAndNeverLarger(int width, int height, int orientation, int expectedWidth, int expectedHeight)
        {
            using var small = Image.Load<Rgb24>(PhotoOf("240517_001.jpg", RedAndBlue(width, height, (ushort)orientation)).SmallCopy());

            (small.Width, small.Height).Should().Be((expectedWidth, expectedHeight));
            var (first, last) = orientation == 6 ? (small[small.Width / 2, 10], small[small.Width / 2, small.Height - 10]) : (small[10, small.Height / 2], small[small.Width - 10, small.Height / 2]);
            Is(first, Red).Should().BeTrue("the left side is up in one turned right, but was {0}", first);
            Is(last, Blue).Should().BeTrue("but was {0}", last);
        }

        [Test]
        public void ASmallCopyHasOnlyTheColorProfile()
        {
            using var small = Image.Load(PhotoOf("240517_001.jpg", RedAndBlue(900, 600)).SmallCopy());

            small.Metadata.ExifProfile.Should().BeNull("it can have the place it was taken at");
            small.Metadata.XmpProfile.Should().BeNull();
            small.Metadata.IptcProfile.Should().BeNull();
            small.Metadata.IccProfile.Should().NotBeNull("its colors would be too dull without it");
        }

        [Test]
        public void AJpgInItsOwnSizeIsTheFileItself()
        {
            var jpg = RedAndBlue(900, 600, 6);

            AllOf(PhotoOf("240517_001.jpg", jpg)).Should().Equal(jpg);
        }

        [Test]
        public void ARawIsShownInItsOwnSizeByItsLargestJpgUpright()
        {
            var raw = TestRaws.Cr3(TestRaws.Jpeg(1800, 1200, Red), TestRaws.Jpeg(600, 400, Blue), TestRaws.Jpeg(16, 12));

            using var shown = Image.Load<Rgb24>(AllOf(PhotoOf("240517_001.CR3", raw)));

            (shown.Width, shown.Height).Should().Be((1800, 1200));
            Is(shown[900, 600], Red).Should().BeTrue();
            shown.Metadata.ExifProfile!.TryGetValue(ExifTag.Orientation, out var orientation).Should().BeTrue();
            orientation!.Value.Should().Be(3, "the browser turns it by the RAW's orientation");
        }

        [Test]
        public void ARawsSmallCopyIsMadeOfItsSmallerJpgAndTurnedByTheRaw()
        {
            using var preview = Image.Load(RedAndBlue(600, 400));
            preview.Metadata.ExifProfile = null;
            using var jpg = new MemoryStream();
            preview.SaveAsJpeg(jpg);
            var raw = TestRaws.Cr3(TestRaws.Jpeg(1800, 1200, Green), jpg.ToArray(), TestRaws.Jpeg(16, 12));

            using var small = Image.Load<Rgb24>(PhotoOf("240517_001.CR3", raw).SmallCopy());

            (small.Width, small.Height).Should().Be((480, 320));
            Is(small[10, 160], Blue).Should().BeTrue("it's upside down in the RAW");
            Is(small[470, 160], Red).Should().BeTrue();
            small.Metadata.ExifProfile.Should().BeNull();
        }

        [TestCase("240517_001.heic", 64, 48, 0, 64, 48)]
        [TestCase("240517_001.HEIC", 64, 48, 1, 48, 64)]
        [TestCase("240517_001.heic", 640, 160, 0, 480, 120)]
        public void AHeicsSmallCopyIsMadeOfItsSmallPicture(string name, int width, int height, byte turns, int expectedWidth, int expectedHeight)
        {
            var heic = TestHeics.Heic(new(1280, 960, TestHeics.Green, TestHeics.Green), new(width, height, TestHeics.Red, TestHeics.Blue), turns, AdobeRgbProfile.Bytes);

            using var small = Image.Load<Rgb24>(PhotoOf(name, heic).SmallCopy());

            RedAndBlueShouldBe(small, expectedWidth, expectedHeight, turns);
        }

        // Some of a phone's have none
        [TestCase(640, 480, 0, 480, 360)]
        [TestCase(640, 480, 1, 360, 480)]
        [TestCase(320, 240, 0, 320, 240)]
        public void AHeicWithoutASmallPictureHasASmallCopyToo(int width, int height, byte turns, int expectedWidth, int expectedHeight)
        {
            var heic = TestHeics.Heic(new(width, height, TestHeics.Red, TestHeics.Blue), null, turns, AdobeRgbProfile.Bytes);

            using var small = Image.Load<Rgb24>(PhotoOf("240517_001.heic", heic).SmallCopy());

            RedAndBlueShouldBe(small, expectedWidth, expectedHeight, turns);
        }

        [TestCase(0, 640, 480)]
        [TestCase(1, 480, 640)]
        public void AHeicIsShownInItsOwnSizeUpright(byte turns, int expectedWidth, int expectedHeight)
        {
            var heic = TestHeics.Heic(new(640, 480, TestHeics.Red, TestHeics.Blue), new(64, 48, TestHeics.Green, TestHeics.Green), turns, AdobeRgbProfile.Bytes);

            using var shown = Image.Load<Rgb24>(AllOf(PhotoOf("240517_001.heic", heic)));

            shown.Metadata.DecodedImageFormat!.Name.Should().Be("JPEG");
            RedAndBlueShouldBe(shown, expectedWidth, expectedHeight, turns);
        }

        // As it is, with the red on its left, or turned left once, with the blue on its top
        private static void RedAndBlueShouldBe(Image<Rgb24> picture, int width, int height, int turns)
        {
            (picture.Width, picture.Height).Should().Be((width, height));
            var (red, blue) = turns == 1 ? (picture[width / 2, height - 5], picture[width / 2, 5]) : (picture[5, height / 2], picture[width - 5, height / 2]);
            Is(red, Red).Should().BeTrue("but was {0}", red);
            Is(blue, Blue).Should().BeTrue("but was {0}", blue);
            picture.Metadata.ExifProfile.Should().BeNull("it's upright already");
            picture.Metadata.IccProfile!.ToByteArray().Should().Equal(AdobeRgbProfile.Bytes, "a phone's colors would be too dull without it");
        }

        [Test]
        public void AnEditedFileHasAnotherVersion()
        {
            var id = Add("240517_001.jpg", TestRaws.Jpeg(64, 48));
            var file = new FileInfo(PathOf("240517_001.jpg"));
            var modified = file.LastWriteTimeUtc;
            var first = Find(id, file.Name).Version;

            first.Should().Be(LibraryPhoto.VersionOf(file.Length, modified));
            Find(id, file.Name).Version.Should().Be(first);

            file.LastWriteTimeUtc = modified.AddTicks(10);
            Find(id, file.Name).Version.Should().NotBe(first);

            File.AppendAllText(file.FullName, "more");
            file.LastWriteTimeUtc = modified;
            Find(id, file.Name).Version.Should().NotBe(first);
        }

        [Test]
        public void OnlyAFileOfTheLibraryIsFoundByItsNumberAndName()
        {
            var id = Add("240517_001.jpg", TestRaws.Jpeg(64, 48));
            File.WriteAllBytes(PathOf("240517_002.jpg"), TestRaws.Jpeg(64, 48));

            foreach (var (otherId, name) in new[] { (id, "240517_002.jpg"), (id, "../RAW/240517_001.jpg"), (id - 1, "240517_001.jpg"), (id + 1, "240517_001.jpg") })
                FluentActions.Invoking(() => Find(otherId, name)).Should().Throw<FileNotFoundException>().WithMessage("Not in the library anymore, reload the page");
        }

        [Test]
        public void WithoutALibraryNoneIsFoundAndNoneIsMade()
        {
            FluentActions.Invoking(() => Find(1, "240517_001.jpg")).Should().Throw<FileNotFoundException>();

            File.Exists(LibraryPath).Should().BeFalse();
        }

        [Test]
        public void AFileThatIsGoneNeedsAnUpdate()
        {
            var id = Add("240517_001.jpg", null);

            FluentActions.Invoking(() => Find(id, "240517_001.jpg")).Should().Throw<FileNotFoundException>().WithMessage("Not there anymore, update the library");
        }

        [Test]
        public void AFolderThatIsAwayNeedsNoUpdate()
        {
            var id = Add("240517_001.jpg", null);
            configurations.Variables["library"] = Path.Combine(tempFolderPath, "away");

            FluentActions.Invoking(() => Find(id, "240517_001.jpg")).Should().Throw<DirectoryNotFoundException>().WithMessage($"{Path.Combine(tempFolderPath, "away", "Photos")} can't be reached");
        }

        [Test]
        public void AVariableThatIsGoneIsTold()
        {
            var id = Add("240517_001.jpg", TestRaws.Jpeg(64, 48));
            configurations.Variables.Clear();

            FluentActions.Invoking(() => Find(id, "240517_001.jpg")).Should().Throw<InvalidDataException>().WithMessage("*<library>*");
        }

        [Test]
        public void ADamagedLibraryIsTold()
        {
            Add("240517_001.jpg", TestRaws.Jpeg(64, 48));
            TestFastStone.Execute(LibraryPath, "drop table file");

            FluentActions.Invoking(() => Find(1, "240517_001.jpg")).Should().Throw<InvalidDataException>().WithMessage($"The library {LibraryPath} can't be read: *no such table*");
        }

        [TestCase("240517_001.jpg")]
        [TestCase("240517_001.CR3")]
        [TestCase("240517_001.heic")]
        public void OneThatCantBeReadIsAnError(string name)
        {
            var photo = PhotoOf(name, new byte[2000]);

            FluentActions.Invoking(() => photo.SmallCopy()).Should().Throw<InvalidDataException>();
        }

        [Test]
        public void AHeicThatEndsTooEarlyIsAnError()
        {
            var heic = TestHeics.Heic(new(640, 480, TestHeics.Red, TestHeics.Blue), null, 0, AdobeRgbProfile.Bytes);
            var photo = PhotoOf("240517_001.heic", heic[..^2000]);

            FluentActions.Invoking(() => photo.SmallCopy()).Should().Throw<InvalidDataException>().WithMessage("*box*");
            FluentActions.Invoking(photo.Open).Should().Throw<InvalidDataException>().WithMessage("*box*");
        }

        [Test]
        public void AFileCanBeRenamedAndDeletedWhileItsShown()
        {
            var photo = PhotoOf("240517_001.jpg", TestRaws.Jpeg(64, 48));

            using (photo.Open())
            {
                File.Move(PathOf("240517_001.jpg"), PathOf("240517_002.jpg"));
                File.Delete(PathOf("240517_002.jpg"));
            }

            Directory.GetFiles(FolderPath).Should().BeEmpty();
        }
    }
}
