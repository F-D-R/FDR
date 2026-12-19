using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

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

        // A photo is a JPG, as Rate measures it; its RAW is null in a folder of JPGs only
        internal sealed record PhotoToRate(ExifFile Jpg, ExifFile? Raw);

        // A folder of photos to rate, and what it leaves out: the JPGs without a RAW of the same name (crops, panoramas, a phone's
        // photos) and the RAWs without their JPG (not converted yet)
        internal sealed record FolderToRate(DirectoryInfo Folder, List<PhotoToRate> Photos, List<ExifFile> JpgsWithoutRaw, List<ExifFile> RawsWithoutJpg);

        // A photo's AF place, or why it has none, and whether that's because its RAW couldn't be read
        internal sealed record AutofocusReading(AutofocusPlace? Place, string? WhyNone, bool Failed);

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
            reporter.Status($"Photos to rate: {toRate.Sum(folderToRate => folderToRate.Photos.Count)}, in {toRate.Count} {(toRate.Count == 1 ? "folder" : "folders")}");
            foreach (var folderToRate in toRate) ReportAutofocusPlaces(folderToRate, token);
        }

        // Each folder says what its photos' AF places are, each photo's in the details; the RAWs that can't be read are warned of
        private void ReportAutofocusPlaces(FolderToRate folderToRate, CancellationToken token)
        {
            var photos = folderToRate.Photos;
            var folder = folderToRate.Folder.FullName;
            var readings = new AutofocusReading[photos.Count];
            Common.ParallelForEach(Enumerable.Range(0, photos.Count), 8, token, done => $"Rate cancelled after reading the AF places of {done} of {photos.Count} photos in {folder}.",
                index => readings[index] = ReadAutofocusPlace(photos[index]));

            var counts = new List<string>();
            foreach (var part in new[] { TrackedPart.Eye, TrackedPart.Face, TrackedPart.Head, TrackedPart.Body })
                counts.Add($"{part.GetDisplayName()} in {readings.Count(reading => reading.Place is { TracksAPart: true, TrackedBox: not null } place && place.Tracked == part)}");
            counts.Add($"the AF area in {readings.Count(reading => reading.Place?.Box != null && reading.Place is not { TracksAPart: true, TrackedBox: not null })}");
            counts.Add($"none in {readings.Count(reading => reading.Place?.Box == null)}");
            reporter.Info($"AF places of the {photos.Count} {(photos.Count == 1 ? "photo" : "photos")} in {folder}: {string.Join(", ", counts.Where(count => !count.EndsWith(" in 0", StringComparison.Ordinal)))}");

            var failed = readings.Count(reading => reading.Failed);
            if (failed > 0) reporter.Warning($"RAWs whose AF place can't be read: {failed} in {folder}");
            for (int index = 0; index < photos.Count; index++)
            {
                var reading = readings[index];
                if (reading.Failed)
                    reporter.Verbose($"Can't read the AF place of {photos[index].Raw!.FullName}: {reading.WhyNone}");
                else if (reading.Place?.Box is { } box)
                    reporter.Verbose($"AF place of {photos[index].Jpg.FullName}: {Described(reading.Place, box)}");
                else
                    reporter.Verbose($"No AF place for {photos[index].Jpg.FullName}: {reading.WhyNone}");
            }
        }

        // E.g. "the eye, 156×156 pixels centred at 4956, 3101 (an animal; Flexible Zone AF 3, continuous AF)"
        private static string Described(AutofocusPlace place, AutofocusBox box)
        {
            var what = place is { TracksAPart: true, TrackedBox: not null } ? place.Tracked.GetDisplayName() : "the AF area";
            var tracking = new List<string>();
            if (place.Subject is not (DetectedSubject.NotRecorded or DetectedSubject.Nothing)) tracking.Add(place.Subject.GetDisplayName());
            if (place.Tracked == TrackedPart.Nothing) tracking.Add("nothing tracked");
            var settings = new List<string>();
            if (place.AreaMode != null) settings.Add(place.AreaMode);
            if (place.FocusMode != FocusMode.NotRecorded) settings.Add(place.FocusMode.GetDisplayName());
            var details = string.Join("; ", new[] { string.Join(", ", tracking), string.Join(", ", settings) }.Where(part => part.Length > 0));
            return $"{what}, {box.Width}×{box.Height} pixels centred at {box.CentreX}, {box.CentreY}{(details.Length > 0 ? $" ({details})" : "")}";
        }

        // The AF place from the photo's RAW, by the reader of its camera
        internal static AutofocusReading ReadAutofocusPlace(PhotoToRate photo)
        {
            ArgumentNullException.ThrowIfNull(photo);
            if (photo.Raw == null) return new AutofocusReading(null, "it has no RAW", false);
            try
            {
                // The structures only: a CR3's lie in its first 200 KB, and the 1 MB a conversion reads, which brings the preview too,
                // took half as long again from the NAS
                using var handle = File.OpenHandle(photo.Raw.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
                var file = new FileParts(handle, 256 * 1024);
                var content = RawContent.Read(file, photo.Raw.Name, true);
                var reader = AutofocusReaders.For(content);
                if (reader == null) return new AutofocusReading(null, $"the AF place of its camera isn't read yet ({AutofocusReaders.CameraOf(content)})", false);
                var place = reader.Read(file, content);
                return new AutofocusReading(place, place.Box == null ? "the camera recorded no AF area" : null, false);
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                return new AutofocusReading(null, exception.Message, true);
            }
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
