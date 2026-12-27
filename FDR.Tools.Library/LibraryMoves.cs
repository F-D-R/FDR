using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FDR.Tools.Library
{
    // Finds the files renamed or moved since the last update, and gives their rows the new places, so they keep their texts. A
    // picture of a new name takes over the texts of the one its files belonged to.
    internal sealed class LibraryMoves
    {
        private readonly LibraryDatabase database;
        private readonly LibraryContent content;
        private readonly Func<LibraryFile, bool> isGone;
        private readonly IReadOnlySet<LibraryFile> changed;
        private readonly Dictionary<LibraryFile, ListedFile> placeOf = [];

        // The rows' files that aren't at their places, or not with the content they had, can be the listed ones without a row, or
        // the ones changed since. isGone tells it of a row whose folder wasn't listed now too, and changed has the ones whose places
        // have another content.
        public LibraryMoves(LibraryDatabase database, LibraryContent content, Func<LibraryFile, bool> isGone, IReadOnlySet<LibraryFile> changed)
        {
            this.database = database;
            this.content = content;
            this.isGone = isGone;
            this.changed = changed;
        }

        // Each row found again with its new place. The listed files have their hashes read; readInfo reads what a photo tells.
        public IReadOnlyDictionary<LibraryFile, ListedFile> Find(IReadOnlyCollection<ListedFile> listed, Action<ListedFile> readInfo)
        {
            FindByHash(listed);
            FindByDate(listed, readInfo);
            // The likeliest place of one changed without another content, e.g. by DPP's recipe, is its own
            foreach (var (row, _) in placeOf.Where(found => found.Value.Row == found.Key).ToList()) placeOf.Remove(row);
            return placeOf;
        }

        private void FindByHash(IReadOnlyCollection<ListedFile> listed)
        {
            var taken = new HashSet<ListedFile>();
            var rows = content.Files.Where(row => row.Hash != null).ToLookup(row => row.Hash!, StringComparer.Ordinal);
            foreach (var group in listed.Where(file => file.Hash != null).GroupBy(file => file.Hash!, StringComparer.Ordinal))
            {
                var free = rows[group.Key].Where(row => !placeOf.ContainsKey(row) && isGone(row)).ToList();
                // Of copies of the same photo, each goes to the likeliest one
                foreach (var (file, row) in group.SelectMany(file => free.Select(row => (File: file, Row: row))).OrderByDescending(pair => LikenessOf(pair.File, pair.Row)).ThenBy(pair => pair.Row.ID))
                    if (!placeOf.ContainsKey(row) && taken.Add(file)) placeOf.Add(row, file);
            }
        }

        private static int LikenessOf(ListedFile file, LibraryFile row) =>
            (LibraryContent.IDComparer.Instance.Equals(file.PictureID, BaseName.Of(row.Name)) ? 4 : 0) + (string.Equals(file.Name, row.Name, StringComparison.OrdinalIgnoreCase) ? 2 : 0) + (file.Root.Root.ID == row.RootID && file.Folder == row.Folder ? 1 : 0);

        // Without a hash file of its name, as after a rename by hand: a rename changes none of the size, the modify date and the
        // shooting time. Only if no other file fits.
        private void FindByDate(IReadOnlyCollection<ListedFile> listed, Action<ListedFile> readInfo)
        {
            var taken = placeOf.Values.ToHashSet();
            var rows = content.Files.Where(row => row.Size != null && row.Modified != null).ToLookup(row => (row.Size!.Value, row.Modified!.Value));
            foreach (var group in listed.Where(file => !taken.Contains(file)).GroupBy(file => (file.Size, file.Modified)))
            {
                if (!rows.Contains(group.Key)) continue;
                var free = rows[group.Key].Where(row => !placeOf.ContainsKey(row) && isGone(row)).ToList();
                if (free.Count == 0) continue;
                foreach (var file in group) readInfo(file);
                var pairs = group.SelectMany(file => free.Where(row => Fits(file, row)).Select(row => (File: file, Row: row))).ToList();
                foreach (var (file, row) in pairs.Where(pair => pairs.Count(other => other.File == pair.File || other.Row == pair.Row) == 1)) placeOf.Add(row, file);
            }
        }

        private bool Fits(ListedFile file, LibraryFile row)
        {
            if (file.Info == null || file.Hash != null && row.Hash != null) return false;
            var time = content.TimeOf(row);
            return file.Info.Captured == time || file.Info.Captured == null && row.Captured == null;
        }

        // The rows whose picture changes, with the new one's name. A file belongs to the picture its name tells, but one the user
        // corrected keeps its picture, and goes with it when that gets another name, unless it's named by date and number now.
        private Dictionary<LibraryFile, string> NewPicturesOf(IReadOnlyDictionary<LibraryFile, ListedFile> moves, IReadOnlySet<LibraryFile> pushedOut)
        {
            var newPictures = moves.Where(move => GoesByItsName(move.Key, move.Value) && !LibraryContent.IDComparer.Instance.Equals(move.Key.PictureID, move.Value.PictureID)).ToDictionary(move => move.Key, move => move.Value.PictureID);
            foreach (var originals in newPictures.Where(change => !LibraryContent.IsCorrected(change.Key)).GroupBy(change => change.Key.PictureID, LibraryContent.IDComparer.Instance).ToList())
            {
                var files = content.FilesOf(originals.Key).Where(file => !newPictures.ContainsKey(file)).ToLookup(LibraryContent.IsCorrected);
                if (files[false].Any(file => moves.ContainsKey(file) || IsAtItsPlace(file, pushedOut))) continue;
                var newPicture = originals.MaxBy(change => LibraryContent.RankOf(change.Key)).Value;
                foreach (var file in files[true].Where(file => !moves.TryGetValue(file, out var place) || !GoesByItsName(file, place))) newPictures.Add(file, newPicture);
            }
            return newPictures;
        }

        // Also if it was edited, unless another file came to its place
        private bool IsAtItsPlace(LibraryFile file, IReadOnlySet<LibraryFile> pushedOut) => !isGone(file) || changed.Contains(file) && !pushedOut.Contains(file);

        private static bool GoesByItsName(LibraryFile row, ListedFile file) =>
            !LibraryContent.IsCorrected(row) || !LibraryContent.IDComparer.Instance.Equals(BaseName.Of(row.Name), file.PictureID) && BaseName.DayOf(file.PictureID) != null;

        // Saves the rows' new places and pictures, within the caller's transaction. A row whose place another file took goes, or if it has
        // texts of its own, stays as missing under a name of its own.
        public void Save(IReadOnlyDictionary<LibraryFile, ListedFile> moves, DateTime now)
        {
            var pushedOut = moves.Values.Select(file => file.Row).OfType<LibraryFile>().Where(row => !moves.ContainsKey(row)).ToHashSet();
            var newPictureOf = NewPicturesOf(moves, pushedOut);
            var before = newPictureOf.SelectMany(change => new[] { change.Key.PictureID, change.Value }).Distinct(LibraryContent.IDComparer.Instance).Select(content.Picture).OfType<LibraryPicture>().ToList();
            var withTexts = before.Where(database.HasTexts).ToHashSet();
            var infos = before.ToDictionary(picture => picture, picture => picture.Info);
            var times = before.SelectMany(picture => content.FilesOf(picture.ID)).ToDictionary(file => file, content.TimeOf);
            var staying = before.Where(picture => content.FilesOf(picture.ID).Any(file => !newPictureOf.ContainsKey(file) && (moves.ContainsKey(file) || IsAtItsPlace(file, pushedOut)))).ToHashSet();

            // Where a picture's info and texts come from: the one its files belonged to, one with texts if there are more
            var newPictures = newPictureOf.Values.Where(id => content.Picture(id) == null).Distinct(LibraryContent.IDComparer.Instance).ToList();
            foreach (var id in newPictures) database.Save(content.AddPicture(id));
            var sources = newPictureOf.GroupBy(change => content.Picture(change.Value)!, change => content.Picture(change.Key.PictureID)!).ToDictionary(group => group.Key, group => group.MaxBy(withTexts.Contains)!);
            var replaced = PicturesReplaced(sources, staying, withTexts);
            var toCopy = sources.Where(source => withTexts.Contains(source.Value) && (replaced.Contains(source.Key) || !withTexts.Contains(source.Key))).Select(source => (From: source.Value, To: source.Key)).ToList();
            database.CopyTexts(toCopy);

            foreach (var row in moves.Keys) database.TakeFromItsPlace(row);
            foreach (var row in pushedOut) PushOut(row, times, now);
            foreach (var (row, file) in moves)
            {
                (row.RootID, row.Folder, row.Name, row.MissingSince) = (file.Root.Root.ID, file.Folder, file.Name, null);
                row.Hash ??= file.Hash;
                if (newPictureOf.TryGetValue(row, out var id)) content.ChangePicture(row, content.Picture(id)!);
                file.Row = row;
                database.Save(row);
            }
            // The ones that go with their originals. One of them may have been pushed out.
            foreach (var (row, id) in newPictureOf.Where(change => !moves.ContainsKey(change.Key) && content.Files.Contains(change.Key)))
            {
                content.ChangePicture(row, content.Picture(id)!);
                database.Save(row);
            }

            foreach (var picture in sources.Keys.Concat(before).Distinct().ToList())
            {
                if (content.FilesOf(picture.ID).Count == 0)
                {
                    var isTakenOver = toCopy.Any(copy => copy.From == picture) || newPictureOf.Values.Any(id => sources[content.Picture(id)!] == picture && database.HaveTheSameTexts(picture, content.Picture(id)!));
                    if (withTexts.Contains(picture) && !isTakenOver) continue;
                    database.Delete(picture);
                    content.Remove(picture);
                    continue;
                }
                var info = !sources.TryGetValue(picture, out var source) ? infos[picture] : replaced.Contains(picture) ? infos[source] : LibraryContent.Merged([infos[picture], infos[source]]);
                var changed = content.SetInfo(picture, info, content.FilesOf(picture.ID).Select(file => (file, times[file])).ToList());
                database.Save(picture);
                foreach (var file in changed) database.Save(file);
            }
        }

        // The pictures that are only of the files that came now: the new ones, and the ones whose own files all left. One with
        // texts only if another one took them over, so none are lost, e.g. when 001 became 002 and 002 became 003.
        private static HashSet<LibraryPicture> PicturesReplaced(Dictionary<LibraryPicture, LibraryPicture> sources, HashSet<LibraryPicture> staying, HashSet<LibraryPicture> withTexts)
        {
            var replaced = sources.Keys.Where(picture => !staying.Contains(picture)).ToHashSet();
            bool IsTakenOver(LibraryPicture picture) => sources.Any(source => source.Value == picture && source.Key != picture && (replaced.Contains(source.Key) || !withTexts.Contains(source.Key)));
            while (replaced.RemoveWhere(picture => withTexts.Contains(picture) && !IsTakenOver(picture)) > 0) { }
            return replaced;
        }

        private void PushOut(LibraryFile row, Dictionary<LibraryFile, DateTime?> times, DateTime now)
        {
            if (!database.HasTexts(row))
            {
                database.Delete(row);
                content.Remove(row);
                times.Remove(row);
                return;
            }
            var names = content.Files.Where(file => file.RootID == row.RootID && file.Folder == row.Folder).Select(file => file.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var name = row.Name;
            for (var number = 2; names.Contains(row.Name); number++) row.Name = $"{Path.GetFileNameWithoutExtension(name)} ({number}){Path.GetExtension(name)}";
            row.MissingSince ??= now;
            database.Save(row);
        }
    }
}
