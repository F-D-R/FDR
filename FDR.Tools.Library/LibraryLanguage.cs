using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FDR.Tools.Library
{
    // One of the texts of a picture, in one language
    internal readonly record struct PictureText(LibraryProperty Property, LibraryLanguage Language, string Value);

    // A language of the photo library's texts, with its standard code of two letters. The name is in the language itself, as a website
    // shows it, e.g. "magyar" for "hu".
    public sealed record LibraryLanguage(string Code, string Name, bool IsDeleted = false)
    {
        // Every language there is, by their English names
        public static IReadOnlyList<LibraryLanguage> All { get; } = CultureInfo.GetCultures(CultureTypes.NeutralCultures).Where(culture => culture.Name.Length == 2)
            .OrderBy(culture => culture.EnglishName, StringComparer.Ordinal).Select(culture => new LibraryLanguage(culture.Name, culture.NativeName)).ToList();

        // As the program names it
        public string EnglishName => CultureInfo.GetCultureInfo(Code).EnglishName;

        // The library's, in their order, the deleted ones too. Null if there's no library yet.
        public static IReadOnlyList<LibraryLanguage>? Read(string libraryPath) => LibraryDatabase.Read(libraryPath, database => database.Languages());
    }
}
