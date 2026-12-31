using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    // How the size of the eye the AI model found counts in the sharpness at its outline
    [TestFixture]
    public class EyeSizeTest
    {
        // 25 thousandths more for each doubling from 85 pixels, less below
        [TestCase(85, 0)]
        [TestCase(170, 25)]
        [TestCase(42.5, -25)]
        [TestCase(21.25, -50)]
        // Rounded: 5.9 and -12.6
        [TestCase(100, 6)]
        [TestCase(60, -13)]
        // Nothing more beyond the sizes judged, from 20 to 300 pixels
        [TestCase(300, 45)]
        [TestCase(600, 45)]
        [TestCase(20, -52)]
        [TestCase(5, -52)]
        public void ALargerEyeGetsMoreASmallerOneLess(double size, int correction) => EyeSize.CorrectionOf(size, 5464, 25).Should().Be(correction);

        // As much as the setting says for each doubling, and nothing with 0
        [TestCase(170, 0, 0)]
        [TestCase(20, 0, 0)]
        [TestCase(170, 1, 1)]
        [TestCase(170, 40, 40)]
        [TestCase(42.5, 40, -40)]
        [TestCase(300, 50, 91)]
        [TestCase(20, 50, -104)]
        public void TheSettingTellsHowMuchItCounts(double size, int eyeSizeCorrection, int correction) => EyeSize.CorrectionOf(size, 5464, eyeSizeCorrection).Should().Be(correction);

        // A picture of more pixels is measured made smaller, so its eye counts as large as it's there; one of fewer pixels as it is
        [TestCase(10928, 0)]
        [TestCase(5464, 25)]
        [TestCase(3000, 25)]
        public void TheSizeCountsInThePixelsMeasured(int pictureHeight, int correction) => EyeSize.CorrectionOf(170, pictureHeight, 25).Should().Be(correction);
    }
}
