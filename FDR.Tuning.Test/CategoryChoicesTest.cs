using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using FDR.Tools.Library;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class CategoryChoicesTest
    {
        private static readonly CategoryChoices Any = new(PhotoSource.Library, null, null, null, null, null, null, default, default, null);

        private static readonly LibraryPhoto Portrait = new("RAW/1.CR3", 1, default, false, null, "Canon EOS R5m2", null, 8192, 5464, 8, null, null, null, null, null);
        private static readonly LibraryPhoto Scan = new("1.jpg", 1, default, false, null, null, null, 3000, 2000, null, null, null, null, null, null);

        private static readonly PhotoLibrary Library = new[] { "<library>/2023/230517_a", "<library>/2024/240517_a", "<library>/2024/240517_a/more", "<library>/2024/240517_ab", "<library>/2024/240519_b" }
            .Aggregate(PhotoLibrary.None, (library, name) => library with { Folders = library.Folders.Add(name, new LibraryFolder(name, default, [Portrait with { HasJpg = true }])) });

        private static string[] FoldersOf(CategoryChoices choices, params (string, IReadOnlyCollection<SampleCategory>)[] sampleFolders) =>
            choices.FoldersOf(Library, sampleFolders).Select(folder => folder.Folder["<library>/".Length..]).Order(StringComparer.Ordinal).ToArray();

        [Test]
        public void WithoutAChoiceEveryPhotoFits()
        {
            Any.Fits(Portrait).Should().BeTrue();
            Any.Fits(Scan).Should().BeTrue();
        }

        [Test]
        public void EachChoiceIsLookedAt()
        {
            void OnlyFits(CategoryChoices choices, bool portrait, bool scan) => (choices.Fits(Portrait), choices.Fits(Scan)).Should().Be((portrait, scan), choices.ToString());

            OnlyFits(Any with { Camera = "Canon EOS R5m2" }, true, false);
            OnlyFits(Any with { Camera = LibraryStatistics.NotGiven }, false, true);
            OnlyFits(Any with { Orientation = "Portrait" }, true, false);
            OnlyFits(Any with { Orientation = "Landscape" }, false, true);
            OnlyFits(Any with { PictureSize = "8192 × 5464" }, true, false);
            OnlyFits(Any with { PictureSize = "3000 × 2000" }, false, true);
            OnlyFits(Any with { IsTracked = true }, true, false);
            // Seen only when the photo is read, as a CR3 needn't have tracked anything
            OnlyFits(Any with { IsTracked = false }, true, true);
        }

        private static SamplePhoto Sample(string id, string? folder, string? camera, PhotoData? data, string? copy = "copy", string extension = ".CR3") =>
            new(id, null, id + extension, folder, camera, null, default, copy, data);

        private static readonly Samples Samples = new (SamplePhoto Photo, CategoryAnswer? Answer)[]
        {
            (Sample("bird", "<library>/2024/240517_a/RAW", "One", new PhotoData(8192, 5464, 8, null, null, null, null, null, null)), CategoryAnswer.Bird),
            (Sample("boat", "<library>/2024/240517_ab/RAW", "One", new PhotoData(8192, 5464, 1, null, null, null, null, null, null)), CategoryAnswer.Vehicles),
            (Sample("car", "<library>/2023/230517_a/RAW", "Two", new PhotoData(3000, 2000, 1, null, null, null, null, null, null)), CategoryAnswer.Vehicles),
            (Sample("unknown", null, null, null), CategoryAnswer.Bird),
            (Sample("skipped", "<library>/2023/230517_a/RAW", "Two", null), CategoryAnswer.Skip),
            (Sample("skippedJpg", "<library>/2023/230517_a", "Two", null, "copy", ".jpg"), CategoryAnswer.Skip),
            (Sample("scan", "<library>/2023/230517_a", "Two", null, "copy", ".jpg"), CategoryAnswer.Bird),
            (Sample("gone", "<library>/2023/230517_a/RAW", "Two", null, null), CategoryAnswer.Bird),
            (Sample("open", "<library>/2023/230517_a/RAW", "Two", null), null)
        }.Aggregate(Samples.None, (samples, sample) => samples.With(sample.Photo).With(sample.Answer is { } answer ? new CategoryGiven(sample.Photo.Id, answer, default) : null));

        private static string SamplesFor(CategoryChoices choices) => string.Join(' ', Samples.Photos.Values.Where((choices with { Source = PhotoSource.Checked }).FitOf(Samples)).Select(photo => photo.Id).Order(StringComparer.Ordinal));

        [Test]
        public void SamplesWithAnAnswerAreFoundByTheChoicesToo()
        {
            SamplesFor(Any).Should().Be("bird boat car unknown", "a JPG alone isn't used any more, and one without a copy can't be shown");
            SamplesFor(Any with { Answer = CategoryAnswer.Bird }).Should().Be("bird unknown");
            SamplesFor(Any with { Answer = CategoryAnswer.Vehicles }).Should().Be("boat car");
            SamplesFor(Any with { Answer = CategoryAnswer.Skip }).Should().Be("skipped skippedJpg", "what was skipped can be taken back");
            SamplesFor(Any with { Camera = "One" }).Should().Be("bird boat");
            SamplesFor(Any with { Camera = LibraryStatistics.NotGiven }).Should().Be("unknown");
            SamplesFor(Any with { Orientation = LibraryStatistics.Portrait }).Should().Be("bird");
            SamplesFor(Any with { Orientation = LibraryStatistics.Landscape }).Should().Be("boat car");
            SamplesFor(Any with { PictureSize = "3000 × 2000" }).Should().Be("car");
            SamplesFor(Any with { Answer = CategoryAnswer.Vehicles, Camera = "One", Orientation = LibraryStatistics.Landscape }).Should().Be("boat");
        }

        [TestCase("  ", "bird boat car unknown")]
        [TestCase("<library>/2024", "bird boat")]
        [TestCase(@"<library>\2024\240517_a\", "bird")]
        [TestCase("240517_A", "bird")]
        [TestCase("0517_a", "bird boat car")]
        [TestCase("2022", "")]
        public void ASamplesFolderIsFoundAsANewPhotos(string folder, string expected)
        {
            SamplesFor(Any with { Folder = folder }).Should().Be(expected);
        }

        [TestCase(null, "2023/230517_a 2024/240517_a 2024/240517_a/more 2024/240517_ab 2024/240519_b")]
        [TestCase("  ", "2023/230517_a 2024/240517_a 2024/240517_a/more 2024/240517_ab 2024/240519_b")]
        [TestCase("<library>/2024", "2024/240517_a 2024/240517_a/more 2024/240517_ab 2024/240519_b")]
        [TestCase(@" <library>\2024\ ", "2024/240517_a 2024/240517_a/more 2024/240517_ab 2024/240519_b")]
        [TestCase("<library>/2024/240517_a", "2024/240517_a 2024/240517_a/more")]
        [TestCase("0517_A", "2023/230517_a 2024/240517_a 2024/240517_a/more 2024/240517_ab")]
        [TestCase("nothing like it", "")]
        public void AFolderIsFoundByItsPlaceOrAPartOfItsName(string? text, string expected)
        {
            FoldersOf(Any with { Folder = text }).Should().Equal(expected.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        }

        // A year's folder, not the shoots of May 2020 too
        [TestCase("2005", "2005/050501_a 2005/050502_b")]
        [TestCase("2005/", "2005/050501_a 2005/050502_b")]
        [TestCase("20053", "2020/200531_c")]
        [TestCase("050502_B", "2005/050502_b")]
        public void AFolderOfExactlyThatNameComesBeforeAPartOfOne(string text, string expected)
        {
            var library = new[] { "<library>/2005/050501_a", "<library>/2005/050502_b", "<library>/2020/200531_c" }
                .Aggregate(PhotoLibrary.None, (library, name) => library with { Folders = library.Folders.Add(name, new LibraryFolder(name, default, [Portrait with { HasJpg = true }])) });

            (Any with { Folder = text }).FoldersOf(library, []).Select(folder => folder.Folder["<library>/".Length..]).Should().BeEquivalentTo(expected.Split(' '));
        }

        [TestCase(null, "2004/040107_a 2020/200105_c")]
        [TestCase("2004", "2004/040107_a")]
        [TestCase("2001", "", Description = "not the shoot of January 2020")]
        [TestCase("jpgs", "")]
        public void OnlyFoldersWithARawAndItsJpgAreOffered(string? text, string expected)
        {
            var whole = Portrait with { HasJpg = true };
            var library = new (string Name, LibraryPhoto[] Photos)[] { ("2001/010501 jpgs", [Scan]), ("2004/040107_a", [Scan, whole, Portrait]), ("2004/040111_b", [Portrait]), ("2020/200105_c", [whole]) }
                .Aggregate(PhotoLibrary.None, (library, folder) => library with { Folders = library.Folders.Add("<library>/" + folder.Name, new LibraryFolder("<library>/" + folder.Name, default, folder.Photos)) });

            var folders = (Any with { Folder = text }).FoldersOf(library, []);

            folders.Select(folder => folder.Folder["<library>/".Length..]).Should().BeEquivalentTo(expected.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            folders.SelectMany(folder => folder.Photos).Should().OnlyContain(photo => photo == whole);
        }

        [Test]
        public void TheMarkOfTheClosestSampleFolderCounts()
        {
            (string, IReadOnlyCollection<SampleCategory>)[] marks = [("<library>", [SampleCategory.Animal]), ("<library>/2024/240517_a", [SampleCategory.Landscape, SampleCategory.Buildings]), ("<library>/2023", [])];

            FoldersOf(Any with { MostlyShows = SampleCategory.Landscape }, marks).Should().Equal("2024/240517_a", "2024/240517_a/more");
            FoldersOf(Any with { MostlyShows = SampleCategory.Animal }, marks).Should().Equal("2024/240517_ab", "2024/240519_b");
            FoldersOf(Any with { MostlyShows = SampleCategory.Animal, Folder = "_ab" }, marks).Should().Equal("2024/240517_ab");
            FoldersOf(Any with { MostlyShows = SampleCategory.Vehicles }, marks).Should().BeEmpty();
            FoldersOf(Any with { MostlyShows = SampleCategory.Vehicles }).Should().BeEmpty();
        }
    }
}
