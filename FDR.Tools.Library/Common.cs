using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.ComponentModel.DataAnnotations;
using MetadataExtractor;
using System.Reflection;

namespace FDR.Tools.Library
{
    public static class Common
    {
        // The date folders' names by default, and a date placeholder's without a format, so {edate}_{counter:3} names the files
        // like the folders an import makes
        internal const string DEFAULT_DATEFORMAT = "yyMMdd";

        // Lists attributes with their descriptions for the help, wrapped to the width of the console
        public static void ShowAttributeHelp(IReporter reporter, Dictionary<string, string> attributes, bool quoteKey = true)
        {
            ArgumentNullException.ThrowIfNull(reporter);
            // The text is wrapped to the console window. A file or a pipe has no window to ask, so it gets 80 characters.
            var windowWidth = Console.IsOutputRedirected ? 80 : Console.WindowWidth;
            var maxKeyLength = attributes.Aggregate<KeyValuePair<string, string>, int>(0, (max, cur) => max > cur.Key.Length ? max : cur.Key.Length);

            const char space = ' ';
            const char quote = '"';
            const int indentLength = 2;
            const int separatorLength = 1;
            const string bulleting = "- ";
            var attrWidth = indentLength + maxKeyLength + ((quoteKey) ? 2 : 0) + separatorLength;
            var textWidth = windowWidth - attrWidth - bulleting.Length;

            foreach (var a in attributes)
            {
                var attrLine = (new string(space, indentLength) + ((quoteKey) ? quote : String.Empty) + a.Key + ((quoteKey) ? quote : String.Empty) + new string(space, separatorLength)).PadRight(attrWidth, space) + bulleting;
                var lines = new List<string>();
                string line = String.Empty;
                foreach (var word in a.Value.Split(space))
                {
                    if ((line.Length + word.Length) >= textWidth)
                    {
                        lines.Add(line.TrimEnd());
                        line = String.Empty;
                    }
                    line += word + space;
                }
                if (line.Length > 0) lines.Add(line.TrimEnd());

                reporter.Info(attrLine + (lines.Count > 0 ? lines[0] : String.Empty));
                for (int i = 1; i < lines.Count; i++)
                    reporter.Info(new string(space, attrWidth + bulleting.Length) + lines[i]);
            }
        }

        // Reports why the folder can't be used
        public static bool IsFolderValid(string? folder, IReporter reporter)
        {
            ArgumentNullException.ThrowIfNull(reporter);
            if (string.IsNullOrWhiteSpace(folder))
            {
                reporter.Error("Folder name is missing!");
                return false;
            }
            if (!System.IO.Directory.Exists(folder))
            {
                reporter.Error("Folder doesn't exist!");
                return false;
            }
            return true;
        }

        // The Obsolete attribute of an enum's value, or null: a value that's gone (e.g. the move action, as a rename does it) is
        // still read from the configurations file, so the validation (see ConfigPartBase) can say what to write instead (the attribute's message), but it isn't
        // offered (the help's lists of values leave it out)
        internal static ObsoleteAttribute? ObsoleteOf(Type enumType, string name)
        {
            return enumType.GetField(name, BindingFlags.Public | BindingFlags.Static)?.GetCustomAttribute<ObsoleteAttribute>();
        }

        // The folder, or where it isn't (e.g. renamed, or on a card taken out), the nearest folder above it that exists, at worst
        // its drive; none when not even that is there, or the text isn't a full path (a relative one would go by the program's
        // own folder). The web's folder selector starts there. A path kept or typed elsewhere may have either separator: on
        // Windows both are separators anyway, while on Linux a backslash is a character of a name, so there the path is taken
        // as it is first, and then with its backslashes as separators.
        public static string? NearestExistingFolder(string? path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return null;
            try
            {
                if (System.IO.Directory.Exists(path)) return Path.TrimEndingDirectorySeparator(new DirectoryInfo(path).FullName);
                var folder = new DirectoryInfo(path.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar));
                while (folder != null && !folder.Exists) folder = folder.Parent;
                return folder == null ? null : Path.TrimEndingDirectorySeparator(folder.FullName);     // a drive's root keeps its separator
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
            {
                return null;    // not a path this system can have, e.g. one with a character it doesn't allow
            }
        }

        // A card's files for the import: without the hidden ones, which a camera or another system keeps for itself (a Mac's
        // ._ files) and are never photos
        public static List<ExifFile> GetFiles(DirectoryInfo folder, ImportConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);
            config.Validate();

            return ListFiles(folder, config.FileFilter, true, false, default);
        }

        // The folders a system keeps for itself, which Windows hides but Linux lists: on the NAS, Synology Photos' thumbnails
        // (about 5 for each photo, next to it), the recycle bin and the snapshots, which Windows doesn't see over the network; on
        // an NTFS drive read on Linux (the backup drive on the NAS), Windows' recycle bin and System Volume Information, which
        // Windows marks as system folders, so the listing skips them there anyway. Their files are never photos to hash, verify
        // or back up.
        private static readonly string[] SystemFolders = ["@eaDir", "#recycle", "#snapshot", "$RECYCLE.BIN", "System Volume Information"];

        // Whether a folder is one of those, by its name in any letter case
        public static bool IsSystemFolder(ReadOnlySpan<char> name)
        {
            foreach (var systemFolder in SystemFolders)
                if (name.Equals(systemFolder, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // Whether a folder or file is on a network drive: a share's path (\\server\share\...), or one on the drive whose root is the
        // longest start of its path, with the type Network, e.g. a NAS mapped to a letter. On Linux the drives are the mount points,
        // and an NFS or Samba mount is a network one.
        public static bool IsOnNetworkDrive(string fullPath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fullPath);
            if (fullPath.StartsWith(@"\\", StringComparison.Ordinal)) return true;
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var path = WithSeparator(fullPath);
            try
            {
                var drive = DriveInfo.GetDrives().Where(d => path.StartsWith(WithSeparator(d.RootDirectory.FullName), comparison)).MaxBy(d => d.RootDirectory.FullName.Length);
                return drive?.DriveType == DriveType.Network;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return false;
            }

            static string WithSeparator(string path) => path.EndsWith(Path.DirectorySeparatorChar) ? path : path + Path.DirectorySeparatorChar;
        }

        // Whole into a hidden temporary file first, which then takes its place, so a run stopped while writing never leaves half a
        // file
        internal static void WriteThroughAHiddenFile(string path, byte[] content)
        {
            var temporaryPath = Path.Combine(Path.GetDirectoryName(path)!, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
            try
            {
                File.WriteAllBytes(temporaryPath, content);
                File.SetAttributes(temporaryPath, File.GetAttributes(temporaryPath) | FileAttributes.Hidden);
                ConfigService.MoveOver(temporaryPath, path);
                File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.Hidden);
            }
            finally
            {
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            }
        }

        // A name starting with a dot is hidden, as on Linux and a Mac: never a photo, whatever its extension, e.g. a Mac's ._ files
        // (its notes on the files it copied to another system's drive). A camera's names don't start with one (Adobe RGB's: _MG_).
        public static bool IsHiddenByName(ReadOnlySpan<char> name)
        {
            return name.StartsWith('.');
        }

        // A cancellation is checked for each file, because listing a large folder tree on a NAS takes a while
        public static List<ExifFile> GetFiles(DirectoryInfo folder, string filter, bool recursive, CancellationToken token = default)
        {
            return ListFiles(folder, filter, recursive, true, token);
        }

        private static List<ExifFile> ListFiles(DirectoryInfo folder, string filter, bool recursive, bool withHidden, CancellationToken token)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(filter);
            ArgumentNullException.ThrowIfNull(folder);
            if (!folder.Exists) throw new DirectoryNotFoundException($"Folder doesn't exist! ({folder.FullName})");

            void ThrowIfCancelled()
            {
                if (token.IsCancellationRequested) throw new OperationCanceledException($"Cancelled while loading the files from {folder}!");
            }

            // One listing of the folder for all the patterns, and the names are matched here, not by the operating system:
            // in a folder marked case-sensitive, .NET 10 lets Windows match the pattern case-sensitively for a single folder.
            // The folders a system keeps for itself aren't gone into (see IsSystemFolder). Without the hidden ones, a name
            // starting with a dot is hidden on every system, as on Linux.
            var patterns = filter.Split('|');
            var options = new EnumerationOptions() { RecurseSubdirectories = recursive, AttributesToSkip = withHidden ? FileAttributes.System : FileAttributes.System | FileAttributes.Hidden };
            var listing = new FileSystemEnumerable<FileInfo>(folder.FullName, (ref FileSystemEntry entry) => (FileInfo)entry.ToFileSystemInfo(), options)
            {
                ShouldIncludePredicate = (ref FileSystemEntry entry) => !entry.IsDirectory && (withHidden || !IsHiddenByName(entry.FileName)),
                ShouldRecursePredicate = (ref FileSystemEntry entry) => !IsSystemFolder(entry.FileName) && (withHidden || !IsHiddenByName(entry.FileName))
            };
            var files = new List<ExifFile>();
            ThrowIfCancelled();
            foreach (var fi in listing)
            {
                ThrowIfCancelled();
                if (patterns.Any(pattern => FileSystemName.MatchesSimpleExpression(pattern, fi.Name, true))) files.Add(new ExifFile(fi));
            }
            return files.OrderBy(f => f.FullName).ToList();
        }

        // Lists the files as a timed step: "Loading files from ..." then "Loaded N files from ... (time)". If the listing fails
        // or is cancelled, the step doesn't end, so no "Loaded 0 files" is shown before the error.
        public static List<ExifFile> GetFilesWithOutput(IReporter reporter, DirectoryInfo folder, string filter, bool recursive, CancellationToken token)
        {
            return WithOutput(reporter, folder, () => GetFiles(folder, filter, recursive, token));
        }

        // A card's files for the import, as a timed step
        public static List<ExifFile> GetFilesWithOutput(IReporter reporter, DirectoryInfo folder, ImportConfig config, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(config);
            return WithOutput(reporter, folder, () => ListFiles(folder, config.FileFilter, true, false, token));
        }

        private static List<ExifFile> WithOutput(IReporter reporter, DirectoryInfo folder, Func<List<ExifFile>> list)
        {
            ArgumentNullException.ThrowIfNull(reporter);
            var count = 0;
            var step = reporter.Step($"Loading files from {folder}...", () => $"Loaded {count} files from {folder}");
            var files = list();
            count = files.Count;
            step.Dispose();
            return files;
        }

        // Selects a command's own files from a listing already in memory, as a timed step: "Selecting <filter> files..." then
        // "Selected N of the M files: <filter>", M being the listing's files in the folder, so both the count of the listing
        // line before it and the count the command works on are explained. FDR's own hash, error and marker files and the hidden
        // ones (see IsHiddenByName) are never a command's files, not even with *.*; when the filter took some, the line says how
        // many were left out.
        public static List<ExifFile> GetFilesWithOutput(IReporter reporter, List<ExifFile> files, DirectoryInfo folder, string filter, bool recursive)
        {
            ArgumentNullException.ThrowIfNull(reporter);
            ArgumentNullException.ThrowIfNull(files);
            var selected = new List<ExifFile>();
            var listed = 0;
            var leftOut = 0;
            var step = reporter.Step($"Selecting {filter} files...", () => $"Selected {selected.Count} of the {listed} files: {filter}" + (leftOut > 0 ? $" (without the {leftOut} hash, error, marker and hidden files)" : ""));
            var matching = GetFiles(files, folder, filter, recursive);
            selected = matching.Where(f => !Verify.IsHelperFile(f.Name) && !IsHiddenByName(f.Name)).ToList();
            leftOut = matching.Count - selected.Count;
            listed = GetFiles(files, folder, "*", recursive).Count;
            step.Dispose();
            return selected;
        }

        // Selects the files of the filter from a listing already in memory, as the folder's listing selects them (see GetFiles of a
        // folder): a pattern matches a file's name, in any letter case, and the file is in the folder, or below it when recursive;
        // a file of several patterns is selected once. A pattern that's a whole path (Cleanup's lookup of a RAW's hash or error
        // file) selects that file. The folder is compared in any letter case, as the paths are everywhere. It answers from the
        // listing alone, without asking the disk: a folder that isn't on the disk is selected from as any other.
        public static List<ExifFile> GetFiles(List<ExifFile> files, DirectoryInfo folder, string filter, bool recursive)
        {
            ArgumentNullException.ThrowIfNull(files);
            ArgumentException.ThrowIfNullOrWhiteSpace(filter);
            ArgumentNullException.ThrowIfNull(folder);

            var patterns = filter.Split('|');
            var paths = patterns.Where(pattern => Path.IsPathRooted(pattern)).ToList();
            var names = patterns.Where(pattern => !Path.IsPathRooted(pattern)).ToList();
            var folderPath = Path.TrimEndingDirectorySeparator(folder.FullName);
            var below = Path.EndsInDirectorySeparator(folderPath) ? folderPath : folderPath + Path.DirectorySeparatorChar;     // a drive's root keeps its separator

            return files.Where(file => InFolder(file) && (names.Any(name => FileSystemName.MatchesSimpleExpression(name, file.Name, true))
                || paths.Any(path => string.Equals(file.FullName, path, StringComparison.OrdinalIgnoreCase)))).OrderBy(file => file.FullName).ToList();

            bool InFolder(ExifFile file)
            {
                var directory = Path.GetDirectoryName(file.FullName) ?? "";
                return string.Equals(directory, folderPath, StringComparison.OrdinalIgnoreCase) || (recursive && directory.StartsWith(below, StringComparison.OrdinalIgnoreCase));
            }
        }

        // Adds the files of a listing that aren't in the list yet, by their paths in the exact letter case, as on Linux two
        // names that differ only in it are two files
        public static List<ExifFile> Merge(this List<ExifFile> files, List<ExifFile> filesToAdd)
        {
            var listed = new HashSet<string>(files.Select(f => f.FullName), StringComparer.Ordinal);
            files.AddRange(filesToAdd.Where(f => listed.Add(f.FullName)));
            return files;
        }

        public static string GetTimeString(Stopwatch stopwatch)
        {
            stopwatch.Stop();
            return GetTimeString(stopwatch.Elapsed);
        }

        // "43ms" under a second, otherwise to the second, without the parts that are 0: "12m 34s", "1h 5s"
        public static string GetTimeString(TimeSpan time)
        {
            var ms = (long)Math.Round(time.TotalMilliseconds, MidpointRounding.AwayFromZero);
            if (ms < 1000) return $"{ms}ms";

            var seconds = (long)Math.Round(time.TotalSeconds, MidpointRounding.AwayFromZero);
            var parts = new List<string>();
            if (seconds >= 3600) parts.Add($"{seconds / 3600}h");
            if (seconds % 3600 >= 60) parts.Add($"{seconds % 3600 / 60}m");
            if (seconds % 60 > 0) parts.Add($"{seconds % 60}s");
            return string.Join(" ", parts);
        }

        // Runs the body for each item, several at a time, handing them out one by one (so a few large files don't end up on
        // the same thread). When the token is cancelled, the items already started finish, no new ones start, and it ends
        // with an OperationCanceledException whose message comes from cancelledMessage(number of finished items).
        public static void ParallelForEach<T>(IEnumerable<T> items, int maxDegreeOfParallelism, CancellationToken token, Func<int, string> cancelledMessage, Action<T> body)
        {
            var options = new ParallelOptions() { MaxDegreeOfParallelism = maxDegreeOfParallelism, CancellationToken = token };
            int done = 0;
            try
            {
                Parallel.ForEach(Partitioner.Create(items, EnumerablePartitionerOptions.NoBuffering), options, item =>
                {
                    body(item);
                    Interlocked.Increment(ref done);
                });
            }
            catch (OperationCanceledException)
            {
                throw new OperationCanceledException(cancelledMessage(done));
            }
        }

        // The memory the files of ParallelForEachWithinMemory may hold at once: a quarter of what .NET may use, the computer's
        // memory, or the limit given to .NET (DOTNET_GCHeapHardLimit). The rest is left to the system, its file cache, and the
        // large buffers .NET frees only lazily: measured on Verify, a run's peak was about 5 times the files it held. On the
        // NAS's 1.6 GB that's 400 MB, ten photos of 40 MB. Tests set a smaller one.
        internal static long MemoryForFilesAtATime { get; set; } = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 4;

        // Runs the body for each item as ParallelForEach does, as many at a time as there are processors, but only as many as
        // the memory they hold fits (memoryOf, e.g. a file's bytes when it's read whole; see MemoryForFilesAtATime). Measured on
        // Verify, the best number depends on the disk: a NAS's disks were kept busy by 2 at a time, and more only took memory,
        // while on a PC's SSD the speed grew nearly with the processors (8 at a time 3 times as fast as 2). So the processors set
        // the number, and a fast disk gets its speed, while the memory stops it where it would run short, as with large files on
        // the NAS. There 4 processors gave 4 at a time, as fast as 2.
        public static void ParallelForEachWithinMemory<T>(IEnumerable<T> items, Func<T, long> memoryOf, CancellationToken token, Func<int, string> cancelledMessage, Action<T> body)
        {
            ParallelForEachWithinMemory(items, Environment.ProcessorCount, MemoryForFilesAtATime, memoryOf, token, cancelledMessage, body);
        }

        internal static void ParallelForEachWithinMemory<T>(IEnumerable<T> items, int maxDegreeOfParallelism, long memory, Func<T, long> memoryOf, CancellationToken token, Func<int, string> cancelledMessage, Action<T> body)
        {
            var budget = new MemoryBudget(memory);
            ParallelForEach(items, maxDegreeOfParallelism, token, cancelledMessage, item =>
            {
                var bytes = memoryOf(item);
                budget.Take(bytes, token);
                try
                {
                    body(item);
                }
                finally
                {
                    budget.Give(bytes);
                }
            });
        }

        // Runs the body for each file of a folder as ParallelForEachWithinMemory does, but a file the body can't read or write (an
        // IOException or an UnauthorizedAccessException) doesn't end the loop: failed(file, error) reports it, and the loop goes
        // on, so one unreadable photo doesn't throw away an hours-long run on the NAS or the backup drive. Unless the folder itself
        // can't be reached anymore, e.g. a drive unplugged or a NAS gone: every file left would fail the same way, so the loop
        // stops, with one error saying how many files it got through. The folder is asked only after a failure, so a run without
        // one costs no request more. Any other exception is a fault of the program, and ends the loop as before.
        public static void ParallelForEachFileOfFolder<T>(IReadOnlyCollection<T> files, DirectoryInfo folder, Func<T, long> memoryOf, CancellationToken token, Func<int, string> cancelledMessage, Action<T, Exception> failed, Action<T> body)
        {
            ArgumentNullException.ThrowIfNull(files);
            ArgumentNullException.ThrowIfNull(folder);
            ArgumentNullException.ThrowIfNull(failed);
            ArgumentNullException.ThrowIfNull(body);
            var done = 0;
            string Stopped() => $"The folder {folder.FullName} can't be reached anymore: stopped after {Volatile.Read(ref done)} of {files.Count} files!";

            try
            {
                ParallelForEachWithinMemory(files, memoryOf, token, cancelledMessage, file =>
                {
                    try
                    {
                        body(file);
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    {
                        if (!System.IO.Directory.Exists(folder.FullName)) throw new FolderGoneException(Stopped());
                        failed(file, ex);
                    }
                    Interlocked.Increment(ref done);
                });
            }
            catch (AggregateException ex) when (ex.InnerExceptions.All(inner => inner is FolderGoneException))
            {
                // One error, not one for each file running when the folder went, and the files the loop got through counted
                // once those have finished too
                throw new DirectoryNotFoundException(Stopped());
            }
        }

        // Ends the loop of ParallelForEachFileOfFolder when its folder can't be reached anymore
        private sealed class FolderGoneException(string message) : Exception(message);

        // Opens a file to read it from start to end in large chunks (the size of the file, at most 1 MB). The default 4 KB reads
        // make a photo take a thousand reads, which is slow, and on a NAS each read is a network round trip.
        public static FileStream OpenReadSequential(FileInfo file)
        {
            var bufferSize = (int)Math.Clamp(file.Length, 4096, 1024 * 1024);
            return new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize, FileOptions.SequentialScan);
        }

        public static void CopyFile(string sourceFilePath, string destFilePath)
        {
            var destFolder = Path.GetDirectoryName(destFilePath);
            if (destFolder != null && !System.IO.Directory.Exists(destFolder)) System.IO.Directory.CreateDirectory(destFolder);

            File.Copy(sourceFilePath, destFilePath, true);

            File.SetAttributes(destFilePath, File.GetAttributes(sourceFilePath));
            File.SetCreationTimeUtc(destFilePath, File.GetCreationTimeUtc(sourceFilePath));
            File.SetLastWriteTimeUtc(destFilePath, File.GetLastWriteTimeUtc(sourceFilePath));
            File.SetLastAccessTimeUtc(destFilePath, File.GetLastAccessTimeUtc(sourceFilePath));
        }

        public static DateTime? GetExifDate(IEnumerable<MetadataExtractor.Directory>? exif)
        {
            if (exif == null) return null;

            const string EIFD0 = "Exif IFD0";
            const int EIFD0_DateTime = 306;

            const string ESIFD = "Exif SubIFD";
            const int ESIFD_DateTimeOriginal = 36867;
            const int ESIFD_DateTimeDigitized = 36868;

            const string QTMH = "QuickTime Movie Header";
            const int QTMH_Created = 3;
            const int QTMH_Modified = 4;

            const string QTTH = "QuickTime Track Header";
            const int QTTH_Created = 3;
            const int QTTH_Modified = 4;

            const string IPTC = "IPTC";
            const int IPTC_DateCreated = 567;
            const int IPTC_TimeCreated = 572;
            const int IPTC_DigitalDateCreated = 574;
            const int IPTC_DigitalTimeCreated = 575;

            const string AVI = "AVI";
            const int AVI_DateTimeOriginal = 320;

            // When the photo was shot, then when it was digitized (the same for a digital camera), and only without both when the
            // file was last saved (IFD0 DateTime), which is later for a photo saved again, e.g. a phone's edit
            try
            {
                foreach (var directory in exif)
                    if (directory.Name == ESIFD && directory.ContainsTag(ESIFD_DateTimeOriginal))
                        return DateTime.ParseExact(directory.GetString(ESIFD_DateTimeOriginal)!, "yyyy:MM:dd HH:mm:ss", null);
            }
            catch { }

            try
            {
                foreach (var directory in exif)
                    if (directory.Name == ESIFD && directory.ContainsTag(ESIFD_DateTimeDigitized))
                        return DateTime.ParseExact(directory.GetString(ESIFD_DateTimeDigitized)!, "yyyy:MM:dd HH:mm:ss", null);
            }
            catch { }

            try
            {
                foreach (var directory in exif)
                    if (directory.Name == EIFD0 && directory.ContainsTag(EIFD0_DateTime))
                        return DateTime.ParseExact(directory.GetString(EIFD0_DateTime)!, "yyyy:MM:dd HH:mm:ss", null);
            }
            catch { }

            try
            {
                foreach (var directory in exif)
                    if (directory.Name == QTMH && directory.ContainsTag(QTMH_Created))
                        return directory.GetDateTime(QTMH_Created).ToLocalTime();
            }
            catch { }

            try
            {
                foreach (var directory in exif)
                    if (directory.Name == QTMH && directory.ContainsTag(QTMH_Modified))
                        return directory.GetDateTime(QTMH_Modified).ToLocalTime();
            }
            catch { }

            try
            {
                foreach (var directory in exif)
                    if (directory.Name == QTTH && directory.ContainsTag(QTTH_Created))
                        return directory.GetDateTime(QTTH_Created).ToLocalTime();
            }
            catch { }

            try
            {
                foreach (var directory in exif)
                    if (directory.Name == QTTH && directory.ContainsTag(QTTH_Modified))
                        return directory.GetDateTime(QTTH_Modified).ToLocalTime();
            }
            catch { }

            try
            {
                foreach (var directory in exif)
                    if (directory.Name == IPTC && directory.ContainsTag(IPTC_DateCreated) && directory.ContainsTag(IPTC_TimeCreated))
                        return DateTime.ParseExact(directory.GetString(IPTC_DateCreated) + " " + directory.GetString(IPTC_TimeCreated), "yyyyMMdd HHmmss", null);
            }
            catch { }

            try
            {
                foreach (var directory in exif)
                    if (directory.Name == IPTC && directory.ContainsTag(IPTC_DigitalDateCreated) && directory.ContainsTag(IPTC_DigitalTimeCreated))
                        return DateTime.ParseExact(directory.GetString(IPTC_DigitalDateCreated) + " " + directory.GetString(IPTC_DigitalTimeCreated), "yyyyMMdd HHmmss", null);
            }
            catch { }

            try
            {
                foreach (var directory in exif)
                    if (directory.Name == AVI && directory.ContainsTag(AVI_DateTimeOriginal))
                        return DateTime.ParseExact(directory.GetString(AVI_DateTimeOriginal)!, "ddd MMM dd HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture);
            }
            catch { }

            return null;
        }

        // The fraction of a second of the shooting time, which EXIF keeps in a tag of its own (SubSecTimeOriginal, or SubSecTime):
        // the digits after the decimal point, e.g. "05" is 0.05 seconds. Zero without one, or if it isn't digits.
        public static TimeSpan GetExifSubSecond(IEnumerable<MetadataExtractor.Directory>? exif)
        {
            if (exif == null) return TimeSpan.Zero;

            const string ESIFD = "Exif SubIFD";
            const int ESIFD_SubSecTimeOriginal = 37521;
            const int ESIFD_SubSecTime = 37520;

            foreach (var tag in new[] { ESIFD_SubSecTimeOriginal, ESIFD_SubSecTime })
                foreach (var directory in exif)
                    if (directory.Name == ESIFD && directory.ContainsTag(tag))
                    {
                        var digits = new string((directory.GetString(tag) ?? "").Trim().TakeWhile(char.IsDigit).Take(7).ToArray());
                        if (digits.Length > 0) return TimeSpan.FromTicks(long.Parse(digits) * (long)Math.Pow(10, 7 - digits.Length));
                    }
            return TimeSpan.Zero;
        }

        // The shooting time of a file: a video's own clock time where its phone wrote one (see QuickTimeDate), as a video's
        // movie header has only the moment in UTC; else the date of its EXIF or its movie header
        internal static DateTime? GetShootingTime(string path, IEnumerable<MetadataExtractor.Directory>? directories)
        {
            if (directories != null && directories.Any(d => d.Name == "QuickTime Movie Header") && QuickTimeDate.Read(path) is { } own)
                return own.ClockTime;
            return GetExifDate(directories);
        }

        public static DateTime? GetExifDateOnly(this FileInfo file)
        {
            try
            {
                IEnumerable<MetadataExtractor.Directory> directories = ImageMetadataReader.ReadMetadata(file.FullName);
                return GetShootingTime(file.FullName, directories);
            }
            catch { }

            return null;
        }

        public static DateTime GetExifDate(this FileInfo file, DateTime defaultDate)
        {
            DateTime? date = GetExifDateOnly(file);
            return date ?? defaultDate;
        }

        public static DateTime GetExifDate(this FileInfo file)
        {
            return GetExifDate(file, file.CreationTime < file.LastWriteTime ? file.CreationTime : file.LastWriteTime);
        }


        #region Attributes of enum members

        public static T? GetAttribute<T>(this Enum enumVal) where T : Attribute
        {
            var type = enumVal.GetType();
            var memInfo = type.GetMember(enumVal.ToString());
            var attributes = memInfo[0].GetCustomAttributes(typeof(T), false);
            return (attributes.Length > 0) ? (T)attributes[0] : null;
        }

        public static string GetDisplayName(this Enum enumVal)
        {
            var displayAttribute = enumVal.GetAttribute<DisplayAttribute>();
            if (displayAttribute != null && !string.IsNullOrWhiteSpace(displayAttribute.Name))
                return displayAttribute.Name;

            return enumVal.ToString();
        }

        #endregion

    }
}
