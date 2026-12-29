using FDR.Tools.Library;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FDR.Web.Shared.Pages.Library
{
    // The picture of a photo in the library, small or in its own size, or why it can't be shown, as a text
    public class PhotoModel : PageModel
    {
        // A page asks for all it shows at once, and each takes the memory of a photo
        private static readonly SemaphoreSlim SmallCopies = new(8);

        private readonly ConfigService configService;

        public PhotoModel(ConfigService configService)
        {
            this.configService = configService;
        }

        public static string? AddressOf(IUrlHelper url, PhotoFile file, bool small)
        {
            ArgumentNullException.ThrowIfNull(file);
            return url.Page("/Library/Photo", new { id = file.ID, name = file.Name, small = small ? "true" : null, version = file.Version });
        }

        // The version is the file's at the last update, which the browser keeps the picture for
        public async Task<IActionResult> OnGetAsync(long id, string name, bool small, string? version)
        {
            Response.Headers.CacheControl = "no-store";
            if (small) await SmallCopies.WaitAsync(HttpContext.RequestAborted);
            try
            {
                var photo = LibraryPhoto.Find(configService.LibraryPath, configService.Current, id, name);
                IActionResult picture = small ? File(photo.SmallCopy(), "image/jpeg") : File(photo.Open(), "image/jpeg");
                if (version == photo.Version) Response.Headers.CacheControl = "private, max-age=31536000, immutable";
                return picture;
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return Problem(StatusCodes.Status404NotFound, ex.Message);
            }
            catch (Exception ex) when (ex.IsOfTheLibraryOrTheSettings())
            {
                return Problem(StatusCodes.Status500InternalServerError, $"It can't be shown: {ex.Message}");
            }
            finally
            {
                if (small) SmallCopies.Release();
            }
        }

        private ContentResult Problem(int status, string text)
        {
            var result = Content(text);
            result.StatusCode = status;
            return result;
        }
    }
}
