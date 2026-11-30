using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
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

        // The files of a listing by their full path, so a photo's hash file can be looked up without a request to the disk
        private static Dictionary<string, ExifFile> ByPath(List<ExifFile> files)
        {
            return files.GroupBy(f => f.FullName, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        }

        // Whether a hash file was written by a newer FDR, which nothing may overwrite. One that can't be read at all isn't.
        private static bool IsOfNewerVersion(string hashFile)
        {
            try
            {
                HashFile.Parse(File.ReadAllText(hashFile));
                return false;
            }
            catch (NewerHashFileException)
            {
                return true;
            }
            catch (InvalidDataException)
            {
                return false;
            }
        }

        // What marks an invalid file in its name, before its extension: IMG_0001.CR3 becomes IMG_0001_invalid.CR3
        public const string InvalidMarker = "_invalid";

        internal static bool IsMarkedInvalid(string fileName)
        {
            return Path.GetFileNameWithoutExtension(fileName).EndsWith(InvalidMarker, StringComparison.OrdinalIgnoreCase);
        }

        // Files up to this size are read into memory to check their structure; a larger one (a video can be gigabytes) is only
        // hashed as it streams, without a check
        private const long CheckedFileMaxLength = 1024L * 1024 * 1024;

        // A file without a hash file gets one, but only when it's whole: it's read once, and both hashes and the structural check
        // come from the same bytes (see FileStructure). An invalid file gets no hash; it's marked in its name instead. Returns
        // whether the file was whole.
        private bool HashNewFile(ExifFile file, string md5File, bool hashFileExists, Dictionary<string, ExifFile> listed)
        {
            HashFile hashes;
            if (FileStructure.IsChecked(file.Name) && file.FileInfo.Length <= CheckedFileMaxLength)
            {
                var bytes = File.ReadAllBytes(file.FullName);
                var problem = FileStructure.FindProblem(file.Name, bytes);
                if (problem != null)
                {
                    MarkInvalid(file, problem, listed);
                    return false;
                }
                hashes = HashFile.Compute(bytes);
            }
            else
                hashes = HashFile.Compute(file.FileInfo);

            hashes.Write(md5File, file.LastWriteTimeUtc, hashFileExists);
            return true;
        }

        // Marks an invalid file in its name, with its extension kept, so a viewer still shows it and a person sees it at once; its
        // hash and error files go with it, and the error file tells why. Even an invalid RAW stays (Cleanup leaves a marked file
        // alone), as its name is what leads to its intact copy on the backup. A file marked already, or one whose marked name is
        // taken, keeps its name; nothing is overwritten.
        private void MarkInvalid(ExifFile file, string problem, Dictionary<string, ExifFile> listed)
        {
            var oldLocation = file.FullName;
            if (!IsMarkedInvalid(file.Name))
            {
                var markedLocation = Path.Combine(file.DirectoryName ?? "", Path.GetFileNameWithoutExtension(file.Name) + InvalidMarker + file.Extension);
                if (!File.Exists(markedLocation))
                {
                    file.NewLocation = markedLocation;
                    file.MoveToNewLocation();
                    foreach (var (helperLocation, newHelperLocation) in new[]
                    {
                        (GetMd5FileName(new FileInfo(oldLocation)), GetMd5FileName(new FileInfo(markedLocation))),
                        (GetErrorFileName(new FileInfo(oldLocation)), GetErrorFileName(new FileInfo(markedLocation)))
                    })
                        if (listed.TryGetValue(helperLocation, out var helper) && !File.Exists(newHelperLocation))
                        {
                            helper.NewLocation = newHelperLocation;
                            helper.MoveToNewLocation();
                        }
                }
            }
            File.WriteAllText(GetErrorFileName(file.FileInfo), $"{DateTime.Now}\tInvalid file! {problem}");
            reporter.Verbose($"{oldLocation} - Invalid file, so it got no hash and is now {file.Name}: {problem}");
        }

        // A photo found fine (its hash matches, its change is accepted, or it got its first hash as a whole file) has no problem
        // left to note, so its error file goes, if the listing has one: e.g. once a damaged photo is restored from the backup.
        // The error files are notes for a person: nothing in FDR reads them.
        private void DeleteErrorFile(ExifFile file, Dictionary<string, ExifFile> listed, ref int deletedErrorFileCount)
        {
            var errorFile = GetErrorFileName(file.FileInfo);
            if (!listed.ContainsKey(errorFile)) return;

            File.Delete(errorFile);
            Interlocked.Increment(ref deletedErrorFileCount);
            reporter.Verbose($"{errorFile} - Deleted, as the photo is fine now");
        }

        private void ReportDeletedErrorFiles(int deletedErrorFileCount)
        {
            if (deletedErrorFileCount > 0)
                reporter.Detail($"{deletedErrorFileCount} error files were deleted, as their photos are fine now.");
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
            int invalidCount = 0;
            int newerCount = 0;
            int deletedErrorFileCount = 0;
            var listed = ByPath(allFiles);

            var i = 0;
            var hashCount = 0;
            reporter.Progress(0, fileCount);

            Common.ParallelForEach(files, 8, token, done => $"Hashing cancelled after {done} of {fileCount} files! Run it again to hash the rest.", file =>
            {
                Interlocked.Increment(ref i);

                var md5File = GetMd5FileName(file.FileInfo);

                listed.TryGetValue(md5File, out var md5);
                if (md5 == null || force)
                {
                    // A hash file of a newer version is never overwritten, not even by a rehash
                    if (md5 != null && IsOfNewerVersion(md5File))
                    {
                        Interlocked.Increment(ref newerCount);
                        reporter.Verbose($"{md5File} - Written by a newer FDR, left as it is");
                    }
                    else if (HashNewFile(file, md5File, md5 != null, listed))
                    {
                        if (md5 != null && !md5.FileInfo.Attributes.HasFlag(FileAttributes.Hidden)) File.SetAttributes(md5File, FileAttributes.Hidden);
                        Interlocked.Increment(ref hashCount);
                        DeleteErrorFile(file, listed, ref deletedErrorFileCount);
                    }
                    else
                        Interlocked.Increment(ref invalidCount);
                }
                else if (!md5.FileInfo.Attributes.HasFlag(FileAttributes.Hidden))
                    File.SetAttributes(md5File, FileAttributes.Hidden);

                reporter.Progress(i, fileCount);
            });

            ReportDeletedErrorFiles(deletedErrorFileCount);
            if (newerCount > 0)
                reporter.Error($"{newerCount} hash files were left as they are, as a newer FDR wrote them: update FDR to rehash them.");
            if (invalidCount > 0)
                reporter.Error($"{hashCount} new hash files were created for {fileCount} files in {folder} folder, but {invalidCount} files are invalid: they got no hash, and their names are marked {InvalidMarker}.", watch.Elapsed);
            else
                reporter.Success($"{hashCount} new hash files were created for {fileCount} files in {folder} folder...", watch.Elapsed);
        }

        // Whether a photo's change since it was hashed (it's newer than its hash file) can be accepted, and why. A Canon RAW
        // (CR3, CR2, CRW) has to keep its content, i.e. only DPP's recipe at its end may have changed, and its structure has to
        // be whole; for a version 1 hash file the hash of the whole file stands for the content, as it was mostly taken before
        // any recipe was saved. A JPG or TIF, which editors rewrite, has to be whole. A change of any other format can't be
        // checked, so it isn't accepted.
        private static (bool Accepted, string Reason) CheckChange(ExifFile file, HashFile stored, HashFile actual, byte[]? bytes)
        {
            var extension = file.Extension.ToUpperInvariant();
            if (extension is ".CR3" or ".CR2" or ".CRW")
            {
                if (string.Compare(stored.ContentHash ?? stored.FileHash, actual.ContentHash, true) != 0)
                    return (false, "its content has changed too, not only DPP's recipe.");
                var problem = bytes == null ? "it's too large to check." : FileStructure.FindProblem(file.Name, bytes);
                return problem == null ? (true, "only DPP's recipe has changed.") : (false, $"it isn't whole: {problem}");
            }
            if (extension is ".JPG" or ".JPEG" or ".TIF" or ".TIFF")
            {
                var problem = bytes == null ? "it's too large to check." : FileStructure.FindProblem(file.Name, bytes);
                return problem == null ? (true, "its structure is whole.") : (false, $"it isn't whole: {problem}");
            }
            return (false, "a change of this format can't be checked: check it by hand.");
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
            int renewedCount = 0;
            int deletedErrorFileCount = 0;
            // The listing tells which hash and error files exist, and the hash files' dates, so only the hash files' text is read
            var listed = ByPath(allFiles);

            var i = 0;
            reporter.Progress(0, fileCount);

            Common.ParallelForEach(files, 8, token, done => $"Verification cancelled after {done} of {fileCount} files!", file =>
            {
                Interlocked.Increment(ref i);

                var md5File = GetMd5FileName(file.FileInfo);
                var errFile = GetErrorFileName(file.FileInfo);
                var fileDate = file.LastWriteTimeUtc;

                if (listed.TryGetValue(md5File, out var md5))
                {
                    // A format FDR checks is read into memory once: the hashes, and the check if the photo has changed, come from it
                    byte[]? bytes = FileStructure.IsChecked(file.Name) && file.FileInfo.Length <= CheckedFileMaxLength ? File.ReadAllBytes(file.FullName) : null;
                    var hashes = bytes != null ? HashFile.Compute(bytes) : HashFile.Compute(file.FileInfo);
                    HashFile? stored = null;
                    try
                    {
                        stored = HashFile.Parse(File.ReadAllText(md5File));
                    }
                    catch (NewerHashFileException ex)
                    {
                        Interlocked.Increment(ref errCount);
                        reporter.Verbose($"{md5File} - {ex.Message}");
                    }
                    catch (InvalidDataException ex)
                    {
                        Interlocked.Increment(ref errCount);
                        reporter.Verbose($"{md5File} - The hash file can't be read: {ex.Message}");
                        File.WriteAllText(errFile, $"{DateTime.Now}\tThe hash file can't be read: {ex.Message}");
                    }

                    if (stored != null && string.Compare(stored.FileHash, hashes.FileHash, true) != 0 && fileDate > md5.LastWriteTimeUtc)
                    {
                        // Newer than its hash file: changed on purpose, if it passes the checks of its format (see CheckChange);
                        // only then it gets a new hash, as every later step trusts the hash
                        var (accepted, reason) = CheckChange(file, stored, hashes, bytes);
                        if (accepted)
                        {
                            hashes.Write(md5File, fileDate, true);
                            Interlocked.Increment(ref warnCount);
                            reporter.Warning($"{file.FullName} has changed since it was hashed, and the change is accepted, as {reason}");
                            DeleteErrorFile(file, listed, ref deletedErrorFileCount);
                        }
                        else
                        {
                            Interlocked.Increment(ref errCount);
                            reporter.Verbose($"{file.FullName} - Changed since it was hashed, but {reason}");
                            File.WriteAllText(errFile, $"{DateTime.Now}\tChanged since it was hashed, but {reason}");
                        }
                    }
                    else if (stored != null && string.Compare(stored.FileHash, hashes.FileHash, true) != 0)
                    {
                        // Changed while its date stayed: damaged
                        Interlocked.Increment(ref errCount);
                        reporter.Verbose($"{file.FullName} - Invalid hash!");
                        File.WriteAllText(errFile, $"{DateTime.Now}\tInvalid hash! It has changed from {stored.FileHash} to {hashes.FileHash}");
                    }
                    else if (stored != null)
                    {
                        var md5Date = md5.LastWriteTimeUtc;
                        if (fileDate != md5Date)
                        {
                            Interlocked.Increment(ref warnCount);
                            reporter.Verbose($"{file.FullName} - Date has changed from {md5Date:yyyy-MM-dd} to {fileDate:yyyy-MM-dd}");
                        }

                        // A hash file of an older version is renewed, now that the photo is found intact; it keeps its date
                        if (!stored.IsCurrent)
                        {
                            hashes.Write(md5File, md5Date, true);
                            Interlocked.Increment(ref renewedCount);
                            reporter.Verbose($"{md5File} - Renewed to version {HashFile.CurrentVersion}");
                        }

                        DeleteErrorFile(file, listed, ref deletedErrorFileCount);
                    }
                }
                else if (HashNewFile(file, md5File, false, listed))
                    DeleteErrorFile(file, listed, ref deletedErrorFileCount);
                else
                    Interlocked.Increment(ref errCount);

                reporter.Progress(i, fileCount);
            });

            if (renewedCount > 0)
                reporter.Detail($"{renewedCount} hash files were renewed to version {HashFile.CurrentVersion}.");
            ReportDeletedErrorFiles(deletedErrorFileCount);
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

        // The hash of the whole file from a hash file of any known version, or null (with the reason as a detail) if it can't be read
        private string? ReadFileHash(string hashFile)
        {
            try
            {
                return HashFile.Parse(File.ReadAllText(hashFile)).FileHash;
            }
            catch (Exception ex) when (ex is InvalidDataException or NewerHashFileException)
            {
                reporter.Verbose($"{hashFile} - {ex.Message}");
                return null;
            }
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
                    var hash = ReadFileHash(md5File);
                    var date = file.LastWriteTimeUtc;

                    var relPath = Path.GetRelativePath(folder.FullName, md5File);
                    var refMd5 = Path.Combine(reference.FullName, relPath);
                    var refFile = Path.Combine(reference.FullName, Path.GetDirectoryName(relPath)??"", file.Name);

                    if (File.Exists(refMd5))
                    {
                        var refHash = ReadFileHash(refMd5);
                        var refDate = File.GetLastWriteTimeUtc(refMd5);

                        // The file hashes, so a renewed hash file still matches the old version of the same photo
                        var hashDiff = hash == null || refHash == null || string.Compare(hash, refHash, true) != 0;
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
