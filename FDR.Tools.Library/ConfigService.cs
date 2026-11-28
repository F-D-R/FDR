using System;
using System.IO;

namespace FDR.Tools.Library
{
    // Loads the settings file and hands out its configuration. When the file has changed since (edited by hand, or later
    // saved from the web), it's read again on the next request. A configuration once handed out never changes: a run keeps
    // the one it started with, and the next run gets the new one. The web has one of these as a singleton, the command line
    // creates one for its run.
    public sealed class ConfigService
    {
        private readonly object sync = new();
        private AppConfig? current;
        private DateTime loadedWriteTime;
        private long loadedLength;

        // Without a path it's the appsettings.json next to the program
        public ConfigService(string? configPath = null)
        {
            ConfigPath = string.IsNullOrWhiteSpace(configPath) ? AppConfig.DefaultPath : configPath;
        }

        public string ConfigPath { get; }

        // Throws like AppConfig.Load if the file is missing or invalid
        public AppConfig Current
        {
            get
            {
                lock (sync)
                {
                    // The file's date and size are taken before reading it, so a change made while it's read is seen next time
                    var file = new FileInfo(ConfigPath);
                    if (current == null || !file.Exists || file.LastWriteTimeUtc != loadedWriteTime || file.Length != loadedLength)
                    {
                        current = AppConfig.Load(ConfigPath);
                        loadedWriteTime = file.LastWriteTimeUtc;
                        loadedLength = file.Length;
                    }
                    return current;
                }
            }
        }
    }
}
