using System;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.IO;
using System.Linq;
using XmpCore;
using XmpCore.Options;

namespace FDR.Tools.Library
{
    // The rating Rate writes into a RAW's XMP sidecar, <name>.xmp beside it, as Lightroom names it. Only the rating changes:
    // XmpCore keeps every field, also of programs it doesn't know, though not the file's layout.
    internal static class XmpSidecar
    {
        // Its note's name among a photo's outputs in the measurements file
        internal const string NoteName = "xmpSidecar";

        // The rating Rate wrote, in the sidecar as long as nobody changed it, and what was there before: the sidecar's rating then,
        // null for none, and whether Rate made the sidecar
        internal sealed record Note(int Rating, string? Before, bool Made);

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

        // Its outcome, none when there was nothing to do; the note to keep; the rating it had; whether it was made or deleted; why
        // it can't be read or written
        internal sealed record Result(Outcome? Outcome, Note? Note, string? Was = null, bool Made = false, bool Deleted = false, string? Failure = null);

        // As Adobe's programs write sidecars: without a packet wrapper
        private static readonly SerializeOptions options = new() { OmitPacketWrapper = true };

        internal static string NameOf(string raw) => Path.GetFileNameWithoutExtension(raw) + ".xmp";

        // 0 and none are unrated, as Lightroom writes 0 for it; any other was set, by hand or by another program
        internal static bool IsSet(string? rating) =>
            !string.IsNullOrWhiteSpace(rating) && !(double.TryParse(rating, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value == 0);

        // The rating given (null to leave it alone) into the sidecar, the one at the path if it exists, else a new one there. The
        // rating Rate wrote, as its note says, is Rate's own while the sidecar has it: always updated, and put back to what was
        // there before when it no longer applies. Any other set, or Rate's changed since, by hand or by another program, is kept
        // unless replace is on.
        internal static Result Update(string path, bool exists, int? rating, Note? note, bool replace)
        {
            ArgumentNullException.ThrowIfNull(path);
            if (rating == null && note == null) return new Result(null, null);
            IXmpMeta? xmp = null;
            string? current = null;
            if (exists)
            {
                try
                {
                    xmp = XmpMetaFactory.ParseFromBuffer(File.ReadAllBytes(path));
                    current = xmp.GetPropertyString(XmpConstants.NsXmp, "Rating");
                }
                catch (Exception exception) when (exception is XmpException or IOException or UnauthorizedAccessException)
                {
                    return new Result(Outcome.CantRead, note, Failure: exception.Message);
                }
            }
            bool own = note != null && current == Text(note.Rating);
            if (rating is not { } wanted)
                return own ? PutBack(path, xmp!, note!, current) : new Result(null, note);
            if (current == Text(wanted))
                return new Result(Outcome.Unchanged, own || !replace ? note : new Note(wanted, current, false), current);
            if (own)
                return Write(path, xmp, wanted, Outcome.Written, note!, note! with { Rating = wanted }, current);
            if ((note != null || IsSet(current)) && !replace)
                return new Result(Outcome.KeptAsSetByHand, note, current);
            return Write(path, xmp, wanted, note != null || IsSet(current) ? Outcome.Replaced : Outcome.Written, note, new Note(wanted, current, !exists), current);
        }

        private static string Text(int rating) => rating.ToString(CultureInfo.InvariantCulture);

        private static Result Write(string path, IXmpMeta? xmp, int rating, Outcome outcome, Note? note, Note written, string? current)
        {
            bool made = xmp == null;
            xmp ??= XmpMetaFactory.Create();
            xmp.SetProperty(XmpConstants.NsXmp, "Rating", Text(rating));
            var failure = Saved(path, xmp);
            return failure != null ? new Result(Outcome.CantWrite, note, current, Failure: failure) : new Result(outcome, written, current, made);
        }

        // What was there before; a sidecar Rate made deleted, unless another program has written into it since
        private static Result PutBack(string path, IXmpMeta xmp, Note note, string? current)
        {
            if (note.Before == null)
                xmp.DeleteProperty(XmpConstants.NsXmp, "Rating");
            else
                xmp.SetProperty(XmpConstants.NsXmp, "Rating", note.Before);
            bool delete = note.Made && !xmp.Properties.Any();
            string? failure = null;
            if (!delete)
                failure = Saved(path, xmp);
            else
            {
                try
                {
                    File.Delete(path);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    failure = exception.Message;
                }
            }
            return failure != null ? new Result(Outcome.CantWrite, note, current, Failure: failure) : new Result(Outcome.PutBack, null, current, Deleted: delete);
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
