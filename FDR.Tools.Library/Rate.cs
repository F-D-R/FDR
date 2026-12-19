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
