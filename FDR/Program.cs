using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Reflection;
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
        private static bool simulate = false;
        private static bool noactions = false;
        private static string folder = "";
        private static string configfile = "";
        private static string reference = "";
        private static string config = "";
        private static string function = "";
        private static readonly CancellationTokenSource tokenSource = new();
        private static CancellationToken token; // = new();
        private static JObject? appSettings = null;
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
                        case CommandLineOption.Simulate: simulate = true; break;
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
            var settings = new ConfigService(Platform.ThisComputer, AppContext.BaseDirectory, ignoredOptions.Contains(CommandLineOption.ConfigFile) ? null : configfile);
            reporter.ShowVerbose = verbose;                     // the operations' details
            reporter.ShowProgress = !Console.IsOutputRedirected;
            try
            {
                // The web's runs keep it awake themselves (see Run), so the web can sleep while it only waits
                if (operation is not (Operation.Help or Operation.Web)) awake = KeepAwake.While($"{operation} is running");
                switch (operation)
                {
                    case Operation.Import:
                        ShowTitle("Import", settings);
                        appConfig = ConfigurationsOf(settings);
                        if (appConfig.ImportConfigs == null)
                        {
                            Error("There are no import configurations!");
                            return;
                        }
                        if (!string.IsNullOrWhiteSpace(config) && !appConfig.ImportConfigs.ContainsKey(config))
                        {
                            Error("Given import configuration does not exist!");
                            return;
                        }
                        if (!new Import(reporter, new ActionRunner(appConfig, reporter)).ImportWizard(appConfig.ImportConfigsForRun(), string.IsNullOrWhiteSpace(folder) ? null : new DirectoryInfo(Path.GetFullPath(folder)), auto, noactions, force, token, string.IsNullOrWhiteSpace(config) ? null : config))
                            Environment.ExitCode = (int)ExitCode.NotFinished;   // no source, no config, or aborted: the import didn't run
                        break;

                    case Operation.Hash:
                        ShowTitle("Hash", settings);
                        if (!IsFolderValid(folder)) return;
                        new Verify(reporter).HashFolder(new DirectoryInfo(Path.GetFullPath(folder)), null, token);
                        break;

                    case Operation.Verify:
                        ShowTitle("Verify", settings);
                        if (!IsFolderValid(folder)) return;
                        new Verify(reporter).VerifyFolder(new DirectoryInfo(Path.GetFullPath(folder)), token);
                        break;

                    case Operation.Diff:
                        ShowTitle("Diff", settings);
                        if (!IsFolderValid(folder)) return;
                        if (!IsFolderValid(reference)) return;
                        new Verify(reporter).DiffFolder(new DirectoryInfo(Path.GetFullPath(folder)), new DirectoryInfo(Path.GetFullPath(reference)), token);
                        break;

                    case Operation.Cleanup:
                        ShowTitle("Cleanup", settings);
                        if (!IsFolderValid(folder)) return;
                        new Raw(reporter, ConfigurationsOf(settings)).CleanupFolder(new DirectoryInfo(Path.GetFullPath(folder)), simulate, token);
                        break;

                    case Operation.Rename:
                        ShowTitle("Rename", settings);
                        if (!IsFolderValid(folder)) return;
                        appConfig = ConfigurationsOf(settings);
                        RenameConfig? renameConfig;
                        if (!appConfig.RenameConfigs.TryGetValue(config, out renameConfig))
                        {
                            Error("Given rename configuration does not exist!");
                            return;
                        }
                        new Rename(reporter).RenameFilesInFolder(new DirectoryInfo(Path.GetFullPath(folder)), renameConfig, null, simulate, token);
                        break;

                    case Operation.Resize:
                        ShowTitle("Resize", settings);
                        if (!IsFolderValid(folder)) return;
                        appConfig = ConfigurationsOf(settings);
                        ResizeConfig? resizeConfig;
                        if (!appConfig.ResizeConfigs.TryGetValue(config, out resizeConfig))
                        {
                            Error("Given resize configuration does not exist!");
                            return;
                        }
                        new Resize(reporter).ResizeFilesInFolder(new DirectoryInfo(Path.GetFullPath(folder)), resizeConfig, null, force, token);
                        break;

                    case Operation.Measure:
                        ShowTitle("Measure", settings);
                        if (!IsFolderValid(folder)) return;
                        appConfig = ConfigurationsOf(settings);
                        new Measure(reporter, Platform.ThisComputer, JpgAndRawFolders.Of(appConfig), appConfig.RateSettings).MeasureFolder(new DirectoryInfo(Path.GetFullPath(folder)), force, token);
                        break;

                    case Operation.Convert:
                        ShowTitle("Convert", settings);
                        if (!IsFolderValid(folder)) return;
                        appConfig = ConfigurationsOf(settings);
                        ConvertConfig? convertConfig;
                        if (!appConfig.ConvertConfigs.TryGetValue(config, out convertConfig))
                        {
                            Error("Given convert configuration does not exist!");
                            return;
                        }
                        new Conversion(reporter).ConvertFilesInFolder(new DirectoryInfo(Path.GetFullPath(folder)), convertConfig, null, token);
                        break;

                    case Operation.Web:
                        ShowTitle("Web", settings);
                        string? webConfigFile = null;
                        if (!string.IsNullOrWhiteSpace(configfile))
                        {
                            webConfigFile = Path.GetFullPath(configfile);
                            if (!File.Exists(webConfigFile))
                            {
                                Error($"The configurations file {webConfigFile} doesn't exist!");
                                return;
                            }
                        }
                        // Only the JSON: the web shows a mistake in a configuration on its pages
                        var configurationsPath = settings.EnsureConfigFile();
                        string address;
                        try
                        {
                            address = WebStart.AddressOf(JObject.Parse(File.ReadAllText(configurationsPath)), appSettings);
                        }
                        catch (JsonException ex)
                        {
                            Error($"The configurations file {configurationsPath} has an error: {ex.Message}");
                            return;
                        }
                        var programFolderPath = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
                        var webStart = WebStart.Find(programFolderPath, StartedByDotnet ? Environment.ProcessPath : null, webConfigFile);
                        if (webStart == null)
                        {
                            Error($"The web ({WebStart.Name}) isn't in {programFolderPath}!");
                            return;
                        }
                        // Waits for the web, or the prompt would come back while the web still writes into the console
                        using (var web = Process.Start(webStart)!)
                        {
                            webProcess = web;
                            if (WebStart.WaitUntilListening(address, () => !web.HasExited, WebStart.TimeToListen, token))
                            {
                                try
                                {
                                    Process.Start(WebStart.Browser(address))?.Dispose();
                                }
                                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
                                {
                                    reporter.Warning($"The browser couldn't be opened ({ex.Message}). Open {address} by hand.");
                                }
                            }
                            else if (!web.HasExited && !token.IsCancellationRequested)
                                reporter.Warning($"The web didn't answer at {address} within a minute, so the browser isn't opened. Open {address} by hand once it's started.");
                            web.WaitForExit();
                            Environment.ExitCode = web.ExitCode;
                        }
                        break;

                    case Operation.FolderInfo:
                        ShowTitle("FolderInfo", settings);
                        if (!IsFolderValid(folder)) return;
                        new Raw(reporter, ConfigurationsOf(settings)).PrintFolderInfo(new DirectoryInfo(Path.GetFullPath(folder)), token);
                        break;

                    case Operation.Library:
                        ShowTitle("Library", settings);
                        if (!string.IsNullOrWhiteSpace(folder) && !IsFolderValid(folder)) return;
                        settings.LibraryStart.CheckBeforeAnUpdate();
                        new LibraryUpdate(reporter, ConfigurationsOf(settings), settings.LibraryPath).Update(string.IsNullOrWhiteSpace(folder) ? null : new DirectoryInfo(Path.GetFullPath(folder)), token);
                        break;

                    default:
                        DisplayHelp(version, function, settings);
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
                awake?.Dispose();
                // A run that finished but reported errors ends with exit code 3, so a script or a scheduled task can tell: e.g. a
                // Verify that found damage, a Hash or Verify with invalid files, a Resize whose files failed. One that didn't run
                // or didn't finish has 2 already; warnings alone keep 0.
                if (Environment.ExitCode == (int)ExitCode.Succeeded && reporter.Errors > 0) Environment.ExitCode = (int)ExitCode.FinishedWithErrors;
            }
        }

        // The options given that the command doesn't use (see CommandLine.IsUsedBy)
        private static List<CommandLineOption> ignoredOptions = new();

        // Keeps the computer from going to sleep while a command works (see KeepAwake)
        private static KeepAwake.Request? awake = null;

        // The program and its configurations file tell which copy runs, as several may be installed. A run that reads the
        // configurations file (Cleanup and FolderInfo for the JPG and RAW folders) syncs it with the central file first, if
        // there's one; the others don't, so they never wait for the NAS. The web syncs on its pages.
        private static void ShowTitle(string name, ConfigService settings)
        {
            reporter.Title($"FDR Tools {version} - {name}");
            var sync = operation != Operation.Web && CommandLine.IsUsedBy(CommandLineOption.ConfigFile, operation) ? settings.Sync() : null;

            if (operation == Operation.Help || verbose)
            {
                reporter.Info($"Program: {ProgramPath}");
                string configurations;
                try
                {
                    configurations = settings.ConfigPath;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    configurations = ex.Message;
                }
                reporter.Info($"Configurations: {configurations}");
                if (sync != null && ConfigSync.StateOf(sync) is string state) reporter.Info(state);
                if (awake?.Description is string sleep) reporter.Info(sleep);
            }

            foreach (var option in ignoredOptions)
                reporter.Warning($"{CommandLine.NameOf(option)} has no effect with {CommandLine.NameOf(operation)}, it's ignored.");
            if (sync != null)
                foreach (var message in ConfigSync.MessagesOf(sync)) reporter.Report(message.Text, message.Type);

            reporter.Info("");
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
            // This install's own settings, next to the program. AppContext.BaseDirectory, unlike the assembly's location, works
            // in a single-file build too.
            var path = Path.Combine(AppContext.BaseDirectory, ConfigService.SettingsFileName);
            try
            {
                // Newtonsoft.Json, as the Microsoft configuration libraries aren't part of the runtime FDR.exe runs on
                appSettings = JObject.Parse(File.ReadAllText(path));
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

        // A file with an error isn't replaced by its previous version on its own (the user's call): the error says where that's
        // brought back
        private static AppConfig ConfigurationsOf(ConfigService settings)
        {
            try
            {
                return settings.Current;
            }
            catch (InvalidDataException ex) when (settings.NoteOnPreviousVersion() is string note)
            {
                throw new InvalidDataException($"{ex.Message} {note}", ex);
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
            reporter.Info($"See help for details: {ProgramName} -help");
            Environment.Exit((int)ExitCode.InvalidCommandLine);
        }

        // The usage with the commands, the options and the exit codes: the help without a command, and what options without a
        // command get
        private static void DisplayUsage()
        {
            reporter.Info("Usage:");
            reporter.Info($"  {ProgramName} <command> [options]");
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

        private static void DisplayHelp(string version, string? function, ConfigService settings)
        {
            var func = function?.Trim().ToLower();
            ShowTitle("Help" + (string.IsNullOrWhiteSpace(func) ? "" : ": " + func), settings);

            if (string.IsNullOrWhiteSpace(func))
                DisplayUsage();
            else if (!CommandLine.TryFind("-" + func, out Operation command))
            {
                reporter.Error("Invalid command: " + func);
                OfferHelpAndExit();
            }
            else
            {
                // The whole command line first, from the attributes the parser goes by, so it's always right; then what it does
                reporter.Info($"Usage: {ProgramName} {CommandLine.UsageOf(command)}");
                reporter.Info("");
                reporter.Info("Options:");
                Common.ShowAttributeHelp(reporter, CommandLine.GetOptionHelpList(command), false);
                // What it does (the web shows the same on the command's page), and the settings of the ones that have some
                if (command == Operation.Import)
                    Import.ShowImportHelp(reporter);
                else if (command == Operation.Rename)
                    Rename.ShowRenameHelp(reporter);
                else if (command == Operation.Resize)
                    Resize.ShowResizeHelp(reporter);
                else if (command == Operation.Convert)
                    Conversion.ShowConvertHelp(reporter);
                else
                    CommandHelp.Show(reporter, command);
            }
        }

        // How the program was started, as the help's usage shows it: by the name of the file started (FDR.exe, a single-file
        // build's FDR on Linux, or a copy's own name), or as dotnet and its DLL
        private static string ProgramName => StartedByDotnet ? "dotnet " + Path.GetFileName(ProgramPath) : Path.GetFileName(ProgramPath);

        // The program's file: the one started, or its DLL when dotnet started it. The assembly's location, which the help showed
        // before, is empty in a single-file build.
        private static string ProgramPath => StartedByDotnet ? Path.Combine(AppContext.BaseDirectory, typeof(Program).Assembly.GetName().Name + ".dll") : Environment.ProcessPath!;

        private static bool StartedByDotnet => Environment.ProcessPath is not string path || Path.GetFileNameWithoutExtension(path).Equals("dotnet", StringComparison.OrdinalIgnoreCase);
    }
}
