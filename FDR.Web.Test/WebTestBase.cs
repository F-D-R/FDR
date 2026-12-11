using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using AwesomeAssertions;
using FDR.Tools.Library;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Newtonsoft.Json;
using NUnit.Framework;

namespace FDR.Web.Test
{
    // A web for each fixture, run inside the tests on a temp folder with settings and made-up configurations of its own.
    // Guard 2: the web has to use the test's configurations file, checked before its first request and before and after every
    // test, as the Settings page can change it. Once it doesn't, the web is stopped and every test after it fails at once, so
    // a fault in how the program finds the file can't reach the user's real one (guard 1 is RealConfigurationsFileLock).
    public abstract class WebTestBase
    {
        private static string? guardTripped;

        private WebApplication? web;
        protected string tempFolderPath = "";
        protected HttpClient client = null!;

        // The file the web has to use
        protected virtual string ConfigurationsFileName => ConfigService.FileName;

        protected string ConfigurationsFilePath => Path.Combine(tempFolderPath, ConfigurationsFileName);

        // The web's own arguments, e.g. -configfile
        protected virtual string[] Arguments => [];

        protected virtual string TestConfigurations => $$"""
            {
              "FormatVersion": 1,
              "RenameConfigs": {
                "test-rename": { "FilenamePattern": "test_{name}" }
              },
              "ResizeConfigs": {
                "test-resize": { "FileFilter": "*.jpg", "FilenamePattern": "small/{name}", "ResizeMethod": "fit_in", "MaxWidth": 100, "MaxHeight": 100 }
              },
              "ConvertConfigs": {
                "test-convert": { "ExtensionCase": "upper" }
              },
              "ImportConfigs": {
                "test-import": { "Name": "test-import", "DestRoot": {{JsonConvert.ToString(Path.Combine(tempFolderPath, "destination"))}}, "DestStructure": "date", "DateFormat": "yyyyMMdd", "Actions": [ { "Type": "rename", "Config": "test-rename" } ] }
              }
            }
            """;

        // A host name besides localhost, for the host check
        protected const string AllowedTestHost = "web-test.example";

        // The configurations file by its full path, as an appsettings.json without one would mean the user's real one
        protected virtual void WriteTestFiles()
        {
            File.WriteAllText(Path.Combine(tempFolderPath, ConfigService.SettingsFileName), $$"""
                {
                  "Logging": { "LogLevel": { "Default": "Warning" } },
                  "AllowedHosts": "localhost;{{AllowedTestHost}}",
                  "{{ConfigService.FileSetting}}": {{JsonConvert.ToString(Path.Combine(tempFolderPath, ConfigService.FileName))}}
                }
                """);
            File.WriteAllText(ConfigurationsFilePath, TestConfigurations);
        }

        [OneTimeSetUp]
        public async Task StartTheWeb()
        {
            StopIfTheGuardTripped();
            tempFolderPath = Path.Combine(Path.GetTempPath(), "FDR.Web.Test_" + Guid.NewGuid());
            Directory.CreateDirectory(tempFolderPath);
            WriteTestFiles();

            // As the users run it, whatever this computer's environment variables say
            web = WebApp.Create(["--environment", Environments.Production, .. Arguments], tempFolderPath, builder => builder.WebHost.UseTestServer());
            await CheckTheConfigurationsFile();
            await web.StartAsync();
            client = web.GetTestClient();
        }

        [OneTimeTearDown]
        public async Task StopTheWeb()
        {
            await StopTheWebOnly();
            if (Directory.Exists(tempFolderPath)) Directory.Delete(tempFolderPath, true);
        }

        [SetUp]
        public async Task CheckBeforeTheTest()
        {
            StopIfTheGuardTripped();
            await CheckTheConfigurationsFile();
        }

        [TearDown]
        public async Task CheckAfterTheTest()
        {
            await CheckTheConfigurationsFile();
        }

        private static void StopIfTheGuardTripped()
        {
            if (guardTripped != null) Assert.Fail(guardTripped);
        }

        private async Task CheckTheConfigurationsFile()
        {
            if (web == null) return;
            string used;
            try
            {
                used = web.Services.GetRequiredService<ConfigService>().ConfigPath;
            }
            catch (Exception ex)
            {
                used = $"none ({ex.Message})";
            }
            if (used == Path.GetFullPath(ConfigurationsFilePath)) return;

            guardTripped ??= $"The tests stopped, as a web used the configurations file {used} instead of the test's {ConfigurationsFilePath}.";
            await StopTheWebOnly();
            Assert.Fail(guardTripped);
        }

        private async Task StopTheWebOnly()
        {
            client?.Dispose();
            if (web == null) return;
            var stopping = web;
            web = null;
            try
            {
                await stopping.StopAsync();
            }
            finally
            {
                await stopping.DisposeAsync();
            }
        }

        // The page as a browser gets it, which has to answer
        protected async Task<IHtmlDocument> OpenPage(string address)
        {
            using var response = await client.GetAsync(address);
            response.StatusCode.Should().Be(HttpStatusCode.OK, $"{address} should answer");
            return new HtmlParser().ParseDocument(await response.Content.ReadAsStringAsync());
        }
    }
}
