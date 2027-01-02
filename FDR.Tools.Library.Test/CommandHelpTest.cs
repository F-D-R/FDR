using System;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using AwesomeAssertions;

namespace FDR.Tools.Library.Test
{
    // What each command does, which the command line's help shows after its usage and options, and the web in its page's title
    [TestFixture]
    public class CommandHelpTest
    {
        [Test]
        public void EveryCommandSaysWhatItDoes()
        {
            // A text of its own, which says what the command does as the others do ("Imports …", "Starts …", not "Start …" of the
            // list's line); the points of a list come after the paragraph that introduces them
            foreach (var command in Enum.GetValues<Operation>())
            {
                var description = CommandHelp.DescriptionOf(command);
                description.Should().NotBeEmpty(command.ToString());
                description.Should().OnlyContain(paragraph => paragraph.Trim().Length > 0, command.ToString());
                CommandHelp.IsPoint(description[0]).Should().BeFalse(command.ToString());
                Regex.Match(description[0], @"^\w+").Value.Should().EndWith("s", command.ToString());
            }
        }

        // The web shows the summary at the page's title: the description's start, not much longer than the longest that fits on
        // the screen there, Cleanup's (1,165 characters), as Measure's whole help of over 9,000 didn't
        [Test]
        public void EveryCommandsSummaryIsTheStartOfItsDescriptionShortEnoughForItsPage()
        {
            foreach (var command in Enum.GetValues<Operation>())
            {
                var summary = CommandHelp.SummaryOf(command);
                summary.Should().NotBeEmpty(command.ToString());
                CommandHelp.DescriptionOf(command).Take(summary.Count).Should().Equal(summary, command.ToString());
                summary.Sum(paragraph => paragraph.Length).Should().BeLessThanOrEqualTo(1200, command.ToString());
            }
            CommandHelp.SummaryOf(Operation.Measure).Count.Should().BeLessThan(CommandHelp.DescriptionOf(Operation.Measure).Count);
            CommandHelp.SummaryOf(Operation.Measure).Should().Contain(paragraph => paragraph.EndsWith("Each photo gets a level, Trash, Soft or Sharp, by the limits in the settings; the sharpest shot of each pose is Best.", StringComparison.Ordinal));
        }

        [Test]
        public void TheDescriptionsDontSpeakOfTheCommandLine()
        {
            // The web shows them too, where there are no commands and options to give: they say "the folder", and name the
            // other commands as the web's pages are titled ("as Hash does")
            var names = Enum.GetValues<Operation>().SelectMany(command => CommandLine.NamesOf(command))
                .Concat(Enum.GetValues<CommandLineOption>().SelectMany(option => CommandLine.NamesOf(option))).ToList();
            foreach (var command in Enum.GetValues<Operation>())
                foreach (var paragraph in CommandHelp.DescriptionOf(command))
                {
                    names.Where(name => Regex.IsMatch(paragraph, $@"(?<![\w-]){Regex.Escape(name)}\b")).Should().BeEmpty($"{command}: {paragraph}");
                    paragraph.Should().NotContain("given after", command.ToString());
                }
            CommandHelp.DescriptionOf(Operation.Verify).Should().Contain("- A file without a hash file is checked and hashed as Hash does.");
        }

        [Test]
        public void TheCommandLineShowsAParagraphAfterABlankLineAndThePointsRightUnderIt()
        {
            var reporter = new RecordingReporter();

            CommandHelp.Show(reporter, Operation.Hash);

            var lines = reporter.Of(MessageType.Info);
            lines.Should().HaveCount(6);
            lines[0].Should().BeEmpty();
            lines[1].Should().StartWith("Creates hidden hash files for the files in the folder, subfolders included,");
            lines[2].Should().StartWith("- A whole file gets its hash file.");
            lines[3].Should().StartWith("- A file that isn't whole gets no hash.");
            lines[4].Should().BeEmpty();
            lines[5].Should().StartWith("The files that have a hash file already are left to Verify.");
        }

        [Test]
        public void TheRenameTellsWhatAnUnfinishedRenameDoes()
        {
            // It moves files by a plan kept in the folder
            CommandHelp.DescriptionOf(Operation.Rename).Should().Contain(Rename.UnfinishedRenameHelp);
        }

        [Test]
        public void CleanupNamesTheRawTypesItTakes()
        {
            // Convert's, from the one list of the RAW formats (RawContentTest checks how the list is named)
            CommandHelp.DescriptionOf(Operation.Cleanup).Should().Contain(paragraph => paragraph.Contains($"The RAW files ({RawContent.Names}) of a RAW folder"));
        }

        // Measure's levels and the places with limits of their own, from the program's list of levels and its settings; the size the
        // sharpness was calibrated on
        [Test]
        public void MeasureNamesTheLevelsAndThePlacesWithLimitsOfTheirOwn()
        {
            var description = CommandHelp.DescriptionOf(Operation.Measure);

            description.Should().Contain(paragraph => paragraph.StartsWith("Each photo gets a level from its own sharpness: Trash, Soft or Sharp, by the limits in the settings, a set of them for each of these places: Eye; Tracked face or head; AF points in focus. The sharpness is shown in thousandths: a perfectly sharp edge, from dark to light from one pixel to the next, measures 500, a slanted one up to 707. "));
            description.Should().Contain(paragraph => paragraph.Contains("A picture of more than 5464 rows is measured scaled down to that many"));
        }

        // The poses' and the movements' rules with the settings' defaults, and what Best means, as Settled 15 has the help say
        [Test]
        public void MeasureTellsThePosesMovementsAndBestWithTheSettingsDefaults()
        {
            var description = CommandHelp.DescriptionOf(Operation.Measure);

            description.Should().Contain(paragraph => paragraph.Contains("Two shots taken within 120 seconds of each other are one pose when they're 90% alike or more, with the frame moved up to 10% of its width and height, and the camera focused on the same spot")
                && paragraph.Contains("when it lasts at least 1.5 s, with 8 shots for each of these seconds."));
            description.Should().Contain(paragraph => paragraph.StartsWith("Best means the best of its pose, not a good picture: ") && paragraph.Contains("in a movement, up to 3 of its sharpest shots"));
            description.Should().NotContain(paragraph => paragraph.StartsWith("Being built", StringComparison.Ordinal));
        }

        // The Excel list's settings with their defaults, its columns and the levels' numbers from the program's lists, and that its
        // columns may change without notice (the user)
        [Test]
        public void MeasureTellsTheExcelList()
        {
            CommandHelp.DescriptionOf(Operation.Measure).Should().Contain("The Excel list, turned on in the settings (RateSettings.ExcelList.Write, off by default): each folder of photos gets one, named {pfolder}_measurements.xlsx unless set otherwise (RateSettings.ExcelList.Name; {pfolder} is the folder's name, and {pfolder:0,6} its first 6 characters), with a row for each photo measured, in the order of their names, and these columns: Photo; Measured at; Size in frame; Sharpness; Pose; Movement; Level; Level text; No level reason. The sharpness is given only with a level that comes from it, the level as its number (0 Trash, 1 Soft, 2 Sharp, 3 Best) and in words, the size in the frame empty for now. It's written only when it changed, so an unchanged list keeps its date. Its columns may change without notice.");
        }

        // The sidecars' settings with their defaults, the ratings in their words and numbers from the program's list, which programs
        // read them, what's kept and what's put back
        [Test]
        public void MeasureTellsTheXmpSidecars()
        {
            CommandHelp.DescriptionOf(Operation.Measure).Should().Contain("The XMP sidecars, turned on in the settings (RateSettings.XmpSidecars.Write, off by default): each photo's RAW gets its level's rating in its sidecar, named as the RAW with .xmp in place of its extension (260823_0101.xmp beside 260823_0101.CR3), as Lightroom, Bridge and Capture One read them, and digiKam with its option for it; darktable doesn't, as it reads its own 260823_0101.CR3.xmp. A JPG gets none. The rating of each level is set in the settings (RateSettings.XmpSidecars.Ratings), by default Trash: Rejected, Soft: 1 star, Sharp: 2 stars, Best: 3 stars; each one of these: Rejected (-1), No rating (0), 1 star (1), 2 stars (2), 3 stars (3), 4 stars (4), 5 stars (5), or empty (null) to leave that level's photos alone. Only the rating changes, and the keywords below if turned on, everything else in a sidecar is kept. A rating already set, by hand or by another program, is kept unless set otherwise (RateSettings.XmpSidecars.ReplaceRatings, off by default); No rating, 0, counts as none. Its own ratings are updated in each run, unless changed by hand since. When one no longer applies, e.g. as its level is left alone now, what was there before is put back, and a sidecar made just for what Measure writes is deleted, as what was written and what was there before are kept with the measurements. A sidecar is written only when it changes, so an unchanged one keeps its date.");
        }

        // FastStone's marks with their settings' names, defaults and choices from the code, as point 7 of B11 has them
        [Test]
        public void MeasureTellsFastStonesMarks()
        {
            CommandHelp.DescriptionOf(Operation.Measure).Should().Contain("FastStone's marks, turned on in the settings (RateSettings.FastStoneMarks.Write, off by default), on Windows only, as FastStone is: each photo's JPGs get its level's mark in FastStone Image Viewer's database, the tag or a rating, so the culling there starts with them. The modified ones, e.g. IMG_0001c.jpg, get it too, but never the one for Trash, and a panorama, named by its first and last photo (IMG_0010-0015p.jpg), gets none. The JPGs by default, or the RAWs, or both (RateSettings.FastStoneMarks.Files: Jpgs, Raws or JpgsAndRaws). The database is FSIV.db in FastStone's folder, %LOCALAPPDATA%\\FastStone\\FSIV, unless set otherwise (RateSettings.FastStoneMarks.DatabaseFolder), e.g. where FastStone was told to keep it. FastStone has to be closed: if it's open at the start, Measure stops; if it's opened while it runs, the folders' marks are left out with an error, and running Measure again takes seconds, as the measurements are kept. The mark of each level is set in the settings (RateSettings.FastStoneMarks.Marks), by default Trash: Tag, Soft: 1 star, Sharp: 2 stars, Best: 3 stars; each one of these: Tag (-1), 1 star (1), 2 stars (2), 3 stars (3), 4 stars (4), 5 stars (5), or empty (null) to leave that level's photos alone. Measure's mark is the file's whole mark: the tag clears the rating, and a rating the tag. A file already tagged or rated is kept unless set otherwise (RateSettings.FastStoneMarks.ReplaceMarks, off by default). Measure's own marks are updated in each run, unless changed by hand since, and Measure takes its tag off a photo rated by hand since. When a mark no longer applies, e.g. as its level is left alone now, what was there before is put back, as what was written and what was there before are kept with the measurements. A folder FastStone hasn't opened yet is added to its list. FastStone keeps the marks by the folder's path and the file's name, so a folder renamed in FastStone keeps them, and one renamed elsewhere loses them there.");
        }

        [Test]
        public void CleanupTellsTheXmpSidecars()
        {
            var description = CommandHelp.DescriptionOf(Operation.Cleanup);

            description.Should().Contain(paragraph => paragraph.EndsWith("A RAW marked _invalid always stays. A RAW deleted takes its hash and error files and its XMP sidecars with it.", StringComparison.Ordinal));
            description.Should().Contain("- The hash and error files whose files are gone, and in the RAW folders the XMP sidecars whose files are gone, with no file of their name beside them.");
            description.Should().Contain(paragraph => paragraph.EndsWith("Given a JPG folder, it also cleans up the RAWs of the RAW folder beside it, and its hash and error files and XMP sidecars whose files are gone.", StringComparison.Ordinal));
            CommandHelp.DescriptionOf(Operation.FolderInfo).Should().Contain("- the RAW files, the hash and error files and the XMP sidecars that Cleanup would delete, and the RAW files it would keep as their type has no JPG;");
        }

        [Test]
        public void MeasureTellsThePoseKeywords()
        {
            CommandHelp.DescriptionOf(Operation.Measure).Should().Contain("The poses as keywords, turned on in the settings (RateSettings.XmpSidecars.PoseKeywords, off by default, with the XMP sidecars): each photo measured gets its pose and its movement, if it's in one, as keywords under Measure, e.g. Pose 012 and Movement 03, numbered with as many digits as the folder has poses and movements, so they sort right. The shots of a pose can then be picked together, and deleting Measure from the keyword list after the culling deletes them all. They go out with exported pictures, unless left out on export. Everything under Measure is Measure's: replaced in each run, so one deleted by hand comes back while they're turned on; turned off, the ones it wrote are taken out in the next run. The other keywords are kept.");
        }
    }
}
