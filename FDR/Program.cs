using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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

                // The first Ctrl+C lets every operation finish the files in progress, so no half-written photo, resized image or
                // hash file is left behind, and it reports how far it got. A second Ctrl+C stops at once.
                if (!tokenSource.IsCancellationRequested)
                {
                    e.Cancel = true;
                    tokenSource.Cancel();
                    reporter.Warning("Stopping after the files in progress... Press Ctrl+C again to stop at once.");
                    return;
                }

                tokenSource.Cancel();
                Thread.Sleep(500);
            };


            // The commands and the options come from their enums (see CommandLine), like the help. Exactly one command: without
            // any argument that's the help, and a second command would otherwise silently replace the first.
            string? givenCommand = null;
            var givenOptions = new List<CommandLineOption>();
            for (int i = 0; i < args.Length; i++)
            {
                if (CommandLine.TryFind(args[i], out Operation command))
                {
                    if (givenCommand != null) StopWithError($"Only one command can be given: {givenCommand} and {args[i]}!");
                    givenCommand = args[i];
                    operation = command;

                    var value = CommandLine.ValueOf(command);
                    if (command == Operation.Help)
                        GetParam(ref function, value!);
                    else if (value != null)
                        GetParam(ref folder, value);
                }
                else if (CommandLine.TryFind(args[i], out CommandLineOption option))
                {
                    givenOptions.Add(option);
                    var value = CommandLine.ValueOf(option);
                    switch (option)
                    {
                        case CommandLineOption.Reference: GetParam(ref reference, value!); break;
                        case CommandLineOption.ConfigFile: GetParam(ref configfile, value!); break;
                        case CommandLineOption.Config: GetParam(ref config, value!); break;
                        case CommandLineOption.Auto: auto = true; break;
                        case CommandLineOption.NoActions: noactions = true; break;
                        case CommandLineOption.Force: force = true; break;
                        case CommandLineOption.Verbose: verbose = true; break;
                    }
                }
                else
                {
                    // A mistyped option (e.g. -forse) or a stray value would otherwise be ignored, and the run would go on without it
                    StopWithError($"Unknown parameter: {args[i]}!");
                }

                // The value after a command or an option, e.g. the folder after -hash; a value in brackets can be left out
                void GetParam(ref string param, string value)
                {
                    if (args.Length <= i + 1 || args[i + 1].StartsWith("-"))
                    {
                        if (!CommandLine.IsOptional(value))
                            StopWithError($"Missing {value} after {args[i]}!");
                    }
                    else
                    {
                        param = args[i + 1];
                        i++;
                    }
                }
            }
            // Options without a command: the usage right away, as it lists the commands to choose from
            if (givenCommand == null && args.Length > 0) StopWithError("Missing command!", DisplayUsage);
            // A command without one of its mandatory options can't be run, e.g. -rename without -config (see MandatoryOptions)
            foreach (var required in CommandLine.MandatoryOptionsOf(operation))
                if (!givenOptions.Contains(required))
                    StopWithError($"{CommandLine.NameOf(operation)} needs {CommandLine.NameOf(required)}{(CommandLine.ValueOf(required) is string value ? " " + value : "")}!");
            // An option the command doesn't use changes nothing, so it doesn't stop the run: it's ignored, with a warning after
            // the title (see ShowTitle), e.g. -force with -hash, which a script may pass out of habit
            ignoredOptions = givenOptions.Distinct().Where(option => !CommandLine.IsUsedBy(option, operation)).ToList();

            AppConfig appConfig;
            var settings = new ConfigService(configfile);      // appsettings.json, or the -configfile; read when first needed
            reporter.ShowVerbose = verbose;                     // the operations' details
            try
            {
                switch (operation)
                {
                    case Operation.Import:
                        ShowTitle("Import");
                        appConfig = settings.Current;
                        if (appConfig.ImportConfigs == null)
                        {
                            Error("There are no import configurations!");
                            return;
                        }
                        if (!new Import(reporter, new ActionRunner(appConfig, reporter)).ImportWizard(appConfig.ImportConfigs, string.IsNullOrWhiteSpace(folder) ? null : new DirectoryInfo(Path.GetFullPath(folder)), auto, noactions, force, token))
                            Environment.ExitCode = (int)ExitCode.NotFinished;   // no source, no config, or aborted: the import didn't run
                        break;

                    case Operation.Hash:
                        ShowTitle("Hash");
                        if (!IsFolderValid(folder)) return;
                        new Verify(reporter).HashFolder(new DirectoryInfo(Path.GetFullPath(folder)), null, token);
                        break;

                    case Operation.Verify:
                        ShowTitle("Verify");
                        if (!IsFolderValid(folder)) return;
                        new Verify(reporter).VerifyFolder(new DirectoryInfo(Path.GetFullPath(folder)), token);
                        break;

                    case Operation.Diff:
                        ShowTitle("Diff");
                        if (!IsFolderValid(folder)) return;
                        if (!IsFolderValid(reference)) return;
                        new Verify(reporter).DiffFolder(new DirectoryInfo(Path.GetFullPath(folder)), new DirectoryInfo(Path.GetFullPath(reference)), token);
                        break;

                    case Operation.Cleanup:
                        ShowTitle("Cleanup");
                        if (!IsFolderValid(folder)) return;
                        new Raw(reporter).CleanupFolder(new DirectoryInfo(Path.GetFullPath(folder)), token);
                        break;

                    case Operation.Rename:
                        ShowTitle("Rename");
                        if (!IsFolderValid(folder)) return;
                        appConfig = settings.Current;
                        RenameConfig? renameConfig;
                        if (!appConfig.RenameConfigs.TryGetValue(config, out renameConfig))
                        {
                            Error("Given rename configuration does not exist!");
                            return;
                        }
                        new Rename(reporter).RenameFilesInFolder(new DirectoryInfo(Path.GetFullPath(folder)), renameConfig, null, token);
                        break;

                    case Operation.Resize:
                        ShowTitle("Resize");
                        if (!IsFolderValid(folder)) return;
                        appConfig = settings.Current;
                        ResizeConfig? resizeConfig;
                        if (!appConfig.ResizeConfigs.TryGetValue(config, out resizeConfig))
                        {
                            Error("Given resize configuration does not exist!");
                            return;
                        }
                        new Resize(reporter).ResizeFilesInFolder(new DirectoryInfo(Path.GetFullPath(folder)), resizeConfig, null, force, token);
                        break;

                    case Operation.Convert:
                        ShowTitle("Convert");
                        if (!IsFolderValid(folder)) return;
                        appConfig = settings.Current;
                        ConvertConfig? convertConfig;
                        if (!appConfig.ConvertConfigs.TryGetValue(config, out convertConfig))
                        {
                            Error("Given convert configuration does not exist!");
                            return;
                        }
                        new Conversion(reporter).ConvertFilesInFolder(new DirectoryInfo(Path.GetFullPath(folder)), convertConfig, null, token);
                        break;

                    case Operation.Web:
                        ShowTitle("Web");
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
                        ShowTitle("FolderInfo");
                        if (!IsFolderValid(folder)) return;
                        new Raw(reporter).PrintFolderInfo(new DirectoryInfo(Path.GetFullPath(folder)), token);
                        break;

                    default:
                        DisplayHelp(version, function);
                        break;
                }
            }
            catch (Exception ex)
            {
                // A stop on the user's request (Ctrl+C) is a warning, anything else an error, without the stack trace unless
                // -verbose. The run didn't finish either way, hence the exit code.
                reporter.ReportException(ex);
                if (verbose && ex is not OperationCanceledException) reporter.Error(ex.ToString());
                Environment.ExitCode = (int)ExitCode.NotFinished;
            }
            finally
            {
                // A run that finished but reported errors ends with exit code 3, so a script or a scheduled task can tell: e.g. a
                // Verify that found damage, a Hash or Verify with invalid files, a Resize whose files failed. One that didn't run
                // or didn't finish has 2 already; warnings alone keep 0.
                if (Environment.ExitCode == (int)ExitCode.Succeeded && reporter.Errors > 0) Environment.ExitCode = (int)ExitCode.FinishedWithErrors;
            }
        }

        // The options given that the command doesn't use (see CommandLine.IsUsedBy)
        private static List<CommandLineOption> ignoredOptions = new();

        // The title line of a run, then a warning for each option the command ignores
        private static void ShowTitle(string name)
        {
            reporter.Title($"FDR Tools {version} - {name}");
            foreach (var option in ignoredOptions)
                reporter.Warning($"{CommandLine.NameOf(option)} has no effect with {CommandLine.NameOf(operation)}, it's ignored.");
        }

        // An error found before the work starts: printed in red, and the run ends with exit code 2
        private static void Error(string message)
        {
            reporter.Error(message);
            Environment.ExitCode = (int)ExitCode.NotFinished;
        }

        // Prints why the folder can't be used, and then the run ends with exit code 2
        private static bool IsFolderValid(string folder)
        {
            if (Common.IsFolderValid(folder, reporter)) return true;
            Environment.ExitCode = (int)ExitCode.NotFinished;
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
                // On the standard output, like every other error
                reporter.Title($"FDR Tools {version} - ERROR");
                if (ex is FileNotFoundException)
                    reporter.Error($"Error: the settings file doesn't exist: {path}");
                else if (ex is JsonException)
                    reporter.Error($"Error: the settings file {path} isn't valid JSON: {ex.Message}");
                else
                    reporter.Error($"Error: the settings file {path} can't be read: {ex.Message}");
                Environment.ExitCode = (int)ExitCode.NotFinished;
                return false;
            }
        }

        // A command line that can't be run: the error, then what's given to show after it or else the hint to the help, and
        // exit code 1
        private static void StopWithError(string message, System.Action? showAfter = null)
        {
            reporter.Title($"FDR Tools {version} - ERROR");
            reporter.Error(message);
            if (showAfter == null)
                OfferHelpAndExit();
            else
            {
                reporter.Info("");
                showAfter();
                Environment.Exit((int)ExitCode.InvalidCommandLine);
            }
        }

        private static void OfferHelpAndExit()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                reporter.Info("See help for details: FDR.exe -help");
            else
                reporter.Info("See help for details: dotnet FDR.dll -help");
            Environment.Exit((int)ExitCode.InvalidCommandLine);
        }

        // The usage with the commands, the options and the exit codes: the help without a command, and what options without a
        // command get
        private static void DisplayUsage()
        {
            reporter.Info("Usage:");
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                reporter.Info("  FDR.exe <command> [options]");
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                reporter.Info("  dotnet FDR.dll <command> [options]");
            else
            {
                reporter.Info("  dotnet FDR.dll <command> [options]");
                reporter.Error("  Unsupported OS version!");
            }
            reporter.Info("");
            reporter.Info("Commands (exactly one):");
            Common.ShowAttributeHelp(reporter, CommandLine.GetHelpList<Operation>(), false);
            reporter.Info("");
            reporter.Info("Options:");
            Common.ShowAttributeHelp(reporter, CommandLine.GetHelpList<CommandLineOption>(), false);
            reporter.Info("");
            reporter.Info("Exit codes:");
            Common.ShowAttributeHelp(reporter, CommandLine.GetExitCodeHelpList(), false);
        }

        private static void DisplayHelp(string version, string? function = null)
        {
            var func = function?.Trim().ToLower();
            ShowTitle("Help" + (string.IsNullOrWhiteSpace(func) ? "" : ": " + func));
            reporter.Info(Assembly.GetExecutingAssembly().Location);

            if (string.IsNullOrWhiteSpace(func))
                DisplayUsage();
            else if (func == "move")
                Import.ShowMoveHelp(reporter);      // the import's move action, not a command
            else if (!CommandLine.TryFind("-" + func, out Operation command))
            {
                reporter.Error("Invalid command: " + func);
                OfferHelpAndExit();
            }
            else
            {
                // The whole command line first, from the attributes the parser goes by, so it's always right; then what it does
                reporter.Info("");
                reporter.Info($"Usage: {ProgramName} {CommandLine.UsageOf(command)}");
                reporter.Info("");
                reporter.Info("Options:");
                Common.ShowAttributeHelp(reporter, CommandLine.GetOptionHelpList(command), false);
                if (command == Operation.Import)
                    Import.ShowImportHelp(reporter);
                else if (command == Operation.Hash)
                {
                    reporter.Info("\nCreates hidden hash files for the files in the folder given after the -hash option, subfolders included, that have none yet. Each file is checked first (the structure of JPG, TIF and the RAW formats; other files, like videos, aren't checked):");
                    reporter.Info($"- A whole file gets its hash file. If it was marked {Verify.InvalidMarker} before, it gets its name back, and its error file is deleted.");
                    reporter.Info($"- A file that isn't whole gets no hash. It's marked {Verify.InvalidMarker} in its name (IMG_0001.CR3 becomes IMG_0001{Verify.InvalidMarker}.CR3), and an error file next to it tells why.");
                    reporter.Info("The files that have a hash file already are left to -verify. To hash a file again, e.g. after a change -verify refused but you checked by hand, delete its hash file first.");
                }
                else if (command == Operation.Verify)
                {
                    reporter.Info("\nVerifies the files in the folder given after the -verify option, subfolders included, against their hidden hash files:");
                    reporter.Info("- A file that matches its hash is intact. An old hash file is renewed to the current version.");
                    reporter.Info("- A file changed with a newer date is accepted if its format's checks pass: a Canon RAW (CR3, CR2, CRW) whose only change is DPP's recipe, or a JPG or TIF that's whole. It gets the new hash, with a warning. Any other change is refused, with an error file that tells why.");
                    reporter.Info($"- A damaged file is marked {Verify.InvalidMarker} in its name, with an error file: one changed with its date kept, one changed but not whole, or a Canon RAW whose content changed. Its hash file goes with it.");
                    reporter.Info("- A file without a hash file is checked and hashed as with -hash.");
                    reporter.Info($"A file found fine has its error file deleted, and if it was marked {Verify.InvalidMarker}, it gets its name back, e.g. once a damaged file is restored from the backup over the marked one. The run ends with exit code {(int)ExitCode.FinishedWithErrors} if it found errors.");
                }
                else if (command == Operation.Diff)
                    reporter.Info("\nCompares the files of the folder given after the -diff option to a reference folder given after the -reference option.");
                else if (command == Operation.Cleanup)
                    reporter.Info($"\nDeletes, in the folder given after the -cleanup option and its subfolders, the RAW files of a RAW folder whose JPG was deleted from the folder above (once that folder has JPGs at all; a RAW marked {Verify.InvalidMarker} always stays), and the hash and error files whose files are gone.");
                else if (command == Operation.FolderInfo)
                {
                    reporter.Info("\nLists the folder given after the -folderinfo option and each of its subfolders with the number and size of their files, by file type (.JPG and .jpg are one), then the same for the whole folder, and at the end its status:");
                    reporter.Info("- the photos and videos, and how many of them have no hash file yet;");
                    reporter.Info($"- the ones marked {Verify.InvalidMarker}, and the error files;");
                    reporter.Info("- the RAW files and the hash and error files that -cleanup would delete;");
                    reporter.Info("- the imports that didn't finish.");
                    reporter.Info("It changes nothing. With -verbose, the files of the status are named.");
                }
                else if (command == Operation.Rename)
                    Rename.ShowRenameHelp(reporter);
                else if (command == Operation.Resize)
                    Resize.ShowResizeHelp(reporter);
                else if (command == Operation.Convert)
                    Conversion.ShowConvertHelp(reporter);
                else
                    reporter.Info("\n" + CommandLine.DescriptionOf(command) + ".");     // -help, -web: their line of the list
            }
        }

        // How the program is started, as the help shows it
        private static string ProgramName => RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "FDR.exe" : "dotnet FDR.dll";
    }
}
