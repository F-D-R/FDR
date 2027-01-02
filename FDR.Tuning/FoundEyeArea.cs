using FDR.Tools.Library;
using SixLabors.ImageSharp.Processing;

namespace FDR.Tuning
{
    // Where a version of the AI model found the eye in a sample, and how sharp it is there, measured as far around it as each of Around. Without an area it
    // found no head to look for the eye at.
    internal sealed record FoundEyeArea(string Sample, int ModelVersion, int AreaVersion, EyeArea? Area, IReadOnlyList<SharpnessMeasure>? Sharpness)
    {
        // Raised when the area is found or measured another way
        public const int Version = 4;

        // In percent of its radius, for the user to choose from
        public const int MostAround = 100;
        public const int AroundStep = 10;

        public static IReadOnlyList<int> Around { get; } = Enumerable.Range(0, MostAround / AroundStep + 1).Select(step => step * AroundStep).ToList();

        // Measure's, as with fewer there may be too few in every direction to tell anything
        public const int LeastEdges = Measuring.LeastEdgesOfAnEye;

        public static FoundEyeArea Of(AiModelSession model, SampleStore store, SamplePhoto photo, FoundHead head)
        {
            ArgumentNullException.ThrowIfNull(model);
            var (picture, turn) = EyePicture.Open(store, photo);
            using var asWritten = picture;
            // Measured as the camera wrote it, as Measure does, since how much a photo is scaled down for that depends on its rows
            using var upright = turn == RotateMode.None ? null : picture.Clone(context => context.Rotate(turn));
            var area = EyeArea.Of(model, upright ?? picture, head.X, head.Y, head.Size);
            return new FoundEyeArea(photo.Id, model.Version, Version, area, Measuring.InArea(picture, area, Around, LeastEdges, turn).Select(at => at.WithoutDecidingEdges()).ToList());
        }
    }

    internal sealed class FoundEyeAreaStore : ResultStore<(string Sample, int ModelVersion, int AreaVersion), FoundEyeArea>
    {
        public const string FileName = "eye_areas.jsonl";

        public FoundEyeAreaStore(string workFolderPath) : base(workFolderPath, FileName)
        {
        }

        private protected override (string, int, int) KeyOf(FoundEyeArea found) => (found.Sample, found.ModelVersion, found.AreaVersion);

        private protected override bool IsWhole(FoundEyeArea found) => found is { Sample: not null } && (found.Area == null || found is { Area.Rows.Length: > 0 } && found.Sharpness?.Count == FoundEyeArea.Around.Count);

        // By the samples, only of this version of the model and of how it's found now
        public IReadOnlyDictionary<string, FoundEyeArea> Load(int modelVersion) =>
            All.Where(found => found.ModelVersion == modelVersion && found.AreaVersion == FoundEyeArea.Version).ToDictionary(found => found.Sample);
    }
}
