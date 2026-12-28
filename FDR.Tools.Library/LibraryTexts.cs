using System;
using System.Collections.Generic;
using System.Linq;

namespace FDR.Tools.Library
{
    // A picture with its texts by their fields, without the empty ones. The file is the best one that's there.
    public sealed record PictureWithTexts(string BaseName, DateTime? Captured, PhotoFile File, IReadOnlyDictionary<string, string> Texts)
    {
        // With the missing ones
        public int Files { get; init; }

        public int MissingFiles { get; init; }
    }

    // A text typed for a picture, null for an empty one, and what it was before
    public sealed record TextChange(string BaseName, string Field, string? Before, string? After)
    {
        // The number of its file that the text is for, null if it's the picture's
        public long? FileID { get; init; }
    }

    // A text that isn't in the library as it was before the change of it. Null if it's empty there.
    public sealed record TextConflict(string BaseName, string Field, string? Text)
    {
        public long? FileID { get; init; }

        // The picture isn't in the library anymore, or the file isn't one of its files
        public bool IsGone { get; init; }
    }

    // The texts the user gives the pictures, in the languages in use
    public sealed record LibraryTexts(IReadOnlyList<LibraryLanguage> Languages, IReadOnlyList<PictureWithTexts> Pictures)
    {
        public static IReadOnlyList<LibraryProperty> Properties { get; } = [LibraryProperty.Title, LibraryProperty.Description, LibraryProperty.Location, LibraryProperty.Keywords];

        // As the library names it: title_hu
        public static string FieldOf(LibraryProperty property, LibraryLanguage language)
        {
            ArgumentNullException.ThrowIfNull(language);
            return $"{property.ToString().ToLowerInvariant()}_{language.Code}";
        }

        internal static IReadOnlyList<string> FieldsOf(IEnumerable<LibraryLanguage> languages) => languages.SelectMany(language => Properties.Select(property => FieldOf(property, language))).ToList();

        // Of the pictures with these base names, in their order, without the ones that have no file anymore. Null if there's no
        // library yet.
        public static LibraryTexts? Read(string libraryPath, IEnumerable<string> baseNames)
        {
            ArgumentNullException.ThrowIfNull(baseNames);
            return LibraryDatabase.Read(libraryPath, database =>
            {
                var languages = new List<LibraryLanguage>();
                var pictures = new List<PictureWithTexts>();
                database.InTransaction(() =>
                {
                    languages.AddRange(database.Languages().Where(language => !language.IsDeleted));
                    var fields = FieldsOf(languages);
                    var roots = database.Roots().ToDictionary(root => root.ID, root => root.Path);
                    foreach (var baseName in baseNames)
                    {
                        if (database.TextsOf(baseName, fields) is not { } found) continue;
                        var files = database.FilesOf(baseName);
                        var there = files.Where(file => file.MissingSince == null).ToList();
                        if (there.Count == 0) continue;
                        var best = LibraryContent.BestFirst(there).First();
                        pictures.Add(new PictureWithTexts(baseName, found.Captured, PhotoFile.Of(best, roots[best.RootID]), found.Texts) { Files = files.Count, MissingFiles = files.Count - there.Count });
                    }
                }, true);
                return new LibraryTexts(languages, pictures);
            });
        }
    }
}
