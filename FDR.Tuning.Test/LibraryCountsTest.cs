using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using FDR.Tools.Library;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    // How the list's photos are given to the library's statistics, which have their own tests
    public class LibraryCountsTest
    {
        private static readonly LibraryPhoto Nothing = new("RAW/1.CR2", 1, default, true, null, null, null, null, null, null, null, null, null, null, null);

        private static readonly LibraryPhoto OfTheR5 = new("RAW/1.CR3", 1, default, true, new DateTime(2024, 5, 17, 5, 23, 21), "Canon EOS R5", "EF600mm f/4L IS II USM", 8192, 5464, 8, 800, 4, 1 / 1000.0, 600, null);

        private static PhotoLibrary LibraryOf(params (string Folder, LibraryPhoto[] Photos)[] folders) =>
            PhotoLibrary.None with { Folders = PhotoLibrary.None.Folders.AddRange(folders.Select(folder => KeyValuePair.Create(folder.Folder, new LibraryFolder(folder.Folder, default, folder.Photos)))) };

        private static LibraryStatistics Of(PhotoLibrary library, params (LibraryProperty Property, string Value)[] chosen) => LibraryCounts.Of(library, new LibraryFilter() { Values = chosen.ToDictionary(value => value.Property, value => value.Value) });

        [Test]
        public void EachOfAPhotosValuesIsCounted()
        {
            Of(LibraryOf(("folder", Enumerable.Repeat(OfTheR5, 10).ToArray()))).Counts.Values.Select(counts => counts.Single().Value).Should()
                .Equal("2024", "Canon EOS R5", "EF600mm f/4L IS II USM", "401–600 mm", "f/4–5.5", "1/1000–1/1600 s", "401–800", "Portrait", "8192 × 5464", LibraryStatistics.NotGiven, LibraryStatistics.Given, LibraryStatistics.NotGiven, LibraryStatistics.NotGiven, LibraryStatistics.NotGiven, LibraryStatistics.NotGiven, LibraryStatistics.NotGiven);
        }

        [Test]
        public void TheDaysAreTheFoldersWhereThePhotosHaveNone()
        {
            var library = LibraryOf(("<library>/1998/980510_a", [Nothing, Nothing]), ("<library>/2024/240517_a", [OfTheR5, Nothing, OfTheR5 with { Taken = new DateTime(2024, 5, 19, 23, 59, 59) }]), ("scans", [Nothing]));

            var statistics = Of(library);

            statistics.All.Should().Be(new LibraryCount("", 6, 3, new DateOnly(1998, 5, 10), new DateOnly(2024, 5, 19)));
            statistics.Counts[LibraryProperty.Year].Select(count => (count.Value, count.Pictures)).Should().Equal(("2024", 3), ("1998", 2), (LibraryStatistics.NotGiven, 1));
        }

        [Test]
        public void TheChosenValuesAndTheDaysCount()
        {
            var library = LibraryOf(("folder", [OfTheR5, OfTheR5 with { Orientation = 1 }, OfTheR5 with { Taken = new DateTime(2024, 5, 19) }]));

            Of(library, (LibraryProperty.Orientation, LibraryStatistics.Portrait)).All.Pictures.Should().Be(2);
            LibraryCounts.Of(library, new LibraryFilter() { From = new DateOnly(2024, 5, 18) }).All.Pictures.Should().Be(1);
            LibraryCounts.Of(library, new LibraryFilter() { To = new DateOnly(2024, 5, 18) }).All.Pictures.Should().Be(2);
        }

        [TestCase(8192, 5464, 1, "Landscape")]
        [TestCase(8192, 5464, null, "Landscape")]
        [TestCase(8192, 5464, 4, "Landscape")]
        [TestCase(8192, 5464, 5, "Portrait")]
        [TestCase(5464, 8192, 1, "Portrait")]
        [TestCase(5464, 8192, 8, "Landscape")]
        [TestCase(null, 5464, 8, "Not given")]
        public void TheOrientationIsAsThePhotoIsShown(int? width, int? height, int? orientation, string expected)
        {
            LibraryCounts.OrientationOf(width, height, orientation).Should().Be(expected);
            Of(LibraryOf(("folder", [OfTheR5 with { Width = width, Height = height, Orientation = orientation }]))).Counts[LibraryProperty.Orientation].Single().Value.Should().Be(expected);
        }

        [Test]
        public void TheValuesToChooseFromAreOfAllPhotos()
        {
            var library = LibraryOf(("a", [OfTheR5, OfTheR5 with { Camera = "Canon EOS 6D", HasJpg = false }, Nothing]), ("b", [OfTheR5 with { Camera = "Canon EOS 6D" }]));

            LibraryCounts.ValuesOf(library, LibraryProperty.Camera).Select(value => (value.Value, value.Pictures)).Should().Equal(("Canon EOS 6D", 2), ("Canon EOS R5", 1), ("Not given", 1));
        }

        [Test]
        public void OnlyThePhotosWithBothARawAndAJpgAreCounted()
        {
            var scan = Nothing with { Name = "1.jpg", HasJpg = false, Width = 3782, Height = 2526 };
            var panorama = OfTheR5 with { Name = "2.jpg", HasJpg = false, Width = 15234, Height = 4011 };
            var rawAlone = OfTheR5 with { HasJpg = false };
            var library = LibraryOf(("<library>/1998/980510_a", [scan]), ("<library>/2024/240517_a", [OfTheR5, panorama, rawAlone]));

            var statistics = Of(library);

            statistics.All.Should().Be(new LibraryCount("", 1, 1, new DateOnly(2024, 5, 17), new DateOnly(2024, 5, 17)));
            statistics.Counts.Values.Should().AllSatisfy(counts => counts.Single().Pictures.Should().Be(1));
            Of(library, (LibraryProperty.PictureSize, LibraryStatistics.Panoramas)).All.Pictures.Should().Be(0);
        }
    }
}
