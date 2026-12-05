using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace FDR.Tools.Library
{
    // How the command line's -web starts the web: from the program's own folder, by the web's files found there. Not by its name
    // alone, which Windows looks for in the program's folder, then in the current one and on the PATH (so it could start another
    // copy's web) and dotnet only in the current folder; and not by the system, as the web is a build of its own (a single-file
    // build has no DLL, and a self-contained one needs no dotnet).
    public static class WebStart
    {
        // The web's file name without its extension
        public const string Name = "FDR.Web";

        // What starts the web in the given folder, or null when it isn't there, with the configurations file given (-web's
        // -configfile), so both use the same configurations; without one the web takes the one its appsettings.json names, as
        // the command line does
        public static ProcessStartInfo? Find(string folderPath, string? dotnetPath, string? configFilePath)
        {
            var start = FindProgram(folderPath, dotnetPath);
            if (start != null && configFilePath != null)
            {
                start.ArgumentList.Add(CommandLine.NameOf(CommandLineOption.ConfigFile));
                start.ArgumentList.Add(configFilePath);
            }
            return start;
        }

        // The web's -configfile, as -web hands it over, and the other arguments, which are ASP.NET Core's
        public static (string? ConfigFilePath, string[] OtherArguments) ConfigFileOf(string[] arguments)
        {
            string? configFilePath = null;
            var otherArguments = new List<string>();
            for (int i = 0; i < arguments.Length; i++)
            {
                if (i + 1 < arguments.Length && CommandLine.TryFind(arguments[i], out CommandLineOption option) && option == CommandLineOption.ConfigFile)
                    configFilePath = arguments[++i];
                else
                    otherArguments.Add(arguments[i]);
            }
            return (configFilePath, otherArguments.ToArray());
        }

        // When dotnet started the command line (its path given), the same dotnet runs the web's DLL, as it's known to work on
        // this machine, while the web's program file would have to find .NET by itself; otherwise the web's own program file
        // starts (FDR.Web.exe on Windows, FDR.Web elsewhere), or, without one, dotnet runs its DLL.
        private static ProcessStartInfo? FindProgram(string folderPath, string? dotnetPath)
        {
            var dllPath = Path.Combine(folderPath, Name + ".dll");
            var programPath = Path.Combine(folderPath, OperatingSystem.IsWindows() ? Name + ".exe" : Name);
            if (dotnetPath != null && File.Exists(dllPath)) return RunWithDotnet(dotnetPath, dllPath);
            if (File.Exists(programPath)) return new ProcessStartInfo(programPath);
            if (File.Exists(dllPath)) return RunWithDotnet("dotnet", dllPath);
            return null;
        }

        // ASP.NET Core's own address for the web, where it listens without an endpoint in its settings
        public const string DefaultAddress = "http://localhost:5000";

        // The address the web listens on, as ASP.NET Core takes it from its settings files: an endpoint of the Kestrel section in
        // the configurations file, which the web reads after appsettings.json (see FDR.Web's Program), else one in
        // appsettings.json, else ASP.NET Core's own default. The endpoint's name is the user's choice; of several, the first.
        public static string AddressOf(JObject? configurations, JObject? settings)
        {
            return EndpointOf(configurations) ?? EndpointOf(settings) ?? DefaultAddress;
        }

        // The first endpoint's URL in the settings' Kestrel section, in any letter case, as ASP.NET Core reads it
        private static string? EndpointOf(JObject? settings)
        {
            var kestrel = settings?.GetValue("Kestrel", StringComparison.OrdinalIgnoreCase) as JObject;
            var endpoints = kestrel?.GetValue("Endpoints", StringComparison.OrdinalIgnoreCase) as JObject;
            if (endpoints == null) return null;
            foreach (var endpoint in endpoints.Properties())
            {
                var url = (endpoint.Value as JObject)?.GetValue("Url", StringComparison.OrdinalIgnoreCase);
                if (url?.Type == JTokenType.String) return (string)url!;
            }
            return null;
        }

        // How long -web waits for the web to listen before it gives up opening the browser
        public static readonly TimeSpan TimeToListen = TimeSpan.FromMinutes(1);

        // How long one try to connect may take, and the pause between two
        private static readonly TimeSpan OneTry = TimeSpan.FromSeconds(1);
        private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(200);

        // Waits until the web listens at its address, by connecting to its host and port, so the browser isn't given the address
        // before the web can answer it and shows that it can't be reached (the system opens the browser faster than the web
        // starts). True once it listens, or at once for a setting that isn't an address, which has no port to wait for; false
        // when the web stopped (e.g. its port was taken), on Ctrl+C, or when the time limit passed.
        public static bool WaitUntilListening(string url, Func<bool> webRunning, TimeSpan timeLimit, CancellationToken token)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var address) || address.Port <= 0) return true;
            var watch = Stopwatch.StartNew();
            while (!token.IsCancellationRequested && webRunning())
            {
                var left = timeLimit - watch.Elapsed;
                if (left <= TimeSpan.Zero) return false;
                using (var client = new TcpClient())
                using (var attempt = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    attempt.CancelAfter(left < OneTry ? left : OneTry);
                    try
                    {
                        client.ConnectAsync(address.DnsSafeHost, address.Port, attempt.Token).AsTask().GetAwaiter().GetResult();
                        return true;
                    }
                    catch (Exception e) when (e is SocketException or OperationCanceledException)
                    {
                        // Not listening yet: refused (on Windows only after about 2 seconds, so the try runs out first), or the
                        // address not reachable at all
                    }
                }
                // The pause, but not past the time limit
                var rest = timeLimit - watch.Elapsed;
                if (rest > TimeSpan.Zero) token.WaitHandle.WaitOne(rest < Pause ? rest : Pause);
            }
            return false;
        }

        // What opens the web's address in the browser: the address itself, which the system opens with the default browser
        // (Windows by the address's protocol, Linux with xdg-open). Where there's none, as on a NAS, starting it fails, and the
        // address is to be opened by hand. Not explorer, which Linux doesn't have, and which Windows looks for by its name, so a
        // program of that name in the current folder would start instead.
        public static ProcessStartInfo Browser(string url)
        {
            var start = new ProcessStartInfo(url);
            start.UseShellExecute = true;
            return start;
        }

        // The DLL as one argument, so a folder with spaces in its name stays whole
        private static ProcessStartInfo RunWithDotnet(string dotnetPath, string dllPath)
        {
            var start = new ProcessStartInfo(dotnetPath);
            start.ArgumentList.Add(dllPath);
            return start;
        }
    }
}
