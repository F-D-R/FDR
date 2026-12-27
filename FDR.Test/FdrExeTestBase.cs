using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using FDR.Tools.Library;
using Newtonsoft.Json;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace FDR.Test
{
    // Runs FDR.exe as a script would, from a copy of its build with configurations of its own, never the user's real ones
    public abstract class FdrExeTestBase
    {
        protected string tempFolderPath = "";
        protected string fdrFolderPath = "";
        protected string workFolderPath = "";
        protected string destinationFolderPath = "";

        // A run's exit code, the lines of its output, its error output, which FDR.exe doesn't use, and its output as it was
        // written, e.g. into a file
        protected sealed record RunResult(int ExitCode, string[] Lines, string ErrorOutput, string Output);

        [OneTimeSetUp]
        public void CopyFdrWithTheTestSettings()
        {
            tempFolderPath = Path.Combine(Path.GetTempPath(), "FDR.Test_" + Guid.NewGuid());
            fdrFolderPath = Path.Combine(tempFolderPath, "fdr");
            workFolderPath = Path.Combine(tempFolderPath, "work");
            destinationFolderPath = Path.Combine(tempFolderPath, "destination");
            CopyFdr(fdrFolderPath, TestConfigurations());
        }

        [OneTimeTearDown]
        public void DeleteTheTempFolder()
        {
            if (Directory.Exists(tempFolderPath)) Directory.Delete(tempFolderPath, true);
        }

        [SetUp]
        public void CreateTheFolders()
        {
            Directory.CreateDirectory(workFolderPath);
            Directory.CreateDirectory(destinationFolderPath);
        }

        [TearDown]
        public void DeleteTheFolders()
        {
            Directory.Delete(workFolderPath, true);
            Directory.Delete(destinationFolderPath, true);
        }

        // The AI model's folder in the test's own, as FDR.exe runs with the computer's own places: the tests then don't depend on
        // whether this computer has the model
        protected string TestModelFolderPath => Path.Combine(tempFolderPath, "model");

        protected string TestRateSettings => $$"""{ "AiModel": { "Folder": {{JsonConvert.ToString(TestModelFolderPath)}} } }""";

        private string TestConfigurations()
        {
            var destination = destinationFolderPath.Replace(@"\", @"\\");
            return $$"""
            {
              "FormatVersion": 1,
              {{LibrarySettingOf(fdrFolderPath)}},
              "RateSettings": {{TestRateSettings}},
              "RenameConfigs": {
                "x": { "FilenamePattern": "{name}_x" },
                "same": { "FilenamePattern": "same" }
              },
              "ResizeConfigs": {
                "small": { "FileFilter": "*.jpg", "FilenamePattern": "small/{name}", "ResizeMethod": "max_height", "MaxWidth": 1000, "MaxHeight": 50 }
              },
              "ConvertConfigs": {
                "jpg": { "ExtensionCase": "upper" }
              },
              "ImportConfigs": {
                "import": { "Name": "import", "DestRoot": "{{destination}}", "DestStructure": "date", "DateFormat": "yyyyMMdd", "Actions": [ { "Type": "rename", "Config": "x" } ] }
              }
            }
            """;
        }

        protected static string BuildFolderPath => typeof(FdrExeTestBase).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "FdrBuildFolder").Value!;

        protected static string PlaceOf(string folderPath) => Path.Combine(folderPath, "configurations");

        // Never with the web, so -web can't start one in a test
        protected static void CopyFdrBuild(string folderPath)
        {
            Directory.CreateDirectory(folderPath);
            foreach (var file in Directory.GetFiles(BuildFolderPath))
                if (Path.GetFileName(file) is not (ConfigService.SettingsFileName or ConfigService.InitialFileName) && !Path.GetFileName(file).StartsWith(WebStart.Name + "."))
                    File.Copy(file, Path.Combine(folderPath, Path.GetFileName(file)));
        }

        protected static string ConfigurationsFileOf(string folderPath) => Path.Combine(PlaceOf(folderPath), "configurations.json");

        protected static string LibraryOf(string folderPath) => Path.Combine(PlaceOf(folderPath), "library.db");

        // For the configurations of each test that runs -library, as without it they'd mean the user's real library
        protected static string LibrarySettingOf(string folderPath) => $"\"{nameof(AppConfig.LibraryDatabaseFile)}\": {JsonConvert.ToString(LibraryOf(folderPath))}";

        // An appsettings.json without a configurations file would mean the user's real one
        protected static void CopyFdr(string folderPath, string? configurations)
        {
            CopyFdrBuild(folderPath);
            var configurationsFile = ConfigurationsFileOf(folderPath);
            File.WriteAllText(Path.Combine(folderPath, ConfigService.SettingsFileName), $$"""{ "{{ConfigService.FileSetting}}": {{JsonConvert.ToString(configurationsFile)}} }""");
            if (configurations != null)
            {
                Directory.CreateDirectory(PlaceOf(folderPath));
                File.WriteAllText(configurationsFile, configurations);
            }
        }

        // The verbose line of a command that keeps the computer awake (see KeepAwake), which only Windows has
        protected const string AwakeLine = "The computer won't go to sleep on its own until the run ends; on battery only 5 minutes later than usual.";
        protected static string[] AwakeLines => OperatingSystem.IsWindows() ? [AwakeLine] : [];

        // Runs the copy with the test settings, in the work folder
        protected RunResult Run(params string[] arguments)
        {
            return RunFdr(fdrFolderPath, arguments);
        }

        protected RunResult RunFdr(string folderPath, params string[] arguments)
        {
            if (arguments.Contains("-library") && !File.ReadAllText(ConfigurationsFileOf(folderPath)).Contains(LibrarySettingOf(folderPath))) throw new InvalidOperationException("Without its setting it's the user's real library.");
            return RunProgram(Path.Combine(folderPath, "FDR.exe"), arguments);
        }

        // Runs the copy's FDR.dll with dotnet, as it's started on Linux
        protected RunResult RunFdrWithDotnet(string folderPath, params string[] arguments)
        {
            return RunProgram("dotnet", new[] { Path.Combine(folderPath, "FDR.dll") }.Concat(arguments).ToArray());
        }

        // Runs a program file, e.g. a copy of FDR.exe under another name, or dotnet with a DLL
        protected RunResult RunProgram(string program, params string[] arguments)
        {
            var start = new ProcessStartInfo(program)
            {
                WorkingDirectory = workFolderPath,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (var argument in arguments) start.ArgumentList.Add(argument);

            using var process = Process.Start(start)!;
            process.StandardInput.Close();      // no keyboard, so a question counts as aborted
            var output = process.StandardOutput.ReadToEndAsync();
            var errorOutput = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(60000))
            {
                process.Kill(true);
                Assert.Fail($"FDR.exe {string.Join(" ", arguments)} didn't finish in a minute");
            }
            process.WaitForExit();              // until the output has been read to its end

            TestContext.Out.WriteLine($"FDR.exe {string.Join(" ", arguments)} -> exit code {process.ExitCode}");
            TestContext.Out.WriteLine(output.Result);

            // The lines as a console shows them: the progress overwrites its line (after a \r), and so does the message after it,
            // padded with spaces to cover the progress
            var lines = output.Result.Split(Environment.NewLine).Select(line => line.Split('\r').Last().TrimEnd()).ToArray();
            return new RunResult(process.ExitCode, lines, errorOutput.Result, output.Result);
        }

        // A file of the given date, with its name as its content
        protected static void CreateFile(string path, DateTime date)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, Path.GetFileName(path));
            File.SetCreationTime(path, date);
            File.SetLastWriteTime(path, date);
        }

        protected static void CreateJpg(string path, int width, int height)
        {
            using var image = new Image<Rgba32>(width, height);
            image.SaveAsJpeg(path);
        }
    }
}
