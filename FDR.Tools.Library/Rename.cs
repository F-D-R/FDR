using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace FDR.Tools.Library
{
    // Rename and Move report through the IReporter they get; the pattern helpers and the help texts are static
    public sealed class Rename
    {
        private readonly IReporter reporter;

        public Rename(IReporter reporter)
        {
            ArgumentNullException.ThrowIfNull(reporter);
            this.reporter = reporter;
        }

        internal const string REGEX = "{([^:}]*)(?::([^:}]*))?(?::([^:}]*))?}";
        internal const string NOW = "now";                   // Current date time
        internal const string NAME = "name";                 // Name without extension
        internal const string PFOLDER = "pfolder";           // Parent folder
        internal const string CDATE = "cdate";               // Creation date
        internal const string MDATE = "mdate";               // Modify date
        internal const string EDATE = "edate";               // EXIF date (=SDATE)
        internal const string SDATE = "sdate";               // Shooting date (=EDATE)
        internal const string COUNTER = "counter";           // File counter starting with 1

        public static void ShowRenameHelp(IReporter reporter)
        {
            reporter.Info("");
            reporter.Info("Renames the files matching a filter in the folder given after the -rename option based on a RenameConfig.");
            reporter.Info("");
            reporter.Info("The rename function can have the following attributes in a RenameConfigs object:");
            Common.ShowAttributeHelp(reporter, RenameConfig.GetRenameConfigAttributeList());
            Rename.ShowFilenamePatternHelp(reporter);
        }

        public static void ShowFilenamePatternHelp(IReporter reporter)
        {
            reporter.Info("");
            reporter.Info("The FilenamePattern can have the following formatting placeholders:");
            Common.ShowAttributeHelp(reporter, GetRenamePlaceholderList(), false);
            reporter.Info("");
            reporter.Info("...see the detailed format description here:");
            reporter.Info("    https://learn.microsoft.com/en-us/dotnet/standard/base-types/custom-date-and-time-format-strings");
        }

        public static Dictionary<string, string> GetRenamePlaceholderList()
        {
            var list = new Dictionary<string, string>()
            {
                { $"{{{NAME}}}", "Name without extension" },
                { $"{{{NAME}:start,length}}", "Name without extension with start index and character length" },
                { $"{{{PFOLDER}}}", "Parent folder's name" },
                { $"{{{PFOLDER}:start,length}}", "Parent folder's name with start index and character length" },
                { $"{{{NOW}}}", "Current date time" },
                { $"{{{NOW}:format}}", "Current date time with custom date format" },
                { $"{{{CDATE}}}", "Creation date" },
                { $"{{{CDATE}:format}}", "Creation date with custom date format" },
                { $"{{{MDATE}}}", "Modify date" },
                { $"{{{MDATE}:format}}", "Modify date with custom date format" },
                { $"{{{EDATE}}}", $"EXIF date (={SDATE})" },
                { $"{{{EDATE}:format}}", $"EXIF date (={SDATE}) with custom date format" },
                { $"{{{SDATE}}}", $"Shooting date (={EDATE})" },
                { $"{{{SDATE}:format}}", $"Shooting date (={EDATE}) with custom date format" },
                { $"{{{COUNTER}}}", "File counter" },
                { $"{{{COUNTER}:digits}}", "File counter with custom number of digits or 'auto'" }
            };
            return list;
        }

        public static Dictionary<string, string> GetDateFormatters()
        {
            var list = new Dictionary<string, string>()
            {
                { "d", "Day of the month, from 1 to 31" },
                { "dd", "Day of the month, from 01 to 31" },
                { "ddd", "Abbreviated name of the day of the week" },
                { "dddd", "Full name of the day of the week" },
                { "h", "Hour, using a 12-hour clock from 1 to 12" },
                { "hh", "Hour, using a 12-hour clock from 01 to 12" },
                { "H", "Hour, using a 24-hour clock from 0 to 23" },
                { "HH", "Hour, using a 24-hour clock from 00 to 23" },
                { "K", "Time zone information" },
                { "m", "Minute, from 0 to 59" },
                { "mm", "Minute, from 00 to 59" },
                { "M", "Month, from 1 to 12" },
                { "MM", "Month, from 01 to 12" },
                { "MMM", "Abbreviated name of the month" },
                { "MMMM", "Full name of the month" },
                { "s", "Second, from 0 to 59" },
                { "ss", "Second, from 00 to 59" },
                { "t", "First character of the AM/PM designator" },
                { "tt", "AM/PM designator" },
                { "y", "Year, from 0 to 99" },
                { "yy", "Year, from 00 to 99" },
                { "yyyy", "Year as a four-digit number" },
                { "z", "Hours offset from UTC, with no leading zeros" },
                { "zz", "Hours offset from UTC, with a leading zero for a single-digit value" },
                { "zzz", "Hours and minutes offset from UTC" },
                { ":", "Time separator" },
                { "/", "Date separator" },
                { "\\", "Escape character" }
            };
            return list;
        }

        public static string EvaluateNamePattern(string pattern, FileSystemInfo? fsi)
        {
            string result = pattern;

            var regex = new Regex(REGEX, RegexOptions.IgnoreCase | RegexOptions.Singleline);
            foreach (Match match in regex.Matches(pattern))
            {
                string arg = match.Groups.Count > 2 ? match.Groups[2].Value : string.Empty;

                switch (match.Groups[1].Value.ToLower())
                {
                    case NAME:
                        if (fsi != null)
                        {
                            var args = arg.Split(",");
                            if (args.Length >= 2)
                                result = result.Replace(match.Value, Path.GetFileNameWithoutExtension(fsi.Name).Substring(int.Parse(args[0]), int.Parse(args[1])), StringComparison.InvariantCultureIgnoreCase);
                            else
                                result = result.Replace(match.Value, Path.GetFileNameWithoutExtension(fsi.Name), StringComparison.InvariantCultureIgnoreCase);
                        }
                        break;

                    case CDATE:
                        if (fsi != null)
                            result = result.Replace(match.Value, fsi.CreationTime.ToString(arg), StringComparison.InvariantCultureIgnoreCase);
                        break;

                    case MDATE:
                        if (fsi != null)
                            result = result.Replace(match.Value, fsi.LastWriteTime.ToString(arg), StringComparison.InvariantCultureIgnoreCase);
                        break;

                    case NOW:
                        result = result.Replace(match.Value, DateTime.Now.ToString(arg), StringComparison.InvariantCultureIgnoreCase);
                        break;
                }
            }

            return result;
        }

        public static string EvaluateFolderNamePattern(string pattern, DirectoryInfo? folder)
        {
            string result = EvaluateNamePattern(pattern, folder);

            var regex = new Regex(REGEX, RegexOptions.IgnoreCase | RegexOptions.Singleline);
            foreach (Match match in regex.Matches(pattern))
            {
                string arg = match.Groups.Count > 2 ? match.Groups[2].Value : string.Empty;

                switch (match.Groups[1].Value.ToLower())
                {
                    case PFOLDER:
                        if (folder != null)
                        {
                            var args = arg.Split(",");
                            if (args.Length >= 2)
                                result = result.Replace(match.Value, folder.Parent?.Name.Substring(int.Parse(args[0]), int.Parse(args[1])), StringComparison.InvariantCultureIgnoreCase);
                            else
                                result = result.Replace(match.Value, folder.Parent?.Name, StringComparison.InvariantCultureIgnoreCase);
                        }
                        break;
                }
            }

            return result;
        }

        public static string EvaluateFileNamePattern(string pattern, FileInfo? file, int counter = 1)
        {
            string result = EvaluateNamePattern(pattern, file);

            var regex = new Regex(REGEX, RegexOptions.IgnoreCase | RegexOptions.Singleline);
            foreach (Match match in regex.Matches(pattern))
            {
                string arg = match.Groups.Count > 2 ? match.Groups[2].Value : string.Empty;

                switch (match.Groups[1].Value.ToLower())
                {
                    case PFOLDER:
                        if (file != null)
                        {
                            var args = arg.Split(",");
                            if (args.Length >= 2)
                                result = result.Replace(match.Value, file.Directory?.Name.Substring(int.Parse(args[0]), int.Parse(args[1])), StringComparison.InvariantCultureIgnoreCase);
                            else
                                result = result.Replace(match.Value, file.Directory?.Name, StringComparison.InvariantCultureIgnoreCase);
                        }
                        break;

                    case EDATE:
                    case SDATE:
                        if (file != null)
                        {
                            var date = Common.GetExifDate(file);
                            result = result.Replace(match.Value, date.ToString(arg), StringComparison.InvariantCultureIgnoreCase);
                        }
                        break;

                    case COUNTER:
                        _=int.TryParse(arg, out int digits);
                        result = result.Replace(match.Value, string.Format("{0:D" + digits.ToString() + "}", counter), StringComparison.InvariantCultureIgnoreCase);
                        break;
                }
            }

            return result;
        }

        public static string EvaluateFileNamePattern(string pattern, ExifFile? file, int counter = 1)
        {
            string result = pattern;

            var regex = new Regex(REGEX, RegexOptions.IgnoreCase | RegexOptions.Singleline);
            foreach (Match match in regex.Matches(pattern))
            {
                string arg = match.Groups.Count > 2 ? match.Groups[2].Value : string.Empty;

                switch (match.Groups[1].Value.ToLower())
                {
                    case EDATE:
                    case SDATE:
                        if (file != null)
                        {
                            var date = file.ExifTime;
                            result = result.Replace(match.Value, date.ToString(arg), StringComparison.InvariantCultureIgnoreCase);
                        }
                        break;
                }
            }

            return EvaluateFileNamePattern(result, file?.FileInfo, counter);
        }

        public static void RenameFolder(DirectoryInfo folder, string? pattern)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(pattern);
            ArgumentNullException.ThrowIfNull(folder);
            if (!folder.Exists) throw new DirectoryNotFoundException("Folder doesn't exist! " + folder.FullName);

            var path = folder.Parent?.FullName;

            var name = EvaluateFolderNamePattern(pattern, folder);
            folder.MoveTo(Path.Combine(path??"", name));
        }

        public static void RenameFolder(DirectoryInfo folder, RenameConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);
            RenameFolder(folder, config.FilenamePattern);
        }

        public static string CalculateFileName(ExifFile file, RenameConfig config, int counter = 1)
        {
            ArgumentNullException.ThrowIfNull(config);
            ArgumentNullException.ThrowIfNull(file);
            if (!file.Exists) throw new FileNotFoundException("File doesn't exist!", file.FullName);

            var newName = EvaluateFileNamePattern(config.FilenamePattern??"{name}", file, counter);
            if (config.FilenameCase == CharacterCasing.lower)
                newName = newName.ToLower();
            else if (config.FilenameCase == CharacterCasing.upper)
                newName = newName.ToUpper();

            var extension = Path.GetExtension(file.Name);
            if (config.ExtensionCase == CharacterCasing.lower)
                extension = extension.ToLower();
            else if (config.ExtensionCase == CharacterCasing.upper)
                extension = extension.ToUpper();

            return Path.Combine(file.DirectoryName??"", newName + extension);
        }

        public void RenameFile(ExifFile file, RenameConfig config, ref int counter, int progressDone, int progressTotal)
        {
            ArgumentNullException.ThrowIfNull(config);
            ArgumentNullException.ThrowIfNull(file);
            if (!File.Exists(file.FullName)) return;    //file.Exists wouldn't work here without Refresh()!

            var origName = file.Name;
            var newFullName = CalculateFileName(file, config, counter);
            var newName = Path.GetFileName(newFullName);
            string newDir = Path.GetDirectoryName(newFullName)??"";

            if (string.Compare(file.FullName, newFullName, false) == 0)
            {
                reporter.Verbose($"{file.FullName} matches the new name...");
            }
            else
            {
                List<ExifFile>? files = null;
                if (config.AdditionalFiles)
                    files = Common.GetFiles(file.Directory!, Path.GetFileNameWithoutExtension(file.FullName) + ".*", false).ToList();
                else
                    files = new List<ExifFile>() { file };

                //Get the oldest file and rename all according to that
                if (files != null && files.Count > 0)
                {
                    var oldestFile = files.OrderBy(f => f.ExifTime).First();
                    newFullName = CalculateFileName(oldestFile, config, counter);
                    newName = Path.GetFileNameWithoutExtension(newFullName);

                    files.ForEach(f => Rename(f.FileInfo, newDir, newName));

                    counter++;
                }
            }

            reporter.Progress(progressDone, progressTotal);
            return;

            void Rename(FileInfo file, string newDir, string newName)
            {
                var ext = file.Extension;
                if (config.ExtensionCase == CharacterCasing.lower)
                    ext = ext.ToLower();
                else if (config.ExtensionCase == CharacterCasing.upper)
                    ext = ext.ToUpper();

                var destFile = newName + ext;
                var destPath = Path.Combine(newDir, destFile);

                if (string.Compare(file.FullName, destPath, false) != 0)
                {
                    var destFolder = Path.GetDirectoryName(destPath);
                    if (destFolder != null && !Directory.Exists(destFolder))
                    {
                        reporter.Verbose($"Creating destination folder {destFolder}");
                        Directory.CreateDirectory(destFolder);
                    }

                    reporter.Verbose($"Moving file {file.FullName} to {destPath}");
                    File.Move(file.FullName, destPath);
                }
                else
                    reporter.Verbose($"{file.Name} matches the new name...");
            }
        }

        // How the names of a file and its additional files start: the files of the same name with any extension (e.g.
        // IMG_0001.JPG and IMG_0001.CR3), in the same folder
        private static string SameNameStart(ExifFile file)
        {
            return Path.Combine(Path.GetDirectoryName(file.FullName)!, Path.GetFileNameWithoutExtension(file.Name) + ".");
        }

        private void CalculateNewLocation(List<ExifFile> allFiles, ExifFile file, RenameConfig config, ref int counter, int progressDone, int progressTotal)
        {
            ArgumentNullException.ThrowIfNull(config);
            ArgumentNullException.ThrowIfNull(file);
            if (file.NewLocationSpecified) return;      //file already has new location
            if (!File.Exists(file.FullName)) return;    //file.Exists wouldn't work here without Refresh()!

            string origName = file.Name;
            string newFullName = CalculateFileName(file, config, counter);
            string newName = Path.GetFileName(newFullName);
            string newDir = Path.GetDirectoryName(newFullName)??"";

            if (string.Compare(file.FullName, newFullName, false) == 0)
            {
                reporter.Verbose($"{file.FullName} matches the new name...");
            }
            else
            {
                if (config.AdditionalFiles)
                {
                    string fileStart = SameNameStart(file);
                    reporter.Verbose($"Look for additional files starting with: {fileStart}");
                    var files = allFiles.Where(f => f.FullName.StartsWith(fileStart)).ToList();

                    var oldestFile = files.OrderBy(f => f.ExifTime).First();
                    newFullName = CalculateFileName(oldestFile, config, counter);
                    newName = Path.GetFileNameWithoutExtension(newFullName);

                    files.ForEach(f => SetNewLocation(f, newDir, newName));
                }
                else
                {
                    reporter.Verbose($"New location for file {file.FullName} is {newFullName}");
                    file.NewLocation = newFullName;
                }

                counter++;
            }

            reporter.Progress(progressDone, progressTotal);
            return;

            void SetNewLocation(ExifFile file, string newDir, string newName)
            {
                var ext = file.Extension;
                if (config.ExtensionCase == CharacterCasing.lower)
                    ext = ext.ToLower();
                else if (config.ExtensionCase == CharacterCasing.upper)
                    ext = ext.ToUpper();

                var destFile = newName + ext;
                var destPath = Path.Combine(newDir, destFile);

                if (string.Compare(file.FullName, destPath, false) != 0)
                {
                    reporter.Verbose($"New location for file {file.FullName} is {destPath}");
                    file.NewLocation = destPath;
                }
                else
                    reporter.Verbose($"{file.Name} matches the new name...");
            }
        }

        public void MoveFilesInFolder(DirectoryInfo folder, MoveConfig config, List<ExifFile>? allFiles = null, CancellationToken token = default)
        {
            ArgumentNullException.ThrowIfNull(config);
            ArgumentNullException.ThrowIfNull(folder);

            reporter.Info($"Moving {config.FileFilter} files in {folder.FullName} to {config.RelativeFolder}");

            _RenameFilesInFolder(folder, config.GetNewRenameConfig(), allFiles, token);
        }

        public void RenameFilesInFolder(DirectoryInfo folder, RenameConfig config, List<ExifFile>? allFiles = null, CancellationToken token = default)
        {
            ArgumentNullException.ThrowIfNull(config);
            ArgumentNullException.ThrowIfNull(folder);

            var filter = config.FileFilter;
            if (string.IsNullOrWhiteSpace(filter)) filter = "*.*";

            reporter.Info($"Renaming {filter} files in {folder.FullName}");

            _RenameFilesInFolder(folder, config, allFiles, token);
        }

        // A cancellation stops the rename between files: the files being moved are finished and no new ones start. The files
        // renamed so far keep their new names, and the message says how many there are.
        private void _RenameFilesInFolder(DirectoryInfo folder, RenameConfig config, List<ExifFile>? allFiles, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(config);
            config.Validate();
            ArgumentNullException.ThrowIfNull(folder);
            if (!folder.Exists) throw new DirectoryNotFoundException($"Folder doesn't exist! ({folder.FullName})");

            var stopwatch = Stopwatch.StartNew();
            int renamed = 0;
            int failed = 0;
            string RelativePath(string path) => Path.GetRelativePath(folder.FullName, path);

            var filter = config.FileFilter;
            if (string.IsNullOrWhiteSpace(filter)) filter = "*.*";

            var dirFiles = Common.GetFilesWithOutput(reporter, folder, "*.*", config.Recursive, token);
            if (allFiles == null)
                allFiles = dirFiles;
            else
                allFiles.Merge(dirFiles);

            var files = Common.GetFiles(allFiles, folder, filter, config.Recursive);
            int fileCount = files.Count;

            string Cancelled() => $"Rename cancelled! {renamed} files were renamed so far.";

            int i = 0;
            // The EXIF dates the rename reads: to order the files for a counter, for {edate} in the names, and, with the
            // additional files, to name each group after its oldest file. They're all loaded here, 8 at a time: on a NAS one
            // takes about 50 ms, and the calculation below would read them one by one.
            if (config.NeedsOrdering() || config.HasExifDate() || config.AdditionalFiles)
            {
                var datedFiles = files;
                if (config.AdditionalFiles)
                    datedFiles = files.SelectMany(f =>
                    {
                        var start = SameNameStart(f);
                        return allFiles.Where(other => other.FullName.StartsWith(start));
                    }).Distinct().ToList();
                int datedCount = datedFiles.Count;

                //Parallel exif loading; when it's cancelled, the step doesn't end with a "Loaded" message
                var exifStep = reporter.Step($"Loading EXIF date of {datedCount} files...", () => $"Loaded EXIF date of {datedCount} files.");
                i = 0;
                DateTime dummy;
                reporter.Progress(0, datedCount);
                Common.ParallelForEach(datedFiles, 8, token, _ => Cancelled(), file =>
                {
                    dummy = file.ExifTime;
                    reporter.Progress(Interlocked.Increment(ref i), datedCount);
                });
                exifStep.Dispose();
            }

            if (config.NeedsOrdering())
            {
                //Ordering files
                using (reporter.Step($"Ordering {fileCount} files...", () => $"Ordered {fileCount} files."))
                {
                    //TODO: configurable ordering
                    //TODO: ordering by the rename pattern without counter??? (plus the original name as secondary)
                    files = files.OrderBy(f => f.ExifTime).ThenBy(f => f.Name).ToList();
                }
            }

            //Calculating new locations; when it's cancelled, the step doesn't end with a "Calculated" message
            var calculationStep = reporter.Step($"Calculating new location for {fileCount} files...", () => $"Calculated new location for {fileCount} files.");
            {
                // {counter:auto} becomes a fixed number of digits for this run. That goes into a copy, so the configuration
                // given here (maybe one that others use too) never changes, not even when the rename stops with an error.
                var runConfig = config.Clone();
                runConfig.FilenamePattern = config.FilenamePattern?.Replace($"{{{COUNTER}:auto}}", $"{{{COUNTER}:" + fileCount.ToString().Length + "}");

                int counter = 1;
                reporter.Progress(0, fileCount);
                foreach (var file in files)
                {
                    if (token.IsCancellationRequested) throw new OperationCanceledException(Cancelled());
                    try
                    {
                        CalculateNewLocation(allFiles, file, runConfig, ref counter, counter, fileCount);
                    }
                    catch (Exception ex)
                    {
                        var message = $"Failed to calculate the new name of {RelativePath(file.FullName)}: {ex.Message}";
                        if (config.StopOnError) throw new IOException(message, ex);
                        failed++;
                        reporter.Warning(message);
                    }
                }
            }
            calculationStep.Dispose();

            //Folder creation
            using (reporter.Step("Creating destination folder(s)...", () => "Created destination folder(s)."))
            {
                files.Where(f => f.NewLocationSpecified).Select(f => Path.GetDirectoryName(f.NewLocation)).Distinct().ToList().ForEach(d =>
                {
                    if (!Directory.Exists(d))
                    {
                        reporter.Verbose($"Creating folder {d}");
                        Directory.CreateDirectory(d!);
                    }
                });
            }

            //Parallel renaming (with the RAW, hash and other files that go with the filtered ones); when it's stopped, the step
            //doesn't end with a "Renamed" message
            var toMove = allFiles.Where(f => f.NewLocationSpecified).ToList();
            var renameStep = reporter.Step($"Renaming {fileCount} files...", () => $"Renamed {renamed} files.", MessageType.Status);
            i = 0;
            reporter.Progress(0, toMove.Count);
            Common.ParallelForEach(toMove, 8, token, _ => Cancelled(), file =>
            {
                var newLocation = file.NewLocation!;
                try
                {
                    reporter.Verbose($"Moving file {file.FullName} to {newLocation}");
                    file.MoveToNewLocation();
                    Interlocked.Increment(ref renamed);
                }
                catch (Exception ex)
                {
                    var message = $"Failed to rename {RelativePath(file.FullName)} to {RelativePath(newLocation)}: {ex.Message}";
                    if (config.StopOnError) throw new IOException(message, ex);
                    Interlocked.Increment(ref failed);
                    reporter.Warning(message);
                }
                reporter.Progress(Interlocked.Increment(ref i), toMove.Count);
            });
            renameStep.Dispose();


            if (failed > 0)
                reporter.Warning($"Renaming of {fileCount} files in {folder.FullName} folder succeeded with {failed} warnings: {renamed} files were renamed.", stopwatch.Elapsed);
            else
                reporter.Success($"Renaming of {fileCount} files in {folder.FullName} folder succeeded: {renamed} files were renamed.", stopwatch.Elapsed);
        }
    }
}
