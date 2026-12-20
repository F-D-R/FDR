using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace FDR.Tools.Library
{
    // A TIFF directory entry, its value in little-endian order (as ExifBlock writes it) whatever order the file it came from has
    internal sealed record TiffEntry(ushort Tag, ushort Type, uint Count, byte[] Value)
    {
        internal const ushort ByteType = 1;
        internal const ushort AsciiType = 2;
        internal const ushort ShortType = 3;
        internal const ushort LongType = 4;
        internal const ushort UndefinedType = 7;
        internal const ushort DirectoryType = 13;

        // The length of one value of a type, or 0 for a type TIFF doesn't have
        internal static int TypeLength(ushort type)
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

        // The value's numbers, for the integer types (e.g. offsets and lengths); none for the others
        public long[] Numbers()
        {
            return Type switch
            {
                ByteType => Value.Select(b => (long)b).ToArray(),
                ShortType => Enumerable.Range(0, (int)Count).Select(n => (long)BinaryPrimitives.ReadUInt16LittleEndian(Value.AsSpan(n * 2, 2))).ToArray(),
                LongType or DirectoryType => Enumerable.Range(0, (int)Count).Select(n => (long)BinaryPrimitives.ReadUInt32LittleEndian(Value.AsSpan(n * 4, 4))).ToArray(),
                _ => []
            };
        }

        // The value's fractions, for the rational types (e.g. the exposure time), NaN for one of denominator 0; none for the others
        public double[] Rationals()
        {
            return Type switch
            {
                5 => Enumerable.Range(0, (int)Count).Select(n => Fraction(BinaryPrimitives.ReadUInt32LittleEndian(Value.AsSpan(n * 8, 4)), BinaryPrimitives.ReadUInt32LittleEndian(Value.AsSpan(n * 8 + 4, 4)))).ToArray(),
                10 => Enumerable.Range(0, (int)Count).Select(n => Fraction(BinaryPrimitives.ReadInt32LittleEndian(Value.AsSpan(n * 8, 4)), BinaryPrimitives.ReadInt32LittleEndian(Value.AsSpan(n * 8 + 4, 4)))).ToArray(),
                _ => []
            };

            static double Fraction(double numerator, double denominator) => denominator == 0 ? double.NaN : numerator / denominator;
        }

        // The value's text, for a text entry (e.g. the camera's make and model); null for the others
        public string? Text()
        {
            return Type == AsciiType ? Encoding.ASCII.GetString(Value).TrimEnd('\0', ' ') : null;
        }

        public static TiffEntry Ascii(ushort tag, string text)
        {
            var value = Encoding.ASCII.GetBytes(text + "\0");
            return new TiffEntry(tag, AsciiType, (uint)value.Length, value);
        }

        public static TiffEntry Short(ushort tag, ushort number)
        {
            var value = new byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(value, number);
            return new TiffEntry(tag, ShortType, 1, value);
        }

        public static TiffEntry Long(ushort tag, uint number)
        {
            var value = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(value, number);
            return new TiffEntry(tag, LongType, 1, value);
        }

        public static TiffEntry Undefined(ushort tag, byte[] value)
        {
            return new TiffEntry(tag, UndefinedType, (uint)value.Length, value);
        }

        // Reads the entries of the directory at the offset (from the TIFF's start) in a file, and the offset of the next
        // directory (0 if none). Only the values of the tags wanted are read, and a value longer than MaxValueLength is left out,
        // as it couldn't go into a JPG's EXIF anyway (it's always one of a camera maker's own, e.g. a maker note). An entry whose
        // value lies outside the file is an InvalidDataException.
        public static List<TiffEntry> ReadDirectory(FileParts file, long tiffStart, long offset, bool littleEndian, Func<ushort, bool> wanted, out long next)
        {
            const int MaxEntries = 1000;
            const int MaxValueLength = 64 * 1024;
            long directory = tiffStart + offset;
            int count = U16(file.Read(directory, 2), littleEndian);
            if (count > MaxEntries) throw new InvalidDataException($"A directory has too many entries (at byte {directory}).");
            var entryBytes = file.Read(directory + 2, count * 12 + 4).ToArray();
            next = U32(entryBytes.AsSpan(count * 12), littleEndian);

            var entries = new List<TiffEntry>();
            for (int k = 0; k < count; k++)
            {
                var entry = entryBytes.AsSpan(k * 12, 12);
                ushort tag = U16(entry, littleEndian);
                ushort type = U16(entry[2..], littleEndian);
                uint valueCount = U32(entry[4..], littleEndian);
                int typeLength = TypeLength(type);
                if (typeLength == 0 || !wanted(tag)) continue;
                long valueLength = (long)valueCount * typeLength;
                if (valueLength > MaxValueLength) continue;
                var value = valueLength <= 4
                    ? entry.Slice(8, (int)valueLength).ToArray()
                    : file.Read(tiffStart + U32(entry[8..], littleEndian), (int)valueLength).ToArray();
                if (!littleEndian) Reverse(value, type);
                entries.Add(new TiffEntry(tag, type, valueCount, value));
            }
            return entries;
        }

        // Turns a big-endian value into a little-endian one: each number reversed, two of them in a rational. The bytes of a
        // text or an undefined value stay as they are.
        private static void Reverse(byte[] value, ushort type)
        {
            int length = type switch
            {
                3 or 8 => 2,
                4 or 9 or 11 or 13 or 5 or 10 => 4,
                12 => 8,
                _ => 1
            };
            if (length == 1) return;
            for (int at = 0; at + length <= value.Length; at += length)
                Array.Reverse(value, at, length);
        }

        internal static ushort U16(ReadOnlySpan<byte> bytes, bool littleEndian)
        {
            return littleEndian ? BinaryPrimitives.ReadUInt16LittleEndian(bytes) : BinaryPrimitives.ReadUInt16BigEndian(bytes);
        }

        internal static uint U32(ReadOnlySpan<byte> bytes, bool littleEndian)
        {
            return littleEndian ? BinaryPrimitives.ReadUInt32LittleEndian(bytes) : BinaryPrimitives.ReadUInt32BigEndian(bytes);
        }
    }

    // Where a TIFF directory is in a file: the TIFF's start, which its offsets count from, the directory's offset and the byte order
    internal sealed record TiffDirectory(long TiffStart, long Offset, bool LittleEndian)
    {
        // Reads the entries of the tags wanted, as TiffEntry.ReadDirectory does
        public List<TiffEntry> Read(FileParts file, Func<ushort, bool> wanted)
        {
            ArgumentNullException.ThrowIfNull(file);
            ArgumentNullException.ThrowIfNull(wanted);
            return TiffEntry.ReadDirectory(file, TiffStart, Offset, LittleEndian, wanted, out _);
        }

        // The directory of a TIFF that starts at the offset, or null if it doesn't start like one
        public static TiffDirectory? At(FileParts file, long tiffStart)
        {
            ArgumentNullException.ThrowIfNull(file);
            if (tiffStart + 8 > file.Length) return null;
            var header = file.Read(tiffStart, 8);
            bool? littleEndian = header[0] == (byte)'I' && header[1] == (byte)'I' ? true : header[0] == (byte)'M' && header[1] == (byte)'M' ? false : null;
            if (littleEndian is not bool order || TiffEntry.U16(header[2..], order) != 42) return null;
            return new TiffDirectory(tiffStart, TiffEntry.U32(header[4..], order), order);
        }
    }

    // The metadata of a RAW, as the TIFF directories of EXIF hold it: the image's (IFD0), the Exif directory, the GPS directory
    // and the interoperability directory. A directory the RAW doesn't have is empty.
    internal sealed class RawMetadata
    {
        public List<TiffEntry> ImageEntries { get; } = new();
        public List<TiffEntry> ExifEntries { get; } = new();
        public List<TiffEntry> GpsEntries { get; } = new();
        public List<TiffEntry> InteroperabilityEntries { get; } = new();
    }

    // The EXIF of a JPG made from a RAW's embedded JPEG (which has none): the RAW's metadata in an APP1 segment right after the
    // start marker, as EXIF wants it. The image directory gets only the entries that describe the photo (camera, date,
    // orientation, author, resolution), not those of the RAW's own images (sizes, compression, strips). The Exif directory gets all
    // of the RAW's but the maker note, whose offsets would point into nothing, and the color filter pattern of the sensor; the
    // pixel sizes are the JPEG's. The GPS and the interoperability directories are taken whole.
    // A JPEG in Adobe RGB is marked as a camera marks its own Adobe RGB JPGs, uncalibrated with the interoperability index R03
    // (a RAW says R98, or has no such directory), and gets the Adobe RGB profile in an APP2 segment after the EXIF: viewers that
    // know only one of the two marks, browsers and ImageSharp only the profile, show it as sRGB otherwise, too dull.
    internal static class ExifBlock
    {
        internal const ushort ImageDescriptionTag = 0x010E;
        internal const ushort MakeTag = 0x010F;
        internal const ushort ModelTag = 0x0110;
        internal const ushort OrientationTag = 0x0112;
        internal const ushort XResolutionTag = 0x011A;
        internal const ushort YResolutionTag = 0x011B;
        internal const ushort ResolutionUnitTag = 0x0128;
        internal const ushort SoftwareTag = 0x0131;
        internal const ushort DateTimeTag = 0x0132;
        internal const ushort ArtistTag = 0x013B;
        internal const ushort CopyrightTag = 0x8298;
        internal const ushort ExifDirectoryTag = 0x8769;
        internal const ushort GpsDirectoryTag = 0x8825;
        internal const ushort ExifVersionTag = 0x9000;
        internal const ushort DateTimeOriginalTag = 0x9003;
        internal const ushort DateTimeDigitizedTag = 0x9004;
        internal const ushort MakerNoteTag = 0x927C;
        internal const ushort PixelXDimensionTag = 0xA002;
        internal const ushort PixelYDimensionTag = 0xA003;
        internal const ushort InteroperabilityDirectoryTag = 0xA005;
        internal const ushort ColorSpaceTag = 0xA001;
        internal const ushort CfaPatternTag = 0xA302;
        internal const ushort InteroperabilityIndexTag = 0x0001;
        internal const ushort InteroperabilityVersionTag = 0x0002;

        // The color spaces as the Exif directory says them: Adobe RGB is uncalibrated (DCF), or 2 for a few cameras
        private const ushort UncalibratedColorSpace = 0xFFFF;
        private const ushort AdobeRgbColorSpace = 2;

        // Adobe RGB as a DNG says its preview's color space (PreviewColorSpace)
        internal const ushort AdobeRgbPreviewColorSpace = 3;

        // The most an APP1 segment holds after its "Exif\0\0": its length counts itself (2 bytes) and is 2 bytes long
        private const int MaxTiffLength = 0xFFFF - 2 - 6;

        private static readonly HashSet<ushort> ImageTags = [ImageDescriptionTag, MakeTag, ModelTag, OrientationTag, XResolutionTag, YResolutionTag, ResolutionUnitTag, SoftwareTag, DateTimeTag, ArtistTag, CopyrightTag];

        // Whether a RAW's image directory entry goes into the JPG
        public static bool IsImageTag(ushort tag) => ImageTags.Contains(tag);

        // Whether a RAW's Exif directory entry goes into the JPG (the pixel sizes are replaced, the directory pointer is made anew)
        public static bool IsExifTag(ushort tag) => tag is not (MakerNoteTag or CfaPatternTag or PixelXDimensionTag or PixelYDimensionTag or InteroperabilityDirectoryTag);

        // Whether the JPEG is in Adobe RGB: as the image's own color space says, a DNG's preview's (made by the program that
        // wrote the DNG, which may differ from the camera's setting), or else as the Exif directory says the camera's setting
        public static bool IsAdobeRgb(RawMetadata metadata, ushort? imageColorSpace)
        {
            ArgumentNullException.ThrowIfNull(metadata);
            if (imageColorSpace is ushort own) return own == AdobeRgbPreviewColorSpace;
            return metadata.ExifEntries.FirstOrDefault(entry => entry.Tag == ColorSpaceTag)?.Numbers() is [UncalibratedColorSpace or AdobeRgbColorSpace];
        }

        // The JPEG with the metadata in its EXIF, in place of an EXIF it may have had, and in Adobe RGB marked so
        public static byte[] WithExif(byte[] jpeg, int width, int height, RawMetadata metadata, bool adobeRgb)
        {
            ArgumentNullException.ThrowIfNull(jpeg);
            ArgumentNullException.ThrowIfNull(metadata);
            var tiff = Tiff(width, height, metadata, adobeRgb);
            if (tiff.Length > MaxTiffLength) throw new InvalidDataException($"The EXIF data is too long for a JPG ({tiff.Length} bytes).");

            using var output = new MemoryStream(jpeg.Length + tiff.Length + 10);
            output.Write(jpeg, 0, 2);
            output.Write([0xFF, 0xE1]);
            output.Write([(byte)((tiff.Length + 8) >> 8), (byte)((tiff.Length + 8) & 0xFF)]);
            output.Write("Exif\0\0"u8);
            output.Write(tiff);
            if (adobeRgb)
            {
                // The profile in one segment: its name, the segment's number and the number of segments
                var profile = AdobeRgbProfile.Bytes;
                output.Write([0xFF, 0xE2]);
                output.Write([(byte)((profile.Length + 16) >> 8), (byte)((profile.Length + 16) & 0xFF)]);
                output.Write(IccProfileName);
                output.Write([1, 1]);
                output.Write(profile);
            }

            // The segments up to the image data, but an EXIF of its own, and a profile of its own if it gets this one
            int position = 2;
            while (position + 4 <= jpeg.Length && jpeg[position] == 0xFF && jpeg[position + 1] is not (0xDA or 0xD9))
            {
                int length = BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(position + 2, 2));
                if (length < 2 || position + 2 + length > jpeg.Length) break;
                bool exif = jpeg[position + 1] == 0xE1 && length >= 8 && jpeg.AsSpan(position + 4, 6).SequenceEqual("Exif\0\0"u8);
                bool profile = adobeRgb && jpeg[position + 1] == 0xE2 && length >= 14 && jpeg.AsSpan(position + 4, 12).SequenceEqual(IccProfileName);
                if (!exif && !profile) output.Write(jpeg, position, 2 + length);
                position += 2 + length;
            }
            output.Write(jpeg, position, jpeg.Length - position);
            return output.ToArray();
        }

        // How an APP2 segment with an ICC profile starts
        private static ReadOnlySpan<byte> IccProfileName => "ICC_PROFILE\0"u8;

        // The TIFF of the EXIF: little-endian, the image directory first, then the others it points to
        internal static byte[] Tiff(int width, int height, RawMetadata metadata, bool adobeRgb)
        {
            var exif = new TiffDirectory(metadata.ExifEntries.Where(entry => IsExifTag(entry.Tag) && entry.Type != TiffEntry.DirectoryType && !(adobeRgb && entry.Tag == ColorSpaceTag)));
            if (!exif.Entries.Any(entry => entry.Tag == ExifVersionTag)) exif.Entries.Add(TiffEntry.Undefined(ExifVersionTag, "0230"u8.ToArray()));
            exif.Entries.Add(TiffEntry.Long(PixelXDimensionTag, (uint)width));
            exif.Entries.Add(TiffEntry.Long(PixelYDimensionTag, (uint)height));
            var interoperability = metadata.InteroperabilityEntries.Where(entry => entry.Type != TiffEntry.DirectoryType && !(adobeRgb && entry.Tag == InteroperabilityIndexTag)).ToList();
            if (adobeRgb)
            {
                exif.Entries.Add(TiffEntry.Short(ColorSpaceTag, UncalibratedColorSpace));
                interoperability.Add(TiffEntry.Ascii(InteroperabilityIndexTag, "R03"));
                if (!interoperability.Any(entry => entry.Tag == InteroperabilityVersionTag)) interoperability.Add(TiffEntry.Undefined(InteroperabilityVersionTag, "0100"u8.ToArray()));
            }
            if (interoperability.Count > 0)
                exif.Children.Add(InteroperabilityDirectoryTag, new TiffDirectory(interoperability));

            var image = new TiffDirectory(metadata.ImageEntries.Where(entry => IsImageTag(entry.Tag)));
            image.Children.Add(ExifDirectoryTag, exif);
            if (metadata.GpsEntries.Count > 0)
                image.Children.Add(GpsDirectoryTag, new TiffDirectory(metadata.GpsEntries.Where(entry => entry.Type != TiffEntry.DirectoryType)));

            using var output = new MemoryStream();
            output.Write("II*\0"u8);
            output.Write([8, 0, 0, 0]);
            Write(image, output);
            return output.ToArray();
        }

        // Writes a directory at the end of the output: its entries in the order of their tags, the pointers to its children among
        // them, no next directory, then the values longer than 4 bytes, each on an even offset, then the children
        private static void Write(TiffDirectory directory, MemoryStream output)
        {
            var entries = directory.Entries.Concat(directory.Children.Keys.Select(tag => TiffEntry.Long(tag, 0)))
                .GroupBy(entry => entry.Tag).Select(group => group.First()).OrderBy(entry => entry.Tag).ToList();
            long start = output.Position;
            long valuePosition = start + 2 + entries.Count * 12 + 4;
            var pointers = new Dictionary<ushort, long>();

            var header = new byte[2 + entries.Count * 12 + 4];
            BinaryPrimitives.WriteUInt16LittleEndian(header, (ushort)entries.Count);
            using var values = new MemoryStream();
            for (int k = 0; k < entries.Count; k++)
            {
                var entry = entries[k];
                var bytes = header.AsSpan(2 + k * 12, 12);
                BinaryPrimitives.WriteUInt16LittleEndian(bytes, entry.Tag);
                BinaryPrimitives.WriteUInt16LittleEndian(bytes[2..], entry.Type);
                BinaryPrimitives.WriteUInt32LittleEndian(bytes[4..], entry.Count);
                if (directory.Children.ContainsKey(entry.Tag))
                    pointers[entry.Tag] = start + 2 + k * 12 + 8;
                else if (entry.Value.Length <= 4)
                    entry.Value.CopyTo(bytes[8..]);
                else
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(bytes[8..], (uint)(valuePosition + values.Position));
                    values.Write(entry.Value);
                    if (values.Length % 2 == 1) values.WriteByte(0);
                }
            }
            output.Write(header);
            values.WriteTo(output);

            foreach (var (tag, child) in directory.Children)
            {
                long childStart = output.Position;
                Write(child, output);
                long end = output.Position;
                var pointer = new byte[4];
                BinaryPrimitives.WriteUInt32LittleEndian(pointer, (uint)childStart);
                output.Position = pointers[tag];
                output.Write(pointer);
                output.Position = end;
            }
        }

        private sealed class TiffDirectory
        {
            public TiffDirectory(IEnumerable<TiffEntry> entries)
            {
                Entries = entries.ToList();
            }

            public List<TiffEntry> Entries { get; }

            public Dictionary<ushort, TiffDirectory> Children { get; } = new();
        }
    }
}
