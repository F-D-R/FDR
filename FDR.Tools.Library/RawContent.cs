using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace FDR.Tools.Library
{
    // The structure of a RAW format's files: a TIFF (CR2, DNG, NEF, ARW), Canon's ISO media file (CR3) or Canon's heap (CRW)
    internal enum RawFormat
    {
        Tiff,
        Cr3,
        Crw,
    }

    // What a RAW holds for a conversion: where its JPEG images lie, and its metadata. A camera stores a JPEG in its RAWs (a CR3,
    // a CR2, a CRW, a NEF, an ARW; most DNGs too) for its own screen, of the full size or about half of it, without EXIF; the
    // largest one is the image of the conversion. Only the structures are read, from the file's start mostly, and the JPEG
    // images' headers, not the sensor data, so a RAW on the NAS takes a few reads.
    internal sealed class RawContent
    {
        // The RAW formats it reads, as the extensions of their files. It's the one list of the RAW formats: Hash, Verify, Cleanup
        // and the structure check take these too, and FormatOf tells each one's structure.
        internal static readonly string[] Extensions = [".CR3", ".CR2", ".CRW", ".DNG", ".NEF", ".ARW"];

        // The list as a file filter: Convert's default, and the RAWs Cleanup looks at
        internal static readonly string FileFilter = string.Join("|", Extensions.Select(extension => "*" + extension));

        // The list as the texts name the formats: "CR3, CR2, CRW, …"
        internal static readonly string Names = string.Join(", ", Extensions.Select(extension => extension.TrimStart('.')));

        private const ushort CompressionTag = 0x0103;
        private const ushort StripOffsetsTag = 0x0111;
        private const ushort StripByteCountsTag = 0x0117;
        private const ushort SubDirectoriesTag = 0x014A;
        private const ushort JpegOffsetTag = 0x0201;
        private const ushort JpegLengthTag = 0x0202;
        private const ushort PreviewColorSpaceTag = 0xC71A;
        private const int MaxDirectories = 100;
        private const int MaxDepth = 16;

        private RawContent()
        {
        }

        // The places of the JPEG images (and of other images that may be JPEGs: the frame header tells), with the color space the
        // RAW gives the image itself (a DNG its preview's), or null
        public List<(long Offset, long Length, ushort? ColorSpace)> JpegAreas { get; } = new();

        public RawMetadata Metadata { get; } = new();

        // Where the maker note's directory is, read with the metadata: a CR3's, in its CMT3 box; null for the other formats yet,
        // and for a CR3 whose box doesn't hold a TIFF, as a conversion doesn't need it
        public TiffDirectory? MakerNote { get; private set; }

        // What a CRW tells of its photo beside the EXIF entries made of it, read with the metadata; null for the other formats,
        // whose EXIF has them: the picture's size, and the lens' shortest and longest focal length in millimetres, as it doesn't
        // name the lens
        public (int Width, int Height)? CrwSize { get; private set; }

        public (double Shortest, double Longest)? CrwFocalLengths { get; private set; }

        // Where the timed metadata lies, read with the metadata: the samples of a CR3's CTMD track, records of the camera's state
        // at the shot, among them a maker note with Canon's camera info, which holds the AF tracking record
        public List<(long Offset, long Length)> TimedMetadata { get; } = new();

        public static bool CanRead(string fileName)
        {
            ArgumentNullException.ThrowIfNull(fileName);
            return Extensions.Contains(Path.GetExtension(fileName).ToUpperInvariant());
        }

        // The structure of a RAW of this name, by its extension in any letter case, or null if it isn't one it reads: the one place
        // that tells it, for Convert's reader and the structure check
        internal static RawFormat? FormatOf(string fileName)
        {
            ArgumentNullException.ThrowIfNull(fileName);
            if (!CanRead(fileName)) return null;
            switch (Path.GetExtension(fileName).ToUpperInvariant())
            {
                case ".CR3":
                    return RawFormat.Cr3;
                case ".CR2":
                case ".DNG":
                case ".NEF":
                case ".ARW":
                    return RawFormat.Tiff;
                case ".CRW":
                    return RawFormat.Crw;
                default:
                    return null;
            }
        }

        // Reads the structures of a RAW, and with withMetadata its metadata too. A structure that doesn't chain or points outside
        // the file is an InvalidDataException.
        public static RawContent Read(FileParts file, string fileName, bool withMetadata)
        {
            ArgumentNullException.ThrowIfNull(file);
            ArgumentNullException.ThrowIfNull(fileName);
            var content = new RawContent();
            switch (FormatOf(fileName))
            {
                case RawFormat.Cr3:
                    content.ReadCr3(file, withMetadata);
                    break;
                case RawFormat.Tiff:
                    content.ReadTiff(file, withMetadata);
                    break;
                case RawFormat.Crw:
                    content.ReadCrw(file, withMetadata);
                    break;
                default:
                    throw new InvalidDataException($"It isn't a RAW that can be converted, only {Names} files are.");
            }
            return content;
        }

        // The largest of the JPEG images, whole (to its end marker), with its size and the color space the RAW gives it itself.
        // Only a baseline, an extended or a progressive JPEG counts: the lossless JPEG of a CR2's or a DNG's sensor data is no
        // image to show. The largest one cut off or damaged is an InvalidDataException, rather than a smaller one taken in its place.
        public byte[] ReadLargestJpeg(FileParts file, out int width, out int height, out ushort? colorSpace) => ReadJpegOfSide(file, int.MaxValue, out width, out height, out colorSpace);

        // The smallest of them with a side at least so long, or else the largest: a small copy of a CR3 takes a third of the time
        // so. It has to have the largest one's shape, as a thumbnail can have black bars.
        public byte[] ReadJpegOfSide(FileParts file, int side, out int width, out int height, out ushort? colorSpace)
        {
            ArgumentNullException.ThrowIfNull(file);
            var images = new List<(long Offset, long Length, int Width, int Height, ushort? ColorSpace)>();
            foreach (var (offset, length, areaColorSpace) in JpegAreas)
                if (ReadFrame(file, offset, length) is { Marker: 0xC0 or 0xC1 or 0xC2 } frame) images.Add((offset, length, frame.Width, frame.Height, areaColorSpace));
            if (images.Count == 0) throw new InvalidDataException("It has no JPEG image.");
            var largest = images.MaxBy(image => (long)image.Width * image.Height);
            var shape = (double)largest.Width / largest.Height;
            var chosen = images.Where(image => Math.Max(image.Width, image.Height) >= side && Math.Abs((double)image.Width / image.Height / shape - 1) < 0.02)
                .OrderBy(image => (long)image.Width * image.Height).FirstOrDefault(largest);
            if (chosen.Length > int.MaxValue) throw new InvalidDataException("Its JPEG image is too long.");

            var bytes = file.Read(chosen.Offset, (int)chosen.Length).ToArray();
            var problem = FileStructure.FindJpegProblem(bytes, out int end);
            if (problem != null) throw new InvalidDataException($"Its JPEG image isn't whole: {problem}");
            (width, height, colorSpace) = (chosen.Width, chosen.Height, chosen.ColorSpace);
            return end == bytes.Length ? bytes : bytes[..end];
        }

        // The frame header of a JPEG image that starts at the offset: its marker (SOF0 to SOF15) and its size. Null if it isn't a
        // JPEG image, or it has no frame header before its image data.
        private static (byte Marker, int Width, int Height)? ReadFrame(FileParts file, long offset, long length)
        {
            long end = offset + length;
            if (length < 4) return null;
            var start = file.Read(offset, 3);
            if (start[0] != 0xFF || start[1] != 0xD8 || start[2] != 0xFF) return null;

            long position = offset + 2;
            for (int segments = 0; segments < 1000; segments++)
            {
                if (position + 4 > end) return null;
                var header = file.Read(position, 4);
                if (header[0] != 0xFF) return null;
                byte marker = header[1];
                if (marker == 0xFF)
                {
                    position++;
                    continue;
                }
                if (marker is 0xDA or 0xD9 or 0xD8 or 0x00) return null;
                if (marker == 0x01 || marker is >= 0xD0 and <= 0xD7)
                {
                    position += 2;
                    continue;
                }
                if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
                {
                    if (position + 9 > end) return null;
                    var frame = file.Read(position, 9);
                    return (marker, BinaryPrimitives.ReadUInt16BigEndian(frame[7..]), BinaryPrimitives.ReadUInt16BigEndian(frame[5..]));
                }
                int segmentLength = BinaryPrimitives.ReadUInt16BigEndian(header[2..]);
                if (segmentLength < 2) return null;
                position += 2 + segmentLength;
            }
            return null;
        }

        #region TIFF (CR2, DNG, NEF, ARW)

        // The directories chain from the header, each image in them may be a JPEG: one in a single strip, compressed as JPEG (the
        // full-size preview of a CR2, the previews of a DNG), or one that JPEGInterchangeFormat points to (a NEF's preview, a
        // CR2's thumbnail, an ARW's preview, thumbnail and full-size JPEG). A DNG's preview's directory may give its color space.
        // The metadata is the first directory's, the Exif and GPS directories it points to, and the interoperability directory the
        // Exif directory points to.
        private void ReadTiff(FileParts file, bool withMetadata)
        {
            var header = file.Read(0, 8);
            var littleEndian = ByteOrder(header) ?? throw new InvalidDataException("It doesn't start like a TIFF file.");
            if (TiffEntry.U16(header[2..], littleEndian) != 42) throw new InvalidDataException("It doesn't start like a TIFF file.");

            var pending = new Queue<long>();
            var visited = new HashSet<long>();
            pending.Enqueue(TiffEntry.U32(header[4..], littleEndian));
            bool first = true;
            while (pending.Count > 0 && visited.Count < MaxDirectories)
            {
                long directory = pending.Dequeue();
                if (directory == 0 || !visited.Add(directory)) continue;
                var entries = TiffEntry.ReadDirectory(file, 0, directory, littleEndian,
                    tag => tag is CompressionTag or StripOffsetsTag or StripByteCountsTag or SubDirectoriesTag or JpegOffsetTag or JpegLengthTag or PreviewColorSpaceTag
                        || (first && withMetadata && (ExifBlock.IsImageTag(tag) || tag is ExifBlock.ExifDirectoryTag or ExifBlock.GpsDirectoryTag)), out long next);
                pending.Enqueue(next);
                foreach (var subDirectory in NumbersOf(entries, SubDirectoriesTag)) pending.Enqueue(subDirectory);

                ushort? colorSpace = NumbersOf(entries, PreviewColorSpaceTag) is [var value and >= 0 and <= ushort.MaxValue] ? (ushort)value : null;
                var jpegOffset = NumbersOf(entries, JpegOffsetTag);
                var jpegLength = NumbersOf(entries, JpegLengthTag);
                if (jpegOffset.Length == 1 && jpegLength.Length == 1) JpegAreas.Add((jpegOffset[0], jpegLength[0], colorSpace));
                var stripOffsets = NumbersOf(entries, StripOffsetsTag);
                var stripLengths = NumbersOf(entries, StripByteCountsTag);
                if (NumbersOf(entries, CompressionTag) is [6 or 7] && stripOffsets.Length == 1 && stripLengths.Length == 1)
                    JpegAreas.Add((stripOffsets[0], stripLengths[0], colorSpace));

                if (first && withMetadata)
                {
                    Metadata.ImageEntries.AddRange(entries.Where(entry => ExifBlock.IsImageTag(entry.Tag)));
                    if (NumbersOf(entries, ExifBlock.ExifDirectoryTag) is [var exifDirectory])
                        ReadExifDirectory(file, 0, exifDirectory, littleEndian);
                    if (NumbersOf(entries, ExifBlock.GpsDirectoryTag) is [var gpsDirectory])
                        Metadata.GpsEntries.AddRange(TiffEntry.ReadDirectory(file, 0, gpsDirectory, littleEndian, tag => true, out _));
                }
                first = false;
            }
        }

        // The Exif directory, and the interoperability directory it points to
        private void ReadExifDirectory(FileParts file, long tiffStart, long directory, bool littleEndian)
        {
            var entries = TiffEntry.ReadDirectory(file, tiffStart, directory, littleEndian, tag => ExifBlock.IsExifTag(tag) || tag == ExifBlock.InteroperabilityDirectoryTag, out _);
            Metadata.ExifEntries.AddRange(entries.Where(entry => ExifBlock.IsExifTag(entry.Tag)));
            if (NumbersOf(entries, ExifBlock.InteroperabilityDirectoryTag) is [var interoperabilityDirectory])
                Metadata.InteroperabilityEntries.AddRange(TiffEntry.ReadDirectory(file, tiffStart, interoperabilityDirectory, littleEndian, tag => true, out _));
        }

        // The numbers of the first entry of a tag, or none
        private static long[] NumbersOf(List<TiffEntry> entries, ushort tag)
        {
            return entries.FirstOrDefault(entry => entry.Tag == tag)?.Numbers() ?? [];
        }

        // Little-endian (true) for "II", big-endian (false) for "MM", or null
        private static bool? ByteOrder(ReadOnlySpan<byte> header)
        {
            if (header[0] == (byte)'I' && header[1] == (byte)'I') return true;
            if (header[0] == (byte)'M' && header[1] == (byte)'M') return false;
            return null;
        }

        #endregion

        #region CR3 (ISO base media file)

        // The boxes from the start: the JPEG images are the samples of the tracks that are JPEG data (the full-size preview), the
        // preview in its own box and the thumbnail. The metadata is in Canon's box, in boxes that are TIFFs of one directory each:
        // CMT1 the image directory, CMT2 the Exif directory, CMT4 the GPS directory (CMT3 is the maker note). The boxes after the
        // media data aren't read: the file ends there, or DPP's recipe follows.
        private void ReadCr3(FileParts file, bool withMetadata)
        {
            var tracks = new List<FileStructure.Track>();
            ReadBoxes(file, 0, file.Length, 0, null, tracks, withMetadata);
            for (int t = 0; t < tracks.Count; t++)
            {
                var samples = tracks[t].Samples() ?? throw new InvalidDataException($"The sample tables of track {t + 1} disagree.");
                JpegAreas.AddRange(samples.Select(sample => (sample.Offset, sample.Size, (ushort?)null)));
                if (withMetadata && tracks[t].Format == "CTMD") TimedMetadata.AddRange(samples);
            }
        }

        private void ReadBoxes(FileParts file, long start, long end, int depth, FileStructure.Track? track, List<FileStructure.Track> tracks, bool withMetadata)
        {
            if (depth > MaxDepth) throw new InvalidDataException("Its boxes are nested too deep.");
            long position = start;
            while (position + 8 <= end)
            {
                var header = file.Read(position, 8);
                long size = BinaryPrimitives.ReadUInt32BigEndian(header);
                string type = Encoding.ASCII.GetString(header[4..]);
                long headerLength = 8;
                if (size == 1)
                {
                    size = (long)BinaryPrimitives.ReadUInt64BigEndian(file.Read(position + 8, 8));
                    headerLength = 16;
                }
                else if (size == 0)
                    size = end - position;
                if (size < headerLength || size > end - position) throw new InvalidDataException($"The box {type} runs past its container (at byte {position}).");

                long payload = position + headerLength;
                long boxEnd = position + size;
                if (FileStructure.ContainerBoxes.Contains(type))
                {
                    var inner = track;
                    if (type == "trak")
                    {
                        inner = new FileStructure.Track();
                        tracks.Add(inner);
                    }
                    ReadBoxes(file, payload, boxEnd, depth + 1, inner, tracks, withMetadata);
                }
                else if (type == "uuid" && payload + 16 <= boxEnd)
                {
                    var uuid = file.Read(payload, 16);
                    if (uuid.SequenceEqual(FileStructure.CanonBoxUuid))
                        ReadBoxes(file, payload + 16, boxEnd, depth + 1, track, tracks, withMetadata);
                    else if (uuid.SequenceEqual(FileStructure.PreviewBoxUuid))
                        AddJpegIn(file, payload + 16, boxEnd);
                }
                else if (type == "THMB")
                    AddJpegIn(file, payload, boxEnd);
                else if (track != null && type == "stsd" && boxEnd - payload >= 16)
                    track.Format = Encoding.ASCII.GetString(file.Read(payload + 12, 4));
                else if (track != null && type is "stsz" or "stco" or "co64" or "stsc")
                {
                    if (boxEnd - payload > FileParts.StartLength) throw new InvalidDataException($"The {type} box is too long.");
                    var problem = FileStructure.ReadSampleTable(file.Read(payload, (int)(boxEnd - payload)), type, track);
                    if (problem != null) throw new InvalidDataException(problem);
                }
                else if (withMetadata && type is "CMT1" or "CMT2" or "CMT4")
                    ReadMetadataBox(file, payload, type);
                else if (withMetadata && type == "CMT3")
                    MakerNote = TiffDirectory.At(file, payload);

                if (depth == 0 && type == "mdat") break;
                position = boxEnd;
            }
        }

        // A box that holds a JPEG image after a header of its own (the preview's and the thumbnail's): the image starts in its first
        // bytes and runs to the box's end at most
        private void AddJpegIn(FileParts file, long start, long end)
        {
            var first = file.Read(start, (int)Math.Min(end - start, 1024));
            int at = first.IndexOf(new byte[] { 0xFF, 0xD8, 0xFF });
            if (at >= 0) JpegAreas.Add((start + at, end - start - at, null));
        }

        private void ReadMetadataBox(FileParts file, long tiffStart, string type)
        {
            var header = file.Read(tiffStart, 8);
            var littleEndian = ByteOrder(header) ?? throw new InvalidDataException($"The {type} box doesn't start like a TIFF.");
            long directory = TiffEntry.U32(header[4..], littleEndian);
            switch (type)
            {
                case "CMT1":
                    Metadata.ImageEntries.AddRange(TiffEntry.ReadDirectory(file, tiffStart, directory, littleEndian, ExifBlock.IsImageTag, out _));
                    break;
                case "CMT2":
                    ReadExifDirectory(file, tiffStart, directory, littleEndian);
                    break;
                default:
                    Metadata.GpsEntries.AddRange(TiffEntry.ReadDirectory(file, tiffStart, directory, littleEndian, tag => true, out _));
                    break;
            }
        }

        #endregion

        #region CRW (CIFF)

        private const int JpegFromRawTag = 0x2007;
        private const int MakeModelTag = 0x080A;
        private const int ImageInfoTag = 0x1810;
        private const int TimeStampTag = 0x180E;
        private const int CameraSettingsTag = 0x102D;

        // The heaps from the header to the end of the content (DPP's recipe may follow): the JPEG image is the one from the raw
        // data. Its metadata isn't EXIF, so the camera, the date and the orientation are made into EXIF entries: the make and the
        // model one after the other, the date as the seconds since 1970 of the camera's clock, the rotation in degrees (0, 90,
        // 180 or 270, the way dcraw turns it into an orientation).
        private void ReadCrw(FileParts file, bool withMetadata)
        {
            var header = file.Read(0, Math.Min((int)file.Length, 14));
            if (header.Length < 14 || header[0] != (byte)'I' || header[1] != (byte)'I' || !header[6..14].SequenceEqual("HEAPCCDR"u8)) throw new InvalidDataException("It doesn't start like a CRW file.");
            long headerLength = BinaryPrimitives.ReadUInt32LittleEndian(header[2..]);
            int tailLength = (int)Math.Min(file.Length, HashFile.TailLength);
            long contentEnd = file.Length - tailLength + HashFile.ContentLength(file.Read(file.Length - tailLength, tailLength));
            if (headerLength < 14 || headerLength >= contentEnd) throw new InvalidDataException("Its header length is wrong.");
            ReadHeap(file, headerLength, contentEnd, 0, withMetadata);
        }

        private void ReadHeap(FileParts file, long start, long end, int depth, bool withMetadata)
        {
            if (depth > MaxDepth) throw new InvalidDataException("Its heaps are nested too deep.");
            if (end - start < 6) throw new InvalidDataException($"A heap is too short (at byte {start}).");
            long table = start + BinaryPrimitives.ReadUInt32LittleEndian(file.Read(end - 4, 4));
            if (table + 2 > end - 4) throw new InvalidDataException($"A heap's table lies outside it (the heap at byte {start}).");
            int count = BinaryPrimitives.ReadUInt16LittleEndian(file.Read(table, 2));
            if (table + 2 + count * 10L > end - 4) throw new InvalidDataException($"A heap's table runs past it (the heap at byte {start}).");
            var entries = file.Read(table + 2, count * 10).ToArray();

            for (int n = 0; n < count; n++)
            {
                var entry = entries.AsSpan(n * 10, 10);
                int tag = BinaryPrimitives.ReadUInt16LittleEndian(entry);
                int id = tag & 0x3FFF;
                if ((tag & 0xC000) != 0) continue;      // the value is in the entry itself: none of those read here
                long size = BinaryPrimitives.ReadUInt32LittleEndian(entry[2..]);
                long offset = start + BinaryPrimitives.ReadUInt32LittleEndian(entry[6..]);
                if (offset + size > table) throw new InvalidDataException($"The data of entry {tag:X4} lies outside its heap (the heap at byte {start}).");

                if ((tag & 0x3800) is 0x2800 or 0x3000)
                    ReadHeap(file, offset, offset + size, depth + 1, withMetadata);
                else if (id == JpegFromRawTag)
                    JpegAreas.Add((offset, size, null));
                else if (withMetadata && id == MakeModelTag && size <= 256)
                {
                    var names = Encoding.ASCII.GetString(file.Read(offset, (int)size)).Split('\0');
                    if (names.Length > 0 && names[0].Length > 0) Metadata.ImageEntries.Add(TiffEntry.Ascii(ExifBlock.MakeTag, names[0]));
                    if (names.Length > 1 && names[1].Length > 0) Metadata.ImageEntries.Add(TiffEntry.Ascii(ExifBlock.ModelTag, names[1]));
                }
                else if (withMetadata && id == ImageInfoTag && size >= 16)
                {
                    var (width, height) = (BinaryPrimitives.ReadInt32LittleEndian(file.Read(offset, 4)), BinaryPrimitives.ReadInt32LittleEndian(file.Read(offset + 4, 4)));
                    if (width > 0 && height > 0) CrwSize = (width, height);
                    int rotation = BinaryPrimitives.ReadInt32LittleEndian(file.Read(offset + 12, 4));
                    Metadata.ImageEntries.Add(TiffEntry.Short(ExifBlock.OrientationTag, OrientationOf(rotation)));
                }
                else if (withMetadata && id == CameraSettingsTag && size >= 52)
                {
                    // 16-bit numbers, as in Canon's maker note: the longest focal length, the shortest, and how many make a millimetre
                    var lens = file.Read(offset + 46, 6);
                    var (longest, shortest, unit) = (BinaryPrimitives.ReadUInt16LittleEndian(lens), BinaryPrimitives.ReadUInt16LittleEndian(lens[2..]), BinaryPrimitives.ReadUInt16LittleEndian(lens[4..]));
                    if (longest > 0 && shortest > 0 && unit > 0) CrwFocalLengths = ((double)shortest / unit, (double)longest / unit);
                }
                else if (withMetadata && id == TimeStampTag && size >= 4)
                {
                    long seconds = BinaryPrimitives.ReadUInt32LittleEndian(file.Read(offset, 4));
                    var date = DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime.ToString("yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture);
                    Metadata.ImageEntries.Add(TiffEntry.Ascii(ExifBlock.DateTimeTag, date));
                    Metadata.ExifEntries.Add(TiffEntry.Ascii(ExifBlock.DateTimeOriginalTag, date));
                    Metadata.ExifEntries.Add(TiffEntry.Ascii(ExifBlock.DateTimeDigitizedTag, date));
                }
            }
        }

        // The EXIF orientation of a CRW's rotation: how the image is to be turned to show it upright
        internal static ushort OrientationOf(int rotation)
        {
            return (((rotation % 360) + 360) % 360) switch
            {
                90 => 6,
                180 => 3,
                270 => 8,
                _ => 1
            };
        }

        #endregion
    }
}
