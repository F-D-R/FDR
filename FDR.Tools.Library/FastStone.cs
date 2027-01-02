using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;

namespace FDR.Tools.Library
{
    // The marks Measure sets in FastStone Image Viewer's database (see FastStoneDatabase): what each file gets, and the notes kept
    // with the measurements, so the next run knows Measure's own marks and can put back what a file had
    internal static class FastStone
    {
        internal const string NoteName = "fastStone";

        // A file's marks as FastStone keeps them: the tag, and the rating, 0 for none
        internal sealed record Marks(bool Tag, int Rating)
        {
            internal static readonly Marks None = new(false, 0);

            internal bool IsSet => Tag || Rating > 0;

            // The marks of a mark of the table: the tag alone or the rating alone, as Measure's mark is the file's whole mark
            internal static Marks Of(int mark) => mark == FastStoneMarks.Tag ? new Marks(true, 0) : new Marks(false, mark);
        }

        // What Measure set on a file, a mark of the table, and the marks the file had before
        internal sealed record FileNote(int Mark, Marks Before);

        // A photo's note with its measurements: that of its JPG, of its RAW and of the RAW's other JPGs, by how their names go on
        // after the RAW's, in small letters ("c.jpg"), so they stay when the photo is renamed
        internal sealed record Note(FileNote? Jpg, FileNote? Raw, Dictionary<string, FileNote>? OtherJpgs = null)
        {
            // One of the other JPGs is named, else it's the photo's own JPG or its RAW
            internal FileNote? Of(bool jpg, string? otherJpg) => otherJpg != null ? OtherJpgs?.GetValueOrDefault(otherJpg) : jpg ? Jpg : Raw;

            internal Note With(bool jpg, string? otherJpg, FileNote? note)
            {
                if (otherJpg == null) return jpg ? this with { Jpg = note } : this with { Raw = note };
                var others = new Dictionary<string, FileNote>(OtherJpgs ?? []);
                if (note == null)
                    others.Remove(otherJpg);
                else
                    others[otherJpg] = note;
                return this with { OtherJpgs = others.Count > 0 ? others : null };
            }

            // By what the other JPGs' notes are, as an unchanged note isn't written again
            public bool Equals(Note? other) => other != null && Jpg == other.Jpg && Raw == other.Raw && (OtherJpgs?.Count ?? 0) == (other.OtherJpgs?.Count ?? 0)
                && (OtherJpgs ?? []).All(note => note.Value == other.OtherJpgs!.GetValueOrDefault(note.Key));

            public override int GetHashCode() => HashCode.Combine(Jpg, Raw, OtherJpgs?.Count ?? 0);
        }

        // Why one of the RAW's other JPGs doesn't get its level's mark, or null if it does. Work was put into a modified one, and
        // once it's gone, Cleanup deletes its RAW too.
        internal static string? WhyNoMark(Level level, bool panorama) => panorama ? "it's a panorama, and the level is of its first photo alone"
            : level == Level.Trash ? $"a modified JPG never gets the one for {Level.Trash.GetDisplayName()}" : null;

        // In the order a folder's line tells them
        internal enum Outcome
        {
            [Display(Name = "set")]
            Set,
            [Display(Name = "unchanged")]
            Unchanged,
            [Display(Name = "replaced")]
            Replaced,
            [Display(Name = "kept as set by hand")]
            KeptAsSetByHand,
            [Display(Name = "put back")]
            PutBack,
            [Display(Name = "tags taken off")]
            TagTakenOff,
        }

        // What becomes of a file's marks: the outcome, null if there's nothing to tell, the marks to write, null to leave them, and
        // the note after
        internal sealed record Step(Outcome? Outcome, Marks? To, FileNote? Note);

        // The marks there are null when FastStone has no row for the file, or doesn't know its folder: the note is then from
        // another path, e.g. a folder renamed outside FastStone, its marks staying with the old path, so the file is taken as
        // never marked. A mark set by hand, one no longer what Measure set last, removed too, is kept unless replacing; Measure's own
        // are brought up to date, or put back when its mark no longer applies. Measure's tag left beside a rating set by hand since
        // is taken off, as it would read as Measure's trash suggestion.
        internal static Step StepOf(Marks? there, int? wanted, FileNote? note, bool replace)
        {
            if (there == null) note = null;
            var current = there ?? Marks.None;
            bool own = note != null && current == Marks.Of(note.Mark);
            // Looked at only once the mark isn't Measure's own, so a rating stands beside the tag
            bool tagBesideRating = note is { Mark: FastStoneMarks.Tag } && current.Tag;
            if (wanted is not { } mark)
            {
                if (own) return new Step(Outcome.PutBack, note!.Before, null);
                return tagBesideRating ? new Step(Outcome.TagTakenOff, current with { Tag = false }, null) : new Step(null, null, note);
            }
            var to = Marks.Of(mark);
            if (current == to)
                return own || !replace ? new Step(Outcome.Unchanged, null, note) : new Step(Outcome.Unchanged, null, new FileNote(mark, current));
            if (own) return new Step(Outcome.Set, to, new FileNote(mark, note!.Before));
            bool setThere = note != null || current.IsSet;
            if (setThere && !replace)
                return tagBesideRating ? new Step(Outcome.TagTakenOff, current with { Tag = false }, null) : new Step(Outcome.KeptAsSetByHand, null, note);
            return new Step(setThere ? Outcome.Replaced : Outcome.Set, to, new FileNote(mark, current));
        }

        // The files of a photo that may get marks, by the setting, with the ones not chosen still looked at, so Measure's earlier
        // marks there are put back
        internal static IEnumerable<(bool Jpg, bool Chosen)> FilesOf(MarkedFiles files) =>
            [(true, files is MarkedFiles.Jpgs or MarkedFiles.JpgsAndRaws), (false, files is MarkedFiles.Raws or MarkedFiles.JpgsAndRaws)];
    }
}
