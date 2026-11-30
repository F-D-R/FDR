using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace FDR.Tools.Library
{
    // Cleanup and FolderInfo report through the IReporter they get
    public sealed class Raw
    {
        private readonly IReporter reporter;

        public Raw(IReporter reporter)
        {
            ArgumentNullException.ThrowIfNull(reporter);
            this.reporter = reporter;
        }

        public void CleanupFolder(DirectoryInfo folder, CancellationToken token)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();

            reporter.Info($"Cleaning up folder {folder}");

            var files = Common.GetFilesWithOutput(reporter, folder, "*.*", true, token);

            var worker = new CleanupWorker(folder, files, reporter);
            try
            {
                worker.CleanupErrorFiles(token);
                worker.CleanupHashFiles(token);
                worker.CleanupRawFiles(token);
            }
            catch (OperationCanceledException)
            {
                // The files in progress were finished (each RAW file with its hash and error file); none are started after that
                throw new OperationCanceledException($"Cleanup cancelled! {worker.RawCount} raw, {worker.HashCount} hash and {worker.ErrCount} error files were deleted so far.");
            }

            reporter.Success($"Cleanup of {folder} folder succeeded: {worker.RawCount} raw, {worker.HashCount} hash and {worker.ErrCount} error files were deleted.", stopwatch.Elapsed);
        }

        private sealed class CleanupWorker
        {
            internal CleanupWorker(DirectoryInfo folder, List<ExifFile> files, IReporter reporter)
            {
                Folder = folder;
                Files = files;
                this.reporter = reporter;
            }

            private const string DEFAULT_RAW_FOLDER = "RAW";

            private readonly IReporter reporter;

            private DirectoryInfo Folder { get; }

            private List<ExifFile> Files { get; }

            private int rawCount = 0;
            public int RawCount => rawCount;

            public void IncrementRawCount() { lock (this) rawCount++; }

            private int hashCount = 0;
            public int HashCount => hashCount;

            public void IncrementHashCount() { lock (this) hashCount++; }

            private int errCount = 0;
            public int ErrCount => errCount;

            public void IncrementErrCount() { lock (this) errCount++; }

            // Checks the files of one type, several at a time, as a timed step: the progress is in percent of these files, and the
            // end message says how many were checked and deleted. The deleted count is read when the step ends. When it's cancelled,
            // the files in progress are finished and the step doesn't end with a "Checked" message.
            private void CheckFiles(List<ExifFile> files, string fileType, Func<int> deleted, CancellationToken token, Action<ExifFile> check)
            {
                var step = reporter.Step($"Checking {files.Count} {fileType} files...", () => $"Checked {files.Count} {fileType} files: {deleted()} deleted.", MessageType.Status);
                var done = 0;
                reporter.Progress(0, files.Count);
                var parallelOptions = new ParallelOptions() { MaxDegreeOfParallelism = 4, CancellationToken = token };
                Parallel.ForEach(files, parallelOptions, file =>
                {
                    try
                    {
                        check(file);
                    }
                    finally
                    {
                        reporter.Progress(Interlocked.Increment(ref done), files.Count);
                    }
                });
                step.Dispose();
            }

            public void CleanupRawFiles(CancellationToken token)
            {
                var files = Common.GetFiles(Files, Folder, "*.CR?|*.DNG", true);
                var folderContainsJpg = new ConcurrentDictionary<string, bool>();

                CheckFiles(files, "raw", () => RawCount, token, file =>
                {
                    // Handle only RAW folder files:
                    if (string.Compare(file.Directory?.Name, DEFAULT_RAW_FOLDER, true) != 0) return;

                    // A RAW found invalid stays, as its name is what leads to its intact copy on the backup. (Without its JPG it would
                    // look culled: the JPG keeps the name without the marker.)
                    if (Verify.IsMarkedInvalid(file.Name))
                    {
                        reporter.Verbose($"Keeping raw file marked invalid: {file.FullName}");
                        return;
                    }

                    var rawFolder = file.Directory;
                    var jpgFolder = rawFolder?.Parent;
                    if (jpgFolder == null) return;

                    // Exit if JPG folder is empty, i.e. the RAW files are not jet converted:
                    lock (this)
                    {
                        if (folderContainsJpg.ContainsKey(jpgFolder.FullName))
                        {
                            if (!folderContainsJpg[jpgFolder.FullName]) return;
                        }
                        else
                        {
                            folderContainsJpg[jpgFolder.FullName] = Common.GetFiles(Files, jpgFolder, "*.JPG", false).Any();
                            if (!folderContainsJpg[jpgFolder.FullName]) return;
                        }
                    }

                    // Exit if there is a JPG file: one with the same name, or an edit with a mark after the name (e.g. xxx_10m, xxx_10 crop).
                    // A digit after the name means another picture (xxx_100 isn't xxx_10).
                    var rawName = Path.GetFileNameWithoutExtension(file.Name);
                    if (Common.GetFiles(Files, jpgFolder, rawName + "*.jpg", false).Any(jpg => IsJpgOf(Path.GetFileNameWithoutExtension(jpg.Name), rawName))) return;

                    reporter.Verbose($"Deleting raw file: {file.FullName}");
                    IncrementRawCount();
                    file.Delete();

                    var hashFile = Verify.GetMd5FileName(file.FileInfo);
                    if (Common.GetFiles(Files, rawFolder!, hashFile, false).Any())
                    {
                        reporter.Verbose($"Deleting raw hash file: {hashFile}");
                        IncrementHashCount();
                        File.Delete(hashFile);
                    }

                    var errFile = Verify.GetErrorFileName(file.FileInfo);
                    if (Common.GetFiles(Files, rawFolder!, errFile, false).Any())
                    {
                        reporter.Verbose($"Deleting raw error file: {errFile}");
                        IncrementErrCount();
                        File.Delete(errFile);
                    }

                    lock (this)
                    {
                        if (rawFolder != null && rawFolder.Exists && !rawFolder.EnumerateFiles().Any())
                        {
                            reporter.Verbose($"Deleting raw folder: {rawFolder}");
                            rawFolder.Delete();
                        }
                    }
                });
            }

            // The JPG name starts with the RAW name (the file filter ensures that), and either it's the same or no digit follows
            internal static bool IsJpgOf(string jpgName, string rawName)
            {
                return jpgName.Length == rawName.Length || !char.IsDigit(jpgName[rawName.Length]);
            }

            public void CleanupHashFiles(CancellationToken token)
            {
                var files = Common.GetFiles(Files, Folder, "*.md5", true);

                CheckFiles(files, "hash", () => HashCount, token, file =>
                {
                    if (!File.Exists(Verify.GetFileNameFromMD5(file.FileInfo)))
                    {
                        reporter.Verbose($"Deleting hash file: {file.FullName}");
                        IncrementHashCount();
                        file.Delete();
                    }
                });
            }

            public void CleanupErrorFiles(CancellationToken token)
            {
                var files = Common.GetFiles(Files, Folder, "*.error", true);

                CheckFiles(files, "error", () => ErrCount, token, file =>
                {
                    if (!File.Exists(Verify.GetFileNameFromError(file.FileInfo)))
                    {
                        reporter.Verbose($"Deleting error file: {file.FullName}");
                        IncrementErrCount();
                        file.Delete();
                    }
                });
            }
        }

        public void PrintFolderInfo(DirectoryInfo folder, CancellationToken token)
        {
            reporter.Info($"Printing folder info for {folder}");

            var files = Common.GetFilesWithOutput(reporter, folder, "*.*", true, token);
            reporter.Info("");

            var folderNames = files.Select(f => f.DirectoryName).Distinct().OrderBy(d => d).ToList();
            foreach (var folderName in folderNames)
            {
                reporter.Info($"    {folderName}");
                var folderFiles = files.Where(f => f.DirectoryName == folderName);
                var size = folderFiles.Select(f => f.FileInfo.Length).Sum();
                reporter.Info($"        Sum: {folderFiles.Count()} files {FormatSize(size)}");
                var filesByExt = files.Where(f => f.DirectoryName == folderName).GroupBy(f => f.FileInfo.Extension).Select(g => new { Ext = g.Key, Count = g.Count(), Size = g.Sum(gi => gi.FileInfo.Length) });
                foreach (var extStats in filesByExt)
                {
                    reporter.Info($"        {extStats.Ext}: {extStats.Count} files {FormatSize(extStats.Size)}");
                }
            }
            reporter.Info("");

            reporter.Info($"{folder}");
            reporter.Info($"    Sum: {files.Count} files {FormatSize(files.Select(f => f.FileInfo.Length).Sum())}");
            var allFilesByExt = files.GroupBy(f => f.FileInfo.Extension).Select(g => new { Ext = g.Key, Count = g.Count(), Size = g.Sum(gi => gi.FileInfo.Length) });
            foreach (var extStats in allFilesByExt)
            {
                reporter.Info($"    {extStats.Ext}: {extStats.Count} files {FormatSize(extStats.Size)}");
            }


            string FormatSize(long size)
            {
                if (size < 1024L) return $"{size}B";

                var dblsize = size / 1024.0;
                if (dblsize < 1024) return $"{Math.Round(dblsize, 3)}kB";

                dblsize /= 1024.0;
                if (dblsize < 1024) return $"{Math.Round(dblsize, 3)}MB";

                dblsize /= 1024.0;
                if (dblsize < 1024) return $"{Math.Round(dblsize, 3)}GB";

                dblsize /= 1024.0;
                if (dblsize < 1024) return $"{Math.Round(dblsize, 3)}TB";

                return $"{size}B";
            }
        }
    }
}
