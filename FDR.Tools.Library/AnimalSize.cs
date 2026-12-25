using System;

namespace FDR.Tools.Library
{
    // The size of the animal the AI model found, its head's and its whole body's, half and half, and how it counts in the sharpness at
    // its eye: the same blur shows less on an animal large in the photo than on a small one (see docs/analysis.md, the model, M6)
    internal static class AnimalSize
    {
        // Fitted on the user's judgements of eyes, until the tuning tool's rounds set them: the thousandths for each doubling, the size
        // that changes nothing, and the sizes that were judged, beyond which it doesn't grow, as nothing is known of those and a wrong
        // outline does less harm so
        private const double ForEachDoubling = 15;
        private const double ChangesNothing = 700;
        private const double Smallest = 200;
        private const double Largest = 1400;

        // In whole thousandths, by the size in the pixels the sharpness is measured in; 0 if the size isn't known
        internal static int CorrectionOf(AnimalMeasure animal, int pictureHeight)
        {
            ArgumentNullException.ThrowIfNull(animal);
            if (animal.HeadSize <= 0 || animal.BodySize <= 0) return 0;
            var size = Math.Sqrt((double)animal.HeadSize * animal.BodySize) * Measuring.ScaleOf(pictureHeight);
            return (int)Math.Round(ForEachDoubling * Math.Log2(Math.Clamp(size, Smallest, Largest) / ChangesNothing));
        }
    }
}
