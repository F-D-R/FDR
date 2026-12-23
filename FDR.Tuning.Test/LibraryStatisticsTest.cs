using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class LibraryStatisticsTest
    {
        private static readonly LibraryPhoto Nothing = new("RAW/1.CR2", 1, default, true, null, null, null, null, null, null, null, null, null, null, null);

        private static readonly LibraryPhoto OfTheR5 = new("RAW/1.CR3", 1, default, true, new DateTime(2024, 5, 17, 5, 23, 21), "Canon EOS R5", "EF600mm f/4L IS II USM", 8192, 5464, 8, 800, 4, 1 / 1000.0, 600, null);

        private static PhotoLibrary LibraryOf(params (string Folder, LibraryPhoto[] Photos)[] folders) =>
            PhotoLibrary.None with { Folders = PhotoLibrary.None.Folders.AddRange(folders.Select(folder => KeyValuePair.Create(folder.Folder, new LibraryFolder(folder.Folder, default, folder.Photos)))) };

        private static LibraryStatistics Of(PhotoLibrary library, params (LibraryProperty Property, string Value)[] chosen) => LibraryStatistics.Of(library, chosen.ToDictionary(value => value.Property, value => value.Value), null, null);

        private static string[] ValuesOf(LibraryProperty property, params LibraryPhoto[] photos) => Of(LibraryOf(("folder", photos))).Counts[property].Select(count => $"{count.Value}: {count.Photos}").ToArray();

        [Test]
        public void EveryPropertyIsCountedInThePagesOrder()
        {
            var statistics = Of(LibraryOf(("folder", [OfTheR5])));

            statistics.Counts.Keys.Should().Equal(Enum.GetValues<LibraryProperty>());
            statistics.Counts.Values.Select(counts => counts.Single().Value).Should()
                .Equal("2024", "Canon EOS R5", "EF600mm f/4L IS II USM", "401–600 mm", "f/4–5.5", "1/1000–1/1600 s", "401–800", "Portrait", "8192 × 5464");
        }

        [Test]
        public void WhatAPhotoDoesntTellIsNotGivenAndLast()
        {
            var statistics = Of(LibraryOf(("folder", [Nothing, Nothing, OfTheR5])));

            foreach (var (property, counts) in statistics.Counts)
                counts.Select(count => (count.Value, count.Photos)).Should().HaveCount(2, "{0}", property).And.HaveElementAt(1, (LibraryStatistics.NotGiven, 2));
        }

        [Test]
        public void TheDaysAreTheFoldersWhereThePhotosHaveNone()
        {
            var library = LibraryOf(("<library>/1998/980510_a", [Nothing, Nothing]), ("<library>/2024/240517_a", [OfTheR5, Nothing, OfTheR5 with { Taken = new DateTime(2024, 5, 19, 23, 59, 59) }]), ("scans", [Nothing]));

            var statistics = Of(library);

            statistics.All.Should().Be(new LibraryCount("", 6, 3, new DateOnly(1998, 5, 10), new DateOnly(2024, 5, 19)));
            statistics.Counts[LibraryProperty.Camera].Should().Equal(
                new LibraryCount("Canon EOS R5", 2, 2, new DateOnly(2024, 5, 17), new DateOnly(2024, 5, 19)),
                new LibraryCount(LibraryStatistics.NotGiven, 4, 2, new DateOnly(1998, 5, 10), new DateOnly(2024, 5, 17)));
            statistics.Counts[LibraryProperty.Year].Select(count => (count.Value, count.Photos)).Should().Equal(("2024", 3), ("1998", 2), (LibraryStatistics.NotGiven, 1));
            Of(LibraryOf(("scans", [Nothing]))).All.Should().Be(new LibraryCount("", 1, 0, null, null));
        }

        [Test]
        public void TheChosenValuesTogetherAreCounted()
        {
            var library = LibraryOf(("folder", [OfTheR5, OfTheR5 with { Orientation = 1 }, OfTheR5 with { Camera = "Canon EOS 6D" }, OfTheR5 with { Orientation = 1, Iso = 100 }, Nothing]));

            Of(library, (LibraryProperty.Camera, "Canon EOS R5")).All.Photos.Should().Be(3);
            var both = Of(library, (LibraryProperty.Camera, "Canon EOS R5"), (LibraryProperty.Orientation, "Landscape"));
            both.All.Photos.Should().Be(2);
            both.Counts[LibraryProperty.Iso].Select(count => count.Value).Should().Equal("Up to 100", "401–800");
            both.Counts[LibraryProperty.Camera].Single().Photos.Should().Be(2);
            Of(library, (LibraryProperty.Camera, LibraryStatistics.NotGiven)).All.Photos.Should().Be(1);
            Of(library, (LibraryProperty.Camera, "another")).All.Photos.Should().Be(0);
            Of(library, (LibraryProperty.Camera, "another")).Counts.Values.Should().AllSatisfy(counts => counts.Should().BeEmpty());
        }

        [TestCase(null, null, 5)]
        [TestCase("2024-05-17", null, 3)]
        [TestCase(null, "2024-05-17", 2)]
        [TestCase("2024-05-17", "2024-05-18", 2)]
        [TestCase("2024-05-18", "2024-05-17", 0)]
        public void TheDaysOfATripCanBeChosen(string? from, string? to, int photos)
        {
            LibraryPhoto On(int day) => OfTheR5 with { Taken = new DateTime(2024, 5, day, 23, 59, 59) };
            var library = LibraryOf(("<library>/2024/240517_a", [On(16), On(17), On(18), On(19)]), ("scans", [Nothing]));

            LibraryStatistics.Of(library, new Dictionary<LibraryProperty, string>(), from == null ? null : DateOnly.Parse(from), to == null ? null : DateOnly.Parse(to)).All.Photos.Should().Be(photos);
        }

        [Test]
        public void TheCamerasWithTheMostPhotosAreFirstAndEqualOnesByName()
        {
            ValuesOf(LibraryProperty.Camera, OfTheR5 with { Camera = "b" }, OfTheR5 with { Camera = "c" }, OfTheR5 with { Camera = "c" }, OfTheR5 with { Camera = "a" }).Should().Equal("c: 2", "a: 1", "b: 1");
        }

        [Test]
        public void TheApertureIsInFullStops()
        {
            var photos = new[] { 1.2, 1.4, 1.8, 2, 2.5, 2.7974, 2.8, 3.5, 4, 4.555154, 5.6, 6.441961, 7.1, 8, 10, 11, 14, 16, 20, 22, 32 }.Select(aperture => OfTheR5 with { Aperture = aperture }).ToArray();

            ValuesOf(LibraryProperty.Aperture, photos).Should().Equal("Wider than f/1.4: 1", "f/1.4–1.9: 2", "f/2–2.7: 2", "f/2.8–3.9: 3", "f/4–5.5: 2", "f/5.6–7.9: 3", "f/8–10.9: 2", "f/11–15.9: 2", "f/16–21.9: 2", "f/22 and narrower: 2");
        }

        [Test]
        public void TheShutterSpeedIsInFullStops()
        {
            // The fractions as cameras write them, as powers of two, and rounded by other programs
            var photos = new[] { 1 / 32000.0, 1 / 8000.0, 1 / 6400.0, 1 / 4096.0, 1 / 4000.0, 1 / 2500.0, 1 / 1024.0, 0.0009760018, 1 / 1000.0, 1 / 1000f, 1 / 800.0, 1 / 500.0, 1 / 320.0, 1 / 128.0, 1 / 125.0, 1 / 100.0, 1 / 64.0, 1 / 60.0, 1 / 50.0, 1 / 30.0, 1 / 20.0, 1 / 15.0, 1 / 10.0, 1 / 8.0, 1 / 6.0, 1 / 4.0, 0.3, 0.4, 0.5, 0.8, 1, 30 }
                .Select(shutter => OfTheR5 with { Shutter = shutter }).ToArray();

            ValuesOf(LibraryProperty.ShutterSpeed, photos).Should().Equal("1/8000 s and shorter: 2", "1/4000–1/6400 s: 3", "1/2000–1/3200 s: 1", "1/1000–1/1600 s: 4", "1/500–1/800 s: 2", "1/250–1/400 s: 1", "1/125–1/200 s: 2", "1/60–1/100 s: 3",
                "1/30–1/50 s: 2", "1/15–1/25 s: 2", "1/8–1/13 s: 2", "1/4–1/6 s: 2", "0.3–0.4 s: 2", "0.5–0.8 s: 2", "1 s and longer: 2");
        }

        [Test]
        public void TheIsoIsInFullStops()
        {
            var photos = new[] { 20, 100, 125, 200, 201, 400, 12800, 12801, 102400, int.MaxValue }.Select(iso => OfTheR5 with { Iso = iso }).ToArray();

            ValuesOf(LibraryProperty.Iso, photos).Should().Equal("Up to 100: 2", "101–200: 2", "201–400: 2", "6401–12800: 1", "12801–25600: 1", "51201–102400: 1", "1677721601–3355443200: 1");
        }

        [Test]
        public void TheFocalLengthIsInRanges()
        {
            var photos = new[] { 3.99, 15, 15.6, 24, 35, 50, 70, 100, 200, 300, 400, 401, 600, 840 }.Select(focalLength => OfTheR5 with { FocalLength = focalLength }).ToArray();

            ValuesOf(LibraryProperty.FocalLength, photos).Should().Equal("Up to 15 mm: 2", "16–24 mm: 2", "25–35 mm: 1", "36–50 mm: 1", "51–70 mm: 1", "71–100 mm: 1", "101–200 mm: 1", "201–300 mm: 1", "301–400 mm: 1", "401–600 mm: 2", "Over 600 mm: 1");
        }

        [Test]
        public void TheOrientationAndTheSizeAreAsThePhotoIsShown()
        {
            var photos = new[] { (8192, 5464, 1), (8192, 5464, 6), (5464, 8192, 1), (3393, 3393, 1) }.Select(size => OfTheR5 with { Width = size.Item1, Height = size.Item2, Orientation = size.Item3 }).ToArray();

            ValuesOf(LibraryProperty.Orientation, photos).Should().Equal("Portrait: 2", "Landscape: 1", "Square: 1");
            ValuesOf(LibraryProperty.PictureSize, photos).Should().Equal("8192 × 5464: 3", "3393 × 3393: 1");
        }

        [Test]
        public void TheValuesToChooseFromAreTheOnesOfTheMostPhotosFirst()
        {
            var library = LibraryOf(("a", [OfTheR5, OfTheR5 with { Camera = "Canon EOS 6D" }, Nothing]), ("b", [OfTheR5 with { Camera = "Canon EOS 6D" }, OfTheR5 with { Camera = "Canon EOS 40D" }]));

            LibraryStatistics.ValuesOf(library, LibraryProperty.Camera).Select(value => (value.Value, value.Photos)).Should().Equal(("Canon EOS 6D", 2), ("Canon EOS 40D", 1), ("Canon EOS R5", 1), ("Not given", 1));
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
            statistics.Counts.Values.Should().AllSatisfy(counts => counts.Single().Photos.Should().Be(1));
            Of(library, (LibraryProperty.PictureSize, "15234 × 4011")).All.Photos.Should().Be(0);
            Of(LibraryOf(("<library>/1998/980510_a", [scan]))).All.Photos.Should().Be(0);
        }
    }
}
