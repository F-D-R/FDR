using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using AwesomeAssertions;
using FDR.Tools.Library;
using NUnit.Framework;

namespace FDR.Tuning.Test
{
    public class WebLinkTest : TuningTestBase
    {
        [TestCase("http://localhost:5000", "http://localhost:5000")]
        [TestCase("http://*:5000", "http://localhost:5000")]
        [TestCase("http://+:5000/", "http://localhost:5000")]
        [TestCase("HTTPS://0.0.0.0:5001", "HTTPS://localhost:5001")]
        [TestCase("http://[::]:5000", "http://localhost:5000")]
        [TestCase("http://*", "http://localhost")]
        [TestCase("http://nas.example:5000", "http://nas.example:5000")]
        [TestCase("http://0.0.0.0.example:5000", "http://0.0.0.0.example:5000")]
        public void AnAddressOfTheWholeComputerIsOpenedAsThisOne(string address, string opened)
        {
            WebLink.Openable(address).Should().Be(opened);
        }

        [Test]
        public void TheAddressIsTheWebsOwn()
        {
            WriteConfigurations("""{ "FormatVersion": 1, "Kestrel": { "Endpoints": { "Http": { "Url": "http://*:5001" } } } }""");
            WebLink.AddressOf(NewConfigService()).Should().Be("http://localhost:5001");

            WriteConfigurations("""{ "FormatVersion": 1 }""");
            File.WriteAllText(Path.Combine(tempFolderPath, ConfigService.SettingsFileName), "{}");
            var usual = NewConfigService();
            WebLink.AddressOf(usual).Should().Be(WebLink.Openable(usual.DefaultWebAddress)).And.StartWith("http");
        }

        // Localhost is both
        [TestCase("127.0.0.1")]
        [TestCase("::1")]
        public async Task ItsKnownWhetherTheWebRuns(string listensAt)
        {
            using var listener = new TcpListener(IPAddress.Parse(listensAt), 0);
            listener.Start();
            var address = $"http://localhost:{((IPEndPoint)listener.LocalEndpoint).Port}";
            (await WebLink.IsRunning(address)).Should().BeTrue();

            listener.Stop();
            (await WebLink.IsRunning(address)).Should().BeFalse();
            (await WebLink.IsRunning("localhost")).Should().BeFalse();
            (await WebLink.IsRunning("not an address")).Should().BeFalse();
            (await WebLink.IsRunning("file:///without a port")).Should().BeFalse();
        }

        [Test]
        public void TheLinkHasTheFiltersOfThePagePictures()
        {
            WebLink.ToPhotosWithoutKeywords("http://localhost:5000", "Canon EOS R5", "Portrait").Should().Be("http://localhost:5000/Library/Pictures?Camera=Canon%20EOS%20R5&Orientation=Portrait&Keywords=Not%20given");
            WebLink.ToPhotosWithoutKeywords("http://localhost:5000", null, null).Should().Be("http://localhost:5000/Library/Pictures?Keywords=Not%20given");
            WebLink.ToPhotosWithoutKeywords("http://localhost:5000", "Canon EOS R5", null, PictureOrder.Random).Should().Be("http://localhost:5000/Library/Pictures?Camera=Canon%20EOS%20R5&Keywords=Not%20given&Order=Random");
        }
    }
}
