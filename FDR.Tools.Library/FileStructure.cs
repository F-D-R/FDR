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
    public static class FileStructure
    {
        // The formats whose structure is checked; a RAW of the TIFF format (a CR2, a DNG, a NEF, an ARW) is a TIFF
        private enum CheckedFormat
        {
            Jpeg,
            Tiff,
            Cr3,
            Crw,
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

        // Whether FindProblem checks files of this name
        public static bool IsChecked(string fileName)
        {
            ArgumentNullException.ThrowIfNull(fileName);
            return Path.GetExtension(fileName).ToUpperInvariant() is ".JPG" or ".JPEG" or ".TIF" or ".TIFF" || RawContent.CanRead(fileName);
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
                _ => "a CRW file",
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
        // box, or a CRW's header
        private static CheckedFormat? FormatOfContent(ReadOnlySpan<byte> bytes)
        {
            if (StartsLikeJpeg(bytes)) return CheckedFormat.Jpeg;
            if (bytes.Length >= 4 && ((bytes[0] == 'I' && bytes[1] == 'I' && bytes[2] is 42 or 43 && bytes[3] == 0)
                || (bytes[0] == 'M' && bytes[1] == 'M' && bytes[2] == 0 && bytes[3] is 42 or 43)))
                return CheckedFormat.Tiff;
            if (bytes.Length >= 12 && bytes.Slice(4, 8).SequenceEqual("ftypcrx "u8)) return CheckedFormat.Cr3;
            if (bytes.Length >= 14 && bytes[0] == 'I' && bytes[1] == 'I' && bytes.Slice(6, 8).SequenceEqual("HEAPCCDR"u8)) return CheckedFormat.Crw;
            return null;
        }

        private static string? FindProblem(CheckedFormat format, ReadOnlySpan<byte> content)
        {
            return format switch
            {
                CheckedFormat.Jpeg => FindJpegFileProblem(content),
                CheckedFormat.Tiff => FindTiffProblem(content),
                CheckedFormat.Cr3 => FindCr3Problem(content),
                _ => FindCrwProblem(content),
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
    }
}
