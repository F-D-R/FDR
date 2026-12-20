using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    // Rate's own settings in the configurations file (AppConfig.RateSettings), which each step of Rate's plan fills in
    [TestFixture]
    public class RateSettingsTest
    {
        // A file without them, as every file before Rate, or with them null, has the defaults, so a run always has its settings
        [TestCase("""{ "FormatVersion": 3 }""")]
        [TestCase("""{ "RateSettings": null }""")]
        [TestCase("""{ "RateSettings": {} }""")]
        public void AConfigurationsFileHasRateSettings(string text)
        {
            AppConfig.Parse(text, "configurations.json", "The configurations file has an error").RateSettings.Should().NotBeNull();
        }

        private static (int?, int, int) Of(SharpnessLimits limits) => (limits.TrashBelow, limits.SharpFrom, limits.VerySharpFrom);

        // The limits of the levels by default: a tracked eye's as calibrated, the points' the same until calibrated, without Trash
        [Test]
        public void TheLimitsHaveDefaults()
        {
            var settings = AppConfig.Parse("{}", "configurations.json", "The configurations file has an error").RateSettings;

            Of(settings.SharpnessLimits.TrackedEyeFaceOrHead).Should().Be((250, 330, 380));
            Of(settings.SharpnessLimits.AutofocusPointsInFocus).Should().Be(((int?)null, 330, 380));
        }

        // A limit given replaces its default only, in any letter case; Trash below empty means never Trash. Equal limits leave a
        // level out.
        [Test]
        public void ALimitGivenReplacesItsDefaultOnly()
        {
            var text = """{ "RateSettings": { "sharpnesslimits": { "TrackedEyeFaceOrHead": { "SharpFrom": 340, "TrashBelow": null }, "autofocuspointsinfocus": { "trashbelow": 200, "SHARPFROM": 200, "VerySharpFrom": 200 } } } }""";

            var settings = AppConfig.Parse(text, "configurations.json", "The configurations file has an error").RateSettings;

            Of(settings.SharpnessLimits.TrackedEyeFaceOrHead).Should().Be(((int?)null, 340, 380));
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
        [TestCase("Movements", "ShortestSeconds", "0.4", "from 0.5 to 60, not 0.4")]
        [TestCase("Movements", "ShortestSeconds", "60.5", "from 0.5 to 60, not 60.5")]
        [TestCase("Movements", "ShortestSeconds", "NaN", "from 0.5 to 60, not NaN")]
        [TestCase("Movements", "BestPerMovement", "-1", "from 0 to 10, not -1")]
        [TestCase("Movements", "BestPerMovement", "11", "from 0 to 10, not 11")]
        public void APosesSettingOutOfRangeIsAnError(string group, string setting, string value, string range)
        {
            var text = $$"""{ "RateSettings": { "{{group}}": { "{{setting}}": {{value}} } } }""";

            FluentActions.Invoking(() => AppConfig.Parse(text, "configurations.json", "The configurations file has an error"))
                .Should().Throw<InvalidDataException>().WithMessage($"The configurations file has an error in RateSettings.{group}.{setting}: It has to be {range}.");
        }

        // Off by default, as each output is, so a computer writes nothing it wasn't asked to
        [Test]
        public void TheCsvListHasDefaults()
        {
            var settings = AppConfig.Parse("{}", "configurations.json", "The configurations file has an error").RateSettings;

            (settings.CsvList.Write, settings.CsvList.Name).Should().Be((false, "ratings.csv"));
        }

        // In any letter case; any file name ending with .csv in any letter case, with spaces and accents
        [Test]
        public void TheCsvListsSettingsGivenReplaceTheirDefaults()
        {
            var text = """{ "RateSettings": { "csvlist": { "WRITE": true, "name": "Értékelés 2026.CSV" } } }""";

            var settings = AppConfig.Parse(text, "configurations.json", "The configurations file has an error").RateSettings;

            (settings.CsvList.Write, settings.CsvList.Name).Should().Be((true, "Értékelés 2026.CSV"));
        }

        private const string NotAFileName = "It has to be a file name only, without \\ / : * ? \" < > | or an invisible character, not ";

        // A file name only, in the folder rated, without the characters Windows refuses, so every computer can write it; not
        // starting with a dot, which hides a file, as the measurements' file is
        [TestCase("\"\"", "It has to be a file name ending with .csv, not empty.")]
        [TestCase("null", "It has to be a file name ending with .csv, not empty.")]
        [TestCase("\"ratings.txt\"", "It has to end with .csv, not \"ratings.txt\".")]
        [TestCase("\"ratings\"", "It has to end with .csv, not \"ratings\".")]
        [TestCase("\".ratings.csv\"", "It can't start with a dot, which would hide the list: \".ratings.csv\".")]
        [TestCase("\".csv\"", "It can't start with a dot, which would hide the list: \".csv\".")]
        [TestCase("\"lists/ratings.csv\"", NotAFileName + "\"lists/ratings.csv\".")]
        [TestCase("\"lists\\\\ratings.csv\"", NotAFileName + "\"lists\\ratings.csv\".")]
        [TestCase("\"F:ratings.csv\"", NotAFileName + "\"F:ratings.csv\".")]
        [TestCase("\"rat*.csv\"", NotAFileName + "\"rat*.csv\".")]
        [TestCase("\"rat?.csv\"", NotAFileName + "\"rat?.csv\".")]
        [TestCase("\"\\\"ratings\\\".csv\"", NotAFileName + "\"\"ratings\".csv\".")]
        [TestCase("\"<ratings>.csv\"", NotAFileName + "\"<ratings>.csv\".")]
        [TestCase("\"a|b.csv\"", NotAFileName + "\"a|b.csv\".")]
        public void ACsvListNameThatIsntAFileNameIsAnError(string name, string error)
        {
            var text = $$"""{ "RateSettings": { "CsvList": { "Name": {{name}} } } }""";

            FluentActions.Invoking(() => AppConfig.Parse(text, "configurations.json", "The configurations file has an error"))
                .Should().Throw<InvalidDataException>().Which.Message.Should().Be($"The configurations file has an error in RateSettings.CsvList.Name: {error}");
        }

        // Given by its number, as NUnit leaves out a case whose name holds such a character
        [TestCase(0x09)]
        [TestCase(0x1F)]
        public void ACsvListNameWithAnInvisibleCharacterIsAnError(int character)
        {
            var text = $$"""{ "RateSettings": { "CsvList": { "Name": "a\u{{character:x4}}b.csv" } } }""";

            FluentActions.Invoking(() => AppConfig.Parse(text, "configurations.json", "The configurations file has an error"))
                .Should().Throw<InvalidDataException>().Which.Message.Should().Be($"The configurations file has an error in RateSettings.CsvList.Name: {NotAFileName}\"a{(char)character}b.csv\".");
        }

        // Each in thousandths, from 0 to 1000, Trash below not above sharp from, nor that above very sharp from
        [TestCase("TrackedEyeFaceOrHead", """{ "SharpFrom": 1001, "VerySharpFrom": 1001 }""", "Sharp from has to be a number from 0 to 1000, not 1001.")]
        [TestCase("TrackedEyeFaceOrHead", """{ "TrashBelow": -1 }""", "Trash below has to be a number from 0 to 1000, not -1.")]
        [TestCase("AutofocusPointsInFocus", """{ "VerySharpFrom": 1001 }""", "Very sharp from has to be a number from 0 to 1000, not 1001.")]
        [TestCase("TrackedEyeFaceOrHead", """{ "TrashBelow": 331 }""", "Trash below (331) can't be above sharp from (330).")]
        [TestCase("AutofocusPointsInFocus", """{ "SharpFrom": 381 }""", "Sharp from (381) can't be above very sharp from (380).")]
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

        // The words the Rate page shows them in, the help too
        [Test]
        public void TheRatingsChoicesHaveTheirWords()
        {
            XmpRatings.Choices.Should().Equal(null, -1, 0, 1, 2, 3, 4, 5);
            XmpRatings.Choices.Select(XmpRatings.WordsOf).Should().Equal("(leave alone)", "Rejected", "No rating", "1 star", "2 stars", "3 stars", "4 stars", "5 stars");
        }
    }
}
