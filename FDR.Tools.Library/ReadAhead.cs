using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace FDR.Tools.Library
{
    // Reads a card's files ahead of the import's copy, in the order they're copied, so the card's reading overlaps the writing:
    // a card reader and the NAS are different devices, so neither waits for the other (measured with an SD card: 30 CR3s took
    // 36.1 s read and written one after the other, 20.7 s read ahead, about the writing alone). It holds at most limit bytes
    // read and not written yet, the file being written included. A file that has to be read whole (a photo to check or to
    // convert) is read even when it's larger than that, but alone, once nothing else is held; any other file larger than that
    // is left to the copy to stream. A file that can't be read stops the reading, and the copy gets its error at that file,
    // after the files before it.
    internal sealed class ReadAhead : IDisposable
    {
        private readonly object sync = new();
        private readonly Queue<(ExifFile File, byte[]? Bytes, long Held, ExceptionDispatchInfo? Error)> read = new();
        private readonly long limit;
        private long held;
        private long heldByTaken;
        private bool stopped;
        private bool finished;
        private readonly Task reading;

        public ReadAhead(IReadOnlyList<ExifFile> files, Func<ExifFile, bool> mustReadWhole, Func<string, byte[]> readFile, long limit)
        {
            ArgumentNullException.ThrowIfNull(files);
            ArgumentNullException.ThrowIfNull(mustReadWhole);
            ArgumentNullException.ThrowIfNull(readFile);
            this.limit = limit;
            reading = Task.Factory.StartNew(() => Read(files, mustReadWhole, readFile), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        private void Read(IReadOnlyList<ExifFile> files, Func<ExifFile, bool> mustReadWhole, Func<string, byte[]> readFile)
        {
            try
            {
                foreach (var file in files)
                {
                    byte[]? bytes = null;
                    long counted = 0;
                    ExceptionDispatchInfo? error = null;
                    try
                    {
                        var length = file.FileInfo.Length;
                        if (mustReadWhole(file) || length <= limit)
                        {
                            lock (sync)
                            {
                                // Until there's room for it, or nothing is held, for a file larger than the limit
                                while (!stopped && held > 0 && held + length > limit) Monitor.Wait(sync);
                                if (stopped) return;
                                held += length;
                                counted = length;
                            }
                            bytes = readFile(file.FullName);
                        }
                    }
                    catch (Exception ex)
                    {
                        error = ExceptionDispatchInfo.Capture(ex);
                    }

                    lock (sync)
                    {
                        read.Enqueue((file, bytes, counted, error));
                        Monitor.PulseAll(sync);
                    }
                    if (error != null) return;
                }
            }
            finally
            {
                lock (sync)
                {
                    finished = true;
                    Monitor.PulseAll(sync);
                }
            }
        }

        // The bytes of the next file to copy, or null for a file the copy streams itself; a file that couldn't be read throws its
        // error here
        public byte[]? Take(ExifFile file)
        {
            ArgumentNullException.ThrowIfNull(file);
            lock (sync)
            {
                while (read.Count == 0 && !finished) Monitor.Wait(sync);
                if (read.Count == 0) throw new InvalidOperationException($"{file.Name} wasn't read ahead!");
                var next = read.Dequeue();
                if (!ReferenceEquals(next.File, file)) throw new InvalidOperationException($"{file.Name} isn't the next file read ahead, {next.File.Name} is!");
                next.Error?.Throw();
                heldByTaken = next.Held;
                return next.Bytes;
            }
        }

        // The file taken last is written, so its bytes no longer count
        public void Written()
        {
            lock (sync)
            {
                held -= heldByTaken;
                heldByTaken = 0;
                Monitor.PulseAll(sync);
            }
        }

        // Stops the reading after the file it reads now, e.g. when the copy is cancelled or fails
        public void Dispose()
        {
            lock (sync)
            {
                stopped = true;
                Monitor.PulseAll(sync);
            }
            reading.Wait();
        }
    }
}
