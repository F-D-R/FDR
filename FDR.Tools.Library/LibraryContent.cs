using System;
using System.Collections.Generic;
using System.Linq;

namespace FDR.Tools.Library
{
    // The library's pictures and files in memory, while an update works on them, and what a picture has from its files
    internal sealed class LibraryContent
    {
        private static readonly TimeSpan OneSecond = TimeSpan.FromSeconds(1);
        private const long TicksPerHundredth = TimeSpan.TicksPerSecond / 100;

        private readonly Dictionary<string, LibraryPicture> pictures;
        private readonly Dictionary<string, List<LibraryFile>> filesOfPictures = new(IDComparer.Instance);
        private readonly HashSet<LibraryFile> files = [];

        public LibraryContent(LibraryDatabase database)
        {
            ArgumentNullException.ThrowIfNull(database);
            pictures = database.Pictures().ToDictionary(picture => picture.ID, IDComparer.Instance);
            foreach (var file in database.Files()) Add(file);
        }

        // Only some pictures with all their files
        public LibraryContent(LibraryDatabase database, IEnumerable<string> pictureIDs)
        {
            ArgumentNullException.ThrowIfNull(database);
            pictures = pictureIDs.Select(database.Picture).OfType<LibraryPicture>().ToDictionary(picture => picture.ID, IDComparer.Instance);
            foreach (var file in pictures.Keys.SelectMany(database.FilesOf)) Add(file);
        }

        public IReadOnlyCollection<LibraryPicture> Pictures => pictures.Values;

        public IReadOnlyCollection<LibraryFile> Files => files;

        public LibraryPicture? Picture(string id) => pictures.GetValueOrDefault(id);

        public IReadOnlyList<LibraryFile> FilesOf(string pictureID) => filesOfPictures.GetValueOrDefault(pictureID, []);

        public void Add(LibraryFile file)
        {
            files.Add(file);
            if (filesOfPictures.TryGetValue(file.PictureID, out var ofPicture)) ofPicture.Add(file);
            else filesOfPictures.Add(file.PictureID, [file]);
        }

        public void Remove(LibraryFile file)
        {
            files.Remove(file);
            filesOfPictures[file.PictureID].Remove(file);
        }

        public void ChangePicture(LibraryFile file, LibraryPicture picture)
        {
            Remove(file);
            file.PictureID = picture.ID;
            Add(file);
        }

        public LibraryPicture AddPicture(string id)
        {
            var picture = new LibraryPicture(id);
            pictures.Add(id, picture);
            return picture;
        }

        public void Remove(LibraryPicture picture)
        {
            pictures.Remove(picture.ID);
            filesOfPictures.Remove(picture.ID);
        }

        // Whether the file is named as the picture, not an edited version of it
        public static bool IsNamedAsItsPicture(LibraryFile file) => IDComparer.Instance.Equals(System.IO.Path.GetFileNameWithoutExtension(Verify.WithoutInvalidMarker(file.Name)), file.PictureID);

        // Whether the user gave the file another picture than the one its name tells, e.g. as it was published under another name
        public static bool IsCorrected(LibraryFile file) => !IDComparer.Instance.Equals(BaseName.Of(file.Name), file.PictureID);

        // A RAW has the fraction of the second, a JPG saved by another program may not, and a drone writes neither, but its JPG's
        // time often a second later than its RAW's
        public static bool AreOfTheSameShot(DateTime one, DateTime other) => HundredthOf(one) == HundredthOf(other)
            || (one - other).Duration() <= OneSecond && Math.Min(one.Ticks % TimeSpan.TicksPerSecond, other.Ticks % TimeSpan.TicksPerSecond) == 0;

        // Photos of a burst have the same second
        public static long HundredthOf(DateTime time) => time.Ticks / TicksPerHundredth;

        // Each value from the first one that has it, of the same shot only, and the time with its fraction if one has that. The
        // size isn't merged.
        public static PhotoInfo Merged(IReadOnlyList<PhotoInfo> infos)
        {
            var captured = infos.Select(info => info.Captured).FirstOrDefault(time => time != null);
            var ofTheShot = infos.Where(info => info.Captured == null || AreOfTheSameShot(info.Captured.Value, captured!.Value)).ToList();
            captured = ofTheShot.Select(info => info.Captured).FirstOrDefault(time => time?.Ticks % TimeSpan.TicksPerSecond > 0) ?? captured;
            T First<T>(Func<PhotoInfo, T> value) => ofTheShot.Select(value).FirstOrDefault(one => one != null)!;
            var place = ofTheShot.FirstOrDefault(info => info.Latitude != null);
            return new PhotoInfo()
            {
                Captured = captured, TimeZone = First(info => info.TimeZone), Camera = First(info => info.Camera), Lens = First(info => info.Lens), Iso = First(info => info.Iso), Aperture = First(info => info.Aperture),
                ShutterSpeed = First(info => info.ShutterSpeed), FocalLength = First(info => info.FocalLength), ExposureCompensation = First(info => info.ExposureCompensation), FocusDistance = First(info => info.FocusDistance),
                Latitude = place?.Latitude, Longitude = place?.Longitude, Altitude = place?.Altitude
            };
        }

        // A file named as the picture tells more of it than an edited one, and a RAW more than a JPG
        public static int RankOf(LibraryFile file) => (IsNamedAsItsPicture(file) ? 2 : 0) + (RawContent.CanRead(file.Name) ? 1 : 0);

        public static IOrderedEnumerable<LibraryFile> BestFirst(IEnumerable<LibraryFile> files) => files.OrderByDescending(RankOf).ThenBy(file => file.Folder, StringComparer.Ordinal).ThenBy(file => file.Name, StringComparer.Ordinal);

        // The picture gets the info of its files read now, given with them. What it had is from its other files, which aren't
        // read again, so it has the place of the best of them. Returns the files to save beside the picture.
        public IReadOnlyList<LibraryFile> SetInfo(LibraryPicture picture, IReadOnlyList<(LibraryFile File, PhotoInfo Info)> read)
        {
            var others = FilesOf(picture.ID).Except(read.Select(one => one.File)).ToList();
            var ordered = read.OrderByDescending(one => RankOf(one.File)).ThenBy(one => one.File.Folder, StringComparer.Ordinal).ThenBy(one => one.File.Name, StringComparer.Ordinal).Select(one => one.Info).ToList();
            var best = others.Where(file => file.MissingSince == null && file.Error == null).Select(RankOf).DefaultIfEmpty(-1).Max();
            if (others.Count > 0) ordered.Insert(read.Count(one => RankOf(one.File) > best), picture.Info);
            var times = others.Select(file => (File: file, Time: TimeOf(file))).ToList();
            return SetInfo(picture, Merged(ordered), [.. times, .. read.Select(one => (one.File, one.Info.Captured))]).Union(read.Select(one => one.File)).ToList();
        }

        // A file's shooting time: its own, or its picture's
        public DateTime? TimeOf(LibraryFile file) => file.Captured ?? Picture(file.PictureID)?.Info.Captured;

        // Returns the files whose own time changed, which they have only where it isn't the picture's. That doesn't mean another
        // shot, see AreOfTheSameShot.
        public IReadOnlyList<LibraryFile> SetInfo(LibraryPicture picture, PhotoInfo info, IReadOnlyList<(LibraryFile File, DateTime? Time)> times)
        {
            var changed = new List<LibraryFile>();
            foreach (var (file, time) in times)
            {
                var own = time == info.Captured ? null : time;
                if (own == file.Captured) continue;
                file.Captured = own;
                changed.Add(file);
            }
            var (width, height) = OriginalSizeOf(picture.ID);
            picture.Info = info with { Width = width, Height = height };
            return changed;
        }

        // The RAW's, or without one the size of the file named as the picture, the largest of its copies. As the photo is shown:
        // the user may have turned the JPG only.
        private (int? Width, int? Height) OriginalSizeOf(string pictureID)
        {
            var sized = FilesOf(pictureID).Where(file => file.Width != null && file.Height != null).ToList();
            if (sized.Any(file => file.MissingSince == null)) sized.RemoveAll(file => file.MissingSince != null);
            LibraryFile? Largest(bool raw) => sized.Where(file => RawContent.CanRead(file.Name) == raw && (raw || IsNamedAsItsPicture(file))).MaxBy(file => (long)file.Width!.Value * file.Height!.Value);
            var original = Largest(true);
            var jpg = Largest(false);
            if (original == null) return (jpg?.Width, jpg?.Height);
            var isTurned = jpg != null && original.Width > original.Height != jpg.Width > jpg.Height && Math.Abs((double)original.Width!.Value / original.Height!.Value * jpg.Width!.Value / jpg.Height!.Value - 1) < 0.02;
            return isTurned ? (original.Height, original.Width) : (original.Width, original.Height);
        }

        // As SQLite's nocase: the letters of ASCII only
        public sealed class IDComparer : IEqualityComparer<string>
        {
            public static readonly IDComparer Instance = new();

            public bool Equals(string? one, string? other)
            {
                if (one == null || other == null || one.Length != other.Length) return ReferenceEquals(one, other);
                for (var n = 0; n < one.Length; n++)
                    if (Lower(one[n]) != Lower(other[n])) return false;
                return true;
            }

            public int GetHashCode(string id)
            {
                var hash = new HashCode();
                foreach (var letter in id) hash.Add(Lower(letter));
                return hash.ToHashCode();
            }

            private static char Lower(char letter) => char.IsAsciiLetterUpper(letter) ? (char)(letter | 0x20) : letter;
        }
    }
}
