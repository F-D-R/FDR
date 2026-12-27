using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    [Platform("Win")]
    public class LibraryContentTest : TempFolderTestBase
    {
        private static readonly DateTime Shot = new(2024, 5, 17, 10, 11, 12);

        private LibraryDatabase database = null!;
        private LibraryContent content = null!;
        private LibraryPicture picture = null!;

        public override void SetUp()
        {
            base.SetUp();
            database = LibraryDatabase.Open(Path.Combine(tempFolderPath, "library.db"));
            content = new LibraryContent(database);
            picture = content.AddPicture("240517_001");
        }

        public override void TearDown()
        {
            database.Dispose();
            base.TearDown();
        }

        private LibraryFile File(string name, int? width = null, int? height = null, bool isMissing = false)
        {
            var file = new LibraryFile() { PictureID = picture.ID, RootID = 1, Folder = "", Name = name, Width = width, Height = height, MissingSince = isMissing ? Shot : null };
            content.Add(file);
            return file;
        }

        private void Read(params (LibraryFile File, PhotoInfo Info)[] read) => content.SetInfo(picture, read);

        [Test]
        public void TheRawComesFirstAndTheJpgGivesWhatItDoesnt()
        {
            Read((File("240517_001.jpg"), new PhotoInfo() { Captured = Shot, Camera = "JPG's", Iso = 200 }), (File("240517_001.nef"), new PhotoInfo() { Captured = Shot, Camera = "RAW's" }));

            picture.Info.Should().Be(new PhotoInfo() { Captured = Shot, Camera = "RAW's", Iso = 200 });
        }

        [Test]
        public void TheOneNamedAsThePictureComesBeforeAnEditedRaw()
        {
            Read((File("240517_001c.CR3"), new PhotoInfo() { Captured = Shot, Camera = "RAW's" }), (File("240517_001.jpg"), new PhotoInfo() { Captured = Shot, Camera = "JPG's" }));

            picture.Info.Camera.Should().Be("JPG's");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TheOrderOfReadingDoesntMatter(bool rawFirst)
        {
            void ReadRaw() => Read((File("240517_001.CR3"), new PhotoInfo() { Captured = Shot, Camera = "RAW's" }));

            if (rawFirst) ReadRaw();
            Read((File("240517_001.jpg"), new PhotoInfo() { Captured = Shot, Camera = "JPG's", Iso = 200 }));
            if (!rawFirst) ReadRaw();

            picture.Info.Should().Be(new PhotoInfo() { Captured = Shot, Camera = "RAW's", Iso = 200 });
        }

        [Test]
        public void ItsOnlyFileReadAgainReplacesAllItGaveBefore()
        {
            var file = File("240517_001.jpg");
            Read((file, new PhotoInfo() { Captured = Shot, Camera = "before", Iso = 100 }));
            Read((file, new PhotoInfo() { Captured = Shot, Camera = "now" }));

            picture.Info.Should().Be(new PhotoInfo() { Captured = Shot, Camera = "now" });
        }

        [Test]
        public void OnlyTheEditedOneReadNowComesAfterWhatWasThere()
        {
            Read((File("240517_001.jpg"), new PhotoInfo() { Captured = Shot, Camera = "first" }));
            Read((File("240517_001c.jpg"), new PhotoInfo() { Captured = Shot, Camera = "edited", Iso = 100 }));

            picture.Info.Should().Be(new PhotoInfo() { Captured = Shot, Camera = "first", Iso = 100 });
        }

        [Test]
        public void TheOneNamedAsThePictureComesBeforeWhatAnEditedOneGave()
        {
            Read((File("240517_001c.jpg"), new PhotoInfo() { Captured = Shot, Camera = "edited", Iso = 100 }));
            Read((File("240517_001.jpg"), new PhotoInfo() { Captured = Shot, Camera = "own" }));

            picture.Info.Should().Be(new PhotoInfo() { Captured = Shot, Camera = "own", Iso = 100 });
        }

        [Test]
        public void WhatAMissingOneGaveComesLast()
        {
            var file = File("240517_001.jpg");
            Read((file, new PhotoInfo() { Captured = Shot, Camera = "missing", Iso = 100 }));
            file.MissingSince = Shot;

            Read((File("240517_001c.jpg"), new PhotoInfo() { Captured = Shot, Camera = "there" }));

            picture.Info.Should().Be(new PhotoInfo() { Captured = Shot, Camera = "there", Iso = 100 });
        }

        [Test]
        public void AFileOfAnotherShotGivesNothingButHasItsOwnTime()
        {
            var (own, other) = (File("240517_001.jpg"), File("240517_001c.jpg"));

            Read((own, new PhotoInfo() { Captured = Shot }), (other, new PhotoInfo() { Captured = Shot.AddDays(1), Iso = 100 }));

            picture.Info.Should().Be(new PhotoInfo() { Captured = Shot });
            (own.Captured, other.Captured).Should().Be((null, Shot.AddDays(1)));
            (content.TimeOf(own), content.TimeOf(other)).Should().Be((Shot, Shot.AddDays(1)));
        }

        [Test]
        public void ATimeWithoutItsFractionIsTheSameShot()
        {
            var jpg = File("240517_001.jpg");
            Read((jpg, new PhotoInfo() { Captured = Shot, Iso = 100 }));
            var raw = File("240517_001.CR3");
            Read((raw, new PhotoInfo() { Captured = Shot.AddMilliseconds(340), Lens = "lens" }));

            picture.Info.Should().Be(new PhotoInfo() { Captured = Shot.AddMilliseconds(340), Iso = 100, Lens = "lens" });
            (jpg.Captured, raw.Captured).Should().Be((Shot, null));
        }

        // As the drone writes them
        [TestCase(true)]
        [TestCase(false)]
        public void AJpgOneSecondLaterThanItsRawIsTheSameShot(bool rawFirst)
        {
            var (raw, jpg) = (File("240517_001.DNG"), File("240517_001.jpg"));
            var ofRaw = (raw, new PhotoInfo() { Captured = Shot, Lens = "lens" });
            var ofJpg = (jpg, new PhotoInfo() { Captured = Shot.AddSeconds(1), Iso = 100 });

            Read(rawFirst ? ofRaw : ofJpg);
            Read(rawFirst ? ofJpg : ofRaw);

            picture.Info.Should().Be(new PhotoInfo() { Captured = Shot, Iso = 100, Lens = "lens" });
            (content.TimeOf(raw), content.TimeOf(jpg)).Should().Be((Shot, Shot.AddSeconds(1)));
        }

        [TestCase(0, 0, true)]
        [TestCase(0, 990, true)]
        [TestCase(990, 0, true)]
        [TestCase(340, 340, true)]
        [TestCase(340, 345, true)]
        [TestCase(340, 350, false)]
        [TestCase(340, 1340, false)]
        [TestCase(0, 1000, true)]
        [TestCase(1000, 0, true)]
        [TestCase(0, 1010, false)]
        [TestCase(0, 2000, false)]
        public void ShotsAreToldApartByTheirFractionsOrByMoreThanASecond(int one, int other, bool same)
        {
            LibraryContent.AreOfTheSameShot(Shot.AddMilliseconds(one), Shot.AddMilliseconds(other)).Should().Be(same);
        }

        [Test]
        public void ThePlaceIsOfOneFile()
        {
            LibraryContent.Merged([new PhotoInfo() { Iso = 100 }, new PhotoInfo() { Latitude = 1, Longitude = 2 }, new PhotoInfo() { Latitude = 3, Longitude = 4, Altitude = 5 }])
                .Should().Be(new PhotoInfo() { Iso = 100, Latitude = 1, Longitude = 2 });
        }

        public static IEnumerable<TestCaseData> OriginalSizes()
        {
            yield return new TestCaseData(new[] { ("240517_001.CR3", 6000, 4000), ("240517_001.jpg", 1600, 1067) }, 6000, 4000).SetArgDisplayNames("the RAW's");
            yield return new TestCaseData(new[] { ("240517_001.CR3", 6000, 4000), ("240517_001.jpg", 1067, 1600) }, 4000, 6000).SetArgDisplayNames("the RAW's, turned as its JPG");
            yield return new TestCaseData(new[] { ("240517_001.CR3", 6000, 4000), ("240517_001.jpg", 1000, 1600) }, 6000, 4000).SetArgDisplayNames("not turned as a cropped JPG");
            yield return new TestCaseData(new[] { ("240517_001.CR3", 6000, 4000), ("240517_001c.jpg", 1067, 1600) }, 6000, 4000).SetArgDisplayNames("not turned as an edited one");
            yield return new TestCaseData(new[] { ("240517_001.jpg", 1600, 1067), ("240517_001.JPG", 3000, 2000), ("240517_001c.jpg", 9000, 6000) }, 3000, 2000).SetArgDisplayNames("the largest JPG named as the picture");
            yield return new TestCaseData(new[] { ("240517_001c.jpg", 9000, 6000) }, null, null).SetArgDisplayNames("not known from an edited one");
        }

        [TestCaseSource(nameof(OriginalSizes))]
        public void TheOriginalSizeIs((string Name, int Width, int Height)[] sizes, int? width, int? height)
        {
            Read(sizes.Select(size => (File(size.Name, size.Width, size.Height), new PhotoInfo())).ToArray());

            (picture.Info.Width, picture.Info.Height).Should().Be((width, height));
        }

        [Test]
        public void AMissingFilesSizeCountsOnlyIfThereIsNoOther()
        {
            var missing = File("240517_001.jpg", 6000, 4000, true);
            Read((missing, new PhotoInfo()));
            (picture.Info.Width, picture.Info.Height).Should().Be((6000, 4000));

            Read((File("240517_001.JPG", 1600, 1067), new PhotoInfo()));
            (picture.Info.Width, picture.Info.Height).Should().Be((1600, 1067));
        }

        [Test]
        public void NamesAreComparedAsTheDatabaseDoes()
        {
            var comparer = LibraryContent.IDComparer.Instance;
            foreach (var (one, other) in new[] { ("IMG_0001", "img_0001"), ("É", "é"), ("a", "ab"), ("[", "{"), ("@", "`") })
            {
                var inDatabase = (long)TestFastStone.Scalar(Path.Combine(tempFolderPath, "library.db"), "select $one = $other collate nocase", ("$one", one), ("$other", other))! == 1;

                comparer.Equals(one, other).Should().Be(inDatabase, $"{one} and {other}");
                if (inDatabase) comparer.GetHashCode(one).Should().Be(comparer.GetHashCode(other));
            }
        }
    }
}
