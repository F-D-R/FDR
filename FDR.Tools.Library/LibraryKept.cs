using System;
using System.Buffers.Binary;
using System.IO;

namespace FDR.Tools.Library
{
    // What was read from the library's file, with the settings it was read with, kept in memory while the file is unchanged
    internal sealed class LibraryKept<T>
    {
        // Where SQLite counts the changes in its file
        private const int ChangesAt = 24;

        private readonly object sync = new();
        private (string Path, DateTime Modified, uint Changes)? readFrom;
        private string? readWith;
        private T? kept;

        public T? Load(string libraryPath, string settings, Func<T?> read)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(libraryPath);
            lock (sync)
            {
                // Looked at before the reading, so a change during it is read the next time
                var state = StateOf(libraryPath);
                if (state != null && state == readFrom && settings == readWith) return kept;
                kept = read();
                (readFrom, readWith) = (state, settings);
                return kept;
            }
        }

        // The date alone isn't enough: Windows may set it only when the program that writes the file closes it
        private static (string, DateTime, uint)? StateOf(string path)
        {
            var file = new FileInfo(path);
            if (!file.Exists) return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var start = new byte[ChangesAt + sizeof(uint)];
            return stream.ReadAtLeast(start, start.Length, false) < start.Length ? null : (path, file.LastWriteTimeUtc, BinaryPrimitives.ReadUInt32BigEndian(start.AsSpan(ChangesAt)));
        }
    }
}
