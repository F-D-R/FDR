using System.Globalization;
using FDR.Web.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Net.Http.Headers;
using SixLabors.ImageSharp;

namespace FDR.Tuning.Pages
{
    // The eyes whose sharpness the user judges, to see what else plays a role in it than what's measured. So nothing about a photo is shown.
    public class SharpnessModel : PageModel
    {
        public const int EyesOnAPage = 100;

        // Each takes a whole photo in the memory
        private static readonly SemaphoreSlim Pictures = new(3);

        // The part of the photo at an address is always the same
        private static readonly EntityTagHeaderValue Unchanged = new("\"eye\"");

        private readonly WorkFolder workFolder;

        public SharpnessModel(WorkFolder workFolder)
        {
            this.workFolder = workFolder;
        }

        // The ones judged, or the ones still to judge
        [BindProperty(SupportsGet = true)]
        public bool Judged { get; set; }

        // From 1, of the ones judged. The others have only the first page, as the judged ones leave it.
        [BindProperty(SupportsGet = true)]
        public int Number { get; set; } = 1;

        public string? Error { get; private set; }

        public int CountJudged { get; private set; }

        public int CountNotJudged { get; private set; }

        public IReadOnlyList<EyeToJudge> Eyes { get; private set; } = [];

        public PageLinks Links => new("/Sharpness", Number, Judged ? PageLinks.PagesOf(CountJudged, EyesOnAPage) : 1, number => new Dictionary<string, string?>()
        {
            [nameof(Judged)] = Judged ? "true" : null,
            [nameof(Number)] = number > 1 ? number.ToString(CultureInfo.InvariantCulture) : null
        }.Where(part => part.Value != null).ToDictionary(part => part.Key, part => part.Value!));

        // Of the eyes on the page
        public int FirstNumber => (Number - 1) * EyesOnAPage + 1;

        public bool AreThereMoreToJudge => !Judged && CountNotJudged > Eyes.Count;

        // The sharpest first
        public static IEnumerable<SharpnessAnswer> Choices => Enum.GetValues<SharpnessAnswer>().Where(answer => answer != SharpnessAnswer.CantJudge).OrderDescending().Append(SharpnessAnswer.CantJudge);

        public void OnGet()
        {
            try
            {
                var all = EyeToJudge.AllOf(workFolder.Open()?.Load() ?? Samples.None).ToLookup(eye => eye.Sharpness != null);
                (CountJudged, CountNotJudged) = (all[true].Count(), all[false].Count());
                Number = Math.Clamp(Number, 1, Links.Pages);
                Eyes = all[Judged].Skip((Number - 1) * EyesOnAPage).Take(EyesOnAPage).ToList();
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                Error = ex.Message;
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

        public JsonResult OnPostJudge([FromBody] SentJudgement? sent)
        {
            if (sent is not { Sample: not null, Sharpness: { } sharpness } || !Enum.IsDefined(sharpness)) return new JsonResult(new { error = "reload the page." });
            try
            {
                var (store, eye) = Find(sent.Sample, sent.X, sent.Y);
                store.Add(new EyeSharpness(eye.Photo.Id, eye.X, eye.Y, sharpness, SampleStore.Now));
                return new JsonResult(new { });
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                return new JsonResult(new { error = ex.Message });
            }
        }

        public sealed record SentJudgement(string? Sample, int X, int Y, SharpnessAnswer? Sharpness);

        private (SampleStore Store, EyeToJudge Eye) Find(string sample, int x, int y) =>
            workFolder.Open() is { } store && EyeToJudge.Of(store.Load(), sample) is { } eye && (eye.X, eye.Y) == (x, y) ? (store, eye) : throw new InvalidDataException("This eye isn't in the list any more: reload the page.");
    }
}
