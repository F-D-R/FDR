using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace FDR.Tools.Library
{
    // What the library can't resolve by itself, in the page's order
    public enum LibraryProblemType
    {
        [Display(Name = "Same name")]
        SameName,
        [Display(Name = "Same shot")]
        SameShot,
        [Display(Name = "Another day")]
        AnotherDay,
        [Display(Name = "Missing files")]
        MissingFiles
    }

    public sealed record ProblemFile(long ID, PictureFolder Folder, string Name, long? Size, DateTime? Modified)
    {
        // As it was at the last update (see LibraryPhoto)
        public string? Version => Size is { } size && Modified is { } modified ? LibraryPhoto.VersionOf(size, modified) : null;
    }

    // The files of one shot with the same base name
    public sealed record ProblemShot(string BaseName, DateTime? Captured, IReadOnlyList<ProblemFile> Files)
    {
        // The best of its files that has a picture to show, or null
        public ProblemFile? Shown => Files.FirstOrDefault(file => LibraryPhoto.CanBeShown(file.Name));
    }

    // Different shots with the same base name
    public sealed record SameNameCase(string BaseName, IReadOnlyList<ProblemShot> Shots);

    // One shot with two or more base names. Exact copies have the same file in each of them.
    public sealed record SameShotCase(bool AreExactCopies, IReadOnlyList<ProblemShot> Names)
    {
        // The base name the picture should have
        public string Suggested => Names.OrderByDescending(name => BaseName.DayOf(name.BaseName) != null).ThenByDescending(name => name.Files.Any(file => RawContent.CanRead(file.Name))).ThenByDescending(name => name.Files.Count).First().BaseName;
    }

    // The photos of a folder whose name has another day than the one they were taken on
    public sealed record AnotherDayCase(PictureFolder Folder, DateOnly FirstNamed, DateOnly LastNamed, DateTime FirstCaptured, DateTime LastCaptured, IReadOnlyList<ProblemShot> Pictures);

    // The files of a folder that aren't at their places anymore, found out from the first time to the last, in UTC
    public sealed record MissingFilesCase(PictureFolder Folder, DateTime First, DateTime Last, IReadOnlyList<ProblemFile> Files);

    // The problems in the library that the user has to resolve (see docs/analysis.md, The photo library with keywords)
    public sealed class LibraryProblems
    {
        // Photos taken before this hour may have the day before in their name
        public const int NightEndsAt = 6;

        private readonly IReadOnlyDictionary<long, string> roots;

        private LibraryProblems(LibraryContent content, IEnumerable<LibraryRoot> roots, JpgAndRawFolders folders)
        {
            this.roots = roots.ToDictionary(root => root.ID, root => root.Path);
            HasPhotos = content.Files.Count > 0;
            var pictures = content.Pictures.Select(picture => (Picture: picture, Shots: ShotsOf(content, picture))).ToList();
            SameName = pictures.Where(one => one.Shots.Count > 1).Select(one => new SameNameCase(one.Picture.ID, one.Shots.Select(ShownOf).ToList())).OrderBy(one => one.BaseName, StringComparer.OrdinalIgnoreCase).ToList();
            SameShot = SameShotIn(pictures.SelectMany(one => one.Shots).ToList());
            AnotherDay = AnotherDayIn(pictures.Where(one => one.Shots.Count > 0).Select(one => one.Shots.MaxBy(shot => shot.Files.Max(LibraryContent.RankOf))!), folders);
            MissingFiles = MissingIn(content);
        }

        // Whether the library has any, also missing ones
        public bool HasPhotos { get; }

        // As the library has them, with their variables
        public IReadOnlyList<string> Roots => roots.Values.Order(StringComparer.Ordinal).ToList();

        public IReadOnlyList<SameNameCase> SameName { get; }

        public IReadOnlyList<SameShotCase> SameShot { get; }

        public IReadOnlyList<AnotherDayCase> AnotherDay { get; }

        public IReadOnlyList<MissingFilesCase> MissingFiles { get; }

        public int CountOf(LibraryProblemType type) => type switch
        {
            LibraryProblemType.SameName => SameName.Count,
            LibraryProblemType.SameShot => SameShot.Count,
            LibraryProblemType.AnotherDay => AnotherDay.Count,
            _ => MissingFiles.Count
        };

        // Null if there's no library yet
        public static LibraryProblems? Read(string libraryPath, JpgAndRawFolders folders)
        {
            ArgumentNullException.ThrowIfNull(folders);
            using var database = LibraryDatabase.OpenToRead(libraryPath);
            if (database == null) return null;
            try
            {
                return In(new LibraryContent(database), database.Roots(), folders);
            }
            catch (SqliteException exception)
            {
                throw new InvalidDataException($"The library {libraryPath} can't be read: {exception.Message}", exception);
            }
        }

        internal static LibraryProblems In(LibraryContent content, IEnumerable<LibraryRoot> roots, JpgAndRawFolders folders) => new(content, roots, folders);

        // The files of a picture that are there and show the same shot, and its time, with its fraction if one of them has that
        private sealed class Shot(LibraryPicture picture)
        {
            public LibraryPicture Picture { get; } = picture;

            public DateTime? Time { get; set; }

            public List<LibraryFile> Files { get; } = [];
        }

        private static bool HasFraction(DateTime time) => time.Ticks % TimeSpan.TicksPerSecond > 0;

        // In the order of their times, none if all its files are missing
        private static IReadOnlyList<Shot> ShotsOf(LibraryContent content, LibraryPicture picture)
        {
            var shots = new List<Shot>();
            var ofPicture = picture.Info.Captured;
            foreach (var (file, time) in content.FilesOf(picture.ID).Where(file => file.MissingSince == null)
                .Select(file => (File: file, Time: file.Captured is { } own && ofPicture is { } captured && LibraryContent.AreOfTheSameShot(own, captured) ? captured : file.Captured ?? ofPicture)).OrderBy(one => one.Time))
            {
                var shot = shots.FirstOrDefault(one => time == null || one.Time == null || LibraryContent.AreOfTheSameShot(one.Time.Value, time.Value));
                if (shot == null) shots.Add(shot = new Shot(picture));
                if (time != null && (shot.Time == null || HasFraction(time.Value) && !HasFraction(shot.Time.Value))) shot.Time = time;
                shot.Files.Add(file);
            }
            return shots;
        }

        private ProblemShot ShownOf(Shot shot) => ShownOf(shot, []);

        // The copies first, so they're the ones shown
        private ProblemShot ShownOf(Shot shot, IReadOnlyCollection<(string? Hash, long? Size)> copies) =>
            new(shot.Picture.ID, shot.Time, shot.Files.OrderByDescending(file => copies.Contains((file.Hash, file.Size))).ThenByDescending(LibraryContent.RankOf).ThenBy(file => file.Folder, StringComparer.Ordinal).ThenBy(file => file.Name, StringComparer.Ordinal).Select(ShownOf).ToList());

        private ProblemFile ShownOf(LibraryFile file) => new(file.ID, new PictureFolder(roots[file.RootID], file.Folder), file.Name, file.Size, file.Modified);

        // By the content of their files, or by the camera and the time to the hundredth: photos of a burst have the same second. A
        // panorama has the time of its first photo.
        private IReadOnlyList<SameShotCase> SameShotIn(IReadOnlyList<Shot> shots)
        {
            var cases = new Dictionary<Shot, List<Shot>>();
            void Tie(IEnumerable<Shot> same)
            {
                List<Shot>? tied = null;
                foreach (var shot in same)
                {
                    if (!cases.TryGetValue(shot, out var others)) cases.Add(shot, others = [shot]);
                    tied ??= others;
                    if (tied == others) continue;
                    var (into, from) = tied.Count < others.Count ? (others, tied) : (tied, others);
                    into.AddRange(from);
                    foreach (var one in from) cases[one] = into;
                    tied = into;
                }
            }
            var byContent = shots.SelectMany(shot => shot.Files.Select(file => file.Hash).OfType<string>(), (shot, hash) => (Shot: shot, Hash: hash)).GroupBy(one => one.Hash, one => one.Shot);
            var byTime = shots.Where(shot => shot.Picture.Info.Camera != null && shot.Time is { } time && HasFraction(time) && !IsPanorama(shot.Picture))
                .GroupBy(shot => (shot.Picture.Info.Camera, Hundredth: LibraryContent.HundredthOf(shot.Time!.Value)));
            foreach (var same in byContent.Where(one => one.Skip(1).Any())) Tie(same);
            foreach (var same in byTime.Where(one => one.Skip(1).Any())) Tie(same);
            return cases.Values.Distinct().Where(tied => tied.Select(shot => shot.Picture).Distinct().Skip(1).Any())
                .Select(tied => (Shots: tied, Copies: CopiesIn(tied)))
                .Select(one => new SameShotCase(one.Copies.Count > 0, one.Shots.OrderBy(shot => shot.Picture.ID, StringComparer.OrdinalIgnoreCase).Select(shot => ShownOf(shot, one.Copies)).ToList()))
                .OrderBy(one => one.Names.Min(name => name.Captured)).ThenBy(one => one.Names[0].BaseName, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static bool IsPanorama(LibraryPicture picture) => BaseName.IsOfMorePhotos(picture.ID) || LibraryStatistics.IsPanorama(picture.Info.Width, picture.Info.Height);

        // The files that all of them have, by hash and size: the hash is without the recipe that Digital Photo Professional may
        // have saved into a file
        private static IReadOnlyCollection<(string? Hash, long? Size)> CopiesIn(IEnumerable<Shot> shots) =>
            shots.Select(shot => shot.Files.Where(file => file.Hash != null).Select(file => (file.Hash, file.Size))).Aggregate((one, other) => one.Intersect(other)).ToList();

        private IReadOnlyList<AnotherDayCase> AnotherDayIn(IEnumerable<Shot> shots, JpgAndRawFolders folders)
        {
            var found = new List<(Shot Shot, DateOnly Named, DateTime Captured)>();
            foreach (var shot in shots)
                if (shot.Picture.Info is { Camera: not null } && shot.Time is { } captured && BaseName.DayOf(shot.Picture.ID) is { } named && !IsOfTheDay(captured, named)) found.Add((shot, named, captured));
            return found.GroupBy(one => PhotoFolderOf(one.Shot.Files.MaxBy(LibraryContent.RankOf)!, folders))
                .Select(ofFolder => new AnotherDayCase(ofFolder.Key, ofFolder.Min(one => one.Named), ofFolder.Max(one => one.Named), ofFolder.Min(one => one.Captured), ofFolder.Max(one => one.Captured),
                    ofFolder.OrderBy(one => one.Shot.Picture.ID, StringComparer.OrdinalIgnoreCase).Select(one => ShownOf(one.Shot)).ToList()))
                .OrderBy(one => one.Folder.Root, StringComparer.Ordinal).ThenBy(one => one.Folder.Path, StringComparer.Ordinal).ToList();
        }

        private static bool IsOfTheDay(DateTime captured, DateOnly named)
        {
            var days = DateOnly.FromDateTime(captured).DayNumber - named.DayNumber;
            return days == 0 || days == 1 && captured.Hour < NightEndsAt;
        }

        // The one above its RAW or its JPG folder, as the two are one folder of photos
        private PictureFolder PhotoFolderOf(LibraryFile file, JpgAndRawFolders folders)
        {
            var above = file.Folder.LastIndexOf('/');
            var name = file.Folder[(above + 1)..];
            var isPartOfOne = name.Equals(folders.RawFolder, StringComparison.OrdinalIgnoreCase) || name.Equals(folders.JpgFolder, StringComparison.OrdinalIgnoreCase);
            return new PictureFolder(roots[file.RootID], !isPartOfOne ? file.Folder : above < 0 ? "" : file.Folder[..above]);
        }

        private IReadOnlyList<MissingFilesCase> MissingIn(LibraryContent content) =>
            content.Files.Where(file => file.MissingSince != null).GroupBy(file => new PictureFolder(roots[file.RootID], file.Folder))
                .Select(ofFolder => new MissingFilesCase(ofFolder.Key, ofFolder.Min(file => file.MissingSince!.Value), ofFolder.Max(file => file.MissingSince!.Value), ofFolder.OrderBy(file => file.Name, StringComparer.Ordinal).Select(ShownOf).ToList()))
                .OrderBy(one => one.Folder.Root, StringComparer.Ordinal).ThenBy(one => one.Folder.Path, StringComparer.Ordinal).ToList();
    }
}
