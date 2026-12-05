using System;
using System.Diagnostics;
using System.IO;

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

        // What starts the web in the given folder, or null when it isn't there. When dotnet started the command line (its path
        // given), the same dotnet runs the web's DLL, as it's known to work on this machine, while the web's program file would
        // have to find .NET by itself; otherwise the web's own program file starts (FDR.Web.exe on Windows, FDR.Web elsewhere),
        // or, without one, dotnet runs its DLL.
        public static ProcessStartInfo? Find(string folderPath, string? dotnetPath)
        {
            var dllPath = Path.Combine(folderPath, Name + ".dll");
            var programPath = Path.Combine(folderPath, OperatingSystem.IsWindows() ? Name + ".exe" : Name);
            if (dotnetPath != null && File.Exists(dllPath)) return RunWithDotnet(dotnetPath, dllPath);
            if (File.Exists(programPath)) return new ProcessStartInfo(programPath);
            if (File.Exists(dllPath)) return RunWithDotnet("dotnet", dllPath);
            return null;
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
