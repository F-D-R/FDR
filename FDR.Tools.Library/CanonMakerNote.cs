using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.IO;
using System.Linq;

namespace FDR.Tools.Library
{
    // Canon's AF area modes, as the AF info gives them, named as Canon names them
    internal enum CanonAutofocusAreaMode : ushort
    {
        [Display(Name = "AF off (manual focus)")]
        Off = 0,
        [Display(Name = "AF Point Expansion (surround)")]
        PointExpansionSurround = 1,
        [Display(Name = "Single-point AF")]
        SinglePoint = 2,
        [Display(Name = "Auto AF point selection")]
        Auto = 4,
        [Display(Name = "Face Detect AF")]
        FaceDetect = 5,
        [Display(Name = "Face + Tracking")]
        FaceAndTracking = 6,
        [Display(Name = "Zone AF")]
        Zone = 7,
        [Display(Name = "AF Point Expansion (4 points)")]
        PointExpansionFourPoints = 8,
        [Display(Name = "Spot AF")]
        Spot = 9,
        [Display(Name = "AF Point Expansion (8 points)")]
        PointExpansionEightPoints = 10,
        [Display(Name = "FlexiZone Multi (49 points)")]
        FlexiZoneMultiFortyNinePoints = 11,
        [Display(Name = "FlexiZone Multi (9 points)")]
        FlexiZoneMultiNinePoints = 12,
        [Display(Name = "FlexiZone Single")]
        FlexiZoneSingle = 13,
        [Display(Name = "Large Zone AF")]
        LargeZone = 14,
        [Display(Name = "Large Zone AF (vertical)")]
        LargeZoneVertical = 16,
        [Display(Name = "Large Zone AF (horizontal)")]
        LargeZoneHorizontal = 17,
        [Display(Name = "Flexible Zone AF 1")]
        FlexibleZoneOne = 19,
        [Display(Name = "Flexible Zone AF 2")]
        FlexibleZoneTwo = 20,
        [Display(Name = "Flexible Zone AF 3")]
        FlexibleZoneThree = 21,
        [Display(Name = "Whole Area AF")]
        WholeArea = 22,
    }

    // Canon's maker note, for where the camera focused, as ExifTool documents its tags (exiftool.org/TagNames/Canon.html):
    // what's alike in Canon's cameras, for the readers of each
    internal static class CanonMakerNote
    {
        private const ushort CameraSettingsTag = 0x0001;
        private const ushort CameraInfoTag = 0x000D;
        private const ushort AutofocusInfoTag = 0x0026;
        private const int FocusModeIndex = 7;
        private const int MaxRecords = 1000;

        // The camera settings and the AF info of the RAW's maker note
        internal static List<TiffEntry> EntriesOf(FileParts file, RawContent content)
        {
            ArgumentNullException.ThrowIfNull(file);
            ArgumentNullException.ThrowIfNull(content);
            var makerNote = content.MakerNote ?? throw new InvalidDataException("Its maker note can't be found.");
            return makerNote.Read(file, tag => tag is CameraSettingsTag or AutofocusInfoTag);
        }

        // The AF info (ExifTool's AFInfo2), 16-bit numbers: its length, the AF area mode, the number N of AF points, the valid
        // ones, the picture's width and height twice (the second the AF's, which the places are in), N widths, N heights, N x
        // and N y places, from the picture's centre with y upwards, then the points in focus and the points selected, a bit each.
        // The AF area is the box around the valid points in focus, else around the ones selected, else none; the newer cameras
        // keep their area in the first point only. The valid points in focus are given each with its box.
        internal static (int ImageWidth, int ImageHeight, AutofocusBox? Area, string AreaMode, List<AutofocusBox> PointsInFocus) AutofocusInfoOf(List<TiffEntry> entries)
        {
            ArgumentNullException.ThrowIfNull(entries);
            var values = entries.FirstOrDefault(entry => entry.Tag == AutofocusInfoTag && entry.Type == TiffEntry.ShortType)?.Numbers()
                ?? throw new InvalidDataException("Its maker note has no AF info.");
            if (values.Length < 8) throw new InvalidDataException("Its AF info is cut short.");
            int points = (int)values[2];
            int words = (points + 15) / 16;
            if (values.Length < 8 + 4 * points + 2 * words) throw new InvalidDataException("Its AF info is cut short.");
            int valid = Math.Min((int)values[3], points);
            int imageWidth = (int)values[6];
            int imageHeight = (int)values[7];
            int inFocusAt = 8 + 4 * points;
            int selectedAt = inFocusAt + words;
            bool IsSet(int maskAt, int point) => ((values[maskAt + point / 16] >> (point % 16)) & 1) == 1;
            (int Left, int Top, int Right, int Bottom) BoxOf(int point)
            {
                int width = (int)values[8 + point];
                int height = (int)values[8 + points + point];
                int left = imageWidth / 2 + unchecked((short)values[8 + 2 * points + point]) - width / 2;
                int top = imageHeight / 2 - unchecked((short)values[8 + 3 * points + point]) - height / 2;
                return (left, top, left + width, top + height);
            }
            var inFocus = Enumerable.Range(0, valid).Where(point => IsSet(inFocusAt, point)).ToList();
            var chosen = inFocus.Count > 0 ? inFocus : Enumerable.Range(0, valid).Where(point => IsSet(selectedAt, point)).ToList();
            var pointsInFocus = inFocus.Select(BoxOf).Select(box => new AutofocusBox((box.Left + box.Right) / 2, (box.Top + box.Bottom) / 2, box.Right - box.Left, box.Bottom - box.Top)).ToList();

            AutofocusBox? area = null;
            if (chosen.Count > 0)
            {
                var boxes = chosen.Select(BoxOf).ToList();
                int boxLeft = boxes.Min(box => box.Left);
                int boxTop = boxes.Min(box => box.Top);
                int boxRight = boxes.Max(box => box.Right);
                int boxBottom = boxes.Max(box => box.Bottom);
                area = new AutofocusBox((boxLeft + boxRight) / 2, (boxTop + boxBottom) / 2, boxRight - boxLeft, boxBottom - boxTop);
            }
            var mode = (ushort)values[1];
            var areaMode = Enum.IsDefined(typeof(CanonAutofocusAreaMode), mode) ? ((CanonAutofocusAreaMode)mode).GetDisplayName() : $"AF area mode {mode}";
            return (imageWidth, imageHeight, area, areaMode, pointsInFocus);
        }

        // The focus mode, from the camera settings (signed 16-bit numbers): the ones of the live view and of the movies alike
        internal static FocusMode FocusModeOf(List<TiffEntry> entries)
        {
            ArgumentNullException.ThrowIfNull(entries);
            var settings = entries.FirstOrDefault(entry => entry.Tag == CameraSettingsTag && entry.Type == TiffEntry.ShortType)?.Numbers();
            if (settings == null || settings.Length <= FocusModeIndex) return FocusMode.NotRecorded;
            return unchecked((short)settings[FocusModeIndex]) switch
            {
                0 or 4 or 256 => FocusMode.Single,
                1 or 5 or 257 or 519 => FocusMode.Continuous,
                2 or 258 => FocusMode.SingleOrContinuous,
                3 or 6 or 16 => FocusMode.Manual,
                _ => FocusMode.NotRecorded,
            };
        }

        // The camera info of the maker note in the timed metadata (a CR3's), in that maker note's byte order, or null if none
        // has it. Each record is its length (4 bytes, little-endian), its type (2) and 6 more; the ones of metadata (types 7 to
        // 9) hold parts after that, each its length (4), its tag (4) and a TIFF, Canon's maker note under EXIF's tag of one.
        internal static (byte[] Value, bool LittleEndian)? CameraInfoOf(FileParts file, RawContent content)
        {
            ArgumentNullException.ThrowIfNull(file);
            ArgumentNullException.ThrowIfNull(content);
            foreach (var (offset, length) in content.TimedMetadata)
            {
                long end = offset + length;
                long record = offset;
                for (int records = 0; record + 12 <= end && records < MaxRecords; records++)
                {
                    var header = file.Read(record, 12);
                    long recordLength = BinaryPrimitives.ReadUInt32LittleEndian(header);
                    int type = BinaryPrimitives.ReadUInt16LittleEndian(header[4..]);
                    if (recordLength < 12 || recordLength > end - record) throw new InvalidDataException($"Its timed metadata doesn't chain (at byte {record}).");
                    long recordEnd = record + recordLength;
                    for (long part = record + 12; type is >= 7 and <= 9 && part + 8 <= recordEnd;)
                    {
                        var partHeader = file.Read(part, 8);
                        long partLength = BinaryPrimitives.ReadUInt32LittleEndian(partHeader);
                        uint tag = BinaryPrimitives.ReadUInt32LittleEndian(partHeader[4..]);
                        if (partLength < 8 || partLength > recordEnd - part) throw new InvalidDataException($"Its timed metadata doesn't chain (at byte {part}).");
                        if (tag == ExifBlock.MakerNoteTag && TiffDirectory.At(file, part + 8) is { } makerNote
                            && makerNote.Read(file, entryTag => entryTag == CameraInfoTag).FirstOrDefault() is { } cameraInfo)
                            return (cameraInfo.Value, makerNote.LittleEndian);
                        part += partLength;
                    }
                    record = recordEnd;
                }
            }
            return null;
        }
    }

    // The AF place of the Canon EOS R5 Mark II: its AF info, its focus mode, and its AF tracking record, which tells what the
    // camera tracked and gives its box, the eye's own size where the AF info's box is a fixed one. ExifTool documents the same
    // record for the R1, the R6 Mark III and the R8 Mark II; each is added once its RAWs are tested.
    internal sealed class CanonR5MarkIIAutofocusReader : IAutofocusReader
    {
        // The latest tracking record starts at byte 2 of the camera info (ExifTool's AFTrackingR5m2): what was detected at its
        // byte 139, what was tracked in the low 4 bits of its byte 143, and the tracked box at its byte 148, its centre's x and
        // y and its width and height, 16 bits each, from the picture's top left
        private const int TrackingRecordStart = 2;
        private const int DetectedSubjectAt = TrackingRecordStart + 139;
        private const int TrackedPartAt = TrackingRecordStart + 143;
        private const int TrackedBoxAt = TrackingRecordStart + 148;

        public IReadOnlyList<AutofocusCamera> Cameras { get; } = [new AutofocusCamera("Canon", "Canon EOS R5m2", "Canon EOS R5 Mark II")];

        public AutofocusFeatures Features => AutofocusFeatures.Area | AutofocusFeatures.PointsInFocus | AutofocusFeatures.AreaMode | AutofocusFeatures.FocusMode | AutofocusFeatures.Tracking;

        public AutofocusPlace Read(FileParts file, RawContent content)
        {
            ArgumentNullException.ThrowIfNull(file);
            ArgumentNullException.ThrowIfNull(content);
            var entries = CanonMakerNote.EntriesOf(file, content);
            var (imageWidth, imageHeight, area, areaMode, pointsInFocus) = CanonMakerNote.AutofocusInfoOf(entries);
            var focusMode = CanonMakerNote.FocusModeOf(entries);
            if (CanonMakerNote.CameraInfoOf(file, content) is not { } cameraInfo)
                return new AutofocusPlace(imageWidth, imageHeight, area, areaMode, focusMode, TrackedPart.NotRecorded, DetectedSubject.NotRecorded, null, pointsInFocus);

            var info = cameraInfo.Value;
            if (info.Length < TrackedBoxAt + 8) throw new InvalidDataException("Its AF tracking record is cut short.");
            int NumberAt(int at) => TiffEntry.U16(info.AsSpan(at), cameraInfo.LittleEndian);
            var tracked = (info[TrackedPartAt] & 0xF) switch
            {
                2 => TrackedPart.Head,
                3 => TrackedPart.Body,
                4 => TrackedPart.Face,
                5 => TrackedPart.Eye,
                _ => TrackedPart.Nothing,
            };
            var subject = info[DetectedSubjectAt] switch
            {
                5 => DetectedSubject.Person,
                6 or 7 or 8 => DetectedSubject.Animal,
                9 => DetectedSubject.Vehicle,
                _ => DetectedSubject.Nothing,
            };
            int width = NumberAt(TrackedBoxAt + 4);
            int height = NumberAt(TrackedBoxAt + 6);
            var trackedBox = width > 0 && height > 0 ? new AutofocusBox(NumberAt(TrackedBoxAt), NumberAt(TrackedBoxAt + 2), width, height) : null;
            return new AutofocusPlace(imageWidth, imageHeight, area, areaMode, focusMode, tracked, subject, trackedBox, pointsInFocus);
        }
    }

    // The AF place of the Canon EOS R5: its AF info and its focus mode, as the R5 Mark II's. It keeps no AF tracking record
    // ExifTool knows, though its timed metadata has a camera info; its AF info's box stays in the zone where the subject was
    // first found, as its tracking stops when the subject leaves it.
    internal sealed class CanonR5AutofocusReader : IAutofocusReader
    {
        public IReadOnlyList<AutofocusCamera> Cameras { get; } = [new AutofocusCamera("Canon", "Canon EOS R5", "Canon EOS R5")];

        public AutofocusFeatures Features => AutofocusFeatures.Area | AutofocusFeatures.PointsInFocus | AutofocusFeatures.AreaMode | AutofocusFeatures.FocusMode;

        public AutofocusPlace Read(FileParts file, RawContent content)
        {
            ArgumentNullException.ThrowIfNull(file);
            ArgumentNullException.ThrowIfNull(content);
            var entries = CanonMakerNote.EntriesOf(file, content);
            var (imageWidth, imageHeight, area, areaMode, pointsInFocus) = CanonMakerNote.AutofocusInfoOf(entries);
            return new AutofocusPlace(imageWidth, imageHeight, area, areaMode, CanonMakerNote.FocusModeOf(entries), TrackedPart.NotRecorded, DetectedSubject.NotRecorded, null, pointsInFocus);
        }
    }
}
