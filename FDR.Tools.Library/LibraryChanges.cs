using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace FDR.Tools.Library
{
    // The changes the user makes in the photo library: to resolve its problems, and of its data. No photo is touched.
    public sealed class LibraryChanges
    {
        private const string ChangedSince = "The library was changed since this page was opened. Reload the page.";

        private readonly object sync = new();
        private readonly List<Undo> undos = [];

        // The rows of a change before it and after it
        private sealed record Undo(IReadOnlyList<string> PictureIDs, IReadOnlyList<long> FileIDs, IReadOnlyList<LibraryRow> Before, IReadOnlyList<LibraryRow> After);

        // After something that a backup of the library should have was saved
        public event System.Action? Changed;

        public static bool IsBeingUpdated(string libraryPath) => LibraryLock.IsTaken(libraryPath);

        // Makes the files of one shot, which have these base names, one picture with the chosen one of them. The files keep their
        // names. Returns the number to undo it with.
        public int JoinPictures(string libraryPath, IReadOnlyCollection<string> baseNames, IReadOnlyCollection<long> fileIDs, string baseName)
        {
            ArgumentNullException.ThrowIfNull(baseNames);
            ArgumentNullException.ThrowIfNull(fileIDs);
            return Change(libraryPath, database =>
            {
                var content = new LibraryContent(database, baseNames.Distinct(LibraryContent.IDComparer.Instance));
                var files = content.Files.Where(file => file.MissingSince == null && fileIDs.Contains(file.ID)).ToHashSet();
                var pictures = files.Select(file => file.PictureID).Distinct(LibraryContent.IDComparer.Instance).Select(id => content.Picture(id)!).ToList();
                var joined = pictures.FirstOrDefault(picture => LibraryContent.IDComparer.Instance.Equals(picture.ID, baseName));
                if (joined == null || files.Count != fileIDs.Count || pictures.Count < 2) throw new InvalidDataException(ChangedSince);

                var (pictureIDs, allFileIDs) = (pictures.Select(picture => picture.ID).ToList(), content.Files.Select(file => file.ID).ToList());
                var before = database.RowsOf(pictureIDs, allFileIDs);
                pictures.Remove(joined);
                Join(database, content, joined, pictures, files);
                undos.Add(new Undo(pictureIDs, allFileIDs, before, database.RowsOf(pictureIDs, allFileIDs)));
                return undos.Count;
            });
        }

        private static void Join(LibraryDatabase database, LibraryContent content, LibraryPicture joined, IReadOnlyList<LibraryPicture> others, IReadOnlySet<LibraryFile> files)
        {
            var times = content.Files.ToDictionary(file => file, content.TimeOf);
            var emptied = new List<LibraryPicture>();
            foreach (var picture in others)
            {
                var ofPicture = content.FilesOf(picture.ID).ToList();
                var shown = ofPicture.Where(files.Contains).ToList();
                bool IsOfTheShot(DateTime? time) => time is { } one && shown.Any(file => times[file] is { } other && LibraryContent.AreOfTheSameShot(one, other));
                // The missing files of the shot go with the others, or all of them if no other shot stays
                var isEmptied = ofPicture.All(file => files.Contains(file) || file.MissingSince != null);
                var leaving = ofPicture.Where(file => files.Contains(file) || file.MissingSince != null && (isEmptied || IsOfTheShot(times[file]))).ToList();
                database.JoinTexts(picture, joined, leaving);
                foreach (var file in leaving) content.ChangePicture(file, joined);
                if (isEmptied) emptied.Add(picture);
                else if (IsOfTheShot(picture.Info.Captured))
                    // Its info is of the shot that left, so the next update reads its files again
                    foreach (var file in ofPicture.Except(leaving))
                    {
                        file.Modified = null;
                        database.Save(file);
                    }
            }
            content.SetInfo(joined, LibraryContent.Merged([joined.Info, .. others.Select(picture => picture.Info)]), content.FilesOf(joined.ID).Select(file => (file, times[file])).ToList());
            database.Save(joined);
            foreach (var file in content.FilesOf(joined.ID)) database.Save(file);
            foreach (var picture in emptied) database.Delete(picture);
        }

        public void TakeBack(string libraryPath, int number) => Change(libraryPath, database =>
        {
            var undo = undos.ElementAtOrDefault(number - 1);
            if (undo == null || !database.RowsOf(undo.PictureIDs, undo.FileIDs).SequenceEqual(undo.After)) throw new InvalidDataException("It can't be undone anymore, as the library was changed since. Reload the page.");
            foreach (var row in undo.Before) database.PutBack(row);
            return true;
        });

        // Removes a folder's missing files from the library, as many as the user saw. If texts would be lost with them, they're removed
        // only if that's allowed. Returns the names of the pictures and files whose texts are lost.
        public IReadOnlyList<string> RemoveMissing(string libraryPath, PictureFolder folder, int count, bool withTexts) => Change(libraryPath, database =>
        {
            var files = database.MissingFilesIn(folder);
            if (files.Count != count) throw new InvalidDataException(ChangedSince);
            return RemoveMissing(database, files, withTexts);
        });

        public IReadOnlyList<string> RemoveMissing(string libraryPath, long fileID, bool withTexts) => Change(libraryPath, database =>
            database.FileOf(fileID) is { MissingSince: not null } file ? RemoveMissing(database, [file], withTexts) : throw new InvalidDataException(ChangedSince));

        private static IReadOnlyList<string> RemoveMissing(LibraryDatabase database, IReadOnlyList<LibraryFile> files, bool withTexts)
        {
            var removed = files.Select(file => file.ID).ToHashSet();
            var emptied = files.Select(file => file.PictureID).Distinct(LibraryContent.IDComparer.Instance).Where(id => database.FilesOf(id).All(file => removed.Contains(file.ID))).Select(id => new LibraryPicture(id)).ToList();
            var lost = emptied.Where(database.HasTexts).Select(picture => picture.ID).Concat(files.Where(database.HasTexts).Select(file => file.Name)).ToList();
            if (lost.Count > 0 && !withTexts) return lost;
            foreach (var file in files) database.Delete(file);
            foreach (var picture in emptied) database.Delete(picture);
            return lost;
        }

        // In this order. The loaded ones are as they were when the user began, so another's changes aren't overwritten; each of them
        // has to be among the saved ones, as one that isn't used anymore is only marked as deleted.
        public void SaveLanguages(string libraryPath, IReadOnlyList<LibraryLanguage> loaded, IReadOnlyList<LibraryLanguage> languages)
        {
            ArgumentNullException.ThrowIfNull(loaded);
            ArgumentNullException.ThrowIfNull(languages);
            var codes = languages.Select(language => language.Code).ToHashSet();
            if (codes.Count != languages.Count || !codes.IsSubsetOf(LibraryLanguage.All.Select(language => language.Code)) || !loaded.All(language => codes.Contains(language.Code)))
                throw new ArgumentException("The languages can't be saved, as one is missing, is there twice, or isn't known.");
            if (languages.FirstOrDefault(language => string.IsNullOrWhiteSpace(language.Name)) is { } unnamed) throw new InvalidDataException($"{unnamed.EnglishName} has no name.");
            if (languages.All(language => language.IsDeleted)) throw new InvalidDataException("At least one language is needed.");
            Change(libraryPath, database =>
            {
                if (!database.Languages().SequenceEqual(loaded)) throw new InvalidDataException(ChangedSince);
                database.Save(languages.Select(language => language with { Name = language.Name.Trim() }).ToList());
                return true;
            });
        }

        // The whole list, the loaded one as it was when the user began, so another's changes aren't overwritten
        public void SaveKeywords(string libraryPath, IReadOnlyList<KeywordLine> loaded, IReadOnlyList<KeywordLine> lines)
        {
            ArgumentNullException.ThrowIfNull(loaded);
            ArgumentNullException.ThrowIfNull(lines);
            Change(libraryPath, database =>
            {
                var before = database.Keywords();
                if (!before.SequenceEqual(loaded)) throw new InvalidDataException(ChangedSince);
                var after = LibraryKeywords.Checked(lines, database.Languages());
                if (!after.SequenceEqual(before)) database.SaveKeywords(after);
                return true;
            });
        }

        // Texts of the pictures and of their files, all of them or none: if some aren't in the library as they were before, nothing is
        // saved and those are returned. A text that's there already as it's typed is none of them.
        public IReadOnlyList<TextConflict> SaveTexts(string libraryPath, IReadOnlyList<TextChange> texts)
        {
            ArgumentNullException.ThrowIfNull(texts);
            static string? NullIfEmpty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;
            return Change(libraryPath, database =>
            {
                var languages = database.Languages().SelectMany(language => LibraryTexts.Properties.Select(property => (Field: LibraryTexts.FieldOf(property, language), Language: language))).ToDictionary(one => one.Field, one => one.Language);
                foreach (var field in texts.Select(text => text.Field).Distinct())
                    if (!languages.TryGetValue(field, out var language)) throw new ArgumentException($"The library has no texts named {field}.");
                    else if (language.IsDeleted) throw new InvalidDataException($"{language.EnglishName} was deleted on the page Languages. Restore it there, then save again.");

                var conflicts = new List<TextConflict>();
                foreach (var text in texts)
                {
                    var found = text.FileID is { } fileID ? database.TextsOf(fileID, text.BaseName, [text.Field]) : database.TextsOf(text.BaseName, [text.Field])?.Texts;
                    if (found == null) conflicts.Add(new TextConflict(text.BaseName, text.Field, null) { FileID = text.FileID, IsGone = true });
                    else if (NullIfEmpty(found.GetValueOrDefault(text.Field)) is var now && now != NullIfEmpty(text.Before) && now != NullIfEmpty(text.After)?.Trim()) conflicts.Add(new TextConflict(text.BaseName, text.Field, now) { FileID = text.FileID });
                }
                if (conflicts.Count == 0)
                    foreach (var text in texts)
                        if (text.FileID is { } fileID) database.SaveText(fileID, text.Field, NullIfEmpty(text.After)?.Trim());
                        else database.SaveText(text.BaseName, text.Field, NullIfEmpty(text.After)?.Trim());
                return conflicts;
            });
        }

        // All of it is saved, or nothing
        private T Change<T>(string libraryPath, Func<LibraryDatabase, T> change)
        {
            var hasChanged = false;
            T result = default!;
            lock (sync)
            {
                if (!File.Exists(libraryPath)) throw new InvalidDataException(ChangedSince);
                using var changing = LibraryLock.Take(libraryPath, LibraryLock.IsBeingUpdated);
                using var database = LibraryDatabase.Open(libraryPath);
                try
                {
                    database.InTransaction(() =>
                    {
                        var before = database.RowsChanged;
                        result = change(database);
                        hasChanged = database.RowsChanged != before;
                        if (hasChanged) database.CountAChangeOfTheUser();
                    });
                }
                catch (SqliteException exception)
                {
                    throw LibraryDatabase.ErrorOf(libraryPath, "changed", exception);
                }
            }
            if (hasChanged) Changed?.Invoke();
            return result;
        }
    }
}
