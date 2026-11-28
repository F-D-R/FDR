using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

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
            reporter.Info("");
            reporter.Info("Imports memory card content based on the selected configuration.");
            reporter.Info("");
            reporter.Info("An import configuration has the following attributes in an ImportConfigs list:");
            Common.ShowAttributeHelp(reporter, ImportConfig.GetImportConfigAttributeList());
        }

        public static void ShowMoveHelp(IReporter reporter)
        {
            reporter.Info("");
            reporter.Info("Moves the files matching a filter in the folder given after the -move option based on a MoveConfig.");
            reporter.Info("");
            reporter.Info("The move function can have the following attributes in a MoveConfigs object:");
            Common.ShowAttributeHelp(reporter, MoveConfig.GetMoveConfigAttributeList());
            Rename.ShowFilenamePatternHelp(reporter);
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

        internal static void ImportFile(string destRoot, ExifFile file, FolderStructure destStruct, string dateFormat)
        {
            //TODO: configurable dest folder structure date source
            var destfolder = GetAbsoluteDestFolder(destRoot, destStruct, file.ExifTime, dateFormat);
            if (!Directory.Exists(destfolder)) Directory.CreateDirectory(destfolder);

            var dest = Path.Combine(destfolder, file.FileInfo?.Directory?.Name + "_" + file.Name);
            Trace.WriteLine($"Copying {file.FullName} to {dest}");
            file.CopyAndSwitchTo(dest);
            File.SetCreationTimeUtc(dest, file.CreationTimeUtc);
            File.SetLastWriteTimeUtc(dest, file.LastWriteTimeUtc);
        }

        // The ActionRunner runs the configuration's actions with the configurations they name
        public void ImportFiles(DirectoryInfo source, ImportConfig config, bool force, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(config);
            actionRunner.Validate(config);      // with the configurations the actions name, before anything is copied
            ArgumentNullException.ThrowIfNull(source);
            if (!source.Exists) throw new DirectoryNotFoundException($"Source folder doesn't exist! ({source.FullName})");
            if (string.IsNullOrWhiteSpace(config.DestRoot)) throw new ArgumentNullException(nameof(config.DestRoot));
            if (!Directory.Exists(config.DestRoot)) throw new DirectoryNotFoundException($"Destination root folder doesn't exist! ({config.DestRoot})");

            var folderNames = new List<string>();
            var unfinished = 0;

            var files = Common.GetFilesWithOutput(reporter, source, config.FileFilter, true);
            var fileCount = files.Count;
            int i = 0;

            //TODO: configurable dest folder structure date source
            //TODO: exif loading only if necessary, i.e. date source is edate

            //Parallel exif loading
            using (reporter.Step($"Loading EXIF date of {fileCount} files...", () => $"Loaded EXIF date of {fileCount} files."))
            {
                i = 0;
                DateTime dummy;
                reporter.Progress(0);
                Trace.Indent();
                ParallelOptions parallelOptions = new() { MaxDegreeOfParallelism = 8 };
                Parallel.ForEach(files, parallelOptions, file =>
                {
                    i++;
                    dummy = file.ExifTime;
                    reporter.Progress(100 * i / fileCount);
                });
                Trace.Unindent();
            }

            //TODO: configurable file ordering
            //TODO: monthly breaking (actions are run daily, renaming the files multiple times and collide)
            var dates = files.Select(f => f.ExifTime.Date).Distinct().OrderBy(d => d).ToList();
            foreach (var date in dates)
            {
                var count = files.Where(f => f.ExifTime.Date == date).Count();

                var destFolder = GetAbsoluteDestFolder(config.DestRoot, config.DestStructure, date, config.DateFormat);
                var rootFolder = Path.GetDirectoryName(destFolder);
                var folderName = Path.GetFileName(destFolder);

                if (!force && Directory.Exists(rootFolder))
                {
                    var childFolders = Directory.GetDirectories(rootFolder, folderName + "*");
                    if (childFolders.Length > 0)
                    {
                        if (File.Exists(GetImportMarker(destFolder)))
                        {
                            reporter.Error($"{date:yyyy-MM-dd}: The previous import into {destFolder} didn't finish! Delete the folder and import again. Ignoring {count} files.");
                            unfinished++;
                        }
                        else
                        {
                            var destFiles = Directory.GetFiles(childFolders[0], "*");
                            reporter.Warning($"{date:yyyy-MM-dd}: Destination exists ({destFiles.Length} files in {childFolders[0]}), ignoring {count} files");
                        }
                        files = files.Where(f => f.ExifTime.Date != date).OrderBy(f => f.ExifTime).ToList();
                        continue;
                    }
                }

                reporter.Info($"{date:yyyy-MM-dd}: Importing {count} files to {destFolder}");
                folderNames.Add(destFolder);
            }

            // Mark the destination folders as unfinished until the copy and the actions are done
            foreach (var folder in folderNames.Distinct())
            {
                var marker = GetImportMarker(folder);
                Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
                if (File.Exists(marker)) File.SetAttributes(marker, FileAttributes.Normal);
                File.WriteAllText(marker, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\tImport from {source.FullName} started");
                File.SetAttributes(marker, File.GetAttributes(marker) | FileAttributes.Hidden);
            }

            // Copy
            dates = files.Select(f => f.ExifTime.Date).Distinct().OrderBy(d => d).ToList();
            i = 0;
            reporter.Progress(0);
            foreach (var date in dates)
            {
                var count = files.Where(f => f.ExifTime.Date == date).Count();
                var folder = GetAbsoluteDestFolder(config.DestRoot, config.DestStructure, date, config.DateFormat);
                var copied = 0;

                using (reporter.Step($"Copying {count} files to {folder}", () => $"Copied {copied} files to {folder}"))
                {
                    Trace.Indent();
                    foreach (var file in files.Where(f => f.ExifTime.Date == date).OrderBy(f => f.ExifTime))
                    {
                        // Stop only between two files, so no half-copied photo is left behind
                        if (token.IsCancellationRequested)
                            throw new OperationCanceledException($"Import cancelled after {i} of {files.Count} files! Delete the imported folder(s) and import again.");

                        reporter.Progress(100 * i / fileCount);
                        ImportFile(config.DestRoot, file, config.DestStructure, config.DateFormat);
                        i++;
                        copied++;
                    }
                    Trace.Unindent();
                }
            }

            // Actions
            foreach (var fn in folderNames)
                foreach (var a in config.Actions)
                {
                    if (token.IsCancellationRequested)
                        throw new OperationCanceledException("Import cancelled after copying, before all the actions were run! Delete the imported folder(s) and import again.");

                    actionRunner.Run(a, new DirectoryInfo(fn), token, files);
                }

            // Everything is done, so the folders aren't unfinished any more
            foreach (var folder in folderNames.Distinct())
                File.Delete(GetImportMarker(folder));

            // The other dates are imported, but the run didn't succeed
            if (unfinished > 0)
                throw new IOException($"{unfinished} date(s) weren't imported, because an earlier import into their folder didn't finish! Delete the folder(s) and import again.");
        }

        internal static ImportConfig? FindConfig(DirectoryInfo sourceFolder, Dictionary<string, ImportConfig> configs)
        {
            return configs.Where(c => c.Value.Rules.Evaluate(sourceFolder)).FirstOrDefault().Value;
        }

        private List<DirectoryInfo> GetSourceFolders(DirectoryInfo? givenFolder)
        {
            if (givenFolder != null)
            {
                reporter.Info($"Import ({givenFolder.FullName})");
                if (givenFolder.Name != "DCIM") throw new ArgumentException("The given import folder is not a DCIM folder!");
                return new List<DirectoryInfo>() { givenFolder };
            }

            reporter.Info("Import");
            return DetectSources();
        }

        private static List<SourceInfo> GetSourceInfos(Dictionary<string, ImportConfig> configs, List<DirectoryInfo> sourceFolders)
        {
            var sourceInfos = new List<SourceInfo>();
            foreach (var folder in sourceFolders)
            {
                var si = new SourceInfo()
                {
                    DirectoryInfo = folder,
                    Path = folder.FullName,
                    ImportConfig = FindConfig(folder, configs)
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
            var choice = reporter.Choose("Select source:", options);
            if (choice == null)
            {
                reporter.Error("Import aborted...");
                return null;
            }
            return sourceInfos[choice.Value];
        }

        private ImportConfig? SelectImportConfig(Dictionary<string, ImportConfig> configs, SourceInfo sourceInfo, bool auto)
        {
            // Automatically use the configuration found by the rules, or the only one there is (the web sends only the selected one)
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

            var choice = reporter.Choose("Select configuration:", configs.Values.Select(c => $"{c.Name} ({c.DestRoot})").ToList());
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

        private static void PrintImportConfiguration(ImportConfig config)
        {
            Trace.Indent();
            Trace.WriteLine($"DestRoot: {config.DestRoot}");
            Trace.WriteLine($"DestStructure: {config.DestStructure}");
            Trace.WriteLine($"DateFormat: {config.DateFormat}");
            Trace.WriteLine($"FileFilter: {config.FileFilter}");
            if (config.Actions != null)
                foreach (var a in config.Actions)
                    Trace.WriteLine($"Action: {a.Type} - {a.Config}");

            Trace.WriteLine("");
            Trace.Unindent();
        }

        // Returns false if the import didn't run: no source was found, no configuration was found or chosen, or it was aborted
        public bool ImportWizard(Dictionary<string, ImportConfig> configs, DirectoryInfo? folder = null, bool auto = false, bool noactions = false, bool force = false, CancellationToken token = new())
        {
            ArgumentNullException.ThrowIfNull(configs);
            if (configs.Count == 0) throw new ArgumentNullException("Import configurations cannot be empty!");
            foreach (var c in configs) c.Value.Validate();

            var sourceFolders = GetSourceFolders(folder);
            var sourceInfos = GetSourceInfos(configs, sourceFolders);
            var selectedSourceInfo = SelectSourceInfo(sourceInfos, auto);
            if (selectedSourceInfo == null || selectedSourceInfo.DirectoryInfo == null) return false;
            var config = SelectImportConfig(configs, selectedSourceInfo, auto);
            if (config == null) return false;
            // -noactions imports a copy without actions; the configuration itself keeps them
            if (noactions)
            {
                config = config.Clone();
                config.Actions.Clear();
            }
            PrintImportConfiguration(config);

            ImportFiles(selectedSourceInfo.DirectoryInfo, config, force, token);

            reporter.Info("                        ");
            reporter.Success("Successfully finished...");
            return true;
        }
    }
}
