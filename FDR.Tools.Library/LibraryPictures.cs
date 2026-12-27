using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace FDR.Tools.Library
{
    // The library as the statistics need it, without the missing files: the pictures with shooting info, how many have none, and
    // the photos that couldn't be read, each with its place and why
    public sealed record LibraryPictures(IReadOnlyList<CountedPicture> Pictures, int WithoutInfo, IReadOnlyList<string> Unreadable)
    {
        // As the library has them, with their variables
        public IReadOnlyList<string> Roots { get; init; } = [];

        // Null if there's no library yet
        public static LibraryPictures? Read(string libraryPath)
        {
            using var database = LibraryDatabase.OpenToRead(libraryPath);
            if (database == null) return null;
            try
            {
                var pictures = new List<CountedPicture>();
                var withoutInfo = 0;
                foreach (var (picture, fileNames, folders) in database.PicturesToCount())
                    if (HasShootingInfo(picture.Info)) pictures.Add(CountedOf(picture, fileNames, folders));
                    else withoutInfo++;
                return new LibraryPictures(pictures, withoutInfo, database.Unreadable().Select(photo => $"{photo.Path}: {photo.Error}").ToList()) { Roots = database.Roots().Select(root => root.Path).ToList() };
            }
            catch (SqliteException exception)
            {
                throw new InvalidDataException($"The library {libraryPath} can't be read: {exception.Message}", exception);
            }
        }

        // A scan of film has none, though its scanner may name its maker as the camera. A CRW doesn't tell its exposure, but its lens.
        private static bool HasShootingInfo(PhotoInfo info) => info.Lens != null || info.Iso != null || info.Aperture != null || info.ShutterSpeed != null || info.FocalLength != null;

        private static CountedPicture CountedOf(LibraryPicture picture, IReadOnlyCollection<string> fileNames, IReadOnlyList<PictureFolder> folders)
        {
            var info = picture.Info;
            return new CountedPicture(info.Captured is { } captured ? DateOnly.FromDateTime(captured) : BaseName.DayOf(picture.ID), info.Camera, info.Lens, info.FocalLength, info.Aperture, info.ShutterSpeed, info.Iso, info.Width, info.Height, FileTypesOf(fileNames)) { Folders = folders };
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

        public LibraryPictures? Load(string libraryPath) => pictures.Load(libraryPath, "", () => LibraryPictures.Read(libraryPath));

        public LibraryProblems? LoadProblems(string libraryPath, JpgAndRawFolders folders)
        {
            ArgumentNullException.ThrowIfNull(folders);
            return problems.Load(libraryPath, $"{folders.JpgFolder}/{folders.RawFolder}", () => LibraryProblems.Read(libraryPath, folders));
        }

        // What was read from the library's file, with the settings it was read with
        private sealed class Kept<T> where T : class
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
