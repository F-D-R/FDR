using System;
using System.Buffers.Binary;
using System.Linq;

namespace FDR.Tools.Library.Test
{
    // Canon's AF records for the tests, laid out as an EOS R5 Mark II writes them (see CanonMakerNote): the maker note with the
    // camera settings and the AF info, and the timed metadata with the camera info, whose tracking record says what was tracked
    internal static class TestCanonAutofocus
    {
        public const string R5MarkII = "Canon EOS R5m2";
        public const string R5 = "Canon EOS R5";
        public const int ImageWidth = 8192;
        public const int ImageHeight = 5464;
        public const ushort FlexibleZoneThree = 21;
        public const short Servo = 1;
        public const byte Animal = 7;
        public const byte Eye = 5;
        public const byte Face = 4;
        public const byte Nothing = 1;

        // An AF point: its place from the picture's centre, y upwards, its size, and whether it's in focus and selected
        public sealed record Point(short X, short Y, ushort Width, ushort Height, bool InFocus, bool Selected);

        // The AF info of a camera with the given number of AF points, the first ones given, of which the first valid ones count
        public static ushort[] AutofocusInfo(ushort areaMode, int points, int valid, params Point[] given) => AutofocusInfo(ImageWidth, ImageHeight, areaMode, points, valid, given);

        // The same for a picture of the size given, e.g. one as large as a test's JPEG, so that's the camera's own picture
        public static ushort[] AutofocusInfo(ushort imageWidth, ushort imageHeight, ushort areaMode, int points, int valid, params Point[] given)
        {
            int words = (points + 15) / 16;
            var values = new ushort[8 + 4 * points + 2 * words + 3];
            values[0] = (ushort)(values.Length * 2);
            values[1] = areaMode;
            values[2] = (ushort)points;
            values[3] = (ushort)valid;
            values[4] = values[6] = imageWidth;
            values[5] = values[7] = imageHeight;
            for (int point = 0; point < given.Length; point++)
            {
                values[8 + point] = given[point].Width;
                values[8 + points + point] = given[point].Height;
                values[8 + 2 * points + point] = unchecked((ushort)given[point].X);
                values[8 + 3 * points + point] = unchecked((ushort)given[point].Y);
                if (given[point].InFocus) values[8 + 4 * points + point / 16] |= (ushort)(1 << (point % 16));
                if (given[point].Selected) values[8 + 4 * points + words + point / 16] |= (ushort)(1 << (point % 16));
            }
            return values;
        }

        // The maker note: the camera settings, with the focus mode at index 7, and the AF info
        public static byte[] MakerNote(short focusMode, ushort[] autofocusInfo)
        {
            var settings = new ushort[49];
            settings[0] = (ushort)(settings.Length * 2);
            settings[7] = unchecked((ushort)focusMode);
            return new TestTiff(true).Directory("maker note", null, (0x0001, 3, settings), (0x0026, 3, autofocusInfo)).ToArray();
        }

        // In Servo AF, in Flexible Zone AF 3, one point of its 1053 in focus: the AF info's eye-sized box at 859, -347 from the
        // picture's centre, which is 4955, 3079 from its top left
        public static byte[] MakerNote()
        {
            return MakerNote(Servo, AutofocusInfo(FlexibleZoneThree, 1053, 1, new Point(859, -347, 227, 227, true, true)));
        }

        // The timed metadata of a shot whose camera detected the subject and tracked the part, in the box given by its centre and
        // its size. The camera sets more bits beside the part's.
        public static byte[] TimedMetadata(byte subject, byte tracked, ushort centreX, ushort centreY, ushort width, ushort height)
        {
            var cameraInfo = new byte[4608];
            cameraInfo[2 + 139] = subject;
            cameraInfo[2 + 143] = (byte)(0x30 | tracked);
            BinaryPrimitives.WriteUInt16LittleEndian(cameraInfo.AsSpan(2 + 148), centreX);
            BinaryPrimitives.WriteUInt16LittleEndian(cameraInfo.AsSpan(2 + 150), centreY);
            BinaryPrimitives.WriteUInt16LittleEndian(cameraInfo.AsSpan(2 + 152), width);
            BinaryPrimitives.WriteUInt16LittleEndian(cameraInfo.AsSpan(2 + 154), height);
            return TimedMetadata(cameraInfo);
        }

        // Records of the time, of the Exif data and of the maker note with the camera info, the one with the tracking record. The
        // Exif data has an entry of the camera info's tag, which isn't one, as it isn't the maker note's.
        public static byte[] TimedMetadata(byte[] cameraInfo)
        {
            var exif = new TestTiff(true).Directory("exif", null, (0x000D, 7, new byte[16]), (0x829A, 5, new (uint, uint)[] { (1, 250) })).ToArray();
            var makerNote = new TestTiff(true).Directory("maker note", null, (0x0001, 3, new ushort[] { 4, 0 }), (0x000D, 7, cameraInfo)).ToArray();
            return Record(1, new byte[12]).Concat(Record(7, Part(0x8769, exif))).Concat(Record(8, Part(0x927C, makerNote))).ToArray();
        }

        // A record: its length, its type and 6 more bytes, then what it holds
        public static byte[] Record(ushort type, byte[] content)
        {
            var record = new byte[12 + content.Length];
            BinaryPrimitives.WriteUInt32LittleEndian(record, (uint)record.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(4), type);
            content.CopyTo(record, 12);
            return record;
        }

        // A part of a record of metadata: its length, its tag and a TIFF
        public static byte[] Part(uint tag, byte[] tiff)
        {
            var part = new byte[8 + tiff.Length];
            BinaryPrimitives.WriteUInt32LittleEndian(part, (uint)part.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(part.AsSpan(4), tag);
            tiff.CopyTo(part, 8);
            return part;
        }

        // An R5 Mark II's CR3
        public static byte[] Cr3(byte[] makerNote, byte[]? timedMetadata)
        {
            return TestRaws.Cr3(R5MarkII, makerNote, timedMetadata);
        }

        // The R5 Mark II's exposure entries beside the test RAWs' 1/250 s and ISO 400: f/4, 600 mm, the hundredths of a second after
        // the date taken
        public static (ushort, ushort, object)[] Exposure600(string hundredths = "56") => [(0x829D, 5, new (uint, uint)[] { (4, 1) }), (0x920A, 5, new (uint, uint)[] { (600, 1) }), (0x9291, 2, hundredths)];

        // An R5 Mark II's CR3 with its full-size JPEG and Exif entries beside the usual ones
        public static byte[] Cr3(byte[] full, byte[] makerNote, byte[]? timedMetadata, params (ushort, ushort, object)[] exif)
        {
            return TestRaws.Cr3(R5MarkII, full, makerNote, timedMetadata, exif);
        }
    }
}
