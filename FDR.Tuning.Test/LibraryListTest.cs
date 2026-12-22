using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class LibraryListTest : TuningTestBase
    {
        private static readonly DateTime changed = new DateTime(2024, 5, 18, 6, 0, 0, DateTimeKind.Utc).AddTicks(1234567);

        private static readonly LibraryPhoto Whole = new("RAW/1.CR3", 1234, changed, true, new DateTime(2024, 5, 17, 5, 23, 21, 70), "Canon EOS R5m2", "EF600mm f/4L IS II USM", 8192, 5464, 8, 800, 4.5, 0.0005, 600, null);
        private static readonly LibraryPhoto Scan = new("2.jpg", 99, changed, false, null, null, null, null, null, null, null, null, null, null, "It's damaged.");

        private string WorkFolderPath => Path.Combine(tempFolderPath, "work");

        private LibraryList NewList() => new(WorkFolderPath);

        private string[] Lines => File.ReadAllLines(NewList().FilePath);

        private static LibraryFolder Folder(string name, params LibraryPhoto[] photos) => new("<library>/2024/" + name, new DateTime(2026, 12, 22, 1, 2, 3), photos);

        private static PhotoLibrary LibraryOf(params LibraryFolder[] folders) => PhotoLibrary.None with { Folders = PhotoLibrary.None.Folders.AddRange(folders.Select(folder => KeyValuePair.Create(folder.Folder, folder))) };

        [Test]
        public void TheFoldersBeforeTheFirstDigitalPhotoAreScans()
        {
            var film = Whole with { Camera = null, Taken = null };
            var library = LibraryOf(
                Folder("990405_a", film, film with { Taken = new DateTime(2000, 1, 23) }),
                Folder("031224_b", film with { Camera = "a scanner" }),
                Folder("040104_c", film),
                Folder("040107_d", film, film with { Camera = "a camera", Taken = new DateTime(1980, 1, 1) }),
                Folder("040111_e", film),
                Folder("240517_f", Whole),
                Folder("without a day", film));

            library.WithoutScans().Folders.Keys.Select(name => name[^1]).Should().BeEquivalentTo(['d', 'e', 'f', 'y']);
        }

        // All of them are scans then, or their days aren't known
        [Test]
        public void WithoutADigitalPhotoWithADayEveryFolderStays()
        {
            var film = Whole with { Camera = null, Taken = null };

            LibraryOf(Folder("990405_a", film), Folder("without a day", Whole)).WithoutScans().Folders.Should().HaveCount(2);
            PhotoLibrary.None.WithoutScans().Folders.Should().BeEmpty();
        }

        [Test]
        public void AListThatIsntThereIsEmptyAndIsntMade()
        {
            NewList().Load().Folders.Should().BeEmpty();

            Directory.Exists(WorkFolderPath).Should().BeFalse();
        }

        [Test]
        public void AFolderIsKeptWithEverythingOfItsPhotos()
        {
            var folder = Folder("240517_a", Whole, Scan);

            NewList().Save(folder);

            NewList().Load().Should().BeEquivalentTo(new { UnreadableLines = 0 });
            NewList().Load().Folders.Values.Should().ContainSingle().Which.Should().BeEquivalentTo(folder);
            NewList().Load().Folders.Values.Single().Photos.Should().Equal(Whole, Scan);
            Lines.Should().Equal("""{"folder":"<library>/2024/240517_a","read":"2026-12-22T01:02:03","photos":[{"name":"RAW/1.CR3","length":1234,"changed":"2024-05-18T06:00:00.1234567Z","hasJpg":true,"taken":"2024-05-17T05:23:21.07","camera":"Canon EOS R5m2","lens":"EF600mm f/4L IS II USM","width":8192,"height":5464,"orientation":8,"iso":800,"aperture":4.5,"shutter":0.0005,"focalLength":600.0},{"name":"2.jpg","length":99,"changed":"2024-05-18T06:00:00.1234567Z","error":"It's damaged."}]}""");
        }

        [Test]
        public void ALaterLineOfAFolderCountsAndAnEmptyOneTakesItOut()
        {
            var list = NewList();
            list.Save(Folder("240517_a", Whole));
            list.Save(Folder("240518_b", Whole));
            list.Save(Folder("240517_a", Scan));
            list.Save(Folder("240518_b"));

            foreach (var one in new[] { list, NewList() })
                one.Load().Folders.Values.Should().ContainSingle().Which.Photos.Should().Equal(Scan);
            Lines.Should().HaveCount(4);
        }

        [Test]
        public void TidyingLeavesTheLinesThatCount()
        {
            var list = NewList();
            list.Save(Folder("240517_a", Whole));
            list.Save(Folder("240517_a", Scan));
            list.Save(Folder("240519_c", Whole));
            list.Save(Folder("240518_b", Whole));
            list.Save(Folder("240518_b"));
            File.AppendAllText(list.FilePath, "{\"folder\":\"<library>/2024/24052");

            list.Tidy();

            Lines.Select(line => line.Split('"')[3]).Should().Equal("<library>/2024/240519_c", "<library>/2024/240517_a");
            Directory.GetFiles(WorkFolderPath).Should().ContainSingle();
            foreach (var one in new[] { list, NewList() })
            {
                one.Load().UnreadableLines.Should().Be(0);
                one.Load().Folders.Values.SelectMany(folder => folder.Photos).Should().BeEquivalentTo([Whole, Scan]);
            }
        }

        [Test]
        public void ATidyListIsntWrittenAgain()
        {
            var list = NewList();
            list.Save(Folder("240517_a", Whole));
            var written = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(list.FilePath, written);

            list.Tidy();
            NewList().Tidy();

            File.GetLastWriteTimeUtc(list.FilePath).Should().Be(written);
        }

        [TestCase("not a line")]
        [TestCase("{}")]
        [TestCase("{\"folder\":\"<library>/2024/240517_a\"}")]
        [TestCase("{\"photos\":[]}")]
        [TestCase("{\"folder\":\"<library>/2024/240517_a\",\"photos\":[{\"name\"")]
        [TestCase("{\"folder\":\"<library>/2024/240517_a\",\"photos\":[]}{\"folder\":\"<library>/2024/240517_a\",\"photos\":[]}")]
        public void ALineThatCantBeReadIsCounted(string line)
        {
            var list = NewList();
            list.Save(Folder("240517_a", Whole));
            File.AppendAllText(list.FilePath, line);

            list.Save(Folder("240518_b", Scan));

            foreach (var one in new[] { list, NewList() })
            {
                one.Load().UnreadableLines.Should().Be(1);
                one.Load().Folders.Should().HaveCount(2);
            }
            Lines.Should().HaveCount(3);
        }

        [Test]
        public void WhatAnotherProgramAddsIsReadToo()
        {
            var list = NewList();
            list.Load();
            NewList().Save(Folder("240517_a", Whole));

            list.Load().Folders.Should().ContainSingle();
        }

        [TestCase(100, 200, 1, true)]
        [TestCase(200, 100, 1, false)]
        [TestCase(200, 100, 6, true)]
        [TestCase(200, 100, 3, false)]
        [TestCase(200, 100, 5, true)]
        [TestCase(100, 200, 8, false)]
        [TestCase(200, 100, null, false)]
        [TestCase(null, 100, 1, null)]
        public void APortraitIsHigherThanWideAsItsShown(int? width, int? height, int? orientation, bool? isPortrait)
        {
            LibraryPhoto.IsPortraitOf(width, height, orientation).Should().Be(isPortrait);
        }
    }
}
