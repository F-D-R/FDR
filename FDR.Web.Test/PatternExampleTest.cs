using System;
using System.IO;
using System.Net;
using System.Threading.Tasks;
using AwesomeAssertions;
using FDR.Web.Pages;
using NUnit.Framework;

namespace FDR.Web.Test
{
    // The example name under a filename pattern (the pattern editor of the Rename, Resize, Convert and Import pages), worked out
    // on a made-up photo in the system's temp folder: rename_example.jpg, taken on 2001-02-03 at 04:05:06.78, the first of 100
    // files. The library's tests have the pattern's rules; these check what the web answers.
    public class PatternExampleTest : WebTestBase
    {
        private async Task<string> ExampleOf(string pattern)
        {
            using var response = await client.GetAsync($"/Rename/CalculateExample?pattern={Uri.EscapeDataString(pattern)}");
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            return await response.Content.ReadAsStringAsync();
        }

        // Its file and EXIF dates are the date it was taken
        [TestCase("{name}", "rename_example")]
        [TestCase("{cdate:yyyyMMdd_HHmmss}", "20010203_040506")]
        [TestCase("{mdate:yyMMdd}", "010203")]
        [TestCase("{edate:yyyyMMddHHmmss}", "20010203040506")]
        [TestCase("{sdate:HHmmss}", "040506")]
        [TestCase("{edate:HHmmssff}", "04050678")]
        [TestCase("{edate:ssfff}", "06780")]
        [TestCase("{counter:3}", "001")]
        [TestCase("test_{name}_{counter:2}", "test_rename_example_01")]
        public async Task TheExampleIsThePatternsNameOfTheExamplePhoto(string pattern, string example)
        {
            (await ExampleOf(pattern)).Should().Be(example);
        }

        [Test]
        public async Task TheExamplesTooltipHasTheFractionOfTheSecond()
        {
            var page = await OpenPage("/Rename");

            page.QuerySelector("input[id$='FilenamePatternExample']")!.GetAttribute("title").Should().Contain("at date '2001-02-03T04:05:06.78'");
        }

        [Test]
        public async Task ThePhotosFolderIsTheTempFolder()
        {
            (await ExampleOf("{pfolder}")).Should().Be(new DirectoryInfo(Path.GetTempPath()).Name);
        }

        // As many digits as the run's count of files has, as a run of 100
        [TestCase("{counter:auto}", "001")]
        [TestCase("{COUNTER:Auto}", "001")]
        public async Task TheCounterIsNumberedAsInARunOfAHundred(string pattern, string example)
        {
            (await ExampleOf(pattern)).Should().Be(example);
        }

        // A message instead of an error page, e.g. a part of the name that starts after the example's name ends
        [TestCase("{name:20,4}")]
        [TestCase("{name}?")]
        public async Task APatternThatDoesntFitSaysSo(string pattern)
        {
            (await ExampleOf(pattern)).Should().StartWith("The pattern doesn't fit the example: ");
        }

        [TestCase("{name}")]
        [TestCase("{name:20,4}")]
        public async Task TheExamplePhotoIsDeletedAfter(string pattern)
        {
            await ExampleOf(pattern);

            File.Exists(RenameModel.ExampleFilePath).Should().BeFalse();
        }
    }
}
