using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FDR.Tools.Library
{
    // A file of a picture. Its size in pixels is upright, and the time it's missing since is in UTC. Its texts are its own ones, by
    // their fields, which replace the picture's.
    public sealed record PictureFile(PhotoFile File, int? Width, int? Height, DateTime? MissingSince, IReadOnlyDictionary<string, string> Texts);

    // A picture with all its files: the best one first, which is shown where a picture has only one, and the missing ones last
    public sealed record LibraryPictureFiles(string BaseName, IReadOnlyList<PictureFile> Files)
    {
        // The camera's clock
        public DateTime? Captured { get; init; }

        // The camera, the lens and the settings, as far as they're known
        public IReadOnlyList<string> ShootingInfo { get; init; } = [];

        // By their fields, without the empty ones
        public IReadOnlyDictionary<string, string> Texts { get; init; } = new Dictionary<string, string>();

        // The ones in use, which the texts are in
        public IReadOnlyList<LibraryLanguage> Languages { get; init; } = [];

        // The number of the library's roots
        public int Roots { get; init; }

        // Null if there's no library yet, or no picture with this base name in it
        public static LibraryPictureFiles? Read(string libraryPath, string baseName) => LibraryDatabase.Read(libraryPath, database =>
        {
            LibraryPictureFiles? found = null;
            database.InTransaction(() =>
            {
                if (database.Picture(baseName) is not { } picture) return;
                var roots = database.Roots().ToDictionary(root => root.ID, root => root.Path);
                var languages = database.Languages().Where(language => !language.IsDeleted).ToList();
                var fields = LibraryTexts.FieldsOf(languages);
                var files = LibraryContent.BestFirst(database.FilesOf(picture.ID)).OrderBy(file => file.MissingSince != null)
                    .Select(file => new PictureFile(PhotoFile.Of(file, roots[file.RootID]), file.Width, file.Height, file.MissingSince, database.TextsOf(file.ID, picture.ID, fields)!)).ToList();
                found = new LibraryPictureFiles(picture.ID, files)
                {
                    Captured = picture.Info.Captured, ShootingInfo = TextsOf(picture.Info), Texts = database.TextsOf(picture.ID, fields)!.Value.Texts, Languages = languages, Roots = roots.Count
                };
            }, true);
            return found;
        });

        private static IReadOnlyList<string> TextsOf(PhotoInfo info)
        {
            string?[] texts =
            [
                info.Camera, info.Lens,
                info.FocalLength is { } focalLength ? Text($"{focalLength:0.#} mm") : null,
                info.Aperture is { } aperture ? Text($"f/{aperture:0.#}") : null,
                info.ShutterSpeed is { } shutterSpeed ? ShutterSpeedOf(shutterSpeed) : null,
                info.Iso is { } iso ? Text($"ISO {iso}") : null,
                info.ExposureCompensation is { } compensation && Math.Round(compensation, 1) != 0 ? Text($"{compensation:+0.#;-0.#} EV") : null
            ];
            return texts.OfType<string>().ToList();
        }

        // As the cameras show it: a fraction up to 1/4 s, and longer ones in seconds
        private static string ShutterSpeedOf(double seconds) => seconds > 0 && seconds < 0.28 ? Text($"1/{1 / seconds:0} s") : Text($"{seconds:0.#} s");

        private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
    }
}
