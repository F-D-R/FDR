using FDR.Tools.Library;
using SixLabors.ImageSharp.Processing;

namespace FDR.Tuning
{
    // Where a version of the AI model found the eye in a sample, and how sharp it is there. Without an area it found no head to look for the eye at.
    internal sealed record FoundEyeArea(string Sample, int ModelVersion, int AreaVersion, EyeArea? Area, SharpnessMeasure? Sharpness)
    {
        // Raised when the area is found or measured another way
        public const int Version = 1;

        // As at the marked eye
        private const int LeastEdges = MarkedEye.LeastEdges;

        public static FoundEyeArea Of(AiModelSession model, SampleStore store, SamplePhoto photo, FoundHead head)
        {
            ArgumentNullException.ThrowIfNull(model);
            var (picture, turn) = EyePicture.Open(store, photo);
            using var asWritten = picture;
            // Measured as the camera wrote it, as Rate does, since how much a photo is scaled down for that depends on its rows
            using var upright = turn == RotateMode.None ? null : picture.Clone(context => context.Rotate(turn));
            var area = EyeArea.Of(model, upright ?? picture, head.X, head.Y);
            return new FoundEyeArea(photo.Id, model.Version, Version, area, Measuring.InArea(picture, area, LeastEdges, turn));
        }
    }

    internal sealed class FoundEyeAreaStore : ResultStore<(string Sample, int ModelVersion, int AreaVersion), FoundEyeArea>
    {
        public const string FileName = "eye_areas.jsonl";

        public FoundEyeAreaStore(string workFolderPath) : base(workFolderPath, FileName)
        {
        }

        private protected override (string, int, int) KeyOf(FoundEyeArea found) => (found.Sample, found.ModelVersion, found.AreaVersion);

        private protected override bool IsWhole(FoundEyeArea found) => found is { Sample: not null } && (found.Area == null || found is { Area.Rows.Length: > 0, Sharpness: not null });

        // By the samples, only of this version of the model and of how it's found now
        public IReadOnlyDictionary<string, FoundEyeArea> Load(int modelVersion) =>
            All.Where(found => found.ModelVersion == modelVersion && found.AreaVersion == FoundEyeArea.Version).ToDictionary(found => found.Sample);
    }
}
