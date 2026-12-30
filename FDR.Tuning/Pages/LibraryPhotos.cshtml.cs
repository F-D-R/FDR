using System.Globalization;
using FDR.Tools.Library;
using FDR.Web.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SixLabors.ImageSharp;

namespace FDR.Tuning.Pages
{
    // The library's photos with what the camera focused on and what the AI model finds there, and the user's feedback on it
    public class LibraryPhotosModel : PageModel
    {
        public const int PhotosOnAPage = 60;

        private readonly ConfigService configService;
        private readonly LibraryCache library;
        private readonly ModelSource model;
        private readonly WorkFolder workFolder;
        private readonly LibrarySource photoLibrary;
        private readonly SampleTaker taker;
        private IReadOnlyDictionary<string, PhotoFeedback> feedback = new Dictionary<string, PhotoFeedback>();
        private IReadOnlySet<string> forChecking = new HashSet<string>();
        private JpgAndRawFolders? folders;
        private int roots;

        public LibraryPhotosModel(ConfigService configService, LibraryCache library, ModelSource model, WorkFolder workFolder, LibrarySource photoLibrary, SampleTaker taker)
        {
            this.configService = configService;
            this.library = library;
            this.model = model;
            this.workFolder = workFolder;
            this.photoLibrary = photoLibrary;
            this.taker = taker;
        }

        // Random if none is chosen, as the photos next to each other are mostly alike
        [BindProperty(SupportsGet = true)]
        public PictureOrder Order { get; set; } = PictureOrder.Random;

        // In the page's address, so the order is the same on every page
        [BindProperty(SupportsGet = true)]
        public int? RandomNumber { get; set; }

        // Only the ones with the user's feedback
        [BindProperty(SupportsGet = true)]
        public bool WithFeedback { get; set; }

        // From 1
        [BindProperty(SupportsGet = true)]
        public int Number { get; set; } = 1;

        public string? Error { get; private set; }

        // Null if feedback can be given
        public string? WhyNoFeedback { get; private set; }

        // The photos to check the model with aren't here
        public int LeftOut => forChecking.Count;

        // Null while the library has nothing to look at
        public LibraryFilters? Filters { get; private set; }

        // The ones the filters find
        public int Found { get; private set; }

        public int FoundWithFeedback { get; private set; }

        public IReadOnlyList<PhotoToLookAt> Photos { get; private set; } = [];

        public PageLinks Links => new("/LibraryPhotos", Number, PageLinks.PagesOf(Found, PhotosOnAPage), AddressOf);

        public IActionResult OnGet()
        {
            try
            {
                if (LoadWithFilters() is not { } pictures) return Page();
                if (Order == PictureOrder.Random && RandomNumber == null) return RedirectToPage(Filters!.With(nameof(RandomNumber), Random.Shared.Next(1_000_000).ToString(CultureInfo.InvariantCulture)));
                var found = pictures.Find(Filters!.Filter, Order, RandomNumber ?? 0);
                FoundWithFeedback = found.Count(picture => feedback.ContainsKey(picture.ID));
                if (WithFeedback) found = found.Where(picture => feedback.ContainsKey(picture.ID)).ToList();
                Found = found.Count;
                Number = Math.Clamp(Number, 1, PageLinks.PagesOf(Found, PhotosOnAPage));
                Photos = PhotosToLookAt.Read(configService.LibraryPath, found.Skip((Number - 1) * PhotosOnAPage).Take(PhotosOnAPage).Select(picture => picture.ID).ToList());
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                Error = ex.Message;
            }
            return Page();
        }

        // The lists of "More filters", when they're opened
        public IActionResult OnGetChoices()
        {
            try
            {
                if (LoadWithFilters() is not { } pictures) return NotFound();
                Filters!.Choices = pictures.ChoicesOf(Filters.Filter);
                return Partial("_LibraryChoices", Filters);
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                return StatusCode(StatusCodes.Status500InternalServerError);
            }
        }

        // Of one photo, or why there's nothing
        public async Task<JsonResult> OnGetFindingsAsync(long id, string name)
        {
            try
            {
                var photo = Tools.Library.LibraryPhoto.Find(configService.LibraryPath, configService.Current, id, name);
                return new JsonResult(await model.Look(session => PhotoFindings.Of(session, photo.Path), HttpContext.RequestAborted));
            }
            // The last one of a RAW whose picture is damaged
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings() || ex is ImageFormatException)
            {
                return new JsonResult(new { error = ex.Message });
            }
        }

        // On what was found in a photo of the library, or taken back. The photo becomes a sample with it.
        public async Task<JsonResult> OnPostFeedbackAsync([FromBody] Sent? sent)
        {
            if (sent?.Name == null || sent.Found?.Head == null || sent.Found.Eyes == null) return new JsonResult(new { error = "Reload the page." });
            var feedback = new PhotoFeedback("", sent.Head, sent.Eye, sent.HasOtherAnimals, sent.WithoutAnimal, sent.Found, SampleStore.Now);
            if (!feedback.IsWhole) return new JsonResult(new { error = "Reload the page." });
            try
            {
                var photo = Tools.Library.LibraryPhoto.Find(configService.LibraryPath, configService.Current, sent.ID, sent.Name);
                var sample = await taker.Take(photo.Path);
                if (workFolder.Open()!.Load().Checking.ContainsKey(sample)) return new JsonResult(new { error = "The model is checked with this photo now: reload the page." });
                workFolder.Open()!.Add(feedback with { Sample = sample });
                return new JsonResult(new { });
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings() || ex is ImageFormatException or MetadataExtractor.ImageProcessingException)
            {
                return new JsonResult(new { error = ex.Message });
            }
        }

        // As the page sends it. The photo is the library's file.
        public sealed record Sent(long ID, string? Name, PartFeedback? Head, PartFeedback? Eye, bool? HasOtherAnimals, WithoutAnimalAnswer? WithoutAnimal, FoundByModel? Found);

        // The ones on the "head" or the "eye" alone
        public static IEnumerable<PartAnswer> AnswersOn(string part) => Enum.GetValues<PartAnswer>().Where(answer => answer != PartAnswer.WrongAnimal && (part == "eye" || answer != PartAnswer.NotSure));

        // When to choose one of them
        public static string HintOf(string part, PartAnswer answer) => (part, answer) switch
        {
            ("head", PartAnswer.Right) => "The middle of the circle is on the head. How large the circle is doesn't matter.",
            ("head", PartAnswer.Wrong) => "The middle of the circle isn't on the animal's head. If you can tell where the head is, click its middle then, without the beak.",
            ("eye", PartAnswer.Right) => "The edge of the eye, or the ring around it, is in the small square",
            ("eye", PartAnswer.Wrong) => "The edge of the eye isn't in the small square. If you can tell where the eye is, click its middle then.",
            ("eye", PartAnswer.NotVisible) => "The eye is hidden, for example because the head is turned away",
            ("eye", PartAnswer.NotSure) => "The eye should be there, but you can't tell whether its edge is in the small square, for example in a silhouette (S)",
            _ => $"The {part} can't be seen in the photo"
        };

        // Null without any
        public IEnumerable<PhotoFeedback?> FeedbackOnThem => Photos.Select(photo => feedback.GetValueOrDefault(photo.Name));

        // In the same order
        public Dictionary<string, string> WithFeedbackOrAll()
        {
            var address = AddressOf(1);
            if (!address.Remove(nameof(WithFeedback))) address.Add(nameof(WithFeedback), "true");
            return address;
        }

        // Without the RAW folder
        public string FolderOf(PhotoToLookAt photo) => folders!.PhotoFolderOf(photo.Raw.Folder).TextAmong(roots);

        // In the same random order, while another filter makes a new one
        private Dictionary<string, string> AddressOf(int number)
        {
            var address = Filters!.With(nameof(Number), number > 1 ? number.ToString(CultureInfo.InvariantCulture) : null);
            if (RandomNumber is { } randomNumber) address[nameof(RandomNumber)] = randomNumber.ToString(CultureInfo.InvariantCulture);
            return address;
        }

        // The page works without them too
        private void LoadSamples()
        {
            try
            {
                if (workFolder.Open() is not { } store) WhyNoFeedback = "choose the work folder on the Settings page first.";
                // The library is only needed for these, and first, as the samples get their photos' new names with it
                else if (store.Load() is { } samples && (samples.Feedback.Count > 0 || samples.Checking.Count > 0) && photoLibrary.Load() is { } photos)
                {
                    samples = store.Load();
                    feedback = PhotosToLookAt.FeedbackOf(samples, photos);
                    forChecking = PhotosToLookAt.ForCheckingOf(samples, photos);
                }
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                WhyNoFeedback = ex.Message;
            }
        }

        // Null while there's nothing to look at. A library of an earlier version is refused first, as reading it would bring it up to date.
        private LibraryPictures? LoadWithFilters()
        {
            LibraryReader.CheckVersion(configService.LibraryPath);
            if (library.Load(configService.LibraryPath) is not { } all) return null;
            LoadSamples();
            var pictures = PhotosToLookAt.Among(all, forChecking);
            if (pictures.All.Count == 0) return null;
            folders = JpgAndRawFolders.Of(configService.Current);
            roots = pictures.Roots.Count;
            Filters = new LibraryFilters("/LibraryPhotos", Request.Query, pictures.Roots, nameof(Order), nameof(WithFeedback)) { HasMore = true };
            return pictures;
        }
    }
}
