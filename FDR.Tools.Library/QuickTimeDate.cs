using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace FDR.Tools.Library
{
    // A video's own clock time where it was shot. The movie header keeps the moment in UTC, without the place, so a clock time
    // made of it needs a time zone, and this computer's is wrong for a video shot elsewhere. A phone also writes its own clock
    // time with its zone, e.g. "2025-06-01T14:00:00+0200": Apple's com.apple.quicktime.creationdate, in the movie's metadata
    // box (moov/meta, with its keys and items), the time its photos carry. MetadataExtractor turns it into this computer's zone
    // and drops the zone, so it's read here. Only the boxes' headers and the metadata box are read, not the media.
    internal static class QuickTimeDate
    {
        internal const string CreationDateKey = "com.apple.quicktime.creationdate";

        // The start read at once, which holds the movie box of a phone's video; when the movie box follows the media, the
        // media box's header and the movie box are read on their own
        private const int StartLength = 64 * 1024;
        private const int MaxMetadataLength = 1024 * 1024;

        private static readonly uint Movie = Code("moov");
        private static readonly uint Metadata = Code("meta");
        private static readonly uint Handler = Code("hdlr");
        private static readonly uint Keys = Code("keys");
        private static readonly uint Items = Code("ilst");
        private static readonly uint Data = Code("data");

        private static readonly Regex DatePattern = new(@"^(\d{4})-(\d\d)-(\d\d)T(\d\d):(\d\d):(\d\d)(?:\.\d+)?([+-])(\d\d):?(\d\d)$", RegexOptions.CultureInvariant);

        // The clock time and its zone, or null if the file has none (or isn't a movie)
        internal static (DateTime ClockTime, TimeSpan Offset)? Read(string path)
        {
            try
            {
                using var handle = File.OpenHandle(path);
                var file = new FileParts(handle, StartLength);
                var movie = Find(file, 0, file.Length, Movie);
                if (movie == null) return null;
                var metadata = Find(file, movie.Value.Payload, movie.Value.End, Metadata);
                if (metadata == null || metadata.Value.End - metadata.Value.Payload > MaxMetadataLength) return null;
                return Parse(file.Read(metadata.Value.Payload, (int)(metadata.Value.End - metadata.Value.Payload)));
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                return null;
            }
        }

        // The metadata box's content: QuickTime's starts with its boxes, an MP4's (a full box) with a version first
        private static (DateTime ClockTime, TimeSpan Offset)? Parse(ReadOnlySpan<byte> metadata)
        {
            int start = metadata.Length >= 8 && BinaryPrimitives.ReadUInt32BigEndian(metadata.Slice(4, 4)) == Handler ? 0 : 4;
            uint keyNumber = 0;
            foreach (var (type, payload, end) in Boxes(metadata, start, metadata.Length))
            {
                // The keys: a version, the count, then each key as its length, its namespace and its name
                if (type == Keys && end - payload >= 8)
                {
                    uint count = BinaryPrimitives.ReadUInt32BigEndian(metadata.Slice(payload + 4, 4));
                    int at = payload + 8;
                    for (uint number = 1; number <= count && at + 8 <= end; number++)
                    {
                        int length = (int)BinaryPrimitives.ReadUInt32BigEndian(metadata.Slice(at, 4));
                        if (length < 8 || length > end - at) return null;
                        if (Encoding.ASCII.GetString(metadata.Slice(at + 8, length - 8)) == CreationDateKey) keyNumber = number;
                        at += length;
                    }
                }
                // The items: each one's type is its key's number, and its value is in a data box: a type, a locale, the value
                else if (type == Items && keyNumber > 0)
                    foreach (var (number, itemPayload, itemEnd) in Boxes(metadata, payload, end))
                        if (number == keyNumber)
                            foreach (var (dataType, dataPayload, dataEnd) in Boxes(metadata, itemPayload, itemEnd))
                                if (dataType == Data && dataEnd - dataPayload > 8)
                                    return ParseDate(Encoding.UTF8.GetString(metadata[(dataPayload + 8)..dataEnd]));
            }
            return null;
        }

        // Apple's form, with or without a colon in the zone; null for any other text
        internal static (DateTime ClockTime, TimeSpan Offset)? ParseDate(string text)
        {
            var match = DatePattern.Match(text.Trim('\0', ' '));
            if (!match.Success) return null;
            int Part(int group) => int.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);
            try
            {
                var clockTime = new DateTime(Part(1), Part(2), Part(3), Part(4), Part(5), Part(6));
                var offset = new TimeSpan(Part(8), Part(9), 0);
                return (clockTime, match.Groups[7].Value == "-" ? -offset : offset);
            }
            catch (ArgumentOutOfRangeException)
            {
                return null;
            }
        }

        // The first box of the type among the boxes from start to end of the file, read by their headers
        private static (long Payload, long End)? Find(FileParts file, long start, long end, uint wanted)
        {
            long position = start;
            while (position + 8 <= end)
            {
                var header = file.Read(position, 8);
                long size = BinaryPrimitives.ReadUInt32BigEndian(header);
                uint type = BinaryPrimitives.ReadUInt32BigEndian(header[4..]);
                long headerLength = 8;
                if (size == 1)
                {
                    if (position + 16 > end) return null;
                    size = (long)BinaryPrimitives.ReadUInt64BigEndian(file.Read(position + 8, 8));
                    headerLength = 16;
                }
                else if (size == 0)
                    size = end - position;
                if (size < headerLength || size > end - position) return null;
                if (type == wanted) return (position + headerLength, position + size);
                position += size;
            }
            return null;
        }

        // The boxes from start to end of a part already read; a box running past the end ends the list
        private static List<(uint Type, int Payload, int End)> Boxes(ReadOnlySpan<byte> bytes, int start, int end)
        {
            var boxes = new List<(uint, int, int)>();
            int position = start;
            while (position + 8 <= end)
            {
                long size = BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(position, 4));
                if (size < 8 || size > end - position) break;
                boxes.Add((BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(position + 4, 4)), position + 8, position + (int)size));
                position += (int)size;
            }
            return boxes;
        }

        private static uint Code(string type) => BinaryPrimitives.ReadUInt32BigEndian(Encoding.ASCII.GetBytes(type));
    }
}
