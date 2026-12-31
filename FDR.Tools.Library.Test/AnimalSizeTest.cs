using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    // How the size of the animal the AI model found counts in the sharpness at its eye
    [TestFixture]
    public class AnimalSizeTest
    {
        private static AnimalMeasure Animal(int headSize, int bodySize) =>
            new(4000, 3000, 3, headSize, bodySize, new EyeMeasure(3, new SharpnessMeasure(4000, 3000, 0.3, 50), new LightMeasure(100, 200, 0, 0), 100), null);

        // 15 thousandths more for each doubling from 700 pixels, less below, the head and the body counting alike
        [TestCase(350, 1400, 0)]
        [TestCase(700, 700, 0)]
        [TestCase(700, 2800, 15)]
        [TestCase(1400, 1400, 15)]
        [TestCase(175, 700, -15)]
        // Rounded: 7.4 and 7.7
        [TestCase(495, 1960, 7)]
        [TestCase(510, 1960, 8)]
        // Nothing more beyond the sizes judged, from 200 to 1,400 pixels
        [TestCase(1000, 5000, 15)]
        [TestCase(100, 400, -27)]
        [TestCase(20, 80, -27)]
        // Unknown: no body found, or no head
        [TestCase(400, 0, 0)]
        [TestCase(0, 2800, 0)]
        public void ALargerAnimalGetsMoreASmallerOneLess(int headSize, int bodySize, int correction)
        {
            AnimalSize.CorrectionOf(Animal(headSize, bodySize), 5464, 25).Should().Be(correction);
        }

        // The setting for the eye's size counts here in proportion, 15 for its 25, and nothing with 0
        [TestCase(0, 0)]
        [TestCase(5, 3)]
        [TestCase(40, 24)]
        [TestCase(50, 30)]
        public void TheSettingForTheEyesSizeCountsInProportion(int eyeSizeCorrection, int correction)
        {
            AnimalSize.CorrectionOf(Animal(700, 2800), 5464, eyeSizeCorrection).Should().Be(correction);
            AnimalSize.CorrectionOf(Animal(175, 700), 5464, eyeSizeCorrection).Should().Be(-correction);
        }

        // As the tuning tool keeps and shows it
        [Test]
        public void TheSizeAndItsDoublingsAreTold()
        {
            AnimalSize.Of(350, 1400, 5464).Should().Be(700);
            AnimalSize.Of(350, 1400, 10928).Should().Be(350);
            (AnimalSize.Of(0, 1400, 5464), AnimalSize.Of(350, 0, 5464)).Should().Be((0, 0));

            (AnimalSize.DoublingsOf(1400), AnimalSize.DoublingsOf(700), AnimalSize.DoublingsOf(350)).Should().Be((1, 0, -1));
            (AnimalSize.DoublingsOf(3000), AnimalSize.DoublingsOf(0)).Should().Be((1, 0));
            AnimalSize.DoublingsOf(50).Should().Be(AnimalSize.DoublingsOf(200)).And.BeApproximately(-1.807, 0.001);
        }

        // A picture of more pixels is measured made smaller, so its animal counts as large as it's there; one of fewer pixels as it is
        [TestCase(10928, 0)]
        [TestCase(5464, 15)]
        [TestCase(3000, 15)]
        public void TheSizeCountsInThePixelsMeasured(int pictureHeight, int correction)
        {
            AnimalSize.CorrectionOf(Animal(700, 2800), pictureHeight, 25).Should().Be(correction);
        }
    }
}
