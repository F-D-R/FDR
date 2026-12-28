using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    // What it finds, by the statistics of it
    public class LibraryFilterTest
    {
        private static readonly CountedPicture Nothing = new(null, null, null, null, null, null, null, null, null, null);

        private static readonly CountedPicture Some = Nothing with { Day = new DateOnly(2024, 5, 17), Camera = "a", Iso = 800 };

        private static string CamerasOf(IEnumerable<CountedPicture> pictures, LibraryFilter filter) => string.Join(" ", LibraryStatistics.Of(pictures, filter).Counts[LibraryProperty.Camera].Select(count => count.Value));

        [TestCase(null, null, 5)]
        [TestCase("2024-05-17", null, 3)]
        [TestCase(null, "2024-05-17", 2)]
        [TestCase("2024-05-17", "2024-05-18", 2)]
        [TestCase("2024-05-18", "2024-05-17", 0)]
        public void TheDaysOfATripCanBeChosen(string? from, string? to, int expected)
        {
            var pictures = new[] { 16, 17, 18, 19 }.Select(day => Some with { Day = new DateOnly(2024, 5, day) }).Append(Nothing);

            LibraryStatistics.Of(pictures, new LibraryFilter() { From = from == null ? null : DateOnly.Parse(from), To = to == null ? null : DateOnly.Parse(to) }).All.Pictures.Should().Be(expected);
        }

        [TestCase(null, null, "a b c d e f g")]
        [TestCase(null, "", "a b c d e f g")]
        [TestCase(null, "  ", "a b c d e f g")]
        [TestCase("<library>/One", null, "a b c f")]
        [TestCase("<library>/Two", null, "d e f")]
        [TestCase("<library>/Three", null, "")]
        [TestCase(null, "2024", "a b d f")]
        [TestCase("<library>/One", "2024", "a b")]
        [TestCase(null, " place ", "a b d")]
        [TestCase(null, "4/240517_P", "a b d")]
        [TestCase(null, "Place/", "a d")]
        [TestCase("<library>/Two", "2024/240517_Place/", "d")]
        [TestCase(null, "/place", "")]
        [TestCase(null, "/raw", "a")]
        [TestCase(null, @"2024\240517_Place\RAW", "a")]
        [TestCase(null, "/2024", "a b d f")]
        [TestCase(null, "ld/2024", "f")]
        [TestCase(null, "/", "a b c d e f")]
        [TestCase(null, "library", "")]
        public void ThePicturesOfARootAndOfAPartOfAFoldersPathCanBeChosen(string? root, string? folder, string expected)
        {
            static CountedPicture In(string camera, params (string Root, string Path)[] folders) => Some with { Camera = camera, Folders = folders.Select(folder => new PictureFolder($"<library>/{folder.Root}", folder.Path)).ToArray() };
            CountedPicture[] pictures =
            [
                In("a", ("One", "2024/240517_Place"), ("One", "2024/240517_Place/RAW")), In("b", ("One", "2024/240517_Place2")), In("c", ("One", "2023/230101_Other")),
                In("d", ("Two", "2024/240517_Place")), In("e", ("Two", "")), In("f", ("One", "2023/230101_Other"), ("Two", "Old/2024")), In("g")
            ];

            CamerasOf(pictures, new LibraryFilter() { Root = root, Folder = folder }).Should().Be(expected);
        }

        [TestCase(null, "a b c d e")]
        [TestCase(" ", "a b c d e")]
        [TestCase("heron", "a b")]
        [TestCase("HERON", "a b")]
        [TestCase("ero", "a b")]
        [TestCase("grey heron", "a")]
        [TestCase(" heron\t grey ", "a")]
        [TestCase("lake heron", "a b")]
        [TestCase("heron stork", "")]
        [TestCase("gólya", "c")]
        [TestCase("golya", "c")]
        [TestCase("GÖLYA", "c")]
        [TestCase("tó", "a c")]
        [TestCase("240517", "a b c d")]
        [TestCase("001c.JPG", "a")]
        [TestCase("001c heron", "a")]
        [TestCase("%", "")]
        public void TheWordsAreFoundInAnyOfThePicturesNamesAndTexts(string? text, string expected)
        {
            static CountedPicture Of(string camera, params string[] searched) => Some with { Camera = camera, Searched = searched };
            CountedPicture[] pictures =
            [
                Of("a", "240517_001.CR3/240517_001c.jpg", "Grey heron", "Tó", "Lake"), Of("b", "240517_002.CR3", "Heron by a lake"), Of("c", "240517_003.CR3", "Gólya", "stork, to"), Of("d", "240517_004.CR3"), Of("e")
            ];

            CamerasOf(pictures, new LibraryFilter() { Text = text }).Should().Be(expected);
        }

        [Test]
        public void EverythingThatsGivenHasToFit()
        {
            var found = Some with { Folders = [new PictureFolder("<library>/One", "2024/Lake")], Searched = ["heron"] };
            var filter = new LibraryFilter()
            {
                From = new DateOnly(2024, 5, 17), To = new DateOnly(2024, 5, 17), Root = "<library>/One", Folder = "lake", Text = "heron", Values = new Dictionary<LibraryProperty, string>() { [LibraryProperty.Iso] = "401–800" }
            };
            CountedPicture[] others =
            [
                found with { Day = new DateOnly(2024, 5, 16) }, found with { Day = new DateOnly(2024, 5, 18) }, found with { Folders = [new PictureFolder("<library>/Two", "2024/Lake")] },
                found with { Folders = [new PictureFolder("<library>/One", "2024")] }, found with { Searched = ["stork"] }, found with { Iso = 400 }
            ];

            CamerasOf([found, .. others.Select(picture => picture with { Camera = "b" })], filter).Should().Be("a");
        }

        [Test]
        public void ItsEmptyOnlyWithoutAnything()
        {
            var day = new DateOnly(2024, 5, 17);
            LibraryFilter[] filters = [new() { From = day }, new() { To = day }, new() { Root = "a" }, new() { Folder = "a" }, new() { Text = "a" }, new() { Values = new Dictionary<LibraryProperty, string>() { [LibraryProperty.Title] = "Given" } }];

            new LibraryFilter().IsEmpty.Should().BeTrue();
            filters.Should().AllSatisfy(filter => filter.IsEmpty.Should().BeFalse());
        }
    }
}
