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
    // Runs FDR.exe as a script would: from a copy of its build folder in a temp folder, with configurations of the tests' own
    // in a place of the copy's own (never the user's real configurations), with its output redirected and without a keyboard.
    // Each test gets an empty work folder and an empty import destination.
    public abstract class FdrExeTestBase
    {
        protected string tempFolderPath = "";
        protected string fdrFolderPath = "";
        protected string workFolderPath = "";
        protected string destinationFolderPath = "";

        // A run's exit code, the lines of its output, and its error output, which FDR.exe doesn't use
        protected sealed record RunResult(int ExitCode, string[] Lines, string ErrorOutput);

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

        // The configurations the tests name: two renames, a resize, a conversion, and an import into the destination folder with
        // the first rename as its action. There's no web URL, so -web stops with an error instead of starting the web.
        private string TestConfigurations()
        {
            var destination = destinationFolderPath.Replace(@"\", @"\\");
            return $$"""
            {
              "FormatVersion": 1,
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

        // Where FDR.exe is built
        protected static string BuildFolderPath => typeof(FdrExeTestBase).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "FdrBuildFolder").Value!;

        // The place of a copy's configurations: a folder of its own
        protected static string PlaceOf(string folderPath) => Path.Combine(folderPath, "configurations");

        // A copy of FDR.exe's build, without its appsettings.json and its initial file, which are the package's
        protected static void CopyFdrBuild(string folderPath)
        {
            Directory.CreateDirectory(folderPath);
            foreach (var file in Directory.GetFiles(BuildFolderPath))
                if (Path.GetFileName(file) is not (ConfigService.SettingsFileName or ConfigService.InitialFileName))
                    File.Copy(file, Path.Combine(folderPath, Path.GetFileName(file)));
        }

        // A copy's configurations file, in a folder of its own
        protected static string ConfigurationsFileOf(string folderPath) => Path.Combine(PlaceOf(folderPath), "configurations.json");

        // A copy of FDR.exe's build whose appsettings.json names a configurations file of the copy's own, as an appsettings.json
        // without one means the user's real configurations. The given configurations go into it, or none (null). The other
        // settings given go into appsettings.json too (e.g. the web's address).
        protected static void CopyFdr(string folderPath, string? configurations, string otherSettings = "")
        {
            CopyFdrBuild(folderPath);
            var configurationsFile = ConfigurationsFileOf(folderPath);
            File.WriteAllText(Path.Combine(folderPath, ConfigService.SettingsFileName), $$"""{ "{{ConfigService.FileSetting}}": {{JsonConvert.ToString(configurationsFile)}}{{(otherSettings == "" ? "" : ", " + otherSettings)}} }""");
            if (configurations != null)
            {
                Directory.CreateDirectory(PlaceOf(folderPath));
                File.WriteAllText(configurationsFile, configurations);
            }
        }

        // Runs the copy with the test settings, in the work folder
        protected RunResult Run(params string[] arguments)
        {
            return RunFdr(fdrFolderPath, arguments);
        }

        protected RunResult RunFdr(string folderPath, params string[] arguments)
        {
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
            return new RunResult(process.ExitCode, lines, errorOutput.Result);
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
