using System;
using System.Linq;
using NUnit.Framework;
using AwesomeAssertions;
using Newtonsoft.Json.Linq;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class WebAddressSettingTest
    {
        private static JObject SetInto(string configurations, string? address)
        {
            var file = JObject.Parse(configurations);
            WebAddressSetting.SetInto(file, address);
            return file;
        }

        private static void ShouldBe(JObject actual, string expected)
        {
            JToken.DeepEquals(actual, JObject.Parse(expected)).Should().BeTrue(actual.ToString());
        }

        [Test]
        public void AnAddressGoesIntoTheEntryOfItsProtocolKeepingItsOtherSettings()
        {
            var file = SetInto("""{ "Kestrel": { "Endpoints": { "Https": { "Url": "https://localhost:7241", "Certificate": { "Subject": "localhost" } } } }, "RenameConfigs": { } }""", "https://localhost:7300");

            ShouldBe(file, """{ "Kestrel": { "Endpoints": { "Https": { "Url": "https://localhost:7300", "Certificate": { "Subject": "localhost" } } } }, "RenameConfigs": { } }""");
        }

        [Test]
        public void TheOtherProtocolsEntryGoes()
        {
            // So the web listens only at the address shown, e.g. without a certificate for HTTPS on a new computer
            ShouldBe(SetInto("""{ "Kestrel": { "Endpoints": { "Https": { "Url": "https://localhost:7241", "Certificate": { "Subject": "localhost" } } } } }""", "http://localhost:5100"),
                """{ "Kestrel": { "Endpoints": { "Http": { "Url": "http://localhost:5100" } } } }""");
            ShouldBe(SetInto("""{ "Kestrel": { "Endpoints": { "Http": { "Url": "http://localhost:5000" }, "Https": { "Url": "https://localhost:5001" } } } }""", "https://localhost:7241"),
                """{ "Kestrel": { "Endpoints": { "Https": { "Url": "https://localhost:7241" } } } }""");
        }

        [Test]
        public void TheEntryIsFoundByItsAddressInAnyLetterCaseAndOnlyItStays()
        {
            ShouldBe(SetInto("""{ "kestrel": { "endpoints": { "Mine": { "url": "HTTP://localhost:5000" }, "Second": { "Url": "http://localhost:5001" } } } }""", "http://localhost:5100"),
                """{ "kestrel": { "endpoints": { "Mine": { "url": "http://localhost:5100" } } } }""");
        }

        [Test]
        public void AnEntryIsAddedWhereThereIsNone()
        {
            ShouldBe(SetInto("""{ "FormatVersion": 1 }""", "https://localhost:7241"),
                """{ "FormatVersion": 1, "Kestrel": { "Endpoints": { "Https": { "Url": "https://localhost:7241" } } } }""");
        }

        [Test]
        public void WithoutAnAddressTheEntriesGo()
        {
            // For ASP.NET Core's own default; the rest of Kestrel's settings stay
            ShouldBe(SetInto("""{ "Kestrel": { "Endpoints": { "Https": { "Url": "https://mypc:7241" } } }, "AllowedHosts": "mypc;localhost", "RenameConfigs": { } }""", ""),
                """{ "RenameConfigs": { } }""");
            ShouldBe(SetInto("""{ "Kestrel": { "Limits": { "MaxRequestBodySize": 100 }, "Endpoints": { "Http": { "Url": "http://localhost:5100" } } } }""", null),
                """{ "Kestrel": { "Limits": { "MaxRequestBodySize": 100 } } }""");
        }

        // AllowedHosts in the configurations file takes the place of appsettings.json's "localhost", which -web opens
        [TestCase("http://mypc:5000", "mypc;localhost")]
        [TestCase("https://192.168.1.10:7241", "192.168.1.10;localhost")]
        [TestCase("http://127.0.0.1:5000", "127.0.0.1;localhost")]
        [TestCase("http://LocalHost:5000", null)]
        public void TheAddressesComputerIsAllowedBesideLocalhost(string address, string? allowedHosts)
        {
            var file = SetInto("""{ "allowedHosts": "other", "RenameConfigs": { } }""", address);

            ((string?)file.GetValue("AllowedHosts", StringComparison.OrdinalIgnoreCase)).Should().Be(allowedHosts);
            file.Properties().Count(property => string.Equals(property.Name, "AllowedHosts", StringComparison.OrdinalIgnoreCase)).Should().Be(allowedHosts == null ? 0 : 1);
        }

        [Test]
        public void TheAddressIsTheFirstEntrys()
        {
            WebAddressSetting.AddressOf(JObject.Parse("""{ "RenameConfigs": { } }""")).Should().BeNull();
            WebAddressSetting.AddressOf(JObject.Parse("""{ "Kestrel": { "Endpoints": { "Https": { "Url": "https://localhost:7241" }, "Http": { "Url": "http://localhost:5000" } } } }""")).Should().Be("https://localhost:7241");
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("http://localhost:5000")]
        [TestCase("https://mypc:7241")]
        [TestCase("http://localhost:5000/")]
        [TestCase(" http://localhost ")]
        public void AnAddressThatCanBeSaved(string address)
        {
            WebAddressSetting.ErrorOf(address).Should().BeNull();
        }

        [TestCase("localhost:5000")]
        [TestCase("ftp://localhost:5000")]
        [TestCase("http://")]
        [TestCase("http://localhost:5000/fdr")]
        [TestCase("http://localhost:5000/?a=1")]
        [TestCase("http://someone@localhost:5000")]
        public void AnAddressThatIsntOne(string address)
        {
            WebAddressSetting.ErrorOf(address).Should().StartWith("The web address ");
        }

        [TestCase("http://*:5000")]
        [TestCase("http://+:5000")]
        [TestCase("http://0.0.0.0:5000")]
        [TestCase("http://[::]:5000")]
        public void AnAddressOfEveryNetworkCardIsntTakenYet(string address)
        {
            WebAddressSetting.ErrorOf(address).Should().Contain("every network card");
        }

        [TestCase("http://localhost:5000", false)]
        [TestCase("https://127.0.0.1:7241", false)]
        [TestCase("http://[::1]:5000", false)]
        [TestCase("http://mypc:5000", true)]
        [TestCase("http://192.168.1.10:5000", true)]
        [TestCase("", false)]
        public void AnAddressOtherComputersCanReach(string address, bool reachable)
        {
            WebAddressSetting.IsReachableFromOtherComputers(address).Should().Be(reachable);
        }
    }
}
