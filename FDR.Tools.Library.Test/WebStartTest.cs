using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using AwesomeAssertions;
using Newtonsoft.Json.Linq;

namespace FDR.Tools.Library.Test
{
    // How -web starts the web: from the program's folder (here the temp folder), by the web's files found there
    [TestFixture]
    public class WebStartTest : TempFolderTestBase
    {
        // The web's program file as the system names programs
        private static readonly string programName = OperatingSystem.IsWindows() ? "FDR.Web.exe" : "FDR.Web";

        // The dotnet that started the command line
        private static readonly string dotnetPath = Path.Combine(Path.GetTempPath(), "dotnet", "dotnet.exe");

        private string ProgramPath => Path.Combine(tempFolderPath, programName);

        private string DllPath => Path.Combine(tempFolderPath, "FDR.Web.dll");

        private void CreateFiles(params string[] names)
        {
            foreach (var name in names) File.WriteAllText(Path.Combine(tempFolderPath, name), name);
        }

        [Test]
        public void StartedByDotnetTheSameDotnetRunsTheWebsDll()
        {
            CreateFiles("FDR.exe", "FDR.dll", programName, "FDR.Web.dll");

            var start = WebStart.Find(tempFolderPath, dotnetPath, null)!;

            start.FileName.Should().Be(dotnetPath);
            start.ArgumentList.Should().Equal(DllPath);
        }

        [Test]
        public void OtherwiseTheWebsOwnProgramFileStarts()
        {
            CreateFiles("FDR.exe", "FDR.dll", programName, "FDR.Web.dll");

            var start = WebStart.Find(tempFolderPath, null, null)!;

            start.FileName.Should().Be(ProgramPath);
            start.ArgumentList.Should().BeEmpty();
        }

        [Test]
        public void AWebWithoutADllStartsAsItsProgramFileEvenWhenDotnetStartedTheCommandLine()
        {
            // A single-file build of the web
            CreateFiles("FDR.dll", programName);

            var start = WebStart.Find(tempFolderPath, dotnetPath, null)!;

            start.FileName.Should().Be(ProgramPath);
            start.ArgumentList.Should().BeEmpty();
        }

        [Test]
        public void AWebWithoutItsProgramFileRunsWithDotnet()
        {
            CreateFiles("FDR.exe", "FDR.dll", "FDR.Web.dll");

            var start = WebStart.Find(tempFolderPath, null, null)!;

            start.FileName.Should().Be("dotnet");
            start.ArgumentList.Should().Equal(DllPath);
        }

        // -web -configfile: the web gets the same configurations file, after the DLL when dotnet runs it
        [Test]
        public void TheConfigurationsFileGoesToTheWeb()
        {
            CreateFiles("FDR.exe", "FDR.dll", programName, "FDR.Web.dll");
            var configFile = Path.Combine(tempFolderPath, "my configurations.json");

            WebStart.Find(tempFolderPath, null, configFile)!.ArgumentList.Should().Equal("-configfile", configFile);
            WebStart.Find(tempFolderPath, dotnetPath, configFile)!.ArgumentList.Should().Equal(DllPath, "-configfile", configFile);
        }

        // The web takes its -configfile (in any letter case, as the command line does) and leaves the rest to ASP.NET Core; without
        // a file after it, it isn't the web's
        [TestCase(new[] { "-configfile", "c.json" }, "c.json", new string[0])]
        [TestCase(new[] { "--urls", "http://localhost:5000", "-ConfigFile", "c.json" }, "c.json", new[] { "--urls", "http://localhost:5000" })]
        [TestCase(new[] { "--urls", "http://localhost:5000" }, null, new[] { "--urls", "http://localhost:5000" })]
        [TestCase(new[] { "-configfile" }, null, new[] { "-configfile" })]
        [TestCase(new string[0], null, new string[0])]
        public void TheWebTakesItsConfigurationsFile(string[] arguments, string configFile, string[] others)
        {
            var (configFilePath, otherArguments) = WebStart.ConfigFileOf(arguments);

            configFilePath.Should().Be(configFile);
            otherArguments.Should().Equal(others);
        }

        // The address the web listens on, as ASP.NET Core takes it from its settings: an endpoint of the configurations file's
        // Kestrel section, read after appsettings.json, else one of appsettings.json's, else ASP.NET Core's own default. The
        // endpoint's name is the user's choice.
        [TestCase("""{ "Kestrel": { "Endpoints": { "Https": { "Url": "https://localhost:7241" } } } }""", """{ "Kestrel": { "Endpoints": { "Http": { "Url": "http://localhost:5100" } } } }""", "https://localhost:7241")]
        [TestCase("""{ "RenameConfigs": { } }""", """{ "Kestrel": { "Endpoints": { "Http": { "Url": "http://localhost:5100" } } } }""", "http://localhost:5100")]
        [TestCase("""{ "Kestrel": { "Endpoints": { "Mine": { "Url": "http://*:5200" } } } }""", """{ }""", "http://*:5200")]
        [TestCase("""{ "kestrel": { "endpoints": { "http": { "url": "http://localhost:5300" } } } }""", """{ }""", "http://localhost:5300")]
        [TestCase("""{ "Kestrel": { "Endpoints": { } } }""", """{ "AllowedHosts": "localhost" }""", "http://localhost:5000")]
        [TestCase("""{ }""", """{ }""", "http://localhost:5000")]
        public void TheWebListensWhereItsSettingsSay(string configurations, string settings, string address)
        {
            WebStart.AddressOf(JObject.Parse(configurations), JObject.Parse(settings)).Should().Be(address);
        }

        [Test]
        public void WithoutTheWebThereIsNothingToStart()
        {
            CreateFiles("FDR.exe", "FDR.dll");

            WebStart.Find(tempFolderPath, dotnetPath, null).Should().BeNull();
            WebStart.Find(tempFolderPath, null, null).Should().BeNull();
        }

        // The address goes to the system, which opens it with the default browser: Windows by the address's protocol, Linux with
        // xdg-open. Not with explorer, which Linux doesn't have, and which Windows looks for by its name, in the current folder too.
        [Test]
        public void TheAddressOpensWithTheSystemsDefaultBrowser()
        {
            const string url = "https://localhost:5001";

            var start = WebStart.Browser(url);

            start.FileName.Should().Be(url);
            start.UseShellExecute.Should().BeTrue();
            start.Arguments.Should().BeEmpty();
            start.ArgumentList.Should().BeEmpty();
        }

        // A port nothing listens on: one the system gave for a moment
        private static int FreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        // The browser opens the address only once the web listens there; opened before, it shows that the address can't be
        // reached, as the system's browser opens faster than the web starts
        [Test]
        public void TheBrowserWaitsUntilTheWebListens()
        {
            var port = FreePort();
            var web = new TcpListener(IPAddress.Loopback, port);
            var watch = Stopwatch.StartNew();
            var starting = Task.Run(async () =>
            {
                await Task.Delay(700);
                web.Start();
            });
            try
            {
                WebStart.WaitUntilListening($"https://127.0.0.1:{port}", () => true, TimeSpan.FromSeconds(20), CancellationToken.None).Should().BeTrue();
                watch.Elapsed.Should().BeGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(650));
            }
            finally
            {
                starting.Wait();
                web.Stop();
            }
        }

        // A web that stopped (e.g. its port taken) won't listen: no browser, and no wait
        [Test]
        public void AWebThatStoppedIsntWaitedFor()
        {
            var watch = Stopwatch.StartNew();

            WebStart.WaitUntilListening($"https://127.0.0.1:{FreePort()}", () => false, TimeSpan.FromSeconds(20), CancellationToken.None).Should().BeFalse();

            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
        }

        // Not past the limit either: a try is cut to the time left (1 second, a pause, then the half second left)
        [Test]
        public void AWebThatDoesntListenIsWaitedForUntilTheTimeLimit()
        {
            var watch = Stopwatch.StartNew();

            WebStart.WaitUntilListening($"https://127.0.0.1:{FreePort()}", () => true, TimeSpan.FromSeconds(1.5), CancellationToken.None).Should().BeFalse();

            watch.Elapsed.Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(1.5)).And.BeLessThan(TimeSpan.FromSeconds(2));
        }

        // A connection that fails at once (0.0.0.0 can't be connected to on Windows, and is refused at once on Linux, as nothing
        // listens) is tried again until the limit, as a web still starting refuses too
        [Test]
        public void AConnectionThatFailsAtOnceIsTriedAgainUntilTheTimeLimit()
        {
            var watch = Stopwatch.StartNew();

            WebStart.WaitUntilListening($"https://0.0.0.0:{FreePort()}", () => true, TimeSpan.FromSeconds(1), CancellationToken.None).Should().BeFalse();

            watch.Elapsed.Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(1)).And.BeLessThan(TimeSpan.FromSeconds(2));
        }

        // Ctrl+C stops the web, and the wait with it
        [Test]
        public void CtrlCStopsTheWait()
        {
            using var ctrlC = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
            var watch = Stopwatch.StartNew();

            WebStart.WaitUntilListening($"https://127.0.0.1:{FreePort()}", () => true, TimeSpan.FromSeconds(20), ctrlC.Token).Should().BeFalse();

            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
        }

        // A setting that isn't an address has no port to wait for: the browser gets it at once, as before
        [Test]
        public void ASettingThatIsntAnAddressIsntWaitedFor()
        {
            var watch = Stopwatch.StartNew();

            WebStart.WaitUntilListening("not an address", () => true, TimeSpan.FromSeconds(20), CancellationToken.None).Should().BeTrue();

            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1));
        }
    }
}
