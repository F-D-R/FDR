using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SixLabors.ImageSharp;

namespace FDR.Tools.Library
{
    // Rate's plan is in docs/analysis.md, built step by step
    public sealed class Rate
    {
        private readonly IReporter reporter;
        private readonly JpgAndRawFolders folders;
        private readonly RateSettings settings;

        // What the run takes, given by the command line from the configurations file and by the Rate page as changed for one run:
        // it never reads the configurations file itself
        public Rate(IReporter reporter, JpgAndRawFolders folders, RateSettings settings)
        {
            ArgumentNullException.ThrowIfNull(reporter);
            ArgumentNullException.ThrowIfNull(folders);
            ArgumentNullException.ThrowIfNull(settings);
            this.reporter = reporter;
            this.folders = folders;
            this.settings = settings;
        }

        // A photo: its JPG, and its RAW, which is measured; null in a folder of JPGs only, whose JPG is measured
        internal sealed record PhotoToRate(ExifFile Jpg, ExifFile? Raw);

        // A folder of photos to rate, and what it leaves out: the JPGs without a RAW of the same name (crops, panoramas, a phone's
        // photos) and the RAWs without their JPG (not converted yet)
        internal sealed record FolderToRate(DirectoryInfo Folder, List<PhotoToRate> Photos, List<ExifFile> JpgsWithoutRaw, List<ExifFile> RawsWithoutJpg);

        // How a photo got its measures in a run, as each folder counts them
        internal enum MeasurementType
        {
            [Display(Name = "measured")]
            New,
            [Display(Name = "measured again as changed since")]
            Changed,
            [Display(Name = "measured again as measured an older way")]
            OlderWay,
            [Display(Name = "measured again as asked")]
            Asked,
            [Display(Name = "from the earlier measurements")]
            FromTheEarlier,
            [Display(Name = "found renamed")]
            Renamed,
        }

        // What became of a folder's CSV list, as a run of several folders counts them
        private enum CsvListOutcome
        {
            [Display(Name = "written")]
            Written,
            [Display(Name = "unchanged")]
            Unchanged,
            [Display(Name = "not written")]
            NotWritten,
        }

        // How many of a folder's sidecars had each outcome, by the outcomes' order, and how many of the written ones were made
        private sealed record SidecarCounts(int[] ByOutcome, int Made);

        // A photo's measures in a run, how it got them, the file's entry they replace and the name it had before if it was renamed,
        // or why it couldn't be measured (its entry null then)
        private sealed record PhotoOutcome(MeasurementType How, MeasuredPhoto? Entry, MeasuredPhoto? Earlier, string? RenamedFrom, string? Failure);

        public void RateFolder(DirectoryInfo folder, bool reanalyze, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(folder);
            // Given a JPG or RAW folder itself, its folder of photos is rated, as if given, with the other folder's files, but
            // not the folder above's other subfolders, as Cleanup decides for it
            var files = Common.GetFilesWithOutput(reporter, folder, "*.*", true, token).Concat(folders.FilesOfTheOtherFolder(folder, token))
                .Where(file => !Common.IsHiddenByName(file.Name)).ToList();
            var foldersToRate = FoldersToRate(folders.PhotoFolderOfJpgOrRawFolderGiven(folder) ?? folder, files);
            foreach (var leftOut in foldersToRate)
            {
                WarnOfLeftOut(leftOut.JpgsWithoutRaw, leftOut.Folder, "JPGs without a RAW of the same name, not rated (e.g. crops, panoramas, a phone's photos)", "Not rated, as it has no RAW");
                WarnOfLeftOut(leftOut.RawsWithoutJpg, leftOut.Folder, "RAWs without their JPG, not rated until they're converted", "Not rated, as it has no JPG");
            }
            var toRate = foldersToRate.Where(folderToRate => folderToRate.Photos.Count > 0).ToList();
            if (toRate.Count == 0)
            {
                reporter.Warning($"No photos to rate in {folder.FullName}: a photo to rate is a JPG in the JPG folder ({JpgAndRawFolders.Shown(folders.JpgFolder)}) with its RAW of the same name in the RAW folder ({JpgAndRawFolders.Shown(folders.RawFolder)}).");
                return;
            }
            foreach (var folderToRate in toRate) reporter.Verbose($"Photos to rate in {folderToRate.Folder.FullName}: {folderToRate.Photos.Count}");
            var total = toRate.Sum(folderToRate => folderToRate.Photos.Count);
            var folderCount = $"{toRate.Count} {(toRate.Count == 1 ? "folder" : "folders")}";
            reporter.Status($"Photos to rate: {total}, in {folderCount}");
            var outputs = new List<string>();
            if (settings.CsvList.Write) outputs.Add($"the CSV list, {settings.CsvList.Name} in each folder rated");
            if (settings.XmpSidecars.Write)
                outputs.Add("the RAWs' XMP sidecars" + (settings.XmpSidecars.PoseKeywords ? ", with the poses as keywords" : "") + (settings.XmpSidecars.ReplaceRatings ? ", replacing ratings already set" : ""));
            reporter.Status(outputs.Count > 0 ? $"Outputs: {string.Join("; ", outputs)}" : "Outputs: none turned on in the settings, so the photos are only measured, their levels told");
            var stopwatch = Stopwatch.StartNew();
            var lists = new List<CsvListOutcome?>();
            var sidecars = new List<SidecarCounts>();
            foreach (var folderToRate in toRate)
            {
                var (list, folderSidecars) = MeasureFolder(folderToRate, reanalyze, token);
                lists.Add(list);
                if (folderSidecars != null) sidecars.Add(folderSidecars);
            }
            reporter.Status($"Measuring done: {total} {(total == 1 ? "photo" : "photos")} in {folderCount}", stopwatch.Elapsed);
            if (settings.CsvList.Write && toRate.Count > 1)
                reporter.Status($"CSV lists: {string.Join(", ", Enum.GetValues<CsvListOutcome>().Select(type => (Type: type, Count: lists.Count(list => list == type)))
                    .Where(count => count.Count > 0).Select(count => $"{count.Count} {count.Type.GetDisplayName()}"))}");
            if (settings.XmpSidecars.Write && toRate.Count > 1)
            {
                var totals = new SidecarCounts(Enum.GetValues<XmpSidecar.Outcome>().Select((_, index) => sidecars.Sum(counts => counts.ByOutcome[index])).ToArray(), sidecars.Sum(counts => counts.Made));
                reporter.Status($"XMP sidecars: {Described(totals, true) ?? "none written, as no photo has a rating to write"}");
            }
        }

        // The file a photo's measures come from: its RAW, or its JPG in a folder of JPGs only
        private static FileInfo MeasuredFileOf(PhotoToRate photo) => (photo.Raw ?? photo.Jpg).FileInfo;

        // The content's hash from the file's hash file (the whole file's in an older one), or null if it has none that can be read
        private static string? HashOf(FileInfo file)
        {
            try
            {
                var path = Verify.GetMd5FileName(file);
                if (!File.Exists(path)) return null;
                var hashFile = HashFile.Parse(File.ReadAllText(path));
                return hashFile.ContentHash ?? hashFile.FileHash;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                return null;
            }
        }

        // A photo the file doesn't name may be one renamed since, among those whose file is gone: the same content by the hashes of
        // both, else the same size, last change and shooting time to the hundredth, read from the file's metadata
        private static MeasuredPhoto? FindRenamed(PhotoToRate photo, FileInfo file, string? hash, List<MeasuredPhoto> away)
        {
            if (hash != null && away.FirstOrDefault(entry => entry.Hash == hash) is { } byHash) return byHash;
            var alike = away.Where(entry => (hash == null || entry.Hash == null) && entry.Size == file.Length && entry.LastChange == file.LastWriteTimeUtc && entry.Measures.Taken != null).ToList();
            if (alike.Count == 0) return null;
            try
            {
                var taken = Measuring.ReadTaken(photo.Raw?.FileInfo, photo.Jpg.FileInfo);
                return taken == null ? null : alike.FirstOrDefault(entry => entry.Measures.Taken == taken);
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or MetadataExtractor.ImageProcessingException)
            {
                return null;
            }
        }

        // Each folder's measurements are taken from its file and the rest measured, then the file is written, also when a run is
        // cancelled, with what was measured so far; then it says how its photos were measured, each photo's in the details, and
        // writes the outputs turned on
        private (CsvListOutcome? List, SidecarCounts? Sidecars) MeasureFolder(FolderToRate folderToRate, bool reanalyze, CancellationToken token)
        {
            var folder = folderToRate.Folder;
            List<MeasuredPhoto> earlier;
            bool setAside = false;
            try
            {
                earlier = MeasurementsFile.Read(folder) ?? [];
            }
            catch (NewerMeasurementsFileException exception)
            {
                reporter.Warning($"The measurements in {folder.FullName} are left as they are and its photos aren't rated, as {exception.Message}.");
                return (CsvListOutcome.NotWritten, null);
            }
            catch (InvalidDataException exception)
            {
                var asidePath = MeasurementsFile.SetAside(folder);
                reporter.Warning($"The measurements in {folder.FullName} can't be read, so its photos are measured afresh; the file is kept as {Path.GetFileName(asidePath)}. {exception.Message}");
                earlier = [];
                setAside = true;
            }

            var photos = folderToRate.Photos;
            var outcomes = new PhotoOutcome?[photos.Count];
            var byName = earlier.GroupBy(entry => entry.File, StringComparer.OrdinalIgnoreCase).ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
            var present = photos.Select(photo => MeasuredFileOf(photo).Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var away = earlier.Where(entry => !present.Contains(entry.File)).ToList();
            var toMeasure = new List<(int Index, MeasurementType How, MeasuredPhoto? Earlier, string? Hash)>();
            for (int index = 0; index < photos.Count; index++)
            {
                var file = MeasuredFileOf(photos[index]);
                if (byName.TryGetValue(file.Name, out var entry))
                {
                    var how = HowFor(entry, file, reanalyze, MeasurementType.FromTheEarlier);
                    if (how == MeasurementType.FromTheEarlier) outcomes[index] = new PhotoOutcome(how, entry with { File = file.Name, Gone = null }, entry, null, null);
                    else toMeasure.Add((index, how, entry, null));
                    continue;
                }
                var hash = HashOf(file);
                var renamed = FindRenamed(photos[index], file, hash, away);
                if (renamed == null)
                {
                    toMeasure.Add((index, MeasurementType.New, null, hash));
                    continue;
                }
                away.Remove(renamed);
                var howRenamed = HowFor(renamed, file, reanalyze, MeasurementType.Renamed);
                if (howRenamed == MeasurementType.Renamed) outcomes[index] = new PhotoOutcome(howRenamed, renamed with { File = file.Name, Hash = hash ?? renamed.Hash, Gone = null }, renamed, renamed.File, null);
                else toMeasure.Add((index, howRenamed, renamed, hash));
            }

            int done = 0;
            CsvListOutcome? list = null;
            SidecarCounts? sidecars = null;
            try
            {
                if (toMeasure.Count > 0) reporter.Progress(0, toMeasure.Count);
                // The decoded picture and the maps of its edges take about four times the RAW's size
                Common.ParallelForEachWithinMemory(toMeasure, item => MeasuredFileOf(photos[item.Index]).Length * 4, token,
                    measured => $"Rate cancelled after measuring {measured} of {toMeasure.Count} photos in {folder.FullName}; the measurements so far are kept.",
                    item =>
                    {
                        var photo = photos[item.Index];
                        var file = MeasuredFileOf(photo);
                        try
                        {
                            var measures = Measuring.Measure(photo.Raw?.FileInfo, photo.Jpg.FileInfo);
                            var measuredPhoto = new MeasuredPhoto(file.Name, file.Length, file.LastWriteTimeUtc, item.Hash ?? HashOf(file), DateTime.UtcNow, Measuring.Version, null, null, measures, item.Earlier?.Outputs);
                            outcomes[item.Index] = new PhotoOutcome(item.How, measuredPhoto, item.Earlier, null, null);
                        }
                        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or ImageFormatException or MetadataExtractor.ImageProcessingException)
                        {
                            outcomes[item.Index] = new PhotoOutcome(item.How, null, null, null, exception.Message);
                        }
                        reporter.Progress(Interlocked.Increment(ref done), toMeasure.Count);
                    });
            }
            finally
            {
                var kept = WriteMeasurements(folder, earlier, outcomes, present, setAside, out var newlyGone);
                if (!token.IsCancellationRequested)
                {
                    ReportMeasurements(folderToRate, outcomes, newlyGone);
                    var (found, levels) = ReportPosesAndLevels(folderToRate, outcomes, token);
                    if (settings.CsvList.Write) list = WriteCsvList(folderToRate, outcomes, found, levels);
                    if (settings.XmpSidecars.Write) sidecars = WriteXmpSidecars(folderToRate, outcomes, found, levels, kept, token);
                }
            }
            return (list, sidecars);
        }

        // How a photo of the file gets its measures: again when asked, when its file changed since or when it was measured an
        // older way, else from the file
        private static MeasurementType HowFor(MeasuredPhoto entry, FileInfo file, bool reanalyze, MeasurementType unchanged)
        {
            if (reanalyze) return MeasurementType.Asked;
            if (entry.Size != file.Length || entry.LastChange != file.LastWriteTimeUtc) return MeasurementType.Changed;
            return entry.MeasuringVersion != Measuring.Version ? MeasurementType.OlderWay : unchanged;
        }

        // The measured photos, those taken from the file and the rest of the file's, the ones whose file is gone marked with the
        // time they were found so; a photo that came back loses its mark. Only written when something changed, so an unchanged
        // folder's file keeps its date. The photos as written, or as they would have been.
        private static List<MeasuredPhoto> WriteMeasurements(DirectoryInfo folder, List<MeasuredPhoto> earlier, PhotoOutcome?[] outcomes, HashSet<string> present, bool setAside, out int newlyGone)
        {
            var now = DateTime.UtcNow;
            var superseded = outcomes.Where(outcome => outcome?.Entry != null && outcome.Earlier != null).Select(outcome => outcome!.Earlier!).ToHashSet(ReferenceEqualityComparer.Instance);
            var kept = outcomes.Where(outcome => outcome?.Entry != null).Select(outcome => outcome!.Entry!).ToList();
            int gone = 0, cameBack = 0;
            foreach (var entry in earlier.Where(entry => !superseded.Contains(entry)))
            {
                if (present.Contains(entry.File))
                {
                    if (entry.Gone != null) cameBack++;
                    kept.Add(entry with { Gone = null });
                }
                else if (entry.Gone == null)
                {
                    gone++;
                    kept.Add(entry with { Gone = now });
                }
                else
                    kept.Add(entry);
            }
            newlyGone = gone;
            bool changed = setAside || gone > 0 || cameBack > 0 || outcomes.Any(outcome => outcome?.Entry != null
                && (outcome.How != MeasurementType.FromTheEarlier || outcome.Earlier!.Gone != null || outcome.Earlier.File != outcome.Entry.File));
            if (changed && (kept.Count > 0 || earlier.Count > 0)) MeasurementsFile.Write(folder, kept);
            return kept;
        }

        private void ReportMeasurements(FolderToRate folderToRate, PhotoOutcome?[] outcomes, int newlyGone)
        {
            var photos = folderToRate.Photos;
            var folder = folderToRate.Folder.FullName;
            var counts = Enum.GetValues<MeasurementType>().Select(how => (How: how, Count: outcomes.Count(outcome => outcome?.Entry != null && outcome.How == how)))
                .Where(count => count.Count > 0).Select(count => $"{count.Count} {count.How.GetDisplayName()}").ToList();
            if (counts.Count > 0) reporter.Info($"Measurements of the {photos.Count} {(photos.Count == 1 ? "photo" : "photos")} in {folder}: {string.Join(", ", counts)}");

            var measures = outcomes.Select(outcome => outcome?.Entry?.Measures).ToList();
            var places = new List<string>();
            foreach (var part in new[] { TrackedPart.Eye, TrackedPart.Face, TrackedPart.Head, TrackedPart.Body })
                places.Add($"{part.GetDisplayName()} in {measures.Count(measure => measure?.Place is { TracksAPart: true, TrackedBox: not null } place && place.Tracked == part)}");
            places.Add($"the AF points in focus in {measures.Count(measure => measure?.Points != null)}");
            places.Add($"the AF area in {measures.Count(measure => measure?.Place?.Box != null && measure.Place is not { TracksAPart: true, TrackedBox: not null } && measure.Points == null)}");
            places.Add($"none in {measures.Count(measure => measure?.Place?.Box == null)}");
            reporter.Info($"AF places of the {photos.Count} {(photos.Count == 1 ? "photo" : "photos")} in {folder}: {string.Join(", ", places.Where(place => !place.EndsWith(" in 0", StringComparison.Ordinal)))}");

            var fewEdges = measures.Count(measure => measure?.Place?.Box != null && measure.Sharpness?.Steepness == null);
            if (fewEdges > 0) reporter.Info($"Photos with too few clear edges at their AF place for a sharpness value: {fewEdges} in {folder}");
            if (newlyGone > 0) reporter.Info($"Photos gone since they were measured: {newlyGone} in {folder}");
            var unreadable = measures.Count(measure => measure?.PlaceUnreadable == true);
            if (unreadable > 0) reporter.Warning($"RAWs whose AF place can't be read: {unreadable} in {folder}");
            var failed = outcomes.Count(outcome => outcome?.Failure != null);
            if (failed > 0) reporter.Warning($"Photos that can't be measured: {failed} in {folder}");

            for (int index = 0; index < photos.Count; index++)
            {
                var outcome = outcomes[index];
                var photo = photos[index];
                if (outcome?.Failure != null)
                    reporter.Verbose($"Can't measure {MeasuredFileOf(photo).FullName}: {outcome.Failure}");
                if (outcome?.Entry?.Measures is not { } measure) continue;
                if (measure.PlaceUnreadable)
                    reporter.Verbose($"Can't read the AF place of {MeasuredFileOf(photo).FullName}: {measure.WhyNoPlace}");
                else if (measure.Place?.Box is { } box)
                    reporter.Verbose($"AF place of {photo.Jpg.FullName}: {Described(measure.Place, box, measure.Points)}");
                else
                    reporter.Verbose($"No AF place for {photo.Jpg.FullName}: {measure.WhyNoPlace}");
                var how = outcome.How.GetDisplayName() + (outcome.RenamedFrom != null ? $" from {outcome.RenamedFrom}" : "");
                reporter.Verbose($"Measures of {photo.Jpg.FullName}, {how}: {Described(measure)}");
            }
        }

        // Each folder's poses and movements, and its levels, how many of each and of the photos without one why, each photo's in
        // the details; worked out from the measurements in every run, so a changed setting counts at once
        private (PosesFound Found, List<PhotoLevel?> Levels) ReportPosesAndLevels(FolderToRate folderToRate, PhotoOutcome?[] outcomes, CancellationToken token)
        {
            var photos = folderToRate.Photos;
            var folder = folderToRate.Folder.FullName;
            var measures = outcomes.Select(outcome => outcome?.Entry?.Measures).ToList();
            var levels = measures.Select(measure => measure != null ? Levels.Of(measure, settings) : null).ToList();
            PosesFound found;
            try
            {
                found = Poses.Find(measures, levels, settings, token);
            }
            catch (OperationCanceledException)
            {
                throw new OperationCanceledException($"Rate cancelled while finding the poses in {folder}; its measurements are kept.");
            }
            for (int index = 0; index < photos.Count; index++)
                if (found.Photos[index]?.Best != null) levels[index] = levels[index]! with { Level = Level.Best };

            int measured = found.Photos.Count(photo => photo != null);
            var poseSizes = found.Photos.OfType<PhotoInPoses>().GroupBy(photo => photo.Pose).Select(pose => pose.Count()).ToList();
            var movementsText = found.Movements.Count == 0 ? "no movement"
                : $"{found.Movements.Count} {(found.Movements.Count == 1 ? "movement" : "movements")}, of {AutofocusReaders.ListOf(found.Movements.Select(movement => movement.Photos.Length.ToString(CultureInfo.InvariantCulture)).ToList())} photos";
            if (found.PoseCount > 0)
            {
                int largest = poseSizes.Max(), single = poseSizes.Count(size => size == 1);
                var posesText = found.PoseCount == 1 ? (largest == 1 ? "1 pose of a single photo" : $"1 pose of {largest} photos")
                    : largest == 1 ? $"{found.PoseCount} poses, each of a single photo"
                    : single == 0 ? $"{found.PoseCount} poses, the largest of {largest} photos"
                    : $"{found.PoseCount} poses, {single} of them of a single photo, the largest of {largest}";
                reporter.Info($"Poses of the {measured} {(measured == 1 ? "photo" : "photos")} measured in {folder}: {posesText}; {movementsText}");
            }
            for (int number = 0; number < found.Movements.Count; number++)
            {
                var movement = found.Movements[number];
                reporter.Verbose($"Movement {number + 1} in {folder}: {movement.Photos.Length} photos in {movement.Seconds.ToString("0.0", CultureInfo.InvariantCulture)} s, from {photos[movement.Photos[0]].Jpg.Name} to {photos[movement.Photos[^1]].Jpg.Name}");
            }

            var counts = Enum.GetValues<Level>().Select(level => (Level: level, Count: levels.Count(photoLevel => photoLevel?.Level == level))).Where(count => count.Count > 0)
                .Select(count => $"{count.Count} {count.Level.GetDisplayName()}" + (count.Level == Level.Sharp && levels.Count(photoLevel => photoLevel is { Level: Level.Sharp, VerySharp: true }) is > 0 and var verySharp ? $" ({verySharp} of them very sharp)" : "")).ToList();
            var whyNone = Enum.GetValues<WhyNoLevel>().Select(why => (Why: why, Count: levels.Count(photoLevel => photoLevel?.WhyNone == why))).Where(count => count.Count > 0)
                .Select(count => $"{count.Count} {count.Why.GetDisplayName()}").ToList();
            if (whyNone.Count > 0) counts.Add($"{levels.Count(photoLevel => photoLevel?.WhyNone != null)} without a level ({string.Join(", ", whyNone)})");
            var notMeasured = levels.Count(photoLevel => photoLevel == null);
            if (notMeasured > 0) counts.Add($"{notMeasured} not measured");
            reporter.Info($"Levels of the {photos.Count} {(photos.Count == 1 ? "photo" : "photos")} in {folder}: {string.Join(", ", counts)}");
            for (int index = 0; index < photos.Count; index++)
            {
                if (levels[index] is not { } photoLevel || found.Photos[index] is not { } inPoses) continue;
                var where = $"pose {inPoses.Pose}" + (inPoses.Movement is { } movement ? $", movement {movement}" : "");
                if (inPoses.Best is { } best)
                    reporter.Verbose($"Level of {photos[index].Jpg.FullName}: Best, {BestDescribed(best)}, {where} ({photoLevel.Reason})");
                else if (photoLevel.Level is { } level)
                    reporter.Verbose($"Level of {photos[index].Jpg.FullName}: {level.GetDisplayName()}{(photoLevel.VerySharp ? ", very sharp" : "")}, {where} ({photoLevel.Reason})");
                else
                    reporter.Verbose($"No level for {photos[index].Jpg.FullName}, {where}: {photoLevel.Reason}");
            }
            return (found, levels);
        }

        // Once the poses are found, so a run cancelled before leaves the old list; one that can't be written is an error, as the
        // measurements are kept, and the run goes on with the next folders
        private CsvListOutcome WriteCsvList(FolderToRate folderToRate, PhotoOutcome?[] outcomes, PosesFound found, List<PhotoLevel?> levels)
        {
            var photos = folderToRate.Photos;
            var rows = new List<CsvList.Row>();
            for (int index = 0; index < photos.Count; index++)
            {
                if (outcomes[index]?.Entry?.Measures is not { } measures || found.Photos[index] is not { } inPoses || levels[index] is not { } photoLevel) continue;
                var sharpness = photoLevel.Level != null ? Levels.ThousandthsOf(measures.Sharpness!.Steepness!.Value) : (int?)null;
                rows.Add(new CsvList.Row(Path.GetFileNameWithoutExtension(photos[index].Jpg.Name), MeasuredAtOf(measures), sharpness, inPoses.Pose, inPoses.Movement, photoLevel.Level, photoLevel.WhyNone));
            }
            var folder = folderToRate.Folder.FullName;
            var name = settings.CsvList.Name;
            try
            {
                if (!CsvList.Write(folderToRate.Folder, name, CsvList.ContentOf(rows)))
                {
                    reporter.Info($"CSV list unchanged in {folder}: {name}");
                    return CsvListOutcome.Unchanged;
                }
                reporter.Info($"CSV list written in {folder}: {name}, {rows.Count} {(rows.Count == 1 ? "photo" : "photos")}");
                return CsvListOutcome.Written;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                reporter.Error($"Can't write the CSV list {Path.Combine(folder, name)}: {exception.Message} Close it if it's open, e.g. in Excel, and rate the folder again, which takes seconds, as its measurements are kept.");
                return CsvListOutcome.NotWritten;
            }
        }

        // Once the levels are known, each RAW's sidecar gets its level's rating, and its pose as keywords if turned on, several at a
        // time, as the NAS answers many small requests at once better than one after another; what each got is noted with the
        // measurements, also when the run is cancelled meanwhile, so the next run knows Rate's own. A photo that can't be measured
        // is left alone.
        private SidecarCounts? WriteXmpSidecars(FolderToRate folderToRate, PhotoOutcome?[] outcomes, PosesFound found, List<PhotoLevel?> levels, List<MeasuredPhoto> kept, CancellationToken token)
        {
            var photos = folderToRate.Photos;
            var folder = folderToRate.Folder.FullName;
            if (photos.All(photo => photo.Raw == null))
            {
                reporter.Info($"No XMP sidecars in {folder}, as it has no RAWs: they're written for the RAWs only");
                return null;
            }
            // Each RAW folder's sidecars in any letter case, hidden ones too, the name's own first, as Linux may have both a.xmp and
            // a.XMP; compared here, as Windows matches "*.xmp" in a folder that tells the cases apart in its letter case only
            var sidecarsThere = photos.Select(photo => photo.Raw?.DirectoryName).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)
                .SelectMany(directory => Directory.EnumerateFiles(directory, "*", new EnumerationOptions { AttributesToSkip = 0 }))
                .Where(path => path.EndsWith(".xmp", StringComparison.OrdinalIgnoreCase)).ToLookup(path => path, StringComparer.OrdinalIgnoreCase);
            var keywordsOf = settings.XmpSidecars.PoseKeywords ? KeywordsOf(found) : null;
            var paths = new string?[photos.Count];
            var results = new XmpSidecar.Result?[photos.Count];
            var noted = new MeasuredPhoto?[photos.Count];
            try
            {
                Parallel.For(0, photos.Count, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = token }, index =>
                {
                    if (photos[index].Raw is not { } raw || outcomes[index]?.Entry is not { } entry) return;
                    var path = Path.Combine(raw.DirectoryName!, XmpSidecar.NameOf(raw.Name));
                    var existing = sidecarsThere[path].OrderBy(there => there != path).ThenBy(there => there, StringComparer.Ordinal).FirstOrDefault();
                    var rating = levels[index]?.Level is { } level ? settings.XmpSidecars.Ratings.Of(level) : null;
                    var note = MeasurementsFile.NoteOf<XmpSidecar.Note>(entry, XmpSidecar.NoteName);
                    paths[index] = existing ?? path;
                    results[index] = XmpSidecar.Update(existing ?? path, existing != null, rating, note, settings.XmpSidecars.ReplaceRatings, keywordsOf?[index]);
                    if (results[index]!.Note != note) noted[index] = MeasurementsFile.WithNote(entry, XmpSidecar.NoteName, results[index]!.Note);
                });
            }
            catch (OperationCanceledException)
            {
                throw new OperationCanceledException($"Rate cancelled while writing the XMP sidecars in {folder}; what was written so far is noted with its measurements.");
            }
            finally
            {
                var replaced = new Dictionary<MeasuredPhoto, MeasuredPhoto>(ReferenceEqualityComparer.Instance);
                for (int index = 0; index < photos.Count; index++)
                    if (noted[index] is { } photo) replaced[outcomes[index]!.Entry!] = photo;
                if (replaced.Count > 0) MeasurementsFile.Write(folderToRate.Folder, kept.Select(entry => replaced.GetValueOrDefault(entry, entry)));
            }

            var counts = new SidecarCounts(Enum.GetValues<XmpSidecar.Outcome>().Select(outcome => results.Count(result => result?.Counted == outcome)).ToArray(),
                results.Count(result => result is { Counted: XmpSidecar.Outcome.Written, Made: true }));
            if (Described(counts, false) is { } described)
                reporter.Info($"XMP sidecars in {folder}: {described}");
            else if (results.All(result => result?.Counted == null))
                reporter.Info($"XMP sidecars in {folder}: none written, as none of its photos has a rating to write");
            for (int index = 0; index < photos.Count; index++)
            {
                if (results[index] is not { Counted: { } outcome } result) continue;
                reporter.Verbose(outcome switch
                {
                    XmpSidecar.Outcome.CantRead => $"Can't read the XMP sidecar {paths[index]}: {result.Failure}",
                    XmpSidecar.Outcome.CantWrite => $"Can't write the XMP sidecar {paths[index]}: {result.Failure}",
                    _ => $"Sidecar of {photos[index].Raw!.FullName}: " + SidecarDescribed(result, levels[index]?.Level, keywordsOf?[index],
                        MeasurementsFile.NoteOf<XmpSidecar.Note>(outcomes[index]!.Entry!, XmpSidecar.NoteName)?.Before),
                });
            }
            var unreadable = counts.ByOutcome[(int)XmpSidecar.Outcome.CantRead];
            if (unreadable > 0) reporter.Warning($"XMP sidecars that can't be read, left alone: {unreadable} in {folder}");
            var unwritten = counts.ByOutcome[(int)XmpSidecar.Outcome.CantWrite];
            if (unwritten > 0)
            {
                var first = Array.FindIndex(results, result => result?.Outcome == XmpSidecar.Outcome.CantWrite);
                reporter.Error($"XMP sidecars that can't be written: {unwritten} in {folder}, e.g. {Path.GetFileName(paths[first])}: {results[first]!.Failure} Rate the folder again once they can be written, which takes seconds, as its measurements are kept.");
            }
            return counts;
        }

        // Each photo's pose and movement under the keywords' parent, numbered with as many digits as the folder has poses and
        // movements, so they sort right in a keyword list, as programs put "Pose 10" before "Pose 2"
        internal static List<string>?[] KeywordsOf(PosesFound found)
        {
            var poseFormat = new string('0', found.PoseCount.ToString(CultureInfo.InvariantCulture).Length);
            var movementFormat = new string('0', found.Movements.Count.ToString(CultureInfo.InvariantCulture).Length);
            return found.Photos.Select(photo => photo == null ? null
                : new List<string> { $"{XmpSidecar.Parent}|Pose {photo.Pose.ToString(poseFormat, CultureInfo.InvariantCulture)}" }
                    .Concat(photo.Movement is { } movement ? [$"{XmpSidecar.Parent}|Movement {movement.ToString(movementFormat, CultureInfo.InvariantCulture)}"] : []).ToList()).ToArray();
        }

        // What became of a photo's sidecar, its rating's part and its keywords', sharing their ending when they have the same:
        // e.g. "2 stars (Sharp), Pose 012, Movement 03, in a new sidecar", "4 stars kept, as set by hand, rather than 2 stars
        // (Sharp); Pose 012, written", "Pose 015, in place of Pose 012"
        private string SidecarDescribed(XmpSidecar.Result result, Level? level, List<string>? keywords, string? before)
        {
            if (result.Deleted) return "put back as it was before, no sidecar, so it's deleted";
            var ratingText = level is { } shown ? $"{XmpRatings.WordsOf(settings.XmpSidecars.Ratings.Of(shown))} ({shown.GetDisplayName()})" : "";
            var written = result.Made ? "in a new sidecar" : "written";
            (string Text, string? Ending)? rating = result.Outcome switch
            {
                XmpSidecar.Outcome.Written => (ratingText, written),
                XmpSidecar.Outcome.Unchanged => (ratingText, "unchanged"),
                XmpSidecar.Outcome.Replaced => ($"{ratingText}, replacing {WordsOfWritten(result.Was)}", null),
                XmpSidecar.Outcome.KeptAsSetByHand => ($"{WordsOfWritten(result.Was)} kept, as set by hand, rather than {ratingText}", null),
                XmpSidecar.Outcome.PutBack => ($"put back as it was before, {WordsOfWritten(before)}", null),
                _ => null,
            };
            var leaves = string.Join(", ", (keywords ?? []).Select(XmpSidecar.LeafOf));
            (string Text, string? Ending)? keywordsPart = result.Keywords switch
            {
                XmpSidecar.KeywordStep.Written => (leaves, written),
                XmpSidecar.KeywordStep.Unchanged => (leaves, "unchanged"),
                XmpSidecar.KeywordStep.Replaced => ($"{leaves}, in place of {result.KeywordsWere}", null),
                XmpSidecar.KeywordStep.TakenOut => ($"{result.KeywordsWere} taken out", null),
                _ => null,
            };
            var parts = new[] { rating, keywordsPart }.OfType<(string Text, string? Ending)>().ToList();
            if (parts.Count == 2 && parts[0].Ending is { } shared && parts[1].Ending == shared) return $"{parts[0].Text}, {parts[1].Text}, {shared}";
            return string.Join("; ", parts.Select(part => part.Ending == null ? part.Text : $"{part.Text}, {part.Ending}"));
        }

        // E.g. "812 written (120 new), 300 unchanged, 25 kept as set by hand, 3 put back", the ones that failed only if asked, as
        // a folder tells them on their own; null if none
        private static string? Described(SidecarCounts counts, bool withFailures)
        {
            var parts = Enum.GetValues<XmpSidecar.Outcome>().Where(outcome => withFailures || outcome is not (XmpSidecar.Outcome.CantRead or XmpSidecar.Outcome.CantWrite))
                .Where(outcome => counts.ByOutcome[(int)outcome] > 0)
                .Select(outcome => $"{counts.ByOutcome[(int)outcome]} {outcome.GetDisplayName()}" + (outcome == XmpSidecar.Outcome.Written && counts.Made > 0 ? $" ({counts.Made} new)" : "")).ToList();
            return parts.Count > 0 ? string.Join(", ", parts) : null;
        }

        // A rating as a sidecar has it, in the words of the ratings' choices: e.g. "4 stars", "rejected", "no rating"
        internal static string WordsOfWritten(string? rating) =>
            rating == null ? XmpRatings.WordsOf(0).ToLowerInvariant()
            : int.TryParse(rating, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value >= XmpRatings.Lowest && value <= XmpRatings.Highest ? XmpRatings.WordsOf(value).ToLowerInvariant()
            : $"rating {rating}";

        // Where the sharpness was measured, as the levels take it, in the words of the AF places' counts
        internal static string? MeasuredAtOf(PhotoMeasures measures) =>
            measures.Place is not { } place || measures.Sharpness == null ? null
            : place is { TracksAPart: true, TrackedBox: not null } ? place.Tracked.GetDisplayName()
            : measures.Points != null ? "the AF points in focus" : "the AF area";

        // E.g. "one of the 3 sharpest of its movement, each of another pose"
        private string BestDescribed(BestType best) => best == BestType.OneOfTheSharpestOfTheMovement
            ? $"one of the {settings.Movements.BestPerMovement} sharpest of its movement, each of another pose" : best.GetDisplayName();

        // E.g. "sharpness 310 in the 128-pixel square at the eye, centred at 4120, 2210; brightness 142 of 255 there; 1/1000 s,
        // f/4, ISO 1600, 600 mm"
        internal static string Described(PhotoMeasures measures)
        {
            ArgumentNullException.ThrowIfNull(measures);
            var parts = new List<string>();
            if (measures.Place is { } place && measures.Sharpness is { } sharpness)
            {
                var where = place is { TracksAPart: true, TrackedBox: not null }
                    ? place.Tracked == TrackedPart.Eye ? $"in the {Measuring.SquareSize}-pixel square at the eye" : $"at the sharpest spot of {place.Tracked.GetDisplayName()}"
                    : measures.Points is { } points ? $"at the AF points in focus ({SquaresDescribed(points)})" : "at the AF area's centre";
                var value = sharpness.Steepness is { } steepness ? $"sharpness {Levels.ThousandthsOf(steepness)}" : "too few clear edges for a sharpness value";
                parts.Add($"{value} {where}, centred at {sharpness.CentreX}, {sharpness.CentreY}");
            }
            if (measures.Light is { } light) parts.Add($"brightness {light.Median:0} of 255 there");
            var exposure = new List<string>();
            if (measures.Exposure.ExposureTime is { } time) exposure.Add(time >= 1 ? $"{time:0.#} s" : $"1/{Math.Round(1 / time):0} s");
            if (measures.Exposure.FNumber is { } fNumber) exposure.Add($"f/{fNumber:0.#}");
            if (measures.Exposure.Iso is { } iso) exposure.Add($"ISO {iso}");
            if (measures.Exposure.FocalLength is { } focalLength) exposure.Add($"{focalLength:0.#} mm");
            if (exposure.Count > 0) parts.Add(string.Join(", ", exposure));
            return parts.Count > 0 ? string.Join("; ", parts) : "nothing to tell";
        }

        // E.g. "the median of the sharpest 3 of 16 squares"
        private static string SquaresDescribed(PointsMeasure points)
        {
            var squares = $"{points.Squares} {(points.Squares == 1 ? "square" : "squares")}";
            return points.Sharpest.Length switch
            {
                0 => $"none of {squares} with enough clear edges",
                1 => $"the 1 of {squares} with enough clear edges",
                2 => $"the average of the 2 of {squares} with enough clear edges",
                _ => $"the median of the sharpest 3 of {squares}",
            };
        }

        // E.g. "the eye, 156×156 pixels centred at 4956, 3101 (an animal; Flexible Zone AF 3, continuous AF)", or "12 AF points
        // in focus, within 2340×1384 pixels centred at 4100, 2900 (nothing tracked; Whole Area AF, single AF)"
        private static string Described(AutofocusPlace place, AutofocusBox box, PointsMeasure? points)
        {
            var what = place is { TracksAPart: true, TrackedBox: not null } ? place.Tracked.GetDisplayName()
                : points == null ? "the AF area" : points.Points == 1 ? "the AF point in focus" : $"{points.Points} AF points in focus, within";
            var tracking = new List<string>();
            if (place.Subject is not (DetectedSubject.NotRecorded or DetectedSubject.Nothing)) tracking.Add(place.Subject.GetDisplayName());
            if (place.Tracked == TrackedPart.Nothing) tracking.Add("nothing tracked");
            var settings = new List<string>();
            if (place.AreaMode != null) settings.Add(place.AreaMode);
            if (place.FocusMode != FocusMode.NotRecorded) settings.Add(place.FocusMode.GetDisplayName());
            var details = string.Join("; ", new[] { string.Join(", ", tracking), string.Join(", ", settings) }.Where(part => part.Length > 0));
            return $"{what}, {box.Width}×{box.Height} pixels centred at {box.CentreX}, {box.CentreY}{(details.Length > 0 ? $" ({details})" : "")}";
        }

        private void WarnOfLeftOut(List<ExifFile> files, DirectoryInfo folder, string what, string why)
        {
            if (files.Count == 0) return;
            reporter.Warning($"{what}: {files.Count} in {folder.FullName}");
            foreach (var file in files) reporter.Verbose($"{why}: {file.FullName}");
        }

        // Each folder of photos in the listing, the folder and those below: its JPGs are in its JPG folder and its RAWs in its RAW
        // folder, paired by their names without the extension, in any letter case. One with a photo is rated with its own; one
        // with RAWs only says they aren't rated (an empty list of photos); one with JPGs only isn't rated, e.g. a resized copy's,
        // unless it's the folder given, whose JPGs are rated then. The paths are compared in any letter case, as the
        // listings' are.
        internal List<FolderToRate> FoldersToRate(DirectoryInfo folder, List<ExifFile> files)
        {
            ArgumentNullException.ThrowIfNull(folder);
            ArgumentNullException.ThrowIfNull(files);
            var jpgsByPhotoFolder = files.Where(file => Raw.IsJpg(file.Name)).ToLookup(file => folders.PhotoFolderOfJpgFolder(file.Directory)?.FullName, StringComparer.OrdinalIgnoreCase);
            var rawsByPhotoFolder = files.Where(file => RawContent.CanRead(file.Name)).ToLookup(file => folders.PhotoFolderOfRawFolder(file.Directory)?.FullName, StringComparer.OrdinalIgnoreCase);
            var given = Path.TrimEndingDirectorySeparator(folder.FullName);
            var foldersToRate = new List<FolderToRate>();
            foreach (var photoFolder in jpgsByPhotoFolder.Select(jpgs => jpgs.Key).Concat(rawsByPhotoFolder.Select(raws => raws.Key)).OfType<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
            {
                var jpgs = jpgsByPhotoFolder[photoFolder].ToList();
                var raws = rawsByPhotoFolder[photoFolder].ToList();
                var rawsByName = raws.ToLookup(raw => Path.GetFileNameWithoutExtension(raw.Name), StringComparer.OrdinalIgnoreCase);
                var jpgNames = jpgs.Select(jpg => Path.GetFileNameWithoutExtension(jpg.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var photos = jpgs.Where(jpg => rawsByName.Contains(Path.GetFileNameWithoutExtension(jpg.Name)))
                    .Select(jpg => new PhotoToRate(jpg, rawsByName[Path.GetFileNameWithoutExtension(jpg.Name)].First())).ToList();
                var rawsWithoutJpg = raws.Where(raw => !jpgNames.Contains(Path.GetFileNameWithoutExtension(raw.Name))).ToList();
                if (photos.Count > 0)
                    foldersToRate.Add(new FolderToRate(new DirectoryInfo(photoFolder), photos, jpgs.Where(jpg => !rawsByName.Contains(Path.GetFileNameWithoutExtension(jpg.Name))).ToList(), rawsWithoutJpg));
                else if (raws.Count > 0)
                    foldersToRate.Add(new FolderToRate(new DirectoryInfo(photoFolder), [], [], rawsWithoutJpg));
                else if (string.Equals(photoFolder, given, StringComparison.OrdinalIgnoreCase))
                    foldersToRate.Add(new FolderToRate(new DirectoryInfo(photoFolder), jpgs.Select(jpg => new PhotoToRate(jpg, null)).ToList(), [], []));
            }
            return foldersToRate;
        }
    }
}
