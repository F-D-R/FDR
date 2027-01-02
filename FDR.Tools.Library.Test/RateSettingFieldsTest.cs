using System;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Linq;
using System.Reflection;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    // Measure's settings as the pages show them (RateSettingFields), each from its property's marks
    [TestFixture]
    public class RateSettingFieldsTest
    {
        private static RateSettingField Field(string setting) => RateSettingFields.Of(setting)!;

        // In the order Measure works, as the Settings page's Measure tab shows them; a group read whole, e.g. a limit set, isn't one
        [Test]
        public void EverySettingIsListedInTheOrderOfRateSettings()
        {
            RateSettingFields.All.Select(field => field.Setting).Should().Equal(
                "AiModel.Use", "AiModel.UseGraphicsCard", "AiModel.Folder",
                "SharpnessLimits.Eye.TrashBelow", "SharpnessLimits.Eye.SharpFrom", "SharpnessLimits.Eye.VerySharpFrom",
                "SharpnessLimits.TrackedFaceOrHead.TrashBelow", "SharpnessLimits.TrackedFaceOrHead.SharpFrom", "SharpnessLimits.TrackedFaceOrHead.VerySharpFrom",
                "SharpnessLimits.AutofocusPointsInFocus.TrashBelow", "SharpnessLimits.AutofocusPointsInFocus.SharpFrom", "SharpnessLimits.AutofocusPointsInFocus.VerySharpFrom",
                "SharpnessLimits.EyeSizeCorrection",
                "Poses.LikenessPercent", "Poses.FrameShiftPercent", "Poses.TimeWindowSeconds",
                "Movements.ShortestSeconds", "Movements.BestPerMovement",
                "ExcelList.Write", "ExcelList.Name",
                "XmpSidecars.Write", "XmpSidecars.Ratings.Trash", "XmpSidecars.Ratings.Soft", "XmpSidecars.Ratings.Sharp", "XmpSidecars.Ratings.Best", "XmpSidecars.ReplaceRatings", "XmpSidecars.PoseKeywords",
                "FastStoneMarks.Write", "FastStoneMarks.DatabaseFolder", "FastStoneMarks.Files", "FastStoneMarks.Marks.Trash", "FastStoneMarks.Marks.Soft", "FastStoneMarks.Marks.Sharp", "FastStoneMarks.Marks.Best", "FastStoneMarks.ReplaceMarks");
            RateSettingFields.Of("Poses").Should().BeNull();
            RateSettingFields.Of("Poses.Likeness").Should().BeNull();
        }

        // So a new setting can't come without them
        [Test]
        public void EverySettingAndGroupHasANameAndEverySettingItsHelp()
        {
            foreach (var field in RateSettingFields.All)
            {
                var type = typeof(RateSettings);
                foreach (var name in field.Setting.Split('.'))
                {
                    var property = type.GetProperty(name)!;
                    (property.GetCustomAttribute<DisplayAttribute>()?.Name).Should().NotBeNullOrEmpty($"{property.DeclaringType!.Name}.{name} needs a name");
                    type = property.PropertyType;
                }
                field.Help.Should().MatchRegex(@"^\S.+\. Default: .+\.$", $"{field.Setting} needs its help");
            }
        }

        [TestCase("AiModel.Use", "Use AI model", null, "Use AI model", "on")]
        [TestCase("AiModel.UseGraphicsCard", "Use the graphics card", null, "Use the graphics card", "on")]
        [TestCase("AiModel.Folder", "Model folder", null, "Model folder", "empty")]
        [TestCase("SharpnessLimits.Eye.TrashBelow", "Trash below", "‰", "Trash below [‰]", "230 ‰")]
        [TestCase("SharpnessLimits.Eye.SharpFrom", "Sharp from", "‰", "Sharp from [‰]", "300 ‰")]
        [TestCase("SharpnessLimits.TrackedFaceOrHead.TrashBelow", "Trash below", "‰", "Trash below [‰]", "240 ‰")]
        [TestCase("SharpnessLimits.TrackedFaceOrHead.VerySharpFrom", "Very sharp from", "‰", "Very sharp from [‰]", "380 ‰")]
        [TestCase("SharpnessLimits.AutofocusPointsInFocus.TrashBelow", "Trash below", "‰", "Trash below [‰]", "empty")]
        [TestCase("SharpnessLimits.AutofocusPointsInFocus.VerySharpFrom", "Very sharp from", "‰", "Very sharp from [‰]", "340 ‰")]
        [TestCase("SharpnessLimits.EyeSizeCorrection", "An eye twice as large counts as sharper by", "‰", "An eye twice as large counts as sharper by [‰]", "25 ‰")]
        [TestCase("Poses.FrameShiftPercent", "Max frame shift", "%", "Max frame shift [%]", "10%")]
        [TestCase("Poses.TimeWindowSeconds", "Time window", "s", "Time window [s]", "120 s")]
        [TestCase("Poses.LikenessPercent", "Likeness", "%", "Likeness [%]", "90%")]
        [TestCase("Movements.ShortestSeconds", "Shortest burst", "s", "Shortest burst [s]", "1.5 s")]
        [TestCase("Movements.BestPerMovement", "Best per movement", null, "Best per movement", "3")]
        [TestCase("ExcelList.Write", "Create Excel list", null, "Create Excel list", "off")]
        [TestCase("ExcelList.Name", "File name", null, "File name", "{pfolder}_measurements.xlsx")]
        [TestCase("XmpSidecars.Write", "Write XMP sidecars for the RAWs", null, "Write XMP sidecars for the RAWs", "off")]
        [TestCase("XmpSidecars.Ratings.Trash", "Trash", null, "Trash", "Rejected")]
        [TestCase("XmpSidecars.Ratings.Best", "Best", null, "Best", "3 stars")]
        [TestCase("XmpSidecars.ReplaceRatings", "Replace ratings already set", null, "Replace ratings already set", "off")]
        [TestCase("XmpSidecars.PoseKeywords", "Poses as keywords", null, "Poses as keywords", "off")]
        [TestCase("FastStoneMarks.Write", "Set FastStone's marks", null, "Set FastStone's marks", "off")]
        [TestCase("FastStoneMarks.Marks.Trash", "Trash", null, "Trash", "Tag")]
        [TestCase("FastStoneMarks.Marks.Soft", "Soft", null, "Soft", "1 star")]
        [TestCase("FastStoneMarks.Files", "Files", null, "Files", "the JPGs")]
        [TestCase("FastStoneMarks.ReplaceMarks", "Replace marks already set", null, "Replace marks already set", "off")]
        [TestCase("FastStoneMarks.DatabaseFolder", "Database folder", null, "Database folder", "empty")]
        public void ASettingHasItsNameUnitAndDefault(string setting, string name, string? unit, string label, string byDefault)
        {
            var field = Field(setting);

            (field.Name, field.Unit, field.Label).Should().Be((name, unit, label));
            field.Help.Should().EndWith($". Default: {byDefault}.");
        }

        // A value as the help says it
        [Test]
        public void AValueIsSaidInWords()
        {
            Field("ExcelList.Write").WordsOf(true).Should().Be("on");
            Field("ExcelList.Write").WordsOf(false).Should().Be("off");
            Field("FastStoneMarks.Files").WordsOf(MarkedFiles.Raws).Should().Be("the RAWs");
            Field("XmpSidecars.Ratings.Soft").WordsOf(null).Should().Be("(leave alone)");
            Field("Movements.ShortestSeconds").WordsOf(0.75).Should().Be("0.75 s");
        }

        [TestCase("Trash below", "trash below")]
        [TestCase("AF points in focus", "AF points in focus")]
        [TestCase("It has to be", "it has to be")]
        [TestCase("A", "a")]
        public void ANameIsWrittenAsInASentence(string name, string inASentence)
        {
            RateSettingFields.LowerFirst(name).Should().Be(inASentence);
        }

        // As the configurations file checks them, so the page checks the same while typing
        [TestCase("SharpnessLimits.Eye.TrashBelow", 0, 1000)]
        [TestCase("SharpnessLimits.AutofocusPointsInFocus.VerySharpFrom", 0, 1000)]
        [TestCase("SharpnessLimits.EyeSizeCorrection", 0, 50)]
        [TestCase("Poses.FrameShiftPercent", 0, 40)]
        [TestCase("Poses.TimeWindowSeconds", 1, 600)]
        [TestCase("Poses.LikenessPercent", 0, 100)]
        [TestCase("Movements.ShortestSeconds", 0.5, 60)]
        [TestCase("Movements.BestPerMovement", 0, 10)]
        [TestCase("XmpSidecars.Ratings.Trash", null, null)]
        [TestCase("ExcelList.Name", null, null)]
        public void ANumbersRangeIsTheConfigurationsFiles(string setting, double? least, double? most)
        {
            (Field(setting).Least, Field(setting).Most).Should().Be((least, most));
        }

        [TestCase("SharpnessLimits.Eye.TrashBelow", true, true, true, false)]
        [TestCase("SharpnessLimits.Eye.SharpFrom", true, true, false, false)]
        [TestCase("SharpnessLimits.EyeSizeCorrection", true, true, false, false)]
        [TestCase("Movements.ShortestSeconds", true, false, false, false)]
        [TestCase("XmpSidecars.Ratings.Trash", true, true, false, false)]
        [TestCase("ExcelList.Write", false, false, false, false)]
        [TestCase("ExcelList.Name", false, false, false, false)]
        [TestCase("FastStoneMarks.Files", false, false, false, false)]
        [TestCase("FastStoneMarks.DatabaseFolder", false, false, false, true)]
        [TestCase("AiModel.Use", false, false, false, false)]
        [TestCase("AiModel.UseGraphicsCard", false, false, false, false)]
        [TestCase("AiModel.Folder", false, false, false, true)]
        public void ASettingsTypeTellsItsField(string setting, bool number, bool wholeNumber, bool canBeEmpty, bool folder)
        {
            var field = Field(setting);

            (field.IsNumber, field.IsWholeNumber, field.CanBeEmpty, field.Folder).Should().Be((number, wholeNumber, canBeEmpty, folder));
        }

        [Test]
        public void TheOnesKeptForThisComputerTellWhy()
        {
            const string Outputs = "Kept for this computer alone, not shared through the central configurations file, as one computer may only measure, e.g. a server overnight, and another write the outputs.";
            const string Model = "Kept for this computer alone, not shared through the central configurations file, as whether the AI model is installed, and worth its time, differs from computer to computer.";

            RateSettingFields.All.Where(field => field.ThisComputersOwnHelp != null).Select(field => (field.Setting, field.ThisComputersOwnHelp)).Should().Equal(
                ("AiModel.Use", Model), ("AiModel.UseGraphicsCard", "Kept for this computer alone, not shared through the central configurations file, as the graphics card differs from computer to computer."), ("AiModel.Folder", Model), ("ExcelList.Write", Outputs), ("XmpSidecars.Write", Outputs), ("FastStoneMarks.Write", Outputs),
                ("FastStoneMarks.DatabaseFolder", "Kept for this computer alone, not shared through the central configurations file, as FastStone is installed on each computer."));
        }

        [Test]
        public void FastStonesMarksAreForWindowsOnly()
        {
            RateSettingFields.All.Where(field => field.WindowsOnlyNote != null).Select(field => field.Setting).Should().Equal(
                RateSettingFields.All.Select(field => field.Setting).Where(setting => setting.StartsWith("FastStoneMarks.", StringComparison.Ordinal)));
            Field("FastStoneMarks.Marks.Trash").WindowsOnlyNote.Should().Be("FastStone's marks are for Windows only, as FastStone is.");
        }

        // Elsewhere a save keeps them as they are, but the on/off while it's on, as only a file brought over has it so
        [TestCase(true, false, true, true, true)]
        [TestCase(true, true, true, true, true)]
        [TestCase(false, false, false, false, true)]
        [TestCase(false, true, true, false, true)]
        public void FastStonesMarksCanBeChangedOnWindowsOnly(bool windows, bool on, bool write, bool others, bool otherSections)
        {
            var settings = new RateSettings();
            settings.FastStoneMarks.Write = on;
            settings.FastStoneMarks.ReplaceMarks = true;

            Field("FastStoneMarks.Write").CanBeChanged(settings, windows).Should().Be(write);
            RateSettingFields.All.Where(field => field.Setting.StartsWith("FastStoneMarks.", StringComparison.Ordinal) && field.Setting != "FastStoneMarks.Write")
                .Should().OnlyContain(field => field.CanBeChanged(settings, windows) == others);
            RateSettingFields.All.Where(field => !field.Setting.StartsWith("FastStoneMarks.", StringComparison.Ordinal)).Should().OnlyContain(field => field.CanBeChanged(settings, windows) == otherSections);
        }

        // The page's texts as their values, leaving a level's rating or mark alone first
        [Test]
        public void TheChoicesAreTheSettingsValuesInWords()
        {
            Field("XmpSidecars.Ratings.Sharp").Choices.Select(choice => (choice.Text, choice.Words)).Should().Equal(
                ("", "(leave alone)"), ("-1", "Rejected"), ("0", "No rating"), ("1", "1 star"), ("2", "2 stars"), ("3", "3 stars"), ("4", "4 stars"), ("5", "5 stars"));
            Field("FastStoneMarks.Marks.Best").Choices.Select(choice => (choice.Text, choice.Words)).Should().Equal(
                ("", "(leave alone)"), ("-1", "Tag"), ("1", "1 star"), ("2", "2 stars"), ("3", "3 stars"), ("4", "4 stars"), ("5", "5 stars"));
            Field("FastStoneMarks.Files").Choices.Select(choice => (choice.Text, choice.Words)).Should().Equal(
                ("Jpgs", "The JPGs"), ("Raws", "The RAWs"), ("JpgsAndRaws", "The JPGs and the RAWs"));
            RateSettingFields.All.Where(field => field.Choices.Count > 0).Select(field => field.Setting).Should().Equal(
                RateSettingFields.All.Select(field => field.Setting).Where(setting => setting.Contains(".Ratings.", StringComparison.Ordinal) || setting.Contains(".Marks.", StringComparison.Ordinal) || setting == "FastStoneMarks.Files"));
        }

        // The same in any culture, as the browser's number fields have them, e.g. with a decimal comma, or a minus sign of its own
        [TestCase("hu-HU")]
        [TestCase("he-IL")]
        [TestCase("en-US")]
        public void ASettingsTextIsTheValueAsThePageHasIt(string culture)
        {
            var before = CultureInfo.CurrentCulture;
            CultureInfo.CurrentCulture = new CultureInfo(culture);
            try
            {
                var settings = new RateSettings();
                settings.Movements.ShortestSeconds = 2.25;
                settings.ExcelList.Write = true;
                settings.FastStoneMarks.Files = MarkedFiles.JpgsAndRaws;
                settings.FastStoneMarks.DatabaseFolder = null;

                Field("Movements.ShortestSeconds").TextIn(settings).Should().Be("2.25");
                Field("Poses.TimeWindowSeconds").TextIn(settings).Should().Be("120");
                Field("ExcelList.Write").TextIn(settings).Should().Be("true");
                Field("XmpSidecars.Write").TextIn(settings).Should().Be("false");
                Field("SharpnessLimits.AutofocusPointsInFocus.TrashBelow").TextIn(settings).Should().Be("");
                Field("XmpSidecars.Ratings.Trash").TextIn(settings).Should().Be("-1");
                Field("FastStoneMarks.Files").TextIn(settings).Should().Be("JpgsAndRaws");
                Field("FastStoneMarks.DatabaseFolder").TextIn(settings).Should().Be("");
                Field("ExcelList.Name").TextIn(settings).Should().Be("{pfolder}_measurements.xlsx");
                Field("Movements.ShortestSeconds").ValueOf("2.25", out _).Should().Be(2.25);
                Field("XmpSidecars.Ratings.Trash").ValueOf("-1", out _).Should().Be(-1);
            }
            finally
            {
                CultureInfo.CurrentCulture = before;
            }
        }

        [Test]
        public void APagesTextIsReadAsTheSettingsValue()
        {
            Field("Poses.LikenessPercent").ValueOf(" 80 ", out var error).Should().Be(80);
            error.Should().BeNull();
            Field("Poses.FrameShiftPercent").ValueOf("-5", out _).Should().Be(-5, "the range is the configurations file's check");
            Field("Movements.ShortestSeconds").ValueOf("2.5", out _).Should().Be(2.5);
            Field("Movements.ShortestSeconds").ValueOf("3", out _).Should().Be(3.0);
            Field("SharpnessLimits.Eye.TrashBelow").ValueOf("", out error).Should().BeNull();
            error.Should().BeNull();
            Field("SharpnessLimits.Eye.TrashBelow").ValueOf("200", out _).Should().Be(200);
            Field("XmpSidecars.Ratings.Trash").ValueOf(" ", out error).Should().BeNull();
            error.Should().BeNull();
            Field("XmpSidecars.Ratings.Trash").ValueOf("-1", out _).Should().Be(-1);
            Field("ExcelList.Write").ValueOf("true", out _).Should().Be(true);
            Field("ExcelList.Write").ValueOf("false", out _).Should().Be(false);
            Field("ExcelList.Name").ValueOf(" list.xlsx ", out _).Should().Be("list.xlsx");
            Field("FastStoneMarks.DatabaseFolder").ValueOf("", out error).Should().Be("");
            error.Should().BeNull();
            Field("FastStoneMarks.DatabaseFolder").ValueOf(null, out _).Should().Be("");
            Field("FastStoneMarks.Files").ValueOf("Raws", out _).Should().Be(MarkedFiles.Raws);
        }

        // Named as the page names them; a number emptied is an error, but a limit that can be empty
        [TestCase("Poses.LikenessPercent", "", "Same pose, likeness: it has to be a number, not empty.")]
        [TestCase("Poses.LikenessPercent", null, "Same pose, likeness: it has to be a number, not empty.")]
        [TestCase("Poses.LikenessPercent", "8.5", "Same pose, likeness: it has to be a whole number, not \"8.5\".")]
        [TestCase("Poses.LikenessPercent", "99999999999", "Same pose, likeness: it has to be a whole number, not \"99999999999\".")]
        [TestCase("SharpnessLimits.AutofocusPointsInFocus.SharpFrom", "", "Sharpness limits, AF points in focus, sharp from: it has to be a number, not empty.")]
        [TestCase("Movements.ShortestSeconds", "1,5", "Movement sequences, shortest burst: it has to be a number, not \"1,5\".")]
        [TestCase("Movements.ShortestSeconds", "1e3", "Movement sequences, shortest burst: it has to be a number, not \"1e3\".")]
        [TestCase("ExcelList.Write", "yes", "Excel list, create Excel list: it can't be \"yes\".")]
        [TestCase("ExcelList.Write", "", "Excel list, create Excel list: it can't be \"\".")]
        [TestCase("FastStoneMarks.Files", "raws", "FastStone's marks, files: it can't be \"raws\".")]
        [TestCase("FastStoneMarks.Files", "1", "FastStone's marks, files: it can't be \"1\".")]
        [TestCase("FastStoneMarks.Files", "", "FastStone's marks, files: it can't be \"\".")]
        public void APagesTextThatIsntAValueIsAnError(string setting, string? text, string message)
        {
            Field(setting).ValueOf(text, out var error).Should().BeNull();

            error.Should().Be(message);
        }

        // Its section's name first, the others' names as in a sentence, but for an abbreviation
        [TestCase("SharpnessLimits", "Sharpness limits")]
        [TestCase("Poses", "Same pose")]
        [TestCase("Movements", "Movement sequences")]
        [TestCase("SharpnessLimits.TrackedFaceOrHead", "Sharpness limits, tracked face or head")]
        [TestCase("SharpnessLimits.AutofocusPointsInFocus", "Sharpness limits, AF points in focus")]
        [TestCase("SharpnessLimits.Eye.TrashBelow", "Sharpness limits, eye, trash below")]
        [TestCase("SharpnessLimits.EyeSizeCorrection", "Sharpness limits, an eye twice as large counts as sharper by")]
        [TestCase("Poses.LikenessPercent", "Same pose, likeness")]
        [TestCase("ExcelList.Name", "Excel list, file name")]
        [TestCase("XmpSidecars.Ratings.Trash", "XMP sidecars, ratings, trash")]
        [TestCase("FastStoneMarks.Write", "FastStone's marks, set FastStone's marks")]
        public void ASettingsFullNameNamesItsGroups(string setting, string fullName)
        {
            RateSettingFields.FullNameOf(setting).Should().Be(fullName);
        }

        [Test]
        public void ALimitsHelpSaysItsInThousandths(
            [Values("Eye", "TrackedFaceOrHead", "AutofocusPointsInFocus")] string place, [Values("TrashBelow", "SharpFrom", "VerySharpFrom")] string limit)
        {
            RateSettingFields.DescriptionOf($"SharpnessLimits.{place}.{limit}").Should().EndWith(". In thousandths.");
        }

        // With the size that changes nothing as it's counted
        [Test]
        public void TheHelpOfTheCorrectionForTheEyesSizeTellsTheSizeThatStays()
        {
            RateSettingFields.DescriptionOf("SharpnessLimits.EyeSizeCorrection").Should().Contain($" {EyeSize.ChangesNothing} pixels ").And.Contain(" 0 turns it off").And.EndWith(". In thousandths.");
        }

        [Test]
        public void AGroupHasItsNameAndHelpToo()
        {
            RateSettingFields.NameOf("SharpnessLimits.Eye").Should().Be("Eye");
            RateSettingFields.DescriptionOf("SharpnessLimits.Eye").Should().Be("For the photos whose sharpness is measured at an eye, the one the AI model found or the camera tracked. At the one the AI model found, its size counts too, as the setting below the limits tells.");
            RateSettingFields.NameOf("SharpnessLimits.TrackedFaceOrHead").Should().Be("Tracked face or head");
            RateSettingFields.NameOf("XmpSidecars.Ratings").Should().Be("Ratings");
            RateSettingFields.DescriptionOf("FastStoneMarks.Marks").Should().StartWith("The mark each level's photos get");
            RateSettingFields.DescriptionOf("Poses").Should().BeNull();
            Field("Poses.LikenessPercent").FullName.Should().Be("Same pose, likeness");
            FluentActions.Invoking(() => RateSettingFields.NameOf("Poses.Likeness")).Should().Throw<ArgumentException>().WithMessage("Poses.Likeness isn't a setting of Measure's.*");
        }

        // As the Measure page lists the outputs turned on
        [TestCase("ExcelList", "Excel")]
        [TestCase("XmpSidecars", "XMP")]
        [TestCase("FastStoneMarks", "FastStone")]
        [TestCase("Poses", null)]
        [TestCase("ExcelList.Name", null)]
        public void AnOutputHasAShortName(string setting, string? shortName)
        {
            RateSettingFields.ShortNameOf(setting).Should().Be(shortName);
        }

        // All of them, as the file would have them, each named as the page names it; the settings given stay as they were
        [Test]
        public void TheErrorsWithTheChangesAreTheConfigurationsFiles()
        {
            var settings = new RateSettings();

            var errors = RateSettingFields.ErrorsWith(settings, [
                new RateSettingChange("Poses.LikenessPercent", 120, 90),
                new RateSettingChange("Poses.FrameShiftPercent", 50, 10),
                new RateSettingChange("SharpnessLimits.Eye.SharpFrom", 400, 300),
                new RateSettingChange("SharpnessLimits.AutofocusPointsInFocus.TrashBelow", 1200, null),
                new RateSettingChange("SharpnessLimits.EyeSizeCorrection", 60, 25),
                new RateSettingChange("Movements.ShortestSeconds", 0.25, 1.5),
                new RateSettingChange("ExcelList.Name", "list.txt", "{pfolder}_measurements.xlsx"),
                new RateSettingChange("XmpSidecars.Ratings.Soft", 7, 1),
                new RateSettingChange("FastStoneMarks.Marks.Sharp", 0, 2),
                new RateSettingChange("FastStoneMarks.Files", (MarkedFiles)7, MarkedFiles.Jpgs)]);

            errors.Should().Equal(
                "Sharpness limits, eye: sharp from (400) can't be above very sharp from (340).",
                "Sharpness limits, AF points in focus: trash below has to be a number from 0 to 1000, not 1200.",
                "Sharpness limits, an eye twice as large counts as sharper by: it has to be from 0 to 50, not 60.",
                "Same pose, likeness: it has to be from 0 to 100, not 120.",
                "Same pose, max frame shift: it has to be from 0 to 40, not 50.",
                "Movement sequences, shortest burst: it has to be from 0.5 to 60, not 0.25.",
                "Excel list, file name: it has to end with .xlsx, not \"list.txt\".",
                "XMP sidecars, ratings, soft: it has to be from -1 to 5, or empty to leave it alone, not 7.",
                "FastStone's marks, files: it has to be one of Jpgs, Raws, JpgsAndRaws, not 7.",
                "FastStone's marks, marks, sharp: it has to be -1 for the tag, from 1 to 5, or empty to leave it alone, not 0.");
            (settings.Poses.LikenessPercent, settings.SharpnessLimits.Eye.SharpFrom, settings.ExcelList.Name).Should().Be((90, 300, "{pfolder}_measurements.xlsx"));
            RateSettingFields.ErrorsWith(settings, []).Should().BeEmpty();
            RateSettingFields.ErrorsWith(settings, [new RateSettingChange("SharpnessLimits.Eye.TrashBelow", null, 230)]).Should().BeEmpty();
            FluentActions.Invoking(() => RateSettingFields.ErrorsWith(settings, [new RateSettingChange("Poses", 1, 1)])).Should().Throw<ArgumentException>();
        }

        // A run's own settings: the others as they are, a wrong value too, as the page checks first; the settings given stay as they were
        [Test]
        public void TheSettingsWithTheChangesAreACopy()
        {
            var settings = new RateSettings { Poses = { LikenessPercent = 80 } };

            var changed = RateSettingFields.With(settings, [
                new RateSettingChange("ExcelList.Write", true, false),
                new RateSettingChange("ExcelList.Name", "list.txt", "{pfolder}_measurements.xlsx"),
                new RateSettingChange("XmpSidecars.Ratings.Trash", null, -1)]);

            changed.Should().NotBeSameAs(settings);
            (changed.ExcelList.Write, changed.ExcelList.Name, changed.XmpSidecars.Ratings.Trash, changed.Poses.LikenessPercent).Should().Be((true, "list.txt", (int?)null, 80));
            (settings.ExcelList.Write, settings.ExcelList.Name, settings.XmpSidecars.Ratings.Trash).Should().Be((false, "{pfolder}_measurements.xlsx", (int?)-1));
            RateSettingFields.With(settings, []).Poses.LikenessPercent.Should().Be(80);
            FluentActions.Invoking(() => RateSettingFields.With(settings, [new RateSettingChange("Poses", 1, 1)])).Should().Throw<ArgumentException>().WithMessage("Poses isn't a setting of Measure's.*");
        }

        // The Excel list's name, its first fault only, as each check takes for granted the ones before
        [TestCase(".lists/ratings.txt", "Excel list, file name: it has to be a file name only, without \\ / : * ? \" < > | or an invisible character, not \".lists/ratings.txt\".")]
        [TestCase(".ratings.txt", "Excel list, file name: it can't start with a dot, which would hide the list: \".ratings.txt\".")]
        public void ANamesFirstFaultIsItsError(string name, string message)
        {
            RateSettingFields.ErrorsWith(new RateSettings(), [new RateSettingChange("ExcelList.Name", name, "{pfolder}_measurements.xlsx")]).Should().Equal(message);
        }

        // Of a limit set, the limits out of their range only, as their order then says little
        [Test]
        public void ALimitSetsErrorsAreItsRangesBeforeItsOrder()
        {
            var errors = RateSettingFields.ErrorsWith(new RateSettings(), [
                new RateSettingChange("SharpnessLimits.Eye.TrashBelow", -1, 230),
                new RateSettingChange("SharpnessLimits.Eye.VerySharpFrom", -5, 340),
                new RateSettingChange("SharpnessLimits.AutofocusPointsInFocus.TrashBelow", 340, null),
                new RateSettingChange("SharpnessLimits.AutofocusPointsInFocus.SharpFrom", 390, 300)]);

            errors.Should().Equal(
                "Sharpness limits, eye: trash below has to be a number from 0 to 1000, not -1.",
                "Sharpness limits, eye: very sharp from has to be a number from 0 to 1000, not -5.",
                "Sharpness limits, AF points in focus: sharp from (390) can't be above very sharp from (340).");
        }
    }
}
