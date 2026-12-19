using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FDR.Tools.Library
{
    // Checks that a photo's bytes hold a whole file of its format, without decoding it: the structures must chain together and
    // point inside the file, and every embedded JPEG (a JPG itself, the previews in a RAW, the lossless JPEG data of a CR2 or a
    // DNG) must have whole compressed data. A cut-off copy, damage to the structures, or an encryption breaks that: random or
    // encrypted bytes break a JPEG's rule that FF is followed by 00 or a restart marker within a few hundred bytes. It can't see a
    // well-formed but wrong picture, most flipped bits inside compressed data, or the sensor data of a CR3, a NEF or an ARW (their
    // makers' own compression). ImageSharp is no help here: it decodes damaged JPEGs without complaint, even in its strict mode.
    // A Photoshop file is checked by its parts instead, read from the file as its structure points to them, as it can be
    // gigabytes (see IsCheckedByParts).
    public static class FileStructure
    {
        // The formats whose structure is checked; a RAW of the TIFF format (a CR2, a DNG, a NEF, an ARW) is a TIFF, and a PSB is
        // a Photoshop file as a PSD is
        private enum CheckedFormat
        {
            Jpeg,
            Tiff,
            Cr3,
            Crw,
            Photoshop,
        }

        // Why the file isn't whole, or null if it is. A format FDR doesn't check (e.g. a video) gives null too. A file is checked
        // as the format its bytes start like, even if its name says another (see FindWrongEnding); bytes that start like none of
        // them are checked as the name says, so they aren't whole.
        public static string? FindProblem(string fileName, ReadOnlySpan<byte> bytes)
        {
            ArgumentNullException.ThrowIfNull(fileName);
            var formatOfName = FormatOfName(fileName);
            if (formatOfName == null) return null;
            // DPP's recipe at the end isn't part of the format's own structure
            var content = bytes[..HashFile.ContentLength(bytes)];
            var formatOfContent = FormatOfContent(content);
            if (formatOfContent == null || formatOfContent == formatOfName) return FindProblem(formatOfName.Value, content);
            var problem = FindProblem(formatOfContent.Value, content);
            return problem == null ? null : $"{WrongEnding(fileName, formatOfContent.Value)} {problem}";
        }

        // Whether files of this name are checked from their bytes in memory (see FindProblem)
        public static bool IsChecked(string fileName)
        {
            ArgumentNullException.ThrowIfNull(fileName);
            return Path.GetExtension(fileName).ToUpperInvariant() is ".JPG" or ".JPEG" or ".TIF" or ".TIFF" || RawContent.CanRead(fileName);
        }

        // Whether files of this name are checked by their parts (see FindProblemByParts): Photoshop's PSD and PSB, never read
        // whole, as they can be gigabytes
        public static bool IsCheckedByParts(string fileName)
        {
            ArgumentNullException.ThrowIfNull(fileName);
            return Path.GetExtension(fileName).ToUpperInvariant() is ".PSD" or ".PSB";
        }

        // Why a Photoshop file isn't whole, or null if it is, from the parts its structure points to. A file whose bytes start like
        // another checked format can't be checked so, as those checks need the whole file in memory: then otherFormat tells
        // what it is (see FindWrongEnding), and it isn't checked. A file that changes while it's read is a failed read, an
        // IOException, which Hash and Verify report and try again in their next run, and not a reason to stop.
        public static string? FindProblemByParts(FileInfo file, out string? otherFormat)
        {
            ArgumentNullException.ThrowIfNull(file);
            otherFormat = null;
            try
            {
                using var handle = File.OpenHandle(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
                var parts = new FileParts(handle);
                var formatOfContent = FormatOfContent(parts.Read(0, (int)Math.Min(parts.Length, 16)));
                if (formatOfContent is not (null or CheckedFormat.Photoshop))
                {
                    otherFormat = WrongEnding(file.Name, formatOfContent.Value);
                    return null;
                }
                return FindPhotoshopProblem(parts);
            }
            catch (InvalidDataException ex)
            {
                throw new IOException(ex.Message, ex);
            }
        }

        // What the file is, if its bytes start like another checked format than its name says, e.g. "It's a TIFF file, though its
        // name ends in .jpg.", or null. Found on the backup drive: a scanned document, a TIFF saved as .jpg, which viewers showed
        // without a sign, was marked as damaged.
        public static string? FindWrongEnding(string fileName, ReadOnlySpan<byte> bytes)
        {
            ArgumentNullException.ThrowIfNull(fileName);
            var formatOfName = FormatOfName(fileName);
            var formatOfContent = FormatOfContent(bytes);
            if (formatOfName == null || formatOfContent == null || formatOfContent == formatOfName) return null;
            return WrongEnding(fileName, formatOfContent.Value);
        }

        private static string WrongEnding(string fileName, CheckedFormat formatOfContent)
        {
            var what = formatOfContent switch
            {
                CheckedFormat.Jpeg => "a JPEG image",
                CheckedFormat.Tiff => "a TIFF file",
                CheckedFormat.Cr3 => "a CR3 file",
                CheckedFormat.Crw => "a CRW file",
                _ => "a Photoshop file",
            };
            return $"It's {what}, though its name ends in {Path.GetExtension(fileName)}.";
        }

        private static CheckedFormat? FormatOfName(string fileName)
        {
            switch (Path.GetExtension(fileName).ToUpperInvariant())
            {
                case ".JPG":
                case ".JPEG":
                    return CheckedFormat.Jpeg;
                case ".TIF":
                case ".TIFF":
                    return CheckedFormat.Tiff;
                case ".PSD":
                case ".PSB":
                    return CheckedFormat.Photoshop;
            }
            // The RAW formats, as Convert reads them (see RawContent.FormatOf)
            return RawContent.FormatOf(fileName) switch
            {
                RawFormat.Tiff => CheckedFormat.Tiff,
                RawFormat.Cr3 => CheckedFormat.Cr3,
                RawFormat.Crw => CheckedFormat.Crw,
                _ => null,
            };
        }

        // The checked format whose start the bytes have: a JPEG's start marker, a TIFF's header (BigTIFF too), a CR3's file type
        // box, a CRW's header, or a Photoshop file's signature
        private static CheckedFormat? FormatOfContent(ReadOnlySpan<byte> bytes)
        {
            if (StartsLikeJpeg(bytes)) return CheckedFormat.Jpeg;
            if (bytes.Length >= 4 && ((bytes[0] == 'I' && bytes[1] == 'I' && bytes[2] is 42 or 43 && bytes[3] == 0)
                || (bytes[0] == 'M' && bytes[1] == 'M' && bytes[2] == 0 && bytes[3] is 42 or 43)))
                return CheckedFormat.Tiff;
            if (bytes.Length >= 12 && bytes.Slice(4, 8).SequenceEqual("ftypcrx "u8)) return CheckedFormat.Cr3;
            if (bytes.Length >= 14 && bytes[0] == 'I' && bytes[1] == 'I' && bytes.Slice(6, 8).SequenceEqual("HEAPCCDR"u8)) return CheckedFormat.Crw;
            if (bytes.StartsWith("8BPS"u8)) return CheckedFormat.Photoshop;
            return null;
        }

        private static string? FindProblem(CheckedFormat format, ReadOnlySpan<byte> content)
        {
            return format switch
            {
                CheckedFormat.Jpeg => FindJpegFileProblem(content),
                CheckedFormat.Tiff => FindTiffProblem(content),
                CheckedFormat.Cr3 => FindCr3Problem(content),
                CheckedFormat.Crw => FindCrwProblem(content),
                // Only a Photoshop file named as another format, which is rare, is read whole, so its bytes are copied
                _ => FindPhotoshopProblem(new FileParts(content.ToArray())),
            };
        }

        #region JPEG

        // A JPG: one JPEG image from the start, maybe followed by more (e.g. the previews of the Multi-Picture Format), which are
        // checked too, and by data FDR doesn't know (e.g. the video of a motion photo), which isn't
        private static string? FindJpegFileProblem(ReadOnlySpan<byte> bytes)
        {
            var problem = FindJpegProblem(bytes, out int end);
            if (problem != null) return problem;
            while (end + 2 < bytes.Length && bytes[end] == 0xFF && bytes[end + 1] == 0xD8 && bytes[end + 2] == 0xFF)
            {
                problem = FindJpegProblem(bytes[end..], out int length);
                if (problem != null) return $"The image after byte {end}: {problem}";
                end += length;
            }
            return null;
        }

        // Checks one JPEG image from the start of the bytes, and tells where it ends (after its end marker). Its segments must
        // chain from the start marker to the compressed data. In the compressed data FF may only be followed by 00 (a stuffed FF),
        // FF (fill) or a restart marker, the restart markers counting 0 to 7 again and again, until a segment (e.g. the next scan of
        // a progressive JPEG) or the end marker comes. There must be compressed data before the end marker.
        internal static string? FindJpegProblem(ReadOnlySpan<byte> bytes, out int end)
        {
            end = 0;
            if (bytes.Length < 4 || bytes[0] != 0xFF || bytes[1] != 0xD8) return "It doesn't start like a JPEG image.";
            int position = 2;
            bool scanned = false;
            while (true)
            {
                if (position + 1 >= bytes.Length) return "It ends before its end marker.";
                if (bytes[position] != 0xFF) return $"There's no marker where a segment should start (at byte {position}).";
                while (position + 1 < bytes.Length && bytes[position + 1] == 0xFF) position++;
                if (position + 1 >= bytes.Length) return "It ends before its end marker.";

                byte marker = bytes[position + 1];
                if (marker == 0xD9)
                {
                    if (!scanned) return "It has no image data.";
                    end = position + 2;
                    return null;
                }
                if (marker == 0x00 || marker == 0xD8) return $"There's a wrong marker where a segment should start (at byte {position}).";
                if (marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7))
                {
                    position += 2;
                    continue;
                }
                if (position + 4 > bytes.Length) return "It ends in a segment's header.";
                int length = BinaryPrimitives.ReadUInt16BigEndian(bytes.Slice(position + 2, 2));
                if (length < 2 || position + 2 + length > bytes.Length) return $"A segment runs past the end (at byte {position}).";
                position += 2 + length;
                if (marker != 0xDA) continue;

                // The compressed data of a scan
                scanned = true;
                int restarts = 0;
                while (true)
                {
                    int next = bytes[position..].IndexOf((byte)0xFF);
                    if (next < 0 || position + next + 1 >= bytes.Length) return "Its compressed data runs to the end without an end marker.";
                    position += next;
                    byte following = bytes[position + 1];
                    if (following == 0x00)
                        position += 2;
                    else if (following == 0xFF)
                        position += 1;
                    else if (following >= 0xD0 && following <= 0xD7)
                    {
                        if (following - 0xD0 != restarts % 8) return $"A restart marker is out of order (at byte {position}).";
                        restarts++;
                        position += 2;
                    }
                    else
                        break;
                }
            }
        }

        // Checks the JPEG image that the bytes start with; its end marker has to lie within them
        private static string? FindEmbeddedJpegProblem(ReadOnlySpan<byte> bytes, string what)
        {
            var problem = FindJpegProblem(bytes, out _);
            return problem == null ? null : $"{what}: {problem}";
        }

        private static bool StartsLikeJpeg(ReadOnlySpan<byte> bytes)
        {
            return bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;
        }

        #endregion

        #region TIFF (TIF, CR2, DNG, NEF, ARW)

        private const ushort StripOffsetsTag = 0x0111;
        private const ushort StripByteCountsTag = 0x0117;
        private const ushort TileOffsetsTag = 0x0144;
        private const ushort TileByteCountsTag = 0x0145;
        private const ushort SubDirectoriesTag = 0x014A;
        private const ushort JpegOffsetTag = 0x0201;
        private const ushort JpegLengthTag = 0x0202;
        private const ushort ExifDirectoryTag = 0x8769;
        private const ushort GpsDirectoryTag = 0x8825;
        private const ushort InteroperabilityDirectoryTag = 0xA005;

        // A TIFF file and the formats built on it: the directories chain from the header, and every value and image part they
        // point to lies inside the file; the image parts that are JPEG data (the previews, and the lossless JPEG sensor data of a
        // CR2 or a DNG) are checked as JPEG images. A maker note's insides aren't, as each maker writes its own.
        private static string? FindTiffProblem(ReadOnlySpan<byte> bytes)
        {
            if (bytes.Length < 8) return "It's too short for a TIFF file.";
            bool littleEndian;
            if (bytes[0] == (byte)'I' && bytes[1] == (byte)'I') littleEndian = true;
            else if (bytes[0] == (byte)'M' && bytes[1] == (byte)'M') littleEndian = false;
            else return "It doesn't start like a TIFF file.";

            ushort U16(ReadOnlySpan<byte> data, long at) => littleEndian ? BinaryPrimitives.ReadUInt16LittleEndian(data.Slice((int)at, 2)) : BinaryPrimitives.ReadUInt16BigEndian(data.Slice((int)at, 2));
            uint U32(ReadOnlySpan<byte> data, long at) => littleEndian ? BinaryPrimitives.ReadUInt32LittleEndian(data.Slice((int)at, 4)) : BinaryPrimitives.ReadUInt32BigEndian(data.Slice((int)at, 4));

            var version = U16(bytes, 2);
            if (version == 43) return null;     // BigTIFF isn't checked
            if (version != 42) return "It doesn't start like a TIFF file.";

            var pending = new Queue<long>();
            var visited = new HashSet<long>();
            pending.Enqueue(U32(bytes, 4));
            while (pending.Count > 0)
            {
                long directory = pending.Dequeue();
                if (directory == 0 || !visited.Add(directory)) continue;
                if (visited.Count > 10000) return "It has too many directories.";
                if (directory + 2 > bytes.Length) return $"A directory lies outside the file (at byte {directory}).";
                int count = U16(bytes, directory);
                long entriesEnd = directory + 2 + count * 12L;
                if (entriesEnd + 4 > bytes.Length) return $"A directory runs past the end (at byte {directory}).";

                var parts = new Dictionary<ushort, List<long>>();
                for (int k = 0; k < count; k++)
                {
                    long entry = directory + 2 + k * 12L;
                    ushort tag = U16(bytes, entry);
                    ushort type = U16(bytes, entry + 2);
                    long valueCount = U32(bytes, entry + 4);
                    int typeLength = TiffTypeLength(type);
                    if (typeLength == 0) continue;
                    long valueLength = valueCount * typeLength;
                    long valuePosition = entry + 8;
                    if (valueLength > 4)
                    {
                        valuePosition = U32(bytes, entry + 8);
                        if (valuePosition + valueLength > bytes.Length) return $"The value of tag {tag:X4} lies outside the file (in the directory at byte {directory}).";
                    }

                    if (tag is StripOffsetsTag or StripByteCountsTag or TileOffsetsTag or TileByteCountsTag or SubDirectoriesTag or JpegOffsetTag or JpegLengthTag
                        or ExifDirectoryTag or GpsDirectoryTag or InteroperabilityDirectoryTag)
                    {
                        if (type is not (3 or 4 or 13)) continue;
                        var values = new List<long>();
                        for (long n = 0; n < valueCount && n < 1_000_000; n++)
                            values.Add(type == 3 ? U16(bytes, valuePosition + n * 2) : U32(bytes, valuePosition + n * 4));
                        parts[tag] = values;
                    }
                }
                pending.Enqueue(U32(bytes, entriesEnd));
                foreach (var tag in new[] { SubDirectoriesTag, ExifDirectoryTag, GpsDirectoryTag, InteroperabilityDirectoryTag })
                    if (parts.TryGetValue(tag, out var directories))
                        foreach (var subDirectory in directories) pending.Enqueue(subDirectory);

                var problem = FindTiffPartsProblem(bytes, parts, StripOffsetsTag, StripByteCountsTag, "A strip", directory)
                    ?? FindTiffPartsProblem(bytes, parts, TileOffsetsTag, TileByteCountsTag, "A tile", directory)
                    ?? FindTiffPartsProblem(bytes, parts, JpegOffsetTag, JpegLengthTag, "The JPEG preview", directory);
                if (problem != null) return problem;
            }
            return null;
        }

        // The image parts of a directory (strips, tiles or a JPEG preview) lie inside the file, and those that are JPEG data are
        // whole JPEG images
        private static string? FindTiffPartsProblem(ReadOnlySpan<byte> bytes, Dictionary<ushort, List<long>> parts, ushort offsetsTag, ushort lengthsTag, string what, long directory)
        {
            if (!parts.TryGetValue(offsetsTag, out var offsets) || !parts.TryGetValue(lengthsTag, out var lengths)) return null;
            if (offsets.Count != lengths.Count) return $"{what}'s offsets and lengths don't match (in the directory at byte {directory}).";
            for (int n = 0; n < offsets.Count; n++)
            {
                if (offsets[n] + lengths[n] > bytes.Length) return $"{what} lies outside the file (in the directory at byte {directory}).";
                var part = bytes.Slice((int)offsets[n], (int)lengths[n]);
                if (StartsLikeJpeg(part))
                {
                    var problem = FindEmbeddedJpegProblem(part, $"{what} at byte {offsets[n]}");
                    if (problem != null) return problem;
                }
            }
            return null;
        }

        private static int TiffTypeLength(ushort type)
        {
            return type switch
            {
                1 or 2 or 6 or 7 => 1,
                3 or 8 => 2,
                4 or 9 or 11 or 13 => 4,
                5 or 10 or 12 => 8,
                _ => 0
            };
        }

        #endregion

        #region CR3 (ISO base media file)

        internal static readonly byte[] CanonBoxUuid = [0x85, 0xc0, 0xb6, 0x87, 0x82, 0x0f, 0x11, 0xe0, 0x81, 0x11, 0xf4, 0xce, 0x46, 0x2b, 0x6a, 0x48];
        internal static readonly byte[] PreviewBoxUuid = [0xea, 0xf4, 0x2b, 0x5e, 0x1c, 0x98, 0x4b, 0x88, 0xb9, 0xfb, 0xb7, 0xdc, 0x40, 0x6e, 0x4d, 0x16];
        internal static readonly HashSet<string> ContainerBoxes = ["moov", "trak", "mdia", "minf", "stbl", "dinf", "edts"];

        // What the boxes of a track's sample tables hold
        internal sealed class Track
        {
            public List<long> Sizes { get; } = new();
            public List<long> ChunkOffsets { get; } = new();
            public List<(long FirstChunk, long SamplesPerChunk)> SamplesPerChunk { get; } = new();

            // What its samples are, by its sample description: e.g. CRAW for images, CTMD for Canon's timed metadata
            public string? Format { get; set; }

            // Where the samples lie: chunk by chunk, each chunk's samples one after the other. Null if the tables disagree (the
            // chunks hold more samples than there are sizes).
            public List<(long Offset, long Size)>? Samples()
            {
                var samples = new List<(long Offset, long Size)>();
                int sample = 0;
                for (int chunk = 0; chunk < ChunkOffsets.Count; chunk++)
                {
                    long samplesInChunk = 1;
                    foreach (var entry in SamplesPerChunk)
                        if (entry.FirstChunk <= chunk + 1) samplesInChunk = entry.SamplesPerChunk;
                    long offset = ChunkOffsets[chunk];
                    for (long s = 0; s < samplesInChunk; s++)
                    {
                        if (sample >= Sizes.Count) return null;
                        long size = Sizes[sample++];
                        samples.Add((offset, size));
                        offset += size;
                    }
                }
                return samples;
            }
        }

        // A CR3: its boxes chain from the start to the end of the file, and so do the boxes inside the containers (Canon's own box
        // included); every sample of every track lies inside the file, and the samples that are JPEG data (the full-size preview)
        // are whole JPEG images, as are the preview and the thumbnail in their own boxes. The sensor data is Canon's own
        // compression, so it isn't checked beyond its place.
        private static string? FindCr3Problem(ReadOnlySpan<byte> bytes)
        {
            var tracks = new List<Track>();
            var jpegs = new List<(long Start, long End, string What)>();
            var problem = FindBoxesProblem(bytes, 0, bytes.Length, 0, null, tracks, jpegs);
            if (problem != null) return problem;

            for (int t = 0; t < tracks.Count; t++)
            {
                var samples = tracks[t].Samples();
                if (samples == null) return $"The sample tables of track {t + 1} disagree.";
                foreach (var (offset, size) in samples)
                {
                    if (offset + size > bytes.Length) return $"A sample of track {t + 1} lies outside the file.";
                    var data = bytes.Slice((int)offset, (int)size);
                    if (StartsLikeJpeg(data))
                    {
                        var jpegProblem = FindEmbeddedJpegProblem(data, $"The JPEG of track {t + 1}");
                        if (jpegProblem != null) return jpegProblem;
                    }
                }
            }

            foreach (var (start, end, what) in jpegs)
            {
                var data = bytes[(int)start..(int)end];
                int jpegStart = data.IndexOf(new byte[] { 0xFF, 0xD8, 0xFF });
                if (jpegStart < 0) return $"{what} has no JPEG image.";
                var jpegProblem = FindEmbeddedJpegProblem(data[jpegStart..], what);
                if (jpegProblem != null) return jpegProblem;
            }
            return null;
        }

        // The boxes from start to end chain exactly, and the containers' insides too; the sample tables and the preview boxes are
        // collected on the way
        private static string? FindBoxesProblem(ReadOnlySpan<byte> bytes, long start, long end, int depth, Track? track, List<Track> tracks, List<(long Start, long End, string What)> jpegs)
        {
            if (depth > 16) return "Its boxes are nested too deep.";
            long position = start;
            while (position < end)
            {
                if (position + 8 > end) return $"A box header runs past its container (at byte {position}).";
                long size = BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice((int)position, 4));
                string type = Encoding.ASCII.GetString(bytes.Slice((int)position + 4, 4));
                long headerLength = 8;
                if (size == 1)
                {
                    if (position + 16 > end) return $"A box header runs past its container (at byte {position}).";
                    size = (long)BinaryPrimitives.ReadUInt64BigEndian(bytes.Slice((int)position + 8, 8));
                    headerLength = 16;
                }
                else if (size == 0)
                    size = end - position;
                if (size < headerLength || position + size > end) return $"The box {type} runs past its container (at byte {position}).";

                long payload = position + headerLength;
                long boxEnd = position + size;
                if (ContainerBoxes.Contains(type))
                {
                    Track? inner = track;
                    if (type == "trak")
                    {
                        inner = new Track();
                        tracks.Add(inner);
                    }
                    var problem = FindBoxesProblem(bytes, payload, boxEnd, depth + 1, inner, tracks, jpegs);
                    if (problem != null) return problem;
                }
                else if (type == "uuid" && payload + 16 <= boxEnd)
                {
                    var uuid = bytes.Slice((int)payload, 16);
                    if (uuid.SequenceEqual(CanonBoxUuid))
                    {
                        var problem = FindBoxesProblem(bytes, payload + 16, boxEnd, depth + 1, track, tracks, jpegs);
                        if (problem != null) return problem;
                    }
                    else if (uuid.SequenceEqual(PreviewBoxUuid))
                        jpegs.Add((payload + 16, boxEnd, "The preview"));
                }
                else if (type == "THMB")
                    jpegs.Add((payload, boxEnd, "The thumbnail"));
                else if (track != null && type is "stsz" or "stco" or "co64" or "stsc")
                {
                    var problem = ReadSampleTable(bytes.Slice((int)payload, (int)(boxEnd - payload)), type, track);
                    if (problem != null) return problem;
                }
                position = boxEnd;
            }
            return null;
        }

        // A sample table's entries, after its version and flags; their count has to fit the box
        internal static string? ReadSampleTable(ReadOnlySpan<byte> payload, string type, Track track)
        {
            if (payload.Length < 8) return $"The {type} box is too short.";
            static long U32(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt32BigEndian(data.Slice(at, 4));
            switch (type)
            {
                case "stsz":
                    {
                        if (payload.Length < 12) return "The stsz box is too short.";
                        long sampleSize = U32(payload, 4);
                        long count = U32(payload, 8);
                        if (sampleSize == 0 && 12 + count * 4 > payload.Length) return "The stsz box is shorter than its entries.";
                        for (int n = 0; n < count && n < 1_000_000; n++) track.Sizes.Add(sampleSize != 0 ? sampleSize : U32(payload, 12 + n * 4));
                        return null;
                    }
                case "stco":
                case "co64":
                    {
                        long count = U32(payload, 4);
                        int entryLength = type == "co64" ? 8 : 4;
                        if (8 + count * entryLength > payload.Length) return $"The {type} box is shorter than its entries.";
                        for (int n = 0; n < count && n < 1_000_000; n++)
                            track.ChunkOffsets.Add(type == "co64" ? (long)BinaryPrimitives.ReadUInt64BigEndian(payload.Slice(8 + n * 8, 8)) : U32(payload, 8 + n * 4));
                        return null;
                    }
                default:
                    {
                        long count = U32(payload, 4);
                        if (8 + count * 12 > payload.Length) return "The stsc box is shorter than its entries.";
                        for (int n = 0; n < count && n < 1_000_000; n++) track.SamplesPerChunk.Add((U32(payload, 8 + n * 12), U32(payload, 12 + n * 12)));
                        return null;
                    }
            }
        }

        #endregion

        #region CRW (CIFF)

        // A CRW: the header, then the heap of the whole file; each heap's table of contents sits where its last 4 bytes point, and
        // every entry's data lies inside its heap; the heaps in it are checked the same way, and the JPEG from the raw data as a
        // JPEG image. The sensor data is Canon's own compression, so it isn't checked beyond its place.
        private static string? FindCrwProblem(ReadOnlySpan<byte> bytes)
        {
            if (bytes.Length < 26 || bytes[0] != (byte)'I' || bytes[1] != (byte)'I' || !bytes.Slice(6, 8).SequenceEqual("HEAPCCDR"u8)) return "It doesn't start like a CRW file.";
            long headerLength = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(2, 4));
            if (headerLength < 14 || headerLength >= bytes.Length) return "Its header length is wrong.";
            return FindHeapProblem(bytes, headerLength, bytes.Length, 0);
        }

        private static string? FindHeapProblem(ReadOnlySpan<byte> bytes, long start, long end, int depth)
        {
            if (depth > 16) return "Its heaps are nested too deep.";
            if (end - start < 6) return $"A heap is too short (at byte {start}).";
            long table = start + BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice((int)end - 4, 4));
            if (table + 2 > end - 4) return $"A heap's table lies outside it (the heap at byte {start}).";
            int count = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice((int)table, 2));
            if (table + 2 + count * 10L > end - 4) return $"A heap's table runs past it (the heap at byte {start}).";

            for (int n = 0; n < count; n++)
            {
                long entry = table + 2 + n * 10L;
                int tag = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice((int)entry, 2));
                if ((tag & 0xC000) != 0) continue;      // the value is in the entry itself
                long size = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice((int)entry + 2, 4));
                long offset = start + BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice((int)entry + 6, 4));
                if (offset + size > table) return $"The data of entry {tag:X4} lies outside its heap (the heap at byte {start}).";

                if ((tag & 0x3800) is 0x2800 or 0x3000)
                {
                    var problem = FindHeapProblem(bytes, offset, offset + size, depth + 1);
                    if (problem != null) return problem;
                }
                else if ((tag & 0x3FFF) == 0x2007)
                {
                    var problem = FindEmbeddedJpegProblem(bytes.Slice((int)offset, (int)size), "The JPEG from the raw data");
                    if (problem != null) return problem;
                }
            }
            return null;
        }

        #endregion

        #region Photoshop (PSD, PSB)

        // The signatures of an image resource: Photoshop's, and those of older programs of Adobe (ImageReady and others)
        private static readonly HashSet<string> ResourceSignatures = ["8BIM", "MeSa", "AgHg", "PHUT", "DCSR"];
        // The blocks of extra information whose length is 8 bytes long in a PSB
        private static readonly HashSet<string> LongBlocks = ["LMsk", "Lr16", "Lr32", "Layr", "Mt16", "Mt32", "Mtrn", "Alph", "FMsk", "lnk2", "FEid", "FXid", "PxSD"];

        // A Photoshop file, as Adobe's format describes it, read by its parts: the header; the color data, the image resources and
        // the layers chain by their lengths to the merged image; the resources chain inside their section, and the thumbnail is a
        // whole JPEG image; each layer's record and image data lie inside the layers (a file of 16 or 32 bits has them in a block
        // of extra information); the merged image's data fits its compression: uncompressed exactly its size, the row lengths of
        // RLE adding up exactly to the rest of the file, ZIP not checked further. A PSB has longer lengths in places. Like the
        // other checks, it can't see a wrong pixel. Every part it reads lies inside the file, as found before; a file that changes
        // while it's read throws an InvalidDataException, which isn't damage.

        private static long U16(FileParts parts, long at) => BinaryPrimitives.ReadUInt16BigEndian(parts.Read(at, 2));

        private static long U32(FileParts parts, long at) => BinaryPrimitives.ReadUInt32BigEndian(parts.Read(at, 4));

        // A length of 4 bytes, or of 8 where a PSB has the longer ones. One beyond the file counts as just beyond it, so that
        // positions and sums of lengths can't overflow.
        private static long LengthAt(FileParts parts, long at, bool large)
        {
            ulong length = large ? BinaryPrimitives.ReadUInt64BigEndian(parts.Read(at, 8)) : BinaryPrimitives.ReadUInt32BigEndian(parts.Read(at, 4));
            return (long)Math.Min(length, (ulong)parts.Length + 1);
        }

        private static string? FindPhotoshopProblem(FileParts parts)
        {
            long length = parts.Length;
            if (length < 26 || !parts.Read(0, 4).SequenceEqual("8BPS"u8)) return "It doesn't start like a Photoshop file.";
            long version = U16(parts, 4);
            bool large = version == 2;
            long channels = U16(parts, 12);
            long height = U32(parts, 14);
            long width = U32(parts, 18);
            long depth = U16(parts, 22);
            long mode = U16(parts, 24);
            long maxSize = large ? 300_000 : 30_000;
            if (version is not (1 or 2) || channels is < 1 or > 56 || height < 1 || height > maxSize || width < 1 || width > maxSize
                || depth is not (1 or 8 or 16 or 32) || mode is not (0 or 1 or 2 or 3 or 4 or 7 or 8 or 9))
                return "Its header is wrong.";

            long position = 26;
            if (position + 4 > length || (position += 4 + U32(parts, position)) > length) return "Its color data runs past the end.";

            if (position + 4 > length) return "Its image resources run past the end.";
            long resourcesEnd = position + 4 + U32(parts, position);
            if (resourcesEnd > length) return "Its image resources run past the end.";
            var problem = FindResourcesProblem(parts, position + 4, resourcesEnd);
            if (problem != null) return problem;

            int lengthSize = large ? 8 : 4;
            if (resourcesEnd + lengthSize > length) return "Its layers run past the end.";
            long layersEnd = resourcesEnd + lengthSize + LengthAt(parts, resourcesEnd, large);
            if (layersEnd > length) return "Its layers run past the end.";
            problem = FindLayersProblem(parts, resourcesEnd + lengthSize, layersEnd, large);
            if (problem != null) return problem;

            return FindMergedImageProblem(parts, layersEnd, large, channels * height, (width * depth + 7) / 8);
        }

        // Each resource: its signature, its number, its name (padded to an even length), its data's length, and its data
        // (padded to an even length)
        private static string? FindResourcesProblem(FileParts parts, long start, long end)
        {
            long position = start;
            while (position < end)
            {
                if (position + 12 > end) return $"A resource runs past the image resources (at byte {position}).";
                if (!ResourceSignatures.Contains(Encoding.ASCII.GetString(parts.Read(position, 4)))) return $"A resource doesn't start right (at byte {position}).";
                long number = U16(parts, position + 4);
                long sizeAt = position + 6 + (parts.Read(position + 6, 1)[0] + 2) / 2 * 2;
                if (sizeAt + 4 > end) return $"A resource runs past the image resources (at byte {position}).";
                long size = U32(parts, sizeAt);
                long data = sizeAt + 4;
                if (data + size > end) return $"A resource runs past the image resources (at byte {position}).";
                // The thumbnail (of Photoshop 5 and later, or of 4): 28 bytes of its header, then a JPEG image (format 1); one of
                // pixels (format 0) isn't checked
                if (number is 0x040C or 0x0409)
                {
                    if (size < 28) return "The thumbnail is too short.";
                    var thumbnailProblem = U32(parts, data) == 1 ? FindEmbeddedJpegProblem(parts.Read(data + 28, (int)(size - 28)), "The thumbnail") : null;
                    if (thumbnailProblem != null) return thumbnailProblem;
                }
                position = data + (size + 1) / 2 * 2;
            }
            return null;
        }

        // The section of the layers: the layers' information, the mask of all layers, then the blocks of extra information,
        // maybe padded with zeros, among them the layers of a file of 16 or 32 bits. A flat file may have none of it.
        private static string? FindLayersProblem(FileParts parts, long start, long end, bool large)
        {
            if (start == end) return null;
            int lengthSize = large ? 8 : 4;
            if (start + lengthSize > end) return $"The layers run past their section (at byte {start}).";
            long position = start + lengthSize + LengthAt(parts, start, large);
            if (position > end) return $"The layers run past their section (at byte {start}).";
            if (position > start + lengthSize)
            {
                var problem = FindLayerRecordsProblem(parts, start + lengthSize, position, large);
                if (problem != null) return problem;
            }

            if (position + 4 <= end && (position += 4 + U32(parts, position)) > end) return "The mask of the layers runs past their section.";

            while (position < end)
            {
                if (parts.Read(position, 1)[0] == 0)
                {
                    position++;
                    continue;
                }
                if (position + 12 > end) return $"A block of extra information runs past the layers (at byte {position}).";
                var signature = parts.Read(position, 4);
                if (!signature.SequenceEqual("8BIM"u8) && !signature.SequenceEqual("8B64"u8)) return $"A block of extra information doesn't start right (at byte {position}).";
                var key = Encoding.ASCII.GetString(parts.Read(position + 4, 4));
                bool longLength = large && LongBlocks.Contains(key);
                long data = position + 8 + (longLength ? 8 : 4);
                if (data > end) return $"A block of extra information runs past the layers (at byte {position}).";
                long dataEnd = data + LengthAt(parts, position + 8, longLength);
                if (dataEnd > end) return $"A block of extra information runs past the layers (at byte {position}).";
                if (key is "Lr16" or "Lr32")
                {
                    var problem = FindLayerRecordsProblem(parts, data, dataEnd, large);
                    if (problem != null) return problem;
                }
                position = dataEnd;
            }
            return null;
        }

        // The layers' count, each layer's record (its rectangle, its channels with the lengths of their image data, its blend
        // mode, and its extra data), then the image data of all layers
        private static string? FindLayerRecordsProblem(FileParts parts, long start, long end, bool large)
        {
            if (start + 2 > end) return $"The layers run past their section (at byte {start}).";
            long count = Math.Abs((long)(short)U16(parts, start));
            int lengthSize = large ? 8 : 4;
            long position = start + 2;
            var imageDataLengths = new List<long>();
            for (int layer = 1; layer <= count; layer++)
            {
                if (position + 18 > end) return $"The record of layer {layer} runs past the layers.";
                long channels = U16(parts, position + 16);
                position += 18;
                if (position + channels * (2 + lengthSize) > end) return $"The record of layer {layer} runs past the layers.";
                long imageDataLength = 0;
                for (int channel = 0; channel < channels; channel++)
                {
                    imageDataLength += LengthAt(parts, position + 2, large);
                    position += 2 + lengthSize;
                }
                imageDataLengths.Add(imageDataLength);
                if (position + 16 > end) return $"The record of layer {layer} runs past the layers.";
                if (!parts.Read(position, 4).SequenceEqual("8BIM"u8)) return $"The record of layer {layer} is wrong (at byte {position}).";
                position += 16 + U32(parts, position + 12);
                if (position > end) return $"The record of layer {layer} runs past the layers.";
            }
            for (int layer = 1; layer <= count; layer++)
                if ((position += imageDataLengths[layer - 1]) > end) return $"The image data of layer {layer} runs past the layers.";
            return null;
        }

        // The merged image of all layers: its compression, then its data to the end of the file
        private static string? FindMergedImageProblem(FileParts parts, long start, bool large, long rows, long rowLength)
        {
            if (start + 2 > parts.Length) return "Its merged image is missing.";
            long compression = U16(parts, start);
            long data = start + 2;
            long rest = parts.Length - data;
            switch (compression)
            {
                case 0:
                    return rest == rows * rowLength ? null : $"Its merged image doesn't fit its size: it has {rest} bytes, not {rows * rowLength}.";
                case 1:
                    {
                        // The rows' lengths first, 2 bytes each, or 4 in a PSB; read in pieces, as they can be megabytes
                        int numberLength = large ? 4 : 2;
                        long tableLength = rows * numberLength;
                        if (tableLength > rest) return "The row lengths of its merged image run past the end.";
                        long sum = 0;
                        for (long done = 0; done < tableLength;)
                        {
                            int pieceLength = (int)Math.Min(64 * 1024, tableLength - done);
                            var piece = parts.Read(data + done, pieceLength);
                            for (int n = 0; n < pieceLength; n += numberLength)
                                sum += large ? BinaryPrimitives.ReadUInt32BigEndian(piece.Slice(n, 4)) : BinaryPrimitives.ReadUInt16BigEndian(piece.Slice(n, 2));
                            done += pieceLength;
                        }
                        return sum == rest - tableLength ? null : $"The rows of its merged image don't add up to the rest of the file: {sum} bytes, not {rest - tableLength}.";
                    }
                case 2:
                case 3:
                    return rest > 0 ? null : "Its merged image has no data.";
                default:
                    return $"Its merged image has an unknown compression ({compression}).";
            }
        }

        #endregion
    }
}
