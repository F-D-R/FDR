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
    }
}
