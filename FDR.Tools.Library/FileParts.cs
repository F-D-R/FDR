using System;
using System.IO;
using Microsoft.Win32.SafeHandles;

namespace FDR.Tools.Library
{
    // A file read in parts, for the few places of a large file that are needed (e.g. the JPEG in a RAW): its start once, where
    // the formats keep their structures, and other parts where they're asked for. On the NAS each read costs about 7.5 ms on top
    // of its bytes, so the start is read in one go, and a part outside it is read with the bytes after it (ReadAheadLength), as
    // the next part asked for is often right there (the next segment of a JPEG). A part asked for has to lie inside the file.
    internal sealed class FileParts
    {
        // How much of the start is read at once: a CR3's or a CR2's structures, and a CR3's preview, lie within it
        internal const int StartLength = 1024 * 1024;
        private const int ReadAheadLength = 64 * 1024;

        private readonly SafeFileHandle? handle;
        private readonly byte[] start;
        private byte[] recent = [];
        private long recentOffset;

        // A file already in memory, e.g. in the tests
        public FileParts(byte[] bytes)
        {
            ArgumentNullException.ThrowIfNull(bytes);
            start = bytes;
            Length = bytes.Length;
        }

        public FileParts(SafeFileHandle handle, int startLength = StartLength)
        {
            ArgumentNullException.ThrowIfNull(handle);
            this.handle = handle;
            Length = RandomAccess.GetLength(handle);
            start = new byte[(int)Math.Min(Length, startLength)];
            ReadExactly(0, start);
        }

        public long Length { get; }

        // count bytes from offset; a part that isn't in the file is an InvalidDataException, as a RAW's structure pointed there
        public ReadOnlySpan<byte> Read(long offset, int count)
        {
            if (offset < 0 || count < 0 || offset > Length - count) throw new InvalidDataException($"A part lies outside the file (at byte {offset}).");
            if (offset + count <= start.Length) return start.AsSpan((int)offset, count);
            if (offset >= recentOffset && offset + count <= recentOffset + recent.Length) return recent.AsSpan((int)(offset - recentOffset), count);

            recent = new byte[(int)Math.Min(Length - offset, Math.Max(count, ReadAheadLength))];
            recentOffset = offset;
            ReadExactly(offset, recent);
            return recent.AsSpan(0, count);
        }

        private void ReadExactly(long offset, Span<byte> buffer)
        {
            // A file in memory has all its bytes in the start
            if (handle == null) throw new InvalidOperationException("The bytes aren't in the file's start.");
            int done = 0;
            while (done < buffer.Length)
            {
                int read = RandomAccess.Read(handle, buffer[done..], offset + done);
                if (read == 0) throw new InvalidDataException("The file ended while it was read.");
                done += read;
            }
        }
    }
}
