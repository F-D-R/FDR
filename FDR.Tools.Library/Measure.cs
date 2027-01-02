using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.ML.OnnxRuntime;
using SixLabors.ImageSharp;

namespace FDR.Tools.Library
{
    // Measure's plan is in docs/analysis.md, built step by step
    public sealed class Measure
    {
        // The Measure page's name of -force, for the messages that tell of it
        public const string MeasureAgainName = "Measure again";
        private static readonly string measureAgainOption = $"\"{MeasureAgainName}\" ({CommandLine.NameOf(CommandLineOption.Force)})";

        private readonly IReporter reporter;
        private readonly Platform platform;
        private readonly JpgAndRawFolders folders;
        private readonly RateSettings settings;

        // What the run takes, given by the command line from the configurations file and by the Measure page as changed for one run:
        // it never reads the configurations file itself
        public Measure(IReporter reporter, Platform platform, JpgAndRawFolders folders, RateSettings settings)
        {
            ArgumentNullException.ThrowIfNull(reporter);
            ArgumentNullException.ThrowIfNull(platform);
            ArgumentNullException.ThrowIfNull(folders);
            ArgumentNullException.ThrowIfNull(settings);
            this.reporter = reporter;
            this.platform = platform;
            this.folders = folders;
            this.settings = settings;
        }

        // The system's answers, or a test's own: whether FastStone runs, the network drives mapped on the computer, and the time
        // a folder added to FastStone's list was last opened
        internal Func<bool> FastStoneRuns { get; init; } = FastStoneDatabase.ProgramRuns;

        internal Func<IReadOnlyList<(string Drive, string Share)>> MappedDrives { get; init; } = FastStoneDatabase.MappedDrives;

        internal Func<DateTime> Now { get; init; } = () => DateTime.Now;

        internal GraphicsCards GraphicsCards { get; init; } = GraphicsCards.OfThisComputer;

        // A photo: its RAW, which is measured, null in a folder of JPGs only, whose JPG is measured; the JPG of the RAW's name, null
        // when it was deleted; and the RAW's other JPGs, the modified ones. It has a JPG at least, and is named by its own one, else
        // by its RAW.
        internal sealed record PhotoToMeasure(ExifFile? Jpg, ExifFile? Raw, List<ExifFile> OtherJpgs)
        {
            internal ExifFile Shown => Jpg ?? Raw!;
        }

        // A folder of photos to measure, and what it leaves out: the JPGs without a RAW (a phone's photos, panoramas) and the RAWs
        // without a JPG (not converted yet)
        internal sealed record FolderToMeasure(DirectoryInfo Folder, List<PhotoToMeasure> Photos, List<ExifFile> JpgsWithoutRaw, List<ExifFile> RawsWithoutJpg);

        // How a photo got its measures in a run, as each folder counts them
        internal enum MeasurementType
        {
            [Display(Name = "measured")]
            New,
            [Display(Name = "measured again as changed since")]
            Changed,
            [Display(Name = "measured again as measured an older way")]
            OlderWay,
            [Display(Name = "measured again with the AI model")]
            WithTheModel,
            [Display(Name = "measured again to look for other heads")]
            ForOtherHeads,
            [Display(Name = "measured again with the newer AI model")]
            OfAnOlderModel,
            [Display(Name = "from the earlier measurements")]
            FromTheEarlier,
            [Display(Name = "found renamed")]
            Renamed,
        }

        // What became of a folder's Excel list, as a run of several folders counts them
        private enum ExcelListOutcome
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

        // How many of a folder's files had each outcome of FastStone's marks, by the outcomes' order
        private sealed record MarkCounts(int[] ByOutcome);

        // A photo's measures in a run, how it got them, the file's entry they replace and the name it had before if it was renamed,
        // or why it couldn't be measured (its entry null then)
        private sealed record PhotoOutcome(MeasurementType How, MeasuredPhoto? Entry, MeasuredPhoto? Earlier, string? RenamedFrom, string? Failure);

        // How many of a folder's photos have an older AI model's measurements, how many a newer one's, and how many were measured again
        // for being an older one's
        private sealed record OtherModelCounts(int Older, int Newer, int MeasuredAgain);

        // A folder's measurements as they're written: the photos', those gone too, and the heads' comparisons
        private sealed record KeptMeasurements(List<MeasuredPhoto> Photos, List<HeadLikeness> Heads);

        // The photos an older AI model measured are measured again only when asked, as that can take hours; all the others would get
        // the measures they have
        public void MeasureFolder(DirectoryInfo folder, bool measureAgain, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(folder);
            // Given a JPG or RAW folder itself, its folder of photos is measured, as if given, with the other folder's files, but
            // not the folder above's other subfolders, as Cleanup decides for it
            var files = Common.GetFilesWithOutput(reporter, folder, "*.*", true, token).Concat(folders.FilesOfTheOtherFolder(folder, token))
                .Where(file => !Common.IsHiddenByName(file.Name)).ToList();
            var foldersToMeasure = FoldersToMeasure(folders.PhotoFolderOfJpgOrRawFolderGiven(folder) ?? folder, files);
            foreach (var folderToMeasure in foldersToMeasure)
            {
                WarnOfLeftOut(folderToMeasure.JpgsWithoutRaw, folderToMeasure.Folder, "JPGs without a RAW, not measured (e.g. a phone's photos, panoramas)", "Not measured, as it has no RAW");
                WarnOfLeftOut(folderToMeasure.RawsWithoutJpg, folderToMeasure.Folder, "RAWs without their JPG, not measured until they're converted", "Not measured, as it has no JPG");
                foreach (var photo in folderToMeasure.Photos.Where(photo => photo.Jpg == null))
                    reporter.Verbose($"Its own JPG is gone, but it's measured, as a modified one is there: {photo.Raw!.FullName} ({string.Join(", ", photo.OtherJpgs.Select(jpg => jpg.Name))})");
            }
            var foldersWithPhotos = foldersToMeasure.Where(folderToMeasure => folderToMeasure.Photos.Count > 0).ToList();
            if (foldersWithPhotos.Count == 0)
            {
                reporter.Warning($"No photos to measure in {folder.FullName}: a photo to measure is a RAW in the RAW folder ({JpgAndRawFolders.Shown(folders.RawFolder)}) with its JPG, also a modified one, in the JPG folder ({JpgAndRawFolders.Shown(folders.JpgFolder)}).");
                return;
            }
            foreach (var folderToMeasure in foldersWithPhotos) reporter.Verbose($"Photos to measure in {folderToMeasure.Folder.FullName}: {folderToMeasure.Photos.Count}");
            var total = foldersWithPhotos.Sum(folderToMeasure => folderToMeasure.Photos.Count);
            var folderCount = $"{foldersWithPhotos.Count} {(foldersWithPhotos.Count == 1 ? "folder" : "folders")}";
            reporter.Status($"Photos to measure: {total}, in {folderCount}");
            var outputs = new List<string>();
            if (settings.ExcelList.Write) outputs.Add($"the Excel list, {settings.ExcelList.Name} in each folder measured");
            if (settings.XmpSidecars.Write)
                outputs.Add("the RAWs' XMP sidecars" + (settings.XmpSidecars.PoseKeywords ? ", with the poses as keywords" : "") + (settings.XmpSidecars.ReplaceRatings ? ", replacing ratings already set" : ""));
            if (settings.FastStoneMarks.Write)
                outputs.Add($"FastStone's marks on {LowerFirst(settings.FastStoneMarks.Files.GetDisplayName())}" + (settings.FastStoneMarks.ReplaceMarks ? ", replacing marks already set" : ""));
            reporter.Status(outputs.Count > 0 ? $"Outputs: {string.Join("; ", outputs)}" : "Outputs: none turned on in the settings, so the photos are only measured, their levels told");
            using var model = OpenAiModel(token);
            if (settings.FastStoneMarks.Write) CheckFastStone();
            var stopwatch = Stopwatch.StartNew();
            var lists = new List<ExcelListOutcome?>();
            var sidecars = new List<SidecarCounts>();
            var marks = new List<MarkCounts>();
            var otherModels = new List<OtherModelCounts>();
            foreach (var folderToMeasure in foldersWithPhotos)
            {
                var (list, folderSidecars, folderMarks, folderOtherModels) = MeasureOneFolder(folderToMeasure, model, measureAgain, token);
                lists.Add(list);
                otherModels.Add(folderOtherModels);
                if (folderSidecars != null) sidecars.Add(folderSidecars);
                if (folderMarks != null) marks.Add(folderMarks);
            }
            reporter.Status($"Measuring done: {total} {(total == 1 ? "photo" : "photos")} in {folderCount}", stopwatch.Elapsed);
            ReportOtherModels(model, otherModels, measureAgain);
            if (settings.ExcelList.Write && foldersWithPhotos.Count > 1)
                reporter.Status($"Excel lists: {string.Join(", ", Enum.GetValues<ExcelListOutcome>().Select(type => (Type: type, Count: lists.Count(list => list == type)))
                    .Where(count => count.Count > 0).Select(count => $"{count.Count} {count.Type.GetDisplayName()}"))}");
            if (settings.XmpSidecars.Write && foldersWithPhotos.Count > 1)
            {
                var totals = new SidecarCounts(Enum.GetValues<XmpSidecar.Outcome>().Select((_, index) => sidecars.Sum(counts => counts.ByOutcome[index])).ToArray(), sidecars.Sum(counts => counts.Made));
                reporter.Status($"XMP sidecars: {Described(totals, true) ?? "none written, as no photo has a rating to write"}");
            }
            // Over the folders whose marks were written, the others told with their errors
            if (settings.FastStoneMarks.Write && foldersWithPhotos.Count > 1 && marks.Count > 0)
            {
                var totals = new MarkCounts(Enum.GetValues<FastStone.Outcome>().Select((_, index) => marks.Sum(counts => counts.ByOutcome[index])).ToArray());
                reporter.Status($"FastStone's marks: {Described(totals) ?? "none set, as no photo has a mark to set"}");
            }
        }

        // Told at the end over all folders, where it isn't missed
        private void ReportOtherModels(AiModelSession? model, List<OtherModelCounts> folders, bool measureAgain)
        {
            string Counted(Func<OtherModelCounts, int> count)
            {
                var with = folders.Count(folder => count(folder) > 0);
                return $"{folders.Sum(count)}{(folders.Count > 1 ? $" in {with} {(with == 1 ? "folder" : "folders")}" : "")}";
            }
            if (measureAgain && folders.All(folder => folder.MeasuredAgain == 0))
                reporter.Status($"{measureAgainOption} changed nothing, as {(model == null ? "this run doesn't use the AI model" : "no photo here was measured with an older AI model")}");
            if (folders.Any(folder => folder.Older > 0))
                reporter.Warning($"Photos measured with an older AI model: {Counted(folder => folder.Older)}. To measure them with the installed one, version {model!.Version}, run Measure again with {measureAgainOption}.");
            if (folders.Any(folder => folder.Newer > 0))
                reporter.Warning($"Photos measured with a newer AI model than the installed one, version {model!.Version}: {Counted(folder => folder.Newer)}. They're taken as they are; install the newer model on this computer too: {AiModel.InstallPage}");
        }

        // The model for the run, or null while it's turned off or can't be used, and says which
        private AiModelSession? OpenAiModel(CancellationToken token)
        {
            const string simplerWay = "so the sharpness is measured at the camera's AF place";
            if (!settings.AiModel.Use)
            {
                reporter.Status($"AI model: turned off in the settings, {simplerWay}");
                return null;
            }
            var model = AiModel.CheckBeforeUse(platform, settings.AiModel.Folder);
            var reason = model.Reason;
            if (model.Type == AiModelStateType.Installed)
            {
                try
                {
                    var session = AiModelSession.Open(platform, model, settings.AiModel.UseGraphicsCard ? GraphicsCards : null, reporter, token);
                    reporter.Status($"AI model: version {model.Version}, in {model.Folder}, running on {session.RunsOn}");
                    return session;
                }
                catch (Exception exception) when (exception is OnnxRuntimeException or IOException or UnauthorizedAccessException)
                {
                    reason = $"it can't be opened: {exception.Message.Trim().TrimEnd('.')}";
                }
            }
            if (model.Type == AiModelStateType.NotInstalled)
                reporter.Status($"AI model: not installed in {model.Folder}, {simplerWay}; how to install it: {AiModel.InstallPage}");
            else
                reporter.Warning($"The AI model{(model.Folder == null ? "" : $" in {model.Folder}")} can't be used, as {reason}, {simplerWay}.");
            return null;
        }

        private const string FastStoneOpen = "FastStone is open: close it and run Measure again, as its marks can only be written while it's closed.";

        // FastStone's marks turned on that can't be set stop the run before any measuring, as a warning would scroll away and the
        // marks go missing unnoticed
        private void CheckFastStone()
        {
            if (!platform.IsWindows)
                throw new InvalidOperationException($"FastStone's marks are for Windows only, as FastStone is: turn them off on this computer ({nameof(RateSettings)}.{nameof(RateSettings.FastStoneMarks)}.{nameof(FastStoneMarkSettings.Write)}).");
            if (FastStoneRuns()) throw new InvalidOperationException(FastStoneOpen);
            try
            {
                using var database = FastStoneDatabase.Open(settings.FastStoneMarks.DatabasePathOn(platform), true);
            }
            catch (FastStoneDatabase.UnavailableException exception)
            {
                throw new InvalidOperationException(exception.Open ? FastStoneOpen : $"FastStone's marks can't be set, as {exception.Message}.", exception);
            }
        }

        private static string LowerFirst(string text) => text.Length == 0 ? text : char.ToLowerInvariant(text[0]) + text[1..];

        // The file a photo's measures come from: its RAW, or its JPG in a folder of JPGs only
        private static FileInfo MeasuredFileOf(PhotoToMeasure photo) => (photo.Raw ?? photo.Shown).FileInfo;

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
        private static MeasuredPhoto? FindRenamed(PhotoToMeasure photo, FileInfo file, string? hash, List<MeasuredPhoto> away)
        {
            if (hash != null && away.FirstOrDefault(entry => entry.Hash == hash) is { } byHash) return byHash;
            var alike = away.Where(entry => (hash == null || entry.Hash == null) && entry.Size == file.Length && entry.LastChange == file.LastWriteTimeUtc && entry.Measures.Taken != null).ToList();
            if (alike.Count == 0) return null;
            try
            {
                var taken = Measuring.ReadTaken(photo.Raw?.FileInfo, photo.Shown.FileInfo);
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
        private (ExcelListOutcome? List, SidecarCounts? Sidecars, MarkCounts? Marks, OtherModelCounts OtherModels) MeasureOneFolder(FolderToMeasure folderToMeasure, AiModelSession? model, bool measureAgain, CancellationToken token)
        {
            var folder = folderToMeasure.Folder;
            List<MeasuredPhoto> earlier;
            List<HeadLikeness> heads = [];
            bool setAside = false;
            try
            {
                earlier = MeasurementsFile.Read(folder, out heads) ?? [];
            }
            catch (NewerMeasurementsFileException exception)
            {
                reporter.Warning($"The measurements in {folder.FullName} are left as they are and its photos aren't measured, as {exception.Message}.");
                return (ExcelListOutcome.NotWritten, null, null, new(0, 0, 0));
            }
            catch (InvalidDataException exception)
            {
                var asidePath = MeasurementsFile.SetAside(folder);
                reporter.Warning($"The measurements in {folder.FullName} can't be read, so its photos are measured afresh; the file is kept as {Path.GetFileName(asidePath)}. {exception.Message}");
                earlier = [];
                setAside = true;
            }

            var photos = folderToMeasure.Photos;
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
                    var how = HowFor(entry, file, measureAgain, model, MeasurementType.FromTheEarlier);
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
                var howRenamed = HowFor(renamed, file, measureAgain, model, MeasurementType.Renamed);
                if (howRenamed == MeasurementType.Renamed) outcomes[index] = new PhotoOutcome(howRenamed, renamed with { File = file.Name, Hash = hash ?? renamed.Hash, Gone = null }, renamed, renamed.File, null);
                else toMeasure.Add((index, howRenamed, renamed, hash));
            }

            int done = 0;
            long held = 0;
            var seen = new ConcurrentDictionary<int, AnimalPatches>();
            ExcelListOutcome? list = null;
            SidecarCounts? sidecars = null;
            MarkCounts? marks = null;
            var otherModels = new OtherModelCounts(0, 0, 0);
            try
            {
                if (toMeasure.Count > 0) reporter.Progress(0, toMeasure.Count);
                // The decoded picture and the maps of its edges take about four times the RAW's size, the model's upright picture as
                // much again
                Common.ParallelForEachWithinMemory(toMeasure, item => MeasuredFileOf(photos[item.Index]).Length * (model == null ? 4 : 8), token,
                    measured => $"Measuring cancelled after {measured} of {toMeasure.Count} photos in {folder.FullName}; the measurements so far are kept.",
                    item =>
                    {
                        var photo = photos[item.Index];
                        var file = MeasuredFileOf(photo);
                        try
                        {
                            // What the model saw is held to compare the heads by, as far as the memory allows; the rest is looked at again
                            var measures = Measuring.Measure(photo.Raw?.FileInfo, photo.Shown.FileInfo, model, settings.SharpnessLimits.Eye.SharpFrom, settings.SharpnessLimits.EyeSizeCorrection, patches =>
                            {
                                if (Interlocked.Add(ref held, patches.Bytes) <= Common.MemoryForFilesAtATime) seen[item.Index] = patches;
                            });
                            var measuredPhoto = new MeasuredPhoto(file.Name, file.Length, file.LastWriteTimeUtc, item.Hash ?? HashOf(file), DateTime.UtcNow, Measuring.Version, model?.Version.ToString(CultureInfo.InvariantCulture), null, measures, item.Earlier?.Outputs,
                                item.How == MeasurementType.ForOtherHeads && AgeOfModel(item.Earlier!, model) == 0 ? item.Earlier!.Number : null);
                            outcomes[item.Index] = new PhotoOutcome(item.How, measuredPhoto, item.Earlier, null, null);
                        }
                        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or ImageFormatException or MetadataExtractor.ImageProcessingException or OnnxRuntimeException)
                        {
                            outcomes[item.Index] = new PhotoOutcome(item.How, null, null, null, exception.Message);
                        }
                        reporter.Progress(Interlocked.Increment(ref done), toMeasure.Count);
                    });
            }
            finally
            {
                var kept = WriteMeasurements(folder, earlier, heads, outcomes, present, setAside, out var newlyGone);
                if (!token.IsCancellationRequested)
                {
                    otherModels = ReportMeasurements(folderToMeasure, outcomes, newlyGone, model);
                    var (found, levels) = ReportPosesAndLevels(folderToMeasure, outcomes, model, seen, kept, token);
                    if (settings.ExcelList.Write) list = WriteExcelList(folderToMeasure, outcomes, found, levels);
                    if (settings.XmpSidecars.Write) sidecars = WriteXmpSidecars(folderToMeasure, outcomes, found, levels, kept, token);
                    if (settings.FastStoneMarks.Write) marks = WriteFastStoneMarks(folderToMeasure, outcomes, levels, kept);
                }
            }
            return (list, sidecars, marks, otherModels);
        }

        // Whether the AI model that measured the photo is older than the run's (-1), newer (1) or the same (0), which it is
        // too where either has none, or where it didn't look at the photo, as with a JPG without its RAW
        private static int AgeOfModel(MeasuredPhoto entry, AiModelSession? model) =>
            model != null && entry.Measures.Animal != null && int.TryParse(entry.Model, NumberStyles.None, CultureInfo.InvariantCulture, out var version) ? Math.Sign(version - model.Version) : 0;

        // How a photo of the file gets its measures: again when its file changed since, when it was measured an older way or without
        // the model when that's used, when an older model measured it and that's asked, or, but not with a model older than the one that
        // measured it, when it was measured before the eye's outline was or the model has to look for other heads by today's limits, else
        // from the file
        private MeasurementType HowFor(MeasuredPhoto entry, FileInfo file, bool measureAgain, AiModelSession? model, MeasurementType unchanged)
        {
            if (entry.Size != file.Length || entry.LastChange != file.LastWriteTimeUtc) return MeasurementType.Changed;
            if (entry.MeasuringVersion != Measuring.Version) return MeasurementType.OlderWay;
            if (model == null) return unchanged;
            if (entry.Model == null) return MeasurementType.WithTheModel;
            var age = AgeOfModel(entry, model);
            if (age < 0 && measureAgain) return MeasurementType.OfAnOlderModel;
            if (age > 0 || entry.Measures.Animal is not { } animal) return unchanged;
            if (animal.Outline == null) return MeasurementType.OlderWay;
            return animal.NeedsTheSearch(entry.Measures.Height, settings.SharpnessLimits.Eye.SharpFrom, settings.SharpnessLimits.EyeSizeCorrection) ? MeasurementType.ForOtherHeads : unchanged;
        }

        // What a run judges the photo by: with the model turned off its AF place, also when the eye was found in an earlier run
        private PhotoMeasures? MeasuresToJudge(PhotoOutcome? outcome) => outcome?.Entry?.Measures.ToJudge(settings.AiModel.Use, settings.SharpnessLimits.EyeSizeCorrection);

        // The measured photos, those taken from the file and the rest of the file's, the ones whose file is gone marked with the
        // time they were found so; a photo that came back loses its mark. Only written when something changed, so an unchanged
        // folder's file keeps its date. The photos as written, or as they would have been, with the comparisons of the heads both of
        // whose photos are still among them.
        private static KeptMeasurements WriteMeasurements(DirectoryInfo folder, List<MeasuredPhoto> earlier, List<HeadLikeness> heads, PhotoOutcome?[] outcomes, HashSet<string> present, bool setAside, out int newlyGone)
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
            var numbers = kept.Select(photo => photo.Number).OfType<int>().ToHashSet();
            var keptHeads = heads.Where(pair => numbers.Contains(pair.First) && numbers.Contains(pair.Other)).ToList();
            if (changed && (kept.Count > 0 || earlier.Count > 0)) MeasurementsFile.Write(folder, kept, keptHeads);
            return new KeptMeasurements(kept, keptHeads);
        }

        private OtherModelCounts ReportMeasurements(FolderToMeasure folderToMeasure, PhotoOutcome?[] outcomes, int newlyGone, AiModelSession? model)
        {
            var photos = folderToMeasure.Photos;
            var folder = folderToMeasure.Folder.FullName;
            var counts = Enum.GetValues<MeasurementType>().Select(how => (How: how, Count: outcomes.Count(outcome => outcome?.Entry != null && outcome.How == how)))
                .Where(count => count.Count > 0).Select(count => $"{count.Count} {count.How.GetDisplayName()}").ToList();
            if (counts.Count > 0) reporter.Info($"Measurements of the {photos.Count} {(photos.Count == 1 ? "photo" : "photos")} in {folder}: {string.Join(", ", counts)}");

            List<int> VersionsOf(int age) => outcomes.Select(outcome => outcome?.Entry).OfType<MeasuredPhoto>().Where(entry => AgeOfModel(entry, model) == age).Select(entry => int.Parse(entry.Model!, CultureInfo.InvariantCulture)).ToList();
            var (older, newer) = (VersionsOf(-1), VersionsOf(1));
            foreach (var (versions, which) in new[] { (older, "an older"), (newer, "a newer") })
                if (versions.Count > 0) reporter.Info($"Photos measured with {which} AI model in {folder}: {versions.Count}, with {(versions.Distinct().Count() == 1 ? "version" : "versions")} {string.Join(" and ", versions.Distinct().Order())}");

            var measures = outcomes.Select(MeasuresToJudge).ToList();
            var places = new List<string>();
            foreach (var part in new[] { TrackedPart.Eye, TrackedPart.Face, TrackedPart.Head, TrackedPart.Body })
                places.Add($"{part.GetDisplayName()} in {measures.Count(measure => measure?.Place is { TracksAPart: true, TrackedBox: not null } place && place.Tracked == part)}");
            places.Add($"the AF points in focus in {measures.Count(measure => measure?.Points != null)}");
            places.Add($"the AF area in {measures.Count(measure => measure?.Place?.Box != null && measure.Place is not { TracksAPart: true, TrackedBox: not null } && measure.Points == null)}");
            places.Add($"none in {measures.Count(measure => measure?.Place?.Box == null)}");
            reporter.Info($"AF places of the {photos.Count} {(photos.Count == 1 ? "photo" : "photos")} in {folder}: {string.Join(", ", places.Where(place => !place.EndsWith(" in 0", StringComparison.Ordinal)))}");

            var animals = measures.Count(measure => measure?.Animal != null);
            if (animals > 0)
            {
                var found = measures.Count(measure => measure?.JudgedAtTheEyeFound == true);
                reporter.Info($"Eyes the AI model found in {folder}: {found}" + (found < animals ? $"; no clear head in {animals - found}" : ""));
                var searched = measures.Count(measure => measure?.Animal?.Others != null);
                if (searched > 0)
                {
                    var onAnother = measures.Count(measure => measure?.JudgedAnimal?.OnAnotherAnimal == true);
                    reporter.Info($"Photos searched for other heads in {folder}: {searched}" + (onAnother > 0 ? $"; judged at another animal than the camera focused on: {onAnother}" : ""));
                }
            }
            var fewEdges = measures.Count(measure => measure?.Place?.Box != null && measure.JudgedSteepness == null);
            if (fewEdges > 0) reporter.Info($"Photos with too few clear edges for a sharpness value: {fewEdges} in {folder}");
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
                if (measures[index] is not { } measure) continue;
                if (measure.PlaceUnreadable)
                    reporter.Verbose($"Can't read the AF place of {MeasuredFileOf(photo).FullName}: {measure.WhyNoPlace}");
                else if (measure.Place?.Box is { } box)
                    reporter.Verbose($"AF place of {photo.Shown.FullName}: {Described(measure.Place, box, measure.Points)}");
                else
                    reporter.Verbose($"No AF place for {photo.Shown.FullName}: {measure.WhyNoPlace}");
                var how = outcome!.How.GetDisplayName() + (outcome.RenamedFrom != null ? $" from {outcome.RenamedFrom}" : "")
                    + (AgeOfModel(outcome.Entry!, model) != 0 ? $", with version {outcome.Entry!.Model} of the AI model" : "");
                reporter.Verbose($"Measures of {photo.Shown.FullName}, {how}: {Described(measure)}");
            }
            return new(older.Count, newer.Count, outcomes.Count(outcome => outcome?.How == MeasurementType.OfAnOlderModel));
        }

        // Each folder's poses and movements, and its levels, how many of each and of the photos without one why, each photo's in
        // the details; worked out from the measurements in every run, so a changed setting counts at once
        private (PosesFound Found, List<PhotoLevel?> Levels) ReportPosesAndLevels(FolderToMeasure folderToMeasure, PhotoOutcome?[] outcomes, AiModelSession? model, ConcurrentDictionary<int, AnimalPatches> seen,
            KeptMeasurements kept, CancellationToken token)
        {
            var photos = folderToMeasure.Photos;
            var folder = folderToMeasure.Folder.FullName;
            var measures = outcomes.Select(MeasuresToJudge).ToList();
            var levels = Levels.OfFolder(measures, settings);
            PosesFound found;
            Dictionary<(int First, int Other), HeadLikeness> heads = [];
            try
            {
                var alike = Poses.AlikePairs(measures, levels, settings, token);
                if (settings.AiModel.Use) heads = CompareHeads(folderToMeasure, outcomes, Poses.PairsToCompare(measures, levels, settings, alike), model, seen, kept, token);
                found = Poses.Find(measures, levels, settings, token, alike, (first, other) => heads.TryGetValue((first, other), out var likeness) && likeness.Different);
            }
            catch (OperationCanceledException exception) when (exception is not HeadsCancelledException)
            {
                throw new OperationCanceledException($"Measuring cancelled while finding the poses in {folder}; its measurements are kept.");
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
            if (found.OtherHeads.Count > 0) reporter.Info($"Pairs of photos alike but for the animal's head in {folder}, so of two poses: {found.OtherHeads.Count}");
            foreach (var pair in found.OtherHeads)
            {
                var likeness = heads[(pair.First, pair.Other)];
                reporter.Verbose($"Different heads in {folder}: {photos[pair.First].Shown.Name} and {photos[pair.Other].Shown.Name}, {Percent(likeness.Average)} alike on average, {Percent(likeness.LeastAlikeTenth)} in the least alike tenth");
            }
            for (int number = 0; number < found.Movements.Count; number++)
            {
                var movement = found.Movements[number];
                reporter.Verbose($"Movement {number + 1} in {folder}: {movement.Photos.Length} photos in {movement.Seconds.ToString("0.0", CultureInfo.InvariantCulture)} s, from {photos[movement.Photos[0]].Shown.Name} to {photos[movement.Photos[^1]].Shown.Name}");
            }

            string OfThem(Level level) =>
                level == Level.Sharp && levels.Count(photoLevel => photoLevel is { Level: Level.Sharp, VerySharp: true }) is > 0 and var verySharp ? $" ({verySharp} of them very sharp)"
                : level == Level.Trash && levels.Count(photoLevel => photoLevel?.HeadMissing == true) is > 0 and var headMissing ? $" ({headMissing} of them without a head in a burst that shows one)"
                : "";
            var counts = Enum.GetValues<Level>().Select(level => (Level: level, Count: levels.Count(photoLevel => photoLevel?.Level == level))).Where(count => count.Count > 0)
                .Select(count => $"{count.Count} {count.Level.GetDisplayName()}{OfThem(count.Level)}").ToList();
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
                    reporter.Verbose($"Level of {photos[index].Shown.FullName}: Best, {BestDescribed(best)}, {where} ({photoLevel.Reason})");
                else if (photoLevel.Level is { } level)
                    reporter.Verbose($"Level of {photos[index].Shown.FullName}: {level.GetDisplayName()}{(photoLevel.VerySharp ? ", very sharp" : "")}, {where} ({photoLevel.Reason})");
                else
                    reporter.Verbose($"No level for {photos[index].Shown.FullName}, {where}: {photoLevel.Reason}");
            }
            return (found, levels);
        }

        // Cancelled while the photos were looked at again, with its own message
        private sealed class HeadsCancelledException(string message) : OperationCanceledException(message);

        private static string Percent(double? share) => $"{Math.Round((share ?? 0) * 100).ToString(CultureInfo.InvariantCulture)}%";

        // How alike the heads of each pair are, by the photos' places in the list: from the earlier comparisons, or compared now and
        // kept. What the model saw of a photo measured in an earlier run isn't kept, so it looks at those again. Without a clear head
        // in either photo there's nothing to compare, and without the model only the earlier ones are used.
        private Dictionary<(int First, int Other), HeadLikeness> CompareHeads(FolderToMeasure folderToMeasure, PhotoOutcome?[] outcomes, List<AlikePair> pairs, AiModelSession? model,
            ConcurrentDictionary<int, AnimalPatches> seen, KeptMeasurements kept, CancellationToken token)
        {
            var folder = folderToMeasure.Folder;
            var photos = folderToMeasure.Photos;
            var earlier = kept.Heads.GroupBy(likeness => (likeness.First, likeness.Other)).ToDictionary(group => group.Key, group => group.First());
            var heads = new Dictionary<(int First, int Other), HeadLikeness>();
            var toCompare = new List<AlikePair>();
            foreach (var pair in pairs)
            {
                if (outcomes[pair.First]?.Entry is not { Measures.Animal: { } animal } first || outcomes[pair.Other]?.Entry is not { Measures.Animal: { } otherAnimal } other) continue;
                if (animal.HeadScore < AnimalHead.ClearScore && otherAnimal.HeadScore < AnimalHead.ClearScore) continue;
                if (first.Number is { } number && other.Number is { } otherNumber && earlier.TryGetValue((Math.Min(number, otherNumber), Math.Max(number, otherNumber)), out var likeness)) heads[(pair.First, pair.Other)] = likeness;
                else toCompare.Add(pair);
            }
            if (toCompare.Count == 0 || model == null) return heads;

            var needed = toCompare.SelectMany(pair => new[] { pair.First, pair.Other }).ToHashSet();
            foreach (var index in seen.Keys.Where(index => !needed.Contains(index))) seen.TryRemove(index, out _);
            var toLookAt = needed.Where(index => !seen.ContainsKey(index)).Order().ToList();
            int done = 0;
            var failures = new ConcurrentDictionary<int, string>();
            try
            {
                if (toLookAt.Count > 0)
                {
                    reporter.Info($"Photos the AI model looks at again in {folder.FullName}, to compare their heads: {toLookAt.Count}");
                    reporter.Progress(0, toLookAt.Count);
                }
                Common.ParallelForEachWithinMemory(toLookAt, index => MeasuredFileOf(photos[index]).Length * 8, token, _ => "", index =>
                {
                    try
                    {
                        if (AnimalPatches.Of(model, photos[index].Raw!.FileInfo) is { } patches) seen[index] = patches;
                    }
                    catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or ImageFormatException or MetadataExtractor.ImageProcessingException or OnnxRuntimeException)
                    {
                        failures[index] = exception.Message;
                    }
                    reporter.Progress(Interlocked.Increment(ref done), toLookAt.Count);
                });
            }
            catch (OperationCanceledException)
            {
                throw new HeadsCancelledException($"Measuring cancelled after looking again at {done} of {toLookAt.Count} photos in {folder.FullName}; its measurements are kept.");
            }
            finally
            {
                // Those seen before a cancel are compared too, which takes seconds, so the next run needn't look at them again
                var compared = new (double Average, double LeastAlikeTenth)?[toCompare.Count];
                var ready = Enumerable.Range(0, toCompare.Count).Where(at => seen.ContainsKey(toCompare[at].First) && seen.ContainsKey(toCompare[at].Other)).ToList();
                Parallel.ForEach(ready, at => compared[at] = HeadComparison.Compared(seen[toCompare[at].First], seen[toCompare[at].Other]));
                seen.Clear();
                KeepHeads(folder, outcomes, ready.Select(at => (toCompare[at], compared[at])).ToList(), heads, kept);
            }
            if (!failures.IsEmpty) reporter.Warning($"Photos the AI model can't look at again, so their heads aren't compared: {failures.Count} in {folder.FullName}");
            foreach (var (index, failure) in failures.OrderBy(failure => failure.Key)) reporter.Verbose($"Can't look again at {MeasuredFileOf(photos[index]).FullName}: {failure}");
            return heads;
        }

        // Puts the new comparisons into the folder's measurements and writes them, the photos by numbers of their own, given here to
        // those without one
        private static void KeepHeads(DirectoryInfo folder, PhotoOutcome?[] outcomes, List<(AlikePair Pair, (double Average, double LeastAlikeTenth)? Likeness)> compared,
            Dictionary<(int First, int Other), HeadLikeness> heads, KeptMeasurements kept)
        {
            if (compared.Count == 0) return;
            var next = (kept.Photos.Max(photo => photo.Number) ?? 0) + 1;
            var numbered = new MeasuredPhoto?[outcomes.Length];
            int NumberOf(int index)
            {
                var entry = numbered[index] ?? outcomes[index]!.Entry!;
                if (entry.Number is { } number) return number;
                numbered[index] = entry with { Number = next };
                return next++;
            }
            foreach (var (pair, likeness) in compared)
            {
                int number = NumberOf(pair.First), otherNumber = NumberOf(pair.Other);
                var head = new HeadLikeness(Math.Min(number, otherNumber), Math.Max(number, otherNumber), likeness?.Average, likeness?.LeastAlikeTenth);
                heads[(pair.First, pair.Other)] = head;
                kept.Heads.Add(head);
            }
            ReplaceEntries(outcomes, numbered, kept);
            MeasurementsFile.Write(folder, kept.Photos, kept.Heads);
        }

        // Once the poses are found, so a run cancelled before leaves the old list; one that can't be written is an error, as the
        // measurements are kept, and the run goes on with the next folders
        private ExcelListOutcome WriteExcelList(FolderToMeasure folderToMeasure, PhotoOutcome?[] outcomes, PosesFound found, List<PhotoLevel?> levels)
        {
            var photos = folderToMeasure.Photos;
            var rows = new List<MeasurementsWorkbook.Row>();
            for (int index = 0; index < photos.Count; index++)
            {
                if (MeasuresToJudge(outcomes[index]) is not { } measures || found.Photos[index] is not { } inPoses || levels[index] is not { } photoLevel) continue;
                var sharpness = photoLevel.IsBySharpness ? Levels.ThousandthsOf(measures.JudgedSteepness!.Value) : (int?)null;
                rows.Add(new MeasurementsWorkbook.Row(Path.GetFileNameWithoutExtension(photos[index].Shown.Name), photoLevel.HeadMissing ? "no clear head" : MeasuredAtOf(measures), sharpness, inPoses.Pose, inPoses.Movement, photoLevel.Level, photoLevel.WhyNone));
            }
            var folder = folderToMeasure.Folder.FullName;
            string name;
            try
            {
                name = settings.ExcelList.NameIn(folderToMeasure.Folder);
            }
            catch (ArgumentException exception)
            {
                reporter.Error($"Can't name the Excel list in {folder}: {exception.Message}. Change the list's file name in the settings, and measure the folder again, which takes seconds, as its measurements are kept.");
                return ExcelListOutcome.NotWritten;
            }
            try
            {
                if (!MeasurementsWorkbook.Write(folderToMeasure.Folder, name, MeasurementsWorkbook.ContentOf(rows)))
                {
                    reporter.Info($"Excel list unchanged in {folder}: {name}");
                    return ExcelListOutcome.Unchanged;
                }
                reporter.Info($"Excel list written in {folder}: {name}, {rows.Count} {(rows.Count == 1 ? "photo" : "photos")}");
                return ExcelListOutcome.Written;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                reporter.Error($"Can't write the Excel list {Path.Combine(folder, name)}: {exception.Message} Close it if it's open, e.g. in Excel, and measure the folder again, which takes seconds, as its measurements are kept.");
                return ExcelListOutcome.NotWritten;
            }
        }

        // Once the levels are known, each RAW's sidecar gets its level's rating, and its pose as keywords if turned on, several at a
        // time, as the NAS answers many small requests at once better than one after another; what each got is noted with the
        // measurements, also when the run is cancelled meanwhile, so the next run knows Measure's own. A photo that can't be measured
        // is left alone.
        private SidecarCounts? WriteXmpSidecars(FolderToMeasure folderToMeasure, PhotoOutcome?[] outcomes, PosesFound found, List<PhotoLevel?> levels, KeptMeasurements kept, CancellationToken token)
        {
            var photos = folderToMeasure.Photos;
            var folder = folderToMeasure.Folder.FullName;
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
            var earlierNotes = outcomes.Select(outcome => outcome?.Entry is { } entry ? MeasurementsFile.NoteOf<XmpSidecar.Note>(entry, XmpSidecar.NoteName) : null).ToArray();
            try
            {
                Parallel.For(0, photos.Count, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = token }, index =>
                {
                    if (photos[index].Raw is not { } raw || outcomes[index]?.Entry is not { } entry) return;
                    var path = Path.Combine(raw.DirectoryName!, XmpSidecar.NameOf(raw.Name));
                    var existing = sidecarsThere[path].OrderBy(there => there != path).ThenBy(there => there, StringComparer.Ordinal).FirstOrDefault();
                    var rating = levels[index]?.Level is { } level ? settings.XmpSidecars.Ratings.Of(level) : null;
                    var note = earlierNotes[index];
                    paths[index] = existing ?? path;
                    results[index] = XmpSidecar.Update(existing ?? path, existing != null, rating, note, settings.XmpSidecars.ReplaceRatings, keywordsOf?[index]);
                    if (results[index]!.Note != note) noted[index] = MeasurementsFile.WithNote(entry, XmpSidecar.NoteName, results[index]!.Note);
                });
            }
            catch (OperationCanceledException)
            {
                throw new OperationCanceledException($"Measuring cancelled while writing the XMP sidecars in {folder}; what was written so far is noted with its measurements.");
            }
            finally
            {
                KeepNotes(folderToMeasure.Folder, outcomes, noted, kept);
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
                    _ => $"Sidecar of {photos[index].Raw!.FullName}: " + SidecarDescribed(result, levels[index]?.Level, keywordsOf?[index], earlierNotes[index]?.Before),
                });
            }
            var unreadable = counts.ByOutcome[(int)XmpSidecar.Outcome.CantRead];
            if (unreadable > 0) reporter.Warning($"XMP sidecars that can't be read, left alone: {unreadable} in {folder}");
            var unwritten = counts.ByOutcome[(int)XmpSidecar.Outcome.CantWrite];
            if (unwritten > 0)
            {
                var first = Array.FindIndex(results, result => result?.Outcome == XmpSidecar.Outcome.CantWrite);
                reporter.Error($"XMP sidecars that can't be written: {unwritten} in {folder}, e.g. {Path.GetFileName(paths[first])}: {results[first]!.Failure} Measure the folder again once they can be written, which takes seconds, as its measurements are kept.");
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

        // Puts the photos' new notes into the folder's measurements and writes them, so the next output and the next run have them
        private static void KeepNotes(DirectoryInfo folder, PhotoOutcome?[] outcomes, MeasuredPhoto?[] noted, KeptMeasurements kept)
        {
            if (ReplaceEntries(outcomes, noted, kept)) MeasurementsFile.Write(folder, kept.Photos, kept.Heads);
        }

        // False if there's none
        private static bool ReplaceEntries(PhotoOutcome?[] outcomes, MeasuredPhoto?[] changed, KeptMeasurements kept)
        {
            var replaced = new Dictionary<MeasuredPhoto, MeasuredPhoto>(ReferenceEqualityComparer.Instance);
            for (int index = 0; index < outcomes.Length; index++)
            {
                if (changed[index] is not { } photo) continue;
                replaced[outcomes[index]!.Entry!] = photo;
                outcomes[index] = outcomes[index]! with { Entry = photo };
            }
            for (int index = 0; index < kept.Photos.Count; index++)
                if (replaced.TryGetValue(kept.Photos[index], out var photo)) kept.Photos[index] = photo;
            return replaced.Count > 0;
        }

        // Once the levels are known, each photo's files chosen, its modified JPGs too, get their level's mark in FastStone's
        // database, all of the folder's at once, so a folder gets all its marks or none; what each got is noted with the
        // measurements after, so a note never tells of a mark that wasn't set. The files not chosen are looked at too, to put back
        // Measure's earlier marks there. A photo that can't be measured has neither a level nor a note, so it's left alone.
        private MarkCounts? WriteFastStoneMarks(FolderToMeasure folderToMeasure, PhotoOutcome?[] outcomes, List<PhotoLevel?> levels, KeptMeasurements kept)
        {
            var markSettings = settings.FastStoneMarks;
            var photos = folderToMeasure.Photos;
            var folder = folderToMeasure.Folder.FullName;
            if (markSettings.Files == MarkedFiles.Raws && photos.All(photo => photo.Raw == null))
                reporter.Info($"No FastStone marks in {folder}, as it has no RAWs: they're set on the RAWs only");
            var notes = outcomes.Select(outcome => outcome?.Entry is { } entry ? MeasurementsFile.NoteOf<FastStone.Note>(entry, FastStone.NoteName) : null).ToArray();
            var files = new List<(int Index, bool Jpg, string? OtherJpg, ExifFile File, int? Wanted, string? WhyNone)>();
            for (int index = 0; index < photos.Count; index++)
            {
                foreach (var (jpg, chosen) in FastStone.FilesOf(markSettings.Files))
                {
                    int? wanted = chosen && levels[index]?.Level is { } level ? markSettings.Marks.Of(level) : null;
                    if ((jpg ? photos[index].Jpg : photos[index].Raw) is { } file) files.Add((index, jpg, null, file, wanted, null));
                    if (!jpg) continue;
                    foreach (var other in photos[index].OtherJpgs)
                    {
                        var rawName = Path.GetFileNameWithoutExtension(photos[index].Raw!.Name);
                        var whyNone = wanted != null ? FastStone.WhyNoMark(levels[index]!.Level!.Value, Raw.IsPanoramaFrom(Path.GetFileNameWithoutExtension(other.Name), rawName)) : null;
                        files.Add((index, true, other.Name[rawName.Length..].ToLowerInvariant(), other, whyNone == null ? wanted : null, whyNone));
                    }
                }
            }
            var steps = new FastStone.Step?[files.Count];
            var there = new FastStone.Marks?[files.Count];
            bool added = false;
            try
            {
                if (FastStoneRuns()) throw new FastStoneDatabase.UnavailableException("FastStone is open", true);
                using var database = FastStoneDatabase.Open(markSettings.DatabasePathOn(platform), false);
                using var transaction = database.Begin();
                var mapped = MappedDrives();
                var found = files.Select(file => file.File.DirectoryName!).Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(directory => directory, directory => database.Find(FastStoneDatabase.NamesOf(directory, mapped)), StringComparer.OrdinalIgnoreCase);
                database.Check(found.Values.Select(entry => entry.ID).OfType<long>().ToList());
                var ids = found.ToDictionary(pair => pair.Key, pair => pair.Value.ID, StringComparer.OrdinalIgnoreCase);
                for (int item = 0; item < files.Count; item++)
                {
                    var (index, jpg, otherJpg, file, wanted, _) = files[item];
                    var name = file.Name.ToUpperInvariant();
                    var row = found[file.DirectoryName!].Rows.GetValueOrDefault(name);
                    there[item] = row?.Marks;
                    var step = FastStone.StepOf(row?.Marks, wanted, notes[index]?.Of(jpg, otherJpg), markSettings.ReplaceMarks);
                    steps[item] = step;
                    if (step.To is not { } to) continue;
                    if (row != null)
                    {
                        database.SetMarks(row.ID, to);
                        continue;
                    }
                    if (ids[file.DirectoryName!] is not { } id)
                    {
                        id = database.AddFolder(found[file.DirectoryName!].Name, Now());
                        ids[file.DirectoryName!] = id;
                        added = true;
                    }
                    database.AddRow(id, name, to);
                }
                transaction.Commit();
            }
            catch (Exception exception) when (exception is FastStoneDatabase.UnavailableException or SqliteException)
            {
                var unavailable = exception as FastStoneDatabase.UnavailableException ?? FastStoneDatabase.UnavailableOf((SqliteException)exception);
                reporter.Error(unavailable.Open
                    ? $"FastStone's marks in {folder} were left out, as FastStone is open: close it and measure the folder again, which takes seconds, as its measurements are kept."
                    : $"FastStone's marks in {folder} were left out, as {unavailable.Message}.");
                return null;
            }

            var noted = new MeasuredPhoto?[photos.Count];
            var notesAfter = notes.ToArray();
            for (int item = 0; item < files.Count; item++)
            {
                var (index, jpg, otherJpg, _, _, _) = files[item];
                notesAfter[index] = (notesAfter[index] ?? new FastStone.Note(null, null)).With(jpg, otherJpg, steps[item]!.Note);
            }
            for (int index = 0; index < photos.Count; index++)
            {
                var after = notesAfter[index] is { Jpg: null, Raw: null, OtherJpgs: null } ? null : notesAfter[index];
                if (after != notes[index]) noted[index] = MeasurementsFile.WithNote(outcomes[index]!.Entry!, FastStone.NoteName, after);
            }
            try
            {
                KeepNotes(folderToMeasure.Folder, outcomes, noted, kept);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                reporter.Error($"FastStone's marks in {folder} are set, but what they replaced can't be kept with its measurements, so the next run takes them for marks set by hand: {exception.Message}");
            }

            var counts = new MarkCounts(Enum.GetValues<FastStone.Outcome>().Select(outcome => steps.Count(step => step?.Outcome == outcome)).ToArray());
            reporter.Info($"FastStone's marks in {folder}: {Described(counts) ?? "none set, as none of its photos has a mark to set"}" + (added ? " (the folder added to FastStone's list)" : ""));
            for (int item = 0; item < files.Count; item++)
            {
                var (index, _, _, file, wanted, whyNone) = files[item];
                if (whyNone != null) reporter.Verbose($"No FastStone mark on {file.FullName}: {whyNone}");
                if (steps[item] is not { Outcome: { } outcome } step) continue;
                reporter.Verbose($"FastStone's mark of {file.FullName}: {MarkDescribed(outcome, step, wanted, levels[index]?.Level, there[item] ?? FastStone.Marks.None)}");
            }
            return counts;
        }

        // What became of a file's marks: e.g. "2 stars (Sharp), was unmarked", "3 stars kept, as set by hand, rather than tag (Trash)"
        private static string MarkDescribed(FastStone.Outcome outcome, FastStone.Step step, int? wanted, Level? level, FastStone.Marks before)
        {
            var mark = wanted is { } shown && level is { } of ? $"{LowerFirst(FastStoneMarks.WordsOf(shown))} ({of.GetDisplayName()})" : "";
            return outcome switch
            {
                FastStone.Outcome.Set => $"{mark}, was {WordsOf(before)}",
                FastStone.Outcome.Unchanged => $"{mark}, unchanged",
                FastStone.Outcome.Replaced => $"{mark}, replacing {WordsOf(before)}",
                FastStone.Outcome.KeptAsSetByHand => $"{WordsOf(before)} kept, as set by hand, rather than {mark}",
                FastStone.Outcome.PutBack => $"put back as it was before, {WordsOf(step.To!)}",
                _ => $"Measure's tag taken off, as rated {WordsOf(before with { Tag = false })} by hand",
            };
        }

        // A file's marks in the words of the table's choices: e.g. "unmarked", "tag", "3 stars", "tag and 3 stars"
        internal static string WordsOf(FastStone.Marks marks)
        {
            var words = new List<string>();
            if (marks.Tag) words.Add(LowerFirst(FastStoneMarks.WordsOf(FastStoneMarks.Tag)));
            if (marks.Rating > 0) words.Add(FastStoneMarks.WordsOf(marks.Rating));
            return words.Count > 0 ? string.Join(" and ", words) : "unmarked";
        }

        // E.g. "812 set, 300 unchanged, 25 kept as set by hand, 3 put back", or null if none
        private static string? Described(MarkCounts counts)
        {
            var parts = Enum.GetValues<FastStone.Outcome>().Where(outcome => counts.ByOutcome[(int)outcome] > 0)
                .Select(outcome => (Outcome: outcome, Count: counts.ByOutcome[(int)outcome]))
                .Select(count => $"{count.Count} {(count is { Outcome: FastStone.Outcome.TagTakenOff, Count: 1 } ? "tag taken off" : count.Outcome.GetDisplayName())}").ToList();
            return parts.Count > 0 ? string.Join(", ", parts) : null;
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
            measures.Place is not { } place || measures.JudgedSharpness == null ? null
            : Levels.EyeFoundOf(measures) is { } eyeFound ? eyeFound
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
            if (measures.Place is { } place && measures.JudgedSharpness is { } sharpness)
            {
                var where = Levels.EyeFoundOf(measures) is { } eyeFound ? EyeDescribed(measures.JudgedAnimal!, eyeFound)
                    : place is { TracksAPart: true, TrackedBox: not null }
                    ? place.Tracked == TrackedPart.Eye ? $"in the {Measuring.SquareSize}-pixel square at the eye" : $"at the sharpest spot of {place.Tracked.GetDisplayName()}"
                    : measures.Points is { } points ? $"at the AF points in focus ({SquaresDescribed(points)})" : "at the AF area's centre";
                var value = sharpness.Steepness is not { } steepness ? "too few clear edges for a sharpness value"
                    : $"sharpness {Levels.ThousandthsOf(steepness)}" + (measures.SizeCorrection != 0 ? $", corrected to {Levels.ThousandthsOf(measures.JudgedSteepness!.Value)} for {Levels.SizeOf(measures.JudgedAnimal!)}," : "");
                parts.Add($"{value} {where}, centred at {sharpness.CentreX}, {sharpness.CentreY}");
            }
            if (measures.JudgedLight is { } light) parts.Add($"brightness {light.Median:0} of 255 there");
            if ((measures.JudgedAnimal ?? measures.Animal) is { } animal)
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"the AI model's {(measures.JudgedAtTheEyeFound ? "head" : "best guess of a head, not clear enough,")} at {animal.HeadX}, {animal.HeadY}, about {animal.HeadSize} pixels large, scores {animal.HeadScore:0.00}, the eye {animal.Eye.Score:0.00}")
                    + (animal.BodySize > 0 ? $"; the whole animal about {animal.BodySize} pixels large" : ""));
            if (measures.Animal?.Others is { } others)
                parts.Add($"the photo searched for other heads: {(others.Length == 0 ? "none" : others.Length.ToString(CultureInfo.InvariantCulture))} found");
            var exposure = new List<string>();
            if (measures.Exposure.ExposureTime is { } time) exposure.Add(time >= 1 ? $"{time:0.#} s" : $"1/{Math.Round(1 / time):0} s");
            if (measures.Exposure.FNumber is { } fNumber) exposure.Add($"f/{fNumber:0.#}");
            if (measures.Exposure.Iso is { } iso) exposure.Add($"ISO {iso}");
            if (measures.Exposure.FocalLength is { } focalLength) exposure.Add($"{focalLength:0.#} mm");
            if (exposure.Count > 0) parts.Add(string.Join(", ", exposure));
            return parts.Count > 0 ? string.Join("; ", parts) : "nothing to tell";
        }

        // E.g. "in the outline of the eye the AI model found, about 62 pixels large, and 50% of its radius around it", or the square with why
        // the eye itself isn't measured, if that's known
        private static string EyeDescribed(AnimalMeasure animal, string eyeFound)
        {
            if (animal.AtTheOutline) return string.Create(CultureInfo.InvariantCulture, $"in the outline of {eyeFound}, about {animal.Outline!.Size:0} pixels large, and {Measuring.AroundTheEye}% of its radius around it");
            var why = animal.Outline == null ? "" : animal.LooksLikeAnEye ? ", as the eye itself has too few clear edges" : ", as it doesn't look much like an eye";
            return $"in the {Measuring.SquareSize}-pixel square at {eyeFound}{why}";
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

        // Each folder of photos in the listing, the folder and those below: its JPGs are in its JPG folder and its RAWs in its
        // RAW folder, paired by their names as Cleanup does, so a RAW it keeps for a modified JPG is measured too. One with a photo
        // is measured with its own; one with RAWs only says they aren't measured (an empty list of photos); one with JPGs only isn't
        // measured, e.g. a resized copy's, unless it's the folder given, whose JPGs are measured then. The paths are compared in any
        // letter case, as the listings' are.
        internal List<FolderToMeasure> FoldersToMeasure(DirectoryInfo folder, List<ExifFile> files)
        {
            ArgumentNullException.ThrowIfNull(folder);
            ArgumentNullException.ThrowIfNull(files);
            var jpgsByPhotoFolder = files.Where(file => Raw.IsJpg(file.Name)).ToLookup(file => folders.PhotoFolderOfJpgFolder(file.Directory)?.FullName, StringComparer.OrdinalIgnoreCase);
            var rawsByPhotoFolder = files.Where(file => RawContent.CanRead(file.Name)).ToLookup(file => folders.PhotoFolderOfRawFolder(file.Directory)?.FullName, StringComparer.OrdinalIgnoreCase);
            var given = Path.TrimEndingDirectorySeparator(folder.FullName);
            var foldersToMeasure = new List<FolderToMeasure>();
            foreach (var photoFolder in jpgsByPhotoFolder.Select(jpgs => jpgs.Key).Concat(rawsByPhotoFolder.Select(raws => raws.Key)).OfType<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
            {
                var jpgs = jpgsByPhotoFolder[photoFolder].ToList();
                var raws = rawsByPhotoFolder[photoFolder].ToList();
                var rawsByName = raws.ToLookup(raw => Path.GetFileNameWithoutExtension(raw.Name), StringComparer.OrdinalIgnoreCase);
                var jpgsByRawName = jpgs.ToLookup(jpg => RawNameOf(Path.GetFileNameWithoutExtension(jpg.Name), rawsByName), StringComparer.OrdinalIgnoreCase);
                var photos = jpgsByRawName.Where(ofRaw => ofRaw.Key != null).Select(ofRaw =>
                {
                    var own = ofRaw.FirstOrDefault(jpg => string.Equals(Path.GetFileNameWithoutExtension(jpg.Name), ofRaw.Key, StringComparison.OrdinalIgnoreCase));
                    return new PhotoToMeasure(own, rawsByName[ofRaw.Key!].First(), ofRaw.Where(jpg => jpg != own).ToList());
                }).ToList();
                var rawsWithoutJpg = raws.Where(raw => !jpgsByRawName.Contains(Path.GetFileNameWithoutExtension(raw.Name))).ToList();
                if (photos.Count > 0)
                    foldersToMeasure.Add(new FolderToMeasure(new DirectoryInfo(photoFolder), photos, jpgsByRawName[null].ToList(), rawsWithoutJpg));
                else if (raws.Count > 0)
                    foldersToMeasure.Add(new FolderToMeasure(new DirectoryInfo(photoFolder), [], [], rawsWithoutJpg));
                else if (string.Equals(photoFolder, given, StringComparison.OrdinalIgnoreCase))
                    foldersToMeasure.Add(new FolderToMeasure(new DirectoryInfo(photoFolder), jpgs.Select(jpg => new PhotoToMeasure(jpg, null, [])).ToList(), [], []));
            }
            return foldersToMeasure;
        }

        // The name of the RAW a JPG belongs to, or null: its own, else the longest one it goes on from, as Cleanup takes a modified JPG
        private static string? RawNameOf(string jpgName, ILookup<string, ExifFile> rawsByName)
        {
            for (int length = jpgName.Length; length > 0; length--)
                if (rawsByName.Contains(jpgName[..length]) && Raw.IsJpgOf(jpgName, jpgName[..length])) return jpgName[..length];
            return null;
        }
    }
}
