using System.Globalization;
using FDR.Tools.Library;
using FDR.Web.Shared;
using FDR.Web.Shared.Pages.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FDR.Web.Pages.Library
{
    // A picture with all its files, and the texts of each. The page Pictures saves them.
    public class PictureModel : PageModel
    {
        private const double Megabyte = 1024 * 1024;

        // The picture, or a file of it, as the page's script needs it. The photo is null if it can't be shown.
        public sealed record Row(string BaseName, long? FileID, string? Name, string Sizes, string Folder, string? Photo, IReadOnlyDictionary<string, string> Texts);

        private readonly ConfigService configService;

        public PictureModel(ConfigService configService)
        {
            this.configService = configService;
        }

        // Its base name
        [BindProperty(SupportsGet = true)]
        public string? Name { get; set; }

        public string? Error { get; private set; }

        // Nothing can be saved then
        public bool IsBeingUpdated { get; private set; }

        // Null if it isn't in the library
        public LibraryPictureFiles? Picture { get; private set; }

        public TextEditing Editing { get; private set; } = new([], []);

        public void OnGet()
        {
            if (string.IsNullOrEmpty(Name)) return;
            try
            {
                IsBeingUpdated = LibraryChanges.IsBeingUpdated(configService.LibraryPath);
                Picture = LibraryPictureFiles.Read(configService.LibraryPath, Name);
                if (Picture != null) Editing = new TextEditing(Picture.Languages, LibraryKeywords.Read(configService.LibraryPath)?.Lines ?? []);
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                Error = ex.Message;
            }
        }

        public string FolderOf(PictureFile file) => file.File.Folder.TextAmong(Picture!.Roots);

        // As far as they're known
        public string SizesOf(PictureFile file)
        {
            var pixels = file is { Width: { } width, Height: { } height } ? string.Create(CultureInfo.InvariantCulture, $"{width} × {height} pixels") : null;
            var bytes = file.File.Size is { } size ? string.Create(CultureInfo.InvariantCulture, $"{Math.Max(size / Megabyte, 0.1):0.0} MB") : null;
            return string.Join(", ", new[] { pixels, bytes }.OfType<string>());
        }

        // With its hundredths, if the camera wrote them
        public string TextOf(DateTime time) => time.ToString(time.Ticks % TimeSpan.TicksPerSecond > 0 ? "yyyy-MM-dd HH:mm:ss.ff" : "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

        // On this computer's clock
        public string TimeOf(DateTime utc) => utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

        public string DayOf(DateTime utc) => utc.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        public string? AddressOf(PhotoFile file, bool small) => PhotoModel.AddressOf(Url, file, small);

        // The picture first, then its files. The picture has the photo of its best file.
        public IReadOnlyList<Row> Rows =>
        [
            new(Picture!.BaseName, null, null, "", "", Picture.Files.Where(file => file.MissingSince == null).Select(file => AddressOf(file.File, false)).FirstOrDefault(), Picture.Texts),
            .. Picture.Files.Select(file => new Row(Picture.BaseName, file.File.ID, file.File.Name, SizesOf(file), FolderOf(file), file.MissingSince == null ? AddressOf(file.File, false) : null, file.Texts))
        ];
    }
}
