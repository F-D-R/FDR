using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using Newtonsoft.Json;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    // Where the JPGs and the RAWs are within a folder of photos (AppConfig.JpgFolder and RawFolder)
    [TestFixture]
    public class FolderSettingsTest
    {
        private const string ErrorStart = "The configurations file has an error";

        private static AppConfig Parse(string text) => AppConfig.Parse(text, "configurations.json", ErrorStart);

        // As before the settings
        [Test]
        public void AFileWithoutTheSettingsHasTheRawsInRawAndTheJpgsInTheFolderItself()
        {
            var configurations = Parse("""{ "FormatVersion": 2 }""");

            configurations.JpgFolder.Should().BeEmpty();
            configurations.RawFolder.Should().Be("RAW");
            new AppConfig().RawFolder.Should().Be("RAW");
        }

        // Empty is the folder itself, not the default; as any setting, in any letter case
        [TestCase("""{ "RawFolder": "" }""", "", "")]
        [TestCase("""{ "JpgFolder": null, "RawFolder": null }""", "", "")]
        [TestCase("""{ "JpgFolder": "JPG", "RawFolder": "" }""", "JPG", "")]
        [TestCase("""{ "jpgfolder": "Jpg", "rawfolder": "raw" }""", "Jpg", "raw")]
        public void TheSettingsAreReadAsWritten(string text, string jpgFolder, string rawFolder)
        {
            var configurations = Parse(text);

            configurations.JpgFolder.Should().Be(jpgFolder);
            configurations.RawFolder.Should().Be(rawFolder);
        }

        // An older program's Cleanup has the RAWs in RAW, in any letter case, and their JPGs in the folder above, whatever the
        // file says, so it has to refuse a file with any other; with the defaults it reads the file as before
        [TestCase("""{ "RawFolder": "" }""", 3)]
        [TestCase("""{ "JpgFolder": "JPG" }""", 3)]
        [TestCase("""{ "FormatVersion": 1, "RawFolder": "Raws" }""", 3)]
        [TestCase("""{ "FormatVersion": 2, "Variables": { "library": null }, "JpgFolder": "JPG" }""", 3)]
        [TestCase("""{ "JpgFolder": "", "RawFolder": "RAW" }""", null)]
        [TestCase("""{ "FormatVersion": 1, "rawfolder": "raw" }""", 1)]
        [TestCase("""{ "FormatVersion": 2, "Variables": { "library": null }, "RawFolder": "RAW" }""", 2)]
        public void AFileWithOtherFoldersIsRaisedToFormat3(string text, int? formatVersion)
        {
            var file = Newtonsoft.Json.Linq.JObject.Parse(text);

            AppConfig.RaiseFormatVersion(file);

            ((int?)file["FormatVersion"]).Should().Be(formatVersion);
        }

        [TestCase("RAW/2024")]
        [TestCase("RAW\\2024")]
        [TestCase("C:")]
        [TestCase("RAW*")]
        [TestCase("RAW?")]
        [TestCase("\"RAW\"")]
        [TestCase("<RAW>")]
        [TestCase("RAW|JPG")]
        [TestCase("RAW\t2024")]
        [TestCase(" RAW")]
        [TestCase("RAW ")]
        [TestCase("RAW.")]
        [TestCase(".")]
        [TestCase("..")]
        [TestCase(".RAW")]
        [TestCase("@eaDir")]
        [TestCase("#Recycle")]
        public void AFolderSettingIsOneFoldersNameThatTheCommandsGoInto(string name)
        {
            AppConfig.FolderNameErrorOf(nameof(AppConfig.RawFolder), name).Should().StartWith("The RAW folder ");

            System.Action load = () => Parse($$"""{ "JpgFolder": {{JsonConvert.ToString(name)}} }""");

            load.Should().Throw<InvalidDataException>().WithMessage($"{ErrorStart} in JpgFolder: The JPG folder *");
        }

        [TestCase("")]
        [TestCase("RAW")]
        [TestCase("raw files")]
        [TestCase("RAW.2024")]
        [TestCase("Árvíztűrő")]
        public void AFoldersNameIsTaken(string name)
        {
            AppConfig.FolderNameErrorOf(nameof(AppConfig.JpgFolder), name).Should().BeNull();

            Parse($$"""{ "JpgFolder": {{JsonConvert.ToString(name)}} }""").JpgFolder.Should().Be(name);
        }

        [Test]
        public void TheFolderSettingsHaveTheirNamesAndDefaults()
        {
            AppConfig.FolderSettings.Select(AppConfig.DisplayNameOf).Should().Equal("JPG folder", "RAW folder");
            AppConfig.FolderSettings.Select(AppConfig.DefaultOf).Should().Equal("", "RAW");

            System.Action other = () => AppConfig.FolderNameErrorOf(nameof(AppConfig.Variables), "RAW");

            other.Should().Throw<ArgumentException>();
        }

        // E.g. for a run with configurations edited on a page but not saved yet
        [Test]
        public void ACopyWithChangesHasTheFolders()
        {
            var copy = new AppConfig() { JpgFolder = "JPG", RawFolder = "" }.With([]);

            copy.JpgFolder.Should().Be("JPG");
            copy.RawFolder.Should().BeEmpty();
        }
    }
}
