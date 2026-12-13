using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace FDR.Tools.Library.Test
{
    // Photoshop files for the tests, small but of the structure Adobe's format describes: the header, the color data, the image
    // resources with a JPEG thumbnail, the layers, and the merged image. A PSB has longer lengths in places; a file of 16 bits
    // holds its layers in a block of extra information (Lr16), as Photoshop writes it.
    public static class TestPhotoshop
    {
        public enum ImageCompression
        {
            Raw = 0,
            Rle = 1,
            Zip = 2,
        }

        public const int Width = 6;
        public const int Height = 4;
        public const int Channels = 3;
        public const int LayerCount = 2;
        public const int HeaderLength = 26;

        // thumbnail is the thumbnail resource's data: by default its header of 28 bytes and a JPEG image
        public static byte[] Psd(bool large = false, int depth = 8, ImageCompression compression = ImageCompression.Rle, bool layered = true, byte[]? thumbnail = null)
        {
            var header = new Writer().Ascii("8BPS").U16(large ? 2 : 1).Bytes(new byte[6]).U16(Channels).U32(Height).U32(Width).U16(depth).U16(3);
            var colorData = new Writer().U32(0);
            return header.Bytes(colorData.ToArray()).Bytes(Resources(thumbnail)).Bytes(LayersSection(large, depth, layered)).Bytes(MergedImage(large, depth, compression)).ToArray();
        }

        // A row's bytes, of 1, 8 or 16 bits per pixel
        public static int RowLength(int depth) => (Width * depth + 7) / 8;

        // Where the sections start: the image resources' length, the layers' length, and the merged image's compression
        public static long ResourcesStart => HeaderLength + 4;
        public static long LayersStart(byte[] psd) => ResourcesStart + 4 + BinaryPrimitives.ReadUInt32BigEndian(psd.AsSpan((int)ResourcesStart, 4));
        public static long MergedImageStart(byte[] psd, bool large)
        {
            var layersStart = (int)LayersStart(psd);
            var length = large ? (long)BinaryPrimitives.ReadUInt64BigEndian(psd.AsSpan(layersStart, 8)) : BinaryPrimitives.ReadUInt32BigEndian(psd.AsSpan(layersStart, 4));
            return layersStart + (large ? 8 : 4) + length;
        }

        // A resolution with a name, so the name's padding is used, a resource of an odd length, padded, and the thumbnail
        private static byte[] Resources(byte[]? thumbnail)
        {
            var jpeg = TestRaws.Jpeg(16, 12);
            thumbnail ??= new Writer().U32(1).U32(16).U32(12).U32(48).U32(48 * 12).U32(jpeg.Length).U16(24).U16(1).Bytes(jpeg).ToArray();
            var blocks = new Writer()
                .Ascii("8BIM").U16(0x03ED).U8(2).Ascii("ab").U8(0).U32(16).Bytes(new byte[16])
                .Ascii("8BIM").U16(0x0400).U16(0).U32(3).Bytes([1, 2, 3]).U8(0)
                .Ascii("8BIM").U16(0x040C).U16(0).U32(thumbnail.Length).Bytes(thumbnail);
            if (blocks.Count % 2 != 0) blocks.U8(0);
            return new Writer().U32(blocks.Count).Bytes(blocks.ToArray()).ToArray();
        }

        // Each layer has the whole image's size and channels, uncompressed, and a name padded to 4 bytes
        private static byte[] LayerInfo(bool large, int depth)
        {
            var records = new Writer();
            var data = new Writer();
            for (int layer = 0; layer < LayerCount; layer++)
            {
                records.U32(0).U32(0).U32(Height).U32(Width).U16(Channels);
                for (int channel = 0; channel < Channels; channel++)
                {
                    var channelData = new Writer().U16(0).Bytes(Enumerable.Repeat((byte)(layer * 16 + channel), Width * Height * depth / 8).ToArray()).ToArray();
                    records.U16(channel).Length(large, channelData.Length);
                    data.Bytes(channelData);
                }
                var name = new Writer().U8(7).Ascii($"Layer {layer + 1}");
                var extra = new Writer().U32(0).U32(0).Bytes(name.ToArray());
                records.Ascii("8BIM").Ascii("norm").U8(255).U8(0).U8(0).U8(0).U32(extra.Count).Bytes(extra.ToArray());
            }
            return new Writer().U16(LayerCount).Bytes(records.ToArray()).Bytes(data.ToArray()).ToArray();
        }

        // A flat file has none; 8 bits have the layers in their place, with a block of extra information after them (FMsk, as
        // the files of Photoshop have, whose length is of 8 bytes in a PSB); 16 bits
        // have an empty place, and the layers in a block of extra information (Lr16) padded to 4 bytes
        private static byte[] LayersSection(bool large, int depth, bool layered)
        {
            var content = new Writer();
            if (layered && depth == 8)
            {
                var info = LayerInfo(large, depth);
                content.Length(large, info.Length + info.Length % 2).Bytes(info);
                if (info.Length % 2 != 0) content.U8(0);
                content.U32(0).Ascii("8BIM").Ascii("FMsk").Length(large, 4).Bytes([1, 2, 3, 4]);
            }
            else if (layered)
            {
                var info = LayerInfo(large, depth).ToList();
                while (info.Count % 4 != 0) info.Add(0);
                content.Length(large, 0).U32(0).Ascii("8BIM").Ascii("Lr16").Length(large, info.Count).Bytes(info.ToArray());
            }
            return new Writer().Length(large, content.Count).Bytes(content.ToArray()).ToArray();
        }

        // Each row a literal run of RLE (PackBits), its length in a table of 2 bytes per row, or 4 in a PSB
        private static byte[] MergedImage(bool large, int depth, ImageCompression compression)
        {
            int rowLength = RowLength(depth);
            var rows = Enumerable.Range(0, Channels * Height).Select(row => Enumerable.Range(0, rowLength).Select(n => (byte)(row * 7 + n)).ToArray()).ToList();
            var image = new Writer().U16((int)compression);
            switch (compression)
            {
                case ImageCompression.Raw:
                    foreach (var row in rows) image.Bytes(row);
                    break;
                case ImageCompression.Rle:
                    foreach (var row in rows)
                        if (large) image.U32(row.Length + 1); else image.U16(row.Length + 1);
                    foreach (var row in rows) image.U8(row.Length - 1).Bytes(row);
                    break;
                default:
                    using (var stream = new MemoryStream())
                    {
                        using (var zip = new ZLibStream(stream, CompressionLevel.Optimal))
                            foreach (var row in rows) zip.Write(row);
                        image.Bytes(stream.ToArray());
                    }
                    break;
            }
            return image.ToArray();
        }

        // Writes the big-endian numbers of the format
        private sealed class Writer
        {
            private readonly List<byte> bytes = [];

            public int Count => bytes.Count;

            public Writer Ascii(string text)
            {
                bytes.AddRange(Encoding.ASCII.GetBytes(text));
                return this;
            }

            public Writer Bytes(byte[] value)
            {
                bytes.AddRange(value);
                return this;
            }

            public Writer U8(int value)
            {
                bytes.Add((byte)value);
                return this;
            }

            public Writer U16(int value)
            {
                var number = new byte[2];
                BinaryPrimitives.WriteUInt16BigEndian(number, (ushort)value);
                return Bytes(number);
            }

            public Writer U32(long value)
            {
                var number = new byte[4];
                BinaryPrimitives.WriteUInt32BigEndian(number, (uint)value);
                return Bytes(number);
            }

            // A length of 4 bytes, or of 8 where a PSB has the longer ones
            public Writer Length(bool large, long value)
            {
                if (!large) return U32(value);
                var number = new byte[8];
                BinaryPrimitives.WriteUInt64BigEndian(number, (ulong)value);
                return Bytes(number);
            }

            public byte[] ToArray() => bytes.ToArray();
        }
    }
}
