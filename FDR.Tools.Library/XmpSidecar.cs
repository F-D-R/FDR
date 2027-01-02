using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.IO;
using System.Linq;
using XmpCore;
using XmpCore.Options;

namespace FDR.Tools.Library
{
    // The rating and the keywords Measure writes into a RAW's XMP sidecar, <name>.xmp beside it, as Lightroom names it. Only
    // those change: XmpCore keeps every field, also of programs it doesn't know, though not the file's layout.
    internal static class XmpSidecar
    {
        // Its note's name among a photo's outputs in the measurements file
        internal const string NoteName = "xmpSidecar";

        // The keywords' parent: everything under it is Measure's
        internal const string Parent = "Measure";

        private const string NsLightroom = "http://ns.adobe.com/lightroom/1.0/";

        // Before any sidecar is read, as XmpCore refuses a namespace it doesn't know, and a sidecar without one doesn't tell it
        static XmpSidecar() => XmpMetaFactory.SchemaRegistry.RegisterNamespace(NsLightroom, "lr");

        // The rating Measure wrote, in the sidecar as long as nobody changed it, null if none, and the rating there before, null
        // for none; whether Measure made the sidecar; the keywords it wrote, with their paths, null if none. Equal by their content,
        // so an unchanged note doesn't write the measurements again.
        internal sealed record Note(int? Rating, string? Before, bool Made, IReadOnlyList<string>? Keywords = null)
        {
            public bool Equals(Note? other) =>
                other is not null && Rating == other.Rating && Before == other.Before && Made == other.Made && (Keywords ?? []).SequenceEqual(other.Keywords ?? []);

            public override int GetHashCode() => HashCode.Combine(Rating, Before, Made, Keywords?.Count);
        }

        // What became of a photo's sidecar, as each folder counts them
        internal enum Outcome
        {
            [Display(Name = "written")]
            Written,
            [Display(Name = "replaced")]
            Replaced,
            [Display(Name = "unchanged")]
            Unchanged,
            [Display(Name = "kept as set by hand")]
            KeptAsSetByHand,
            [Display(Name = "put back")]
            PutBack,
            [Display(Name = "can't be read")]
            CantRead,
            [Display(Name = "can't be written")]
            CantWrite,
        }

        // What became of Measure's keywords in a sidecar
        internal enum KeywordStep
        {
            Unchanged,
            Written,
            // In place of other keywords of Measure's
            Replaced,
            TakenOut,
        }

        // The rating's outcome, none when there was nothing to do; the note to keep; the rating it had; the keywords' step, none
        // when there was nothing to do, and the leaves of Measure's keywords taken out; whether it was made or deleted; why it can't
        // be read or written
        internal sealed record Result(Outcome? Outcome, Note? Note, string? Was, KeywordStep? Keywords, string? KeywordsWere, bool Made, bool Deleted, string? Failure)
        {
            internal Result(Outcome? outcome, Note? note, string? was = null, bool made = false, bool deleted = false) : this(outcome, note, was, null, null, made, deleted, null) { }

            // The sidecar's outcome, as each folder counts them: the rating's, unless it needed nothing, the keywords' then
            internal Outcome? Counted => Outcome is null or XmpSidecar.Outcome.Unchanged ? Keywords switch
            {
                KeywordStep.Written or KeywordStep.Replaced => XmpSidecar.Outcome.Written,
                KeywordStep.TakenOut => XmpSidecar.Outcome.PutBack,
                KeywordStep.Unchanged => XmpSidecar.Outcome.Unchanged,
                _ => Outcome,
            } : Outcome;
        }

        // A sidecar's keywords: the flat list every program reads, and the one with the paths, "Measure|Pose 012"
        private sealed record Keywords(List<string> Flat, List<string> WithPaths);

        // What to take out of each list, by the items' indexes, and what to add
        private sealed record KeywordEdit(KeywordStep? Step, string? Were, List<int> FlatOut, List<string> FlatIn, List<int> WithPathsOut, List<string> WithPathsIn)
        {
            internal bool Changes => FlatOut.Count + FlatIn.Count + WithPathsOut.Count + WithPathsIn.Count > 0;
        }

        // The rating's step: its outcome, whether it changes and to what (null takes it out), and the note's rating and before
        private sealed record RatingStep(Outcome? Outcome, bool Changes, string? To, int? Rating, string? Before);

        // As Adobe's programs write sidecars: without a packet wrapper
        private static readonly SerializeOptions options = new() { OmitPacketWrapper = true };

        internal static string NameOf(string raw) => Path.GetFileNameWithoutExtension(raw) + ".xmp";

        // A file whose name ends with .xmp, in any letter case, not hidden by name
        internal static bool IsSidecar(string fileName) => fileName.EndsWith(".xmp", StringComparison.OrdinalIgnoreCase) && !Common.IsHiddenByName(fileName);

        // The names a sidecar of the file can have without .xmp: its name without its extension, as Lightroom names it
        // (260823_0101.xmp), and its whole name, as darktable does (260823_0101.CR3.xmp)
        internal static IEnumerable<string> NamesOfSidecarsOf(string fileName) => [Path.GetFileNameWithoutExtension(fileName), fileName];

        // 0 and none are unrated, as Lightroom writes 0 for it; any other was set, by hand or by another program
        internal static bool IsSet(string? rating) =>
            !string.IsNullOrWhiteSpace(rating) && !(double.TryParse(rating, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value == 0);

        // The rating given (null to leave it alone) and Measure's keywords (null to take them out) into the sidecar, the one at the
        // path if it exists, else a new one there. The rating Measure wrote, as its note says, is Measure's own while the sidecar has it:
        // always updated, and put back to what was there before when it no longer applies. Any other set, or Measure's changed since,
        // by hand or by another program, is kept unless replace is on. Everything under the parent is Measure's, with its leaves in
        // the flat list, the note's too: replaced by the keywords given. A sidecar Measure made is deleted once nothing is left in it.
        internal static Result Update(string path, bool exists, int? rating, Note? note, bool replace, IReadOnlyList<string>? keywords = null)
        {
            ArgumentNullException.ThrowIfNull(path);
            if (rating == null && keywords == null && note == null) return new Result(null, null);
            bool withKeywords = keywords != null || note?.Keywords != null;
            IXmpMeta? xmp = null;
            string? current = null;
            Keywords? there = null;
            if (exists)
            {
                try
                {
                    xmp = XmpMetaFactory.ParseFromBuffer(File.ReadAllBytes(path));
                    current = xmp.GetPropertyString(XmpConstants.NsXmp, "Rating");
                    if (withKeywords) there = new Keywords(ItemsOf(xmp, XmpConstants.NsDC, "subject"), ItemsOf(xmp, NsLightroom, "hierarchicalSubject"));
                }
                catch (Exception exception) when (exception is XmpException or IOException or UnauthorizedAccessException)
                {
                    return new Result(Outcome.CantRead, note, null, null, null, false, false, exception.Message);
                }
            }
            var step = RatingStepOf(current, rating, note, replace);
            var edit = withKeywords ? KeywordEditOf(there ?? new Keywords([], []), note?.Keywords, keywords) : null;
            bool made = xmp == null;
            Note? NoteAfter(bool written) =>
                step.Rating == null && keywords == null ? null : new Note(step.Rating, step.Before, (note?.Made ?? false) || (written && made), keywords);
            if (!step.Changes && edit?.Changes != true)
                return new Result(step.Outcome, NoteAfter(false), current, edit?.Step, edit?.Were, false, false, null);

            xmp ??= XmpMetaFactory.Create();
            if (step.Changes)
            {
                if (step.To == null) xmp.DeleteProperty(XmpConstants.NsXmp, "Rating");
                else xmp.SetProperty(XmpConstants.NsXmp, "Rating", step.To);
            }
            if (edit != null)
            {
                Change(xmp, XmpConstants.NsDC, "subject", edit.FlatOut, edit.FlatIn);
                Change(xmp, NsLightroom, "hierarchicalSubject", edit.WithPathsOut, edit.WithPathsIn);
            }
            bool delete = !made && (note?.Made ?? false) && !xmp.Properties.Any();
            var failure = delete ? Deleted(path) : Saved(path, xmp);
            if (failure != null) return new Result(Outcome.CantWrite, note, current, null, null, false, false, failure);
            return new Result(step.Outcome, NoteAfter(true), current, edit?.Step, edit?.Were, made, delete, null);
        }

        private static RatingStep RatingStepOf(string? current, int? rating, Note? note, bool replace)
        {
            bool own = note?.Rating is { } written && current == Text(written);
            var kept = new RatingStep(null, false, null, note?.Rating, note?.Before);
            if (rating is not { } wanted)
                return own ? new RatingStep(Outcome.PutBack, true, note!.Before, null, null) : kept;
            if (current == Text(wanted))
                return own || !replace ? kept with { Outcome = Outcome.Unchanged } : new RatingStep(Outcome.Unchanged, false, null, wanted, current);
            if (own)
                return new RatingStep(Outcome.Written, true, Text(wanted), wanted, note!.Before);
            bool setThere = note?.Rating != null || IsSet(current);
            if (setThere && !replace)
                return kept with { Outcome = Outcome.KeptAsSetByHand };
            return new RatingStep(setThere ? Outcome.Replaced : Outcome.Written, true, Text(wanted), wanted, current);
        }

        // Measure's keywords there, under the parent or noted (an older version's are under Rate), and their leaves in the flat list,
        // replaced by the ones given
        private static KeywordEdit KeywordEditOf(Keywords there, IReadOnlyList<string>? noted, IReadOnlyList<string>? wanted)
        {
            var own = Enumerable.Range(0, there.WithPaths.Count).Where(index => IsUnderParent(there.WithPaths[index]) || noted?.Contains(there.WithPaths[index], StringComparer.OrdinalIgnoreCase) == true).ToList();
            var leavesThere = own.Select(index => LeafOf(there.WithPaths[index])).Concat((noted ?? []).Select(LeafOf)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var paths = wanted ?? [];
            var leaves = paths.Select(LeafOf).ToList();
            var withPathsOut = own.Where(index => !paths.Contains(there.WithPaths[index], StringComparer.Ordinal)).ToList();
            var withPathsIn = paths.Where(keyword => !there.WithPaths.Contains(keyword, StringComparer.Ordinal)).ToList();
            var flatOut = Enumerable.Range(0, there.Flat.Count).Where(index => leavesThere.Contains(there.Flat[index]) && !leaves.Contains(there.Flat[index], StringComparer.Ordinal)).ToList();
            var flatIn = leaves.Where(leaf => !there.Flat.Contains(leaf, StringComparer.Ordinal)).ToList();
            var takenOut = withPathsOut.Select(index => LeafOf(there.WithPaths[index])).Concat(flatOut.Select(index => there.Flat[index])).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var edit = new KeywordEdit(null, takenOut.Count > 0 ? string.Join(", ", takenOut) : null, flatOut, flatIn, withPathsOut, withPathsIn);
            KeywordStep? step = wanted == null ? (edit.Changes ? KeywordStep.TakenOut : null)
                : !edit.Changes ? KeywordStep.Unchanged
                : takenOut.Count > 0 ? KeywordStep.Replaced
                : KeywordStep.Written;
            return edit with { Step = step };
        }

        private static bool IsUnderParent(string keyword) =>
            keyword.Equals(Parent, StringComparison.OrdinalIgnoreCase) || keyword.StartsWith(Parent + "|", StringComparison.OrdinalIgnoreCase);

        internal static string LeafOf(string keyword) => keyword[(keyword.LastIndexOf('|') + 1)..];

        // An array's items, its values as text; a property that isn't an array can't be read
        private static List<string> ItemsOf(IXmpMeta xmp, string ns, string name) =>
            Enumerable.Range(1, xmp.CountArrayItems(ns, name)).Select(index => xmp.GetArrayItem(ns, name, index).Value).ToList();

        // The items taken out by their indexes, the others added at the end; an array left empty taken away
        private static void Change(IXmpMeta xmp, string ns, string name, List<int> taken, List<string> added)
        {
            foreach (var index in taken.OrderDescending()) xmp.DeleteArrayItem(ns, name, index + 1);
            foreach (var item in added) xmp.AppendArrayItem(ns, name, new PropertyOptions { IsArray = true }, item, null);
            if (taken.Count > 0 && xmp.CountArrayItems(ns, name) == 0) xmp.DeleteProperty(ns, name);
        }

        private static string Text(int rating) => rating.ToString(CultureInfo.InvariantCulture);

        // Null when deleted, else why not
        private static string? Deleted(string path)
        {
            try
            {
                File.Delete(path);
                return null;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return exception.Message;
            }
        }

        // Null when saved, else why not; UTF-8 without the byte order mark XmpCore puts before it, as Adobe's sidecars are
        private static string? Saved(string path, IXmpMeta xmp)
        {
            try
            {
                var content = XmpMetaFactory.SerializeToBuffer(xmp, options);
                Common.WriteThroughAHiddenFile(path, content.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? content[3..] : content);
                return null;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return exception.Message;
            }
        }
    }
}
