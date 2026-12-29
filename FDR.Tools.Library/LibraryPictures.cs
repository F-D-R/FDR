using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace FDR.Tools.Library
{
    public enum PictureOrder
    {
        [Display(Name = "By name")]
        ByName,
        [Display(Name = "Newest first")]
        NewestFirst,
        [Display(Name = "Random")]
        Random
    }

    // The library without the missing files: the pictures, in the order of their names, and the photos that couldn't be read, each
    // with its place and why
    public sealed record LibraryPictures(IReadOnlyList<CountedPicture> All, IReadOnlyList<string> Unreadable)
    {
        // With shooting info, which the statistics are of
        public IReadOnlyList<CountedPicture> Pictures { get; } = All.Where(picture => picture.HasShootingInfo).ToList();

        public int WithoutInfo => All.Count - Pictures.Count;

        // As the library has them, with their variables
        public IReadOnlyList<string> Roots { get; init; } = [];

        // Null if there's no library yet
        public static LibraryPictures? Read(string libraryPath) => LibraryDatabase.Read(libraryPath, database =>
        {
            var pictures = new List<CountedPicture>();
            var languages = database.Languages().Where(language => !language.IsDeleted).ToList();
            var withTextsOfFiles = database.PicturesWithTextsOfFiles(LibraryTexts.FieldsOf(languages)).ToHashSet(LibraryContent.IDComparer.Instance);
            // Few of them are different
            var textLanguages = new Dictionary<string, IReadOnlyDictionary<LibraryProperty, string>>();
            foreach (var (picture, fileNames, folders, texts) in database.PicturesToCount(languages))
                pictures.Add(CountedOf(picture, fileNames, folders) with { TextLanguages = LanguagesOf(texts), HasTextsOfFiles = withTextsOfFiles.Contains(picture.ID), Searched = SearchedOf(picture, fileNames, texts) });
            return new LibraryPictures(pictures.OrderBy(picture => picture.ID, StringComparer.OrdinalIgnoreCase).ToList(), database.Unreadable().Select(photo => $"{photo.Path}: {photo.Error}").ToList()) { Roots = database.Roots().Select(root => root.Path).ToList() };

            IReadOnlyDictionary<LibraryProperty, string> LanguagesOf(IReadOnlyList<PictureText> texts)
            {
                var key = string.Join(' ', texts.Select(text => $"{text.Property} {text.Language.Code}"));
                if (!textLanguages.TryGetValue(key, out var found)) textLanguages.Add(key, found = texts.GroupBy(text => text.Property).ToDictionary(group => group.Key, group => NameOf(group.Select(text => text.Language).ToList(), languages.Count)));
                return found;
            }
        });

        // The ones a filter finds. With the newest first the ones without a day are the last. Each number has a random order of its own.
        public IReadOnlyList<CountedPicture> Find(LibraryFilter filter, PictureOrder order, int randomNumber)
        {
            var found = LibraryStatistics.Find(CountedFor(filter), filter);
            return order switch
            {
                PictureOrder.NewestFirst => found.OrderByDescending(picture => picture.Captured ?? picture.Day?.ToDateTime(TimeOnly.MinValue)).ThenByDescending(picture => picture.ID, StringComparer.OrdinalIgnoreCase).ToList(),
                PictureOrder.Random => InTurnOfDays(found, randomNumber),
                _ => found
            };
        }

        // One picture of each day first, then a second one of each, as otherwise the days with the most pictures would fill the list
        private static List<CountedPicture> InTurnOfDays(IEnumerable<CountedPicture> pictures, int randomNumber) =>
            pictures.Select(picture => (Picture: picture, Place: RandomPlaceOf(picture, randomNumber))).GroupBy(one => one.Picture.Day)
                .SelectMany(day => day.OrderBy(one => one.Place).Select((one, turn) => (one.Picture, one.Place, Turn: turn)))
                .OrderBy(one => one.Turn).ThenBy(one => one.Place).Select(one => one.Picture).ToList();

        // From its name, so the others keep their order when one isn't found anymore
        private static ulong RandomPlaceOf(CountedPicture picture, int randomNumber) => BinaryPrimitives.ReadUInt64LittleEndian(SHA256.HashData(Encoding.UTF8.GetBytes($"{randomNumber} {picture.ID}")));

        // The values to choose from by each property, with the filter. For a chosen one the others are there too.
        public IReadOnlyDictionary<LibraryProperty, IReadOnlyList<LibraryCount>> ChoicesOf(LibraryFilter filter)
        {
            var choices = LibraryStatistics.Of(CountedFor(filter), filter).Counts.ToDictionary();
            foreach (var property in filter.Values.Keys)
            {
                var others = filter with { Values = filter.Values.Where(value => value.Key != property).ToDictionary() };
                choices[property] = LibraryStatistics.Of(CountedFor(others), others).Counts[property];
            }
            return choices;
        }

        // Without the scans of film where the filter leaves them out, so the sizes are grouped as in the statistics
        private IReadOnlyList<CountedPicture> CountedFor(LibraryFilter filter) => filter.Values.GetValueOrDefault(LibraryProperty.ShootingInfo) == LibraryStatistics.Given ? Pictures : All;

        // The languages that one of a picture's texts is in, in their order, of all that the library has
        internal static string NameOf(IReadOnlyList<LibraryLanguage> languages, int all)
        {
            var names = languages.Select(language => language.EnglishName).ToList();
            return all == 1 ? LibraryStatistics.Given : names.Count == 1 ? $"Only {names[0]}" : $"{string.Join(", ", names.SkipLast(1))} and {names[^1]}";
        }

        // A file corrected by hand isn't named as its picture
        private static string[] SearchedOf(LibraryPicture picture, string fileNames, IReadOnlyList<PictureText> texts) =>
            [.. fileNames.Contains(picture.ID, StringComparison.OrdinalIgnoreCase) ? (string[])[fileNames] : [fileNames, picture.ID], .. texts.Select(text => text.Value)];

        private static CountedPicture CountedOf(LibraryPicture picture, string fileNames, IReadOnlyList<PictureFolder> folders)
        {
            var info = picture.Info;
            return new CountedPicture(info.Captured is { } captured ? DateOnly.FromDateTime(captured) : BaseName.DayOf(picture.ID), info.Camera, info.Lens, info.FocalLength, info.Aperture, info.ShutterSpeed, info.Iso, info.Width, info.Height, FileTypesOf(fileNames.Split('/'))) { ID = picture.ID, Captured = info.Captured, Folders = folders };
        }

        // A JPG beside a RAW is the usual, so a phone's HEIC isn't named beside the two
        internal static string FileTypesOf(IReadOnlyCollection<string> fileNames)
        {
            var hasRaw = fileNames.Any(RawContent.CanRead);
            var hasJpg = fileNames.Any(Raw.IsJpg);
            if (hasRaw && hasJpg) return "RAW and JPG";
            var hasHeic = fileNames.Any(HeicContent.CanRead);
            return hasRaw ? hasHeic ? "RAW and HEIC" : "Only RAW" : hasJpg ? hasHeic ? "HEIC and JPG" : "Only JPG" : "Only HEIC";
        }
    }

    // The library kept in memory while its file is unchanged, as reading a large one takes a second or more, at each click
    public sealed class LibraryCache
    {
        private readonly LibraryKept<LibraryPictures> pictures = new();
        private readonly LibraryKept<LibraryProblems> problems = new();
        private readonly LibraryKept<LibraryCondition> condition = new();

        public LibraryPictures? Load(string libraryPath) => pictures.Load(libraryPath, "", () => LibraryPictures.Read(libraryPath));

        public LibraryProblems? LoadProblems(string libraryPath, JpgAndRawFolders folders)
        {
            ArgumentNullException.ThrowIfNull(folders);
            return problems.Load(libraryPath, $"{folders.JpgFolder}/{folders.RawFolder}", () => LibraryProblems.Read(libraryPath, folders));
        }

        public LibraryCondition ConditionOf(string libraryPath) => condition.Load(libraryPath, "", () => LibraryDatabase.ConditionOf(libraryPath));
    }
}
