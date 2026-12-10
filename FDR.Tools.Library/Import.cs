using System;
using System.IO;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace FDR.Tools.Library
{
    // The import reports and asks through the IReporter it gets, and runs the actions with the ActionRunner it gets.
    // The helpers for folders and markers and the help texts are static.
    public sealed class Import
    {
        private readonly IReporter reporter;
        private readonly ActionRunner actionRunner;

        public Import(IReporter reporter, ActionRunner actionRunner)
        {
            ArgumentNullException.ThrowIfNull(reporter);
            ArgumentNullException.ThrowIfNull(actionRunner);
            this.reporter = reporter;
            this.actionRunner = actionRunner;
        }

        public static void ShowImportHelp(IReporter reporter)
        {
            CommandHelp.Show(reporter, Operation.Import);
            reporter.Info("");
            reporter.Info($"The settings of an import configuration, in the {nameof(AppConfig.ImportConfigs)} section of the configurations file:");
            Common.ShowAttributeHelp(reporter, SettingHelp.DescriptionsOf<ImportConfig>(SettingHelpForm.ConfigurationsFile));
        }

        internal class SourceInfo
        {
            public DirectoryInfo? DirectoryInfo { get; set; }
            public string? Path { get; set; }
            public int SumFileCount { get; set; }
            public int IgnoredFileCount { get; set; }
            public int ImportFileCount { get; set; }
            public string? ConfigName { get { return ImportConfig?.Name; } }
            public ImportConfig? ImportConfig { get; set; }
        }

        // Finds the cards on the drives for the wizard (a test gives its own)
        internal Func<List<DirectoryInfo>> SourceDetector { get; init; } = DetectSources;

        // Reads a card's file whole (a test watches or fails it)
        internal Func<string, byte[]> ReadCardFile { get; init; } = File.ReadAllBytes;

        // How many bytes the card is read ahead of the copy at most, the file being written included (see ReadAhead; a test makes
        // it small): about 8 CR3s
        internal long ReadAheadLength { get; init; } = 512L * 1024 * 1024;

        public static List<DirectoryInfo> DetectSources()
        {
            var result = new List<DirectoryInfo>();
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (drive.IsReady)
                {
                    var dir = drive.RootDirectory.GetDirectories("DCIM", SearchOption.TopDirectoryOnly).FirstOrDefault();
                    if (dir != null) result.Add(dir);
                }
            }
            return result;
        }

        internal static string GetVolumeLabel(string path)
        {
            if (Path.IsPathRooted(path))
            {
                var root = Path.GetPathRoot(path);
                foreach (var drive in DriveInfo.GetDrives())
                {
                    if (drive.RootDirectory.FullName == root)
                        return drive.VolumeLabel;
                }
            }
            return "<unknown>";
        }

        internal static string GetRelativeDestFolder(FolderStructure destStruct, DateTime date, string dateFormat)
        {
            var sep = Path.DirectorySeparatorChar;
            var dateString = date.ToString(dateFormat);
            switch (destStruct)
            {
                case FolderStructure.date: return $"{dateString}";
                case FolderStructure.year_date: return $"{date:yyyy}{sep}{dateString}";
                case FolderStructure.year_month_date: return $"{date:yyyy}{sep}{date:MM}{sep}{dateString}";
                case FolderStructure.year_month_day: return $"{date:yyyy}{sep}{date:MM}{sep}{date:dd}";
                case FolderStructure.year_month: return $"{date:yyyy}{sep}{date:MM}";
                default:
                    throw new NotImplementedException($"Unhandled destination structure: {destStruct}");
            }
        }

        internal static string GetAbsoluteDestFolder(string destRoot, FolderStructure destStruct, DateTime date, string dateFormat)
        {
            return Path.Combine(destRoot, GetRelativeDestFolder(destStruct, date, dateFormat));
        }

        // A hidden file next to a destination folder (not in it, so the actions don't touch it), while an import into the folder is running.
        // If it's still there, that import didn't finish.
        internal static string GetImportMarker(string destFolder)
        {
            return Path.Combine(Path.GetDirectoryName(destFolder) ?? "", "." + Path.GetFileName(destFolder) + ".importing");
        }

        // A copy's name: the card folder's name in front of the file's (e.g. 100CANON_IMG_0001.CR3), which keeps several card
        // folders' files apart and in order when a camera's counter wraps into a new folder; from the second card on, whose
        // names are taken, the card's number in front of that (card2_100CANON_IMG_0001.CR3)
        internal static string CopyName(ExifFile file, int card = 1)
        {
            return (card > 1 ? $"card{card}_" : "") + file.FileInfo?.Directory?.Name + "_" + file.Name;
        }

        internal void ImportFile(string destRoot, ExifFile file, FolderStructure destStruct, string dateFormat)
        {
            //TODO: configurable dest folder structure date source
            CopyFile(file, Path.Combine(GetAbsoluteDestFolder(destRoot, destStruct, file.ExifTime, dateFormat), CopyName(file)), false, false, null);
        }

        // Copies a file of the card, reading it once, with its dates and marks (see ExifFile.WriteAndSwitchTo), and gives the JPG
        // it made of it with convert, or null. Its bytes are the ones read ahead (see ReadAhead), or null for a file to stream.
        // With hash, a file Hash takes gets its hash file next to the copy, which the actions' renames take along, and nothing is
        // read back from the destination: one FDR checks is read whole (a CR3 is about 60 MB), checked and hashed, and written
        // from those bytes, so the hash is of the card's bytes, and a copy that came out different is found by Verify; one FDR
        // can't check (a video) is hashed unchecked, as Hash hashes one (see Verify.HashNewFile), from its bytes, or as it streams
        // to the copy when it's larger than the read ahead. A RAW to convert is read whole too, with or without hash, and its JPG
        // made of those bytes (see ConvertCopy).
        private ExifFile? CopyFile(ExifFile file, string dest, bool hash, bool convert, byte[]? bytes)
        {
            var destfolder = Path.GetDirectoryName(dest)!;
            if (!Directory.Exists(destfolder)) Directory.CreateDirectory(destfolder);

            reporter.Verbose($"Copying {file.FullName} to {dest}");
            var hashed = hash && Verify.HashTakesFileNamed(file.Name);
            var checkedWhole = Verify.IsReadWholeToCheck(file.FileInfo);
            if (bytes == null && (hashed || convert) && checkedWhole) bytes = ReadCardFile(file.FullName);
            if (bytes != null)
            {
                file.WriteAndSwitchTo(dest, bytes);
                if (hashed && checkedWhole) new Verify(reporter).WriteHashFileOfNewPhoto(dest, bytes, file.LastWriteTimeUtc);
                else if (hashed) new Verify(reporter).WriteHashFileOfNewPhoto(dest, HashFile.Compute(bytes), file.LastWriteTimeUtc);
                if (convert && checkedWhole) return ConvertCopy(file, bytes, hash);
            }
            else if (hashed)
            {
                using var hasher = new HashFile.ChunkHasher();
                file.CopyAndSwitchTo(dest, hasher);
                new Verify(reporter).WriteHashFileOfNewPhoto(dest, hasher.Finish(), file.LastWriteTimeUtc);
            }
            else
                file.CopyAndSwitchTo(dest);

            if (convert) reporter.Warning($"{file.Name} is too large to convert as it's copied, so it got no JPG: Convert can make it");
            return null;
        }

        // The JPG of a RAW just copied, from its bytes in memory (see Conversion.ConvertRawInMemory): next to the copy, with its
        // name and .JPG in the letter case of the RAW's extension, as a camera writes a RAW and its JPG, so the actions' renames
        // give both one name and the RAW move leaves the JPG; with hash its hash file too. It keeps the RAW's shooting time, so
        // the actions don't read its EXIF again. A RAW that can't be converted is a warning, as its copy is whole, and Convert
        // can try it again.
        private ExifFile? ConvertCopy(ExifFile copy, byte[] raw, bool hash)
        {
            var jpg = Path.ChangeExtension(copy.FullName, copy.Extension == copy.Extension.ToUpperInvariant() ? ".JPG" : ".jpg");
            try
            {
                new Conversion(reporter).ConvertRawInMemory(raw, copy.Name, copy.LastWriteTimeUtc, jpg, hash);
                return new ExifFile(new FileInfo(jpg), copy.ExifTime, copy.ExifSubSecond);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                reporter.Warning($"{copy.Name} got no JPG: {ex.Message}");
                return null;
            }
        }

        // The files of a day that aren't in its folders yet. A photo is there when a file in the day's folders (any folder
        // whose name starts with the day's, as one renamed with a subject) or their subfolders has the same size and the same
        // shooting time to the fraction of a second, whatever its name: the actions rename the photos and move the RAWs, and an
        // in-camera backup card holds photos of the main card. Only the files whose size matches have their EXIF read, 8 at a
        // time, and only those whose time matches too their start (see SameStart): in practice the photos already there. The
        // files the run knows already (its copies, and those a waiting import kept) aren't read again. A photo two folders of
        // the source hold is copied once. Also gives the names of the files in the day's own folder, which the copies mustn't
        // take.
        private static List<ExifFile> WithoutImported(string destFolder, List<ExifFile> dayFiles, HashSet<string> namesInFolder, IReadOnlyDictionary<string, ExifFile> known, CancellationToken token)
        {
            var there = new List<ExifFile>();
            var rootFolder = Path.GetDirectoryName(destFolder);
            if (rootFolder != null && Directory.Exists(rootFolder))
            {
                var sizes = dayFiles.Select(f => f.FileInfo.Length).ToHashSet();
                foreach (var folder in Directory.GetDirectories(rootFolder, Path.GetFileName(destFolder) + "*"))
                {
                    bool ownFolder = string.Equals(folder, destFolder, StringComparison.OrdinalIgnoreCase);
                    foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories))
                    {
                        if (ownFolder && file.DirectoryName == folder) namesInFolder.Add(file.Name);
                        if (sizes.Contains(file.Length) && !Verify.IsHelperFile(file.Name)) there.Add(known.TryGetValue(file.FullName, out var knownFile) ? knownFile : new ExifFile(file));
                    }
                }
                Parallel.ForEach(there, new ParallelOptions() { MaxDegreeOfParallelism = 8, CancellationToken = token }, file => _ = file.ExifTime);
            }

            static (long, DateTime, TimeSpan) PhotoOf(ExifFile file) => (file.FileInfo.Length, file.ExifTime, file.ExifSubSecond);
            var thereByPhoto = there.ToLookup(PhotoOf);
            var alreadyThere = new ConcurrentDictionary<ExifFile, bool>();
            Parallel.ForEach(dayFiles.Where(f => thereByPhoto.Contains(PhotoOf(f))), new ParallelOptions() { MaxDegreeOfParallelism = 8, CancellationToken = token }, file =>
            {
                if (thereByPhoto[PhotoOf(file)].Any(other => SameStart(file.FullName, other.FullName))) alreadyThere[file] = true;
            });

            var copies = new List<ExifFile>();
            foreach (var file in dayFiles.OrderBy(f => f.ExifTime).ThenBy(f => f.ExifSubSecond).ThenBy(f => f.FullName, StringComparer.Ordinal))
                if (!alreadyThere.ContainsKey(file) && !copies.Any(copy => PhotoOf(copy) == PhotoOf(file) && SameStart(copy.FullName, file.FullName)))
                    copies.Add(file);
            return copies;
        }

        // Whether two files of the same size start with the same bytes, the first 64 KB, which hold a photo's EXIF and the start
        // of its preview. The size and the shooting time alone can't tell two files apart that have no shooting time of their
        // own, only their file dates, e.g. a camera's catalog files, which have the same size.
        private const int CompareLength = 64 * 1024;
        private static bool SameStart(string path, string otherPath)
        {
            using var handle = File.OpenHandle(path);
            using var otherHandle = File.OpenHandle(otherPath);
            var length = (int)Math.Min(CompareLength, RandomAccess.GetLength(handle));
            var start = new byte[length];
            var otherStart = new byte[length];
            return ReadStart(handle, start) == length && ReadStart(otherHandle, otherStart) == length && start.AsSpan().SequenceEqual(otherStart);

            static int ReadStart(SafeFileHandle handle, byte[] buffer)
            {
                int done = 0, read;
                while (done < buffer.Length && (read = RandomAccess.Read(handle, buffer.AsSpan(done), done)) > 0) done += read;
                return done;
            }
        }

        // Each copy's place: its day's folder and its name (see CopyName). Where names are taken in a day's folder, by earlier
        // imports or by the source's other files, the card gets the next free number, all its files alike, so a RAW and its
        // JPG keep one name. A source whose own files would get the same names is several cards copied into one folder, each
        // into a subfolder of its own: each of its subfolders is a card then. Same names within one card stop the import here,
        // before anything is copied.
        private Dictionary<ExifFile, string> Destinations(DirectoryInfo source, ImportConfig config, List<ExifFile> copies, Dictionary<string, HashSet<string>> takenNames)
        {
            string FolderOf(ExifFile file) => GetAbsoluteDestFolder(config.DestRoot!, config.DestStructure, file.ExifTime, config.DateFormat);
            string PlaceOf(ExifFile file, int card) => Path.Combine(FolderOf(file), CopyName(file, card));
            bool IsTaken(ExifFile file, int card) => takenNames.TryGetValue(FolderOf(file), out var names) && names.Contains(CopyName(file, card));
            string CardFolderOf(ExifFile file)
            {
                var first = Path.GetRelativePath(source.FullName, file.DirectoryName ?? source.FullName).Split(Path.DirectorySeparatorChar)[0];
                return first == "." ? "" : first;
            }

            bool severalCards = copies.GroupBy(f => PlaceOf(f, 1), StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1);
            var cards = severalCards
                ? copies.GroupBy(CardFolderOf).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => (Folder: Path.Combine(source.FullName, g.Key), Files: g.ToList())).ToList()
                : [(Folder: source.FullName, Files: copies)];

            var destinations = new Dictionary<ExifFile, string>();
            foreach (var (folder, files) in cards)
            {
                var sameName = files.GroupBy(f => PlaceOf(f, 1), StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
                if (sameName != null)
                    throw new IOException($"Several files from {folder} would get the same name ({Path.GetFileName(sameName.Key)})! Nothing was copied: import the folders holding them one by one.");

                int card = 1;
                while (files.Any(f => IsTaken(f, card))) card++;
                if (card > 1)
                    reporter.Warning($"The names of the files from {folder} are already taken (e.g. {CopyName(files.First(f => IsTaken(f, 1)))}): they get \"card{card}_\" in front of their names");

                foreach (var file in files)
                {
                    destinations[file] = PlaceOf(file, card);
                    if (!takenNames.TryGetValue(FolderOf(file), out var names)) takenNames[FolderOf(file)] = names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    names.Add(CopyName(file, card));
                }
            }
            return destinations;
        }

        // What the cards of one run have copied: the days' folders by date, which keep their markers until the actions have run
        // on them after the last card, and the copies, which the actions get with their EXIF loaded already. For the wizard also
        // what a waiting import keeps (see WaitingImportFile): when it was started, which tells it from the others, the
        // configuration's name, the number of cards, and the root it waits in, whose file it leaves once the actions have run.
        private sealed class ImportRun
        {
            public SortedDictionary<DateTime, string> Folders { get; } = [];
            public List<ExifFile> Copies { get; } = [];
            public int Unfinished { get; set; }
            public DateTimeOffset Started { get; set; } = DateTimeOffset.Now;
            public string? ConfigKey { get; set; }
            public int Cards { get; set; }
            public string? WaitingRoot { get; set; }
        }

        // One card, with the configuration's actions run on its days (the ActionRunner runs them with the configurations they name)
        public void ImportFiles(DirectoryInfo source, ImportConfig config, bool force, CancellationToken token)
        {
            var run = new ImportRun();
            CopyCard(source, config, force, run, token);
            RunActions(config, run, token);
        }

        // Copies a card into the run: a day the run has copied into already takes its photos without -force
        private void CopyCard(DirectoryInfo source, ImportConfig config, bool force, ImportRun run, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(config);
            actionRunner.Validate(config);      // with the configurations the actions name, before anything is copied
            ArgumentNullException.ThrowIfNull(source);
            if (!source.Exists) throw new DirectoryNotFoundException($"Source folder doesn't exist! ({source.FullName})");
            if (string.IsNullOrWhiteSpace(config.DestRoot)) throw new ArgumentNullException(nameof(config.DestRoot));
            if (!Directory.Exists(config.DestRoot)) throw new DirectoryNotFoundException($"Destination root folder doesn't exist! ({config.DestRoot})");

            var folderNames = new List<string>();

            var files = Common.GetFilesWithOutput(reporter, source, config, token);
            var fileCount = files.Count;
            int i = 0;

            //TODO: configurable dest folder structure date source
            //TODO: exif loading only if necessary, i.e. date source is edate

            // The EXIF dates, 8 files at a time, each counted once it's loaded, so the progress reaches every file
            using (reporter.Step($"Loading EXIF date of {fileCount} files...", () => $"Loaded EXIF date of {fileCount} files."))
            {
                i = 0;
                reporter.Progress(0, fileCount);
                ParallelOptions parallelOptions = new() { MaxDegreeOfParallelism = 8 };
                Parallel.ForEach(files, parallelOptions, file =>
                {
                    _ = file.ExifTime;
                    reporter.Progress(Interlocked.Increment(ref i), fileCount);
                });
            }

            //TODO: monthly breaking (actions are run daily, renaming the files multiple times and collide)
            // What's copied where is worked out for every day before anything is copied: the photos already there are left out,
            // and the copies' names checked (see WithoutImported and Destinations)
            var known = new Dictionary<string, ExifFile>(StringComparer.OrdinalIgnoreCase);
            foreach (var copy in run.Copies) known[copy.FullName] = copy;
            var copies = new List<ExifFile>();
            var takenNames = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            var dates = files.Select(f => f.ExifTime.Date).Distinct().OrderBy(d => d).ToList();
            foreach (var date in dates)
            {
                var dayFiles = files.Where(f => f.ExifTime.Date == date).ToList();
                var count = dayFiles.Count;

                var destFolder = GetAbsoluteDestFolder(config.DestRoot, config.DestStructure, date, config.DateFormat);
                var rootFolder = Path.GetDirectoryName(destFolder);
                var folderName = Path.GetFileName(destFolder);

                if (!force && !run.Folders.ContainsValue(destFolder) && Directory.Exists(rootFolder))
                {
                    var childFolders = Directory.GetDirectories(rootFolder, folderName + "*");
                    if (childFolders.Length > 0)
                    {
                        if (File.Exists(GetImportMarker(destFolder)))
                        {
                            reporter.Error($"{date:yyyy-MM-dd}: The previous import into {destFolder} didn't finish! Delete the folder and import again. Ignoring {count} files.");
                            run.Unfinished++;
                        }
                        else
                        {
                            var destFiles = Directory.GetFiles(childFolders[0], "*");
                            reporter.Warning($"{date:yyyy-MM-dd}: Destination exists ({destFiles.Length} files in {childFolders[0]}), ignoring {count} files");
                        }
                        continue;
                    }
                }

                var namesInFolder = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var dayCopies = WithoutImported(destFolder, dayFiles, namesInFolder, known, token);
                takenNames[destFolder] = namesInFolder;
                copies.AddRange(dayCopies);
                var skipped = count - dayCopies.Count;
                reporter.Info($"{date:yyyy-MM-dd}: Importing {dayCopies.Count} files to {destFolder}" + (skipped > 0 ? $", skipping {skipped} files imported already" : ""));
                // A day whose photos are all there still gets the actions, e.g. after fixing a configuration they failed with
                if (dayCopies.Count > 0 || Directory.Exists(destFolder))
                {
                    folderNames.Add(destFolder);
                    run.Folders[date] = destFolder;
                }
            }
            var destinations = Destinations(source, config, copies, takenNames);

            // With Convert, the RAWs get their JPGs as they're copied, but not those that come with one (a camera's RAW and JPG,
            // the drone's DNG and JPG): a JPG of the RAW's name in its card folder, in any letter case, among the imported files
            var withJpg = files.Where(f => Raw.IsJpg(f.Name)).Select(f => Path.Combine(f.DirectoryName ?? "", Path.GetFileNameWithoutExtension(f.Name))).ToHashSet(StringComparer.OrdinalIgnoreCase);
            bool ToConvert(ExifFile file) => config.Convert && RawContent.CanRead(file.Name) && !withJpg.Contains(Path.Combine(file.DirectoryName ?? "", Path.GetFileNameWithoutExtension(file.Name)));
            var jpgs = new List<ExifFile>();

            // Mark the destination folders as unfinished until the copy and the actions are done
            foreach (var folder in folderNames.Distinct())
            {
                var marker = GetImportMarker(folder);
                Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
                if (File.Exists(marker)) File.SetAttributes(marker, FileAttributes.Normal);
                File.WriteAllText(marker, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\tImport from {source.FullName} started");
                File.SetAttributes(marker, File.GetAttributes(marker) | FileAttributes.Hidden);
            }

            // Copy, in the order of the shooting times, with the card read ahead, across the days (see ReadAhead): every file that
            // fits in the read ahead, and a photo to check or to convert in any case, as CopyFile reads it whole
            i = 0;
            var days = copies.GroupBy(f => f.ExifTime.Date).OrderBy(g => g.Key).ToList();
            bool MustReadWhole(ExifFile file) => ((config.Hash && Verify.HashTakesFileNamed(file.Name)) || ToConvert(file)) && Verify.IsReadWholeToCheck(file.FileInfo);
            using (var ahead = new ReadAhead(days.SelectMany(day => day).ToList(), MustReadWhole, ReadCardFile, ReadAheadLength))
            {
                foreach (var day in days)
                {
                    var count = day.Count();
                    var folder = GetAbsoluteDestFolder(config.DestRoot, config.DestStructure, day.Key, config.DateFormat);
                    var copied = 0;
                    var converted = 0;

                    using (reporter.Step($"Copying {count} files to {folder}", () => $"Copied {copied} files to {folder}" + (converted > 0 ? $" and made {converted} JPGs" : "")))
                    {
                        foreach (var file in day)
                        {
                            // Stop only between two files, so no half-copied photo is left behind; the files read ahead are dropped
                            if (token.IsCancellationRequested)
                                throw new OperationCanceledException($"Import cancelled after {i} of {copies.Count} files! Delete the imported folder(s) and import again.");

                            // The copies of all the days in one count, given before each file, so it shows from the start
                            // of each day's step (a step's start clears it on the web)
                            reporter.Progress(i, copies.Count);
                            if (CopyFile(file, destinations[file], config.Hash, ToConvert(file), ahead.Take(file)) is ExifFile jpg)
                            {
                                jpgs.Add(jpg);
                                converted++;
                            }
                            ahead.Written();
                            i++;
                            copied++;
                        }
                    }
                }
            }
            run.Copies.AddRange(copies);
            run.Copies.AddRange(jpgs);
        }

        // After the last card: the actions on every day of the run, in the order of the dates, and the markers removed
        private void RunActions(ImportConfig config, ImportRun run, CancellationToken token)
        {
            foreach (var fn in run.Folders.Values)
                foreach (var a in config.Actions)
                {
                    if (token.IsCancellationRequested)
                        throw new OperationCanceledException("Import cancelled after copying, before all the actions were run! Delete the imported folder(s) and import again.");

                    actionRunner.Run(a, new DirectoryInfo(fn), token, run.Copies);
                }

            // Everything is done, so the folders aren't unfinished any more, and the import doesn't wait
            foreach (var folder in run.Folders.Values.Distinct())
                File.Delete(GetImportMarker(folder));
            if (run.WaitingRoot != null) WaitingImportFile.Remove(run.WaitingRoot, run.Started);

            // The other dates are imported, but the run didn't succeed
            if (run.Unfinished > 0)
                throw new IOException($"{run.Unfinished} date(s) weren't imported, because an earlier import into their folder didn't finish! Delete the folder(s) and import again.");
        }

        internal static ImportConfig? FindConfig(DirectoryInfo sourceFolder, Dictionary<string, ImportConfig> configs)
        {
            return configs.Where(c => c.Value.Rules.Evaluate(sourceFolder)).FirstOrDefault().Value;
        }

        private List<DirectoryInfo> GetSourceFolders(DirectoryInfo? givenFolder)
        {
            return givenFolder != null ? [givenFolder] : SourceDetector();
        }

        private void ReportStart(DirectoryInfo? givenFolder)
        {
            reporter.Info(givenFolder == null ? "Import" : $"Import ({givenFolder.FullName})");
            if (givenFolder != null && givenFolder.Name != "DCIM") throw new ArgumentException("The given import folder is not a DCIM folder!");
        }

        // Each source with the configuration given, or else the one its rules find
        private static List<SourceInfo> GetSourceInfos(Dictionary<string, ImportConfig> configs, List<DirectoryInfo> sourceFolders, string? configKey)
        {
            var sourceInfos = new List<SourceInfo>();
            foreach (var folder in sourceFolders)
            {
                var si = new SourceInfo()
                {
                    DirectoryInfo = folder,
                    Path = folder.FullName,
                    ImportConfig = configKey != null ? configs[configKey] : FindConfig(folder, configs)
                };

                if (si.ImportConfig != null)
                    si.SumFileCount = Common.GetFiles(folder, si.ImportConfig).Count;
                sourceInfos.Add(si);
            }
            return sourceInfos;
        }

        private SourceInfo? SelectSourceInfo(List<SourceInfo> sourceInfos, bool auto)
        {
            if (sourceInfos.Count == 0)
            {
                reporter.Error("No source has been found!");
                return null;
            }

            if (auto && sourceInfos.Count == 1)
                return sourceInfos[0];

            var options = sourceInfos.Select(si => si.ImportConfig == null
                ? $"{si.Path}\tNo configuration for drive {GetVolumeLabel(si.Path!)}"
                : $"{si.Path}\tConfig: {si.ConfigName} ({si.SumFileCount} files on drive {GetVolumeLabel(si.Path!)})").ToList();
            var choice = Ask("Select source:", options);
            if (choice == null)
            {
                reporter.Error("Import aborted...");
                return null;
            }
            return sourceInfos[choice.Value];
        }

        private ImportConfig? SelectImportConfig(Dictionary<string, ImportConfig> configs, SourceInfo sourceInfo, bool auto)
        {
            // Without asking (-auto, or a configuration given): the one the source got (the given one, or the one its rules found),
            // or the only one there is
            if (auto)
            {
                var autoConfig = sourceInfo.ImportConfig ?? (configs.Count == 1 ? configs.Values.First() : null);
                if (autoConfig == null)
                {
                    reporter.Error("No import configuration matches the source! Run the import without -auto to select one.");
                    return null;
                }

                sourceInfo.ImportConfig = autoConfig;
                sourceInfo.SumFileCount = Common.GetFiles(sourceInfo.DirectoryInfo!, autoConfig).Count;
                reporter.Info($"Selected source: {sourceInfo.Path}\tConfig: {sourceInfo.ConfigName} ({sourceInfo.SumFileCount} files on drive {GetVolumeLabel(sourceInfo.Path!)})");
                return autoConfig;
            }

            if (sourceInfo.ImportConfig == null)
                reporter.Info($"Selected source: {sourceInfo.Path}\tNo configuration for drive {GetVolumeLabel(sourceInfo.Path!)}");
            else
                reporter.Info($"Selected source: {sourceInfo.Path}\tConfig: {sourceInfo.ConfigName} ({sourceInfo.SumFileCount} files on drive {GetVolumeLabel(sourceInfo.Path!)})");

            var choice = Ask("Select configuration:", configs.Values.Select(c => $"{c.Name} ({c.DestRoot})").ToList());
            if (choice == null)
            {
                reporter.Error("Import aborted...");
                return null;
            }
            var config = configs.Values.ElementAt(choice.Value);
            sourceInfo.ImportConfig = config;

            sourceInfo.SumFileCount = Common.GetFiles(sourceInfo.DirectoryInfo!, config).Count;
            reporter.Info($"Selected source: {sourceInfo.Path}\tConfig: {sourceInfo.ConfigName} ({sourceInfo.SumFileCount} files on drive {GetVolumeLabel(sourceInfo.Path!)})");
            return config;
        }

        private void PrintImportConfiguration(ImportConfig config)
        {
            reporter.Verbose($"DestRoot: {config.DestRoot}");
            reporter.Verbose($"DestStructure: {config.DestStructure}");
            reporter.Verbose($"DateFormat: {config.DateFormat}");
            reporter.Verbose($"FileFilter: {config.FileFilter}");
            if (config.Actions != null)
                foreach (var a in config.Actions)
                    reporter.Verbose($"Action: {a.Type} - {a.Config}");

            reporter.Verbose("");
        }

        private enum NextStep { Copy, Finish, ContinueLater, Abort, Independent }

        private const string IndependentImport = "An independent import";

        // While the import only waits for the answer, e.g. for the next card, the computer may go to sleep as usual
        private int? Ask(string question, IReadOnlyList<string> options)
        {
            using (KeepAwake.Paused())
                return reporter.Choose(question, options);
        }

        // What comes after a card, or first in a waiting import: another card (the cards on the drives are listed, the given
        // folder too), no more cards (the actions run), continue later, or aborted (the import waits then too, so nothing of it
        // is lost); first in the only waiting import also an independent import. A card that isn't found (not inserted yet), or
        // aborting the choice of the card, asks again.
        private (NextStep Step, DirectoryInfo? Card) AskForAnotherCard(ImportConfig config, string question, DirectoryInfo? givenFolder = null, bool offerIndependent = false)
        {
            var options = new List<string>() { "Another card", config.Actions.Count > 0 ? "No more cards: run the actions" : "No more cards", "Continue later" };
            if (offerIndependent) options.Add(IndependentImport);
            while (true)
            {
                var answer = Ask(question, options);
                if (answer == null) return (NextStep.Abort, null);
                if (answer == 1) return (NextStep.Finish, null);
                if (answer == 2) return (NextStep.ContinueLater, null);
                if (answer == 3) return (NextStep.Independent, null);

                var cards = SourceDetector();
                if (givenFolder != null && !cards.Any(c => string.Equals(c.FullName, givenFolder.FullName, StringComparison.OrdinalIgnoreCase)))
                    cards.Insert(0, givenFolder);
                if (cards.Count == 0)
                {
                    reporter.Warning("No card has been found!");
                    continue;
                }
                var choice = Ask("Select the next card:", cards.Select(c => $"{c.FullName}\t({Common.GetFiles(c, config).Count} files on drive {GetVolumeLabel(c.FullName)})").ToList());
                if (choice != null) return (NextStep.Copy, cards[choice.Value]);
            }
        }

        // The imports waiting in the configurations' destination roots, in the order they were started, with their configurations;
        // one whose configuration is gone can't be continued, so it's left out, with a warning. With a configuration given, only
        // its root is read, and only its own imports are taken.
        private List<(string Root, WaitingImportFile.WaitingImport Waiting, ImportConfig Config)> FindWaitingImports(Dictionary<string, ImportConfig> configs, string? configKey)
        {
            var waitings = new List<(string Root, WaitingImportFile.WaitingImport Waiting, ImportConfig Config)>();
            var searched = configKey != null ? new[] { configs[configKey] } : configs.Values.ToArray();
            foreach (var root in searched.Select(c => c.DestRoot).OfType<string>().Where(r => !string.IsNullOrWhiteSpace(r)).Distinct(StringComparer.OrdinalIgnoreCase))
                foreach (var waiting in WaitingImportFile.Read(root))
                {
                    if (configKey != null && !configs.Comparer.Equals(waiting.Config, configKey)) continue;
                    if (configs.TryGetValue(waiting.Config, out var config))
                        waitings.Add((root, waiting, config));
                    else
                        reporter.Warning($"The import waiting in {root}, {Describe(waiting)}, can't be continued: {waiting.Config} isn't one of the import configurations any more! Add it back to continue the import, or remove the import from {WaitingImportFile.PathIn(root)} to give it up.");
                }
            return waitings.OrderBy(w => w.Waiting.Started).ToList();
        }

        // A waiting import for the wizard's questions and FolderInfo, e.g. "started 2022-04-21 20:00: 1 card(s) copied into ..."
        internal static string Describe(WaitingImportFile.WaitingImport waiting)
        {
            var days = waiting.Days.Count switch
            {
                0 => "",
                1 => $" ({waiting.Days[0]:yyyy-MM-dd})",
                _ => $" ({waiting.Days.Min():yyyy-MM-dd} to {waiting.Days.Max():yyyy-MM-dd})"
            };
            return $"started {waiting.Started:yyyy-MM-dd HH:mm}: {waiting.Cards} card(s) copied into {waiting.Days.Count} day(s){days} with the configuration {waiting.Config}";
        }

        // The run continues the waiting import: its start, configuration, cards and days
        private ImportConfig ContinueWaitingImport((string Root, WaitingImportFile.WaitingImport Waiting, ImportConfig Config) selected, ImportRun run)
        {
            var (root, waiting, config) = selected;
            reporter.Info($"Waiting import in {root}, {Describe(waiting)}");
            run.Started = waiting.Started;
            run.ConfigKey = waiting.Config;
            run.Cards = waiting.Cards;
            run.WaitingRoot = root;
            foreach (var day in waiting.Days.Select(d => d.ToDateTime(TimeOnly.MinValue)))
                run.Folders[day] = GetAbsoluteDestFolder(config.DestRoot!, config.DestStructure, day, config.DateFormat);

            // The earlier cards' photos that are as they were (the same size and date in their folder's listing) keep their
            // shooting times, so neither the actions nor the check of a later card read their EXIF again; one that changed or
            // isn't there any more is left to be read again, if it's there
            var photos = waiting.Photos ?? [];
            var listed = ListFiles(photos.Select(p => Path.GetDirectoryName(Path.GetFullPath(Path.Combine(root, p.Path)))!));
            foreach (var photo in photos)
                if (listed.TryGetValue(Path.GetFullPath(Path.Combine(root, photo.Path)), out var file) && file.Length == photo.Length && file.LastWriteTimeUtc == photo.LastWriteTimeUtc)
                    run.Copies.Add(new ExifFile(file, photo.ShootingTime, photo.Fraction));
            if (photos.Count > 0)
                reporter.Info($"{run.Copies.Count} of {photos.Count} photos of the earlier cards are as they were: their shooting times aren't read again");
            return config;
        }

        // The files directly in those of the folders that exist, by their full path
        private static Dictionary<string, FileInfo> ListFiles(IEnumerable<string> folders)
        {
            var files = new Dictionary<string, FileInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var folder in folders.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists))
                foreach (var file in new DirectoryInfo(folder).EnumerateFiles())
                    files[file.FullName] = file;
            return files;
        }

        // The run's copies as a waiting import keeps them, with their size and date as the listing of their day's folder gives
        // them, which the next run checks them by, and their shooting time as a clock time without a zone
        private static List<WaitingImportFile.WaitingPhoto> PhotosOf(ImportRun run, string root)
        {
            var listed = ListFiles(run.Folders.Values);
            var photos = new List<WaitingImportFile.WaitingPhoto>();
            foreach (var copy in run.Copies)
                if (listed.TryGetValue(copy.FullName, out var file))
                    photos.Add(new WaitingImportFile.WaitingPhoto(Path.GetRelativePath(root, file.FullName), file.Length, file.LastWriteTimeUtc, DateTime.SpecifyKind(copy.ExifTime, DateTimeKind.Unspecified), copy.ExifSubSecond));
            return photos;
        }

        // -noactions imports a copy without actions; the configuration itself keeps them
        private ImportConfig Prepare(ImportConfig config, bool noactions)
        {
            // One that kept its variables, as one has no value on this computer (see AppConfig.ImportConfigsForRun), stops here
            // with why, before anything is copied
            if (config.DestRoot != null && AppConfig.VariablesIn(config.DestRoot).Count > 0) config = actionRunner.CopyForRun(config);
            if (noactions)
            {
                config = config.Clone();
                config.Actions.Clear();
            }
            PrintImportConfiguration(config);
            return config;
        }

        // Returns false if the import didn't run: no source was found, no configuration was found or chosen, or it was aborted.
        // Without -auto the wizard asks for another card after each one, e.g. a trip's in-camera backup, or
        // the phone's photos copied onto a disk; each is copied with the first card's configuration, and the actions run after
        // the last one. The import can also wait for the next card, e.g. till the next day: the next run continues it, or an
        // independent import, which can wait too.
        // With a configuration given (-config, by its name in the configurations file), the wizard doesn't ask for it, and offers only the
        // imports waiting with it
        public bool ImportWizard(Dictionary<string, ImportConfig> configs, DirectoryInfo? folder = null, bool auto = false, bool noactions = false, bool force = false, CancellationToken token = new(), string? configKey = null)
        {
            ArgumentNullException.ThrowIfNull(configs);
            if (configs.Count == 0) throw new ArgumentNullException("Import configurations cannot be empty!");
            if (configKey != null && !configs.ContainsKey(configKey)) throw new ArgumentException($"{configKey} isn't one of the import configurations!", nameof(configKey));
            foreach (var c in configs) c.Value.Validate();
            ReportStart(folder);

            var run = new ImportRun();
            ImportConfig? config = null;
            var (step, card) = (NextStep.Independent, (DirectoryInfo?)null);
            var waitings = auto ? [] : FindWaitingImports(configs, configKey);
            if (waitings.Count > 0)
            {
                // The only waiting import is offered in the first question, beside an independent import; of several, the user
                // selects one first, or an independent import
                var selected = 0;
                if (waitings.Count > 1)
                {
                    var choice = Ask("Select the waiting import:", [.. waitings.Select(w => $"{w.Root}\t{Describe(w.Waiting)}"), IndependentImport]);
                    if (choice == null)
                    {
                        reporter.Error("Import aborted...");
                        return false;
                    }
                    selected = choice.Value;
                }
                if (selected < waitings.Count)
                {
                    config = Prepare(ContinueWaitingImport(waitings[selected], run), noactions);
                    (step, card) = AskForAnotherCard(config, $"{run.Cards} card(s) copied, waiting for the actions. Another card?", folder, waitings.Count == 1);
                    if (step == NextStep.Independent) run = new ImportRun();
                }
            }
            if (step == NextStep.Independent)
            {
                var sourceInfos = GetSourceInfos(configs, GetSourceFolders(folder), configKey);
                var selectedSourceInfo = SelectSourceInfo(sourceInfos, auto);
                if (selectedSourceInfo == null || selectedSourceInfo.DirectoryInfo == null) return false;
                var selectedConfig = SelectImportConfig(configs, selectedSourceInfo, auto || configKey != null);
                if (selectedConfig == null) return false;
                run.ConfigKey = configs.First(c => ReferenceEquals(c.Value, selectedConfig)).Key;
                config = Prepare(selectedConfig, noactions);
                (step, card) = (NextStep.Copy, selectedSourceInfo.DirectoryInfo);
            }

            while (step == NextStep.Copy)
            {
                CopyCard(card!, config!, force, run, token);
                run.Cards++;
                if (auto) break;
                (step, card) = AskForAnotherCard(config!, $"Card {run.Cards} copied, it can be removed. Another card?");
            }

            if (step == NextStep.Copy || step == NextStep.Finish)
            {
                RunActions(config!, run, token);
                reporter.Info("                        ");
                reporter.Success("Successfully finished...");
                return true;
            }

            // Continued later, or aborted: the import waits in the destination root for another card or its actions
            run.WaitingRoot ??= config!.DestRoot!;
            WaitingImportFile.Save(run.WaitingRoot, new WaitingImportFile.WaitingImport(run.Started, run.ConfigKey!, run.Cards, run.Folders.Keys.Select(DateOnly.FromDateTime).ToList(), PhotosOf(run, run.WaitingRoot)));
            if (step == NextStep.Abort)
            {
                reporter.Error("Import aborted! It waits for another card or its actions: run the import again to continue it.");
                return false;
            }
            reporter.Success("The import waits for another card or its actions: run the import again to continue it.");
            return true;
        }
    }
}
