using System;

namespace FDR.Tools.Library
{
    // What the program asks of the system it runs on, where a test gives its own: whether it's Windows, where FastStone's marks
    // are set, and the two places an empty setting names, so no test reaches the user's real files there
    public sealed class Platform
    {
        public Platform(bool isWindows, string applicationDataFolderPath, string localApplicationDataFolderPath)
        {
            ArgumentNullException.ThrowIfNull(applicationDataFolderPath);
            ArgumentNullException.ThrowIfNull(localApplicationDataFolderPath);
            IsWindows = isWindows;
            ApplicationDataFolderPath = applicationDataFolderPath;
            LocalApplicationDataFolderPath = localApplicationDataFolderPath;
        }

        public static Platform ThisComputer { get; } = new(OperatingSystem.IsWindows(), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

        public bool IsWindows { get; }

        // The user's settings: %APPDATA%, ~/.config on Linux; empty where the system has none, e.g. for a Linux service without a
        // home folder
        public string ApplicationDataFolderPath { get; }

        // This computer's own data: %LOCALAPPDATA%, ~/.local/share on Linux; empty where the system has none
        public string LocalApplicationDataFolderPath { get; }
    }
}
