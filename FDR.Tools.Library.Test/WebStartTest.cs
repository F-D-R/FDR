using System;
using System.IO;
using NUnit.Framework;
using AwesomeAssertions;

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

            var start = WebStart.Find(tempFolderPath, dotnetPath)!;

            start.FileName.Should().Be(dotnetPath);
            start.ArgumentList.Should().Equal(DllPath);
        }

        [Test]
        public void OtherwiseTheWebsOwnProgramFileStarts()
        {
            CreateFiles("FDR.exe", "FDR.dll", programName, "FDR.Web.dll");

            var start = WebStart.Find(tempFolderPath, null)!;

            start.FileName.Should().Be(ProgramPath);
            start.ArgumentList.Should().BeEmpty();
        }

        [Test]
        public void AWebWithoutADllStartsAsItsProgramFileEvenWhenDotnetStartedTheCommandLine()
        {
            // A single-file build of the web
            CreateFiles("FDR.dll", programName);

            var start = WebStart.Find(tempFolderPath, dotnetPath)!;

            start.FileName.Should().Be(ProgramPath);
            start.ArgumentList.Should().BeEmpty();
        }

        [Test]
        public void AWebWithoutItsProgramFileRunsWithDotnet()
        {
            CreateFiles("FDR.exe", "FDR.dll", "FDR.Web.dll");

            var start = WebStart.Find(tempFolderPath, null)!;

            start.FileName.Should().Be("dotnet");
            start.ArgumentList.Should().Equal(DllPath);
        }

        [Test]
        public void WithoutTheWebThereIsNothingToStart()
        {
            CreateFiles("FDR.exe", "FDR.dll");

            WebStart.Find(tempFolderPath, dotnetPath).Should().BeNull();
            WebStart.Find(tempFolderPath, null).Should().BeNull();
        }
    }
}
