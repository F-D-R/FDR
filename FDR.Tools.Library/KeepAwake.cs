using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;

namespace FDR.Tools.Library
{
    // Keeps the computer from going to sleep on its own while a command or a run works, as copy programs do, since in standby
    // Windows pauses the program and turns the network off. The screen still turns off; on battery Windows ends the request
    // 5 minutes after the computer would have gone to sleep. Elsewhere nothing is held (the NAS doesn't sleep).
    public static class KeepAwake
    {
        private static readonly object sync = new();
        private static readonly List<Request> requests = new();
        private static int pauses = 0;

        // How many requests of this process keep the computer awake right now
        internal static int Held
        {
            get { lock (sync) return requests.Count(request => request.IsSet); }
        }

        // Until the request is disposed. The reason shows in `powercfg /requests`.
        public static Request While(string reason)
        {
            var request = new Request(reason);
            lock (sync)
            {
                requests.Add(request);
                if (pauses == 0) request.Set();
            }
            return request;
        }

        // While the program only waits for the user's answer, the computer may go to sleep as usual
        public static IDisposable Paused()
        {
            lock (sync)
                if (pauses++ == 0) requests.ForEach(request => request.Clear());
            return new Pause();
        }

        private sealed class Pause : IDisposable
        {
            private bool disposed = false;

            public void Dispose()
            {
                lock (sync)
                {
                    if (disposed) return;
                    disposed = true;
                    if (--pauses == 0) requests.ForEach(request => request.Set());
                }
            }
        }

        public sealed class Request : IDisposable
        {
            private IntPtr handle = IntPtr.Zero;
            private string? problem = null;

            internal Request(string reason)
            {
                if (!OperatingSystem.IsWindows()) return;
                var text = Marshal.StringToHGlobalUni(reason);
                try
                {
                    var context = new ReasonContext() { Version = 0, Flags = SimpleString, SimpleReasonString = text };
                    handle = PowerCreateRequest(ref context);
                    if (handle == InvalidHandle)
                    {
                        handle = IntPtr.Zero;
                        problem = LastError();
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(text);
                }
            }

            internal bool IsSet { get; private set; } = false;

            // For the run's verbose details; null where there's nothing to hold
            public string? Description => !OperatingSystem.IsWindows() ? null
                : problem == null ? "The computer won't go to sleep on its own until the run ends; on battery only 5 minutes later than usual."
                : $"The computer may go to sleep during the run, as Windows refused to keep it awake: {problem}";

            // Set, cleared and disposed under the lock of the list
            internal void Set()
            {
                if (handle == IntPtr.Zero || IsSet) return;
                if (PowerSetRequest(handle, SystemRequired))
                    IsSet = true;
                else
                    problem ??= LastError();
            }

            internal void Clear()
            {
                if (!IsSet) return;
                PowerClearRequest(handle, SystemRequired);
                IsSet = false;
            }

            public void Dispose()
            {
                lock (sync)
                {
                    requests.Remove(this);
                    Clear();
                    if (handle != IntPtr.Zero) CloseHandle(handle);
                    handle = IntPtr.Zero;
                }
            }

            private static string LastError() => new Win32Exception(Marshal.GetLastPInvokeError()).Message;
        }

        private const uint SimpleString = 1;                // POWER_REQUEST_CONTEXT_SIMPLE_STRING
        private const int SystemRequired = 1;               // PowerRequestSystemRequired
        private static readonly IntPtr InvalidHandle = new(-1);

        // REASON_CONTEXT with a simple string; the fields after it fill the room of the union's detailed form
        [StructLayout(LayoutKind.Sequential)]
        private struct ReasonContext
        {
            public uint Version;
            public uint Flags;
            public IntPtr SimpleReasonString;
            public uint LocalizedReasonId;
            public uint ReasonStringCount;
            public IntPtr ReasonStrings;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr PowerCreateRequest(ref ReasonContext context);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PowerSetRequest(IntPtr request, int requestType);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PowerClearRequest(IntPtr request, int requestType);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
