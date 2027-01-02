using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    // Measure's own settings in the configurations file (AppConfig.RateSettings), which each step of Measure's plan fills in
    [TestFixture]
    public class RateSettingsTest
    {
        // Only for the paths worked out from it: nothing is written there
        private static readonly Platform TestPlatform = new(OperatingSystem.IsWindows(), Path.Combine("test", "ApplicationData"), Path.Combine("test", "LocalApplicationData"));

        // A file without them, as every file before Measure, or with them null, has the defaults, so a run always has its settings
        [TestCase("""{ "FormatVersion": 3 }""")]
        [TestCase("""{ "RateSettings": null }""")]
        [TestCase("""{ "RateSettings": {} }""")]
        public void AConfigurationsFileHasRateSettings(string text)
        {
            AppConfig.Parse(text, "configurations.json", "The configurations file has an error").RateSettings.Should().NotBeNull();
        }

        private static (int?, int, int) Of(SharpnessLimits limits) => (limits.TrashBelow, limits.SharpFrom, limits.VerySharpFrom);

        // The limits of the levels by default: an eye's and a face's and head's as calibrated, the points' as the eye's until calibrated, without Trash
        [Test]
        public void TheLimitsHaveDefaults()
        {
            var settings = AppConfig.Parse("{}", "configurations.json", "The configurations file has an error").RateSettings;

            Of(settings.SharpnessLimits.Eye).Should().Be((230, 300, 340));
            Of(settings.SharpnessLimits.TrackedFaceOrHead).Should().Be((240, 330, 380));
            Of(settings.SharpnessLimits.AutofocusPointsInFocus).Should().Be(((int?)null, 300, 340));
            settings.SharpnessLimits.EyeSizeCorrection.Should().Be(25);
        }

        // From 0, where no size counts, to 50
        [TestCase(0)]
        [TestCase(30)]
        [TestCase(50)]
        public void TheCorrectionForTheEyesSizeIsSetBesideTheLimits(int eyeSizeCorrection)
        {
            var text = $$"""{ "RateSettings": { "SharpnessLimits": { "eyesizecorrection": {{eyeSizeCorrection}} } } }""";

            var settings = AppConfig.Parse(text, "configurations.json", "The configurations file has an error").RateSettings;

            (settings.SharpnessLimits.EyeSizeCorrection, Of(settings.SharpnessLimits.Eye)).Should().Be((eyeSizeCorrection, (230, 300, 340)));
        }

        // A limit given replaces its default only, in any letter case; Trash below empty means never Trash. Equal limits leave a
        // level out.
        [Test]
        public void ALimitGivenReplacesItsDefaultOnly()
        {
            var text = """{ "RateSettings": { "sharpnesslimits": { "Eye": { "SharpFrom": 310, "TrashBelow": null }, "trackedfaceorhead": { "SharpFrom": 350 }, "autofocuspointsinfocus": { "trashbelow": 200, "SHARPFROM": 200, "VerySharpFrom": 200 } } } }""";

            var settings = AppConfig.Parse(text, "configurations.json", "The configurations file has an error").RateSettings;

            Of(settings.SharpnessLimits.Eye).Should().Be(((int?)null, 310, 340));
            Of(settings.SharpnessLimits.TrackedFaceOrHead).Should().Be((240, 350, 380));
            Of(settings.SharpnessLimits.AutofocusPointsInFocus).Should().Be((200, 200, 200));
        }

        // The poses' and the movements' by default, as settled with the user
        [Test]
        public void ThePosesSettingsHaveDefaults()
        {
            var settings = AppConfig.Parse("{}", "configurations.json", "The configurations file has an error").RateSettings;

            (settings.Poses.FrameShiftPercent, settings.Poses.TimeWindowSeconds, settings.Poses.LikenessPercent, settings.Movements.ShortestSeconds, settings.Movements.BestPerMovement)
                .Should().Be((10, 120, 90, 1.5, 3));
        }

        // A setting given replaces its default only, in any letter case; each at the ends of its range allowed
        [Test]
        public void APosesSettingGivenReplacesItsDefaultOnly()
        {
            var text = """{ "RateSettings": { "Poses": { "LikenessPercent": 85 }, "movements": { "shortestseconds": 2.5 } } }""";
            var ends = """{ "RateSettings": { "Poses": { "FrameShiftPercent": 40, "TimeWindowSeconds": 1, "LikenessPercent": 0 }, "Movements": { "ShortestSeconds": 60, "BestPerMovement": 10 } } }""";
            var otherEnds = """{ "RateSettings": { "Poses": { "FrameShiftPercent": 0, "TimeWindowSeconds": 600, "LikenessPercent": 100 }, "Movements": { "ShortestSeconds": 0.5, "BestPerMovement": 0 } } }""";

            var settings = AppConfig.Parse(text, "configurations.json", "The configurations file has an error").RateSettings;

            (settings.Poses.FrameShiftPercent, settings.Poses.TimeWindowSeconds, settings.Poses.LikenessPercent, settings.Movements.ShortestSeconds, settings.Movements.BestPerMovement)
                .Should().Be((10, 120, 85, 2.5, 3));
            FluentActions.Invoking(() => AppConfig.Parse(ends, "configurations.json", "The configurations file has an error")).Should().NotThrow();
            FluentActions.Invoking(() => AppConfig.Parse(otherEnds, "configurations.json", "The configurations file has an error")).Should().NotThrow();
        }

        // The frame moved as far as the colour averages were compared, up to 40%; up to 10 minutes apart, as shots 2 minutes apart
        // were never alike
        [TestCase("Poses", "FrameShiftPercent", "-1", "from 0 to 40, not -1")]
        [TestCase("Poses", "FrameShiftPercent", "41", "from 0 to 40, not 41")]
        [TestCase("Poses", "TimeWindowSeconds", "0", "from 1 to 600, not 0")]
        [TestCase("Poses", "TimeWindowSeconds", "601", "from 1 to 600, not 601")]
        [TestCase("Poses", "LikenessPercent", "-1", "from 0 to 100, not -1")]
        [TestCase("Poses", "LikenessPercent", "101", "from 0 to 100, not 101")]
        [TestCase("SharpnessLimits", "EyeSizeCorrection", "-1", "from 0 to 50, not -1")]
        [TestCase("SharpnessLimits", "EyeSizeCorrection", "51", "from 0 to 50, not 51")]
        [TestCase("Movements", "ShortestSeconds", "0.4", "from 0.5 to 60, not 0.4")]
        [TestCase("Movements", "ShortestSeconds", "60.5", "from 0.5 to 60, not 60.5")]
        [TestCase("Movements", "ShortestSeconds", "NaN", "from 0.5 to 60, not NaN")]
        [TestCase("Movements", "BestPerMovement", "-1", "from 0 to 10, not -1")]
        [TestCase("Movements", "BestPerMovement", "11", "from 0 to 10, not 11")]
        public void ASettingOutOfRangeIsAnError(string group, string setting, string value, string range)
        {
            var text = $$"""{ "RateSettings": { "{{group}}": { "{{setting}}": {{value}} } } }""";

            FluentActions.Invoking(() => AppConfig.Parse(text, "configurations.json", "The configurations file has an error"))
                .Should().Throw<InvalidDataException>().WithMessage($"The configurations file has an error in RateSettings.{group}.{setting}: It has to be {range}.");
        }

        // The first of them, in the order of the settings, as a file has one error to fix at a time
        [Test]
        public void ASettingsFirstErrorIsTheFilesError()
        {
            var text = """{ "RateSettings": { "Movements": { "BestPerMovement": 11 }, "Poses": { "LikenessPercent": 120, "FrameShiftPercent": 50 } } }""";

            FluentActions.Invoking(() => AppConfig.Parse(text, "configurations.json", "The configurations file has an error"))
                .Should().Throw<InvalidDataException>().WithMessage("The configurations file has an error in RateSettings.Poses.LikenessPercent: It has to be from 0 to 100, not 120.");
        }

        // Off by default, as each output is, so a computer writes nothing it wasn't asked to
        [Test]
        public void TheExcelListHasDefaults()
        {
            var settings = AppConfig.Parse("{}", "configurations.json", "The configurations file has an error").RateSettings;

            (settings.ExcelList.Write, settings.ExcelList.Name).Should().Be((false, "{pfolder}_measurements.xlsx"));
        }

        // In any letter case; any file name ending with .xlsx in any letter case, with spaces and accents
        [Test]
        public void TheExcelListsSettingsGivenReplaceTheirDefaults()
        {
            var text = """{ "RateSettings": { "excellist": { "WRITE": true, "name": "Értékelés 2026.XLSX" } } }""";

            var settings = AppConfig.Parse(text, "configurations.json", "The configurations file has an error").RateSettings;

            (settings.ExcelList.Write, settings.ExcelList.Name).Should().Be((true, "Értékelés 2026.XLSX"));
        }

        // The folder's name or a part of it in the list's, as in Rename's patterns; a folder without a name, the top of a drive, leaves its place empty
        [TestCase("{pfolder}_measurements.xlsx", "260823_Lake_measurements.xlsx")]
        [TestCase("{pfolder:0,6}_measurements.xlsx", "260823_measurements.xlsx")]
        [TestCase("{PFolder:7, 99} {pfolder:0,2}.XLSX", "Lake 26.XLSX")]
        [TestCase("ratings.xlsx", "ratings.xlsx")]
        public void TheExcelListsNameHasItsFoldersName(string name, string expected)
        {
            var text = $$"""{ "RateSettings": { "ExcelList": { "Name": "{{name}}" } } }""";
            var folder = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "2026", "260823_Lake"));

            var list = AppConfig.Parse(text, "configurations.json", "The configurations file has an error").RateSettings.ExcelList;

            list.NameIn(folder).Should().Be(expected);
            list.NameIn(new DirectoryInfo(folder.FullName + Path.DirectorySeparatorChar)).Should().Be(expected);
        }

        [Test]
        public void TheExcelListsNameAtTheTopOfADriveHasNoFoldersName()
        {
            new ExcelListSettings().NameIn(new DirectoryInfo(Path.GetPathRoot(Path.GetTempPath())!)).Should().Be("_measurements.xlsx");
        }

        private const string NotAPattern = "It can have { and } only as {pfolder}, the folder's name, or as a part of it, e.g. {pfolder:0,6}, its first 6 characters, not ";

        private const string NotAFileName = "It has to be a file name only, without \\ / : * ? \" < > | or an invisible character, not ";

        // A file name only, in the folder measured, without the characters Windows refuses, so every computer can write it; not
        // starting with a dot, which hides a file, as the measurements' file is. Of Rename's placeholders the folder's name alone, as the
        // others are for a photo, or would make another list each day.
        [TestCase("\"\"", "It has to be a file name ending with .xlsx, not empty.")]
        [TestCase("null", "It has to be a file name ending with .xlsx, not empty.")]
        [TestCase("\"ratings.txt\"", "It has to end with .xlsx, not \"ratings.txt\".")]
        [TestCase("\"ratings\"", "It has to end with .xlsx, not \"ratings\".")]
        [TestCase("\".ratings.xlsx\"", "It can't start with a dot, which would hide the list: \".ratings.xlsx\".")]
        [TestCase("\".xlsx\"", "It can't start with a dot, which would hide the list: \".xlsx\".")]
        [TestCase("\"lists/ratings.xlsx\"", NotAFileName + "\"lists/ratings.xlsx\".")]
        [TestCase("\"lists\\\\ratings.xlsx\"", NotAFileName + "\"lists\\ratings.xlsx\".")]
        [TestCase("\"F:ratings.xlsx\"", NotAFileName + "\"F:ratings.xlsx\".")]
        [TestCase("\"rat*.xlsx\"", NotAFileName + "\"rat*.xlsx\".")]
        [TestCase("\"rat?.xlsx\"", NotAFileName + "\"rat?.xlsx\".")]
        [TestCase("\"\\\"ratings\\\".xlsx\"", NotAFileName + "\"\"ratings\".xlsx\".")]
        [TestCase("\"<ratings>.xlsx\"", NotAFileName + "\"<ratings>.xlsx\".")]
        [TestCase("\"a|b.xlsx\"", NotAFileName + "\"a|b.xlsx\".")]
        [TestCase("\"{pfolder}:{pfolder:0,6}.xlsx\"", NotAFileName + "\"{pfolder}:{pfolder:0,6}.xlsx\".")]
        [TestCase("\"{now}_measurements.xlsx\"", NotAPattern + "\"{now}_measurements.xlsx\".")]
        [TestCase("\"{pfolder}_{edate:yyMMdd}.xlsx\"", NotAPattern + "\"{pfolder}_{edate:yyMMdd}.xlsx\".")]
        [TestCase("\"{folder}.xlsx\"", NotAPattern + "\"{folder}.xlsx\".")]
        [TestCase("\"{pfolder.xlsx\"", NotAPattern + "\"{pfolder.xlsx\".")]
        [TestCase("\"pfolder}.xlsx\"", NotAPattern + "\"pfolder}.xlsx\".")]
        [TestCase("\"{pfolder:6}.xlsx\"", NotAPattern + "\"{pfolder:6}.xlsx\".")]
        [TestCase("\"{pfolder:0,0}.xlsx\"", NotAPattern + "\"{pfolder:0,0}.xlsx\".")]
        [TestCase("\"{pfolder:-1,6}.xlsx\"", NotAPattern + "\"{pfolder:-1,6}.xlsx\".")]
        [TestCase("\"{pfolder:0,99999999999}.xlsx\"", NotAPattern + "\"{pfolder:0,99999999999}.xlsx\".")]
        [TestCase("\"{pfolder}\"", "It has to end with .xlsx, not \"{pfolder}\".")]
        public void AnExcelListNameThatIsntAFileNameIsAnError(string name, string error)
        {
            var text = $$"""{ "RateSettings": { "ExcelList": { "Name": {{name}} } } }""";

            FluentActions.Invoking(() => AppConfig.Parse(text, "configurations.json", "The configurations file has an error"))
                .Should().Throw<InvalidDataException>().Which.Message.Should().Be($"The configurations file has an error in RateSettings.ExcelList.Name: {error}");
        }

        // Given by its number, as NUnit leaves out a case whose name holds such a character
        [TestCase(0x09)]
        [TestCase(0x1F)]
        public void AnExcelListNameWithAnInvisibleCharacterIsAnError(int character)
        {
            var text = $$"""{ "RateSettings": { "ExcelList": { "Name": "a\u{{character:x4}}b.xlsx" } } }""";

            FluentActions.Invoking(() => AppConfig.Parse(text, "configurations.json", "The configurations file has an error"))
                .Should().Throw<InvalidDataException>().Which.Message.Should().Be($"The configurations file has an error in RateSettings.ExcelList.Name: {NotAFileName}\"a{(char)character}b.xlsx\".");
        }

        // Each in thousandths, from 0 to 1000, Trash below not above sharp from, nor that above very sharp from
        [TestCase("Eye", """{ "SharpFrom": 1001, "VerySharpFrom": 1001 }""", "Sharp from has to be a number from 0 to 1000, not 1001.")]
        [TestCase("Eye", """{ "TrashBelow": -1 }""", "Trash below has to be a number from 0 to 1000, not -1.")]
        [TestCase("AutofocusPointsInFocus", """{ "VerySharpFrom": 1001 }""", "Very sharp from has to be a number from 0 to 1000, not 1001.")]
        [TestCase("Eye", """{ "TrashBelow": 301 }""", "Trash below (301) can't be above sharp from (300).")]
        [TestCase("TrackedFaceOrHead", """{ "TrashBelow": 331 }""", "Trash below (331) can't be above sharp from (330).")]
        [TestCase("AutofocusPointsInFocus", """{ "SharpFrom": 341 }""", "Sharp from (341) can't be above very sharp from (340).")]
        public void ALimitOutOfRangeOrOrderIsAnError(string setting, string limits, string error)
        {
            var text = $$"""{ "RateSettings": { "SharpnessLimits": { "{{setting}}": {{limits}} } } }""";

            FluentActions.Invoking(() => AppConfig.Parse(text, "configurations.json", "The configurations file has an error"))
                .Should().Throw<InvalidDataException>().WithMessage($"The configurations file has an error in RateSettings.SharpnessLimits.{setting}: {error}");
        }

        private static (bool, bool, bool, int?, int?, int?, int?) Of(XmpSidecarSettings sidecars) =>
            (sidecars.Write, sidecars.ReplaceRatings, sidecars.PoseKeywords, sidecars.Ratings.Trash, sidecars.Ratings.Soft, sidecars.Ratings.Sharp, sidecars.Ratings.Best);

        // Off by default, as each output is, a rating set by hand kept and no keywords; Trash rejected, Soft 1 star, Sharp 2, Best 3
        [Test]
        public void TheXmpSidecarsHaveDefaults()
        {
            var settings = AppConfig.Parse("{}", "configurations.json", "The configurations file has an error").RateSettings;

            Of(settings.XmpSidecars).Should().Be((false, false, false, -1, 1, 2, 3));
        }

        // In any letter case; a rating empty leaves that level's rating alone, one missing is its default
        [TestCase("null")]
        [TestCase("\"\"")]
        public void TheXmpSidecarsSettingsGivenReplaceTheirDefaults(string empty)
        {
            var text = $$"""{ "RateSettings": { "xmpsidecars": { "WRITE": true, "replaceratings": true, "posekeywords": true, "ratings": { "trash": {{empty}}, "SOFT": 0, "Best": 5 } } } }""";

            var settings = AppConfig.Parse(text, "configurations.json", "The configurations file has an error").RateSettings;

            Of(settings.XmpSidecars).Should().Be((true, true, true, null, 0, 2, 5));
        }

        [TestCase("Trash", -2, "-2")]
        [TestCase("Soft", 6, "6")]
        [TestCase("Sharp", -100, "-100")]
        [TestCase("Best", 6, "6")]
        public void AnXmpRatingOutOfRangeIsAnError(string level, int rating, string shown)
        {
            var text = $$"""{ "RateSettings": { "XmpSidecars": { "Ratings": { "{{level}}": {{rating}} } } } }""";

            FluentActions.Invoking(() => AppConfig.Parse(text, "configurations.json", "The configurations file has an error"))
                .Should().Throw<InvalidDataException>().Which.Message.Should().Be($"The configurations file has an error in RateSettings.XmpSidecars.Ratings.{level}: It has to be from -1 to 5, or empty to leave it alone, not {shown}.");
        }

        // From rejected to 5 stars, each allowed
        [TestCase(-1)]
        [TestCase(5)]
        public void AnXmpRatingAtTheEndsOfTheRangeIsAllowed(int rating)
        {
            var text = $$"""{ "RateSettings": { "XmpSidecars": { "Ratings": { "Trash": {{rating}}, "Soft": {{rating}}, "Sharp": {{rating}}, "Best": {{rating}} } } } }""";

            var ratings = AppConfig.Parse(text, "configurations.json", "The configurations file has an error").RateSettings.XmpSidecars.Ratings;

            Enum.GetValues<Level>().Select(ratings.Of).Should().AllBeEquivalentTo(rating);
        }

        // A level's rating is the setting of its name, so a new level needs one
        [Test]
        public void EachLevelHasItsRating()
        {
            var ratings = new XmpRatings { Trash = 4, Soft = 5, Sharp = 0, Best = null };

            foreach (var level in Enum.GetValues<Level>())
                ratings.Of(level).Should().Be((int?)typeof(XmpRatings).GetProperty(level.ToString())!.GetValue(ratings), level.ToString());
            Enum.GetValues<Level>().Select(ratings.Of).Should().Equal(4, 5, 0, null);
        }

        // The words the Measure page shows them in, the help too
        [Test]
        public void TheRatingsChoicesHaveTheirWords()
        {
            XmpRatings.Choices.Should().Equal(null, -1, 0, 1, 2, 3, 4, 5);
            XmpRatings.Choices.Select(XmpRatings.WordsOf).Should().Equal("(leave alone)", "Rejected", "No rating", "1 star", "2 stars", "3 stars", "4 stars", "5 stars");
        }

        private static (bool, string?, MarkedFiles, bool, int?, int?, int?, int?) Of(FastStoneMarkSettings marks) =>
            (marks.Write, marks.DatabaseFolder, marks.Files, marks.ReplaceMarks, marks.Marks.Trash, marks.Marks.Soft, marks.Marks.Sharp, marks.Marks.Best);

        // Off by default, as each output is, in FastStone's own place, on the JPGs, a mark set by hand kept; Trash the tag, Soft 1
        // star, Sharp 2, Best 3
        [Test]
        public void TheFastStoneMarksHaveDefaults()
        {
            var settings = AppConfig.Parse("{}", "configurations.json", "The configurations file has an error").RateSettings;

            Of(settings.FastStoneMarks).Should().Be((false, "", MarkedFiles.Jpgs, false, -1, 1, 2, 3));
            settings.FastStoneMarks.DatabasePathOn(TestPlatform).Should().Be(Path.Combine(TestPlatform.LocalApplicationDataFolderPath, "FastStone", "FSIV", "FSIV.db"));
        }

        // In any letter case; a mark empty leaves that level's marks alone, one missing is its default; an empty folder is
        // FastStone's own place
        [TestCase("null")]
        [TestCase("\"\"")]
        public void TheFastStoneMarksSettingsGivenReplaceTheirDefaults(string empty)
        {
            var text = $$"""{ "RateSettings": { "faststonemarks": { "WRITE": true, "databasefolder": "D:\\FastStone", "files": "jpgsandraws", "ReplaceMarks": true, "marks": { "trash": {{empty}}, "SOFT": -1, "Best": 5 } } } }""";

            var settings = AppConfig.Parse(text, "configurations.json", "The configurations file has an error").RateSettings;

            Of(settings.FastStoneMarks).Should().Be((true, @"D:\FastStone", MarkedFiles.JpgsAndRaws, true, null, -1, 2, 5));
            settings.FastStoneMarks.DatabasePathOn(TestPlatform).Should().Be(@"D:\FastStone\FSIV.db");
            settings.FastStoneMarks.DatabaseFolder = null;
            settings.FastStoneMarks.DatabasePathOn(TestPlatform).Should().Be(Path.Combine(TestPlatform.LocalApplicationDataFolderPath, "FastStone", "FSIV", "FSIV.db"));
        }

        // As the Settings page shows it under the field: FastStone's own place while it's empty, else the folder given
        [TestCase(null)]
        [TestCase("")]
        public void TheDatabaseFolderIsFastStonesOwnPlaceWhileEmpty(string? empty)
        {
            FastStoneMarkSettings.DatabaseFolderOf(TestPlatform, empty).Should().Be(Path.Combine(TestPlatform.LocalApplicationDataFolderPath, "FastStone", "FSIV"));
            FastStoneMarkSettings.DatabaseFolderOf(TestPlatform, @"D:\FastStone").Should().Be(@"D:\FastStone");
        }

        [TestCase("Trash", 0)]
        [TestCase("Soft", -2)]
        [TestCase("Sharp", 6)]
        [TestCase("Best", 100)]
        public void AFastStoneMarkNotAChoiceIsAnError(string level, int mark)
        {
            var text = $$"""{ "RateSettings": { "FastStoneMarks": { "Marks": { "{{level}}": {{mark}} } } } }""";

            FluentActions.Invoking(() => AppConfig.Parse(text, "configurations.json", "The configurations file has an error"))
                .Should().Throw<InvalidDataException>().Which.Message.Should().Be($"The configurations file has an error in RateSettings.FastStoneMarks.Marks.{level}: It has to be -1 for the tag, from 1 to 5, or empty to leave it alone, not {mark}.");
        }

        [TestCase(-1)]
        [TestCase(1)]
        [TestCase(5)]
        public void AFastStoneMarkThatsAChoiceIsAllowed(int mark)
        {
            var text = $$"""{ "RateSettings": { "FastStoneMarks": { "Marks": { "Trash": {{mark}}, "Soft": {{mark}}, "Sharp": {{mark}}, "Best": {{mark}} } } } }""";

            var marks = AppConfig.Parse(text, "configurations.json", "The configurations file has an error").RateSettings.FastStoneMarks.Marks;

            Enum.GetValues<Level>().Select(marks.Of).Should().AllBeEquivalentTo(mark);
        }

        [Test]
        public void EachLevelHasItsFastStoneMark()
        {
            var marks = new FastStoneMarks { Trash = 4, Soft = 5, Sharp = -1, Best = null };

            foreach (var level in Enum.GetValues<Level>())
                marks.Of(level).Should().Be((int?)typeof(FastStoneMarks).GetProperty(level.ToString())!.GetValue(marks), level.ToString());
            Enum.GetValues<Level>().Select(marks.Of).Should().Equal(4, 5, -1, null);
        }

        // The words the Measure page shows them in, the help too: "Tag" for -1
        [Test]
        public void TheFastStoneMarksChoicesHaveTheirWords()
        {
            FastStoneMarks.Choices.Should().Equal(null, -1, 1, 2, 3, 4, 5);
            FastStoneMarks.Choices.Select(FastStoneMarks.WordsOf).Should().Equal("(leave alone)", "Tag", "1 star", "2 stars", "3 stars", "4 stars", "5 stars");
            Enum.GetValues<MarkedFiles>().Select(files => files.GetDisplayName()).Should().Equal("The JPGs", "The RAWs", "The JPGs and the RAWs");
        }

        // A folder given has to be a full path, as the program may run from anywhere
        [TestCase("FastStone")]
        [TestCase(@"FastStone\\FSIV")]
        [TestCase(@"D:FastStone")]
        public void AFastStoneFolderNotAFullPathIsAnError(string folder)
        {
            var text = $$"""{ "RateSettings": { "FastStoneMarks": { "DatabaseFolder": "{{folder}}" } } }""";
            var shown = folder.Replace(@"\\", @"\");

            FluentActions.Invoking(() => AppConfig.Parse(text, "configurations.json", "The configurations file has an error"))
                .Should().Throw<InvalidDataException>().Which.Message.Should().Be($"The configurations file has an error in RateSettings.FastStoneMarks.DatabaseFolder: It has to be a full path, e.g. C:\\FastStone, or empty for FastStone's own place, not \"{shown}\".");
        }

        [Test]
        public void FastStonesFilesNotAChoiceIsAnError()
        {
            var text = """{ "RateSettings": { "FastStoneMarks": { "Files": 7 } } }""";

            FluentActions.Invoking(() => AppConfig.Parse(text, "configurations.json", "The configurations file has an error"))
                .Should().Throw<InvalidDataException>().Which.Message.Should().Be("The configurations file has an error in RateSettings.FastStoneMarks.Files: It has to be one of Jpgs, Raws, JpgsAndRaws, not 7.");
        }
    }
}
