using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using Microsoft.Data.Sqlite;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    [Platform("Win")]
    public class LibraryKeywordsTest : LibraryTestBase
    {
        private const string Reload = "The library was changed since this page was opened. Reload the page.";

        private static readonly LibraryLanguage English = new("en", "English"), Hungarian = new("hu", "magyar");

        private LibraryChanges changes = null!;

        public override void SetUp()
        {
            base.SetUp();
            changes = new LibraryChanges();
            changes.SaveLanguages(LibraryPath, [English], [English, Hungarian]);
        }

        // Of "AG|2|Birds|bird|madár", with what's left out empty
        private static KeywordLine LineOf(string text)
        {
            var parts = text.Split('|').Concat(Enumerable.Repeat("", 4)).ToArray();
            return new KeywordLine(parts[0], parts[1].Length == 0 ? null : int.Parse(parts[1]), parts[2],
                new[] { ("en", parts[3]), ("hu", parts[4]) }.Where(keyword => keyword.Item2.Length > 0).ToDictionary(keyword => keyword.Item1, keyword => keyword.Item2));
        }

        private static KeywordLine[] LinesOf(params string[] texts) => texts.Select(LineOf).ToArray();

        private IReadOnlyList<KeywordLine> Lines => LibraryKeywords.Read(LibraryPath)!.Lines;

        // Everything the user could have changed since the page was opened is as it was
        private void Save(params string[] texts) => changes.SaveKeywords(LibraryPath, Lines, LinesOf(texts));

        private object? Value(string query) => TestFastStone.Scalar(LibraryPath, query);

        [Test]
        public void ANewLibraryHasNone()
        {
            Lines.Should().BeEmpty();
            LibraryKeywords.Read(Path.Combine(tempFolderPath, "none.db")).Should().BeNull();
        }

        [Test]
        public void TheOnesWithAnOrderComeFirstOnTheirLevel()
        {
            Save("AMB||Bear", "P||Plant", "B|2|Building", "AM||Mammal", "A||Animal", "AB|7|Bird", "AF||Fish", "C|1|City", "D|2|Dam", "AÁ||Amphibian", "A9||Other", "AZ||Zebra");

            Lines.Select(line => line.Code).Should().Equal("C", "B", "D", "A", "AB", "A9", "AÁ", "AF", "AM", "AMB", "AZ", "P");
        }

        [Test]
        public void EachLineHasOnlyItsOwnLetterAndTheOneAboveIt()
        {
            Save("A|1|Animal|animal|állat", "AV||Vertebrate", "AVM||Mammal (Emlős)|mammal|emlős", "AW||Wildlife|wildlife");

            Lines.Should().Equal(LinesOf("A|1|Animal|animal|állat", "AV||Vertebrate", "AVM||Mammal (Emlős)|mammal|emlős", "AW||Wildlife|wildlife"));
            Value("select group_concat(one.letter || coalesce(above.letter, '-')) from (select * from keyword order by list_text) one left join keyword above on above.id = one.parent_id").Should().Be("A-,MV,VA,WA");
            Value("select count(*) from keyword where keyword_en is null and keyword_hu is null").Should().Be(1L);
        }

        // Horses are domestic animals and mammals, as bears are wild ones
        [Test]
        public void AWordAndALetterCanBeInSeveralPlaces()
        {
            Save("A||Animal|animal", "AM||Mammal|mammal", "D||Domestic|domestic", "DM||Mammal|mammal");

            Lines.Select(line => line.Code).Should().Equal("A", "AM", "D", "DM");
        }

        // Also on the first level, whose lines have none above them
        [TestCase("null")]
        [TestCase("(select id from keyword)")]
        public void TheLibraryRefusesALetterTwiceOnALevel(string parent)
        {
            Save("A||Animal");
            var line = $"insert into keyword (parent_id, letter, list_text) values ({parent}, 'B', 'Something')";
            TestFastStone.Execute(LibraryPath, line);

            FluentActions.Invoking(() => TestFastStone.Execute(LibraryPath, line)).Should().Throw<SqliteException>().WithMessage("*UNIQUE constraint failed*");
        }

        [Test]
        public void ASaveReplacesTheWholeList()
        {
            Save("A||Animal", "AM||Mammal", "AMB||Bear", "AMW||Wolf", "P||Plant");

            Save("P||Plant", "W||Wild", "WM||Mammal", "WMB||Bear");

            Lines.Should().Equal(LinesOf("P||Plant", "W||Wild", "WM||Mammal", "WMB||Bear"));
            Value("select count(*) from keyword").Should().Be(4L);
        }

        [Test]
        public void WhatsTypedIsTidied()
        {
            changes.SaveKeywords(LibraryPath, [], [new KeywordLine(" a ", null, " Animal ", new Dictionary<string, string>() { ["en"] = " wild animal ", ["hu"] = " " })]);

            Lines.Should().Equal(LineOf("A||Animal|wild animal"));
            Value("select count(*) from keyword where keyword_hu is null").Should().Be(1L);
        }

        [TestCase("A line has no code.", "A||Animal", " ||Mammal")]
        [TestCase("The code A- has something else than letters and digits.", "A||Animal", "A-||Mammal")]
        [TestCase("The code AM is there twice.", "A||Animal", "AM||Mammal", "am||Marten")]
        [TestCase("The line AM has no text in the list.", "A||Animal", "AM|||mammal")]
        [TestCase("The code AMB has no line above it, as there's no AM.", "AMB||Bear", "A||Animal")]
        [TestCase("The line A can have only one keyword in a language, so \"állat, élőlény\" can't have a comma.", "A||Animal|animal|állat, élőlény")]
        public void AListWithAMistakeIsntSaved(string message, params string[] texts)
        {
            Save("P||Plant");

            FluentActions.Invoking(() => Save(texts)).Should().Throw<InvalidDataException>().WithMessage(message);

            Lines.Should().Equal(LineOf("P||Plant"));
        }

        // The code gets into the names of the fields
        [Test]
        public void OnlyKnownLanguagesAreSaved()
        {
            FluentActions.Invoking(() => changes.SaveKeywords(LibraryPath, [], [new KeywordLine("A", null, "Animal", new Dictionary<string, string>() { ["de"] = "Tier" })])).Should().Throw<ArgumentException>().WithMessage("The library has no language de.");
            Lines.Should().BeEmpty();
        }

        [Test]
        public void TheKeywordsOfADeletedLanguageStay()
        {
            Save("A||Animal|animal|állat");
            changes.SaveLanguages(LibraryPath, [English, Hungarian], [English, Hungarian with { IsDeleted = true }]);

            var keywords = LibraryKeywords.Read(LibraryPath)!;
            keywords.Languages.Should().Equal(English);
            changes.SaveKeywords(LibraryPath, keywords.Lines, [.. keywords.Lines, LineOf("P||Plant|plant")]);

            Lines.Should().Equal(LinesOf("A||Animal|animal|állat", "P||Plant|plant"));
        }

        [TestCase("A||Animal|animal")]
        [TestCase("A||Animal|animal|jószág")]
        [TestCase("A||Beast|animal|állat")]
        [TestCase("A|1|Animal|animal|állat")]
        [TestCase("B||Animal|animal|állat")]
        public void AnothersChangeIsntOverwritten(string other)
        {
            Save("A||Animal|animal|állat");
            var loaded = Lines;
            Save(other);

            FluentActions.Invoking(() => changes.SaveKeywords(LibraryPath, loaded, LinesOf("P||Plant"))).Should().Throw<InvalidDataException>().WithMessage(Reload);

            Lines.Should().Equal(LineOf(other));
        }

        [Test]
        public void ASaveWithoutAChangeIsntCounted()
        {
            var count = 0;
            changes.Changed += () => count++;

            Save("A||Animal|animal", "AM||Mammal");
            Save("AM||Mammal", "a||Animal |animal");
            count.Should().Be(1);

            Save("A||Animal|animal");
            count.Should().Be(2);
        }
    }
}
