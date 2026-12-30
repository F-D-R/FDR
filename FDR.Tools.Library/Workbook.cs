using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace FDR.Tools.Library
{
    internal enum WorkbookColumnType { Text, Number }

    internal sealed record WorkbookColumn(string Name, WorkbookColumnType Type, int Width);

    // An Excel workbook (.xlsx) of one sheet: a zip file of a few XML files
    internal static class Workbook
    {
        // Of an XML file. A small zip file can have one that would fill the memory.
        private const long MostCharacters = 50_000_000;

        private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private static readonly XNamespace Relations = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private static readonly XNamespace PackageRelations = "http://schemas.openxmlformats.org/package/2006/relationships";
        private static readonly XNamespace ContentTypes = "http://schemas.openxmlformats.org/package/2006/content-types";

        // The columns' names in bold in the first row, which stays on the screen. A text column is text for Excel too, also where
        // something is typed there later, or it would make a date of MAR1.
        public static byte[] ContentOf(string sheetName, IReadOnlyList<WorkbookColumn> columns, IEnumerable<IReadOnlyList<string>> rows)
        {
            const int text = 1, bold = 2;

            XElement CellOf(int row, int column, string value, bool isNumber, int style) => isNumber
                ? new XElement(Main + "c", new XAttribute("r", $"{LettersOf(column)}{row}"), new XElement(Main + "v", value))
                : new XElement(Main + "c", new XAttribute("r", $"{LettersOf(column)}{row}"), new XAttribute("s", style), new XAttribute("t", "inlineStr"),
                    new XElement(Main + "is", new XElement(Main + "t", string.Concat(value.Where(letter => !char.IsControl(letter))))));

            XElement RowOf(int number, IEnumerable<XElement> cells) => new(Main + "row", new XAttribute("r", number), cells);

            var lines = rows.Select((row, index) => RowOf(index + 2, row.Select((value, column) => (value, column)).Where(cell => cell.value.Length > 0)
                .Select(cell => CellOf(index + 2, cell.column, cell.value, columns[cell.column].Type == WorkbookColumnType.Number, text))));
            var sheet = new XElement(Main + "worksheet",
                new XElement(Main + "sheetViews", new XElement(Main + "sheetView", new XAttribute("workbookViewId", 0),
                    new XElement(Main + "pane", new XAttribute("ySplit", 1), new XAttribute("topLeftCell", "A2"), new XAttribute("activePane", "bottomLeft"), new XAttribute("state", "frozen")))),
                new XElement(Main + "cols", columns.Select((column, index) => new XElement(Main + "col", new XAttribute("min", index + 1), new XAttribute("max", index + 1),
                    new XAttribute("width", column.Width), new XAttribute("customWidth", 1), new XAttribute("style", column.Type == WorkbookColumnType.Text ? text : 0)))),
                new XElement(Main + "sheetData", lines.Prepend(RowOf(1, columns.Select((column, index) => CellOf(1, index, column.Name, false, bold))))),
                // No mark in the corner of a code such as 1
                new XElement(Main + "ignoredErrors", new XElement(Main + "ignoredError", new XAttribute("sqref", $"A1:{LettersOf(columns.Count - 1)}1048576"), new XAttribute("numberStoredAsText", 1))));

            var styles = new XElement(Main + "styleSheet",
                new XElement(Main + "fonts", new[] { false, true }.Select(isBold => new XElement(Main + "font", isBold ? new XElement(Main + "b") : null,
                    new XElement(Main + "sz", new XAttribute("val", 11)), new XElement(Main + "name", new XAttribute("val", "Calibri"))))),
                new XElement(Main + "fills", new[] { "none", "gray125" }.Select(pattern => new XElement(Main + "fill", new XElement(Main + "patternFill", new XAttribute("patternType", pattern))))),
                new XElement(Main + "borders", new XElement(Main + "border")),
                new XElement(Main + "cellStyleXfs", StyleOf(0, 0)),
                new XElement(Main + "cellXfs", StyleOf(0, 0), StyleOf(49, 0), StyleOf(49, 1)));

            var workbook = new XElement(Main + "workbook", new XAttribute(XNamespace.Xmlns + "r", Relations),
                new XElement(Main + "bookViews", new XElement(Main + "workbookView")),
                new XElement(Main + "sheets", new XElement(Main + "sheet", new XAttribute("name", sheetName), new XAttribute("sheetId", 1), new XAttribute(Relations + "id", "rId1"))));

            var types = new XElement(ContentTypes + "Types",
                new XElement(ContentTypes + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                new[] { ("/xl/workbook.xml", "sheet.main"), ("/xl/worksheets/sheet1.xml", "worksheet"), ("/xl/styles.xml", "styles") }.Select(part =>
                    new XElement(ContentTypes + "Override", new XAttribute("PartName", part.Item1), new XAttribute("ContentType", $"application/vnd.openxmlformats-officedocument.spreadsheetml.{part.Item2}+xml"))));

            using var content = new MemoryStream();
            using (var zip = new ZipArchive(content, ZipArchiveMode.Create, true))
            {
                void Add(string name, XElement root)
                {
                    using var stream = zip.CreateEntry(name).Open();
                    new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), root).Save(stream, SaveOptions.DisableFormatting);
                }
                Add("[Content_Types].xml", types);
                Add("_rels/.rels", RelationsOf(("officeDocument", "xl/workbook.xml")));
                Add("xl/workbook.xml", workbook);
                Add("xl/_rels/workbook.xml.rels", RelationsOf(("worksheet", "worksheets/sheet1.xml"), ("styles", "styles.xml")));
                Add("xl/styles.xml", styles);
                Add("xl/worksheets/sheet1.xml", sheet);
            }
            return content.ToArray();
        }

        // By the files in them: the zip file around them has the time it was made, and differs between Windows and Linux
        public static bool HaveTheSameContent(byte[] workbook, byte[] other)
        {
            static List<(string, long, uint)> PartsOf(byte[] content)
            {
                using var zip = new ZipArchive(new MemoryStream(content), ZipArchiveMode.Read);
                return zip.Entries.Select(entry => (entry.FullName, entry.Length, entry.Crc32)).ToList();
            }

            try
            {
                return PartsOf(workbook).SequenceEqual(PartsOf(other));
            }
            // One of them isn't a zip file
            catch (InvalidDataException)
            {
                return false;
            }
        }

        // The rows of its first sheet that have something in them, each with its cells by their columns, from 0. Any program may have
        // written it, so the sheet's file can have another name than above, and the XML's names can have other namespaces.
        public static IEnumerable<IReadOnlyDictionary<int, string>> Read(Stream content)
        {
            ZipArchive zip;
            try
            {
                zip = new ZipArchive(content, ZipArchiveMode.Read, true);
            }
            // The second is an uploaded file's, if it's shorter than the end of a zip file
            catch (Exception exception) when (exception is InvalidDataException or ArgumentOutOfRangeException)
            {
                throw NotAWorkbook(exception);
            }
            using (zip)
            {
                XElement? RootOf(string name)
                {
                    if (zip.GetEntry(name) is not { } entry) return null;
                    try
                    {
                        using var stream = entry.Open();
                        using var reader = XmlReader.Create(stream, new XmlReaderSettings { MaxCharactersInDocument = MostCharacters });
                        return XElement.Load(reader);
                    }
                    catch (Exception exception) when (exception is XmlException or InvalidDataException)
                    {
                        throw NotAWorkbook(exception);
                    }
                }

                var sheet = RootOf("xl/workbook.xml") is { } workbook ? In(workbook, "sheet").FirstOrDefault() : null;
                if (sheet == null) throw NotAWorkbook(null);
                var id = sheet.Attributes().FirstOrDefault(attribute => attribute.Name.LocalName == "id" && attribute.Name.Namespace != XNamespace.None)?.Value;
                var relation = RootOf("xl/_rels/workbook.xml.rels") is { } relations ? In(relations, "Relationship").FirstOrDefault(one => one.Attribute("Id")?.Value == id) : null;
                var target = relation?.Attribute("Target")?.Value ?? "";
                var data = RootOf(target.StartsWith('/') ? target[1..] : $"xl/{target}") ?? throw NotAWorkbook(null);
                var texts = RootOf("xl/sharedStrings.xml") is { } shared ? In(shared, "si").Select(TextIn).ToList() : [];
                return In(data, "row").Select(row => RowOf(row, texts)).Where(row => row.Count > 0).ToList();
            }
        }

        private static IReadOnlyDictionary<int, string> RowOf(XElement row, IReadOnlyList<string> texts)
        {
            var cells = new Dictionary<int, string>();
            var column = -1;
            foreach (var cell in In(row, "c"))
            {
                // Without its place it's beside the one before it
                column = cell.Attribute("r")?.Value is { } place ? ColumnOf(place) : column + 1;
                var value = In(cell, "v").FirstOrDefault()?.Value ?? "";
                var text = cell.Attribute("t")?.Value switch
                {
                    "s" => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number < texts.Count ? texts[number] : "",
                    "inlineStr" => TextIn(cell),
                    "b" => value == "1" ? "TRUE" : "FALSE",
                    "str" or "e" or "d" => value,
                    _ => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number.ToString(CultureInfo.InvariantCulture) : value
                };
                if (!string.IsNullOrWhiteSpace(text)) cells[column] = text;
            }
            return cells;
        }

        // A text can be in parts of different looks. The reading help of a Japanese one isn't a part of it.
        private static string TextIn(XElement element) => string.Concat(In(element, "t").Where(text => text.Parent!.Name.LocalName != "rPh").Select(text => text.Value));

        private static IEnumerable<XElement> In(XElement element, string name) => element.Descendants().Where(one => one.Name.LocalName == name);

        private static InvalidDataException NotAWorkbook(Exception? exception) => new("It isn't an Excel workbook (.xlsx), or it has a password.", exception);

        private static XElement StyleOf(int format, int font) => new(Main + "xf", new XAttribute("numFmtId", format), new XAttribute("fontId", font), new XAttribute("fillId", 0), new XAttribute("borderId", 0),
            new XAttribute("applyNumberFormat", 1), new XAttribute("applyFont", 1));

        private static XElement RelationsOf(params (string Type, string Target)[] targets) => new(PackageRelations + "Relationships", targets.Select((target, index) =>
            new XElement(PackageRelations + "Relationship", new XAttribute("Id", $"rId{index + 1}"), new XAttribute("Type", $"{Relations}/{target.Type}"), new XAttribute("Target", target.Target))));

        // A, B, ... Z, AA for 0, 1, ... 25, 26
        private static string LettersOf(int column) => column < 26 ? $"{(char)('A' + column)}" : LettersOf(column / 26 - 1) + LettersOf(column % 26);

        // From a place such as AA12
        private static int ColumnOf(string place) => place.TakeWhile(char.IsAsciiLetter).Aggregate(0, (column, letter) => column * 26 + char.ToUpperInvariant(letter) - 'A' + 1) - 1;
    }
}
