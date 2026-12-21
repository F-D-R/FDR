using System;
using System.IO;
using System.Threading.Tasks;
using AngleSharp.Html.Dom;
using AwesomeAssertions;
using FDR.Tools.Library;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FDR.Web.Test
{
    // A web with an empty configurations file setting on a system without a place for the user's settings, e.g. a Linux
    // service without a home folder: it starts all the same, the pages say the setting has to name the file, and the Settings
    // page lets one be named. The guard takes that error, as there's no file at all.
    public class NoPlaceForTheUsersSettingsTest : WebTestBase
    {
        protected override Platform TestPlatform => new(OperatingSystem.IsWindows(), "", base.TestPlatform.LocalApplicationDataFolderPath);

        private string NoPlace => $"This system has no place for the user's settings, so ConfigurationsFile has to name the configurations file in {Path.Combine(tempFolderPath, ConfigService.SettingsFileName)}.";

        protected override string? NoConfigurationsFileError => NoPlace;

        protected override void WriteTestFiles() => WriteTheSettingsFile("");

        [TestCase("/Rename")]
        [TestCase("/Settings?tab=general")]
        public async Task ThePagesSayTheSettingHasToNameTheFile(string address)
        {
            var page = await OpenPage(address);

            ErrorsOf(page).Should().ContainSingle().Which.Should().Contain(NoPlace);
        }

        [Test]
        public async Task TheSettingsPageLetsAFileBeNamed()
        {
            var page = await OpenPage("/Settings?tab=general");
            using var response = await client.GetAsync("/Settings?handler=FilePlace&setting=");

            var field = (IHtmlInputElement)page.QuerySelector("[name='FileSetting']")!;
            field.IsDisabled.Should().BeFalse();
            field.Value.Should().BeEmpty();
            var answer = JObject.Parse(await response.Content.ReadAsStringAsync());
            ((string?)answer["path"]).Should().BeNull();
            ((string?)answer["error"]).Should().Be(NoPlace);
        }
    }
}
