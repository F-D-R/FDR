using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FDR.Tools.Library
{
    // A line of the list the user chooses a picture's keywords from. Its code has a letter for each level, from the first one down to
    // its own: AGEM. The keywords it gives are by the codes of their languages, without the empty ones.
    public sealed record KeywordLine(string Code, int? Position, string ListText, IReadOnlyDictionary<string, string> Keywords)
    {
        public bool Equals(KeywordLine? other) => other != null && Code == other.Code && Position == other.Position && ListText == other.ListText
            && Keywords.Count == other.Keywords.Count && !Keywords.Except(other.Keywords).Any();

        public override int GetHashCode() => HashCode.Combine(Code, Position, ListText);
    }

    // The list with the languages in use. Its lines have the keywords of the deleted languages too, so they aren't lost with a save.
    public sealed record LibraryKeywords(IReadOnlyList<LibraryLanguage> Languages, IReadOnlyList<KeywordLine> Lines)
    {
        // As the library names it: keyword_hu
        internal static string FieldOf(LibraryLanguage language) => $"keyword_{language.Code}";

        // Null if there's no library yet
        public static LibraryKeywords? Read(string libraryPath) => LibraryDatabase.Read(libraryPath, database =>
        {
            LibraryKeywords? keywords = null;
            database.InTransaction(() => keywords = new LibraryKeywords(database.Languages().Where(language => !language.IsDeleted).ToList(), database.Keywords()), true);
            return keywords;
        });

        // Each line is followed by the ones below it. On a level the ones with an order come first, then the others by their letters.
        internal static IReadOnlyList<KeywordLine> InOrder(IEnumerable<KeywordLine> lines)
        {
            var levels = lines.ToLookup(line => line.Code[..^1]);
            IEnumerable<KeywordLine> Below(string code) => levels[code].OrderBy(line => line.Position == null).ThenBy(line => line.Position).ThenBy(line => line.Code, StringComparer.InvariantCulture)
                .SelectMany(line => Below(line.Code).Prepend(line));
            return Below("").ToList();
        }

        // As they're saved, if they can be: each code once, with a line for all but its last letter
        internal static IReadOnlyList<KeywordLine> Checked(IReadOnlyList<KeywordLine> lines, IReadOnlyList<LibraryLanguage> languages)
        {
            if (lines.SelectMany(line => line.Keywords.Keys).Except(languages.Select(language => language.Code)).FirstOrDefault() is { } unknown) throw new ArgumentException($"The library has no language {unknown}.");
            var trimmed = lines.Select(line => new KeywordLine((line.Code ?? "").Trim().ToUpperInvariant(), line.Position, (line.ListText ?? "").Trim(),
                line.Keywords.Where(keyword => !string.IsNullOrWhiteSpace(keyword.Value)).ToDictionary(keyword => keyword.Key, keyword => keyword.Value.Trim()))).ToList();
            var codes = new HashSet<string>();
            foreach (var line in trimmed)
            {
                if (line.Code.Length == 0) throw new InvalidDataException("A line has no code.");
                if (!line.Code.All(char.IsLetterOrDigit)) throw new InvalidDataException($"The code {line.Code} has something else than letters and digits.");
                if (!codes.Add(line.Code)) throw new InvalidDataException($"The code {line.Code} is there twice.");
                if (line.ListText.Length == 0) throw new InvalidDataException($"The line {line.Code} has no text in the list.");
                if (line.Keywords.Values.FirstOrDefault(keyword => keyword.Contains(',')) is { } several) throw new InvalidDataException($"The line {line.Code} can have only one keyword in a language, so \"{several}\" can't have a comma.");
            }
            if (codes.FirstOrDefault(code => code.Length > 1 && !codes.Contains(code[..^1])) is { } orphan) throw new InvalidDataException($"The code {orphan} has no line above it, as there's no {orphan[..^1]}.");
            return InOrder(trimmed);
        }
    }
}
