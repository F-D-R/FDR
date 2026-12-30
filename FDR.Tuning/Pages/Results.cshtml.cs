using System.Globalization;
using FDR.Tools.Library;
using FDR.Web.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FDR.Tuning.Pages
{
    // How often what the AI model finds is right, by the answers of the page Questions
    public class ResultsModel : PageModel
    {
        private readonly WorkFolder workFolder;
        private readonly LibrarySource library;
        private readonly ModelSource model;
        private readonly CheckingLooker looker;

        public ResultsModel(WorkFolder workFolder, LibrarySource library, ModelSource model, CheckingLooker looker)
        {
            this.workFolder = workFolder;
            this.library = library;
            this.model = model;
            this.looker = looker;
        }

        public string? Error { get; private set; }

        public int ModelVersion { get; private set; }

        public int Answered { get; private set; }

        public int NotAnswered { get; private set; }

        // The ones the model hasn't looked at yet, which the page's script asks for
        public int Missing { get; private set; }

        public int NothingFound { get; private set; }

        public int ChangedLater { get; private set; }

        public IReadOnlyList<KindResults> Kinds { get; private set; } = [];

        public void OnGet()
        {
            try
            {
                var photos = library.Load() ?? PhotoLibrary.None;
                if (workFolder.Open() is not { } store) return;
                var samples = store.Load();
                Answered = CheckingResults.AnsweredOf(samples).Count();
                NotAnswered = new CheckingSet(samples).Photos.Count - Answered;
                if (Answered == 0) return;
                ModelVersion = model.InstalledVersion;
                Missing = CheckingLooker.MissingOf(store, ModelVersion).Count;
                var results = new CheckingResults(samples, photos, store.Found.Load(ModelVersion));
                (NothingFound, ChangedLater) = (results.NothingFound, results.ChangedLater);
                Kinds = results.Kinds();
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
                var (looked, missing) = await looker.LookAtMore(HttpContext.RequestAborted);
                return new JsonResult(new { looked, missing });
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                return new JsonResult(new { error = ex.Message });
            }
        }

        public static string NameOf(ResultPart part) => part switch { ResultPart.Head => "head", ResultPart.Eye => "eye", _ => "other animals" };

        // The right ones first
        public static IEnumerable<(FoundResult Result, int Count)> CountsOf(PartResults part) => part.Counts.OrderBy(result => result.Key).Select(result => (result.Key, result.Value));

        public static string PercentOf(double percent) => percent.ToString("0", CultureInfo.InvariantCulture);
    }
}
