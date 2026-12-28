using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace FDR.Tools.Library
{
    // A line as a file has it, so it can have mistakes. What the file has no column for is null, or isn't among the keywords.
    public sealed record KeywordRow(string Code, string? Position, string? ListText, IReadOnlyDictionary<string, string> Keywords);

    // The lines of a file, and the names of the columns that were left out
    public sealed record KeywordRows(IReadOnlyList<KeywordRow> Rows, IReadOnlyList<string> LeftOut);

    // The list of the keywords in an Excel workbook, to change it there or to give it to others: a row for each line, under the
    // names of the columns
    public static class KeywordsWorkbook
    {
        public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
        public const string FileName = "keywords.xlsx";
        // The page would be too slow with more
        public const int MostRows = 5000;

        private const string Code = "Code", Order = "Order", ListText = "Text in the list";

        private static string NameOf(LibraryLanguage language) => $"Keyword ({language.EnglishName})";

        public static byte[] ContentOf(LibraryKeywords keywords)
        {
            WorkbookColumn[] columns = [new(Code, WorkbookColumnType.Text, 14), new(Order, WorkbookColumnType.Number, 8), new(ListText, WorkbookColumnType.Text, 32),
                .. keywords.Languages.Select(language => new WorkbookColumn(NameOf(language), WorkbookColumnType.Text, 24))];
            return Workbook.ContentOf("Keywords", columns, keywords.Lines.Select(line => (IReadOnlyList<string>)[line.Code, line.Position?.ToString(CultureInfo.InvariantCulture) ?? "", line.ListText,
                .. keywords.Languages.Select(language => line.Keywords.GetValueOrDefault(language.Code, ""))]));
        }

        public static KeywordRows Read(Stream content, IReadOnlyList<LibraryLanguage> languages)
        {
            var rows = Workbook.Read(content).Select(row => row.ToDictionary(cell => cell.Key, cell => string.Join(' ', cell.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))).ToList();
            var names = rows.FirstOrDefault() ?? [];
            int? ColumnOf(string name) => names.Where(cell => string.Equals(cell.Value, name, StringComparison.OrdinalIgnoreCase)).Select(cell => (int?)cell.Key).Min();
            if (ColumnOf(Code) is not { } codes) throw new InvalidDataException($"Its first row has no \"{Code}\", so it isn't a list of keywords.");
            if (rows.Count - 1 > MostRows) throw new InvalidDataException($"It has more than {MostRows.ToString("N0", CultureInfo.InvariantCulture)} lines.");

            var orders = ColumnOf(Order);
            var texts = ColumnOf(ListText);
            var keywords = languages.Select(language => (language.Code, Column: ColumnOf(NameOf(language)))).Where(language => language.Column != null).ToList();
            var known = keywords.Select(language => language.Column).Append(codes).Append(orders).Append(texts).ToHashSet();
            string? In(Dictionary<int, string> row, int? column) => column is { } number ? row.GetValueOrDefault(number, "") : null;
            return new KeywordRows(
                rows.Skip(1).Where(row => row.Keys.Any(column => known.Contains(column)))
                    .Select(row => new KeywordRow(In(row, codes)!, In(row, orders), In(row, texts), keywords.ToDictionary(language => language.Code, language => In(row, language.Column)!))).ToList(),
                names.Where(cell => !known.Contains(cell.Key)).OrderBy(cell => cell.Key).Select(cell => cell.Value).ToList());
        }
    }
}
