using System;

namespace FDR.Tools.Library
{
    // The size of the animal the AI model found, its head's and its whole body's, half and half, and how it counts in the sharpness of the
    // square at its eye, where the eye itself can't be measured: the same blur shows less on an animal large in the photo than on a small
    // one (see docs/analysis.md, the model, M6)
    internal static class AnimalSize
    {
        // Fitted on the user's judgements of eyes, measured by the square: the thousandths for each doubling with the eye's correction as
        // it is by default, the size that changes nothing, and the sizes that were judged, beyond which it doesn't grow, as nothing is
        // known of those and a wrong outline does less harm so
        internal const double ForEachDoubling = 15;
        internal const double ChangesNothing = 700;
        private const double Smallest = 200;
        private const double Largest = 1400;

        // In the pixels the sharpness is measured in; 0 if it isn't known
        internal static double Of(int headSize, int bodySize, int pictureHeight) =>
            headSize <= 0 || bodySize <= 0 ? 0 : Math.Sqrt((double)headSize * bodySize) * Measuring.ScaleOf(pictureHeight);

        // From the size that changes nothing, less than 0 for a smaller one, and 0 for one that isn't known
        internal static double DoublingsOf(double size) => size <= 0 ? 0 : Math.Log2(Math.Clamp(size, Smallest, Largest) / ChangesNothing);

        // In whole thousandths, in proportion to the setting for the eye's size, so with 0 no size counts
        internal static int CorrectionOf(AnimalMeasure animal, int pictureHeight, int eyeSizeCorrection)
        {
            ArgumentNullException.ThrowIfNull(animal);
            return (int)Math.Round(ForEachDoubling * eyeSizeCorrection / EyeSize.DefaultCorrection * DoublingsOf(Of(animal.HeadSize, animal.BodySize, pictureHeight)));
        }
    }
}
