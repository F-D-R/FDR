using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AngleSharp;
using AngleSharp.Html.Dom;
using DocumentRequest = AngleSharp.Io.DocumentRequest;
using AwesomeAssertions;
using FDR.Tools.Library;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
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
        private bool shutDown;
        protected string tempFolderPath = "";
        protected HttpClient client = null!;

        // The file the web has to use
        protected virtual string ConfigurationsFileName => ConfigService.FileName;

        protected string ConfigurationsFilePath => Path.Combine(tempFolderPath, ConfigurationsFileName);

        // The web's own arguments, e.g. -configfile
        protected virtual string[] Arguments => [];

        // FastStone's database folder in the test's own folder, with no database there, which every test's configurations name, as
        // the real configurations file is kept out of reach: a run with FastStone's marks turned on by mistake gets Measure's error,
        // never the user's own database in FastStone's place
        protected string TestRateSettings => $$"""{ "FastStoneMarks": { "DatabaseFolder": {{JsonConvert.ToString(TestFastStoneFolderPath)}} } }""";

        protected string TestFastStoneFolderPath => Path.Combine(tempFolderPath, "FastStone");

        protected virtual string TestConfigurations => $$"""
            {
              "FormatVersion": 1,
              "RateSettings": {{TestRateSettings}},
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

        // The configurations file by its full path; an empty setting names the file in the system's place, the test's own too
        protected virtual void WriteTestFiles()
        {
            WriteTheSettingsFile(Path.Combine(tempFolderPath, ConfigService.FileName));
            WriteTheConfigurationsFile(TestConfigurations);
        }

        // An empty setting names the file in the system's place, the test's own (see TestPlatform)
        protected void WriteTheSettingsFile(string fileSetting)
        {
            File.WriteAllText(Path.Combine(tempFolderPath, ConfigService.SettingsFileName), $$"""
                {
                  "Logging": { "LogLevel": { "Default": "Warning" } },
                  "AllowedHosts": "localhost;{{AllowedTestHost}}",
                  "{{ConfigService.FileSetting}}": {{JsonConvert.ToString(fileSetting)}}
                }
                """);
        }

        [OneTimeSetUp]
        public async Task StartTheWeb()
        {
            StopIfTheGuardTripped();
            tempFolderPath = Path.Combine(Path.GetTempPath(), "FDR.Web.Test_" + Guid.NewGuid());
            Directory.CreateDirectory(tempFolderPath);
            WriteTestFiles();

            // As the users run it, whatever this computer's environment variables say
            web = WebApp.Create(["--environment", Environments.Production, .. Arguments], tempFolderPath, TestPlatform, builder =>
            {
                builder.WebHost.UseTestServer();
                ChangeTheWeb(builder);
            });
            await CheckTheConfigurationsFile();
            await web.StartAsync();
            var server = web.GetTestServer();
            client = new HttpClient(new CookieKeepingHandler(server.CreateHandler())) { BaseAddress = server.BaseAddress };
        }

        // For a web of its own, e.g. with a shorter shutdown time
        protected virtual void ChangeTheWeb(WebApplicationBuilder builder)
        {
        }

        // The system as the web sees it: both places in the test's own folder, so an empty setting never names the user's real
        // files; Windows or not as this computer is, or as a test says
        protected virtual Platform TestPlatform => new(OperatingSystem.IsWindows(), Path.Combine(tempFolderPath, "ApplicationData"), Path.Combine(tempFolderPath, "LocalApplicationData"));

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

        // A test class that moves the configurations file takes any file in the test's folder
        protected virtual bool IsTheTestsOwn(string configurationsFilePath) => configurationsFilePath == Path.GetFullPath(ConfigurationsFilePath);

        // For a web that can't have a configurations file at all: the error it gives instead, the only one the guard lets through
        protected virtual string? NoConfigurationsFileError => null;

        protected async Task CheckTheConfigurationsFile()
        {
            if (web == null) return;
            string used;
            try
            {
                used = web.Services.GetRequiredService<ConfigService>().ConfigPath;
                if (IsTheTestsOwn(used)) return;
            }
            catch (Exception ex)
            {
                if (NoConfigurationsFileError != null && ex.Message == NoConfigurationsFileError) return;
                used = $"none ({ex.Message})";
            }

            guardTripped ??= $"The tests stopped, as a web used the configurations file {used} instead of the test's {ConfigurationsFilePath}.";
            await StopTheWebOnly();
            Assert.Fail(guardTripped);
        }

        // As the user closes it (Ctrl+C in its console); the web's services stay for the test to look at
        protected async Task ShutDownTheWeb()
        {
            shutDown = true;
            await web!.StopAsync();
        }

        private async Task StopTheWebOnly()
        {
            client?.Dispose();
            if (web == null) return;
            var stopping = web;
            web = null;
            try
            {
                if (!shutDown) await stopping.StopAsync();
            }
            finally
            {
                await stopping.DisposeAsync();
            }
        }

        protected Runs RunsOfTheWeb => web!.Services.GetRequiredService<Runs>();

        protected ConfigService ConfigServiceOfTheWeb => web!.Services.GetRequiredService<ConfigService>();

        protected Shared.SelectedFolder SelectedFolderOfTheWeb => web!.Services.GetRequiredService<Shared.SelectedFolder>();

        // A folder of the test's own, in the web's temp folder
        protected string NewFolder(params string[] names)
        {
            var path = Path.Combine([tempFolderPath, .. names]);
            Directory.CreateDirectory(path);
            return path;
        }

        // The page as a browser gets it, which has to answer
        protected async Task<IHtmlDocument> OpenPage(string address)
        {
            using var response = await client.GetAsync(address);
            response.StatusCode.Should().Be(HttpStatusCode.OK, $"{address} should answer");
            return await PageOf(response);
        }

        // At its address, so its forms know where they go
        protected static async Task<IHtmlDocument> PageOf(HttpResponseMessage response)
        {
            var html = await response.Content.ReadAsStringAsync();
            var context = BrowsingContext.New(Configuration.Default);
            return (IHtmlDocument)await context.OpenAsync(page => page.Content(html).Address(response.RequestMessage!.RequestUri!));
        }

        // The form that runs the page's command, the one with the folder
        protected static IHtmlFormElement FormOf(IHtmlDocument page) => page.Forms.First(form => form.Elements.Any(element => element.GetAttribute("name") == "Folder"));

        // A text field or a dropdown of the form, by its name, as the user fills it in
        protected static void Fill(IHtmlFormElement form, string name, string value)
        {
            switch (form.Elements.FirstOrDefault(element => element.GetAttribute("name") == name))
            {
                case IHtmlSelectElement select:
                    select.Value = value;
                    break;
                case IHtmlInputElement input when input.Type is not ("checkbox" or "hidden"):
                    input.Value = value;
                    break;
                default:
                    Assert.Fail($"The form has no field {name} to fill in.");
                    break;
            }
        }

        // As the user sees it: a dropdown with none selected shows its first choice
        protected static string ValueOf(IHtmlFormElement form, string name)
        {
            switch (form.Elements.FirstOrDefault(element => element.GetAttribute("name") == name))
            {
                case IHtmlSelectElement select:
                    return (select.Options.FirstOrDefault(option => option.IsSelected) ?? select.Options.FirstOrDefault())?.Value ?? "";
                case IHtmlInputElement input:
                    return input.Value;
                default:
                    Assert.Fail($"The form has no field {name}.");
                    return "";
            }
        }

        // As the form sends them, each as "name=value", without its security code
        protected static string[] SentFieldsOf(IHtmlFormElement form)
        {
            using var reader = new StreamReader(form.GetSubmission()!.Body, Encoding.UTF8);
            return QueryHelpers.ParseQuery(reader.ReadToEnd()).Where(field => field.Key != "__RequestVerificationToken")
                .SelectMany(field => field.Value.Select(value => $"{field.Key}={value}")).ToArray();
        }

        protected static void Tick(IHtmlFormElement form, string name, bool ticked)
        {
            var box = form.Elements.OfType<IHtmlInputElement>().FirstOrDefault(input => input.Type == "checkbox" && input.Name == name);
            if (box == null) Assert.Fail($"The form has no box {name} to tick.");
            box!.IsChecked = ticked;
        }

        // As a browser sends it: the fields as they are, with the form's security code, and the cookie it goes with
        protected Task<HttpResponseMessage> SendForm(IHtmlFormElement form) => Send(form.GetSubmission()!, null);

        // To one of the page's handlers, e.g. the folder check while the user types
        protected Task<HttpResponseMessage> SendForm(IHtmlFormElement form, string? handler) => Send(form.GetSubmission()!, handler);

        // A button of the form pressed, which sends it where the button says, e.g. to Save's handler
        protected Task<HttpResponseMessage> Press(IHtmlButtonElement button) => Send(button.Form!.GetSubmission(button)!, null);

        private async Task<HttpResponseMessage> Send(DocumentRequest submission, string? handler)
        {
            using var reader = new StreamReader(submission.Body, Encoding.UTF8);
            var target = handler == null ? submission.Target.Href : new UriBuilder(submission.Target.Href) { Query = "handler=" + handler }.Uri.ToString();
            var request = new HttpRequestMessage(HttpMethod.Post, target)
            {
                Content = new StringContent(await reader.ReadToEndAsync(), Encoding.UTF8, "application/x-www-form-urlencoded")
            };
            return await client.SendAsync(request);
        }

        // The run a sent form started, which the web shows on the Output page, once it has ended
        protected async Task<Run> RunStartedBy(HttpResponseMessage response)
        {
            response.StatusCode.Should().Be(HttpStatusCode.Redirect, "a run should start");
            var location = response.Headers.Location!.OriginalString;
            location.Should().StartWith("/Output?id=");
            var id = int.Parse(QueryHelpers.ParseQuery(location.Substring(location.IndexOf('?'))!)["id"]!);
            var run = RunsOfTheWeb.Get(id)!;
            await run.Task.WaitAsync(TimeSpan.FromMinutes(1));
            return run;
        }

        // The page the run was started on, as the link in the run's result line opens it
        protected async Task<IHtmlDocument> PageBehindTheLinkOf(Run run)
        {
            var link = (await OpenPage($"/Output?id={run.Id}")).QuerySelector("#page-of-run");
            link.Should().NotBeNull("the run should have a link to its page");
            return await OpenPage(link!.GetAttribute("href")!);
        }

        // What the Output page's script gets for the run: its lines, its result and its duration
        protected async Task<JObject> OutputOf(Run run)
        {
            using var response = await client.GetAsync($"/Output/Entries?id={run.Id}&from=0");
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            return JObject.Parse(await response.Content.ReadAsStringAsync());
        }

        protected static string[] LinesOf(JObject output) => output["entries"]!.Select(entry => (string)entry["text"]!).ToArray();

        // The page opened, its form filled in and sent, and the run it started once it has ended
        protected async Task<(Run Run, JObject Output)> Run(string address, Action<IHtmlFormElement> fillIn)
        {
            var form = FormOf(await OpenPage(address));
            fillIn(form);
            using var response = await SendForm(form);
            var run = await RunStartedBy(response);
            return (run, await OutputOf(run));
        }

        protected static void ShouldHaveEndedWell(JObject output)
        {
            ((bool)output["finished"]!).Should().BeTrue();
            ((int)output["errors"]!).Should().Be(0, string.Join(Environment.NewLine, LinesOf(output)));
            ((int)output["warnings"]!).Should().Be(0, string.Join(Environment.NewLine, LinesOf(output)));
        }

        protected JObject TheConfigurationsFile => JObject.Parse(File.ReadAllText(ConfigurationsFilePath));

        // As another program saves it
        protected void ChangeTheConfigurationsFile(Action<JObject> change)
        {
            var configurations = TheConfigurationsFile;
            change(configurations);
            WriteTheConfigurationsFile(configurations.ToString());
        }

        private static DateTime lastWriteOfATest = DateTime.UtcNow.AddHours(-1);

        // Dated a second after the test's last write, as the web tells a changed file by its write time and size: two writes of
        // the same size within one tick of the clock would look the same to it, a test's and the web's own save too
        protected void WriteTheConfigurationsFile(string text)
        {
            File.WriteAllText(ConfigurationsFilePath, text);
            lastWriteOfATest = lastWriteOfATest.AddSeconds(1);
            File.SetLastWriteTimeUtc(ConfigurationsFilePath, lastWriteOfATest);
        }

        // E.g. edited by hand after the web started: no JSON, which the web reads fresh as the file changed
        protected const string FileWithAnError = """{ "FormatVersion": 1, "RenameConfigs": { """;

        protected void BreakTheConfigurationsFile() => WriteTheConfigurationsFile(FileWithAnError);

        // A write's temporary file or lock, which a refused write deletes
        protected string[] LeftoversOfAWrite => Directory.GetFiles(tempFolderPath, ConfigurationsFileName + ".*.tmp").Append(ConfigLock.PathOf(ConfigurationsFilePath)).Where(File.Exists).ToArray();

        protected static readonly DateTime PreviousVersionSaved = new(2026, 12, 1, 10, 20, 0);

        protected string PreviousVersionPath => ConfigService.BackupPathOf(ConfigurationsFilePath);

        // As a save leaves it, the configurations file before it
        protected void WriteThePreviousVersion(string text)
        {
            File.WriteAllText(PreviousVersionPath, text);
            File.SetLastWriteTime(PreviousVersionPath, PreviousVersionSaved);
        }

        protected static IHtmlButtonElement OverwriteButtonOf(IHtmlDocument page) => (IHtmlButtonElement)page.QuerySelector("#ConfigSavePopup button[type=submit]")!;

        protected static IHtmlButtonElement SaveAsButtonOf(IHtmlDocument page) => (IHtmlButtonElement)page.QuerySelector("#ConfigSaveAsSubmit")!;

        // The page a save shows: the same page again, with its message or errors
        protected static async Task<IHtmlDocument> PageAfter(HttpResponseMessage response)
        {
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            return await PageOf(response);
        }

        protected static string[] MessagesOf(IHtmlDocument page) => page.QuerySelectorAll(".alert:not(.d-none)").Select(alert => string.Join(" ", alert.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))).ToArray();

        protected static string[] ErrorsOf(IHtmlDocument page) => page.QuerySelectorAll(".validation-summary-errors li").Select(item => item.TextContent.Trim()).ToArray();

        // Keeps the web's cookies as a browser does, e.g. the one a form's security code goes with
        private sealed class CookieKeepingHandler : DelegatingHandler
        {
            private readonly CookieContainer cookies = new();

            public CookieKeepingHandler(HttpMessageHandler innerHandler) : base(innerHandler)
            {
            }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var header = cookies.GetCookieHeader(request.RequestUri!);
                if (header.Length > 0) request.Headers.Add("Cookie", header);
                var response = await base.SendAsync(request, cancellationToken);
                if (response.Headers.TryGetValues("Set-Cookie", out var values))
                    foreach (var value in values) cookies.SetCookies(request.RequestUri!, value);
                return response;
            }
        }
    }
}
