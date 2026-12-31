using FDR.Tools.Library;
using FDR.Web.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FDR.Tuning.Pages
{
    // How the user's words about the eyes go with the sharpness measured at them, to see what else plays a role. It works on what's kept, and changes
    // nothing of what Rate does.
    public class SharpnessResultsModel : PageModel
    {
        private readonly WorkFolder workFolder;
        private readonly ConfigService configService;
        private readonly ModelSource model;
        private readonly CheckingLooker looker;
        private readonly MarkedEyeMeasurer measurer;

        public SharpnessResultsModel(WorkFolder workFolder, ConfigService configService, ModelSource model, CheckingLooker looker, MarkedEyeMeasurer measurer)
        {
            this.workFolder = workFolder;
            this.configService = configService;
            this.model = model;
            this.looker = looker;
            this.measurer = measurer;
        }

        // A value the user can try others for, with the one Rate has
        public sealed record Slider(string Id, string Name, int Least, int Most, int Original, int Step = 1);

        public string? Error { get; private set; }

        // Why the animals' sizes can't be asked for
        public string? ModelError { get; private set; }

        internal SharpnessResults? Results { get; private set; }

        public IReadOnlyList<JudgedEye> Eyes => Results?.Eyes ?? [];

        // The photos whose animal's size isn't kept yet, which the page's script asks for
        public int WithoutSize { get; private set; }

        // The photos in which the model hasn't looked for the eye yet, which the page's script asks for
        public int WithoutEye { get; private set; }

        // The eyes whose size the user hasn't said anything about yet
        public int NotMarked { get; private set; }

        // The marked eyes not measured on their own yet, which the page's script asks for
        public int NotMeasuredOnTheEye { get; private set; }

        public IReadOnlyList<Slider> Limits { get; private set; } = [];

        // By the names the page's script knows them by, first what Rate measures
        public static IReadOnlyList<(string Id, string Name)> WhatsMeasured { get; } = [("square", "The square around the eye"), ("marked", "The eye you marked"), ("found", "The eye the AI model found")];

        // How far around the outline the AI model found, when the eye alone is enough, up to which length of the eye, in pixels, the head counts if it isn't, and
        // which eyes are too small or too soft to be called sharp, whatever is measured
        public static IReadOnlyList<Slider> OnTheEye { get; } =
        [
            new Slider("Around", "Larger than its outline, in %", 0, FoundEyeArea.MostAround, 60, FoundEyeArea.AroundStep),
            new Slider("LeastEdges", "Edges needed on the eye", MarkedEye.LeastEdges, 60, MarkedEye.LeastEdges),
            new Slider("HeadBelow", "Else the head, for eyes below", 0, 100, 35),
            new Slider("MoreThanSoftFrom", $"Edges needed for more than {SharpnessAnswer.Soft.GetDisplayName()}", 0, 60, 12)
        ];

        // Thousandths for each doubling
        public static IReadOnlyList<Slider> Factors { get; } = Enum.GetValues<SharpnessFactor>().Select(factor => new Slider(factor.ToString(), factor.GetDisplayName(), 0, 40, factor == SharpnessFactor.Size ? (int)AnimalSize.ForEachDoubling : 0)).ToList();

        // From the softest up
        public static IEnumerable<SharpnessAnswer> Words => Enum.GetValues<SharpnessAnswer>().Where(answer => answer != SharpnessAnswer.CantJudge);

        public void OnGet()
        {
            try
            {
                if (workFolder.Open() is not { } store) return;
                Results = ResultsOf(store, VersionOfTheModel());
                NotMeasuredOnTheEye = MarkedEyeMeasurer.MissingOf(store).Count;
                NotMarked = SharpnessResults.JudgedOf(store.Load()).Count(eye => eye.Size == null);
                if (ModelError == null)
                {
                    WithoutSize = CheckingLooker.WithoutSizeOf(store, model.InstalledVersion).Count;
                    WithoutEye = CheckingLooker.WithoutEyeOf(store, model.InstalledVersion).Count;
                }
                var limits = configService.Current.RateSettings.SharpnessLimits.Eye;
                Limits = [LimitOf(nameof(limits.TrashBelow), limits.TrashBelow ?? 0), LimitOf(nameof(limits.SharpFrom), limits.SharpFrom), LimitOf(nameof(limits.VerySharpFrom), limits.VerySharpFrom)];
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                Error = ex.Message;
            }
        }

        public async Task<JsonResult> OnPostLookAsync()
        {
            try
            {
                var (_, missing) = await looker.LookForMoreSizes(HttpContext.RequestAborted);
                var sizes = workFolder.Open() is { } store ? ResultsOf(store, model.InstalledVersion).Eyes.Where(eye => eye.Factors.ContainsKey(SharpnessFactor.Size)).ToDictionary(eye => eye.Sample, eye => eye.Factors[SharpnessFactor.Size]) : [];
                return new JsonResult(new { missing, sizes });
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                return new JsonResult(new { error = ex.Message });
            }
        }

        public async Task<JsonResult> OnPostFindAsync()
        {
            try
            {
                var (_, missing) = await looker.FindMoreEyes(HttpContext.RequestAborted);
                var eyes = workFolder.Open() is { } store ? ResultsOf(store, model.InstalledVersion).Eyes.Where(eye => eye.Found != null).ToDictionary(eye => eye.Sample, eye => eye.Found) : [];
                return new JsonResult(new { missing, eyes });
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                return new JsonResult(new { error = ex.Message });
            }
        }

        public async Task<JsonResult> OnPostMeasureAsync()
        {
            try
            {
                var missing = await measurer.MeasureMore(HttpContext.RequestAborted);
                var eyes = workFolder.Open() is { } store ? ResultsOf(store, null).Eyes.Where(eye => eye.OnTheEye != null).ToDictionary(eye => eye.Sample, eye => eye.OnTheEye) : [];
                return new JsonResult(new { missing, eyes });
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                return new JsonResult(new { error = ex.Message });
            }
        }

        private static Slider LimitOf(string limit, int original) => new(limit, SharpnessLimits.DisplayNameOf(limit), 100, 450, original);

        // The rest is shown without the model too
        private int? VersionOfTheModel()
        {
            try
            {
                return model.InstalledVersion;
            }
            catch (InvalidDataException ex)
            {
                ModelError = ex.Message;
                return null;
            }
        }

        private static SharpnessResults ResultsOf(SampleStore store, int? modelVersion) =>
            new(store.Load(), store.MeasuredEyes.Load(), store.MarkedEyes.Load(), modelVersion is { } version ? store.Found.Load(version) : new Dictionary<string, KeptFindings>(),
                modelVersion is { } ofTheModel ? store.FoundEyes.Load(ofTheModel) : new Dictionary<string, FoundEyeArea>());
    }
}
