using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FDR.Tools.Library
{
    // The library as the statistics need it, without the missing files: the pictures with shooting info, how many have none, and
    // the photos that couldn't be read, each with its place and why
    public sealed record LibraryPictures(IReadOnlyList<CountedPicture> Pictures, int WithoutInfo, IReadOnlyList<string> Unreadable)
    {
        // As the library has them, with their variables
        public IReadOnlyList<string> Roots { get; init; } = [];

        // Null if there's no library yet
        public static LibraryPictures? Read(string libraryPath) => LibraryDatabase.Read(libraryPath, database =>
        {
            var pictures = new List<CountedPicture>();
            var withoutInfo = 0;
            var languages = database.Languages().Where(language => !language.IsDeleted).ToList();
            // Few of them are different
            var textLanguages = new Dictionary<string, IReadOnlyDictionary<LibraryProperty, string>>();
            foreach (var (picture, fileNames, folders, texts) in database.PicturesToCount(languages))
                if (HasShootingInfo(picture.Info)) pictures.Add(CountedOf(picture, fileNames, folders) with { TextLanguages = LanguagesOf(texts), Searched = SearchedOf(picture, fileNames, texts) });
                else withoutInfo++;
            return new LibraryPictures(pictures, withoutInfo, database.Unreadable().Select(photo => $"{photo.Path}: {photo.Error}").ToList()) { Roots = database.Roots().Select(root => root.Path).ToList() };

            IReadOnlyDictionary<LibraryProperty, string> LanguagesOf(IReadOnlyList<PictureText> texts)
            {
                var key = string.Join(' ', texts.Select(text => $"{text.Property} {text.Language.Code}"));
                if (!textLanguages.TryGetValue(key, out var found)) textLanguages.Add(key, found = texts.GroupBy(text => text.Property).ToDictionary(group => group.Key, group => NameOf(group.Select(text => text.Language).ToList(), languages.Count)));
                return found;
            }
        });

        // The languages that one of a picture's texts is in, in their order, of all that the library has
        internal static string NameOf(IReadOnlyList<LibraryLanguage> languages, int all)
        {
            var names = languages.Select(language => language.EnglishName).ToList();
            return all == 1 ? "Given" : names.Count == 1 ? $"Only {names[0]}" : $"{string.Join(", ", names.SkipLast(1))} and {names[^1]}";
        }

        // A file corrected by hand isn't named as its picture
        private static string[] SearchedOf(LibraryPicture picture, string fileNames, IReadOnlyList<PictureText> texts) =>
            [.. fileNames.Contains(picture.ID, StringComparison.OrdinalIgnoreCase) ? (string[])[fileNames] : [fileNames, picture.ID], .. texts.Select(text => text.Value)];

        // A scan of film has none, though its scanner may name its maker as the camera. A CRW doesn't tell its exposure, but its lens.
        private static bool HasShootingInfo(PhotoInfo info) => info.Lens != null || info.Iso != null || info.Aperture != null || info.ShutterSpeed != null || info.FocalLength != null;

        private static CountedPicture CountedOf(LibraryPicture picture, string fileNames, IReadOnlyList<PictureFolder> folders)
        {
            var info = picture.Info;
            return new CountedPicture(info.Captured is { } captured ? DateOnly.FromDateTime(captured) : BaseName.DayOf(picture.ID), info.Camera, info.Lens, info.FocalLength, info.Aperture, info.ShutterSpeed, info.Iso, info.Width, info.Height, FileTypesOf(fileNames.Split('/'))) { Folders = folders };
        }

        // A JPG beside a RAW is the usual, so a phone's HEIC isn't named beside the two
        internal static string FileTypesOf(IReadOnlyCollection<string> fileNames)
        {
            var hasRaw = fileNames.Any(RawContent.CanRead);
            var hasJpg = fileNames.Any(Raw.IsJpg);
            if (hasRaw && hasJpg) return "RAW and JPG";
            var hasHeic = fileNames.Any(name => !RawContent.CanRead(name) && !Raw.IsJpg(name));
            return hasRaw ? hasHeic ? "RAW and HEIC" : "Only RAW" : hasJpg ? hasHeic ? "HEIC and JPG" : "Only JPG" : "Only HEIC";
        }
    }

    // The library kept in memory while its file is unchanged, as reading a large one takes a second or more, at each click
    public sealed class LibraryCache
    {
        // Where SQLite counts the changes in its file
        private const int ChangesAt = 24;

        private readonly Kept<LibraryPictures> pictures = new();
        private readonly Kept<LibraryProblems> problems = new();
        private readonly Kept<LibraryCondition> condition = new();

        public LibraryPictures? Load(string libraryPath) => pictures.Load(libraryPath, "", () => LibraryPictures.Read(libraryPath));

        public LibraryProblems? LoadProblems(string libraryPath, JpgAndRawFolders folders)
        {
            ArgumentNullException.ThrowIfNull(folders);
            return problems.Load(libraryPath, $"{folders.JpgFolder}/{folders.RawFolder}", () => LibraryProblems.Read(libraryPath, folders));
        }

        public LibraryCondition ConditionOf(string libraryPath) => condition.Load(libraryPath, "", () => LibraryDatabase.ConditionOf(libraryPath));

        // What was read from the library's file, with the settings it was read with
        private sealed class Kept<T>
        {
            private readonly object sync = new();
            private (string Path, DateTime Modified, uint Changes)? readFrom;
            private string? readWith;
            private T? kept;

            public T? Load(string libraryPath, string settings, Func<T?> read)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(libraryPath);
                lock (sync)
                {
                    // Looked at before the reading, so a change during it is read the next time
                    var state = StateOf(libraryPath);
                    if (state != null && state == readFrom && settings == readWith) return kept;
                    kept = read();
                    (readFrom, readWith) = (state, settings);
                    return kept;
                }
            }
        }

        // The date alone isn't enough: Windows may set it only when the program that writes the file closes it
        private static (string, DateTime, uint)? StateOf(string path)
        {
            var file = new FileInfo(path);
            if (!file.Exists) return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var start = new byte[ChangesAt + sizeof(uint)];
            return stream.ReadAtLeast(start, start.Length, false) < start.Length ? null : (path, file.LastWriteTimeUtc, System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(start.AsSpan(ChangesAt)));
        }
    }
}
