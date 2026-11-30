using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using SixLabors.ImageSharp;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using System.Collections.Generic;

namespace FDR.Tools.Library
{
    // Hash, Verify and Diff report through the IReporter they get; the helpers for hash and error files are static
    public sealed class Verify
    {
        private const string DEFAULT_FILTER = "*.CR3|*.CR2|*.CRW|*.DNG|*.JPG|*.TIF|*.MP4|*.AVI|*.MOV";

        private readonly IReporter reporter;

        public Verify(IReporter reporter)
        {
            ArgumentNullException.ThrowIfNull(reporter);
            this.reporter = reporter;
        }

        internal static string ComputeHash(FileInfo file)
        {
            using var md5 = MD5.Create();
            using var fileStream = Common.OpenReadSequential(file);
            var hash = md5.ComputeHash(fileStream);
            return Convert.ToBase64String(hash);
        }

        internal static string GetMd5FileName(FileInfo file)
        {
            return Path.Combine(file.DirectoryName??"", "." + file.Name + ".md5");
        }

        internal static string GetFileNameFromMD5(FileInfo file)
        {
            return Path.Combine(file.DirectoryName??"", Path.GetFileNameWithoutExtension(file.Name.TrimStart('.')));
        }

        internal static string GetErrorFileName(FileInfo file)
        {
            return file.FullName + ".error";
        }

        internal static string GetFileNameFromError(FileInfo file)
        {
            return Path.Combine(file.DirectoryName??"", Path.GetFileNameWithoutExtension(file.Name));
        }

        // FDR's own files next to the photos: the hidden hash files and the error files of Hash and Verify, and the hidden markers
        // of unfinished imports (see Import.GetImportMarker). They aren't photos, so a rename leaves them out, and a photo's own
        // hash and error files move with it.
        internal static bool IsHelperFile(string fileName)
        {
            return (fileName.StartsWith('.') && (fileName.EndsWith(".md5", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".importing", StringComparison.OrdinalIgnoreCase)))
                || fileName.EndsWith(".error", StringComparison.OrdinalIgnoreCase);
        }

        internal static void CreateHashFile(string hashFile, string hash, DateTime fileDateUtc)
        {
            if (File.Exists(hashFile)) File.SetAttributes(hashFile, FileAttributes.Normal);
            File.WriteAllText(hashFile, hash);
            File.SetLastWriteTimeUtc(hashFile, fileDateUtc);
            File.SetAttributes(hashFile, File.GetAttributes(hashFile) | FileAttributes.Hidden);
        }

        internal static bool IsValidImage(string file)
        {
            try
            {
                // The whole image is decoded to find damaged data, then released right away
                using var image = Image.Load(File.ReadAllBytes(file));
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        internal static bool IsValidImage(FileInfo file)
        {
            if (file == null) return false;
            return IsValidImage(file.FullName);
        }

        internal bool ValidateImage(FileInfo file)
        {
            if (Common.IsImageFile(file) && !IsValidImage(file))
            {
                reporter.Verbose($"{file.FullName} - Invalid image!");
                File.WriteAllText(GetErrorFileName(file), $"{DateTime.Now}\tInvalid image!");
                return false;
            }
            return true;
        }

        public void HashFolder(DirectoryInfo folder, bool force = false, List<ExifFile>? allFiles = null, CancellationToken token = default)
        {
            reporter.Info($"Creating hash files for folder {folder}");

            var watch = Stopwatch.StartNew();

            var dirFiles = Common.GetFilesWithOutput(reporter, folder, "*.*", true, token);
            if (allFiles == null)
                allFiles = dirFiles;
            else
                allFiles.Merge(dirFiles);

            var files = Common.GetFiles(allFiles, folder, DEFAULT_FILTER, true);
            int fileCount = files.Count;
            int errCount = 0;

            var i = 0;
            var hashCount = 0;
            reporter.Progress(0, fileCount);

            Common.ParallelForEach(files, 8, token, done => $"Hashing cancelled after {done} of {fileCount} files! Run it again to hash the rest.", file =>
            {
                Interlocked.Increment(ref i);

                var md5File = GetMd5FileName(file.FileInfo);

                var md5 = allFiles.Where(f => string.Compare(f.FullName, md5File, false) == 0).FirstOrDefault();
                if (md5 == null || force)
                {
                    if (!ValidateImage(file.FileInfo)) Interlocked.Increment(ref errCount);
                    CreateHashFile(md5File, ComputeHash(file.FileInfo), file.LastWriteTimeUtc);
                    Interlocked.Increment(ref hashCount);
                }
                else if (!md5.FileInfo.Attributes.HasFlag(FileAttributes.Hidden))
                    File.SetAttributes(md5File, FileAttributes.Hidden);

                reporter.Progress(i, fileCount);
            });

            if (errCount > 0)
                reporter.Error($"{hashCount} new hash files were created for {fileCount} files in {folder} folder, but there were {errCount} invalid images!", watch.Elapsed);
            else
                reporter.Success($"{hashCount} new hash files were created for {fileCount} files in {folder} folder...", watch.Elapsed);
        }

        public void VerifyFolder(DirectoryInfo folder, CancellationToken token = default)
        {
            reporter.Info($"Verifying folder {folder}");

            var watch = Stopwatch.StartNew();

            var allFiles = Common.GetFilesWithOutput(reporter, folder, "*.*", true, token);
            var files = Common.GetFiles(allFiles, folder, DEFAULT_FILTER, true);
            int fileCount = files.Count;
            int errCount = 0;
            int warnCount = 0;

            var i = 0;
            reporter.Progress(0, fileCount);

            Common.ParallelForEach(files, 8, token, done => $"Verification cancelled after {done} of {fileCount} files!", file =>
            {
                Interlocked.Increment(ref i);

                var md5File = GetMd5FileName(file.FileInfo);
                var errFile = GetErrorFileName(file.FileInfo);
                var fileDate = file.LastWriteTimeUtc;

                var newHash = ComputeHash(file.FileInfo);

                if (File.Exists(md5File))
                {
                    var oldHash = File.ReadAllText(md5File).Trim();
                    if (string.Compare(oldHash, newHash, true) != 0)
                    {
                        Interlocked.Increment(ref errCount);
                        reporter.Verbose($"{file.FullName} - Invalid hash!");
                        File.WriteAllText(errFile, $"{DateTime.Now}\tInvalid hash! It has changed from {oldHash} to {newHash}");
                    }
                    else
                    {
                        var md5Date = File.GetLastWriteTimeUtc(md5File);
                        if (fileDate != md5Date)
                        {
                            Interlocked.Increment(ref warnCount);
                            reporter.Verbose($"{file.FullName} - Date has changed from {md5Date:yyyy-MM-dd} to {fileDate:yyyy-MM-dd}");
                        }
                    }
                }
                else
                {
                    if (!ValidateImage(file.FileInfo)) Interlocked.Increment(ref errCount);
                    CreateHashFile(md5File, newHash, fileDate);
                }

                reporter.Progress(i, fileCount);
            });

            if (errCount > 0)
            {
                if (warnCount > 0)
                    reporter.Error($"Verification of {fileCount} files in {folder} folder resulted in {errCount} errors and {warnCount} warnings!", watch.Elapsed);
                else
                    reporter.Error($"Verification of {fileCount} files in {folder} folder resulted in {errCount} errors!", watch.Elapsed);
            }
            else if (warnCount > 0)
                reporter.Warning($"Verification of {fileCount} files in {folder} folder succeeded with {warnCount} warnings...", watch.Elapsed);
            else
                reporter.Success($"Verification of {fileCount} files in {folder} folder succeeded...", watch.Elapsed);
        }

        public void DiffFolder(DirectoryInfo folder, DirectoryInfo reference, CancellationToken token = default)
        {
            reporter.Info($"Comparing hashes of files in {folder} folder to {reference} folder");

            var watch = Stopwatch.StartNew();

            var files = Common.GetFilesWithOutput(reporter, folder, DEFAULT_FILTER, true, token);
            int fileCount = files.Count;

            var i = 0;
            var verified = 0;
            var diff = 0;
            var diffDate = 0;
            var plus = 0;
            reporter.Progress(0, fileCount);

            Common.ParallelForEach(files, 4, token, done => $"Comparison cancelled after {done} of {fileCount} files!", file =>
            {
                Interlocked.Increment(ref i);

                var dir = Path.GetDirectoryName(file.FullName);
                var relDir = Path.GetDirectoryName(Path.GetRelativePath(folder.FullName, file.FullName));
                var plusDir = Path.Combine(folder.FullName, "plus", relDir??"");
                var diffDir = Path.Combine(folder.FullName, "diff", relDir??"");

                var md5File = GetMd5FileName(file.FileInfo);
                if (File.Exists(md5File))
                {
                    Interlocked.Increment(ref verified);
                    var hash = File.ReadAllText(md5File);
                    var date = file.LastWriteTimeUtc;

                    var relPath = Path.GetRelativePath(folder.FullName, md5File);
                    var refMd5 = Path.Combine(reference.FullName, relPath);
                    var refFile = Path.Combine(reference.FullName, Path.GetDirectoryName(relPath)??"", file.Name);

                    if (File.Exists(refMd5))
                    {
                        var refHash = File.ReadAllText(refMd5);
                        var refDate = File.GetLastWriteTimeUtc(refMd5);

                        var hashDiff = hash.Trim() != refHash.Trim();
                        var dateDiff = date != refDate;

                        if (hashDiff && dateDiff)
                        {
                            Interlocked.Increment(ref diff);
                            Interlocked.Increment(ref diffDate);
                            reporter.Verbose($"{file.FullName} - Date and content has changed!");
                            CopyFileToFolder(diffDir, file.FullName);
                            CopyFileToFolder(diffDir, refFile, "_ref");
                        }
                        else if (hashDiff)
                        {
                            Interlocked.Increment(ref diff);
                            reporter.Verbose($"{file.FullName} - Content has changed!");
                            CopyFileToFolder(diffDir, file.FullName);
                            CopyFileToFolder(diffDir, refFile, "_ref");
                        }
                        else if (dateDiff)
                        {
                            Interlocked.Increment(ref diffDate);
                            reporter.Verbose($"{file.FullName} - Date has changed!");
                        }
                    }
                    else
                    {
                        Interlocked.Increment(ref plus);
                        CopyFileToFolder(plusDir, file.FullName);
                    }
                }

                reporter.Progress(i, fileCount);
            });


            reporter.Info($"{verified} of {fileCount} files in {folder} folder has been checked against {reference} folder.", watch.Elapsed);
            if (diff > 0)
                reporter.Error($"{diff} files differ!");
            if (plus > 0)
                reporter.Warning($"{plus} files don't exist in {reference} folder.");
            if (diffDate > 0)
                reporter.Warning($"{diffDate} files differ in date.");
            if (diff == 0 && plus == 0 && diffDate == 0)
                reporter.Success($"All the checked files match...");
            return;

            static void CopyFileToFolder(string destFolder, string sourceFile, string postFix = "")
            {
                if (!Directory.Exists(destFolder)) Directory.CreateDirectory(destFolder);
                var destFile = Path.Combine(destFolder, Path.GetFileNameWithoutExtension(sourceFile) + postFix + Path.GetExtension(sourceFile));

                Common.CopyFile(sourceFile, destFile);
            }
        }
    }
}
