using System.Globalization;
using FDR.Tools.Library;
using FDR.Web.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SixLabors.ImageSharp;

namespace FDR.Tuning.Pages
{
    // The questions about the photos to check the AI model with. What the model finds is only shown once all of a photo's are answered.
    public class QuestionsModel : PageModel
    {
        public const int PhotosOnAPage = 60;

        private readonly WorkFolder workFolder;
        private readonly LibrarySource library;
        private readonly ModelSource model;
        private readonly CheckingLooker looker;
        private Samples samples = Samples.None;

        public QuestionsModel(WorkFolder workFolder, LibrarySource library, ModelSource model, CheckingLooker looker)
        {
            this.workFolder = workFolder;
            this.library = library;
            this.model = model;
            this.looker = looker;
        }

        // The ones with all their answers, or the ones without
        [BindProperty(SupportsGet = true)]
        public bool Answered { get; set; }

        // Only the ones behind a number of the page Results: this result of this part. The kind is a line's code, null for all animals, and a total has all
        // photos of the lines below it too.
        [BindProperty(SupportsGet = true)]
        public ResultPart? Part { get; set; }

        [BindProperty(SupportsGet = true)]
        public FoundResult? Result { get; set; }

        [BindProperty(SupportsGet = true)]
        public string? Kind { get; set; }

        [BindProperty(SupportsGet = true)]
        public bool Total { get; set; }

        // From 1
        [BindProperty(SupportsGet = true)]
        public int Number { get; set; } = 1;

        public string? Error { get; private set; }

        public int CountAnswered { get; private set; }

        public int CountNotAnswered { get; private set; }

        // Which result the photos are of, as "Birds, head: wrong", null for all
        public string? ResultName { get; private set; }

        // On all pages
        public int CountShown { get; private set; }

        public IReadOnlyList<SamplePhoto> Photos { get; private set; } = [];

        public PageLinks Links => new("/Questions", Number, PageLinks.PagesOf(CountShown, PhotosOnAPage), number => new Dictionary<string, string?>()
        {
            [nameof(Answered)] = Answered && ResultName == null ? "true" : null,
            [nameof(Part)] = ResultName == null ? null : Part.ToString(),
            [nameof(Result)] = ResultName == null ? null : Result.ToString(),
            [nameof(Kind)] = ResultName == null ? null : Kind,
            [nameof(Total)] = ResultName != null && Total ? "true" : null,
            [nameof(Number)] = number > 1 ? number.ToString(CultureInfo.InvariantCulture) : null
        }.Where(part => part.Value != null).ToDictionary(part => part.Key, part => part.Value!));

        // The page with the ones after these. While they're being answered it's this one again, as the answered ones leave it.
        public string? NextAddress => Answered ? Url.Page("/Questions", Links.AddressOf(Number + 1)) : null;

        // After the ones on this page
        public int MoreOfThem => Math.Max(0, CountShown - Number * PhotosOnAPage);

        // Null without any
        public IEnumerable<CheckingAnswers?> AnswersOnThem => Photos.Select(photo => samples.Answers.GetValueOrDefault(photo.Id));

        public void OnGet()
        {
            try
            {
                // The samples get their photos' new names with it
                var photos = library.Load() ?? PhotoLibrary.None;
                var store = workFolder.Open();
                samples = store?.Load() ?? Samples.None;
                // By their identity, which comes from their picture, so the kinds and the days are mixed, and the ones answered so far are some of each
                var all = new CheckingSet(samples).Photos.OrderBy(photo => photo.Id, StringComparer.Ordinal).ToLookup(photo => samples.Answers.GetValueOrDefault(photo.Id)?.AreAllGiven == true);
                (CountAnswered, CountNotAnswered) = (all[true].Count(), all[false].Count());
                var shown = all[Answered];
                if (store != null && Part is { } part && Result is { } result)
                {
                    var results = new CheckingResults(samples, photos, store.Found.Load(model.InstalledVersion));
                    var ofResult = results.PhotosOf(Kind, Total, part, result).Select(photo => photo.Id).ToHashSet();
                    Answered = true;
                    ResultName = $"{results.NameOf(Kind, Total) ?? Kind}, {ResultsModel.NameOf(part)}: {result.GetDisplayName().ToLowerInvariant()}";
                    shown = all[true].Where(photo => ofResult.Contains(photo.Id));
                }
                CountShown = shown.Count();
                Number = Math.Clamp(Number, 1, Links.Pages);
                Photos = shown.Skip((Number - 1) * PhotosOnAPage).Take(PhotosOnAPage).ToList();
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                Error = ex.Message;
            }
        }

        // What the model finds in one photo, by its sample's copy, or why there's nothing
        public async Task<JsonResult> OnGetFindingsAsync(string sample)
        {
            try
            {
                var (store, photo) = Find(sample);
                return new JsonResult(await looker.Look(store, photo, HttpContext.RequestAborted));
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings() || ex is ImageFormatException)
            {
                return new JsonResult(new { error = ex.Message });
            }
        }

        // All of a photo so far
        public JsonResult OnPostAnswer([FromBody] SentAnswers? sent)
        {
            if (sent?.Sample == null) return ReloadThePage();
            return Answer(() =>
            {
                var (store, photo) = Find(sent.Sample);
                var answers = new CheckingAnswers(photo.Id, sent.Head, sent.Eye, sent.Sharpness, sent.HasOtherAnimals, sent.WithoutAnimal, SampleStore.Now) { OtherEye = sent.OtherEye, CantTellWhich = sent.CantTellWhich }.After(store.Load().Answers.GetValueOrDefault(photo.Id));
                if (!answers.AreWhole) return ReloadThePage();
                store.Add(answers);
                return new JsonResult(new { });
            });
        }

        // What was found beside the answers that are saved: null while some are missing, or if nothing was found
        public JsonResult OnPostCompare([FromBody] SentFindings? sent)
        {
            if (sent is not { Sample: not null, Findings: not null }) return ReloadThePage();
            return Answer(() =>
            {
                var (store, photo) = Find(sent.Sample);
                var samples = store.Load();
                return new JsonResult(new { comparison = samples.Answers.TryGetValue(photo.Id, out var answers) ? FoundComparison.Of(answers, sent.Findings, samples.Corrections.GetValueOrDefault(photo.Id)) : null });
            });
        }

        // The user's own word on the head, the eye or the other animals that were found. The part that isn't sent stays as it is.
        public JsonResult OnPostCorrect([FromBody] SentCorrection? sent)
        {
            if (sent is not { Sample: not null, Found: { Head: not null, Eyes: not null } } || sent.Head == null && sent.Eye == null && sent.Others == null
                || sent.Head is not (null or FoundResult.Right or FoundResult.Wrong or FoundResult.WrongAnimal) || sent.Eye is not (null or FoundResult.Right or FoundResult.Wrong)
                || sent.Others is not (null or FoundResult.Right or FoundResult.Wrong) || (sent.Others != null) != (sent.OtherBoxes is { Count: > 0 })) return ReloadThePage();
            return Answer(() =>
            {
                var (store, photo) = Find(sent.Sample);
                store.Add(new FoundCorrection(photo.Id, sent.Found, sent.Head, sent.Eye, SampleStore.Now) { Others = sent.Others, OtherBoxes = sent.OtherBoxes }.After(store.Load().Corrections.GetValueOrDefault(photo.Id)));
                return new JsonResult(new { });
            });
        }

        public sealed record SentAnswers(string? Sample, PartPlace? Head, PartPlace? Eye, SharpnessAnswer? Sharpness, bool? HasOtherAnimals, WithoutAnimalAnswer? WithoutAnimal, PartPlace? OtherEye = null, bool CantTellWhich = false);

        public sealed record SentFindings(string? Sample, PhotoFindings? Findings);

        public sealed record SentCorrection(string? Sample, FoundByModel? Found, FoundResult? Head, FoundResult? Eye, FoundResult? Others, IReadOnlyList<FoundBox>? OtherBoxes);

        // When to correct what the answers tell
        public static string HintOf(string part, FoundResult result) => (part, result) switch
        {
            ("head", FoundResult.Right) => "The middle of the circle is on the head. How large the circle is doesn't matter.",
            ("head", FoundResult.Wrong) => "The middle of the circle isn't on the animal's head",
            ("head", _) => "The circle is on another animal than the one the photo should be judged by, or on a reflection (W)",
            ("others", FoundResult.Right) => "At least one of the boxes is on a real other animal, also if others aren't, or if not each animal has a box",
            ("others", _) => "None of the boxes is on another animal, but on a reflection, a branch or something else",
            (_, FoundResult.Right) => "The edge of the eye, or the ring around it, is in the small square",
            _ => "The edge of the eye isn't in the small square"
        };

        private (SampleStore Store, SamplePhoto Photo) Find(string sample)
        {
            if (workFolder.Open() is not { } store || store.Load() is not { } samples || !samples.Checking.ContainsKey(sample) || samples.Photos.GetValueOrDefault(sample) is not { } photo || !samples.IsUsed(photo))
                throw new InvalidDataException("The model isn't checked with this photo any more: reload the page.");
            return (store, photo);
        }

        private static JsonResult ReloadThePage() => new(new { error = "reload the page." });

        private static JsonResult Answer(Func<JsonResult> answer)
        {
            try
            {
                return answer();
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                return new JsonResult(new { error = ex.Message });
            }
        }
    }
}
