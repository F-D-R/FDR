using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FDR.Tools.Library
{
    // The Adobe RGB (1998) color space as an ICC profile of version 2, a display's, made of the color space's published
    // definition rather than copied from Adobe's file: its primaries (0.64, 0.33), (0.21, 0.71) and (0.15, 0.06) with its white,
    // D65, adapted to D50 as ICC wants them (Bradford), the white itself, and its gamma, 563/256. About half a kilobyte.
    internal static class AdobeRgbProfile
    {
        internal const string Description = "Compatible with Adobe RGB (1998)";

        internal static readonly byte[] Bytes = Make();

        private static byte[] Make()
        {
            var tags = new List<(string Signature, byte[] Data)>
            {
                ("desc", TextDescription(Description)),
                ("cprt", Text("No copyright, use freely")),
                ("wtpt", Xyz(0.95045, 1.0, 1.08905)),
                ("rXYZ", Xyz(0.60974, 0.31111, 0.01947)),
                ("gXYZ", Xyz(0.20528, 0.62567, 0.06087)),
                ("bXYZ", Xyz(0.14919, 0.06322, 0.74457)),
                ("rTRC", Gamma(563)),
                ("gTRC", Gamma(563)),
                ("bTRC", Gamma(563))
            };

            // The header (128 bytes), the tag table, then the tags, each on a 4-byte boundary; all numbers big-endian
            int tagsStart = 128 + 4 + 12 * tags.Count;
            using var body = new MemoryStream();
            var table = new List<(string Signature, int Offset, int Length)>();
            foreach (var (signature, data) in tags)
            {
                table.Add((signature, tagsStart + (int)body.Length, data.Length));
                body.Write(data);
                while (body.Length % 4 != 0) body.WriteByte(0);
            }

            var profile = new byte[tagsStart + body.Length];
            BinaryPrimitives.WriteInt32BigEndian(profile.AsSpan(0), profile.Length);
            BinaryPrimitives.WriteInt32BigEndian(profile.AsSpan(8), 0x02100000);
            Encoding.ASCII.GetBytes("mntrRGB XYZ ").CopyTo(profile, 12);
            BinaryPrimitives.WriteUInt16BigEndian(profile.AsSpan(24), 2026);
            BinaryPrimitives.WriteUInt16BigEndian(profile.AsSpan(26), 12);
            BinaryPrimitives.WriteUInt16BigEndian(profile.AsSpan(28), 13);
            Encoding.ASCII.GetBytes("acsp").CopyTo(profile, 36);
            Xyz(0.9642, 1.0, 0.8249).AsSpan(8).CopyTo(profile.AsSpan(68));
            BinaryPrimitives.WriteInt32BigEndian(profile.AsSpan(128), tags.Count);
            for (int i = 0; i < table.Count; i++)
            {
                Encoding.ASCII.GetBytes(table[i].Signature).CopyTo(profile, 132 + 12 * i);
                BinaryPrimitives.WriteInt32BigEndian(profile.AsSpan(136 + 12 * i), table[i].Offset);
                BinaryPrimitives.WriteInt32BigEndian(profile.AsSpan(140 + 12 * i), table[i].Length);
            }
            body.ToArray().CopyTo(profile, tagsStart);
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

        // A curve of one gamma, in 256ths
        private static byte[] Gamma(ushort gamma)
        {
            var data = new byte[14];
            Encoding.ASCII.GetBytes("curv").CopyTo(data, 0);
            BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(8), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(12), gamma);
            return data;
        }

        // Version 2's description: the text in ASCII, then no Unicode and no ScriptCode text (their fields empty)
        private static byte[] TextDescription(string text)
        {
            var ascii = Encoding.ASCII.GetBytes(text + "\0");
            var data = new byte[12 + ascii.Length + 4 + 4 + 2 + 1 + 67];
            Encoding.ASCII.GetBytes("desc").CopyTo(data, 0);
            BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(8), ascii.Length);
            ascii.CopyTo(data, 12);
            return data;
        }

        private static byte[] Text(string text)
        {
            var ascii = Encoding.ASCII.GetBytes(text + "\0");
            var data = new byte[8 + ascii.Length];
            Encoding.ASCII.GetBytes("text").CopyTo(data, 0);
            ascii.CopyTo(data, 8);
            return data;
        }
    }
}
