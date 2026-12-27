using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    [Platform("Win")]
    public class LibraryLanguageTest : LibraryTestBase
    {
        private static readonly LibraryLanguage English = new("en", "English"), Hungarian = new("hu", "magyar"), German = new("de", "Deutsch");

        private LibraryChanges changes = null!;

        public override void SetUp()
        {
            base.SetUp();
            changes = new LibraryChanges();
        }

        private LibraryLanguage[] Languages => LibraryLanguage.Read(LibraryPath)!.ToArray();

        // Everything the user could have changed since the page was opened is as it was
        private void Save(params LibraryLanguage[] languages) => changes.SaveLanguages(LibraryPath, Languages, languages);

        private object? Value(string query) => TestFastStone.Scalar(LibraryPath, query);

        private string? FieldsOf(string table) => Value($"select group_concat(name, ' ') from pragma_table_info('{table}') where name like '%\\_hu' escape '\\' or name like '%\\_de' escape '\\'") as string;

        [Test]
        public void EachIsNamedInItselfAndInEnglish()
        {
            LibraryLanguage.All.Where(language => language.Code is "hu" or "de" or "en" or "zh").Select(language => (language.Code, language.Name, language.EnglishName)).Should()
                .Equal(("zh", "中文", "Chinese"), ("en", "English", "English"), ("de", "Deutsch", "German"), ("hu", "magyar", "Hungarian"));
            LibraryLanguage.All.Select(language => language.Code).Should().OnlyHaveUniqueItems().And.OnlyContain(code => code.Length == 2);
            LibraryLanguage.All.Select(language => language.EnglishName).Should().BeInAscendingOrder(StringComparer.Ordinal);
        }

        [Test]
        public void ANewLibraryHasOnlyEnglish()
        {
            Languages.Should().Equal(English);
            LibraryLanguage.Read(Path.Combine(tempFolderPath, "none.db")).Should().BeNull();
            File.Exists(Path.Combine(tempFolderPath, "none.db")).Should().BeFalse();
        }

        [Test]
        public void ANewOneGetsFieldsForItsTexts()
        {
            Add("240517_001", "10:11:12.34", "240517_001.jpg");

            Save(Hungarian, English, German);

            Languages.Should().Equal(Hungarian, English, German);
            FieldsOf("picture").Should().Be("title_hu description_hu location_hu keywords_hu title_de description_de location_de keywords_de");
            FieldsOf("file").Should().Be(FieldsOf("picture"));
            Value("select group_concat(position) from (select position from language order by position)").Should().Be("1,2,3");
        }

        [Test]
        public void TheTextsStayWhenTheirLanguageIsDeletedAndRestored()
        {
            Add("240517_001", "10:11:12.34", "240517_001.jpg");
            Save(English, Hungarian);
            TestFastStone.Execute(LibraryPath, "update picture set title_hu = 'Gém'");

            Save(English, Hungarian with { IsDeleted = true });

            Languages.Should().Equal(English, Hungarian with { IsDeleted = true });
            Value("select title_hu from picture").Should().Be("Gém");
            Save(Hungarian, English);
            Languages.Should().Equal(Hungarian, English);
            Value("select title_hu from picture").Should().Be("Gém");
        }

        // The library's open database was asked for the texts before the language came
        [Test]
        public void TheTextsOfANewLanguageCountAtOnce()
        {
            Add("240517_001", "10:11:12.34", "240517_001.jpg");
            var picture = new LibraryPicture("240517_001");
            database.HasTexts(picture).Should().BeFalse();

            database.InTransaction(() => database.Save([English, Hungarian with { IsDeleted = true }]));
            TestFastStone.Execute(LibraryPath, "update picture set keywords_hu = 'gém'");

            database.HasTexts(picture).Should().BeTrue();
        }

        [Test]
        public void ANameCanBeChanged()
        {
            Save(English, Hungarian);

            Save(English, Hungarian with { Name = "  Magyar " });

            Languages.Should().Equal(English, Hungarian with { Name = "Magyar" });
        }

        [Test]
        public void ANameIsNeeded()
        {
            FluentActions.Invoking(() => Save(English, Hungarian with { Name = " " })).Should().Throw<InvalidDataException>().WithMessage("Hungarian has no name.");
            Languages.Should().Equal(English);
        }

        [Test]
        public void OneLanguageHasToStay()
        {
            FluentActions.Invoking(() => Save(English with { IsDeleted = true })).Should().Throw<InvalidDataException>().WithMessage("At least one language is needed.");
            Languages.Should().Equal(English);
        }

        // The code gets into the names of the fields
        [TestCase("en", "hu", "hu")]
        [TestCase("en", "xx")]
        [TestCase("en", "hu text; drop table root; --")]
        [TestCase("hu")]
        public void OnlyKnownOnesAreSavedEachOnceAndNoneIsLeftOut(params string[] codes)
        {
            FluentActions.Invoking(() => Save(codes.Select(code => new LibraryLanguage(code, "name")).ToArray())).Should().Throw<ArgumentException>().WithMessage("The languages can't be saved, as one is missing, is there twice, or isn't known.");
            Languages.Should().Equal(English);
        }

        [Test]
        public void AnothersChangeIsntOverwritten()
        {
            var loaded = Languages;
            Save(English, Hungarian);

            FluentActions.Invoking(() => changes.SaveLanguages(LibraryPath, loaded, [English, German])).Should().Throw<InvalidDataException>().WithMessage("The library was changed since this page was opened. Reload the page.");
            Languages.Should().Equal(English, Hungarian);
        }
    }
}
