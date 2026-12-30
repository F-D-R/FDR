using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FDR.Tools.Library
{
    // Keeps other saves of a configurations file out by the lock file's existence, which the NAS enforces for its clients and its
    // own processes alike, unlike a lock held by an open file
    public sealed class ConfigLock : IDisposable
    {
        public static readonly TimeSpan LeftoverAge = TimeSpan.FromSeconds(10);

        private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(50);

        private const int ReleaseAttempts = 40;

        private const int BeingDeletedAttempts = 40;

        private readonly string lockPath;
        private readonly string id;

        private ConfigLock(string lockPath, string id)
        {
            this.lockPath = lockPath;
            this.id = id;
        }

        public static string PathOf(string configPath) => configPath + ".lock";

        // A leftover is taken over at once when its process on this computer is gone, otherwise once it has stood for the
        // leftover age by this save's own stopwatch, as the computers' clocks needn't agree
        public static ConfigLock Take(string configPath, TimeSpan leftoverAge)
        {
            var lockPath = PathOf(configPath);
            Directory.CreateDirectory(Path.GetDirectoryName(lockPath)!);
            var id = Guid.NewGuid().ToString("N");
            var content = ContentOf(id);
            string? seen = null;
            var standing = Stopwatch.StartNew();
            while (!TryCreate(lockPath, content))
            {
                var other = TryRead(lockPath);
                if (other != null && other != seen)
                {
                    seen = other;
                    standing.Restart();
                }
                if (other != null && (IsLeftByAProcessGone(other) || standing.Elapsed >= leftoverAge))
                {
                    // Only if it's still the same, not one another save has just taken
                    if (TryRead(lockPath) == other) TryDelete(lockPath);
                    continue;
                }
                Thread.Sleep(Pause);
            }
            return new ConfigLock(lockPath, id);
        }

        // False when another save took it over, e.g. while this one stalled on a slow write
        public bool IsStillOwn()
        {
            return TryRead(lockPath) is string content && IdOf(content) == id;
        }

        // Another program reading the lock keeps it from being deleted for a moment. Given up after a while, it's taken over as
        // a leftover, rather than failing a save that's done.
        public void Dispose()
        {
            for (var attempt = 1; attempt <= ReleaseAttempts && IsStillOwn(); attempt++)
            {
                if (TryDelete(lockPath)) return;
                Thread.Sleep(Pause);
            }
        }

        // Who took it and when, for people to read; the id tells the saves apart
        private static string ContentOf(string id)
        {
            using var process = Process.GetCurrentProcess();
            return new JObject()
            {
                ["Computer"] = Environment.MachineName,
                ["ProcessId"] = Environment.ProcessId,
                ["ProcessStarted"] = process.StartTime.ToUniversalTime(),
                ["Taken"] = DateTime.Now,
                ["Id"] = id
            }.ToString();
        }

        private static bool TryCreate(string lockPath, string content)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    using var stream = WhileBeingDeleted(() => new FileStream(lockPath, FileMode.CreateNew, FileAccess.Write, FileShare.None));
                    using var writer = new StreamWriter(stream, new UTF8Encoding(false));
                    writer.Write(content);
                    return true;
                }
                // Told by the error where it can be: asked afterwards, whether the lock is there can be answered from a share's
                // cache, which may still say "not found" while another computer holds it
                catch (IOException error) when (IsFileExistsError(error) || File.Exists(lockPath))
                {
                    return false;
                }
                catch (IOException) when (attempt < 3)
                {
                    // Taken and given back meanwhile
                }
            }
        }

        // Windows' ERROR_FILE_EXISTS, in the low word of its HRESULT
        internal static bool IsFileExistsError(IOException error)
        {
            return OperatingSystem.IsWindows() && (error.HResult & 0xFFFF) == 80;
        }

        // Letting the lock be deleted meanwhile: a waiting save reads it every pause, and on Windows on the same timer ticks as the
        // save giving it back tries to delete it, so a read that kept the delete out could do so on every try
        internal static FileStream OpenForReading(string lockPath)
        {
            return new FileStream(lockPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }

        private static string? TryRead(string lockPath)
        {
            try
            {
                return WhileBeingDeleted(() =>
                {
                    using var reader = new StreamReader(OpenForReading(lockPath));
                    return reader.ReadToEnd();
                });
            }
            catch (IOException)
            {
                return null;
            }
        }

        private static bool TryDelete(string lockPath)
        {
            try
            {
                return WhileBeingDeleted(() =>
                {
                    File.Delete(lockPath);
                    return true;
                });
            }
            catch (IOException)
            {
                return false;
            }
        }

        // Windows refuses to open a file being deleted until it's gone, saying access is denied, so that's tried again for a while
        internal static T WhileBeingDeleted<T>(Func<T> action)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return action();
                }
                catch (UnauthorizedAccessException) when (attempt < BeingDeletedAttempts)
                {
                    Thread.Sleep(Pause);
                }
            }
        }

        private static string? IdOf(string content)
        {
            try
            {
                return (string?)JObject.Parse(content)["Id"];
            }
            catch (JsonException)
            {
                return null;
            }
        }

        // A process id can be used again, so its start time tells whether it's still the same process: to within a second, as on
        // Linux each program works the start time out from its own look at the clock, a few milliseconds off another's
        private static readonly TimeSpan StartTimeTolerance = TimeSpan.FromSeconds(1);

        private static bool IsLeftByAProcessGone(string content)
        {
            try
            {
                var owner = JObject.Parse(content);
                if (!string.Equals((string?)owner["Computer"], Environment.MachineName, StringComparison.OrdinalIgnoreCase)) return false;
                if ((int?)owner["ProcessId"] is not int processId || (DateTime?)owner["ProcessStarted"] is not DateTime started) return false;
                try
                {
                    using var process = Process.GetProcessById(processId);
                    return (process.StartTime.ToUniversalTime() - started.ToUniversalTime()).Duration() > StartTimeTolerance;
                }
                catch (ArgumentException)
                {
                    return true;
                }
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or Win32Exception or NotSupportedException or FormatException or InvalidCastException)
            {
                return false;
            }
        }
    }
}
