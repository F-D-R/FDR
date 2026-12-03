using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace FDR.Tools.Library
{
    // A hash file of a newer version than this program knows. It's left as it is: never overwritten, never renewed.
    public sealed class NewerHashFileException : IOException
    {
        public NewerHashFileException(int version) : base($"The hash file is of version {version}, which only a newer version can read; it's left as it is.")
        {
        }
    }

    // What a hash file (".<photo>.md5", hidden, next to its photo) holds; its own date is the photo's date when it was hashed.
    // Version 1, written until 2026-11, is only the base64 MD5 of the whole file. Version 2 starts with a line naming the format
    // and its version, then holds a line per value: the MD5 of the whole file, and of its content, i.e. the file without the
    // recipe DPP appends to it (see ContentLength), which a recipe change doesn't change.
    public sealed class HashFile
    {
        public const int CurrentVersion = 2;
        private const string Header = "FDR hash ";
        private const string Algorithm = "md5";

        public HashFile(string fileHash, string? contentHash, int version)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fileHash);
            FileHash = fileHash;
            ContentHash = contentHash;
            Version = version;
        }

        public int Version { get; }

        public string FileHash { get; }

        // Null in a version 1 file
        public string? ContentHash { get; }

        // A file of an older version is renewed when the photo is found intact
        public bool IsCurrent => Version == CurrentVersion && ContentHash != null;

        // The text of a hash file of any known version. A file of a newer version throws a NewerHashFileException, one that
        // isn't a hash file an InvalidDataException.
        public static HashFile Parse(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            if (!text.StartsWith(Header, StringComparison.Ordinal))
            {
                var hash = text.Trim();
                if (hash.Length == 0 || hash.Any(char.IsWhiteSpace)) throw new InvalidDataException("It isn't a hash file of any known version.");
                return new HashFile(hash, null, 1);
            }

            var lines = text.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0).ToList();
            if (!int.TryParse(lines[0].AsSpan(Header.Length), out var version) || version < 2)
                throw new InvalidDataException($"Its first line isn't a known version: {lines[0]}");
            if (version > CurrentVersion) throw new NewerHashFileException(version);

            string? fileHash = null;
            string? contentHash = null;
            foreach (var line in lines.Skip(1))
            {
                var parts = line.Split(' ');
                if (parts.Length != 3 || parts[1] != Algorithm) throw new InvalidDataException($"A line isn't a known hash: {line}");
                switch (parts[0])
                {
                    case "file": fileHash = parts[2]; break;
                    case "content": contentHash = parts[2]; break;
                    default: throw new InvalidDataException($"A line isn't a known hash: {line}");
                }
            }
            if (fileHash == null) throw new InvalidDataException("It has no hash of the file.");
            return new HashFile(fileHash, contentHash, version);
        }

        // The text of the current version
        public string ToText()
        {
            if (!IsCurrent) throw new InvalidOperationException("Only a hash file of the current version is written.");
            return $"{Header}{CurrentVersion}\nfile {Algorithm} {FileHash}\ncontent {Algorithm} {ContentHash}\n";
        }

        private const int BufferLength = 1024 * 1024;
        internal const int TailLength = 1024 * 1024;     // where the recipe is looked for: far more than it takes (8 KB in the samples)

        // Both hashes of a file already in memory, the same as Compute(FileInfo) gives
        public static HashFile Compute(ReadOnlySpan<byte> bytes)
        {
            int tailLength = Math.Min(bytes.Length, TailLength);
            int contentLength = bytes.Length - tailLength + ContentLength(bytes[^tailLength..]);
            return new HashFile(Convert.ToBase64String(MD5.HashData(bytes)), Convert.ToBase64String(MD5.HashData(bytes[..contentLength])), CurrentVersion);
        }

        // Both hashes of a file in one read (see ChunkHasher)
        public static HashFile Compute(FileInfo file)
        {
            ArgumentNullException.ThrowIfNull(file);

            using var hasher = new ChunkHasher();
            using var stream = Common.OpenReadSequential(file);
            var buffer = new byte[BufferLength];
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                hasher.Append(buffer, read);
            return hasher.Finish();
        }

        // Both hashes of a file fed in chunks as it's read, by Hash or by the import's copy, the same as Compute of its bytes gives:
        // every byte goes to both, apart from the last bytes, which are held back until the end, as DPP's recipe sits there and
        // only the file hash gets it. Each chunk moves the held-back bytes, so it's fed large chunks (1 MB).
        internal sealed class ChunkHasher : IDisposable
        {
            private readonly IncrementalHash fileMd5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
            private readonly IncrementalHash contentMd5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
            private readonly byte[] tail = new byte[TailLength];
            private int tailLength;

            public void Append(byte[] buffer, int count)
            {
                ArgumentNullException.ThrowIfNull(buffer);
                // The new bytes push the oldest held-back ones out to both hashes, so the last TailLength bytes stay held back
                int toFeed = tailLength + count - TailLength;
                if (toFeed <= 0)
                {
                    Buffer.BlockCopy(buffer, 0, tail, tailLength, count);
                    tailLength += count;
                    return;
                }
                int fromTail = Math.Min(toFeed, tailLength);
                int fromBuffer = toFeed - fromTail;
                fileMd5.AppendData(tail, 0, fromTail);
                contentMd5.AppendData(tail, 0, fromTail);
                fileMd5.AppendData(buffer, 0, fromBuffer);
                contentMd5.AppendData(buffer, 0, fromBuffer);
                Buffer.BlockCopy(tail, fromTail, tail, 0, tailLength - fromTail);
                Buffer.BlockCopy(buffer, fromBuffer, tail, tailLength - fromTail, count - fromBuffer);
                tailLength = TailLength;
            }

            // The hashes, once the whole file was fed
            public HashFile Finish()
            {
                contentMd5.AppendData(tail, 0, ContentLength(tail.AsSpan(0, tailLength)));
                fileMd5.AppendData(tail, 0, tailLength);
                return new HashFile(Convert.ToBase64String(fileMd5.GetHashAndReset()), Convert.ToBase64String(contentMd5.GetHashAndReset()), CurrentVersion);
            }

            public void Dispose()
            {
                fileMd5.Dispose();
                contentMd5.Dispose();
            }
        }

        private static readonly byte[] RecipeMarker = Encoding.ASCII.GetBytes("CANON OPTIONAL DATA\0");
        private static readonly byte[] DppBoxUuid = [0x21, 0x0f, 0x16, 0x87, 0x91, 0x49, 0x11, 0xe4, 0x81, 0x11, 0x00, 0x24, 0x21, 0x31, 0xfc, 0xe4];

        // How many of a file's last bytes are content: all, unless the file ends with DPP's recipe (its VRD trailer, which DPP
        // appends to CR2, CRW, JPG and TIF files and rewrites in place on later edits). The trailer is a 28-byte header and a
        // 64-byte footer around the recipe data, both starting with "CANON OPTIONAL DATA\0"; both hold the data's length (4 bytes,
        // big-endian), the footer right after the marker, the header 4 bytes later. In a CR3 the trailer sits in a uuid box
        // holding a CNOP box at the end of the file, and their 32 bytes of headers go with it.
        internal static int ContentLength(ReadOnlySpan<byte> lastBytes)
        {
            const int HeaderLength = 28;
            const int FooterLength = 64;
            const int BoxHeadersLength = 32;
            if (lastBytes.Length < HeaderLength + FooterLength) return lastBytes.Length;

            var footer = lastBytes[^FooterLength..];
            if (!footer.StartsWith(RecipeMarker)) return lastBytes.Length;
            long dataLength = BinaryPrimitives.ReadUInt32BigEndian(footer.Slice(RecipeMarker.Length, 4));
            long trailerLength = dataLength + HeaderLength + FooterLength;
            // A trailer longer than the bytes held back counts as content: a later edit then shows as a change (the safe side)
            if (trailerLength > lastBytes.Length) return lastBytes.Length;

            int start = lastBytes.Length - (int)trailerLength;
            var header = lastBytes.Slice(start, HeaderLength);
            if (!header.StartsWith(RecipeMarker) || BinaryPrimitives.ReadUInt32BigEndian(header.Slice(24, 4)) != dataLength) return lastBytes.Length;

            if (start >= BoxHeadersLength)
            {
                var boxes = lastBytes.Slice(start - BoxHeadersLength, BoxHeadersLength);
                if (BinaryPrimitives.ReadUInt32BigEndian(boxes[..4]) == trailerLength + BoxHeadersLength && boxes.Slice(4, 4).SequenceEqual("uuid"u8)
                    && boxes.Slice(8, 16).SequenceEqual(DppBoxUuid)
                    && BinaryPrimitives.ReadUInt32BigEndian(boxes.Slice(24, 4)) == trailerLength + 8 && boxes.Slice(28, 4).SequenceEqual("CNOP"u8))
                    return start - BoxHeadersLength;
            }
            return start;
        }

        // Writes the hash file of the current version, hidden, with the photo's date. An existing one (as the listing tells) is
        // opened once and rewritten in place, which works on a hidden file and keeps it hidden: a new file takes one more request
        // to hide it. On a NAS each request costs about 7.5 ms.
        public void Write(string path, DateTime photoDateUtc, bool exists)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            var bytes = Encoding.ASCII.GetBytes(ToText());
            using (var stream = new FileStream(path, exists ? FileMode.Open : FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.SetLength(0);
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush();
                File.SetLastWriteTimeUtc(stream.SafeFileHandle, photoDateUtc);
            }
            if (!exists) File.SetAttributes(path, FileAttributes.Hidden);
        }
    }
}
