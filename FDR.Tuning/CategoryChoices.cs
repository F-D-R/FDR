using System.ComponentModel.DataAnnotations;
using FDR.Tools.Library;

namespace FDR.Tuning
{
    // Where the category wizard's photos come from
    public enum PhotoSource
    {
        [Display(Name = "New photos")]
        Library,
        [Display(Name = "Samples not checked yet")]
        NotChecked,
        [Display(Name = "Samples with an answer")]
        Checked
    }

    // How new photos follow each other
    public enum PhotoOrder
    {
        [Display(Name = "Shooting time, newest day first")]
        NewestFirst,
        [Display(Name = "Shooting time, oldest day first")]
        OldestFirst,
        [Display(Name = "Random")]
        Random
    }

    // The least time between two new photos, in seconds: ones taken right after each other are much alike, but a kind the user has
    // few of needs them too
    public enum PhotoStep
    {
        [Display(Name = "Each photo")]
        EachPhoto = 0,
        [Display(Name = "10 seconds")]
        TenSeconds = 10,
        [Display(Name = "30 seconds")]
        ThirtySeconds = 30,
        [Display(Name = "1 minute")]
        OneMinute = 60,
        [Display(Name = "5 minutes")]
        FiveMinutes = 300
    }

    // What the user looks for. The folder and the ones after it are for new photos, the answer for samples with one; null is any.
    public sealed record CategoryChoices(PhotoSource Source, string? Folder, SampleCategory? MostlyShows, string? Camera, string? Orientation, string? PictureSize, bool? IsTracked, PhotoOrder Order, PhotoStep Step, CategoryAnswer? Answer)
    {
        internal bool Fits(LibraryPhoto photo) =>
            (Camera == null || (photo.Camera ?? LibraryStatistics.NotGiven) == Camera)
            && (Orientation == null || LibraryStatistics.OrientationOf(photo.Width, photo.Height, photo.Orientation) == Orientation)
            && (PictureSize == null || LibraryStatistics.PictureSizeOf(photo.Width, photo.Height) == PictureSize)
            // Only these tell what the camera tracked, so the others needn't be opened to see it
            && (IsTracked != true || RawContent.FormatOf(photo.Name) == RawFormat.Cr3);

        // The library's folders to look in: a folder with this place or name, with all below it, else every one with the text in it.
        // The photos that can't be samples are left out last, so a year without any doesn't find other folders by a part of their
        // names.
        internal IReadOnlyList<LibraryFolder> FoldersOf(PhotoLibrary library, IReadOnlyList<(string Folder, IReadOnlyCollection<SampleCategory> Categories)> sampleFolders)
        {
            var folders = library.Folders.Values.ToList();
            if (Folder?.Trim().Replace('\\', '/').TrimEnd('/') is { Length: > 0 } text)
            {
                var below = folders.Where(folder => $"/{folder.Folder}/".Contains($"/{text}/", StringComparison.OrdinalIgnoreCase)).ToList();
                folders = below.Count > 0 ? below : folders.Where(folder => folder.Folder.Contains(text, StringComparison.OrdinalIgnoreCase)).ToList();
            }
            // The mark of the closest sample folder above counts
            if (MostlyShows is { } category)
                folders = folders.Where(folder => sampleFolders.Where(sample => IsIn(folder.Folder, sample.Folder)).OrderByDescending(sample => sample.Folder.Length).Take(1).Any(sample => sample.Categories.Contains(category))).ToList();
            var offered = library.WithRawAndJpg().Folders;
            return folders.Select(folder => offered.GetValueOrDefault(folder.Folder)).OfType<LibraryFolder>().ToList();
        }

        private static bool IsIn(string folder, string other) =>
            folder.StartsWith(other, PhotoLibrary.FolderComparer == StringComparer.Ordinal ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase) && (folder.Length == other.Length || folder[other.Length] == '/');
    }
}
