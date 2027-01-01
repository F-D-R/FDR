using System;

namespace FDR.Tools.Library
{
    // How the size of the eye the AI model found counts in the sharpness at its outline: the same blur shows less on an eye large in the
    // photo than on a small one (see docs/analysis.md, T2)
    internal static class EyeSize
    {
        // Settled with the user on the eyes judged at 200%: the thousandths for each doubling if the settings don't say another, the size
        // that changes nothing, about the middle one of those eyes, and the sizes that were judged, beyond which it doesn't grow
        internal const int DefaultCorrection = 25;
        internal const double ChangesNothing = 85;
        private const double Smallest = 20;
        private const double Largest = 300;

        // From the size that changes nothing, less than 0 for a smaller one. The size is in the picture's own pixels and counts in the ones the
        // sharpness is measured in.
        internal static double DoublingsOf(double size, int pictureHeight) => Math.Log2(Math.Clamp(size * Measuring.ScaleOf(pictureHeight), Smallest, Largest) / ChangesNothing);

        // In whole thousandths, by the setting's thousandths for each doubling
        internal static int CorrectionOf(double size, int pictureHeight, int eyeSizeCorrection) => (int)Math.Round(eyeSizeCorrection * DoublingsOf(size, pictureHeight));
    }
}
