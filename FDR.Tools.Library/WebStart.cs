using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace FDR.Tools.Library
{
    // How -web starts the web: by its files in the program's own folder, not by its name, which Windows also looks for in the
    // current folder and on the PATH, so it could start another copy's web
    public static class WebStart
    {
        public const string Name = "FDR.Web";

        // With -web's -configfile, so both use the same configurations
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

        // The other arguments are ASP.NET Core's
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

        // The dotnet that started the command line is known to work here, while the web's program file would have to find .NET
        // by itself
        private static ProcessStartInfo? FindProgram(string folderPath, string? dotnetPath)
        {
            var dllPath = Path.Combine(folderPath, Name + ".dll");
            var programPath = Path.Combine(folderPath, OperatingSystem.IsWindows() ? Name + ".exe" : Name);
            if (dotnetPath != null && File.Exists(dllPath)) return RunWithDotnet(dotnetPath, dllPath);
            if (File.Exists(programPath)) return new ProcessStartInfo(programPath);
            if (File.Exists(dllPath)) return RunWithDotnet("dotnet", dllPath);
            return null;
        }

        // ASP.NET Core's own, without an endpoint in its settings
        public const string DefaultAddress = "http://localhost:5000";

        // As ASP.NET Core takes it: the configurations file is read after appsettings.json (see FDR.Web's Program)
        public static string AddressOf(JObject? configurations, JObject? settings)
        {
            return EndpointOf(configurations) ?? EndpointOf(settings) ?? DefaultAddress;
        }

        // In any letter case and under any name, as ASP.NET Core reads it
        internal static string? EndpointOf(JObject? settings)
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

        public static readonly TimeSpan TimeToListen = TimeSpan.FromMinutes(1);

        private static readonly TimeSpan OneTry = TimeSpan.FromSeconds(1);
        private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(200);

        // The system opens the browser faster than the web starts, so without waiting the browser shows that the address can't
        // be reached. A setting that isn't an address has no port to wait for.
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
                        // Windows refuses only after about 2 seconds, so the try runs out first
                    }
                }
                var rest = timeLimit - watch.Elapsed;
                if (rest > TimeSpan.Zero) token.WaitHandle.WaitOne(rest < Pause ? rest : Pause);
            }
            return false;
        }

        // The address itself, which the system opens with the default browser; not explorer, which Linux doesn't have
        public static ProcessStartInfo Browser(string url)
        {
            var start = new ProcessStartInfo(url);
            start.UseShellExecute = true;
            return start;
        }

        // One argument, so a folder with spaces stays whole
        private static ProcessStartInfo RunWithDotnet(string dotnetPath, string dllPath)
        {
            var start = new ProcessStartInfo(dotnetPath);
            start.ArgumentList.Add(dllPath);
            return start;
        }
    }
}
