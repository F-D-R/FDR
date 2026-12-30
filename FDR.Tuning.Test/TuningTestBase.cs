using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using FDR.Tools.Library;
using FDR.Tools.Library.Test;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using SixLabors.ImageSharp.PixelFormats;

namespace FDR.Tuning.Test
{
    // A temp folder for each test, with made-up configurations of its own
    public abstract class TuningTestBase
    {
        protected string tempFolderPath = "";

        protected string ConfigurationsFilePath => Path.Combine(tempFolderPath, ConfigService.FileName);

        // Both of the system's places in the test's own folder, so no test reaches the user's real files
        protected Platform TestPlatform => new(OperatingSystem.IsWindows(), Path.Combine(tempFolderPath, "ApplicationData"), Path.Combine(tempFolderPath, "LocalApplicationData"));

        protected ConfigService NewConfigService() => new(TestPlatform, tempFolderPath, ConfigurationsFilePath);

        [SetUp]
        public void MakeTheFolder()
        {
            tempFolderPath = Path.Combine(Path.GetTempPath(), "FDR.Tuning.Test_" + Guid.NewGuid());
            Directory.CreateDirectory(tempFolderPath);
        }

        [TearDown]
        public void DeleteTheFolder()
        {
            // Another program, e.g. the virus protection, can have a file open for a moment
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    Directory.Delete(tempFolderPath, true);
                    return;
                }
                catch (Exception exception) when (attempt < 100 && exception is (IOException or UnauthorizedAccessException) and not DirectoryNotFoundException)
                {
                    Thread.Sleep(50);
                }
            }
        }

        protected void WriteConfigurations(string json) => File.WriteAllText(ConfigurationsFilePath, json);

        protected JObject TheConfigurationsFile => JObject.Parse(File.ReadAllText(ConfigurationsFilePath));

        protected string NewFolder(params string[] names)
        {
            var path = Path.Combine([tempFolderPath, .. names]);
            Directory.CreateDirectory(path);
            return path;
        }

        // Configurations with these variables
        protected static AppConfig ConfigurationsWith(params (string Name, string? Value)[] variables)
        {
            var configurations = new AppConfig();
            foreach (var (name, value) in variables) configurations.Variables[name] = value;
            return configurations;
        }

        // An R5 Mark II's CR3, of a picture of its own colour, whose camera tracked an animal's eye
        protected FileInfo NewRaw(string folder, string name, byte red = 100)
        {
            var path = Path.Combine(NewFolder(folder), name);
            File.WriteAllBytes(path, RawOf(red));
            return new FileInfo(path);
        }

        protected static byte[] RawOf(byte red) => TestCanonAutofocus.Cr3(TestRaws.Jpeg(1200, 800, new Rgb24(red, 80, 60)), TestCanonAutofocus.MakerNote(),
            TestCanonAutofocus.TimedMetadata(TestCanonAutofocus.Animal, TestCanonAutofocus.Eye, 5000, 3000, 200, 200));

        protected string LibraryPath => NewConfigService().LibraryPath;

        private static string? KeywordsOf(PhotoGroup? group) => group switch { PhotoGroup.Animals => "bird, animal", PhotoGroup.People => "people", PhotoGroup.EverythingElse => "landscape", _ => null };

        // The photos of a folder below <library>/photos, in place of the ones the photo library had there. A JPG is beside its RAW, whatever its place says.
        // The keywords are of the photo's group.
        private protected void SaveToLibrary(string folder, params LibraryPhoto[] photos)
        {
            using var database = LibraryDatabase.Open(LibraryPath);
            database.InTransaction(() =>
            {
                var root = database.Roots().SingleOrDefault() ?? database.AddRoot("<library>/photos");
                foreach (var file in database.Files().Where(file => $"{file.Folder}/".StartsWith($"{folder}/", StringComparison.Ordinal)).ToList()) database.Delete(file);
                foreach (var photo in photos)
                {
                    var (width, height) = photo.Orientation >= 5 ? (photo.Height, photo.Width) : (photo.Width, photo.Height);
                    var picture = new LibraryPicture($"{folder} {photo.Name}")
                    {
                        Info = new PhotoInfo() { Captured = photo.Taken, Camera = photo.Camera, Lens = photo.Lens, Iso = photo.Iso, Aperture = photo.Aperture, ShutterSpeed = photo.Shutter, FocalLength = photo.FocalLength, Width = width, Height = height }
                    };
                    var end = photo.Name.LastIndexOf('/');
                    var file = new LibraryFile() { PictureID = picture.ID, RootID = root.ID, Folder = end < 0 ? folder : $"{folder}/{photo.Name[..end]}", Name = photo.Name[(end + 1)..], Width = width, Height = height, Orientation = photo.Orientation, Error = photo.Error };
                    database.Save(picture);
                    database.SaveText(picture.ID, LibraryTexts.FieldOf(LibraryProperty.Keywords, database.Languages()[0]), KeywordsOf(photo.Group));
                    database.Save(file);
                    if (photo.Jpg != null) database.Save(new LibraryFile() { PictureID = picture.ID, RootID = root.ID, Folder = folder, Name = Path.ChangeExtension(file.Name, ".jpg"), Width = width, Height = height });
                }
            });
        }

        // The library's list of keywords, with the English ones
        private protected void SaveKeywordList(params (string Code, string Text, string Keyword)[] lines)
        {
            using var database = LibraryDatabase.Open(LibraryPath);
            database.InTransaction(() => database.SaveKeywords(lines.Select(line => new KeywordLine(line.Code, null, line.Text, new Dictionary<string, string>() { ["en"] = line.Keyword })).ToList()));
        }

        protected static string Quoted(string text) => JsonConvert.ToString(text);
    }
}
