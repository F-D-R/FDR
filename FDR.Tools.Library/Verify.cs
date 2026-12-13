using System;
using System.Diagnostics;
using System.IO;
using System.IO.Enumeration;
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
        // The photos and videos Hash, Verify and Diff take (FolderInfo counts them too): the RAW formats Convert reads (see
        // RawContent.Extensions), a JPG as .jpg or .jpeg (see Raw.IsJpg) and a TIF as .tif or .tiff, as the structural check takes
        // them, Photoshop's PSD and PSB, checked by their parts (see FileStructure.IsCheckedByParts), a phone's HEIC (also written
        // .heif), unchecked like the videos, and the videos
        internal static readonly string DEFAULT_FILTER = string.Join("|", RawContent.Extensions.Concat([".JPG", ".JPEG", ".TIF", ".TIFF", ".PSD", ".PSB", ".HEIC", ".HEIF", ".MP4", ".AVI", ".MOV"]).Select(extension => "*" + extension));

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

        // Whether a file is a hash file of Hash and Verify, by its name: a dot first and .md5 at the end, as they write only such
        // (see GetMd5FileName). Not by the Hidden attribute, which a hash file written on Linux doesn't have. Another .md5, e.g.
        // another program's checksums.md5, isn't one, so Cleanup leaves it.
        internal static bool IsHashFileName(string fileName)
        {
            return fileName.StartsWith('.') && fileName.EndsWith(".md5", StringComparison.OrdinalIgnoreCase);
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

        // FDR's own files next to the photos: the hidden hash files and the error files of Hash and Verify, the hidden markers
        // of unfinished imports (see Import.GetImportMarker) and the file of a waiting import in the destination root
        // (WaitingImportFile), the plan of an unfinished rename (RenamePlanFile) and an image a
        // resize or a conversion was cut off while it wrote (Resize.TemporaryEnd, Conversion.TemporaryEnd). They aren't photos, so a
        // rename leaves them out, and a photo's own hash and error files move with it.
        internal static bool IsHelperFile(string fileName)
        {
            return IsHashFileName(fileName)
                || (fileName.StartsWith('.') && (fileName.EndsWith(".importing", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(Resize.TemporaryEnd, StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(Conversion.TemporaryEnd, StringComparison.OrdinalIgnoreCase)))
                || fileName.EndsWith(".error", StringComparison.OrdinalIgnoreCase)
                || fileName.Equals(RenamePlanFile.FileName, StringComparison.OrdinalIgnoreCase)
                || fileName.Equals(WaitingImportFile.FileName, StringComparison.OrdinalIgnoreCase);
        }

        // The files of a listing by their full path, so a photo's hash file can be looked up without a request to the disk
        private static Dictionary<string, ExifFile> ByPath(List<ExifFile> files)
        {
            return files.GroupBy(f => f.FullName, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        }

        // Where a photo's hash or error file is on the disk: the listing finds it whatever its letter case, which on a
        // case-sensitive file system (Linux) can differ from the name made from the photo's, e.g. after the photo was renamed on
        // Windows in letter case only, and the made name would be another file there. One not listed keeps the made name.
        private static string OnDisk(string madeName, Dictionary<string, ExifFile> listed)
        {
            return listed.TryGetValue(madeName, out var found) ? found.FullName : madeName;
        }

        // A photo's hash file as listed, or null for none. An empty one is none: it tells nothing, and it's what a write cut off
        // between the file's making and its text leaves (see HashFile.Write), e.g. by a power cut. It was an error in each Verify,
        // as a hash file that couldn't be read, so its photo stayed unchecked; now it's checked and hashed as a new one.
        private static ExifFile? ListedHashFile(string md5File, Dictionary<string, ExifFile> listed)
        {
            return listed.TryGetValue(md5File, out var md5) && md5.FileInfo.Length > 0 ? md5 : null;
        }

        // The same for a hash file outside a listing (Diff's)
        private static bool HasHashFile(string md5File)
        {
            return new FileInfo(md5File) is { Exists: true, Length: > 0 };
        }

        // Hash and Verify take the files in the order of their names, not their paths, with the path deciding only between equal
        // names. So a JPG and its RAW in the RAW folder come next to each other, and as the renames start the names with the
        // shooting date and time, the videos come mixed in too. The small and the large files then share the run evenly, and
        // the progress bar's estimate, which counts files, keeps close to the time really left. In path order all the JPGs came
        // first: measured on a day of 68 JPGs and 105 CR3s, the bar said 10 seconds left at 37% when 87 were.
        internal static List<ExifFile> InNameOrder(List<ExifFile> files)
        {
            return files.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ThenBy(f => f.FullName, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // What marks an invalid file in its name, before its extension: IMG_0001.CR3 becomes IMG_0001_invalid.CR3
        public const string InvalidMarker = "_invalid";

        internal static bool IsMarkedInvalid(string fileName)
        {
            return Path.GetFileNameWithoutExtension(fileName).EndsWith(InvalidMarker, StringComparison.OrdinalIgnoreCase);
        }

        // A file's name without the marker: IMG_0001_invalid.CR3 gives IMG_0001.CR3, and a name without it stays as it is. Names
        // made of a photo's name ({name} in a pattern) and its group's files are found by it, as the marker isn't part of its name.
        internal static string WithoutInvalidMarker(string fileName)
        {
            if (!IsMarkedInvalid(fileName)) return fileName;
            var extension = Path.GetExtension(fileName);
            return fileName[..^(InvalidMarker.Length + extension.Length)] + extension;
        }

        // How a refused change is accepted by hand, in its error file: a person who knows the change was intended deletes the
        // hash file, and the photo is checked and hashed again as a new one (see HashNewFile)
        internal const string IntendedChangeHint = "If the change was intended, delete its hash file: the next Hash or Verify checks it again, and hashes it if it's whole.";

        // Files up to this size are read into memory to check their structure; a larger one (a video can be gigabytes) is only
        // hashed as it streams, without a check
        private const long CheckedFileMaxLength = 1024L * 1024 * 1024;

        // A file without a hash file gets one, but only when it's whole: it's read once, and checked and hashed from those bytes
        // (see WriteHashFileIfWhole), or a Photoshop file checked by its parts and hashed as it streams. An invalid file gets no
        // hash; it's marked in its name instead. Returns whether the file was whole. Nothing else writes a hash file for a photo
        // that has none, but Convert for the JPGs it makes and the import for its copies, by the same function, and nothing
        // rewrites one but an accepted change or the renewal in Verify: a change that can't be accepted is handled by hand, by
        // deleting the hash file, so the photo is checked again as a new one.
        private bool HashNewFile(ExifFile file, string md5File, Dictionary<string, ExifFile> listed, MarkerAndErrorFileCounts counts)
        {
            // An empty hash file (see ListedHashFile) goes first, so the new one is written as any new one, hidden
            if (listed.TryGetValue(md5File, out var empty) && empty.FileInfo.Length == 0)
            {
                File.Delete(empty.FullName);
                reporter.Verbose($"{empty.FullName} - Empty, so the photo is hashed as a new one");
            }

            string? problem = null;
            if (file.FileInfo.Length == 0)
                problem = EmptyProblem;
            else if (IsReadWholeToCheck(file.FileInfo))
            {
                var bytes = File.ReadAllBytes(file.FullName);
                problem = WriteHashFileIfWhole(file.Name, bytes, md5File, file.LastWriteTimeUtc, false);
                var wrongEnding = FileStructure.FindWrongEnding(file.Name, bytes);
                if (problem == null && wrongEnding != null) reporter.Warning($"{file.FullName} - {wrongEnding}");
            }
            else if (FileStructure.IsCheckedByParts(file.Name))
            {
                problem = FileStructure.FindProblemByParts(file.FileInfo, out var otherFormat);
                if (otherFormat != null) reporter.Warning($"{file.FullName} - {otherFormat} So it was hashed without a check.");
                if (problem == null) HashFile.Compute(file.FileInfo).Write(md5File, file.LastWriteTimeUtc, false);
            }
            else
                HashFile.Compute(file.FileInfo).Write(md5File, file.LastWriteTimeUtc, false);

            if (problem == null) return true;
            reporter.Verbose($"{file.FullName} - Invalid file, so it got no hash: {problem}");
            NoteProblem(file, $"Invalid file! {problem}", true, listed, counts);
            return false;
        }

        // An empty file is never whole, whatever its format, and its hash can't tell: one hashed empty matches it. Found on the
        // backup drive, as empty JPGs with hash files from before Hash checked a photo, which passed every Verify.
        internal const string EmptyProblem = "It's empty.";

        // A new photo's hash file, from the photo's bytes in memory, only if they're a whole file of its format (see
        // FileStructure): both hashes and the check come from the same bytes, so what's hashed is what was checked. Hash uses it
        // for a photo it reads whole, Convert and the import for a photo they have just written (see WriteHashFileOfNewPhoto), so
        // it isn't read back.
        // Returns why the file isn't whole, then without a hash file, or null. See HashFile.Write for exists.
        internal static string? WriteHashFileIfWhole(string fileName, ReadOnlySpan<byte> bytes, string md5File, DateTime photoDateUtc, bool exists)
        {
            var problem = FileStructure.FindProblem(fileName, bytes);
            if (problem == null) HashFile.Compute(bytes).Write(md5File, photoDateUtc, exists);
            return problem;
        }

        // Whether Hash takes a file of this name, as its listing selects it (see DEFAULT_FILTER): the import hashes only those, as
        // Cleanup would take the hash file of another for one whose file is gone
        internal static bool HashTakesFileNamed(string fileName)
        {
            return !Common.IsHiddenByName(fileName) && DEFAULT_FILTER.Split('|').Any(pattern => FileSystemName.MatchesSimpleExpression(pattern, fileName, true));
        }

        // Whether a file is read whole into memory to be checked and hashed (see CheckedFileMaxLength); another is hashed as it
        // streams, without a check. It has to fit in the memory for the files held at once too: the budget lets a larger one run
        // alone, but alone it still didn't fit beside a large folder's listing on the NAS, under a limit given to .NET.
        internal static bool IsReadWholeToCheck(FileInfo file)
        {
            return FileStructure.IsChecked(file.Name) && file.Length <= Math.Min(CheckedFileMaxLength, Common.MemoryForFilesAtATime);
        }

        // The memory a file holds while Hash or Verify checks it, for the number of files they check at once (see
        // Common.ParallelForEachWithinMemory): one read whole holds its bytes, while one hashed as it streams holds next to nothing
        internal static long MemoryToCheck(FileInfo file)
        {
            return IsReadWholeToCheck(file) ? file.Length : 0;
        }

        // The hash file of a photo just written from bytes in memory, so it isn't read back: a JPG Convert made, or the import's copy
        // of a card's file (see WriteHashFileIfWhole). Only a whole photo gets one, hidden, with the photo's date; one that isn't
        // whole gets none, with a warning, and Hash marks it.
        internal void WriteHashFileOfNewPhoto(string fullName, byte[] bytes, DateTime photoDateUtc)
        {
            var name = Path.GetFileName(fullName);
            WriteNewHashFile(fullName, (md5File, exists) => WriteHashFileIfWhole(name, bytes, md5File, photoDateUtc, exists));
        }

        // The hash file of a photo just written, whose hashes were taken as it streamed from its source: the import's copy of a
        // card's file FDR doesn't check (a video, or one too large to read whole; see IsReadWholeToCheck), hashed as Hash hashes
        // one (see HashNewFile)
        internal void WriteHashFileOfNewPhoto(string fullName, HashFile hashFile, DateTime photoDateUtc)
        {
            ArgumentNullException.ThrowIfNull(hashFile);
            WriteNewHashFile(fullName, (md5File, exists) => { hashFile.Write(md5File, photoDateUtc, exists); return null; });
        }

        // What a new photo's hash file takes besides the writing. The photo's name was free, so a hash file of its name is a
        // leftover of a photo that's gone, and it's replaced; it's rare, so it's only looked for when a new one can't be made,
        // which saves a request per photo on the NAS. One that can't be written is no failure of the conversion or the copy, as
        // the photo is complete: Hash makes it later, reading the photo back. What's left of it is deleted, as a broken hash file,
        // or a leftover that isn't the photo's, would be an error in Verify.
        private void WriteNewHashFile(string fullName, Func<string, bool, string?> write)
        {
            var name = Path.GetFileName(fullName);
            var md5File = GetMd5FileName(new FileInfo(fullName));
            try
            {
                string? problem;
                try
                {
                    problem = write(md5File, false);
                }
                catch (IOException) when (File.Exists(md5File))
                {
                    problem = write(md5File, true);
                }
                if (problem != null) reporter.Warning($"{name} isn't whole, so it got no hash file: {problem}");
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                reporter.Warning($"{name} got no hash file, Hash makes it: {ex.Message}");
                try
                {
                    File.Delete(md5File);
                }
                catch (Exception deleteEx) when (deleteEx is IOException || deleteEx is UnauthorizedAccessException)
                {
                    // Verify reports it, and it's deleted by hand
                }
            }
        }

        // What a run of Hash or Verify counts of the markers and the error files, from its parallel threads, for its summary
        private sealed class MarkerAndErrorFileCounts
        {
            public int Marked;
            public int Unmarked;
            public int KeptMarked;
            public int DeletedErrorFiles;
        }

        // Marks an invalid photo in its name, with its extension kept, so a viewer still shows it and a person sees it at once: a
        // new one that isn't whole, or a damaged one. Its hash file (a damaged photo's, the record of what it was) and its error
        // file go with it. Even an invalid RAW stays (Cleanup leaves a marked file alone), as its name is what leads to its
        // intact copy on the backup. A photo marked already, or one whose marked name is taken, keeps its name; nothing is
        // overwritten. The caller writes the error file that tells why, under the new name.
        private void MarkInvalid(ExifFile file, Dictionary<string, ExifFile> listed, MarkerAndErrorFileCounts counts)
        {
            if (IsMarkedInvalid(file.Name)) return;
            var oldLocation = file.FullName;
            var markedLocation = Path.Combine(file.DirectoryName ?? "", Path.GetFileNameWithoutExtension(file.Name) + InvalidMarker + file.Extension);
            if (File.Exists(markedLocation)) return;

            MoveWithHelperFiles(file, markedLocation, listed);
            Interlocked.Increment(ref counts.Marked);
            reporter.Verbose($"{oldLocation} - Marked as {file.Name}");
        }

        // Notes a problem found of a photo on the disk, where a person finds it later: the photo is marked (when it's invalid) and
        // its error file tells the problem. When they can't be written, e.g. in a folder without the right to write, the problem is
        // still reported, as an error with the reason, as nothing on the disk tells of it then. The caller counts the problem.
        private void NoteProblem(ExifFile file, string problem, bool mark, Dictionary<string, ExifFile> listed, MarkerAndErrorFileCounts counts)
        {
            var name = file.FullName;
            try
            {
                if (mark) MarkInvalid(file, listed, counts);
                File.WriteAllText(OnDisk(GetErrorFileName(file.FileInfo), listed), $"{DateTime.Now}\t{problem}");
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                reporter.Error($"{name} - {problem} (its marked name or error file couldn't be written: {ex.Message})");
            }
        }

        // A photo found fine (its hash matches, its change is accepted, or it got its hash as a whole new file) has no problem
        // left to note, so its error file goes, and if it was marked invalid, it gets its name back: e.g. once a damaged photo is
        // restored from the backup over the marked file, or its hash file is deleted after a change checked by hand
        private void FoundFine(ExifFile file, Dictionary<string, ExifFile> listed, MarkerAndErrorFileCounts counts)
        {
            DeleteErrorFile(file, listed, counts);
            Unmark(file, listed, counts);
        }

        // The error files are notes for a person: nothing in FDR reads them. The listing tells whether the photo has one.
        private void DeleteErrorFile(ExifFile file, Dictionary<string, ExifFile> listed, MarkerAndErrorFileCounts counts)
        {
            if (!listed.TryGetValue(GetErrorFileName(file.FileInfo), out var listedErrorFile)) return;

            var errorFile = listedErrorFile.FullName;
            File.Delete(errorFile);
            Interlocked.Increment(ref counts.DeletedErrorFiles);
            reporter.Verbose($"{errorFile} - Deleted, as the photo is fine now");
        }

        // A marked photo gets its old name back, with its hash file. If the name is taken, e.g. by a copy restored under it, the
        // photo keeps the marked name, with a warning, so the person can delete the one not needed.
        private void Unmark(ExifFile file, Dictionary<string, ExifFile> listed, MarkerAndErrorFileCounts counts)
        {
            if (!IsMarkedInvalid(file.Name)) return;
            var markedLocation = file.FullName;
            var unmarkedLocation = Path.Combine(file.DirectoryName ?? "", Path.GetFileNameWithoutExtension(file.Name)[..^InvalidMarker.Length] + file.Extension);
            if (File.Exists(unmarkedLocation))
            {
                Interlocked.Increment(ref counts.KeptMarked);
                reporter.Warning($"{markedLocation} is fine now, but keeps its marked name, as {Path.GetFileName(unmarkedLocation)} is taken.");
                return;
            }

            MoveWithHelperFiles(file, unmarkedLocation, listed);
            Interlocked.Increment(ref counts.Unmarked);
            reporter.Verbose($"{markedLocation} - Fine now, so it's {file.Name} again");
        }

        // Moves a photo with its hash and error files, the ones that are there now: the listing may hold one deleted since, and not
        // one written since (a new hash file). A helper file in the way under the new name stays, and the photo's own stays behind.
        // The moves are rare (only for invalid photos), so asking the disk is fine; a listed helper file follows in the listing too,
        // as an import's actions share it.
        private static void MoveWithHelperFiles(ExifFile file, string newLocation, Dictionary<string, ExifFile> listed)
        {
            var oldLocation = file.FullName;
            file.MoveTo(newLocation);
            foreach (var (madeLocation, newHelperLocation) in new[]
            {
                (GetMd5FileName(new FileInfo(oldLocation)), GetMd5FileName(new FileInfo(newLocation))),
                (GetErrorFileName(new FileInfo(oldLocation)), GetErrorFileName(new FileInfo(newLocation)))
            })
            {
                // As it's named on the disk (see OnDisk); it follows under the name made from the photo's new one
                var helperLocation = OnDisk(madeLocation, listed);
                if (!File.Exists(helperLocation) || File.Exists(newHelperLocation)) continue;
                if (listed.TryGetValue(madeLocation, out var helper))
                    helper.MoveTo(newHelperLocation);
                else
                    File.Move(helperLocation, newHelperLocation);
            }
        }

        // The details of the summary: the photos that got their names back, and the error files deleted
        private void ReportFoundFine(MarkerAndErrorFileCounts counts)
        {
            if (counts.Unmarked > 0)
                reporter.Detail($"{counts.Unmarked} files marked {InvalidMarker} are fine now, and got their names back.");
            if (counts.DeletedErrorFiles > 0)
                reporter.Detail($"{counts.DeletedErrorFiles} error files were deleted, as their photos are fine now.");
        }

        // Gives the photos without a hash file one, each checked first (see HashNewFile); the ones with a hash file are Verify's
        public void HashFolder(DirectoryInfo folder, List<ExifFile>? allFiles = null, CancellationToken token = default)
        {
            reporter.Info($"Creating hash files for folder {folder}");

            var watch = Stopwatch.StartNew();

            var dirFiles = Common.GetFilesWithOutput(reporter, folder, "*.*", true, token);
            if (allFiles == null)
                allFiles = dirFiles;
            else
                allFiles.Merge(dirFiles);

            var files = InNameOrder(Common.GetFilesWithOutput(reporter, allFiles, folder, DEFAULT_FILTER, true));
            int fileCount = files.Count;
            int invalidCount = 0;
            var counts = new MarkerAndErrorFileCounts();
            var listed = ByPath(allFiles);

            var i = 0;
            var hashCount = 0;
            var failedCount = 0;
            reporter.Progress(0, fileCount);

            // A file that can't be read, or whose hash file can't be written, is reported, and the next run tries it again
            Common.ParallelForEachFileOfFolder(files, folder, file => MemoryToCheck(file.FileInfo), token, done => $"Hashing cancelled after {done} of {fileCount} files! Run it again to hash the rest.", (file, ex) =>
            {
                Interlocked.Increment(ref failedCount);
                reporter.Error($"{file.FullName} - Hashing it failed: {ex.Message}");
            }, file =>
            {
                Interlocked.Increment(ref i);

                var md5File = GetMd5FileName(file.FileInfo);

                var md5 = ListedHashFile(md5File, listed);
                if (md5 == null)
                {
                    if (HashNewFile(file, md5File, listed, counts))
                    {
                        Interlocked.Increment(ref hashCount);
                        FoundFine(file, listed, counts);
                    }
                    else
                        Interlocked.Increment(ref invalidCount);
                }
                else if (!md5.FileInfo.Attributes.HasFlag(FileAttributes.Hidden))
                    File.SetAttributes(md5.FullName, FileAttributes.Hidden);

                reporter.Progress(i, fileCount);
            });

            ReportFoundFine(counts);
            var problems = new List<string>();
            if (invalidCount > 0) problems.Add($"{invalidCount} files are invalid: they got no hash, and their names are marked {InvalidMarker}");
            if (failedCount > 0) problems.Add($"hashing failed for {failedCount} files");
            if (problems.Count > 0)
                reporter.Error($"{hashCount} new hash files were created for {fileCount} files in {folder} folder, but {string.Join(", and ", problems)}.", watch.Elapsed);
            else
                reporter.Success($"{hashCount} new hash files were created for {fileCount} files in {folder} folder...", watch.Elapsed);
        }

        // What Verify makes of a photo's change since it was hashed
        private enum ChangeCheckResult
        {
            Accepted,   // changed on purpose: it gets the new hash
            Invalid,    // damaged: it isn't whole, or a Canon RAW's content has changed; it's marked in its name
            Unchecked   // FDR can't tell: a person has to check it
        }

        // Whether a photo's change since it was hashed (it's newer than its hash file) can be accepted, and why. A Canon RAW
        // (CR3, CR2, CRW) has to keep its content, i.e. only DPP's recipe at its end may have changed, and its structure has to
        // be whole; for a version 1 hash file the hash of the whole file stands for the content, as it was mostly taken before
        // any recipe was saved. Nothing changes a RAW's content on purpose, while a partial encryption of its sensor data would
        // keep its structure whole, so a changed content counts as damage; but only against a content hash, as a version 1 hash
        // file of a RAW that had a recipe already when it was hashed can't tell its content. A JPG, TIF or Photoshop file, which
        // editors rewrite, has to be whole. A change of any other format, or of a file too large to check, can't be checked, so
        // it isn't accepted either.
        private static (ChangeCheckResult Result, string Reason) CheckChange(ExifFile file, HashFile stored, HashFile actual, byte[]? bytes)
        {
            var extension = file.Extension.ToUpperInvariant();
            if (extension is ".CR3" or ".CR2" or ".CRW")
            {
                if (stored.ContentHash != null && string.Compare(stored.ContentHash, actual.ContentHash, true) != 0)
                    return (ChangeCheckResult.Invalid, "its content has changed too, not only DPP's recipe.");
                if (stored.ContentHash == null && string.Compare(stored.FileHash, actual.ContentHash, true) != 0)
                    return (ChangeCheckResult.Unchecked, "its content has changed too, not only DPP's recipe, unless it had a recipe already when it was hashed, which its old hash file can't tell: check it by hand.");
                return CheckStructure("only DPP's recipe has changed.");
            }
            if (extension is ".JPG" or ".JPEG" or ".TIF" or ".TIFF" || FileStructure.IsCheckedByParts(file.Name))
                return CheckStructure("its structure is whole.");
            return (ChangeCheckResult.Unchecked, "a change of this format can't be checked: check it by hand.");

            (ChangeCheckResult, string) CheckStructure(string acceptedReason)
            {
                string? problem;
                string? wrongEnding = null;
                if (bytes != null)
                {
                    problem = FileStructure.FindProblem(file.Name, bytes);
                    wrongEnding = FileStructure.FindWrongEnding(file.Name, bytes);
                }
                else if (FileStructure.IsCheckedByParts(file.Name))
                {
                    problem = FileStructure.FindProblemByParts(file.FileInfo, out var otherFormat);
                    if (otherFormat != null) return (ChangeCheckResult.Unchecked, $"it can't be checked: {otherFormat} Check it by hand.");
                }
                else
                    return (ChangeCheckResult.Unchecked, "it's too large to check.");
                if (problem != null) return (ChangeCheckResult.Invalid, $"it isn't whole: {problem}");
                return (ChangeCheckResult.Accepted, wrongEnding == null ? acceptedReason : $"{acceptedReason} {wrongEnding}");
            }
        }

        public void VerifyFolder(DirectoryInfo folder, CancellationToken token = default)
        {
            reporter.Info($"Verifying folder {folder}");

            var watch = Stopwatch.StartNew();

            var allFiles = Common.GetFilesWithOutput(reporter, folder, "*.*", true, token);
            var files = InNameOrder(Common.GetFilesWithOutput(reporter, allFiles, folder, DEFAULT_FILTER, true));
            int fileCount = files.Count;
            int errCount = 0;
            int warnCount = 0;
            int renewedCount = 0;
            int failedCount = 0;
            var counts = new MarkerAndErrorFileCounts();
            // The listing tells which hash and error files exist, and the hash files' dates, so only the hash files' text is read
            var listed = ByPath(allFiles);

            var i = 0;
            reporter.Progress(0, fileCount);

            // A file that can't be read, or whose hash file can't, isn't damaged as far as anyone knows, so it isn't marked and gets
            // no error file: it's reported, and the next run checks it again
            Common.ParallelForEachFileOfFolder(files, folder, file => MemoryToCheck(file.FileInfo), token, done => $"Verification cancelled after {done} of {fileCount} files!", (file, ex) =>
            {
                Interlocked.Increment(ref failedCount);
                Interlocked.Increment(ref errCount);
                reporter.Error($"{file.FullName} - Checking it failed: {ex.Message}");
            }, file =>
            {
                Interlocked.Increment(ref i);

                var md5File = GetMd5FileName(file.FileInfo);
                var fileDate = file.LastWriteTimeUtc;

                if (ListedHashFile(md5File, listed) is { } md5)
                {
                    md5File = md5.FullName;     // read and renewed as it's named on the disk (see OnDisk)
                    // A format FDR checks is read into memory once: the hashes, and the check if the photo has changed, come from it
                    byte[]? bytes = IsReadWholeToCheck(file.FileInfo) ? File.ReadAllBytes(file.FullName) : null;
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
                        NoteProblem(file, $"The hash file can't be read: {ex.Message}", false, listed, counts);
                    }

                    if (stored != null && file.FileInfo.Length == 0)
                    {
                        // Damaged whatever its hash says (see EmptyProblem); marked, so a matching hash doesn't give it its name back
                        Interlocked.Increment(ref errCount);
                        reporter.Verbose($"{file.FullName} - Invalid file! {EmptyProblem}");
                        NoteProblem(file, $"Invalid file! {EmptyProblem}", true, listed, counts);
                    }
                    else if (stored != null && string.Compare(stored.FileHash, hashes.FileHash, true) != 0 && fileDate > md5.LastWriteTimeUtc)
                    {
                        // Newer than its hash file: changed on purpose, if it passes the checks of its format (see CheckChange);
                        // only then it gets a new hash, as every later step trusts the hash
                        var (result, reason) = CheckChange(file, stored, hashes, bytes);
                        if (result == ChangeCheckResult.Accepted)
                        {
                            hashes.Write(md5File, fileDate, true);
                            Interlocked.Increment(ref warnCount);
                            reporter.Warning($"{file.FullName} has changed since it was hashed, and the change is accepted, as {reason}");
                            FoundFine(file, listed, counts);
                        }
                        else
                        {
                            // Refused: a damaged one is marked, with its hash file, before its error file is written under its name
                            Interlocked.Increment(ref errCount);
                            reporter.Verbose($"{file.FullName} - Changed since it was hashed, but {reason}");
                            NoteProblem(file, $"Changed since it was hashed, but {reason} {IntendedChangeHint}", result == ChangeCheckResult.Invalid, listed, counts);
                        }
                    }
                    else if (stored != null && string.Compare(stored.FileHash, hashes.FileHash, true) != 0)
                    {
                        // Changed while its date stayed: damaged, so it's marked
                        Interlocked.Increment(ref errCount);
                        reporter.Verbose($"{file.FullName} - Invalid hash!");
                        NoteProblem(file, $"Invalid hash! It has changed from {stored.FileHash} to {hashes.FileHash}", true, listed, counts);
                    }
                    else if (stored != null)
                    {
                        var md5Date = md5.LastWriteTimeUtc;
                        if (fileDate != md5Date)
                        {
                            Interlocked.Increment(ref warnCount);
                            reporter.Verbose($"{file.FullName} - Date has changed from {md5Date:yyyy-MM-dd} to {fileDate:yyyy-MM-dd}");
                        }

                        // A hash file of an older version is renewed, now that the photo is found intact; it keeps its date. If it
                        // can't be written (a backup without the right to write), the photo is still intact, which is what Verify
                        // is for, so it's a warning, and the next run tries again. Where only its date can't be set (as an
                        // ordinary user on the backup drive, where only the owner or root may), its text is renewed already, and
                        // the next run warns of the photo's date instead.
                        if (!stored.IsCurrent)
                        {
                            try
                            {
                                hashes.Write(md5File, md5Date, true);
                                Interlocked.Increment(ref renewedCount);
                                reporter.Verbose($"{md5File} - Renewed to version {HashFile.CurrentVersion}");
                            }
                            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                            {
                                Interlocked.Increment(ref warnCount);
                                reporter.Warning($"{file.FullName} is intact, but its hash file couldn't be renewed: {ex.Message}");
                            }
                        }

                        FoundFine(file, listed, counts);
                    }
                }
                else if (HashNewFile(file, md5File, listed, counts))
                    FoundFine(file, listed, counts);
                else
                    Interlocked.Increment(ref errCount);

                reporter.Progress(i, fileCount);
            });

            // A photo fine again that keeps its marked name, as the name is taken, is a warning
            warnCount += counts.KeptMarked;
            if (renewedCount > 0)
                reporter.Detail($"{renewedCount} hash files were renewed to version {HashFile.CurrentVersion}.");
            if (counts.Marked > 0)
                reporter.Detail($"{counts.Marked} files were marked {InvalidMarker} in their names.");
            ReportFoundFine(counts);
            var failedNote = failedCount > 0 ? $" (checking failed for {failedCount} files)" : "";
            if (errCount > 0)
            {
                if (warnCount > 0)
                    reporter.Error($"Verification of {fileCount} files in {folder} folder resulted in {errCount} errors and {warnCount} warnings{failedNote}!", watch.Elapsed);
                else
                    reporter.Error($"Verification of {fileCount} files in {folder} folder resulted in {errCount} errors{failedNote}!", watch.Elapsed);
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

            var files = Common.GetFilesWithOutput(reporter, folder, DEFAULT_FILTER, true, token).Where(f => !Common.IsHiddenByName(f.Name)).ToList();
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
                if (HasHashFile(md5File))
                {
                    Interlocked.Increment(ref verified);
                    var hash = ReadFileHash(md5File);
                    var date = file.LastWriteTimeUtc;

                    var relPath = Path.GetRelativePath(folder.FullName, md5File);
                    var refMd5 = Path.Combine(reference.FullName, relPath);
                    var refFile = Path.Combine(reference.FullName, Path.GetDirectoryName(relPath)??"", file.Name);

                    if (HasHashFile(refMd5))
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
