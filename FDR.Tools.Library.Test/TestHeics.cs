using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FDR.Tools.Library.Test
{
    // Makes HEICs as a phone's: the picture and the small one beside it in HEVC. No encoder is needed, as each block of 16 x 16
    // pixels has one color and is a slice of its own, so nothing in it depends on the others.
    internal static class TestHeics
    {
        // One of the coded colors on its left and another one on its right. The height can be divided by 16, the width by 32.
        public sealed record Picture(int Width, int Height, byte[] Left, byte[] Right);

        // The coded bytes of a block (CABAC at QP 28, no prediction from other blocks) in the colors 200, 20, 20 and so on
        public static readonly byte[] Red = [0x1B, 0xA3, 0xFC, 0x69, 0xBF, 0xAF, 0xF2, 0x14, 0x13, 0x60];
        public static readonly byte[] Blue = [0x1B, 0xA3, 0xFD, 0xE3, 0x5A, 0x0A, 0xDA, 0x7D, 0x65, 0x80];
        public static readonly byte[] Green = [0x1B, 0x95, 0x8B, 0xF1, 0xF1, 0x3E, 0x93, 0xBC];

        private const int BlockSide = 16;

        private const int Vps = 32;
        private const int Sps = 33;
        private const int Pps = 34;
        private const int Slice = 20;

        // turns: how many times a viewer turns them left by a quarter
        public static byte[] Heic(Picture main, Picture? small, byte turns, byte[] colorProfile)
        {
            var pictures = small == null ? new[] { main } : [main, small];
            var contents = pictures.Select(SlicesOf).ToList();
            var type = TestRaws.Box("ftyp", "heic"u8.ToArray(), new byte[4], "mif1heic"u8.ToArray());
            // The offsets don't change its length
            var start = type.Length + Meta(pictures, contents, 0, turns, colorProfile).Length + 8;
            return [.. type, .. Meta(pictures, contents, start, turns, colorProfile), .. TestRaws.Box("mdat", contents.ToArray())];
        }

        private static byte[] Meta(Picture[] pictures, List<byte[]> contents, int start, byte turns, byte[] colorProfile)
        {
            var ids = Enumerable.Range(1, pictures.Length).ToList();
            var properties = pictures.SelectMany(picture => new[] { TestRaws.Box("hvcC", ConfigurationOf(picture)), FullBox("ispe", 0, Four(picture.Width), Four(picture.Height)) });
            var shared = pictures.Length * 2;
            var parts = new List<byte[]>()
            {
                FullBox("hdlr", 0, new byte[4], "pict"u8.ToArray(), new byte[13]),
                FullBox("pitm", 0, Two(1)),
                FullBox("iinf", 0, [Two(ids.Count), .. ids.Select(id => FullBox("infe", 2, Two(id), Two(0), "hvc1\0"u8.ToArray()))]),
                TestRaws.Box("iprp", TestRaws.Box("ipco", [.. properties, TestRaws.Box("irot", [turns]), TestRaws.Box("colr", "prof"u8.ToArray(), colorProfile)]),
                    FullBox("ipma", 0, [Four(ids.Count), .. ids.Select(id => (byte[])[.. Two(id), 4, (byte)(id * 2 - 1), (byte)(id * 2), (byte)(shared + 1), (byte)(shared + 2)])])),
                FullBox("iloc", 0, [[0x44, 0], Two(ids.Count), .. ids.Select(id => (byte[])[.. Two(id), .. Two(0), .. Two(1), .. Four(start + contents.Take(id - 1).Sum(content => content.Length)), .. Four(contents[id - 1].Length)])])
            };
            if (pictures.Length > 1) parts.Add(FullBox("iref", 0, TestRaws.Box("thmb", Two(2), Two(1), Two(1))));
            return FullBox("meta", 0, parts.ToArray());
        }

        private static byte[] FullBox(string type, byte version, params byte[][] contents) => TestRaws.Box(type, [[version, 0, 0, 0], .. contents]);

        private static byte[] Two(int number)
        {
            var bytes = new byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(bytes, (ushort)number);
            return bytes;
        }

        private static byte[] Four(int number)
        {
            var bytes = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(bytes, number);
            return bytes;
        }

        // hvcC: Main Still Picture, 4:2:0, 8 bits
        private static byte[] ConfigurationOf(Picture picture)
        {
            var units = new[] { (Type: Vps, Bytes: VideoParameters()), (Type: Sps, Bytes: SequenceParameters(picture)), (Type: Pps, Bytes: PictureParameters()) };
            return [1, 3, 0x70, 0, 0, 0, 0x90, 0, 0, 0, 0, 0, 93, 0xF0, 0, 0xFC, 0xFD, 0xF8, 0xF8, 0, 0, 0x0F, (byte)units.Length,
                .. units.SelectMany(unit => (byte[])[(byte)(0x80 | unit.Type), .. Two(1), .. Two(unit.Bytes.Length), .. unit.Bytes])];
        }

        private static byte[] VideoParameters()
        {
            var bits = new Bits();
            bits.Write(0, 4).Write(0b11, 2).Write(0, 6).Write(0, 3).Write(1, 1).Write(0xFFFF, 16);
            WriteProfile(bits);
            bits.Write(1, 1).WriteCode(0).WriteCode(0).WriteCode(0).Write(0, 6).WriteCode(0).Write(0, 2);
            return UnitOf(Vps, bits.End());
        }

        private static byte[] SequenceParameters(Picture picture)
        {
            var bits = new Bits();
            bits.Write(0, 4).Write(0, 3).Write(1, 1);
            WriteProfile(bits);
            bits.WriteCode(0).WriteCode(1).WriteCode(picture.Width).WriteCode(picture.Height).Write(0, 1).WriteCode(0).WriteCode(0).WriteCode(0);
            bits.Write(1, 1).WriteCode(0).WriteCode(0).WriteCode(0);
            // Blocks of 16 pixels, transforms of 4 to 16
            bits.WriteCode(1).WriteCode(0).WriteCode(0).WriteCode(2).WriteCode(0).WriteCode(0).Write(0, 4);
            bits.WriteCode(0).Write(0, 3);
            // The colors: full range, BT.601's matrix
            bits.Write(1, 1).Write(0, 2).Write(1, 1).Write(5, 3).Write(1, 1).Write(1, 1).Write(1, 8).Write(13, 8).Write(6, 8).Write(0, 7);
            return UnitOf(Sps, bits.Write(0, 1).End());
        }

        // A QP of 28, and no deblocking filter
        private static byte[] PictureParameters()
        {
            var bits = new Bits().WriteCode(0).WriteCode(0).Write(0, 7).WriteCode(0).WriteCode(0).WriteCode(3).Write(0, 3).WriteCode(0).WriteCode(0).Write(0, 7);
            return UnitOf(Pps, bits.Write(1, 1).Write(0, 1).Write(1, 1).Write(0, 2).WriteCode(0).Write(0, 2).End());
        }

        private static void WriteProfile(Bits bits) => bits.Write(3, 8).Write(0x7000, 16).Write(0, 16).Write(0x9000, 16).Write(0, 16).Write(0, 16).Write(93, 8);

        // Each with its length before it
        private static byte[] SlicesOf(Picture picture)
        {
            var (across, down) = (picture.Width / BlockSide, picture.Height / BlockSide);
            var addressBits = (int)Math.Ceiling(Math.Log2(across * down));
            using var slices = new MemoryStream();
            for (var block = 0; block < across * down; block++)
            {
                var bits = new Bits().Write(block == 0 ? 1 : 0, 1).Write(0, 1).WriteCode(0);
                if (block > 0) bits.Write(block, addressBits);
                var unit = UnitOf(Slice, [.. bits.WriteCode(2).WriteCode(0).End(), .. block % across < across / 2 ? picture.Left : picture.Right]);
                slices.Write(Four(unit.Length));
                slices.Write(unit);
            }
            return slices.ToArray();
        }

        // Two zeros aren't followed by a byte up to 3, as that would be a mark: a 3 is put between them
        private static byte[] UnitOf(int type, IEnumerable<byte> content)
        {
            var unit = new List<byte>() { (byte)(type << 1), 1 };
            var zeros = 0;
            foreach (var one in content)
            {
                if (zeros == 2 && one <= 3)
                {
                    unit.Add(3);
                    zeros = 0;
                }
                unit.Add(one);
                zeros = one == 0 ? zeros + 1 : 0;
            }
            return unit.ToArray();
        }

        private sealed class Bits
        {
            private readonly List<bool> bits = [];

            public Bits Write(int value, int count)
            {
                for (var bit = count - 1; bit >= 0; bit--) bits.Add((value >> bit & 1) != 0);
                return this;
            }

            // An Exp-Golomb code
            public Bits WriteCode(int value)
            {
                var length = (int)Math.Log2(value + 1);
                return Write(0, length).Write(value + 1, length + 1);
            }

            // A one, and zeros up to a whole byte
            public byte[] End()
            {
                Write(1, 1);
                while (bits.Count % 8 != 0) bits.Add(false);
                return bits.Chunk(8).Select(eight => (byte)eight.Aggregate(0, (value, bit) => value << 1 | (bit ? 1 : 0))).ToArray();
            }
        }
    }
}
