using NUnit.Framework;
using AwesomeAssertions;

namespace FDR.Tools.Library.Test
{
    // What the web shows next to a configuration's name, made by the configuration itself
    [TestFixture]
    public class ConfigSummaryTest
    {
        [Test]
        public void ARenameOrAConversionShowsItsFilenamePattern()
        {
            new RenameConfig() { FilenamePattern = "RAW/{name}" }.Summary().Should().Be("RAW/{name}");
            new ConvertConfig() { FilenamePattern = "../{name}" }.Summary().Should().Be("../{name}");
        }

        [Test]
        public void AResizeShowsItsMethodAndSize()
        {
            // By the method's name in the dropdown, not the configurations file's, and not its filename pattern
            new ResizeConfig() { ResizeMethod = ResizeMethod.fit_in, MaxWidth = 1600, MaxHeight = 1200, FilenamePattern = "small/{name}" }.Summary().Should().Be("Fit in 1600 x 1200");
            new ResizeConfig() { ResizeMethod = ResizeMethod.stretch, MaxWidth = 1600, MaxHeight = 1200 }.Summary().Should().Be("Stretch 1600 x 1200");
        }

        [Test]
        public void AResizeByOneSideShowsOnlyThatSize()
        {
            // Max width leaves the height to the photo's proportions, and max height the width, so the other size is no use
            new ResizeConfig() { ResizeMethod = ResizeMethod.max_width, MaxWidth = 1600, MaxHeight = 1200 }.Summary().Should().Be("Max width 1600");
            new ResizeConfig() { ResizeMethod = ResizeMethod.max_height, MaxWidth = 1600, MaxHeight = 1200 }.Summary().Should().Be("Max height 1200");
        }

        [Test]
        public void AnImportShowsItsName()
        {
            new ImportConfig() { Name = "Camera card" }.Summary().Should().Be("Camera card");
        }

        [Test]
        public void APartOfAConfigurationHasNone()
        {
            new Action() { Type = ActionType.hash }.Summary().Should().BeNull();
            new ImportRule() { Type = ImportRuleType.volume_label, Param = "EOS_DIGITAL" }.Summary().Should().BeNull();
        }
    }
}
