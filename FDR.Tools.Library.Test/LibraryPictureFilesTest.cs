using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    [Platform("Win")]
    public class LibraryPictureFilesTest : LibraryTestBase
    {
        private LibraryPictureFiles Read(string baseName) => LibraryPictureFiles.Read(LibraryPath, baseName)!;

        private string[] InfoOf(PhotoInfo info)
        {
            var name = $"240517_{database.Files().Count() + 1:000}";
            AddWith(name, info, $"{name}.jpg");
            return [.. Read(name).ShootingInfo];
        }

        [Test]
        public void ThePicturesFilesAreInTheirOrderAndTheMissingOnesLast()
        {
            Add("240517_001", "10:11:12.34", "2024/240517_001c.jpg", "2024/240517_001.jpg", "2024/RAW/240517_001m.CR3", "2024/RAW/240517_001.CR3", "2024/Copy/240517_001.jpg|missing 2024-06-01", "2024/Copy/240517_001.CR3|missing 2024-06-02");
            Add("240517_002", "10:11:13", "2024/240517_002.jpg");

            var picture = Read("240517_001");

            picture.Files.Select(file => $"{file.File.Folder.Root}/{file.File.Folder.Path}/{file.File.Name} {file.MissingSince:yyyy-MM-dd}".Trim()).Should().Equal(
                "<library>/Photos/2024/RAW/240517_001.CR3", "<library>/Photos/2024/240517_001.jpg", "<library>/Photos/2024/RAW/240517_001m.CR3", "<library>/Photos/2024/240517_001c.jpg",
                "<library>/Photos/2024/Copy/240517_001.CR3 2024-06-02", "<library>/Photos/2024/Copy/240517_001.jpg 2024-06-01");
            picture.Captured.Should().Be(TimeOf("10:11:12.34"));
        }

        [Test]
        public void AllThatTheCameraRecordedIsThereAsInTheList()
        {
            AddWith("240517_001", new PhotoInfo() { Captured = TimeOf("10:11:12.34"), Lens = "RF100-500mm", FocusDistance = 12.34 }, "240517_001.CR3", "240517_001.jpg");

            var attributes = Read("240517_001").Attributes;

            attributes.Select(attribute => $"{attribute.Name}: {attribute.Text}").Should().Equal("Shooting time: 2024-05-17 10:11:12.34", "Lens: RF100-500mm", "Focus distance: 12.34 m");
            attributes.Should().Equal(PictureAttributes.Read(LibraryPath, "240517_001"));
        }

        [Test]
        public void EachFileHasItsOwnSize()
        {
            Add("240517_001", "10:11:12.34", "240517_001.CR3|size 45000000|modified 2024-05-18", "240517_001c.jpg|size 2000000");
            TestFastStone.Execute(LibraryPath, "update file set width = 8192, height = 5464 where name = '240517_001.CR3'");

            var files = Read("240517_001").Files;

            files.Select(file => (file.File.Size, file.File.Modified, file.Width, file.Height)).Should().Equal((45000000, new DateTime(2024, 5, 18), 8192, 5464), (2000000, null, null, null));
        }

        [Test]
        public void TheTextsAreThePicturesAndTheOwnOnesOfItsFiles()
        {
            database.InTransaction(() => database.Save([new("hu", "magyar"), new("en", "English"), new("fr", "français", true)]));
            Add("240517_001", null, "240517_001.CR3", "240517_001c.jpg", "240517_001s.jpg|missing 2024-06-01");
            TestFastStone.Execute(LibraryPath, "update picture set title_en = 'Heron', title_hu = 'Gém', title_fr = 'Héron'");
            TestFastStone.Execute(LibraryPath, "update file set title_en = 'Grey heron', title_fr = 'Héron cendré' where name = '240517_001c.jpg'");
            TestFastStone.Execute(LibraryPath, "update file set keywords_hu = 'madár' where name = '240517_001s.jpg'");

            var picture = Read("240517_001");

            picture.Languages.Select(language => language.Code).Should().Equal("hu", "en");
            picture.Texts.Should().Equal(new Dictionary<string, string>() { ["title_hu"] = "Gém", ["title_en"] = "Heron" });
            picture.Files.Select(file => string.Join(", ", file.Texts.Select(text => $"{text.Key}={text.Value}"))).Should().Equal("", "title_en=Grey heron", "keywords_hu=madár");
        }

        [Test]
        public void TheNameIsAsInTheLibrary()
        {
            Add("240517_001a", null, "240517_001a.jpg");

            Read("240517_001A").BaseName.Should().Be("240517_001a");
        }

        [Test]
        public void TheRootsAreCounted()
        {
            Add("240517_001", null, "240517_001.jpg");
            Read("240517_001").Roots.Should().Be(1);

            database.InTransaction(() => database.AddRoot("<library>/Scans"));

            Read("240517_001").Roots.Should().Be(2);
        }

        [Test]
        public void ItsReadWhileTheLibraryIsBeingChanged()
        {
            Add("240517_001", null, "240517_001.jpg");

            database.InTransaction(() =>
            {
                database.AddRoot("<library>/Scans");
                Read("240517_001").Roots.Should().Be(1);
            });
        }

        [Test]
        public void ThereIsNoPictureWithoutALibraryOrWithAnUnknownName()
        {
            Add("240517_001", null, "240517_001.jpg");

            LibraryPictureFiles.Read(LibraryPath, "240517_002").Should().BeNull();
            LibraryPictureFiles.Read(Path.Combine(tempFolderPath, "place", "library.db"), "240517_001").Should().BeNull();
            Directory.Exists(Path.Combine(tempFolderPath, "place")).Should().BeFalse();
        }

        [Test]
        [SetCulture("hu-HU")]
        public void TheShootingInfoIsWrittenAsTheCamerasShowIt()
        {
            InfoOf(new PhotoInfo() { Camera = Camera, Lens = "RF100-500mm", FocalLength = 500, Aperture = 7.1, ShutterSpeed = 1 / 2000.0, Iso = 12800, ExposureCompensation = -2 / 3.0 })
                .Should().Equal(Camera, "RF100-500mm", "500 mm", "f/7.1", "1/2000 s", "ISO 12800", "-0.7 EV");
        }

        [TestCase(0.00100000005, "1/1000 s")]
        [TestCase(0.016666, "1/60 s")]
        [TestCase(0.25, "1/4 s")]
        [TestCase(0.3, "0.3 s")]
        [TestCase(0.4, "0.4 s")]
        [TestCase(1, "1 s")]
        [TestCase(2.5, "2.5 s")]
        [TestCase(30, "30 s")]
        [TestCase(0, "0 s")]
        public void AShutterSpeedIsAFractionUpToAQuarterOfASecond(double seconds, string expected)
        {
            InfoOf(new PhotoInfo() { ShutterSpeed = seconds }).Should().Equal(expected);
        }

        [Test]
        public void WhatIsntKnownIsLeftOut()
        {
            InfoOf(new PhotoInfo() { Aperture = 8, ExposureCompensation = 0 }).Should().Equal("f/8");
            InfoOf(new PhotoInfo() { ExposureCompensation = 1 / 3.0 }).Should().Equal("+0.3 EV");
            InfoOf(new PhotoInfo()).Should().BeEmpty();
        }

        [TestCase("2024/240517_Place", 1, "2024/240517_Place")]
        [TestCase("2024/240517_Place", 2, "<library>/Photos/2024/240517_Place")]
        [TestCase("", 1, "<library>/Photos")]
        [TestCase("", 2, "<library>/Photos")]
        public void AFolderIsWrittenWithItsRootWhereThatsNeeded(string path, int roots, string expected)
        {
            new PictureFolder("<library>/Photos", path).TextAmong(roots).Should().Be(expected);
        }
    }
}
