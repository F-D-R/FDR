using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace FDR.Tools.Library.Test
{
    // RAW files for the tests, small but of the real structures, with their JPEG images and the metadata a conversion copies:
    // a CR2 (a little-endian TIFF), a NEF (a big-endian TIFF), an ARW (a little-endian TIFF), a CR3 and a CRW. Each holds a larger image that isn't one to show
    // (the lossless JPEG sensor data of a CR2, other sensor data elsewhere), which a conversion mustn't take.
    internal static class TestRaws
    {
        public const string Make = "Canon";
        public const string Model = "Canon EOS Test";
        public const string DateTaken = "2024:05:17 06:12:34";
        public const ushort Iso = 400;

        public static byte[] Jpeg(int width, int height)
        {
            return Jpeg(width, height, new Rgb24(40, 120, 60));
        }

        public static byte[] Jpeg(int width, int height, Rgb24 color)
        {
            using var image = new Image<Rgb24>(width, height, color);
            using var stream = new MemoryStream();
            image.SaveAsJpeg(stream);
            return stream.ToArray();
        }

        // A lossless JPEG (SOF3) of the given size, as the sensor data of a CR2 or a DNG: its frame header and a little data
        public static byte[] LosslessJpeg(int width, int height)
        {
            byte[] frame = [0xFF, 0xD8, 0xFF, 0xC3, 0x00, 0x0B, 0x0E, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, 0x01, 0x01, 0x11, 0x00];
            byte[] scan = [0xFF, 0xDA, 0x00, 0x08, 0x01, 0x01, 0x00, 0x01, 0x00, 0x00, 0x12, 0x34, 0x56, 0xFF, 0xD9];
            return frame.Concat(scan).ToArray();
        }

        // The Exif entries every TIFF RAW here has: exposure 1/250 s, the ISO, the date taken, a maker note and the color filter
        // pattern, which a JPG doesn't get, and the sensor's width, which the JPG's replaces. The color space only if given, as
        // some cameras write none.
        private static (ushort, ushort, object)[] ExifEntries(bool withInteroperability, ushort? colorSpace = null)
        {
            var entries = new List<(ushort, ushort, object)>
            {
                (0x829A, 5, new (uint, uint)[] { (1, 250) }),
                (0x8827, 3, new ushort[] { Iso }),
                (0x9000, 7, "0231"u8.ToArray()),
                (0x9003, 2, DateTaken),
                (0x927C, 7, Enumerable.Repeat((byte)0x5A, 300).ToArray()),
                (0xA002, 4, new uint[] { 9999 }),
                (0xA302, 7, new byte[] { 0, 2, 0, 2, 0, 1, 1, 2 })
            };
            if (withInteroperability) entries.Add((0xA005, 4, new TestTiff.Place("interoperability")));
            if (colorSpace is ushort value) entries.Add((0xA001, 3, new ushort[] { value }));
            return entries.ToArray();
        }

        // The GPS entries: version 2.3, latitude 47° 30' 15" N, longitude 19° 2' 0" E
        private static readonly (ushort, ushort, object)[] GpsEntries =
        [
            (0x0000, 1, new byte[] { 2, 3, 0, 0 }),
            (0x0001, 2, "N"),
            (0x0002, 5, new (uint, uint)[] { (47, 1), (30, 1), (15, 1) }),
            (0x0003, 2, "E"),
            (0x0004, 5, new (uint, uint)[] { (19, 1), (2, 1), (0, 1) })
        ];

        // A CR2: the full-size JPEG in a strip of the first directory, a thumbnail after it, the lossless sensor data in the
        // last directory. Orientation 6 (turned right). Its interoperability index is R98, also in Adobe RGB, as a 40D's.
        public static byte[] Cr2(byte[] preview, byte[] thumbnail, byte[] sensorData, ushort? colorSpace = null)
        {
            return new TestTiff(true)
                .Directory("ifd0", "ifd1",
                    (0x0103, 3, new ushort[] { 6 }),
                    (0x010F, 2, Make),
                    (0x0110, 2, Model),
                    (0x0111, 4, new TestTiff.Place("preview")),
                    (0x0112, 3, new ushort[] { 6 }),
                    (0x0117, 4, new TestTiff.LengthOf("preview")),
                    (0x0132, 2, DateTaken),
                    (0x8769, 4, new TestTiff.Place("exif")),
                    (0x8825, 4, new TestTiff.Place("gps")))
                .Directory("ifd1", "ifd3",
                    (0x0201, 4, new TestTiff.Place("thumbnail")),
                    (0x0202, 4, new TestTiff.LengthOf("thumbnail")))
                .Directory("ifd3", null,
                    (0x0103, 3, new ushort[] { 6 }),
                    (0x0111, 4, new TestTiff.Place("sensor")),
                    (0x0117, 4, new TestTiff.LengthOf("sensor")))
                .Directory("exif", null, ExifEntries(true, colorSpace))
                .Directory("interoperability", null, (0x0001, 2, "R98"))
                .Directory("gps", null, GpsEntries)
                .Block("preview", preview)
                .Block("thumbnail", thumbnail)
                .Block("sensor", sensorData)
                .ToArray();
        }

        // A NEF: big-endian, an uncompressed thumbnail in the first directory, the JPEG preview and the sensor data (Nikon's own
        // compression) in its subdirectories. Orientation 8 (turned left).
        public static byte[] Nef(byte[] preview)
        {
            return new TestTiff(false)
                .Directory("ifd0", null,
                    (0x00FE, 4, new uint[] { 1 }),
                    (0x0103, 3, new ushort[] { 1 }),
                    (0x010F, 2, "NIKON CORPORATION"),
                    (0x0110, 2, "NIKON TEST"),
                    (0x0111, 4, new TestTiff.Place("thumbnail")),
                    (0x0112, 3, new ushort[] { 8 }),
                    (0x0117, 4, new TestTiff.LengthOf("thumbnail")),
                    (0x014A, 4, new TestTiff.Places("preview directory", "sensor directory")),
                    (0x0132, 2, DateTaken),
                    (0x8769, 4, new TestTiff.Place("exif")),
                    (0x8825, 4, new TestTiff.Place("gps")))
                .Directory("preview directory", null,
                    (0x0103, 3, new ushort[] { 6 }),
                    (0x0201, 4, new TestTiff.Place("preview")),
                    (0x0202, 4, new TestTiff.LengthOf("preview")))
                .Directory("sensor directory", null,
                    (0x0103, 3, new ushort[] { 34713 }),
                    (0x0111, 4, new TestTiff.Place("sensor")),
                    (0x0117, 4, new TestTiff.LengthOf("sensor")))
                .Directory("exif", null, ExifEntries(false))
                .Directory("gps", null, GpsEntries)
                .Block("thumbnail", new byte[160 * 120 * 3])
                .Block("preview", preview)
                .Block("sensor", Enumerable.Repeat((byte)0xA5, 5000).ToArray())
                .ToArray();
        }

        // An ARW, as a Sony α7 IV writes it: little-endian, a JPEG preview in the first directory (JPEGInterchangeFormat) and the
        // sensor data (Sony's own compression) in its subdirectory, a thumbnail in the second directory and the full-size JPEG
        // in the third. Older Sonys have no third directory, so their preview is the largest. Orientation 6 (turned right).
        public static byte[] Arw(byte[] preview, byte[] full)
        {
            return new TestTiff(true)
                .Directory("ifd0", "ifd1",
                    (0x00FE, 4, new uint[] { 1 }),
                    (0x0103, 3, new ushort[] { 6 }),
                    (0x010F, 2, "SONY"),
                    (0x0110, 2, "ILCE-TEST"),
                    (0x0112, 3, new ushort[] { 6 }),
                    (0x0132, 2, DateTaken),
                    (0x014A, 4, new TestTiff.Place("sensor directory")),
                    (0x0201, 4, new TestTiff.Place("preview")),
                    (0x0202, 4, new TestTiff.LengthOf("preview")),
                    (0x8769, 4, new TestTiff.Place("exif")),
                    (0x8825, 4, new TestTiff.Place("gps")))
                .Directory("ifd1", "ifd2",
                    (0x0103, 3, new ushort[] { 6 }),
                    (0x0201, 4, new TestTiff.Place("thumbnail")),
                    (0x0202, 4, new TestTiff.LengthOf("thumbnail")))
                .Directory("ifd2", null,
                    (0x0103, 3, new ushort[] { 7 }),
                    (0x0201, 4, new TestTiff.Place("full")),
                    (0x0202, 4, new TestTiff.LengthOf("full")))
                .Directory("sensor directory", null,
                    (0x0103, 3, new ushort[] { 32767 }),
                    (0x0111, 4, new TestTiff.Place("sensor")),
                    (0x0117, 4, new TestTiff.LengthOf("sensor")))
                .Directory("exif", null, ExifEntries(false))
                .Directory("gps", null, GpsEntries)
                .Block("preview", preview)
                .Block("thumbnail", Jpeg(16, 12))
                .Block("full", full)
                .Block("sensor", Enumerable.Repeat((byte)0x5A, 9000).ToArray())
                .ToArray();
        }

        // A CR3: the full-size JPEG is the sample of the first track, the sensor data the second's; Canon's box holds the
        // metadata, a TIFF of one directory each (CMT1 the image's, CMT2 the Exif one, CMT3 the maker note, CMT4 the GPS one)
        // and the thumbnail; the preview has a box of its own. Orientation 3 (upside down). Its maker note isn't a TIFF, as a
        // conversion doesn't need it.
        public static byte[] Cr3(byte[] full, byte[] preview, byte[] thumbnail, ushort? colorSpace = null)
        {
            return Cr3(full, preview, thumbnail, colorSpace, Model, new byte[100], null, [], 3);
        }

        // A CR3 of this orientation, e.g. 6 for a photo taken with the camera turned right
        public static byte[] Cr3(byte[] full, ushort orientation)
        {
            return Cr3(full, Jpeg(32, 24), Jpeg(16, 12), null, Model, new byte[100], null, [], orientation);
        }

        // A CR3 of a camera, with its maker note (a TIFF) and, if given, its timed metadata, the sample of a third track, of the
        // CTMD format, after the sensor data, as a camera writes it
        public static byte[] Cr3(string model, byte[] makerNote, byte[]? timedMetadata)
        {
            return Cr3(Jpeg(64, 48), Jpeg(32, 24), Jpeg(16, 12), null, model, makerNote, timedMetadata, [], 3);
        }

        // A CR3 of a camera with its full-size JPEG, its maker note, its timed metadata if given, and Exif entries beside the usual
        // ones, which take the place of those of the same tag
        public static byte[] Cr3(string model, byte[] full, byte[] makerNote, byte[]? timedMetadata, params (ushort, ushort, object)[] exif)
        {
            return Cr3(full, Jpeg(32, 24), Jpeg(16, 12), null, model, makerNote, timedMetadata, exif, 3);
        }

        // The same held in another way
        public static byte[] Cr3(string model, byte[] full, byte[] makerNote, byte[]? timedMetadata, ushort orientation)
        {
            return Cr3(full, Jpeg(32, 24), Jpeg(16, 12), null, model, makerNote, timedMetadata, [], orientation);
        }

        private static byte[] Cr3(byte[] full, byte[] preview, byte[] thumbnail, ushort? colorSpace, string model, byte[] makerNote, byte[]? timedMetadata, (ushort, ushort, object)[] exif, ushort orientation)
        {
            var cmt1 = new TestTiff(true).Directory("ifd0", null, (0x010F, 2, Make), (0x0110, 2, model), (0x0112, 3, new ushort[] { orientation }), (0x0132, 2, DateTaken)).ToArray();
            var exifEntries = ExifEntries(false, colorSpace).Where(entry => exif.All(more => more.Item1 != entry.Item1)).Concat(exif).OrderBy(entry => entry.Item1).ToArray();
            var cmt2 = new TestTiff(true).Directory("exif", null, exifEntries).ToArray();
            var cmt4 = new TestTiff(true).Directory("gps", null, GpsEntries).ToArray();
            var sensorData = Enumerable.Repeat((byte)0xC3, 7000).ToArray();

            var ftyp = Box("ftyp", Encoding.ASCII.GetBytes("crx "), Numbers(1));
            var canon = Box("uuid", FileStructure.CanonBoxUuid, Box("CMT1", cmt1), Box("CMT2", cmt2), Box("CMT3", makerNote), Box("CMT4", cmt4), Box("THMB", new byte[16], thumbnail));
            byte[] Moov(uint fullOffset, uint sensorOffset, uint timedMetadataOffset) => Box("moov", [canon, Track(full.Length, fullOffset, null), Track(sensorData.Length, sensorOffset, null),
                .. timedMetadata == null ? Array.Empty<byte[]>() : [Track(timedMetadata.Length, timedMetadataOffset, "CTMD")]]);
            var previewBox = Box("uuid", FileStructure.PreviewBoxUuid, new byte[8], Box("PRVW", new byte[16], preview));
            var mdatStart = ftyp.Length + Moov(0, 0, 0).Length + previewBox.Length;
            var mdat = Box("mdat", full, sensorData, timedMetadata ?? []);
            var moov = Moov((uint)(mdatStart + 8), (uint)(mdatStart + 8 + full.Length), (uint)(mdatStart + 8 + full.Length + sensorData.Length));
            return ftyp.Concat(moov).Concat(previewBox).Concat(mdat).ToArray();

            // The sample description, which says what the samples are, before the sample tables
            static byte[] Track(int sampleLength, uint sampleOffset, string? format) => Box("trak", Box("mdia", Box("minf", Box("stbl",
                format == null ? [] : Box("stsd", Numbers(0, 1, 16), Encoding.ASCII.GetBytes(format), new byte[8]),
                Box("stsz", Numbers(0, 0, 1, (uint)sampleLength)),
                Box("stsc", Numbers(0, 1, 1, 1, 1)),
                Box("co64", Numbers(0, 1, 0, sampleOffset))))));
        }

        // A DNG: little-endian, an uncompressed thumbnail in the first directory, the JPEG preview and the lossless sensor data
        // in its subdirectories. The preview's directory gives the preview's color space (PreviewColorSpace: 2 sRGB, 3 Adobe RGB)
        // if previewColorSpace is given, as the program that wrote the DNG made the preview, which may differ from the camera's
        // setting in the Exif directory. Orientation 1.
        public static byte[] Dng(byte[] preview, ushort? previewColorSpace, ushort? colorSpace)
        {
            var previewEntries = new List<(ushort, ushort, object)>
            {
                (0x00FE, 4, new uint[] { 1 }),
                (0x0103, 3, new ushort[] { 7 }),
                (0x0111, 4, new TestTiff.Place("preview")),
                (0x0117, 4, new TestTiff.LengthOf("preview"))
            };
            if (previewColorSpace is ushort value) previewEntries.Add((0xC71A, 4, new uint[] { value }));
            return new TestTiff(true)
                .Directory("ifd0", null,
                    (0x00FE, 4, new uint[] { 1 }),
                    (0x0103, 3, new ushort[] { 1 }),
                    (0x010F, 2, Make),
                    (0x0110, 2, Model),
                    (0x0111, 4, new TestTiff.Place("thumbnail")),
                    (0x0112, 3, new ushort[] { 1 }),
                    (0x0117, 4, new TestTiff.LengthOf("thumbnail")),
                    (0x014A, 4, new TestTiff.Places("preview directory", "sensor directory")),
                    (0x0132, 2, DateTaken),
                    (0x8769, 4, new TestTiff.Place("exif")),
                    (0xC612, 1, new byte[] { 1, 4, 0, 0 }))
                .Directory("preview directory", null, previewEntries.ToArray())
                .Directory("sensor directory", null,
                    (0x00FE, 4, new uint[] { 0 }),
                    (0x0103, 3, new ushort[] { 7 }),
                    (0x0111, 4, new TestTiff.Place("sensor")),
                    (0x0117, 4, new TestTiff.LengthOf("sensor")))
                .Directory("exif", null, ExifEntries(false, colorSpace))
                .Block("thumbnail", new byte[16 * 12 * 3])
                .Block("preview", preview)
                .Block("sensor", LosslessJpeg(4000, 3000))
                .ToArray();
        }

        public static byte[] Box(string type, params byte[][] contents)
        {
            var payload = contents.SelectMany(c => c).ToArray();
            var box = new byte[8 + payload.Length];
            BinaryPrimitives.WriteUInt32BigEndian(box.AsSpan(0, 4), (uint)box.Length);
            Encoding.ASCII.GetBytes(type).CopyTo(box, 4);
            payload.CopyTo(box, 8);
            return box;
        }

        private static byte[] Numbers(params uint[] values)
        {
            var bytes = new byte[values.Length * 4];
            for (int n = 0; n < values.Length; n++) BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(n * 4, 4), values[n]);
            return bytes;
        }

        // A CRW: its header, then the heap of the file: the sensor data, the JPEG from it, and the image properties' heap with
        // the image info (the rotation in it), the time stamp and the heap holding the make and the model
        public static byte[] Crw(byte[] jpeg, int rotation, DateTime taken) => Crw(jpeg, rotation, taken, null);

        // With the camera settings too, 16-bit numbers as in Canon's maker note
        public static byte[] Crw(byte[] jpeg, int rotation, DateTime taken, ushort[]? cameraSettings)
        {
            var header = new byte[26];
            header[0] = (byte)'I';
            header[1] = (byte)'I';
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(2, 4), 26);
            Encoding.ASCII.GetBytes("HEAPCCDR").CopyTo(header, 6);

            var imageInfo = new byte[28];
            BinaryPrimitives.WriteUInt32LittleEndian(imageInfo.AsSpan(0, 4), 3072);
            BinaryPrimitives.WriteUInt32LittleEndian(imageInfo.AsSpan(4, 4), 2048);
            BinaryPrimitives.WriteInt32LittleEndian(imageInfo.AsSpan(12, 4), rotation);
            var timeStamp = new byte[12];
            BinaryPrimitives.WriteUInt32LittleEndian(timeStamp.AsSpan(0, 4), (uint)new DateTimeOffset(taken, TimeSpan.Zero).ToUnixTimeSeconds());

            var makeModel = Heap((0x080A, Encoding.ASCII.GetBytes(Make + "\0" + Model + "\0")));
            var settings = cameraSettings == null ? Array.Empty<(ushort, byte[])>() : [(0x102D, cameraSettings.SelectMany(value => new[] { (byte)value, (byte)(value >> 8) }).ToArray())];
            var properties = Heap([(0x1810, imageInfo), (0x180E, timeStamp), (0x2807, makeModel), .. settings]);
            var root = Heap((0x2005, Enumerable.Repeat((byte)0x77, 6000).ToArray()), (0x2007, jpeg), (0x300A, properties));
            return header.Concat(root).ToArray();
        }

        // A heap: its entries' data one after the other, then its table (the number of entries, and each one's tag, length and
        // place from the heap's start), whose place the last 4 bytes give
        private static byte[] Heap(params (ushort Tag, byte[] Data)[] entries)
        {
            var data = entries.SelectMany(entry => entry.Data).ToArray();
            var table = new byte[2 + entries.Length * 10 + 4];
            BinaryPrimitives.WriteUInt16LittleEndian(table.AsSpan(0, 2), (ushort)entries.Length);
            int offset = 0;
            for (int n = 0; n < entries.Length; n++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(table.AsSpan(2 + n * 10, 2), entries[n].Tag);
                BinaryPrimitives.WriteUInt32LittleEndian(table.AsSpan(4 + n * 10, 4), (uint)entries[n].Data.Length);
                BinaryPrimitives.WriteUInt32LittleEndian(table.AsSpan(8 + n * 10, 4), (uint)offset);
                offset += entries[n].Data.Length;
            }
            BinaryPrimitives.WriteUInt32LittleEndian(table.AsSpan(table.Length - 4, 4), (uint)data.Length);
            return data.Concat(table).ToArray();
        }
    }

    // A TIFF for the tests, in either byte order. Its directories come one after the other after the header, each followed by its
    // values longer than 4 bytes, then the blocks of data (the images). An entry's value is numbers of its type (ushort[],
    // uint[], (uint, uint)[] for rationals), a text, bytes as they are, or the place or the length of a directory or a block,
    // filled in once the layout is known.
    internal sealed class TestTiff
    {
        public sealed record Place(string Name);

        public sealed record Places(params string[] Names);

        public sealed record LengthOf(string Name);

        private readonly bool littleEndian;
        private readonly List<(string Name, (ushort Tag, ushort Type, object Value)[] Entries, string? Next)> directories = new();
        private readonly List<(string Name, byte[] Bytes)> blocks = new();

        public TestTiff(bool littleEndian)
        {
            this.littleEndian = littleEndian;
        }

        public TestTiff Directory(string name, string? next, params (ushort Tag, ushort Type, object Value)[] entries)
        {
            directories.Add((name, entries.OrderBy(entry => entry.Tag).ToArray(), next));
            return this;
        }

        public TestTiff Block(string name, byte[] bytes)
        {
            blocks.Add((name, bytes));
            return this;
        }

        public byte[] ToArray()
        {
            // The layout first, as the values that are places have the same length whatever they point to
            var places = new Dictionary<string, long>();
            var lengths = blocks.ToDictionary(block => block.Name, block => block.Bytes.Length);
            long position = 8;
            foreach (var (name, entries, _) in directories)
            {
                places[name] = position;
                position += 2 + entries.Length * 12 + 4;
                foreach (var entry in entries)
                {
                    int length = Encode(entry.Value, places, lengths, false).Length;
                    if (length > 4) position += length + length % 2;
                }
            }
            foreach (var (name, bytes) in blocks)
            {
                places[name] = position;
                position += bytes.Length + bytes.Length % 2;
            }

            using var output = new MemoryStream();
            output.Write(littleEndian ? "II"u8 : "MM"u8);
            output.Write(U16(42));
            output.Write(U32(8));
            foreach (var (name, entries, next) in directories)
            {
                long valuePosition = places[name] + 2 + entries.Length * 12 + 4;
                using var values = new MemoryStream();
                output.Write(U16((ushort)entries.Length));
                foreach (var (tag, type, value) in entries)
                {
                    var bytes = Encode(value, places, lengths, true);
                    output.Write(U16(tag));
                    output.Write(U16(type));
                    output.Write(U32((uint)(bytes.Length / TiffEntry.TypeLength(type))));
                    if (bytes.Length <= 4)
                        output.Write(bytes.Concat(new byte[4 - bytes.Length]).ToArray());
                    else
                    {
                        output.Write(U32((uint)(valuePosition + values.Length)));
                        values.Write(bytes);
                        if (bytes.Length % 2 == 1) values.WriteByte(0);
                    }
                }
                output.Write(U32(next == null ? 0 : (uint)places[next]));
                values.WriteTo(output);
            }
            foreach (var (_, bytes) in blocks)
            {
                output.Write(bytes);
                if (bytes.Length % 2 == 1) output.WriteByte(0);
            }
            return output.ToArray();
        }

        // A value's bytes in the TIFF's byte order; a place not laid out yet is 0
        private byte[] Encode(object value, Dictionary<string, long> places, Dictionary<string, int> lengths, bool final)
        {
            return value switch
            {
                string text => Encoding.ASCII.GetBytes(text + "\0"),
                byte[] bytes => bytes,
                ushort[] numbers => numbers.SelectMany(U16).ToArray(),
                uint[] numbers => numbers.SelectMany(U32).ToArray(),
                (uint, uint)[] rationals => rationals.SelectMany(rational => U32(rational.Item1).Concat(U32(rational.Item2))).ToArray(),
                Place place => U32(final ? (uint)places[place.Name] : 0),
                Places list => list.Names.SelectMany(name => U32(final ? (uint)places[name] : 0)).ToArray(),
                LengthOf length => U32((uint)lengths[length.Name]),
                _ => throw new ArgumentException($"A value of {value.GetType().Name} can't be written.")
            };
        }

        private byte[] U16(ushort number)
        {
            var bytes = new byte[2];
            if (littleEndian) BinaryPrimitives.WriteUInt16LittleEndian(bytes, number);
            else BinaryPrimitives.WriteUInt16BigEndian(bytes, number);
            return bytes;
        }

        private byte[] U32(uint number)
        {
            var bytes = new byte[4];
            if (littleEndian) BinaryPrimitives.WriteUInt32LittleEndian(bytes, number);
            else BinaryPrimitives.WriteUInt32BigEndian(bytes, number);
            return bytes;
        }
    }
}
