using Microsoft.AspNetCore.Mvc;

namespace FDR.Tuning.Pages
{
    // The eyes judged, whose size the user marks, to see whether it plays a role in how sharp they look
    public class EyeSizeModel : EyesModel
    {
        // Shorter ones come from a click, in the photo's pixels
        public const int LeastLength = 3;

        public EyeSizeModel(WorkFolder workFolder) : base(workFolder, "/EyeSize")
        {
        }

        private protected override IEnumerable<EyeToJudge> EyesOf(Samples samples) => SharpnessResults.JudgedOf(samples);

        private protected override bool IsDone(EyeToJudge eye) => eye.Size != null;

        public JsonResult OnPostMark([FromBody] SentMark? sent) =>
            sent is { Sample: not null } && (sent.Longest == null || IsInThePicture(sent))
                ? Save(sent.Sample, sent.X, sent.Y, (store, eye) => store.Add(new EyeSize(eye.Photo.Id, eye.X, eye.Y, sent.Longest, SampleStore.Now)))
                : ReloadThePage();

        // Without the line if the user can't tell it
        public sealed record SentMark(string? Sample, int X, int Y, EyeLine? Longest);

        private static bool IsInThePicture(SentMark sent) =>
            sent.Longest is { Length: >= LeastLength } line && new[] { line.FromX - sent.X, line.FromY - sent.Y, line.ToX - sent.X, line.ToY - sent.Y }.All(distance => Math.Abs(distance) <= EyePicture.Side / 2);
    }
}
