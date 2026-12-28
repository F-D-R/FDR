using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    public class KeywordsWorkbookTest
    {
        private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main", Strict = "http://purl.oclc.org/ooxml/spreadsheetml/main";
        private const string Names = "<row><c t='inlineStr'><is><t>Code</t></is></c><c t='inlineStr'><is><t>Order</t></is></c><c t='inlineStr'><is><t>Text in the list</t></is></c></row>";

        private static readonly LibraryLanguage English = new("en", "English"), Hungarian = new("hu", "magyar"), German = new("de", "Deutsch");

        private static KeywordLine LineOf(string code, int? position, string text, string english = "", string hungarian = "") =>
            new(code, position, text, new[] { ("en", english), ("hu", hungarian) }.Where(keyword => keyword.Item2.Length > 0).ToDictionary(keyword => keyword.Item1, keyword => keyword.Item2));

        private static KeywordRows Read(byte[] content, params LibraryLanguage[] languages) => KeywordsWorkbook.Read(new MemoryStream(content), languages.Length == 0 ? [English, Hungarian] : languages);

        // "AM|2|Mammal|en:mammal", with "-" for a column that isn't there
        private static IEnumerable<string> TextsOf(KeywordRows rows) =>
            rows.Rows.Select(row => string.Join('|', new[] { row.Code, row.Position ?? "-", row.ListText ?? "-" }.Concat(row.Keywords.Select(keyword => $"{keyword.Key}:{keyword.Value}"))));

        // As another program could write it, with only what's needed to find the sheet
        private static byte[] WorkbookOf(string rows, string sharedStrings = "", string target = "worksheets/sheet1.xml", string file = "xl/worksheets/sheet1.xml", string main = Main, string sheets = "<sheet name='Any' sheetId='1' r:id='rId7'/>") => ZipOf(
            ("xl/workbook.xml", $"<workbook xmlns='{main}' xmlns:r='http://schemas.openxmlformats.org/officeDocument/2006/relationships'><sheets>{sheets}</sheets></workbook>"),
            ("xl/_rels/workbook.xml.rels", $"<Relationships xmlns='http://schemas.openxmlformats.org/package/2006/relationships'><Relationship Id='rId3' Target='styles.xml'/><Relationship Id='rId7' Target='{target}'/></Relationships>"),
            ("xl/sharedStrings.xml", $"<sst xmlns='{main}'>{sharedStrings}</sst>"),
            (file, $"<worksheet xmlns='{main}'><sheetData>{rows}</sheetData></worksheet>"));

        private static byte[] ZipOf(params (string Name, string Text)[] files)
        {
            using var content = new MemoryStream();
            using (var zip = new ZipArchive(content, ZipArchiveMode.Create, true))
                foreach (var (name, text) in files)
                {
                    using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                    writer.Write(text);
                }
            return content.ToArray();
        }

        private static string RowOf(params string[] cells) => $"<row>{string.Concat(cells.Select((cell, column) => cell.Length == 0 ? "" : $"<c r='{(char)('A' + column)}9' t='inlineStr'><is><t xml:space='preserve'>{cell}</t></is></c>"))}</row>";

        [Test]
        public void WhatsWrittenIsReadBack()
        {
            var keywords = new LibraryKeywords([English, Hungarian], [LineOf("A", 1, "Állat (Animal)", "animal", "állat"), LineOf("AŐ", null, "Őz <\"Roe\" & 'deer'>", "roe deer", "őz"),
                LineOf("MAR1", null, "A month for Excel"), LineOf("1E5", 12, "A number for Excel", "", "szám"), LineOf("01", null, "Not 1", "one")]);

            var read = Read(KeywordsWorkbook.ContentOf(keywords));

            TextsOf(read).Should().Equal("A|1|Állat (Animal)|en:animal|hu:állat", "AŐ||Őz <\"Roe\" & 'deer'>|en:roe deer|hu:őz", "MAR1||A month for Excel|en:|hu:", "1E5|12|A number for Excel|en:|hu:szám", "01||Not 1|en:one|hu:");
            read.LeftOut.Should().BeEmpty();
        }

        private static XElement RootOf(byte[] content, string name)
        {
            using var zip = new ZipArchive(new MemoryStream(content));
            using var stream = zip.GetEntry(name)!.Open();
            return XElement.Load(stream);
        }

        private static IEnumerable<string> PlacesOf(XElement element) => element.Descendants(XName.Get("c", Main)).Select(cell => cell.Attribute("r")!.Value);

        [Test]
        public void ExcelTakesTheCodesAsTextAndTheOrdersAsNumbers()
        {
            var content = KeywordsWorkbook.ContentOf(new LibraryKeywords([English], [LineOf("1", 3, "One", "one")]));
            var sheet = RootOf(content, "xl/worksheets/sheet1.xml");
            var formats = RootOf(content, "xl/styles.xml").Element(XName.Get("cellXfs", Main))!.Elements().Select(style => (int)style.Attribute("numFmtId")!).ToList();

            const int text = 49, general = 0;
            sheet.Descendants(XName.Get("col", Main)).Select(column => formats[(int)column.Attribute("style")!]).Should().Equal(text, general, text, text);
            sheet.Descendants(XName.Get("c", Main)).Where(cell => cell.Attribute("r")!.Value.EndsWith('2')).Select(cell => $"{cell.Attribute("r")!.Value} {cell.Attribute("t")?.Value}: {cell.Value}")
                .Should().Equal("A2 inlineStr: 1", "B2 : 3", "C2 inlineStr: One", "D2 inlineStr: one");
        }

        // Excel would call the file damaged otherwise
        [Test]
        public void OnlyTheFilledCellsAreWrittenEachInItsPlace()
        {
            var rows = RootOf(KeywordsWorkbook.ContentOf(new LibraryKeywords([English, Hungarian], [LineOf("A", null, "Animal", "", "állat"), LineOf("B", 1, "Building")])), "xl/worksheets/sheet1.xml").Descendants(XName.Get("row", Main));

            rows.Select(row => $"{row.Attribute("r")!.Value}: {string.Join(' ', PlacesOf(row))}").Should().Equal("1: A1 B1 C1 D1 E1", "2: A2 C2 E2", "3: A3 B3 C3");
        }

        [Test]
        public void ThereCanBeMoreColumnsThanLetters()
        {
            var languages = LibraryLanguage.All.Take(60).ToArray();
            var keywords = languages.ToDictionary(language => language.Code, language => $"in {language.Code}");
            var content = KeywordsWorkbook.ContentOf(new LibraryKeywords(languages, [new KeywordLine("A", null, "Animal", keywords)]));

            PlacesOf(RootOf(content, "xl/worksheets/sheet1.xml")).Where((_, column) => column is 25 or 26 or 51 or 52 or 62).Should().Equal("Z1", "AA1", "AZ1", "BA1", "BK1");
            Read(content, languages).Rows.Single().Keywords.Should().Equal(keywords);
            TextsOf(Read(WorkbookOf(Names.Replace("<c t='inlineStr'><is><t>Text", "<c r='BA1' t='inlineStr'><is><t>Text") + "<row><c r='A2'><v>7</v></c><c r='AZ2'><v>8</v></c><c r='BA2'><v>9</v></c></row>"))).Should().Equal("7||9");
        }

        [Test]
        public void ACharacterThatXmlCantHaveIsLeftOut()
        {
            TextsOf(Read(KeywordsWorkbook.ContentOf(new LibraryKeywords([], [LineOf("A", null, "Ani\u0001mal")])))).Should().Equal("A||Animal");
        }

        [TestCase(Main)]
        [TestCase(Strict)]
        public void AWorkbookSavedByExcelIsRead(string main)
        {
            var strings = "<si><t>Code</t></si><si><t>Order</t></si><si><t>Text in the list</t></si><si><t>AM</t></si><si><r><t>Mam</t></r><r><rPr><b/></rPr><t>mal</t></r><r><t xml:space='preserve'> </t></r><r><t>(Emlős)</t></r><rPh sb='0' eb='1'><t>no</t></rPh></si>";
            var rows = "<row r='1'><c r='A1' t='s'><v>0</v></c><c r='B1' t='s'><v>1</v></c><c r='C1' t='s'><v>2</v></c></row>"
                + "<row r='4'><c r='A4' t='s'><v>3</v></c><c r='B4'><v>2</v></c><c r='C4' t='s'><v>4</v></c></row>"
                + "<row r='5'><c r='A5'><v>12</v></c><c r='B5' s='1'/><c r='C5' t='str'><f>1&amp;2</f><v>a formula</v></c></row>"
                + "<row r='6'><c r='A6' t='b'><v>1</v></c><c r='B6'><v>1.5</v></c><c r='C6' t='e'><v>#N/A</v></c></row>"
                + "<row r='7'><c r='A7' t='str'><f>A1</f><v>1E5</v></c><c r='B7'><v>3.0</v></c><c r='C7' t='s'><v>99</v></c></row>";

            TextsOf(Read(WorkbookOf(rows, strings, "/xl/worksheets/other.xml", "xl/worksheets/other.xml", main))).Should().Equal("AM|2|Mammal (Emlős)", "12||a formula", "TRUE|1.5|#N/A", "1E5|3|");
        }

        [Test]
        public void ACellWithoutItsPlaceIsBesideTheOneBefore()
        {
            TextsOf(Read(WorkbookOf(Names + "<row><c><v>7</v></c><c r='C2'><v>8</v></c></row>"))).Should().Equal("7||8");
        }

        [Test]
        public void TheColumnsAreFoundByTheirNames()
        {
            var content = WorkbookOf(RowOf("keyword (hungarian)", "Note", "TEXT IN THE LIST", "Keyword (German)", " Code ") + RowOf("madár", "mine", "Bird", "Vogel", "AB"));

            var read = Read(content);
            TextsOf(read).Should().Equal("AB|-|Bird|hu:madár");
            read.LeftOut.Should().Equal("Note", "Keyword (German)");
            TextsOf(Read(content, German, English)).Should().Equal("AB|-|Bird|de:Vogel");
        }

        [Test]
        public void SpacesAndLineEndsInACellAreOneSpace()
        {
            TextsOf(Read(WorkbookOf(Names + RowOf(" AB ", " 3 ", " Birds \n\t of prey ")))).Should().Equal("AB|3|Birds of prey");
        }

        [Test]
        public void ARowWithoutAnythingOfALineIsSkipped()
        {
            TextsOf(Read(WorkbookOf("<row/>" + Names + RowOf("", " ") + RowOf("", "", "", "", "a note beside the list") + RowOf("", "", "No code") + "<row r='9'/>"))).Should().Equal("||No code");
        }

        [Test]
        public void TheFirstSheetIsRead()
        {
            TextsOf(Read(WorkbookOf(Names + RowOf("A"), sheets: "<sheet name='Birds' sheetId='4' r:id='rId7'/><sheet name='Others' sheetId='1' r:id='rId3'/>"))).Should().Equal("A||");
        }

        [Test]
        public void AFileThatIsntAWorkbookIsRefused()
        {
            var good = WorkbookOf(Names);
            byte[][] wrong = ["Code;Order"u8.ToArray(), [], good[..(good.Length / 2)], ZipOf(("word/document.xml", "<document/>")), WorkbookOf(Names + "<row>"), WorkbookOf(Names, target: "worksheets/gone.xml"), WorkbookOf(Names, sheets: ""),
                WorkbookOf(Names + $"<!--{new string(' ', 50_000_000)}-->"), WorkbookOf(Names, sharedStrings: "</sst>", main: Main)];

            foreach (var content in wrong) FluentActions.Invoking(() => Read(content)).Should().Throw<InvalidDataException>().WithMessage("It isn't an Excel workbook (.xlsx), or it has a password.");
        }

        [Test]
        public void AWorkbookOfSomethingElseIsRefused()
        {
            foreach (var rows in new[] { "", RowOf("Name", "Price") + RowOf("Code", "1") })
                FluentActions.Invoking(() => Read(WorkbookOf(rows))).Should().Throw<InvalidDataException>().WithMessage("Its first row has no \"Code\", so it isn't a list of keywords.");
        }

        [Test]
        public void TooManyLinesAreRefused()
        {
            string RowsOf(int count) => Names + string.Concat(Enumerable.Range(0, count).Select(_ => RowOf("A")));

            Read(WorkbookOf(RowsOf(KeywordsWorkbook.MostRows))).Rows.Should().HaveCount(5000);
            FluentActions.Invoking(() => Read(WorkbookOf(RowsOf(KeywordsWorkbook.MostRows + 1)))).Should().Throw<InvalidDataException>().WithMessage("It has more than 5,000 lines.");
        }
    }
}
