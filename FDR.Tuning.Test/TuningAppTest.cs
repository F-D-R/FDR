using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading.Tasks;
using AwesomeAssertions;
using FDR.Tools.Library;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    // The tool run inside the tests, with the web's address and hosts in its configurations file
    public class TuningAppTest : TuningTestBase
    {
        private WebApplication app = null!;
        private HttpClient client = null!;

        [SetUp]
        public async Task StartTheTool()
        {
            File.WriteAllText(Path.Combine(tempFolderPath, ConfigService.SettingsFileName), $$"""
                {
                  "Logging": { "LogLevel": { "Default": "Warning" } },
                  "AllowedHosts": "*",
                  "{{ConfigService.FileSetting}}": {{Quoted(ConfigurationsFilePath)}}
                }
                """);
            WriteConfigurations("""
                {
                  "FormatVersion": 1,
                  "AllowedHosts": "nas.example",
                  "Kestrel": { "Endpoints": { "Http": { "Url": "http://*:5001" } } }
                }
                """);
            app = TuningApp.Create([], tempFolderPath, TestPlatform, builder => builder.WebHost.UseTestServer());
            app.Services.GetRequiredService<ConfigService>().ConfigPath.Should().Be(ConfigurationsFilePath);
            await app.StartAsync();
            client = app.GetTestClient();
        }

        [TearDown]
        public async Task StopTheTool()
        {
            client?.Dispose();
            if (app != null) await app.DisposeAsync();
        }

        [Test]
        public async Task TheLibrarysRunIsStoppedWithTheTool()
        {
            var collector = app.Services.GetRequiredService<LibraryCollector>();
            app.Services.GetServices<IHostedService>().Should().Contain(collector);

            collector.Start();
            await app.StopAsync();

            collector.Running.IsCompleted.Should().BeTrue();
        }

        [Test]
        public async Task OnlyThisComputersNameIsAnswered()
        {
            (await client.GetAsync("http://localhost/")).StatusCode.Should().Be(HttpStatusCode.OK);
            (await client.GetAsync("http://nas.example/")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await client.GetAsync("http://other.example/")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        [Test]
        public void ThePortIsTheUsualOneUnlessGiven()
        {
            TuningApp.PortOf(app.Configuration).Should().Be(5100);
        }

        [Test]
        public async Task APublishedCopyListensAtThePortOfItsOwnSettings()
        {
            var port = FreePort();
            var settings = $$"""{ "Port": {{port}}, "Kestrel": { "Endpoints": { "Http": { "Url": "http://*:{{FreePort()}}" } } }, "{{ConfigService.FileSetting}}": {{Quoted(ConfigurationsFilePath)}} }""";
            File.WriteAllText(Path.Combine(tempFolderPath, ConfigService.SettingsFileName), settings);
            await using var copy = TuningApp.Create([], tempFolderPath, TestPlatform, null);
            await copy.StartAsync();

            copy.Urls.Should().Equal($"http://localhost:{port}");
            using var copysClient = new HttpClient();
            (await copysClient.GetAsync($"http://localhost:{port}/")).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        private static int FreePort()
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }

        [Test]
        public void TheWebsAddressIsntTheTools()
        {
            app.Configuration["Kestrel:Endpoints:Http:Url"].Should().BeNull();
        }
    }
}
