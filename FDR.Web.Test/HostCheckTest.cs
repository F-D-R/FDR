using System.Net;
using System.Threading.Tasks;
using AwesomeAssertions;
using NUnit.Framework;

namespace FDR.Web.Test
{
    // ASP.NET Core refuses a request for a host name AllowedHosts doesn't have
    public class HostCheckTest : WebTestBase
    {
        [Test]
        public async Task AHostTheSettingsAllowIsAnswered()
        {
            using var response = await client.GetAsync($"http://{AllowedTestHost}/");

            response.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        [Test]
        public async Task AnotherHostIsRefused()
        {
            using var response = await client.GetAsync("http://other.example/");

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
    }

    // The configurations file's own AllowedHosts, which survive an update of appsettings.json
    public class HostCheckOfTheConfigurationsFileTest : WebTestBase
    {
        private const string HostOfTheConfigurationsFile = "nas.example";

        protected override string TestConfigurations => $$"""
            {
              "FormatVersion": 1,
              "RateSettings": {{TestRateSettings}},
              "AllowedHosts": "{{HostOfTheConfigurationsFile}}"
            }
            """;

        [Test]
        public async Task TheConfigurationsFilesHostIsAnswered()
        {
            using var response = await client.GetAsync($"http://{HostOfTheConfigurationsFile}/");

            response.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        [Test]
        public async Task TheHostsOfTheSettingsAreRefused()
        {
            using var response = await client.GetAsync($"http://{AllowedTestHost}/");

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
    }
}
