using Newtonsoft.Json;

namespace FDR.Tuning
{
    // From one edge of the eye to the other, in the upright picture's pixels. A pixel's own place is its upper left corner.
    public sealed record EyeLine(double FromX, double FromY, double ToX, double ToY)
    {
        [JsonIgnore]
        public double Length => Math.Sqrt((ToX - FromX) * (ToX - FromX) + (ToY - FromY) * (ToY - FromY));

        [JsonIgnore]
        public (double X, double Y) Middle => ((FromX + ToX) / 2, (FromY + ToY) / 2);
    }

    // The longest way across the whole eye at that place, as it hardly gets shorter when the eye is seen from the side. Null if the user can't tell it.
    public sealed record EyeSize(string Sample, int X, int Y, EyeLine? Longest, DateTime Given);
}
