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
    // Renames, and moves with a folder in the pattern; it reports through the IReporter it gets, the pattern helpers and the help
    // texts are static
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

        // The mark a file in the way of another gets in front of its name for the time of a rename (phase 1 of the moves): a run
        // interrupted in between leaves it, and the next run takes such a file as any other, as {name} leaves the mark out
        internal const string MovingMarker = "~renaming~";

        internal static string WithoutMovingMarker(string name)
        {
            while (name.StartsWith(MovingMarker, StringComparison.Ordinal)) name = name[MovingMarker.Length..];
            return name;
        }

        public static void ShowRenameHelp(IReporter reporter)
        {
            CommandHelp.Show(reporter, Operation.Rename);
            reporter.Info("");
            reporter.Info($"The settings of a rename configuration, in the {nameof(AppConfig.RenameConfigs)} section of the configurations file:");
            Common.ShowAttributeHelp(reporter, SettingHelp.DescriptionsOf<RenameConfig>(SettingHelpForm.ConfigurationsFile));
            Rename.ShowFilenamePatternHelp(reporter);
        }

        // For the moves too, as they're renames
        internal static string UnfinishedRenameHelp => $"Before anything moves, the plan goes into the folder, in the hidden file {RenamePlanFile.FileName}, which is deleted once every file has moved. If a run doesn't get that far (a file that can't be moved, a lost connection, a stopped run), the next rename of the folder finishes that plan first, as it was planned, so the files of a group (e.g. a RAW and its JPG) get together again. If that can't be done, the run stops before it renames anything and says why: clear the way and run it again, or delete {RenamePlanFile.FileName} to give the rest of that rename up.";

        public static void ShowFilenamePatternHelp(IReporter reporter)
        {
            reporter.Info("");
            reporter.Info($"The placeholders that \"{nameof(RenameConfig.FilenamePattern)}\" can have:");
            Common.ShowAttributeHelp(reporter, GetRenamePlaceholderList(), false);
            reporter.Info("");
            reporter.Info("The date formats (e.g. yyMMdd) are described here:");
            reporter.Info("    https://learn.microsoft.com/en-us/dotnet/standard/base-types/custom-date-and-time-format-strings");
        }

        public static Dictionary<string, string> GetRenamePlaceholderList()
        {
            var list = new Dictionary<string, string>()
            {
                { $"{{{NAME}}}", "The file's name, without its extension" },
                { $"{{{NAME}:start,length}}", $"A part of the file's name: length characters from start, counted from 0 (e.g. {{{NAME}:0,4}}, the first four)" },
                { $"{{{PFOLDER}}}", "The name of the folder the file is in" },
                { $"{{{PFOLDER}:start,length}}", $"A part of the folder's name, as with {{{NAME}:start,length}}" },
                { $"{{{NOW}}}", $"The current date, as {Common.DEFAULT_DATEFORMAT}" },
                { $"{{{NOW}:format}}", $"The current date and time, in a date format (e.g. {{{NOW}:yyMMdd_HHmm}})" },
                { $"{{{CDATE}}}", $"The date the file was created on its disk (for a copy, usually when it was copied), as {Common.DEFAULT_DATEFORMAT}" },
                { $"{{{CDATE}:format}}", "The date the file was created, in a date format" },
                { $"{{{MDATE}}}", $"The date the file was last modified, which its copies keep, as {Common.DEFAULT_DATEFORMAT}" },
                { $"{{{MDATE}:format}}", $"The date the file was last modified, in a date format (e.g. {{{MDATE}:yyyy-MM-dd}})" },
                { $"{{{EDATE}}}", $"The date the photo was taken, from its EXIF, or without one the earlier of {{{CDATE}}} and {{{MDATE}}}, as {Common.DEFAULT_DATEFORMAT} (the same as {{{SDATE}}})" },
                { $"{{{EDATE}:format}}", $"The EXIF date, in a date format, with ff or fff the fraction of the second the camera wrote (the same as {{{SDATE}:format}})" },
                { $"{{{SDATE}}}", $"The shooting date, as {Common.DEFAULT_DATEFORMAT} (the same as {{{EDATE}}})" },
                { $"{{{SDATE}:format}}", $"The shooting date, in a date format (e.g. {{{SDATE}:yyMMdd_HHmmss}})" },
                { $"{{{COUNTER}}}", "The file's number in the run, from 1" },
                { $"{{{COUNTER}:digits}}", $"The file's number with that many digits (e.g. {{{COUNTER}:3}} makes 001), or with {{{COUNTER}:auto}} as many as the number of files needs" }
            };
            return list;
        }

        // The date formatters the pattern editor offers. Not the separators, which a date can't have (see DateOf): ":", which a file
        // name can't have, and "/", the date separator of the regional settings. Nor the time zone's offset with its ":" (K, zzz).
        // The escape character stays, as it puts no backslash in the name, it lets a letter through as it is.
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
                { "m", "Minute, from 0 to 59" },
                { "mm", "Minute, from 00 to 59" },
                { "M", "Month, from 1 to 12" },
                { "MM", "Month, from 01 to 12" },
                { "MMM", "Abbreviated name of the month" },
                { "MMMM", "Full name of the month" },
                { "s", "Second, from 0 to 59" },
                { "ss", "Second, from 00 to 59" },
                { "f", "Tenths of a second, from 0 to 9: of the EXIF date as the camera wrote them, 0 without them" },
                { "ff", "Hundredths of a second, from 00 to 99: of the EXIF date as the camera wrote them, 00 without them" },
                { "fff", "Thousandths of a second, from 000 to 999: of the EXIF date as the camera wrote them, 000 without them" },
                { "t", "First character of the AM/PM designator" },
                { "tt", "AM/PM designator" },
                { "y", "Year, from 0 to 99" },
                { "yy", "Year, from 00 to 99" },
                { "yyyy", "Year as a four-digit number" },
                { "z", "Hours offset from UTC, with no leading zeros" },
                { "zz", "Hours offset from UTC, with a leading zero for a single-digit value" },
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
                            // Without the marks of a rename caught halfway and of an invalid photo, which aren't part of its name:
                            // Rename puts the invalid photo's back at the end of its new name, while Convert's and Resize's files
                            // are new, and whole when they're written
                            var name = Path.GetFileNameWithoutExtension(Verify.WithoutInvalidMarker(WithoutMovingMarker(fsi.Name)));
                            var args = arg.Split(",");
                            if (args.Length >= 2)
                                result = result.Replace(match.Value, PartOf(name, match.Value, NAME, args), StringComparison.InvariantCultureIgnoreCase);
                            else
                                result = result.Replace(match.Value, name, StringComparison.InvariantCultureIgnoreCase);
                        }
                        break;

                    case CDATE:
                        if (fsi != null)
                            result = result.Replace(match.Value, DateOf(fsi.CreationTime, match), StringComparison.InvariantCultureIgnoreCase);
                        break;

                    case MDATE:
                        if (fsi != null)
                            result = result.Replace(match.Value, DateOf(fsi.LastWriteTime, match), StringComparison.InvariantCultureIgnoreCase);
                        break;

                    case NOW:
                        result = result.Replace(match.Value, DateOf(DateTime.Now, match), StringComparison.InvariantCultureIgnoreCase);
                        break;
                }
            }

            return result;
        }

        // The part {name:start,length} or {pfolder:start,length} takes. One running past the end of the name ends with it, as the
        // names of a folder differ in length, but one starting after it would be empty, and could leave a file without a name.
        internal static string PartOf(string name, string placeholder, string placeholderName, string[] args)
        {
            if (!int.TryParse(args[0], out int start) || start < 0 || !int.TryParse(args[1], out int length) || length < 1)
                throw new ArgumentException($"{placeholder} needs a start from 0 and a length from 1, e.g. {{{placeholderName}:0,4}}");
            if (start >= name.Length)
                throw new ArgumentException($"{placeholder} starts at character {start}, counted from 0, but \"{name}\" has only {name.Length} character{(name.Length == 1 ? "" : "s")}");
            return name.Substring(start, Math.Min(length, name.Length - start));
        }

        // A date in its placeholder's format, or without one in the date folders' default, as the date and the time of the
        // regional settings have a ":". Nothing in a date makes a folder, not even on purpose, as separate placeholders do that:
        // not a "/" of the format, which is the date separator of the regional settings, nor an escaped or quoted one. A ":" ends
        // the format, so the rest would be left out.
        private static string DateOf(DateTime date, Match match)
        {
            if (match.Groups[3].Success)
                throw new ArgumentException($"{match.Value} has \":\", which a file name can't have: use \"-\" or \"_\" instead");
            var format = string.IsNullOrEmpty(match.Groups[2].Value) ? Common.DEFAULT_DATEFORMAT : match.Groups[2].Value;
            var text = date.ToString(format);
            if (format.Contains('/') || text.Contains('/') || text.Contains('\\'))
            {
                var separator = format.Contains('/') || text.Contains('/') ? "/" : "\\";
                var placeholder = match.Groups[1].Value;
                throw new ArgumentException($"{match.Value} has \"{separator}\", which a date can't have: for folders, put it between placeholders, e.g. {{{placeholder}:yyyy}}/{{{placeholder}:MM}}, and in the date use \"-\" or \"_\"");
            }
            return text;
        }

        public static string EvaluateFileNamePattern(string pattern, FileInfo? file, int counter = 1)
        {
            CheckStart(pattern);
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
                                result = result.Replace(match.Value, file.Directory == null ? null : PartOf(file.Directory.Name, match.Value, PFOLDER, args), StringComparison.InvariantCultureIgnoreCase);
                            else
                                result = result.Replace(match.Value, file.Directory?.Name, StringComparison.InvariantCultureIgnoreCase);
                        }
                        break;

                    case EDATE:
                    case SDATE:
                        if (file != null)
                        {
                            var shot = new ExifFile(file);
                            result = result.Replace(match.Value, DateOf(shot.ExifTime + shot.ExifSubSecond, match), StringComparison.InvariantCultureIgnoreCase);
                        }
                        break;

                    case COUNTER:
                        _=int.TryParse(arg, out int digits);
                        result = result.Replace(match.Value, string.Format("{0:D" + digits.ToString() + "}", counter), StringComparison.InvariantCultureIgnoreCase);
                        break;
                }
            }

            CheckNames(result);
            return result;
        }

        // The new place goes from the files' own folder: joined to it, a path from a drive would be taken as it is, and on
        // Windows "\x" would be on the drive the program was started from. Only the pattern's own text can start one so.
        private static void CheckStart(string pattern)
        {
            const string fromTheFolder = "it goes from the files' own folder, e.g. RAW/{name}, or ../{name} for the folder above";
            if (pattern.StartsWith('/') || pattern.StartsWith('\\'))
                throw new ArgumentException($"A pattern can't start with \"/\" or \"\\\", the top of a drive or a network place: {fromTheFolder}");
            if (pattern.Length >= 2 && char.IsAsciiLetter(pattern[0]) && pattern[1] == ':')
                throw new ArgumentException($"A pattern can't start with a drive (\"{pattern[..2]}\"): {fromTheFolder}");
        }

        // Windows refuses these and the control characters in a file's or a folder's name, and the NAS's share reached from
        // Windows does too, so they're refused on Linux as well, before anything moves
        private static readonly char[] RefusedNameCharacters = ['<', '>', ':', '"', '|', '?', '*'];

        // Each name of a pattern's result: the folders' in front of the file's, between the separators, which stay
        private static void CheckNames(string result)
        {
            var names = result.Split('/', '\\');
            for (int i = 0; i < names.Length; i++)
            {
                var refused = names[i].Where(RefusedNameCharacters.Contains).Distinct().Select(character => $"\"{character}\"").ToList();
                if (names[i].Any(character => character < ' ')) refused.Add("a control character");
                if (refused.Count == 0) continue;

                var listed = refused.Count == 1 ? refused[0] : string.Join(", ", refused.SkipLast(1)) + " and " + refused[^1];
                throw new ArgumentException($"\"{names[i]}\" can't be a {(i == names.Length - 1 ? "file" : "folder")} name, as it has {listed}");
            }
        }

        // The EXIF date with the fraction of the second the camera wrote, or the one given (a group's, see CalculateNewLocation)
        public static string EvaluateFileNamePattern(string pattern, ExifFile? file, int counter = 1, TimeSpan? subSecond = null)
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
                            var date = file.ExifTime + (subSecond ?? file.ExifSubSecond);
                            result = result.Replace(match.Value, DateOf(date, match), StringComparison.InvariantCultureIgnoreCase);
                        }
                        break;
                }
            }

            return EvaluateFileNamePattern(result, file?.FileInfo, counter);
        }

        // {counter:auto} as a fixed number of digits for a run over the given number of files: as many as the count has, e.g.
        // {counter:3} for 120 files, so the names sort by their numbers. Rename and Resize both number a whole run. In any
        // letter case, as the placeholders are found in any (e.g. {COUNTER:Auto}).
        public static string? WithCounterDigits(string? pattern, int fileCount)
        {
            return pattern?.Replace($"{{{COUNTER}:auto}}", $"{{{COUNTER}:" + fileCount.ToString().Length + "}", StringComparison.OrdinalIgnoreCase);
        }

        public static string CalculateFileName(ExifFile file, RenameConfig config, int counter = 1, TimeSpan? subSecond = null)
        {
            ArgumentNullException.ThrowIfNull(config);
            ArgumentNullException.ThrowIfNull(file);
            if (!file.Exists) throw new FileNotFoundException("File doesn't exist!", file.FullName);

            var newName = EvaluateFileNamePattern(WithFolderSeparator(config.FilenamePattern??"{name}", Path.DirectorySeparatorChar), file, counter, subSecond);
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

        // The pattern with both "/" and "\" between its placeholders as the given folder separator, the system's in a run, so a
        // pattern written on Windows (e.g. in a shared configurations file) moves the files the same on Linux, where a "\" would be
        // a character of the name. Not in the placeholders, where "\" is a date format's escape character; and a "\" of a name,
        // which Linux allows, stays a character, as dates can't give one.
        internal static string WithFolderSeparator(string pattern, char separator)
        {
            return Regex.Replace(pattern, @"\{[^}]*\}|[/\\]", match => match.Value.Length == 1 ? separator.ToString() : match.Value);
        }

        // The new name of a JPG made of the file (a resized photo, a RAW's JPG): the pattern's, with .JPG or .jpg, whatever the
        // file was (a .TIF, a .jpeg, a .CR3). Upper makes .JPG, lower .jpg; unchanged keeps the case of a JPG's extension (.JPG
        // and .JPEG make .JPG), while any other file gets .jpg, as the JPG is a new file with no extension of its own to keep.
        internal static string CalculateJpgFileName(ExifFile file, RenameConfig config, int counter = 1)
        {
            var extension = Path.GetExtension(file.Name);
            bool upper = config.ExtensionCase == CharacterCasing.upper
                || (config.ExtensionCase == CharacterCasing.unchanged && Raw.IsJpg(file.Name) && extension == extension.ToUpperInvariant());
            return Path.ChangeExtension(CalculateFileName(file, config, counter), upper ? ".JPG" : ".jpg");
        }

        // How the names of a file and its additional files start: the files of the same name with any extension (e.g.
        // IMG_0001.JPG and IMG_0001.CR3), in the same folder. Without the marker of an invalid photo, so a marked RAW
        // (IMG_0001_invalid.CR3) stays with its JPG, and a photo restored beside its marked copy with that.
        private static string SameNameStart(ExifFile file)
        {
            return Path.Combine(Path.GetDirectoryName(file.FullName)!, Path.GetFileNameWithoutExtension(Verify.WithoutInvalidMarker(file.Name)) + ".");
        }

        // The files of a listing by each start of their names up to a dot, by the names without the marker: a group is the
        // files under its start (see SameNameStart), e.g. IMG_0001.CR3 and IMG_0001.CR3.xmp under IMG_0001., found without
        // going through the whole list for each photo. Only the dots of the name count, not a folder's. Hash and error files
        // aren't of a group.
        internal static ILookup<string, ExifFile> GroupsByNameStart(List<ExifFile> files)
        {
            return files.Where(f => !Verify.IsHelperFile(f.Name)).SelectMany(f => NameStarts(f).Select(start => (start, file: f))).ToLookup(entry => entry.start, entry => entry.file, StringComparer.Ordinal);

            static IEnumerable<string> NameStarts(ExifFile file)
            {
                var name = Verify.WithoutInvalidMarker(file.Name);
                var path = Path.Combine(Path.GetDirectoryName(file.FullName)!, name);
                for (var dot = path.IndexOf('.', path.Length - name.Length); dot >= 0; dot = path.IndexOf('.', dot + 1))
                    yield return path[..(dot + 1)];
            }
        }

        // A file with its additional files, the ones of the same name in its folder, which take its number and move with it
        private static List<ExifFile> GroupOf(ILookup<string, ExifFile> filesByNameStart, ExifFile file, RenameConfig config)
        {
            if (!config.AdditionalFiles) return [file];
            var group = filesByNameStart[SameNameStart(file)].ToList();
            if (!group.Contains(file)) group.Add(file);
            return group;
        }

        // How many numbers a run gives, for {counter:auto}'s digits: one for a file with its additional files (a RAW and its JPG
        // take one), in the run's order, as CalculateNewLocation numbers them
        private static int NumbersOf(List<ExifFile> files, ILookup<string, ExifFile> filesByNameStart, RenameConfig config)
        {
            var numbered = new HashSet<ExifFile>();
            var numbers = 0;
            foreach (var file in files)
            {
                if (numbered.Contains(file)) continue;
                numbered.UnionWith(GroupOf(filesByNameStart, file, config));
                numbers++;
            }
            return numbers;
        }

        // The new location of a file, or with the additional files of its group, named after the group's oldest file. The file
        // or the group takes the counter's number whether it moves or already has its name (item 25): a rename run again on a
        // half-renamed folder gives each file the number it got the first time, so the renamed ones stay and the rest follow.
        // The files numbered so far in this run are skipped, as a group is numbered once, at its first file. The files that move
        // go into the run's plan with their targets, and the ones of a group that move with it into groups.
        private void CalculateNewLocation(ILookup<string, ExifFile> filesByNameStart, ExifFile file, RenameConfig config, ref int counter, HashSet<ExifFile> numbered, Dictionary<ExifFile, string> plan, Dictionary<ExifFile, List<ExifFile>> groups, int progressDone, int progressTotal)
        {
            ArgumentNullException.ThrowIfNull(config);
            ArgumentNullException.ThrowIfNull(file);
            if (numbered.Contains(file)) return;        // numbered with its group
            if (!File.Exists(file.FullName)) return;    //file.Exists wouldn't work here without Refresh()!

            if (config.AdditionalFiles) reporter.Verbose($"Look for additional files starting with: {SameNameStart(file)}");
            var group = GroupOf(filesByNameStart, file, config);

            // The files of a group are one shot, so the fraction of the second plays no part here: a JPG without one would count
            // as older than its RAW only because it's missing. A file alone isn't compared, as .NET would still read its date: a
            // pattern without one loads no EXIF beforehand, and on a NAS each is read one by one here.
            var oldestFile = group.Count == 1 ? group[0] : group.OrderBy(f => f.ExifTime).First();
            // The shot's fraction of the second, which a camera may write in one of its files only, as in the ordering
            TimeSpan? groupFraction = group.Count == 1 ? null : group.Max(f => f.ExifSubSecond);
            var newFullName = CalculateFileName(oldestFile, config, counter, groupFraction);
            var newName = Path.GetFileNameWithoutExtension(newFullName);
            var newDir = Path.GetDirectoryName(newFullName) ?? "";
            var moving = new List<ExifFile>();
            foreach (var member in group)
            {
                SetNewLocation(member, newDir, newName);
                numbered.Add(member);
            }
            moving.ForEach(member => groups[member] = moving);
            counter++;

            reporter.Progress(progressDone, progressTotal);
            return;

            void SetNewLocation(ExifFile file, string newDir, string newName)
            {
                var ext = file.Extension;
                if (config.ExtensionCase == CharacterCasing.lower)
                    ext = ext.ToLower();
                else if (config.ExtensionCase == CharacterCasing.upper)
                    ext = ext.ToUpper();

                // An invalid photo keeps its marker at the end of its new name, as only Verify takes it off, when the photo is
                // fine again; the pattern's name ({name}) is without it
                var destFile = newName + (Verify.IsMarkedInvalid(file.Name) ? Verify.InvalidMarker : "") + ext;
                var destPath = Path.Combine(newDir, destFile);

                // A name that differs only in the letter case is a move too (a case-only rename)
                if (string.Compare(file.FullName, destPath, false) != 0)
                {
                    reporter.Verbose($"New location for file {file.FullName} is {destPath}");
                    plan[file] = destPath;
                    moving.Add(file);
                }
                else
                    reporter.Verbose($"{file.FullName} matches the new name...");
            }
        }

        public void RenameFilesInFolder(DirectoryInfo folder, RenameConfig config, List<ExifFile>? allFiles = null, bool simulate = false, CancellationToken token = default)
        {
            ArgumentNullException.ThrowIfNull(config);
            ArgumentNullException.ThrowIfNull(folder);

            var filter = config.FileFilter;
            if (string.IsNullOrWhiteSpace(filter)) filter = "*.*";

            // With the pattern, quoted as it may hold spaces, so the output tells which configuration ran (e.g. the RAW move)
            reporter.Info(simulate ? $"Simulating the rename of {filter} files in {folder.FullName} to \"{config.FilenamePattern}\" (nothing is renamed)" : $"Renaming {filter} files in {folder.FullName} to \"{config.FilenamePattern}\"");

            _RenameFilesInFolder(folder, config, allFiles, simulate, token);
        }

        // A cancellation stops the rename between files: the files being moved are finished and no new ones start. The files
        // renamed so far keep their new names, and the message says how many there are. A simulation works out the names and
        // checks them as a rename does, and lists the files that would move instead of moving them.
        private void _RenameFilesInFolder(DirectoryInfo folder, RenameConfig config, List<ExifFile>? allFiles, bool simulate, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(config);
            config.Validate();
            ArgumentNullException.ThrowIfNull(folder);
            if (!folder.Exists) throw new DirectoryNotFoundException($"Folder doesn't exist! ({folder.FullName})");

            var stopwatch = Stopwatch.StartNew();
            int renamed = 0;
            var markedFilesLeft = false;   // files moved out of the way in phase 1 that have the mark until phase 2
            int failed = 0;
            string RelativePath(string path) => Path.GetRelativePath(folder.FullName, path);

            var filter = config.FileFilter;
            if (string.IsNullOrWhiteSpace(filter)) filter = "*.*";

            var dirFiles = Common.GetFilesWithOutput(reporter, folder, "*.*", config.Recursive, token);
            if (allFiles == null)
                allFiles = dirFiles;
            else
                allFiles.Merge(dirFiles);

            FinishUnfinishedRename();

            // FDR's own hash, error and marker files and the hidden ones aren't renamed by the pattern (the selection leaves them
            // out): a photo's own ones move with it (below)
            var files = Common.GetFilesWithOutput(reporter, allFiles, folder, filter, config.Recursive);
            int fileCount = files.Count;
            var filesByNameStart = GroupsByNameStart(allFiles);

            string Cancelled() => simulate ? "Rename simulation cancelled! Nothing was renamed." : $"Rename cancelled! {renamed} files were renamed so far." + (markedFilesLeft ? $" Files moved out of the way of others may still have {MovingMarker} in front of their names: run it again to finish." : "");

            int i = 0;
            // The EXIF dates the rename reads: to order the files for a counter, for {edate} in the names, and, with the
            // additional files, to name each group after its oldest file. They're all loaded here, 8 at a time: on a NAS one
            // takes about 50 ms, and the calculation below would read them one by one.
            if (config.NeedsOrdering() || config.HasExifDate() || config.AdditionalFiles)
            {
                var datedFiles = files;
                if (config.AdditionalFiles)
                    datedFiles = files.SelectMany(f => filesByNameStart[SameNameStart(f)]).Distinct().ToList();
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
                    // By the shooting time, on purpose and with no other choice: the file dates are copy or save times, or come
                    // from the same clock, and a clock that's off shifts them all the same, so they can't order better.
                    // Within a second by the fraction the camera wrote (a burst), then by the name. With the additional files, a file
                    // takes the largest fraction of its group, as a camera that records both may write it in one of them only (a
                    // JPG without one sorts with its RAW), so a burst of pairs is numbered in shooting order too.
                    // (Only the groups of the files selected are looked at: their EXIF is loaded above.)
                    var fractions = files.ToDictionary(f => f, f => f.ExifSubSecond);
                    if (config.AdditionalFiles)
                    {
                        var byNameStart = allFiles.Where(f => !Verify.IsHelperFile(f.Name)).ToLookup(f => SameNameStart(f), StringComparer.OrdinalIgnoreCase);
                        foreach (var file in files)
                        {
                            var groupFraction = byNameStart[SameNameStart(file)].Select(f => f.ExifSubSecond).DefaultIfEmpty(TimeSpan.Zero).Max();
                            if (groupFraction > fractions[file]) fractions[file] = groupFraction;
                        }
                    }
                    // A marked photo by its name without the marker, so it gets the number it would get unmarked
                    files = files.OrderBy(f => f.ExifTime).ThenBy(f => fractions[f]).ThenBy(f => Verify.WithoutInvalidMarker(WithoutMovingMarker(f.Name))).ToList();
                }
            }

            //Calculating new locations; when it's cancelled, the step doesn't end with a "Calculated" message
            // The plan of this run: each file that moves with its target, and the files of its group that move with it. It's
            // worked out fresh from the list (its EXIF dates are the slow part, kept from earlier actions) and stays with the
            // run, so nothing of it is left on the files for the next action of an import (item 27).
            var plan = new Dictionary<ExifFile, string>();
            var groups = new Dictionary<ExifFile, List<ExifFile>>();
            var numbered = new HashSet<ExifFile>();
            var calculationStep = reporter.Step($"Calculating new location for {fileCount} files...", () => $"Calculated new location for {fileCount} files.");
            {
                // {counter:auto} becomes a fixed number of digits for this run, as many as its numbers need. That goes into a
                // copy, so the configuration given here (maybe one that others use too) never changes, not even when the rename
                // stops with an error.
                var runConfig = config.Clone();
                runConfig.FilenamePattern = WithCounterDigits(config.FilenamePattern, NumbersOf(files, filesByNameStart, config));

                int counter = 1;
                reporter.Progress(0, fileCount);
                foreach (var file in files)
                {
                    if (token.IsCancellationRequested) throw new OperationCanceledException(Cancelled());
                    try
                    {
                        CalculateNewLocation(filesByNameStart, file, runConfig, ref counter, numbered, plan, groups, counter, fileCount);
                    }
                    catch (Exception ex)
                    {
                        var message = $"Failed to calculate the new name of {RelativePath(file.FullName)}: {ex.Message}";
                        if (config.StopOnError) throw new IOException(message, ex);
                        failed++;
                        reporter.Error(message);
                    }
                }
            }
            calculationStep.Dispose();
            var notCalculated = failed;

            // Files an interrupted run left with the mark in front of their names get their names now, as any other
            var caught = files.Count(f => f.Name.StartsWith(MovingMarker, StringComparison.Ordinal));
            if (caught > 0) reporter.Detail($"{caught} files were caught mid-rename by an earlier run (their names start with {MovingMarker}): they get their names now.");

            // The check before anything moves
            using (reporter.Step($"Checking {plan.Count} new names...", () => $"Checked the new names: {plan.Count} files to rename."))
                failed += CheckPlan(plan, groups, config.StopOnError, RelativePath, simulate);

            if (simulate)
            {
                // In the order of the new names, whatever their folder, so a JPG is next to its RAW in the RAW folder, or shows
                // why it isn't; the files that keep their names are only counted
                if (plan.Count > 0)
                    reporter.NameChanges(plan.Select(move => new NameChange(RelativePath(move.Key.FullName), RelativePath(move.Value)))
                        .OrderBy(change => Path.GetFileName(change.To), NumbersByValue).ThenBy(change => Path.GetDirectoryName(change.To) ?? "", NumbersByValue).ToList());
                var kept = numbered.Count + notCalculated - plan.Count;
                if (failed > 0)
                    reporter.Error($"Rename simulation of {fileCount} files in {folder.FullName} finished with {failed} errors: {plan.Count} files would be renamed, {kept} keep their names.", stopwatch.Elapsed);
                else
                    reporter.Success($"Rename simulation of {fileCount} files in {folder.FullName} finished: {plan.Count} files would be renamed, {kept} keep their names.", stopwatch.Elapsed);
                return;
            }

            Execute(plan, null, config.StopOnError);

            // A file left with its old name (or a hash or error file left behind) is an error, without StopOnError too, so the run
            // ends with its own exit code and a script learns that the folder isn't fully renamed
            if (failed > 0)
                reporter.Error($"Renaming of {fileCount} files in {folder.FullName} folder resulted in {failed} errors: {renamed} files were renamed.", stopwatch.Elapsed);
            else
                reporter.Success($"Renaming of {fileCount} files in {folder.FullName} folder succeeded: {renamed} files were renamed.", stopwatch.Elapsed);
            return;

            // A rename of this folder that didn't finish left its plan file (see RenamePlanFile): it's finished first, as it was
            // planned, whatever this run's configuration. Each file is looked for where the plan moves it out of the way to, where
            // it was, and where it goes, and told apart from a file that may have taken one of those places since by its size and
            // date: one found at its new location is done, one found nowhere (deleted or changed since) is left out with a warning.
            // What can't be finished (a clash, a move that fails) stops the run before it renames anything, with or without
            // StopOnError, as a fresh plan would give the files left behind other names than their groups got. The plan file
            // stays then for the next run, unless it's deleted to give the rest of that rename up.
            void FinishUnfinishedRename()
            {
                var listed = ByPath(allFiles!);
                if (!listed.ContainsKey(RenamePlanFile.PathIn(folder))) return;
                // What finishing it leaves can't be foreseen, and a simulation neither reads nor deletes the plan
                if (simulate)
                    throw new IOException($"An earlier rename of this folder didn't finish ({RenamePlanFile.FileName} is there): a rename would finish it first, so what follows can't be simulated. Run the rename to finish it, or delete {RenamePlanFile.FileName} in the folder to give it up, then simulate again.");

                List<RenamePlanFile.PlannedMove> moves;
                try
                {
                    moves = RenamePlanFile.Read(folder);
                }
                catch (InvalidDataException ex)
                {
                    reporter.Warning($"The plan file {RenamePlanFile.FileName} of an earlier rename can't be read, so it's deleted: it was cut short while it was written, before anything moved. ({ex.Message})");
                    DeletePlanFile();
                    return;
                }

                reporter.Info($"Finishing the rename an earlier run left unfinished, {moves.Count} files in its plan...");
                var plan = new Dictionary<ExifFile, string>();
                var marks = new Dictionary<ExifFile, string>();
                foreach (var move in moves)
                {
                    var from = FullPath(move.From);
                    var via = move.Via == null ? null : FullPath(move.Via);
                    var to = FullPath(move.To);
                    var file = new[] { via, from, to }.Where(place => place != null).Select(place => FileAt(place!))
                        .FirstOrDefault(found => found != null && found.FileInfo.Length == move.Length && found.LastWriteTimeUtc == move.LastWriteTimeUtc);
                    if (file == null)
                        reporter.Warning($"{move.From} isn't where the unfinished rename left it (deleted or changed since?), so it's left out.");
                    else if (!string.Equals(file.FullName, to, StringComparison.Ordinal))
                    {
                        plan[file] = to;
                        if (via != null) marks[file] = via;
                    }
                }

                var renamedBefore = renamed;
                try
                {
                    CheckPlan(plan, new Dictionary<ExifFile, List<ExifFile>>(), true, RelativePath, false);
                    var moveFailures = Execute(plan, marks, false);
                    if (moveFailures > 0) throw new IOException($"{moveFailures} files couldn't be moved (see above)");
                }
                catch (IOException ex)
                {
                    throw new IOException($"The rename an earlier run left unfinished can't be finished: {ex.Message.TrimEnd('.', '!')}. Clear the way and run it again, or delete {RenamePlanFile.FileName} in the folder to give it up; until then nothing else is renamed there.", ex);
                }
                reporter.Info($"Finished the rename an earlier run left unfinished: {renamed - renamedBefore} files got the names it planned.");

                string FullPath(string relativePath) => Path.GetFullPath(Path.Combine(folder.FullName, relativePath));

                // From the listing, so it costs no request to the disk; a place out of the folder's listing (another folder) is
                // looked up
                ExifFile? FileAt(string path) => listed.TryGetValue(path, out var found) ? found : File.Exists(path) ? new ExifFile(new FileInfo(path)) : null;
            }

            void DeletePlanFile()
            {
                var path = RenamePlanFile.PathIn(folder);
                try
                {
                    File.Delete(path);
                    allFiles!.RemoveAll(f => string.Equals(f.FullName, path, StringComparison.OrdinalIgnoreCase));
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    reporter.Warning($"The plan file {RenamePlanFile.FileName} couldn't be deleted ({ex.Message}): the next rename of the folder deletes it.");
                }
            }

            // Moves the files of a plan that passed its check, in two phases, each fully in parallel (8 at a time) with a wait
            // between them, as moves can't be assumed to happen in order. Phase 1, the user's two-pass trick built in: each file in
            // the way of another (its location is another file's target) first gets the mark in front of its name, in place, so in
            // phase 2 every target is free and each file moves to it. Only the files in the way are renamed twice (about 13 ms more
            // each on the NAS). A target that is its file's own location in another letter case is a case-only rename, in nobody's
            // way. A new plan goes into the plan file before anything moves, with the marked names; when finishing a plan file,
            // its marked names come in marks. The plan file is deleted once every file has moved, so a run that doesn't get that
            // far leaves it for the next run to finish. When it's stopped, the step doesn't end with a "Renamed" message. Returns
            // how many files couldn't be moved.
            int Execute(Dictionary<ExifFile, string> plan, Dictionary<ExifFile, string>? marks, bool stopOnError)
            {
                var finishing = marks != null;
                if (finishing && plan.Count == 0)
                {
                    DeletePlanFile();
                    return 0;
                }

                // Each moved file's own hash and error files follow it. They're looked up in the listing, so a file without them
                // costs no request to the disk, and they're moved in the list too, so the next action of an import finds them.
                var listed = ByPath(allFiles!);
                var targets = new HashSet<string>(plan.Values, StringComparer.OrdinalIgnoreCase);
                var inTheWay = plan.Keys.Where(f => targets.Contains(f.FullName) && !string.Equals(plan[f], f.FullName, StringComparison.OrdinalIgnoreCase)).ToList();
                // Where each file in the way goes first: the plan file's place for it when finishing (free, as the file isn't
                // there), else its name with the mark in front, with one more mark while the listing has that name
                var marked = inTheWay.ToDictionary(file => file, file => marks != null && marks.TryGetValue(file, out var mark) ? mark : MarkedLocation(file));
                if (!finishing && plan.Count > 0)
                {
                    reporter.Verbose($"Writing the plan to {RenamePlanFile.PathIn(folder)}");
                    RenamePlanFile.Write(folder, plan.Select(move => new RenamePlanFile.PlannedMove(RelativePath(move.Key.FullName),
                        marked.TryGetValue(move.Key, out var mark) ? RelativePath(mark) : null, RelativePath(move.Value), move.Key.FileInfo.Length, move.Key.LastWriteTimeUtc)));
                }

                //Folder creation
                using (reporter.Step("Creating destination folder(s)...", () => "Created destination folder(s)."))
                {
                    plan.Values.Select(t => Path.GetDirectoryName(t)).Distinct(StringComparer.OrdinalIgnoreCase).ToList().ForEach(d =>
                    {
                        if (!Directory.Exists(d))
                        {
                            reporter.Verbose($"Creating folder {d}");
                            Directory.CreateDirectory(d!);
                        }
                    });
                }

                var moveCount = inTheWay.Count + plan.Count;
                var moved = 0;
                var moveFailures = 0;
                var progress = 0;
                var renameStep = reporter.Step($"Renaming {plan.Count} files...", () => $"Renamed {moved} files.", MessageType.Status);
                reporter.Progress(0, moveCount);

                Common.ParallelForEach(inTheWay, 8, token, _ => Cancelled(), file =>
                {
                    var oldLocation = file.FullName;
                    if (Move(file, marked[file], "out of the way to"))
                    {
                        markedFilesLeft = true;
                        MoveHelpers(oldLocation, marked[file]);
                    }
                    else
                        lock (plan) plan.Remove(file);      // it stays, so the file that was to take its place fails in phase 2
                    reporter.Progress(Interlocked.Increment(ref progress), moveCount);
                });

                listed = ByPath(allFiles!);                 // the hash and error files moved in phase 1 have their marked names now
                Common.ParallelForEach(plan.ToList(), 8, token, _ => Cancelled(), move =>
                {
                    var oldLocation = move.Key.FullName;
                    if (Move(move.Key, move.Value, "to"))
                    {
                        Interlocked.Increment(ref moved);
                        Interlocked.Increment(ref renamed);
                        MoveHelpers(oldLocation, move.Value);
                    }
                    reporter.Progress(Interlocked.Increment(ref progress), moveCount);
                });
                renameStep.Dispose();

                // A hash or error file left behind doesn't keep it: its photo has its new name
                if (moveFailures == 0 && (finishing || plan.Count > 0)) DeletePlanFile();
                return moveFailures;

                string MarkedLocation(ExifFile file)
                {
                    var location = Path.Combine(file.DirectoryName ?? "", MovingMarker + file.Name);
                    while (listed.ContainsKey(location)) location = Path.Combine(file.DirectoryName ?? "", MovingMarker + Path.GetFileName(location));
                    return location;
                }

                // Moves a file: when it fails, an error, or with StopOnError the run stops with it
                bool Move(ExifFile file, string location, string how)
                {
                    var oldLocation = file.FullName;
                    try
                    {
                        reporter.Verbose($"Moving file {oldLocation} {how} {location}");
                        file.MoveTo(location);
                        return true;
                    }
                    catch (Exception ex)
                    {
                        var message = $"Failed to rename {RelativePath(oldLocation)} to {RelativePath(location)}: {ex.Message}";
                        if (stopOnError) throw new IOException(message, ex);
                        Interlocked.Increment(ref failed);
                        Interlocked.Increment(ref moveFailures);
                        reporter.Error(message);
                        return false;
                    }
                }

                // A moved file's hash and error files follow it. Nothing is overwritten: one that can't follow (e.g. an old one
                // already has the new name) stays where it is, with an error.
                void MoveHelpers(string oldLocation, string newLocation)
                {
                    MoveAlong(Verify.GetMd5FileName(new FileInfo(oldLocation)), Verify.GetMd5FileName(new FileInfo(newLocation)));
                    MoveAlong(Verify.GetErrorFileName(new FileInfo(oldLocation)), Verify.GetErrorFileName(new FileInfo(newLocation)));

                    void MoveAlong(string helperLocation, string newHelperLocation)
                    {
                        if (!listed.TryGetValue(helperLocation, out var helper)) return;
                        try
                        {
                            reporter.Verbose($"Moving file {helperLocation} to {newHelperLocation}");
                            helper.MoveTo(newHelperLocation);
                        }
                        catch (Exception ex)
                        {
                            var message = $"Failed to move {RelativePath(helperLocation)} along with {RelativePath(oldLocation)} to {RelativePath(newHelperLocation)}: {ex.Message}";
                            if (stopOnError) throw new IOException(message, ex);
                            Interlocked.Increment(ref failed);
                            reporter.Error(message);
                        }
                    }
                }
            }
        }

        // The files of a listing by their path, ignoring the letter case, so a photo's hash and error files are found without a
        // request to the disk
        private static Dictionary<string, ExifFile> ByPath(List<ExifFile> files)
        {
            return files.GroupBy(f => f.FullName, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        }

        // The check of a run's plan before anything moves, ignoring the letter case (the safe side, as FDR runs on Windows): the
        // targets must be unique among themselves, and none may be the location of a file that stays (one outside the filter,
        // one that keeps its name, a hash or error file left behind), while the files that move away free theirs. The target
        // folders are listed from the disk, as the files loaded may not be all that are there (a filter like FDR*.CR2 misses
        // files the pattern can still hit). With StopOnError a clash stops the run here, before anything has moved; without it,
        // the files of a clash keep their names with their whole group, with an error each, and then the files whose targets
        // they hold may clash too, until no clash is left. A target that is its file's own location in another letter case is
        // a case-only rename, not a clash. Returns how many files were left out of the plan.
        // Names as a folder shows them: a run of digits by its value, so _9 comes before _10, the rest in any letter case
        private static readonly Comparer<string> NumbersByValue = Comparer<string>.Create(CompareWithNumbersByValue);

        private static int CompareWithNumbersByValue(string? x, string? y)
        {
            if (x == null || y == null) return string.CompareOrdinal(x, y);
            int i = 0, j = 0;
            while (i < x.Length && j < y.Length)
            {
                if (char.IsAsciiDigit(x[i]) && char.IsAsciiDigit(y[j]))
                {
                    var startX = i;
                    var startY = j;
                    while (i < x.Length && char.IsAsciiDigit(x[i])) i++;
                    while (j < y.Length && char.IsAsciiDigit(y[j])) j++;
                    var numberX = x[startX..i].TrimStart('0');
                    var numberY = y[startY..j].TrimStart('0');
                    var byValue = numberX.Length != numberY.Length ? numberX.Length.CompareTo(numberY.Length) : string.CompareOrdinal(numberX, numberY);
                    if (byValue != 0) return byValue;
                }
                else
                {
                    var byLetter = char.ToUpperInvariant(x[i]).CompareTo(char.ToUpperInvariant(y[j]));
                    if (byLetter != 0) return byLetter;
                    i++;
                    j++;
                }
            }
            var byRest = (x.Length - i).CompareTo(y.Length - j);
            return byRest != 0 ? byRest : string.CompareOrdinal(x, y);
        }

        private int CheckPlan(Dictionary<ExifFile, string> plan, Dictionary<ExifFile, List<ExifFile>> groups, bool stopOnError, Func<string, string> relativePath, bool simulate)
        {
            var onDisk = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var everyFile = new EnumerationOptions() { AttributesToSkip = 0 };
            foreach (var targetFolder in plan.Values.Select(t => Path.GetDirectoryName(t) ?? "").Distinct(StringComparer.OrdinalIgnoreCase))
                if (Directory.Exists(targetFolder))
                    onDisk.UnionWith(Directory.EnumerateFiles(targetFolder, "*", everyFile));

            var leftOut = 0;
            while (true)
            {
                var movingAway = new HashSet<string>(plan.Keys.Select(f => f.FullName), StringComparer.OrdinalIgnoreCase);
                var clashes = new Dictionary<ExifFile, string>();
                foreach (var sameTarget in plan.GroupBy(p => p.Value, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                    foreach (var move in sameTarget)
                        clashes[move.Key] = $"{sameTarget.Count()} files would get that name";
                foreach (var (file, target) in plan)
                    if (!clashes.ContainsKey(file) && onDisk.Contains(target) && !movingAway.Contains(target))
                        clashes[file] = "a file that isn't renamed has that name";
                if (clashes.Count == 0) return leftOut;

                foreach (var (file, reason) in clashes)
                {
                    if (!plan.TryGetValue(file, out var target)) continue;      // left out with its group already
                    var message = $"{(simulate ? "Would fail" : "Failed")} to rename {relativePath(file.FullName)} to {relativePath(target)}: {reason}";
                    if (stopOnError) throw new IOException(message);
                    reporter.Error(message);
                    foreach (var member in groups.TryGetValue(file, out var group) ? group : new List<ExifFile>() { file })
                        if (plan.Remove(member))
                        {
                            leftOut++;
                            if (member != file) reporter.Error($"{relativePath(member.FullName)} {(simulate ? "would keep" : "keeps")} its name too, with {relativePath(file.FullName)} of its group");
                        }
                }
            }
        }
    }
}
