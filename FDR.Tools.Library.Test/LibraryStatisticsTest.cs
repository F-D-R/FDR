using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    public class LibraryStatisticsTest
    {
        private static readonly CountedPicture Nothing = new(null, null, null, null, null, null, null, null, null, null);

        private static readonly CountedPicture OfTheR5 = new(new DateOnly(2024, 5, 17), "Canon EOS R5", "EF600mm f/4L IS II USM", 600, 4, 1 / 1000.0, 800, 5464, 8192, "RAW and JPG");

        private static LibraryStatistics Of(IEnumerable<CountedPicture> pictures, params (LibraryProperty Property, string Value)[] chosen) => LibraryStatistics.Of(pictures, chosen.ToDictionary(value => value.Property, value => value.Value), null, null);

        private static string[] ValuesOf(LibraryProperty property, params CountedPicture[] pictures) => Of(pictures).Counts[property].Select(count => $"{count.Value}: {count.Pictures}").ToArray();

        [Test]
        public void EveryPropertyIsCountedInThePagesOrder()
        {
            var statistics = Of(Enumerable.Repeat(OfTheR5, 10));

            statistics.Counts.Keys.Should().Equal(Enum.GetValues<LibraryProperty>());
            statistics.Counts.Values.Select(counts => counts.Single().Value).Should()
                .Equal("2024", "Canon EOS R5", "EF600mm f/4L IS II USM", "401–600 mm", "f/4–5.5", "1/1000–1/1600 s", "401–800", "Portrait", "8192 × 5464", "RAW and JPG");
        }

        [Test]
        public void WhatIsntKnownOfAPictureIsNotGivenAndLast()
        {
            var statistics = Of([Nothing, Nothing, OfTheR5]);

            foreach (var (property, counts) in statistics.Counts)
                counts.Select(count => (count.Value, count.Pictures)).Should().HaveCount(2, "{0}", property).And.HaveElementAt(1, (LibraryStatistics.NotGiven, 2));
        }

        [Test]
        public void ThePicturesDaysAreCountedWithTheFirstAndTheLast()
        {
            CountedPicture On(int month, int day) => OfTheR5 with { Day = new DateOnly(2024, month, day) };

            var statistics = Of([On(5, 19), On(5, 17), On(5, 17), Nothing, Nothing with { Day = new DateOnly(1998, 5, 10) }]);

            statistics.All.Should().Be(new LibraryCount("", 5, 3, new DateOnly(1998, 5, 10), new DateOnly(2024, 5, 19)));
            statistics.Counts[LibraryProperty.Camera].Should().Equal(
                new LibraryCount("Canon EOS R5", 3, 2, new DateOnly(2024, 5, 17), new DateOnly(2024, 5, 19)),
                new LibraryCount(LibraryStatistics.NotGiven, 2, 1, new DateOnly(1998, 5, 10), new DateOnly(1998, 5, 10)));
            statistics.Counts[LibraryProperty.Year].Select(count => (count.Value, count.Pictures)).Should().Equal(("2024", 3), ("1998", 1), (LibraryStatistics.NotGiven, 1));
            Of([Nothing]).All.Should().Be(new LibraryCount("", 1, 0, null, null));
        }

        [Test]
        public void TheChosenValuesTogetherAreCounted()
        {
            var lying = OfTheR5 with { Width = 8192, Height = 5464 };
            CountedPicture[] pictures = [OfTheR5, lying, OfTheR5 with { Camera = "Canon EOS 6D" }, lying with { Iso = 100 }, Nothing];

            Of(pictures, (LibraryProperty.Camera, "Canon EOS R5")).All.Pictures.Should().Be(3);
            var both = Of(pictures, (LibraryProperty.Camera, "Canon EOS R5"), (LibraryProperty.Orientation, "Landscape"));
            both.All.Pictures.Should().Be(2);
            both.Counts[LibraryProperty.Iso].Select(count => count.Value).Should().Equal("Up to 100", "401–800");
            both.Counts[LibraryProperty.Camera].Single().Pictures.Should().Be(2);
            Of(pictures, (LibraryProperty.Camera, LibraryStatistics.NotGiven)).All.Pictures.Should().Be(1);
            Of(pictures, (LibraryProperty.Camera, "another")).All.Pictures.Should().Be(0);
            Of(pictures, (LibraryProperty.Camera, "another")).Counts.Values.Should().AllSatisfy(counts => counts.Should().BeEmpty());
        }

        [TestCase(null, null, 5)]
        [TestCase("2024-05-17", null, 3)]
        [TestCase(null, "2024-05-17", 2)]
        [TestCase("2024-05-17", "2024-05-18", 2)]
        [TestCase("2024-05-18", "2024-05-17", 0)]
        public void TheDaysOfATripCanBeChosen(string? from, string? to, int expected)
        {
            var pictures = new[] { 16, 17, 18, 19 }.Select(day => OfTheR5 with { Day = new DateOnly(2024, 5, day) }).Append(Nothing);

            LibraryStatistics.Of(pictures, new Dictionary<LibraryProperty, string>(), from == null ? null : DateOnly.Parse(from), to == null ? null : DateOnly.Parse(to)).All.Pictures.Should().Be(expected);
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
            static CountedPicture In(string camera, params (string Root, string Path)[] folders) => OfTheR5 with { Camera = camera, Folders = folders.Select(folder => new PictureFolder($"<library>/{folder.Root}", folder.Path)).ToArray() };
            CountedPicture[] pictures =
            [
                In("a", ("One", "2024/240517_Place"), ("One", "2024/240517_Place/RAW")), In("b", ("One", "2024/240517_Place2")), In("c", ("One", "2023/230101_Other")),
                In("d", ("Two", "2024/240517_Place")), In("e", ("Two", "")), In("f", ("One", "2023/230101_Other"), ("Two", "Old/2024")), In("g")
            ];

            var counts = LibraryStatistics.Of(pictures, new Dictionary<LibraryProperty, string>(), null, null, root, folder).Counts[LibraryProperty.Camera];

            string.Join(" ", counts.Select(count => count.Value)).Should().Be(expected);
        }

        [Test]
        public void TheCamerasWithTheMostPicturesAreFirstAndEqualOnesByName()
        {
            ValuesOf(LibraryProperty.Camera, OfTheR5 with { Camera = "b" }, OfTheR5 with { Camera = "c" }, OfTheR5 with { Camera = "c" }, OfTheR5 with { Camera = "a" }).Should().Equal("c: 2", "a: 1", "b: 1");
        }

        [Test]
        public void TheApertureIsInFullStops()
        {
            var pictures = new[] { 1.2, 1.4, 1.8, 2, 2.5, 2.7974, 2.8, 3.5, 4, 4.555154, 5.6, 6.441961, 7.1, 8, 10, 11, 14, 16, 20, 22, 32 }.Select(aperture => OfTheR5 with { Aperture = aperture }).ToArray();

            ValuesOf(LibraryProperty.Aperture, pictures).Should().Equal("Wider than f/1.4: 1", "f/1.4–1.9: 2", "f/2–2.7: 2", "f/2.8–3.9: 3", "f/4–5.5: 2", "f/5.6–7.9: 3", "f/8–10.9: 2", "f/11–15.9: 2", "f/16–21.9: 2", "f/22 and narrower: 2");
        }

        [Test]
        public void TheShutterSpeedIsInFullStops()
        {
            // The fractions as cameras write them, as powers of two, and rounded by other programs
            var pictures = new[] { 1 / 32000.0, 1 / 8000.0, 1 / 6400.0, 1 / 4096.0, 1 / 4000.0, 1 / 2500.0, 1 / 1024.0, 0.0009760018, 1 / 1000.0, 1 / 1000f, 1 / 800.0, 1 / 500.0, 1 / 320.0, 1 / 128.0, 1 / 125.0, 1 / 100.0, 1 / 64.0, 1 / 60.0, 1 / 50.0, 1 / 30.0, 1 / 20.0, 1 / 15.0, 1 / 10.0, 1 / 8.0, 1 / 6.0, 1 / 4.0, 0.3, 0.4, 0.5, 0.8, 1, 30 }
                .Select(shutterSpeed => OfTheR5 with { ShutterSpeed = shutterSpeed }).ToArray();

            ValuesOf(LibraryProperty.ShutterSpeed, pictures).Should().Equal("1/8000 s and shorter: 2", "1/4000–1/6400 s: 3", "1/2000–1/3200 s: 1", "1/1000–1/1600 s: 4", "1/500–1/800 s: 2", "1/250–1/400 s: 1", "1/125–1/200 s: 2", "1/60–1/100 s: 3",
                "1/30–1/50 s: 2", "1/15–1/25 s: 2", "1/8–1/13 s: 2", "1/4–1/6 s: 2", "0.3–0.4 s: 2", "0.5–0.8 s: 2", "1 s and longer: 2");
        }

        [Test]
        public void TheIsoIsInFullStops()
        {
            var pictures = new[] { 20, 100, 125, 200, 201, 400, 12800, 12801, 102400, int.MaxValue }.Select(iso => OfTheR5 with { Iso = iso }).ToArray();

            ValuesOf(LibraryProperty.Iso, pictures).Should().Equal("Up to 100: 2", "101–200: 2", "201–400: 2", "6401–12800: 1", "12801–25600: 1", "51201–102400: 1", "1677721601–3355443200: 1");
        }

        [Test]
        public void TheFocalLengthIsInRanges()
        {
            var pictures = new[] { 3.99, 15, 15.6, 24, 35, 50, 70, 100, 200, 300, 400, 401, 600, 840 }.Select(focalLength => OfTheR5 with { FocalLength = focalLength }).ToArray();

            ValuesOf(LibraryProperty.FocalLength, pictures).Should().Equal("Up to 15 mm: 2", "16–24 mm: 2", "25–35 mm: 1", "36–50 mm: 1", "51–70 mm: 1", "71–100 mm: 1", "101–200 mm: 1", "201–300 mm: 1", "301–400 mm: 1", "401–600 mm: 2", "Over 600 mm: 1");
        }

        [Test]
        public void TheOrientationAndTheSizeAreAsThePictureIsShown()
        {
            var pictures = new[] { (8192, 5464), (5464, 8192), (5464, 8192), (3393, 3393) }.Select(size => OfTheR5 with { Width = size.Item1, Height = size.Item2 }).ToArray();

            ValuesOf(LibraryProperty.Orientation, pictures).Should().Equal("Portrait: 2", "Landscape: 1", "Square: 1");
            ValuesOf(LibraryProperty.PictureSize, Enumerable.Repeat(pictures, 10).SelectMany(picture => picture).ToArray()).Should().Equal("8192 × 5464: 30", "3393 × 3393: 10");
            ValuesOf(LibraryProperty.Orientation, OfTheR5 with { Width = null }, OfTheR5 with { Height = null }).Should().Equal("Not given: 2");
            ValuesOf(LibraryProperty.PictureSize, OfTheR5 with { Width = null }, OfTheR5 with { Height = null }).Should().Equal("Not given: 2");
        }

        private static CountedPicture[] OfSize(int width, int height, int pictures) => Enumerable.Repeat(OfTheR5 with { Width = width, Height = height }, pictures).ToArray();

        [Test]
        public void ThePicturesLongerThanTwoToOneArePanoramasHoweverManyHaveTheSameSize()
        {
            CountedPicture[] pictures = [.. OfSize(8192, 4096, 10), .. OfSize(8193, 4096, 1), .. OfSize(4011, 15234, 1), .. OfSize(9000, 3000, 12), .. OfSize(int.MaxValue, 1500000000, 10)];

            ValuesOf(LibraryProperty.PictureSize, pictures).Should().Equal("2147483647 × 1500000000: 10", "8192 × 4096: 10", "Panoramas: 14");
            Of(pictures, (LibraryProperty.PictureSize, "Panoramas")).All.Pictures.Should().Be(14);
            Of(pictures, (LibraryProperty.PictureSize, "9000 × 3000")).All.Pictures.Should().Be(0);
        }

        [Test]
        public void TheSizesOfFewerThanTenPicturesAreTheOtherSizes()
        {
            // Turned pictures have the same size
            CountedPicture[] pictures = [.. OfSize(8192, 5464, 6), .. OfSize(5464, 8192, 4), .. OfSize(5472, 3648, 9), .. OfSize(1403, 936, 1)];

            ValuesOf(LibraryProperty.PictureSize, pictures).Should().Equal("8192 × 5464: 10", "Other sizes: 10");
            Of(pictures, (LibraryProperty.PictureSize, "Other sizes")).All.Pictures.Should().Be(10);
        }

        [Test]
        public void ThePanoramasAndTheOtherSizesAreAfterTheSizesAndBeforeTheOnesWithoutASize()
        {
            CountedPicture[] pictures = [.. OfSize(5472, 3648, 10), .. OfSize(8192, 5464, 11), .. OfSize(9000, 3000, 12), .. OfSize(1403, 936, 9), .. OfSize(1401, 936, 9), .. Enumerable.Repeat(Nothing, 20)];

            ValuesOf(LibraryProperty.PictureSize, pictures).Should().Equal("8192 × 5464: 11", "5472 × 3648: 10", "Panoramas: 12", "Other sizes: 18", "Not given: 20");
        }

        [Test]
        public void ACommonSizeStaysWithOnlyAFewPicturesChosen()
        {
            var ofTheTrip = OfTheR5 with { Day = new DateOnly(2024, 5, 20), Camera = "another", Folders = [new PictureFolder("<library>", "240520_Trip")] };
            CountedPicture[] pictures = [.. OfSize(8192, 5464, 9), ofTheTrip, ofTheTrip with { Width = 1403, Height = 936 }];
            string[] expected = ["8192 × 5464: 1", "Other sizes: 1"];

            Of(pictures, (LibraryProperty.Camera, "another")).Counts[LibraryProperty.PictureSize].Select(count => $"{count.Value}: {count.Pictures}").Should().Equal(expected);
            LibraryStatistics.Of(pictures, new Dictionary<LibraryProperty, string>(), ofTheTrip.Day, null).Counts[LibraryProperty.PictureSize].Select(count => $"{count.Value}: {count.Pictures}").Should().Equal(expected);
            LibraryStatistics.Of(pictures, new Dictionary<LibraryProperty, string>(), null, null, null, "trip").Counts[LibraryProperty.PictureSize].Select(count => $"{count.Value}: {count.Pictures}").Should().Equal(expected);
        }

        [Test]
        public void TheValuesToChooseFromAreTheOnesOfTheMostPicturesFirst()
        {
            CountedPicture[] pictures = [OfTheR5, OfTheR5 with { Camera = "Canon EOS 6D" }, Nothing, OfTheR5 with { Camera = "Canon EOS 6D" }, OfTheR5 with { Camera = "Canon EOS 40D" }];

            LibraryStatistics.ValuesOf(pictures, LibraryProperty.Camera).Should().Equal(
                new LibraryCount("Canon EOS 6D", 2, 0, null, null), new LibraryCount("Canon EOS 40D", 1, 0, null, null), new LibraryCount("Canon EOS R5", 1, 0, null, null), new LibraryCount("Not given", 1, 0, null, null));
        }
    }
}
