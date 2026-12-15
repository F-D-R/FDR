using FDR.Tools.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace FDR.Web.Pages
{
    public class RenameModel : ConfigPageModel<RenameConfig>
    {
        private readonly Runs Runs;

        public RenameModel(Runs runs, ConfigService configService) : base(configService)
        {
            Runs = runs;
        }

        [BindProperty]
        public RenameConfig RenameConfig { get; set; } = new RenameConfig();

        protected override RenameConfig Config { get => RenameConfig; set => RenameConfig = value; }

        public override string ConfigPropertyName => nameof(RenameConfig);

        protected override Dictionary<string, RenameConfig> ConfigsOf(AppConfig appConfig) => appConfig.RenameConfigs;

        public override string Section => nameof(AppConfig.RenameConfigs);

        public override string TypeName => "rename";

        [DisplayName("Simulate (nothing is renamed)")]
        [BindProperty]
        public bool Simulate { get; set; } = false;

        [DisplayName("Verbose output")]
        [BindProperty]
        public bool Verbose { get; set; } = false;

        [Required(ErrorMessage = "Folder is empty!")]
        [PageRemote(AdditionalFields = "__RequestVerificationToken", HttpMethod = "POST", PageHandler = "ValidateFolder", ErrorMessage = "Folder doesn't exist!")]
        [BindProperty]
        public string? Folder { get; set; }

        public void OnGet()
        {
            Console.WriteLine("RenameModel.OnGet...");
            RenameConfig = LoadSelected(Request.Query["config"]);
        }

        public JsonResult OnPostValidateFolder()
        {
            var folder = new DirectoryInfo(Folder!);
            return new JsonResult(folder.Exists);
        }

        // The pattern editor's example file, its name and its dates, which the example's tooltip tells too, and the run it's the
        // first file of, for the digits {counter:auto} gets in a run: 100 files give three, 001
        public static readonly string ExampleFilePath = Path.Combine(Path.GetTempPath(), "rename_example.jpg");
        public static readonly DateTime ExampleDate = new DateTime(2001, 2, 3, 4, 5, 6, 780);
        public const int ExampleFileCount = 100;

        private FileInfo CreateTmpJpgFile()
        {
            var path = ExampleFilePath;
            var date = ExampleDate;
            using (var image = new Image<Argb32>(8, 8))
            {
                const string EXIF_DATE_FORMAT = "yyyy:MM:dd HH:mm:ss";
                // ImageSharp 4 doesn't accept an empty profile, so it's filled before it's assigned
                var exifProfile = new ExifProfile();
                exifProfile.SetValue(ExifTag.DateTime, date.ToString(EXIF_DATE_FORMAT));
                exifProfile.SetValue(ExifTag.DateTimeOriginal, date.ToString(EXIF_DATE_FORMAT));
                exifProfile.SetValue(ExifTag.DateTimeDigitized, date.ToString(EXIF_DATE_FORMAT));
                // The fraction of the second in hundredths, as a Canon writes it
                exifProfile.SetValue(ExifTag.SubsecTimeOriginal, date.ToString("ff"));
                image.Metadata.ExifProfile = exifProfile;
                image.SaveAsJpeg(path);
                System.IO.File.SetCreationTime(path, date);
                System.IO.File.SetLastWriteTime(path, date);
            }
            return new FileInfo(path);
        }

        // The example is worked out on a temporary file of a fixed name (the pattern needs a real file for its dates), so one
        // example at a time: otherwise a request could delete the file while another one still uses it
        private static readonly object exampleLock = new();

        // The example name for the pattern editor (of the Rename and the Resize page); a pattern that doesn't fit the example
        // file's name, e.g. {name:5,10} on a shorter name, gets a message instead of an error page
        public IActionResult OnGetCalculateExample(string? pattern)
        {
            Console.WriteLine($"RenameModel.OnGetCalculateExample... {pattern}");

            lock (exampleLock)
            {
                FileInfo? file = null;
                try
                {
                    file = CreateTmpJpgFile();
                    return Content(Rename.EvaluateFileNamePattern(Rename.WithCounterDigits(pattern ?? "", ExampleFileCount)!, file, 1));
                }
                catch (Exception ex)
                {
                    return Content($"The pattern doesn't fit the example: {ex.Message}");
                }
                finally
                {
                    if (file != null && file.Exists) file.Delete();
                }
            }
        }

        public IActionResult OnPost()
        {
            Console.WriteLine("RenameModel.OnPost...");
            AppConfig = this.LoadSettings(ConfigService);

            if (!this.FormIsValid())
            {
                Console.WriteLine("RenameModel.OnPost ModelState is NOT valid!!!");
                return Page();
            }

            try { RenameConfig.Validate(); }
            catch (Exception ex)
            {
                ModelState.AddModelError("RenameConfig", ex.Message ?? "Invalid rename configuration!");
                return Page();
            }

            var folder = new DirectoryInfo(Folder!);
            if (!folder.Exists)
            {
                ModelState.AddModelError("Folder", "Folder doesn't exist!");
                return Page();
            }

            Console.WriteLine("RenameModel.OnPost ModelState is valid...");

            Console.WriteLine("");
            Console.WriteLine($"Selected config: {ConfigKey}");
            Console.WriteLine($"File filter: {RenameConfig.FileFilter}");
            Console.WriteLine($"Filename pattern: {RenameConfig.FilenamePattern}");
            Console.WriteLine($"Filename case: {RenameConfig.FilenameCase}");
            Console.WriteLine($"Extension case: {RenameConfig.ExtensionCase}");
            Console.WriteLine($"Additional files: {RenameConfig.AdditionalFiles}");
            Console.WriteLine($"Recursive: {RenameConfig.Recursive}");
            Console.WriteLine($"Stop on error: {RenameConfig.StopOnError}");
            Console.WriteLine($"Folder: {Folder}");
            Console.WriteLine($"Simulate: {Simulate}");
            Console.WriteLine($"Verbose output: {Verbose}");

            var config = RenameConfig;
            var simulate = Simulate;
            return this.StartRun(Runs, Operation.Rename, new[] { folder.FullName }, Verbose, (reporter, token) => new Rename(reporter).RenameFilesInFolder(folder, config, null, simulate, token));
        }
    }
}
