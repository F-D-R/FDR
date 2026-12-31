using System.Globalization;
using FDR.Web.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FDR.Tuning.Pages
{
    // A list of eyes the user says something about, the ones still to do or the ones done
    public abstract class EyesModel : PageModel
    {
        public const int EyesOnAPage = 100;

        protected EyesModel(WorkFolder workFolder, string address)
        {
            WorkFolder = workFolder;
            Address = address;
        }

        protected WorkFolder WorkFolder { get; }

        // Of the page
        public string Address { get; }

        [BindProperty(SupportsGet = true)]
        public bool Done { get; set; }

        // From 1, of the ones done. The others have only the first page, as the ones done leave it.
        [BindProperty(SupportsGet = true)]
        public int Number { get; set; } = 1;

        public string? Error { get; private protected set; }

        public int CountDone { get; private set; }

        public int CountToDo { get; private set; }

        public IReadOnlyList<EyeToJudge> Eyes { get; private set; } = [];

        public PageLinks Links => new(Address, Number, Done ? PageLinks.PagesOf(CountDone, EyesOnAPage) : 1, number => new Dictionary<string, string?>()
        {
            [nameof(Done)] = Done ? "true" : null,
            [nameof(Number)] = number > 1 ? number.ToString(CultureInfo.InvariantCulture) : null
        }.Where(part => part.Value != null).ToDictionary(part => part.Key, part => part.Value!));

        // Of the eyes on the page
        public int FirstNumber => (Number - 1) * EyesOnAPage + 1;

        public bool AreThereMoreToDo => !Done && CountToDo > Eyes.Count;

        // What else the page tells of them
        private protected virtual void Read(Samples samples)
        {
        }

        private protected abstract IEnumerable<EyeToJudge> EyesOf(Samples samples);

        private protected abstract bool IsDone(EyeToJudge eye);

        public void OnGet()
        {
            try
            {
                var samples = WorkFolder.Open()?.Load() ?? Samples.None;
                Read(samples);
                var all = EyesOf(samples).ToLookup(IsDone);
                (CountDone, CountToDo) = (all[true].Count(), all[false].Count());
                Number = Math.Clamp(Number, 1, Links.Pages);
                Eyes = all[Done].Skip((Number - 1) * EyesOnAPage).Take(EyesOnAPage).ToList();
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                Error = ex.Message;
            }
        }

        private protected (SampleStore Store, EyeToJudge Eye) Find(string sample, int x, int y) =>
            WorkFolder.Open() is { } store && EyeToJudge.Of(store.Load(), sample) is { } eye && (eye.X, eye.Y) == (x, y) ? (store, eye) : throw new InvalidDataException("This eye isn't in the list any more: reload the page.");

        // What the user says about an eye: saved, or why it isn't
        private protected JsonResult Save(string sample, int x, int y, Action<SampleStore, EyeToJudge> save)
        {
            try
            {
                var (store, eye) = Find(sample, x, y);
                save(store, eye);
                return new JsonResult(new { });
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                return new JsonResult(new { error = ex.Message });
            }
        }

        private protected static JsonResult ReloadThePage() => new(new { error = "reload the page." });
    }
}
