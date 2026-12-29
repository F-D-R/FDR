using System;
using System.Linq;
using AwesomeAssertions;
using FDR.Tools.Library;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    // How the library's photos are given to its statistics, which have their own tests
    public class LibraryCountsTest
    {
        private static readonly LibraryPhoto OfTheR5 = new("RAW/1.CR3", "1.jpg", new DateTime(2024, 5, 17, 5, 23, 21), "Canon EOS R5", "EF600mm f/4L IS II USM", 8192, 5464, 8, 800, 4, 1 / 1000.0, 600, null);

        private static string[] ValuesOf(LibraryProperty property, params LibraryPhoto[] photos) =>
            LibraryCounts.ValuesOf(PhotoLibrary.Of([new LibraryFolder("<library>/2024/240518_a", photos)]), property).Select(count => $"{count.Value}: {count.Pictures}").ToArray();

        [Test]
        public void TheValuesToChooseFromComeWithTheMostPhotosFirst()
        {
            ValuesOf(LibraryProperty.Camera, OfTheR5, OfTheR5 with { Camera = "Canon EOS 6D" }, OfTheR5 with { Camera = "Canon EOS 6D" }, OfTheR5 with { Camera = null }).Should().Equal("Canon EOS 6D: 2", "Canon EOS R5: 1", "Not given: 1");
        }

        [TestCase(8192, 5464, 1, false, "Landscape")]
        [TestCase(8192, 5464, null, false, "Landscape")]
        [TestCase(8192, 5464, 4, false, "Landscape")]
        [TestCase(8192, 5464, 5, false, "Portrait")]
        [TestCase(5464, 8192, 1, false, "Portrait")]
        [TestCase(5464, 8192, 8, false, "Landscape")]
        [TestCase(8192, 5464, 1, true, "Portrait")]
        [TestCase(8192, 5464, 8, true, "Landscape")]
        [TestCase(null, 5464, 8, false, "Not given")]
        public void TheOrientationIsAsThePhotoIsShown(int? width, int? height, int? orientation, bool isTurnedInItsJpg, string expected)
        {
            var photo = OfTheR5 with { Width = width, Height = height, Orientation = orientation, IsTurnedInItsJpg = isTurnedInItsJpg };

            photo.ShownAs.Should().Be(expected);
            ValuesOf(LibraryProperty.Orientation, photo).Should().Equal($"{expected}: 1");
            ValuesOf(LibraryProperty.PictureSize, [.. Enumerable.Repeat(photo, LibraryStatistics.FewestOfASize)]).Should().Equal($"{(width == null ? "Not given" : "8192 × 5464")}: {LibraryStatistics.FewestOfASize}");
        }

        [Test]
        public void APhotoWithoutATimeIsOfItsFoldersDay()
        {
            LibraryCounts.ValuesOf(PhotoLibrary.Of([new LibraryFolder("<library>/1998/980510_a", [OfTheR5 with { Taken = null }])]), LibraryProperty.Year).Single().Value.Should().Be("1998");
        }
    }
}
