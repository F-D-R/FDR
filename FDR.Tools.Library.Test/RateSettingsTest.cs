using System.IO;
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

            Of(settings.TrackedEyeFaceOrHeadLimits).Should().Be((250, 330, 380));
            Of(settings.AutofocusPointsInFocusLimits).Should().Be(((int?)null, 330, 380));
        }

        // A limit given replaces its default only, in any letter case; Trash below empty means never Trash. Equal limits leave a
        // level out.
        [Test]
        public void ALimitGivenReplacesItsDefaultOnly()
        {
            var text = """{ "RateSettings": { "TrackedEyeFaceOrHeadLimits": { "SharpFrom": 340, "TrashBelow": null }, "autofocuspointsinfocuslimits": { "trashbelow": 200, "SHARPFROM": 200, "VerySharpFrom": 200 } } }""";

            var settings = AppConfig.Parse(text, "configurations.json", "The configurations file has an error").RateSettings;

            Of(settings.TrackedEyeFaceOrHeadLimits).Should().Be(((int?)null, 340, 380));
            Of(settings.AutofocusPointsInFocusLimits).Should().Be((200, 200, 200));
        }

        // Each in thousandths, from 0 to 1000, Trash below not above sharp from, nor that above very sharp from
        [TestCase("TrackedEyeFaceOrHeadLimits", """{ "SharpFrom": 1001, "VerySharpFrom": 1001 }""", "Sharp from has to be a number from 0 to 1000, not 1001.")]
        [TestCase("TrackedEyeFaceOrHeadLimits", """{ "TrashBelow": -1 }""", "Trash below has to be a number from 0 to 1000, not -1.")]
        [TestCase("AutofocusPointsInFocusLimits", """{ "VerySharpFrom": 1001 }""", "Very sharp from has to be a number from 0 to 1000, not 1001.")]
        [TestCase("TrackedEyeFaceOrHeadLimits", """{ "TrashBelow": 331 }""", "Trash below (331) can't be above sharp from (330).")]
        [TestCase("AutofocusPointsInFocusLimits", """{ "SharpFrom": 381 }""", "Sharp from (381) can't be above very sharp from (380).")]
        public void ALimitOutOfRangeOrOrderIsAnError(string setting, string limits, string error)
        {
            var text = $$"""{ "RateSettings": { "{{setting}}": {{limits}} } }""";

            FluentActions.Invoking(() => AppConfig.Parse(text, "configurations.json", "The configurations file has an error"))
                .Should().Throw<InvalidDataException>().WithMessage($"The configurations file has an error in RateSettings.{setting}: {error}");
        }
    }
}
