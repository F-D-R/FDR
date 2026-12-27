using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace FDR.Tools.Library
{
    // Makes JPGs of RAWs, to view and cull the photos as JPGs: each JPG is the largest JPEG image the RAW holds (the one its
    // camera made, see RawContent), with the RAW's EXIF (see ExifBlock), as the image in the RAW has none. The sensor data isn't
    // developed. Converting a folder reports through the IReporter it gets; the help text is static.
    public sealed class Conversion
    {
        // The end of the temporary name a JPG is written under, "." + its name + this, before it gets its name
        internal const string TemporaryEnd = ".converting";

        private readonly IReporter reporter;

        public Conversion(IReporter reporter)
        {
            ArgumentNullException.ThrowIfNull(reporter);
            this.reporter = reporter;
        }

        public static void ShowConvertHelp(IReporter reporter)
        {
            CommandHelp.Show(reporter, Operation.Convert);
            reporter.Info("");
            reporter.Info($"The settings of a convert configuration, in the {nameof(AppConfig.ConvertConfigs)} section of the configurations file:");
            Common.ShowAttributeHelp(reporter, SettingHelp.DescriptionsOf<ConvertConfig>(SettingHelpForm.ConfigurationsFile));
            Rename.ShowFilenamePatternHelp(reporter);
        }

        // Makes the JPG of a RAW under the given name, which has to be free. The JPG gets the RAW's date, and with Hash its hash file.
        public void ConvertFile(FileInfo file, string destFullName, ConvertConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);
            config.Validate();
            ArgumentNullException.ThrowIfNull(file);
            ArgumentNullException.ThrowIfNull(destFullName);
            if (!file.Exists) throw new FileNotFoundException("File doesn't exist!", file.FullName);
            if (File.Exists(destFullName)) throw new IOException($"Destination file already exists: {destFullName}");

            var destFolder = Path.GetDirectoryName(destFullName);
            if (destFolder != null && !Directory.Exists(destFolder))
            {
                reporter.Verbose($"Creating destination folder {destFolder}");
                Directory.CreateDirectory(destFolder);
            }

#if RELEASE
            reporter.Verbose($"Converting file {file.Name} to {Path.GetFileName(destFullName)}");
#else
            reporter.Verbose($"Converting file {file.FullName} to {destFullName}");
#endif

            // Only the RAW's structures and its JPEG image are read, not the whole file (see FileParts)
            byte[] jpg;
            using (var handle = File.OpenHandle(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read))
                jpg = JpgOf(new FileParts(handle), file.Name, config.CopyExif);
            WriteJpg(jpg, destFullName, file.LastWriteTimeUtc, config.Hash, true);
        }

        // The JPG of a RAW in memory, under the given name, which has to be free: the import's, made of the bytes it copies the
        // RAW from, so the RAW isn't read back. Always with the RAW's EXIF, as in the import the JPGs are for viewing and culling,
        // which wants the orientation and the shooting time; with the RAW's date, and with hash its hash file. Written under its
        // name at once, without a temporary name (see WriteJpg).
        internal void ConvertRawInMemory(byte[] raw, string rawName, DateTime rawDateUtc, string destFullName, bool hash)
        {
            ArgumentNullException.ThrowIfNull(raw);
            reporter.Verbose($"Converting file {rawName} to {destFullName}");
            WriteJpg(JpgOf(new FileParts(raw), rawName, true), destFullName, rawDateUtc, hash, false);
        }

        // The largest JPEG image the RAW holds, or with a side the smallest that has it (see RawContent), with the RAW's EXIF if
        // copyExif, and then in Adobe RGB marked so
        internal static byte[] JpgOf(FileParts parts, string rawName, bool copyExif, int side = int.MaxValue)
        {
            var content = RawContent.Read(parts, rawName, copyExif);
            var jpeg = content.ReadJpegOfSide(parts, side, out int width, out int height, out var colorSpace);
            return copyExif ? ExifBlock.WithExif(jpeg, width, height, content.Metadata, ExifBlock.IsAdobeRgb(content.Metadata, colorSpace)) : jpeg;
        }

        // Writes a JPG under its name, which has to be free, with the RAW's date, and with hash its hash file
        private void WriteJpg(byte[] jpg, string destFullName, DateTime rawDateUtc, bool hash, bool underTemporaryName)
        {
            // Convert writes it under a temporary name next to it, and gives it its name once it's complete, as Resize does: a
            // conversion cut off while it writes leaves no broken JPG under that name, which the next run would take for its finished
            // output (and leave the RAW without a JPG). The temporary name is a helper file's (see Verify.IsHelperFile). The import
            // writes it under its name at once, which saves a rename on the NAS for each of thousands of JPGs: its JPG is new, as
            // its copies are, which it writes under their names too, a cancel stops it only between two files, and an import cut
            // off leaves its folders marked as unfinished.
            var writtenFullName = underTemporaryName ? Path.Combine(Path.GetDirectoryName(destFullName) ?? "", "." + Path.GetFileName(destFullName) + TemporaryEnd) : destFullName;
            var written = false;
            try
            {
                // Under its name, only if the name is free
                using (var output = File.OpenHandle(writtenFullName, underTemporaryName ? FileMode.Create : FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    written = true;     // it's ours from here, to delete if it isn't complete or doesn't get its name
                    RandomAccess.Write(output, jpg, 0);
                    File.SetLastWriteTimeUtc(output, rawDateUtc);
                }
                // The name is only taken if it's still free
                if (underTemporaryName) File.Move(writtenFullName, destFullName, false);
            }
            catch when (written)
            {
                try
                {
                    File.Delete(writtenFullName);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    // Left: a temporary file for the next conversion to that name, which writes over it; the import's JPG, without
                    // a hash file, for Hash, which finds it broken
                }
                throw;
            }

            // Its hash file, from the bytes it was written of (see Verify.WriteHashFileOfNewPhoto). The RAW's image is checked whole as
            // it's read (see RawContent.ReadLargestJpeg), so the check of the JPG guards against a broken EXIF insertion.
            if (hash) new Verify(reporter).WriteHashFileOfNewPhoto(destFullName, jpg, rawDateUtc);
        }

        // Converts the RAWs of a folder. A RAW whose JPG exists is skipped: a camera's JPG saved with it, or one made by an earlier
        // run; it's left as it is, and it's no error. A JPG exists if a .jpg or a .jpeg of its name exists in any letter case, as on
        // Windows those names are one. A RAW whose JPG an earlier RAW of the run makes (e.g. a CR2 and a DNG of the same name) is
        // skipped with a warning.
        public void ConvertFilesInFolder(DirectoryInfo folder, ConvertConfig config, List<ExifFile>? allFiles = null, CancellationToken token = default)
        {
            ArgumentNullException.ThrowIfNull(config);
            config.Validate();
            ArgumentNullException.ThrowIfNull(folder);
            if (!folder.Exists) throw new DirectoryNotFoundException($"Folder doesn't exist! ({folder.FullName})");

            var stopwatch = Stopwatch.StartNew();
            var filter = config.FileFilter;
            reporter.Info($"Converting {filter} files in {folder.FullName} to \"{config.FilenamePattern}\"");

            var dirFiles = Common.GetFilesWithOutput(reporter, folder, "*.*", false, token);
            if (allFiles == null)
                allFiles = dirFiles;
            else
                allFiles.Merge(dirFiles);

            var files = Common.GetFilesWithOutput(reporter, allFiles, folder, filter, false);
            int fileCount = files.Count;

            // In the order of the names, as in Resize: {counter} gives the same numbers on every run, and of two RAWs that make
            // the same JPG the first one makes it
            var orderedFiles = files.OrderBy(f => f.FullName).ToList();
            var renameConfig = config.GetNewRenameConfig();
            renameConfig.FilenamePattern = Rename.WithCounterDigits(renameConfig.FilenamePattern, fileCount);

            var existingJpgs = new ExistingJpgs(dirFiles);
            var planned = new Dictionary<string, ExifFile>(StringComparer.OrdinalIgnoreCase);
            var conversions = new List<(ExifFile File, string Destination)>();
            int skipped = 0;
            int failed = 0;
            for (int index = 0; index < orderedFiles.Count; index++)
            {
                var file = orderedFiles[index];
                try
                {
                    var destination = JpgNameOf(file, renameConfig, index + 1);
                    if (existingJpgs.Find(destination) is string existing)
                    {
                        reporter.Verbose($"{file.Name} has a JPG already, skipping it: {existing}");
                        skipped++;
                    }
                    else if (planned.TryGetValue(KeyOf(destination), out var earlier))
                    {
                        reporter.Warning($"{file.Name} would make the same JPG as {earlier.Name}, skipping it: {Path.GetFileName(destination)}");
                        skipped++;
                    }
                    else
                    {
                        planned.Add(KeyOf(destination), file);
                        conversions.Add((file, destination));
                    }
                }
                catch (Exception ex) when (!config.StopOnError)
                {
                    reporter.Error($"Failed to convert {file.Name}, skipping it: {ex.Message}");
                    failed++;
                }
            }

            int total = conversions.Count;
            int converted = 0;
            int done = 0;
            reporter.Progress(0, total);

            // Several RAWs at a time, as the NAS answers several requests at once about as fast as one
            Common.ParallelForEach(conversions, 8, token, finished => $"Conversion cancelled after {finished} of {total} files! The JPGs made so far are complete.", conversion =>
            {
                try
                {
                    ConvertFile(conversion.File.FileInfo, conversion.Destination, config);
                    Interlocked.Increment(ref converted);
                }
                catch (Exception ex)
                {
                    if (config.StopOnError) throw;
                    reporter.Error($"Failed to convert {conversion.File.Name}, skipping it: {ex.Message}");
                    Interlocked.Increment(ref failed);
                }
                reporter.Progress(Interlocked.Increment(ref done), total);
            });

            if (failed > 0)
                reporter.Error($"Conversion of {fileCount} files in {folder.FullName} folder resulted in {failed} errors: {converted} files were converted, {skipped} skipped as they have a JPG.", stopwatch.Elapsed);
            else
                reporter.Success($"Conversion of {fileCount} files in {folder.FullName} folder succeeded: {converted} files were converted, {skipped} skipped as they have a JPG.", stopwatch.Elapsed);
        }

        // The full name of a RAW's JPG: the pattern's, with .JPG for ExtensionCase upper, .jpg otherwise, as a resized photo's
        internal static string JpgNameOf(ExifFile file, RenameConfig renameConfig, int counter)
        {
            return Path.GetFullPath(Rename.CalculateJpgFileName(file, renameConfig, counter));
        }

        // What makes two JPGs one: their folder and their name without the extension, in any letter case
        private static string KeyOf(string fullName)
        {
            return Path.Combine(Path.GetDirectoryName(fullName) ?? "", Path.GetFileNameWithoutExtension(fullName));
        }

        // The JPGs of the folders the JPGs go to: the converted folder's from its listing, any other's listed once, when a JPG
        // goes there first
        private sealed class ExistingJpgs
        {
            private readonly Dictionary<string, Dictionary<string, string>> byFolder = new(StringComparer.Ordinal);

            public ExistingJpgs(List<ExifFile> folderFiles)
            {
                foreach (var group in folderFiles.GroupBy(file => file.DirectoryName ?? ""))
                    byFolder[group.Key] = NamesOf(group.Select(file => file.Name));
            }

            // The name of the JPG that exists for this one, or null
            public string? Find(string fullName)
            {
                var folder = Path.GetDirectoryName(fullName) ?? "";
                if (!byFolder.TryGetValue(folder, out var names))
                {
                    names = NamesOf(Directory.Exists(folder) ? Directory.EnumerateFiles(folder).Select(file => Path.GetFileName(file)) : []);
                    byFolder[folder] = names;
                }
                return names.TryGetValue(Path.GetFileNameWithoutExtension(fullName), out var name) ? name : null;
            }

            // The JPGs among the names (as Cleanup takes them, so a JPG that saves its RAW a conversion keeps it), by their names
            // without the extension in any letter case
            private static Dictionary<string, string> NamesOf(IEnumerable<string> fileNames)
            {
                var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var fileName in fileNames.Where(Raw.IsJpg))
                    names.TryAdd(Path.GetFileNameWithoutExtension(fileName), fileName);
                return names;
            }
        }
    }
}
