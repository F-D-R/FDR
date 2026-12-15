using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AngleSharp.Html.Dom;
using AwesomeAssertions;
using FDR.Tools.Library;
using FDR.Tools.Library.Test;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;

namespace FDR.Web.Test
{
    // A command page's form sent as the user fills it in: the run it starts, on the folder given, with the page's settings
    // rather than the saved ones
    public class RunsFromTheCommandPagesTest : WebTestBase
    {
        internal static readonly DateTime Taken = new(2024, 5, 17, 6, 12, 34);

        // A JPG as a camera writes it, dated in its EXIF and on its file
        internal static string WriteJpg(string folder, string name, int width, int height, Rgb24 color)
        {
            var path = Path.Combine(folder, name);
            using (var image = new Image<Rgb24>(width, height, color))
            {
                var exif = new ExifProfile();
                exif.SetValue(ExifTag.DateTimeOriginal, Taken.ToString("yyyy:MM:dd HH:mm:ss"));
                image.Metadata.ExifProfile = exif;
                image.SaveAsJpeg(path);
            }
            File.SetCreationTime(path, Taken);
            File.SetLastWriteTime(path, Taken);
            return path;
        }

        internal static string WriteJpg(string folder, string name) => WriteJpg(folder, name, 40, 30, new Rgb24(40, 120, 60));

        // Cleanup tells a RAW by its extension alone
        private static void WriteRaw(string folder, string name) => File.WriteAllText(Path.Combine(folder, name), "raw");

        internal static void WriteCr2(string folder, string name) =>
            File.WriteAllBytes(Path.Combine(folder, name), TestRaws.Cr2(TestRaws.Jpeg(96, 64), TestRaws.Jpeg(16, 12), TestRaws.LosslessJpeg(4000, 3000)));

        // The photos the user sees, without the hidden hash files
        internal static string[] NamesIn(string folder) => Directory.GetFiles(folder).Select(Path.GetFileName).Where(name => !name!.StartsWith('.')).Order().ToArray()!;

        [Test]
        public async Task HashGivesEachPhotoItsHashFile()
        {
            var folder = NewFolder("hash");
            WriteJpg(folder, "IMG_0001.jpg");
            WriteJpg(folder, "IMG_0002.jpg");

            var (run, output) = await Run("/Hash", form => Fill(form, "Folder", folder));

            run.Operation.Should().Be(Operation.Hash);
            run.Folders.Should().Equal(folder);
            File.Exists(Path.Combine(folder, ".IMG_0001.jpg.md5")).Should().BeTrue();
            File.Exists(Path.Combine(folder, ".IMG_0002.jpg.md5")).Should().BeTrue();
            ShouldHaveEndedWell(output);
        }

        [Test]
        public async Task VerifyReportsAPhotoChangedSinceItWasHashed()
        {
            var folder = NewFolder("verify");
            WriteJpg(folder, "IMG_0001.jpg");
            WriteJpg(folder, "IMG_0002.jpg");
            new Verify(new MemoryReporter()).HashFolder(new DirectoryInfo(folder));
            // Other pixels on the same date, as a disk's fault changes a photo
            WriteJpg(folder, "IMG_0002.jpg", 40, 30, new Rgb24(200, 30, 30));

            var (run, output) = await Run("/Verify", form => Fill(form, "Folder", folder));

            run.Operation.Should().Be(Operation.Verify);
            run.Folders.Should().Equal(folder);
            ((int)output["errors"]!).Should().BeGreaterThan(0);
            LinesOf(output).Should().Contain(line => line.Contains("IMG_0002.jpg")).And.NotContain(line => line.Contains("IMG_0001.jpg"));
        }

        [Test]
        public async Task CleanupDeletesTheRawWhoseJpgWasDeleted()
        {
            var folder = NewFolder("cleanup");
            var raws = NewFolder("cleanup", "RAW");
            WriteJpg(folder, "IMG_0001.jpg");
            WriteRaw(raws, "IMG_0001.CR2");
            WriteRaw(raws, "IMG_0002.CR2");

            var (run, output) = await Run("/Cleanup", form => Fill(form, "Folder", folder));

            run.Operation.Should().Be(Operation.Cleanup);
            ShouldHaveEndedWell(output);
            NamesIn(raws).Should().Equal("IMG_0001.CR2");
        }

        [Test]
        public async Task CleanupWithSimulateDeletesNothing()
        {
            var folder = NewFolder("simulate");
            var raws = NewFolder("simulate", "RAW");
            WriteJpg(folder, "IMG_0001.jpg");
            WriteRaw(raws, "IMG_0001.CR2");
            WriteRaw(raws, "IMG_0002.CR2");

            var (_, output) = await Run("/Cleanup", form =>
            {
                Fill(form, "Folder", folder);
                Tick(form, "Simulate", true);
            });

            ShouldHaveEndedWell(output);
            NamesIn(raws).Should().Equal("IMG_0001.CR2", "IMG_0002.CR2");
        }

        [Test]
        public async Task RenameUsesThePatternOnThePage()
        {
            var folder = NewFolder("rename");
            WriteJpg(folder, "IMG_0001.jpg");
            WriteJpg(folder, "IMG_0002.jpg");

            var (run, output) = await Run("/Rename?config=test-rename", form =>
            {
                ValueOf(form, "RenameConfig.FilenamePattern").Should().Be("test_{name}");
                Fill(form, "RenameConfig.FilenamePattern", "web_{name}");
                Fill(form, "Folder", folder);
            });

            run.Operation.Should().Be(Operation.Rename);
            ShouldHaveEndedWell(output);
            LinesOf(output).First().Should().Contain("\"web_{name}\"");
            NamesIn(folder).Should().Equal("web_IMG_0001.jpg", "web_IMG_0002.jpg");
            // The details are kept without asking for them, in a section the user opens
            output["entries"]!.Where(entry => (string)entry["messageType"]! == "Verbose").Select(entry => (string)entry["text"]!).Should().Contain(line => line.Contains("web_IMG_0001.jpg"));
            (await OpenPage($"/Output?id={run.Id}")).QuerySelector("#details")!.HasAttribute("open").Should().BeFalse();
        }

        [Test]
        public async Task RenameWithSimulateRenamesNothingAndListsTheNewNames()
        {
            var folder = NewFolder("rename-simulate");
            WriteJpg(folder, "IMG_0002.jpg");
            WriteJpg(folder, "IMG_0001.jpg");

            var (_, output) = await Run("/Rename?config=test-rename", form =>
            {
                Fill(form, "RenameConfig.FilenamePattern", "web_{name}");
                Fill(form, "Folder", folder);
                Tick(form, "Simulate", true);
                // The box's tooltip is the rename's own text of -simulate
                form.QuerySelector("input[type=checkbox][name=Simulate]")!.GetAttribute("data-bs-title").Should().Be(CommandLine.DescriptionOf(CommandLineOption.Simulate, Operation.Rename));
            });

            ShouldHaveEndedWell(output);
            NamesIn(folder).Should().Equal("IMG_0001.jpg", "IMG_0002.jpg");
            LinesOf(output).First().Should().EndWith("(nothing is renamed)");
            // The list as one entry with the pairs, which the page shows as a table
            var list = output["entries"]!.Single(entry => (string)entry["entryType"]! == "NameChanges");
            ((string)list["messageType"]!).Should().Be("Info");
            list["nameChanges"]!.Select(change => ((string)change["from"]!, (string)change["to"]!)).Should().Equal(("IMG_0001.jpg", "web_IMG_0001.jpg"), ("IMG_0002.jpg", "web_IMG_0002.jpg"));
        }

        [Test]
        public async Task ResizeUsesTheSizeOnThePage()
        {
            var folder = NewFolder("resize");
            WriteJpg(folder, "IMG_0001.jpg", 200, 100, new Rgb24(40, 120, 60));

            var (run, output) = await Run("/Resize?config=test-resize", form =>
            {
                ValueOf(form, "ResizeConfig.MaxWidth").Should().Be("100");
                Fill(form, "ResizeConfig.MaxWidth", "50");
                Fill(form, "ResizeConfig.MaxHeight", "50");
                Fill(form, "Folder", folder);
            });

            run.Operation.Should().Be(Operation.Resize);
            ShouldHaveEndedWell(output);
            var copy = Image.Identify(Path.Combine(folder, "small", NamesIn(Path.Combine(folder, "small")).Single()));
            (copy.Width, copy.Height).Should().Be((50, 25));
        }

        [Test]
        public async Task ConvertUsesThePatternOnThePageAndTheSavedSettings()
        {
            var folder = NewFolder("convert");
            WriteCr2(folder, "IMG_0001.CR2");

            var (run, output) = await Run("/Convert?config=test-convert", form =>
            {
                Fill(form, "ConvertConfig.FilenamePattern", "jpg/{name}");
                Fill(form, "Folder", folder);
            });

            run.Operation.Should().Be(Operation.Convert);
            ShouldHaveEndedWell(output);
            LinesOf(output).First().Should().Contain("\"jpg/{name}\"");
            // The saved configuration's upper-case extension
            NamesIn(Path.Combine(folder, "jpg")).Should().Equal("IMG_0001.JPG");
        }

        [Test]
        public async Task ImportCopiesTheCardsPhotosIntoTheirDateFoldersAndRunsItsAction()
        {
            var dcim = NewFolder("card", "DCIM");
            WriteJpg(NewFolder("card", "DCIM", "100CANON"), "IMG_0001.JPG");
            // The destination root has to be there, as a share is
            var destination = NewFolder("destination");

            var (run, output) = await Run("/Import?config=test-import", form => Fill(form, "Folder", dcim));

            run.Operation.Should().Be(Operation.Import);
            run.Folders.Should().Equal(dcim, destination);
            ShouldHaveEndedWell(output);
            NamesIn(Path.Combine(destination, Taken.ToString("yyyyMMdd"))).Should().Equal("test_100CANON_IMG_0001.jpg");
        }
    }
}
