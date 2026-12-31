using FDR.Web.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using SixLabors.ImageSharp;

namespace FDR.Tuning.Pages
{
    // The eyes whose sharpness the user judges, to see what else plays a role in it than what's measured. So nothing about a photo is shown.
    public class SharpnessModel : EyesModel
    {
        // Each takes a whole photo in the memory
        private static readonly SemaphoreSlim Pictures = new(3);

        // The part of the photo at an address is always the same
        private static readonly EntityTagHeaderValue Unchanged = new("\"eye\"");

        public SharpnessModel(WorkFolder workFolder) : base(workFolder, "/Sharpness")
        {
        }

        // The sharpest first
        public static IEnumerable<SharpnessAnswer> Choices => Enum.GetValues<SharpnessAnswer>().Where(answer => answer != SharpnessAnswer.CantJudge).OrderDescending().Append(SharpnessAnswer.CantJudge);

        public int Round { get; private set; } = 1;

        // There's nothing left to judge in this round, and another one would change no eye's word
        public bool IsAllSettled { get; private set; }

        private protected override void Read(Samples samples)
        {
            Round = samples.SharpnessRound;
            IsAllSettled = AskedIn(Round + 1, samples).Count == 0;
        }

        private protected override IEnumerable<EyeToJudge> EyesOf(Samples samples) => AskedIn(samples.SharpnessRound, samples);

        private protected override bool IsDone(EyeToJudge eye) => WordOf(eye) != null;

        // Only the one of this round: what was said before isn't shown
        public SharpnessAnswer? WordOf(EyeToJudge eye) => eye?.Words.FirstOrDefault(word => word.Round == Round)?.Sharpness;

        private static List<EyeToJudge> AskedIn(int round, Samples samples) =>
            EyeToJudge.AllOf(samples).Where(eye => SharpnessRounds.IsAskedIn(round, eye.Words)).OrderBy(eye => SharpnessRounds.PlaceIn(round, eye.Photo.Id), StringComparer.Ordinal).ToList();

        // Starts the next round if this one is done
        public IActionResult OnPostAgain()
        {
            try
            {
                if (WorkFolder.Open() is { } store)
                {
                    var samples = store.Load();
                    var round = samples.SharpnessRound;
                    if (AskedIn(round, samples).All(eye => eye.Words.Any(word => word.Round == round)) && AskedIn(round + 1, samples).Count > 0) store.Add(new SharpnessRound(round + 1, SampleStore.Now));
                }
                return RedirectToPage(Address);
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                Error = ex.Message;
                return Page();
            }
        }

        public async Task<IActionResult> OnGetEyeAsync(string sample, int x, int y)
        {
            Response.Headers.CacheControl = "no-store";
            var isWaitedFor = false;
            try
            {
                var (store, eye) = Find(sample, x, y);
                if (!Request.GetTypedHeaders().IfNoneMatch.Contains(Unchanged) || !EyePicture.IsMeasured(store, eye))
                {
                    await Pictures.WaitAsync(HttpContext.RequestAborted);
                    isWaitedFor = true;
                    var picture = EyePicture.Of(store, eye);
                    KeepInTheBrowser();
                    return File(picture, "image/png");
                }
                KeepInTheBrowser();
                return StatusCode(StatusCodes.Status304NotModified);
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings() || ex is ImageFormatException)
            {
                return new ContentResult() { StatusCode = StatusCodes.Status500InternalServerError, Content = $"It can't be shown: {ex.Message}" };
            }
            finally
            {
                if (isWaitedFor) Pictures.Release();
            }
        }

        // It asks for it each time though, so an eye whose picture it has is measured too if it isn't yet
        private void KeepInTheBrowser()
        {
            Response.Headers.CacheControl = "private, no-cache";
            Response.GetTypedHeaders().ETag = Unchanged;
        }

        public JsonResult OnPostJudge([FromBody] SentJudgement? sent) =>
            sent is { Sample: not null, Sharpness: { } sharpness } && Enum.IsDefined(sharpness)
                ? Save(sent.Sample, sent.X, sent.Y, (store, eye) =>
                {
                    if (store.Load().SharpnessRound != sent.Round) throw new InvalidDataException("Another round was started since: reload the page.");
                    store.Add(new EyeSharpness(eye.Photo.Id, eye.X, eye.Y, sharpness, SampleStore.Now) { Round = sent.Round });
                })
                : ReloadThePage();

        public sealed record SentJudgement(string? Sample, int X, int Y, int Round, SharpnessAnswer? Sharpness);
    }
}
