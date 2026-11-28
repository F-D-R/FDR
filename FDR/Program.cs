using System;
using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using FDR.Tools.Library;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FDR
{
    public class Program
    {
        // Everything FDR.exe and the operations report goes to the console
        private static readonly ConsoleReporter reporter = new();
        private static Operation operation = Operation.Help;
        private static readonly string version = Assembly.GetExecutingAssembly().GetName().Version!.ToString();
        private static bool verbose = false;
        private static bool auto = false;
        private static bool force = false;
        private static bool noactions = false;
        private static string folder = "";
        private static string file = "";
        private static string configfile = "";
        private static string reference = "";
        private static string config = "";
        private static string function = "";
        private static readonly CancellationTokenSource tokenSource = new();
        private static CancellationToken token; // = new();
        private static string? URL = null;
        private static Process? webProcess = null;


        public static void Main(string[] args)
        {
            // A missing or broken settings file is reported first, as an error with an exit code, instead of a crash
            if (!ReadSettings()) return;

            token = tokenSource.Token;

            Console.CancelKeyPress += (s, e) =>
            {
                // -web: the web app shares this console, so it gets the same Ctrl+C and shuts down; FDR.exe keeps waiting for it,
                // so the prompt comes back after the web app's last line. A second Ctrl+C stops the web app at once.
                if (webProcess != null)
                {
                    e.Cancel = true;
                    if (tokenSource.IsCancellationRequested)
                        try { webProcess.Kill(); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                    tokenSource.Cancel();
                    return;
                }

                // The first Ctrl+C lets the operations that write files finish the files in progress, so no half-written
                // photo, resized image or hash file is left behind. Other operations, or a second Ctrl+C, stop at once.
                var stopsCleanly = operation is Operation.Import or Operation.Hash or Operation.Verify or Operation.Diff or Operation.Resize;
                if (stopsCleanly && !tokenSource.IsCancellationRequested)
                {
                    e.Cancel = true;
                    tokenSource.Cancel();
                    reporter.Warning("Stopping after the files in progress... Press Ctrl+C again to stop at once.");
                    return;
                }

                tokenSource.Cancel();
                Thread.Sleep(500);
            };


            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i].ToLower())
                {
                    case Common.param_import:
                        operation = Operation.Import;
                        GetParam(ref folder, nameof(folder), true);
                        break;

                    case Common.param_hash:
                        operation = Operation.Hash;
                        GetParam(ref folder, nameof(folder));
                        break;

                    case Common.param_rehash:
                        operation = Operation.Hash;
                        force = true;
                        GetParam(ref folder, nameof(folder));
                        break;

                    case Common.param_verify:
                        operation = Operation.Verify;
                        GetParam(ref folder, nameof(folder));
                        break;

                    case Common.param_diff:
                        operation = Operation.Diff;
                        GetParam(ref folder, nameof(folder));
                        break;

                    case Common.param_cleanup:
                        operation = Operation.Cleanup;
                        GetParam(ref folder, nameof(folder));
                        break;

                    case Common.param_folderinfo:
                        operation = Operation.FolderInfo;
                        GetParam(ref folder, nameof(folder));
                        break;

                    case Common.param_verbose:
                        verbose = true;
                        break;

                    case Common.param_auto:
                        auto = true;
                        break;

                    case Common.param_noactions:
                        noactions = true;
                        break;

                    case Common.param_force:
                        force = true;
                        break;

                    case Common.param_file:
                        GetParam(ref file, nameof(file));
                        break;

                    case Common.param_reference:
                        GetParam(ref reference, nameof(reference));
                        break;

                    case Common.param_rename:
                        operation = Operation.Rename;
                        GetParam(ref folder, nameof(folder));
                        break;

                    case Common.param_resize:
                        operation = Operation.Resize;
                        GetParam(ref folder, nameof(folder));
                        break;

                    case Common.param_web:
                    case "-ui":
                        operation = Operation.Web;
                        break;

                    case Common.param_config:
                        GetParam(ref config, nameof(config));
                        break;

                    case Common.param_configfile:
                        GetParam(ref configfile, nameof(configfile));
                        break;

                    case Common.param_help:
                        operation = Operation.Help;
                        GetParam(ref function, nameof(function), true);
                        break;

                    default:
                        // A mistyped option (e.g. -forse) or a stray value would otherwise be ignored, and the run would go on without it
                        reporter.Title($"FDR Tools {version} - ERROR");
                        reporter.Error($"Unknown parameter: {args[i]}!");
                        OfferHelpAndExit();
                        break;
                }

                void GetParam(ref string param, string paramname, bool optional = false)
                {
                    if (args.Length <= i + 1 || args[i + 1].StartsWith("-"))
                    {
                        if (!optional)
                        {
                            reporter.Title($"FDR Tools {version} - ERROR");
                            reporter.Error($"Missing parameter: {paramname}!");
                            OfferHelpAndExit();
                        }
                    }
                    else
                    {
                        param = args[i + 1];
                        i++;
                    }
                }
            }

            using ConsoleTraceListener consoleTracer = new();
            AppConfig appConfig;
            var settings = new ConfigService(configfile);      // appsettings.json, or the -configfile; read when first needed
            if (verbose) Trace.Listeners.Add(consoleTracer);
            try
            {
                switch (operation)
                {
                    case Operation.Import:
                        reporter.Title($"FDR Tools {version} - Import");
                        appConfig = settings.Current;
                        if (appConfig.ImportConfigs == null)
                        {
                            Error("There are no import configurations!");
                            return;
                        }
                        if (!new Import(reporter, new ActionRunner(appConfig, reporter)).ImportWizard(appConfig.ImportConfigs, string.IsNullOrWhiteSpace(folder) ? null : new DirectoryInfo(Path.GetFullPath(folder)), auto, noactions, force, token))
                            Environment.ExitCode = 1;   // no source, no config, or aborted: the import didn't run
                        break;

                    case Operation.Hash:
                        reporter.Title($"FDR Tools {version} - Hash");
                        if (!IsFolderValid(folder)) return;
                        new Verify(reporter).HashFolder(new DirectoryInfo(Path.GetFullPath(folder)), force, null, token);
                        break;

                    case Operation.Verify:
                        reporter.Title($"FDR Tools {version} - Verify");
                        if (!IsFolderValid(folder)) return;
                        new Verify(reporter).VerifyFolder(new DirectoryInfo(Path.GetFullPath(folder)), token);
                        break;

                    case Operation.Diff:
                        reporter.Title($"FDR Tools {version} - Diff");
                        if (!IsFolderValid(folder)) return;
                        if (!IsFolderValid(reference)) return;
                        new Verify(reporter).DiffFolder(new DirectoryInfo(Path.GetFullPath(folder)), new DirectoryInfo(Path.GetFullPath(reference)), token);
                        break;

                    case Operation.Cleanup:
                        reporter.Title($"FDR Tools {version} - Cleanup");
                        if (!IsFolderValid(folder)) return;
                        new Raw(reporter).CleanupFolder(new DirectoryInfo(Path.GetFullPath(folder)), token);
                        break;

                    case Operation.Rename:
                        reporter.Title($"FDR Tools {version} - Rename");
                        if (!IsFolderValid(folder)) return;
                        if (string.IsNullOrWhiteSpace(config))
                        {
                            Error("Rename configuration is not defined!");
                            return;
                        }
                        appConfig = settings.Current;
                        RenameConfig? renameConfig;
                        if (!appConfig.RenameConfigs.TryGetValue(config, out renameConfig))
                        {
                            Error("Given rename configuration does not exist!");
                            return;
                        }
                        new Rename(reporter).RenameFilesInFolder(new DirectoryInfo(Path.GetFullPath(folder)), renameConfig);
                        break;

                    case Operation.Resize:
                        reporter.Title($"FDR Tools {version} - Resize");
                        if (!IsFolderValid(folder)) return;
                        if (string.IsNullOrWhiteSpace(config))
                        {
                            Error("Resize configuration is not defined!");
                            return;
                        }
                        appConfig = settings.Current;
                        ResizeConfig? resizeConfig;
                        if (!appConfig.ResizeConfigs.TryGetValue(config, out resizeConfig))
                        {
                            Error("Given resize configuration does not exist!");
                            return;
                        }
                        new Resize(reporter).ResizeFilesInFolder(new DirectoryInfo(Path.GetFullPath(folder)), resizeConfig, null, force, token);
                        break;

                    case Operation.Web:
                        reporter.Title($"FDR Tools {version} - Web");
                        if (string.IsNullOrEmpty(URL))
                        {
                            Error("Missing URL configuration!");
                            return;
                        }
                        // The web app runs in this console until it stops (Ctrl+C), and FDR.exe waits for it. If FDR.exe ended at once,
                        // the prompt would come back while the web app still writes into the console, and its last lines after Ctrl+C
                        // would land behind the prompt, so it looked stuck.
                        using (var web = (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? Process.Start("FDR.Web.exe") : Process.Start("dotnet", "FDR.Web.dll"))!)
                        {
                            webProcess = web;
                            try
                            {
                                Process.Start("explorer", URL)?.Dispose();
                            }
                            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
                            {
                                // The web app runs anyway, so FDR.exe goes on waiting for it
                                reporter.Warning($"The browser couldn't be opened ({ex.Message}). Open {URL} by hand.");
                            }
                            web.WaitForExit();
                            Environment.ExitCode = web.ExitCode;
                        }
                        break;

                    case Operation.FolderInfo:
                        reporter.Title($"FDR Tools {version} - FolderInfo");
                        if (!IsFolderValid(folder)) return;
                        new Raw(reporter).PrintFolderInfo(new DirectoryInfo(Path.GetFullPath(folder)), token);
                        break;

                    default:
                        DisplayHelp(version, function);
                        break;
                }
            }
            catch (OperationCanceledException ex)
            {
                // Stopped on the user's request (Ctrl+C), so it's a warning, not an error. The run didn't finish, hence the exit code.
                reporter.Warning(ex.Message);
                Environment.ExitCode = 1;
            }
            catch (Exception ex)
            {
                // Print the error to the standard output (the web shows only that), without the stack trace
                if (ex is AggregateException aggregate)
                    foreach (var inner in aggregate.Flatten().InnerExceptions)
                        reporter.Error($"Error: {inner.Message}");
                else
                    reporter.Error($"Error: {ex.Message}");

                if (verbose) reporter.Error(ex.ToString());
                Environment.ExitCode = 1;
            }
            finally
            {
                Trace.Flush();
                Trace.Listeners.Remove(consoleTracer);
                consoleTracer.Close();
            }
        }

        // An error found before the work starts: printed in red, and the run ends with exit code 1
        private static void Error(string message)
        {
            reporter.Error(message);
            Environment.ExitCode = 1;
        }

        // Prints why the folder can't be used, and then the run ends with exit code 1
        private static bool IsFolderValid(string folder)
        {
            if (Common.IsFolderValid(folder, reporter)) return true;
            Environment.ExitCode = 1;
            return false;
        }

        private static bool ReadSettings()
        {
            var path = AppConfig.DefaultPath;
            try
            {
                // The URL of the web app, which -web opens in the browser. Read with Newtonsoft.Json like the rest of the settings,
                // because the Microsoft configuration libraries aren't part of the .NET runtime FDR.exe runs on.
                var settings = JObject.Parse(File.ReadAllText(path));
                URL = (string?)settings.SelectToken("Kestrel.Endpoints.Https.Url");
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // On the standard output, like every other error, because the web shows only that
                reporter.Title($"FDR Tools {version} - ERROR");
                if (ex is FileNotFoundException)
                    reporter.Error($"Error: the settings file doesn't exist: {path}");
                else if (ex is JsonException)
                    reporter.Error($"Error: the settings file {path} isn't valid JSON: {ex.Message}");
                else
                    reporter.Error($"Error: the settings file {path} can't be read: {ex.Message}");
                Environment.ExitCode = 1;
                return false;
            }
        }

        private static void OfferHelpAndExit()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                reporter.Info("See help for details: FDR.exe -help");
            else
                reporter.Info("See help for details: dotnet FDR.dll -help");
            Environment.Exit(-1);
        }

        private static void DisplayHelp(string version, string? function = null)
        {
            var func = function?.Trim().ToLower();
            reporter.Title($"FDR Tools {version} - Help" + (string.IsNullOrWhiteSpace(func) ? "" : ": " + func));
            reporter.Info(Assembly.GetExecutingAssembly().Location);

            if (string.IsNullOrWhiteSpace(func))
            {
                reporter.Info("Usage:");
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                    reporter.Info("  FDR.exe [options]");
                else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                    reporter.Info("  dotnet FDR.dll [options]");
                else
                {
                    reporter.Info("  dotnet FDR.dll [options]");
                    reporter.Error("  Unsupported OS version!");
                }
                reporter.Info("");
                reporter.Info("Where options can be:");
                Common.ShowAttributeHelp(reporter, Common.GetProgramParameterList(), false);
            }
            else
            {
                if (func =="import")
                    Import.ShowImportHelp(reporter);
                else if (func == "hash")
                    reporter.Info("\nCreates hidden hash files of files in the folder given after the -hash option for which there were none yet.");
                else if (func == "rehash")
                    reporter.Info("\nRecreates the hidden hash files of all files in the folder given after the -rehash option whether they existed or not.");
                else if (func == "verify")
                    reporter.Info("\nVerifies the files in the folder given after the -verify option against their saved hidden hash and creates error files whenever there are differences.");
                else if (func == "diff")
                    reporter.Info("\nCompares the files of the folder given after the -diff option to a reference folder given after the -reference option.");
                else if (func == "cleanup")
                    reporter.Info("\nDeletes unnecessary raw, hash and err files.");
                else if (func == "rename")
                    Rename.ShowRenameHelp(reporter);
                else if (func == "move")
                    Import.ShowMoveHelp(reporter);
                else if (func == "resize")
                    Resize.ShowResizeHelp(reporter);
                else
                {
                    reporter.Error("Invalid function: " + func);
                    OfferHelpAndExit();
                }
            }
        }
    }
}
