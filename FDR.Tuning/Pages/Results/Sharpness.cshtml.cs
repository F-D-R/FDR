using FDR.Tools.Library;
using FDR.Web.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FDR.Tuning.Pages
{
    // How the user's words about the eyes go with the sharpness measured at them, to see what else plays a role. It works on what's kept, and changes
    // nothing of what Measure does.
    public class SharpnessResultsModel : PageModel
    {
        private readonly WorkFolder workFolder;
        private readonly ConfigService configService;
        private readonly ModelSource model;
        private readonly CheckingLooker looker;

        public SharpnessResultsModel(WorkFolder workFolder, ConfigService configService, ModelSource model, CheckingLooker looker)
        {
            this.workFolder = workFolder;
            this.configService = configService;
            this.model = model;
            this.looker = looker;
        }

        // A value the user can try others for. It starts with the one Measure has. The original is the one of its former way, null if it's the same or didn't
        // count there.
        public sealed record Slider(string Id, string Name, int Least, int Most, int Start, int? Original = null, int Step = 1);

        public string? Error { get; private set; }

        // Why the animals' sizes can't be asked for
        public string? ModelError { get; private set; }

        internal SharpnessResults? Results { get; private set; }

        public IReadOnlyList<JudgedEye> Eyes => Results?.Eyes ?? [];

        // The photos whose animal's size isn't kept yet, which the page's script asks for
        public int WithoutSize { get; private set; }

        // The photos in which the model hasn't looked for the eye yet, which the page's script asks for
        public int WithoutEye { get; private set; }

        public IReadOnlyList<Slider> Limits { get; private set; } = [];

        // A small eye has up to a few hundred
        private const int MostEdges = 400;
        private const int EdgesStep = 20;

        // By the names the page's script knows them by, first what Measure measured in its former way, then what it measures now
        public static IReadOnlyList<(string Id, string Name)> WhatsMeasured { get; } = [("square", "The square around the eye"), ("found", "The eye the AI model found")];

        // How far around the outline the AI model found, when that's enough to be measured, and which eyes are too small or too soft to be called sharp,
        // whatever is measured
        public static IReadOnlyList<Slider> OnTheEye { get; } =
        [
            new Slider("Around", "Larger than its outline, in %", 0, FoundEyeArea.MostAround, Measuring.AroundTheEye, null, FoundEyeArea.AroundStep),
            new Slider("LeastEdges", "Edge points needed on the eye", FoundEyeArea.LeastEdges, MostEdges, Measuring.LeastEdgesOfAnEye, null, EdgesStep),
            new Slider("MoreThanSoftFrom", $"Edge points needed for more than {SharpnessAnswer.Soft.GetDisplayName()}", 0, MostEdges, 0, null, EdgesStep)
        ];

        // Thousandths for each doubling
        public IReadOnlyList<Slider> Factors { get; private set; } = [];

        // From the softest up
        public static IEnumerable<SharpnessAnswer> Words => Enum.GetValues<SharpnessAnswer>().Where(answer => answer != SharpnessAnswer.CantJudge);

        public void OnGet()
        {
            try
            {
                if (workFolder.Open() is not { } store) return;
                Results = ResultsOf(store, VersionOfTheModel());
                if (ModelError == null)
                {
                    WithoutSize = CheckingLooker.WithoutSizeOf(store, model.InstalledVersion).Count;
                    WithoutEye = CheckingLooker.WithoutEyeOf(store, model.InstalledVersion).Count;
                }
                var settings = configService.Current.RateSettings.SharpnessLimits;
                var limits = settings.Eye;
                Limits = [LimitOf(nameof(limits.TrashBelow), limits.TrashBelow ?? 0), LimitOf(nameof(limits.SharpFrom), limits.SharpFrom), LimitOf(nameof(limits.VerySharpFrom), limits.VerySharpFrom)];
                Factors = [FactorOf(SharpnessFactor.Size, 0, (int)AnimalSize.ForEachDoubling), FactorOf(SharpnessFactor.EyeSize, settings.EyeSizeCorrection, 0)];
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
                var sizes = workFolder.Open() is { } store ? ResultsOf(store, model.InstalledVersion).Eyes.Where(eye => eye.Size != null).ToDictionary(eye => eye.Sample, eye => eye.Size) : [];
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

        private static Slider LimitOf(string limit, int start) => new(limit, SharpnessLimits.DisplayNameOf(limit), 100, 450, start);

        // As far as the setting for the eye's size goes
        private static Slider FactorOf(SharpnessFactor factor, int start, int original) => new(factor.ToString(), factor.GetDisplayName(), 0, MostForEachDoubling, start, original);

        private static int MostForEachDoubling { get; } = (int)RateSettingFields.Of($"{nameof(RateSettings.SharpnessLimits)}.{nameof(SharpnessLimitSets.EyeSizeCorrection)}")!.Most!.Value;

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
            new(store.Load(), store.MeasuredEyes.Load(), modelVersion is { } version ? store.Found.Load(version) : new Dictionary<string, KeptFindings>(),
                modelVersion is { } ofTheModel ? store.FoundEyes.Load(ofTheModel) : new Dictionary<string, FoundEyeArea>());
    }
}
