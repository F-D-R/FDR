using System.Globalization;
using FDR.Tools.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FDR.Web.Pages.Library
{
    // A picture with all its files
    public class PictureModel : PageModel
    {
        private const double Megabyte = 1024 * 1024;

        // A file as the larger view shows it (_LargePhoto)
        public sealed record Row(string BaseName, string Time, string Folder, string? Photo);

        private readonly ConfigService configService;

        public PictureModel(ConfigService configService)
        {
            this.configService = configService;
        }

        // Its base name
        [BindProperty(SupportsGet = true)]
        public string? Name { get; set; }

        public string? Error { get; private set; }

        // Null if it isn't in the library
        public LibraryPictureFiles? Picture { get; private set; }

        public void OnGet()
        {
            if (string.IsNullOrEmpty(Name)) return;
            try
            {
                Picture = LibraryPictureFiles.Read(configService.LibraryPath, Name);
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

        // By the numbers of the page's lines
        public IReadOnlyList<Row> Rows => Picture!.Files.Select(file => new Row(file.File.Name, SizesOf(file), FolderOf(file), AddressOf(file.File, false))).ToList();
    }
}
