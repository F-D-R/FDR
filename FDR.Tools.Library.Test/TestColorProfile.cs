using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FDR.Tools.Library.Test
{
    // A color (ICC) profile made for the tests, as the samples have none and a system profile isn't there on every platform: a
    // v2 RGB display profile like sRGB, but with its red and green primaries swapped, so a pixel it calls red is green in sRGB.
    // Converted to sRGB, a red pixel turns green, which no rounding can hide.
    public static class TestColorProfile
    {
        public static byte[] SwappedRedAndGreen()
        {
            var tags = new List<(string Signature, byte[] Data)>
            {
                ("desc", Description("Swapped red and green")),
                ("wtpt", Xyz(0.9642, 1.0, 0.8249)),
                ("rXYZ", Xyz(0.3851, 0.7169, 0.0971)),   // sRGB's green
                ("gXYZ", Xyz(0.4361, 0.2225, 0.0139)),   // sRGB's red
                ("bXYZ", Xyz(0.1431, 0.0606, 0.7141)),
                ("rTRC", Gamma(2.2)),
                ("gTRC", Gamma(2.2)),
                ("bTRC", Gamma(2.2))
            };

            // The header (128 bytes), the tag table, then the tags, each on a 4-byte boundary; all numbers big-endian
            var offset = 128 + 4 + 12 * tags.Count;
            var table = new List<(string Signature, int Offset, int Size)>();
            var body = new MemoryStream();
            foreach (var (signature, data) in tags)
            {
                table.Add((signature, offset + (int)body.Length, data.Length));
                body.Write(data);
                while (body.Length % 4 != 0) body.WriteByte(0);
            }

            var size = offset + (int)body.Length;
            var profile = new byte[size];
            BinaryPrimitives.WriteInt32BigEndian(profile.AsSpan(0), size);
            BinaryPrimitives.WriteInt32BigEndian(profile.AsSpan(8), 0x02100000);         // version 2.1
            Encoding.ASCII.GetBytes("mntrRGB XYZ ").CopyTo(profile, 12);                    // a display's, RGB, to XYZ
            BinaryPrimitives.WriteUInt16BigEndian(profile.AsSpan(24), 2026);
            BinaryPrimitives.WriteUInt16BigEndian(profile.AsSpan(26), 1);
            BinaryPrimitives.WriteUInt16BigEndian(profile.AsSpan(28), 1);
            Encoding.ASCII.GetBytes("acsp").CopyTo(profile, 36);
            Xyz(0.9642, 1.0, 0.8249).AsSpan(8).CopyTo(profile.AsSpan(68));                // the D50 illuminant
            BinaryPrimitives.WriteInt32BigEndian(profile.AsSpan(128), tags.Count);
            for (int i = 0; i < table.Count; i++)
            {
                Encoding.ASCII.GetBytes(table[i].Signature).CopyTo(profile, 132 + 12 * i);
                BinaryPrimitives.WriteInt32BigEndian(profile.AsSpan(136 + 12 * i), table[i].Offset);
                BinaryPrimitives.WriteInt32BigEndian(profile.AsSpan(140 + 12 * i), table[i].Size);
            }
            body.ToArray().CopyTo(profile, offset);
            return profile;
        }

        private static byte[] Xyz(double x, double y, double z)
        {
            var data = new byte[20];
            Encoding.ASCII.GetBytes("XYZ ").CopyTo(data, 0);
            BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(8), (int)Math.Round(x * 65536));
            BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(12), (int)Math.Round(y * 65536));
            BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(16), (int)Math.Round(z * 65536));
            return data;
        }

        private static byte[] Gamma(double gamma)
        {
            var data = new byte[14];
            Encoding.ASCII.GetBytes("curv").CopyTo(data, 0);
            BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(8), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(12), (ushort)Math.Round(gamma * 256));
            return data;
        }

        private static byte[] Description(string text)
        {
            var ascii = Encoding.ASCII.GetBytes(text + "\0");
            var data = new byte[12 + ascii.Length + 4 + 4 + 2 + 1 + 67];
            Encoding.ASCII.GetBytes("desc").CopyTo(data, 0);
            BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(8), ascii.Length);
            ascii.CopyTo(data, 12);
            return data;
        }
    }
}
