using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using AwesomeAssertions;

namespace FDR.Tools.Library.Test
{
    // A video's movie header keeps the moment it was shot in UTC, without the place; a phone also writes its own clock time with
    // its zone (Apple's com.apple.quicktime.creationdate), the time its photos carry. The shooting time is that clock time.
    [TestFixture]
    public class QuickTimeDateTest : TempFolderTestBase
    {
        private static readonly DateTime Shot = new DateTime(2024, 5, 1, 14, 0, 0);

        // A zone 3 hours off this computer's on that date, so the clock time differs from the header's moment in this
        // computer's zone, wherever the tests run
        private static TimeSpan OtherZone()
        {
            var offset = TimeZoneInfo.Local.GetUtcOffset(Shot) + TimeSpan.FromHours(3);
            return offset > TimeSpan.FromHours(14) ? offset - TimeSpan.FromHours(6) : offset;
        }

        private static string AppleDate(DateTime clockTime, TimeSpan offset) =>
            clockTime.ToString("yyyy-MM-ddTHH:mm:ss") + (offset < TimeSpan.Zero ? "-" : "+") + offset.Duration().ToString("hhmm");

        [Test]
        public void APhoneVideoGetsThePhonesClockTimeAsItsPhotosDo()
        {
            var zone = OtherZone();
            var path = Path.Combine(tempFolderPath, "phone.mov");
            File.WriteAllBytes(path, Movie(Shot - zone, AppleDate(Shot, zone)));

            new FileInfo(path).GetExifDateOnly().Should().Be(Shot);
            new ExifFile(new FileInfo(path)).ExifTime.Should().Be(Shot);
        }

        [Test]
        public void AVideoWithoutThePhonesDateKeepsTheMovieHeadersInThisComputersZone()
        {
            var path = Path.Combine(tempFolderPath, "camera.mov");
            var utc = new DateTime(2024, 5, 1, 12, 0, 0, DateTimeKind.Utc);
            File.WriteAllBytes(path, Movie(utc, null));

            new FileInfo(path).GetExifDateOnly().Should().Be(utc.ToLocalTime());
            new ExifFile(new FileInfo(path)).ExifTime.Should().Be(utc.ToLocalTime());
        }

        // The clock time comes with its zone, for the time zone check of the import; an MP4's metadata box has a version first
        [TestCase(false)]
        [TestCase(true)]
        public void TheClockTimeComesWithItsZone(bool isoMeta)
        {
            var path = Path.Combine(tempFolderPath, "zone.mov");
            File.WriteAllBytes(path, Movie(new DateTime(2024, 5, 1, 11, 30, 0, DateTimeKind.Utc), "2024-05-01T14:00:00+0230", isoMeta));

            QuickTimeDate.Read(path).Should().Be((Shot, new TimeSpan(2, 30, 0)));
        }

        // Another key, a value that isn't Apple's date, or no metadata at all leave the movie header's moment
        [TestCase("com.apple.quicktime.make", "2024-05-01T14:00:00+0200")]
        [TestCase(QuickTimeDate.CreationDateKey, "2024-05-01 14:00:00")]
        [TestCase(QuickTimeDate.CreationDateKey, "2024-05-01T14:00:00Z")]
        public void WithoutThePhonesDateTheMovieHeaderCounts(string key, string value)
        {
            var path = Path.Combine(tempFolderPath, "other.mov");
            var utc = new DateTime(2024, 5, 1, 12, 0, 0, DateTimeKind.Utc);
            File.WriteAllBytes(path, Movie(utc, value, false, key));

            QuickTimeDate.Read(path).Should().BeNull();
            new FileInfo(path).GetExifDateOnly().Should().Be(utc.ToLocalTime());
        }

        [TestCase("2024-05-01T14:00:00-0500", 14, -5)]
        [TestCase("2024-05-01T14:00:00+05:30", 14, 5.5)]
        [TestCase("2024-05-01T14:00:00.123+0100", 14, 1)]
        public void ApplesDateIsReadWithAnyZone(string text, int hour, double offsetHours)
        {
            QuickTimeDate.ParseDate(text).Should().Be((new DateTime(2024, 5, 1, hour, 0, 0), TimeSpan.FromHours(offsetHours)));
        }

        [TestCase("2024-13-01T14:00:00+0200")]
        [TestCase("2024-05-01T14:00:00")]
        [TestCase("")]
        public void ANoDateIsNoClockTime(string text)
        {
            QuickTimeDate.ParseDate(text).Should().BeNull();
        }

        [Test]
        public void APhotoOrANonMovieHasNoClockTimeOfItsOwn()
        {
            var text = Path.Combine(tempFolderPath, "text.mov");
            File.WriteAllText(text, "not a movie");
            var empty = Path.Combine(tempFolderPath, "empty.mov");
            File.WriteAllBytes(empty, []);

            QuickTimeDate.Read(text).Should().BeNull();
            QuickTimeDate.Read(empty).Should().BeNull();
            QuickTimeDate.Read(Path.Combine(tempFolderPath, "missing.mov")).Should().BeNull();
        }

        // A QuickTime movie as a phone writes it, with no media: the file type, and the movie box with its header (the moment in
        // UTC) and, with a creation date, the metadata box: its handler, the keys and the items (each item's type is its key's
        // number, from 1). The metadata box is QuickTime's, without a version, or with one (isoMeta), as in an MP4.
        internal static byte[] Movie(DateTime headerUtc, string? creationDate, bool isoMeta = false, string key = QuickTimeDate.CreationDateKey)
        {
            var ftyp = Box("ftyp", Ascii("qt  "), U32(0), Ascii("qt  "));
            var seconds = (uint)(headerUtc - new DateTime(1904, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
            var matrix = new uint[] { 0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x40000000 }.SelectMany(U32).ToArray();
            var mvhd = Box("mvhd", U32(0), U32(seconds), U32(seconds), U32(600), U32(0), U32(0x10000), [0x01, 0x00], new byte[10], matrix, new byte[24], U32(1));
            if (creationDate == null) return Concat(ftyp, Box("moov", mvhd));

            var hdlr = Box("hdlr", U32(0), U32(0), Ascii("mdta"), new byte[12], [0]);
            var keyBytes = Ascii(key);
            var keys = Box("keys", U32(0), U32(1), U32((uint)(8 + keyBytes.Length)), Ascii("mdta"), keyBytes);
            var data = Box("data", U32(1), U32(0), Encoding.UTF8.GetBytes(creationDate));
            var ilst = Box("ilst", Concat(U32((uint)(8 + data.Length)), U32(1), data));
            var meta = isoMeta ? Box("meta", U32(0), hdlr, keys, ilst) : Box("meta", hdlr, keys, ilst);
            return Concat(ftyp, Box("moov", mvhd, meta), Box("mdat", new byte[16]));
        }

        private static byte[] Box(string type, params byte[][] parts) => Concat(U32((uint)(8 + parts.Sum(p => p.Length))), Ascii(type), Concat(parts));

        private static byte[] Concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

        private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);

        private static byte[] U32(uint value)
        {
            var bytes = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
            return bytes;
        }
    }
}
