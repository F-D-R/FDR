using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using NUnit.Framework;
using AwesomeAssertions;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class HashFileTest : TempFolderTestBase
    {
        private const string Hash = "Scs2COKzP61rZd+MuPSWaA==";

        [TestCase("Scs2COKzP61rZd+MuPSWaA==")]
        [TestCase("Scs2COKzP61rZd+MuPSWaA==\r\n")]
        [TestCase("  Scs2COKzP61rZd+MuPSWaA==  ")]
        public void Version1IsTheFileHashAlone(string text)
        {
            var hashFile = HashFile.Parse(text);

            hashFile.Version.Should().Be(1);
            hashFile.FileHash.Should().Be(Hash);
            hashFile.ContentHash.Should().BeNull();
            hashFile.IsCurrent.Should().BeFalse("it's renewed when its photo is found intact");
        }

        [Test]
        public void Version2HoldsBothHashes()
        {
            const string text = "FDR hash 2\nfile md5 AAAA\ncontent md5 BBBB\n";

            var hashFile = HashFile.Parse(text);

            hashFile.Version.Should().Be(2);
            hashFile.FileHash.Should().Be("AAAA");
            hashFile.ContentHash.Should().Be("BBBB");
            hashFile.IsCurrent.Should().BeTrue();
            hashFile.ToText().Should().Be(text);
            HashFile.Parse(text.Replace("\n", "\r\n")).ContentHash.Should().Be("BBBB", "Windows' line breaks read the same");
        }

        [Test]
        public void ANewerVersionIsRefused()
        {
            System.Action parse = () => HashFile.Parse("FDR hash 3\nfile md5 AAAA\nwhatever comes 3\n");

            parse.Should().Throw<NewerHashFileException>().WithMessage("The hash file is of version 3, which only a newer version can read*");
        }

        [TestCase("")]
        [TestCase("two words")]
        [TestCase("FDR hash x\nfile md5 AAAA")]
        [TestCase("FDR hash 1\nfile md5 AAAA")]
        [TestCase("FDR hash 2\ncontent md5 AAAA")]
        [TestCase("FDR hash 2\nfile sha1 AAAA")]
        [TestCase("FDR hash 2\nfile md5 AAAA\nimage md5 BBBB")]
        public void WhatIsntAHashFileIsRefused(string text)
        {
            System.Action parse = () => HashFile.Parse(text);

            parse.Should().Throw<InvalidDataException>();
        }

        // DPP's recipe trailer as it appends it: a 28-byte header and a 64-byte footer, both starting with the marker and holding
        // the data's length
        internal static byte[] RecipeTrailer(int dataLength)
        {
            var marker = Encoding.ASCII.GetBytes("CANON OPTIONAL DATA\0");
            var trailer = new byte[28 + dataLength + 64];
            marker.CopyTo(trailer, 0);
            trailer[21] = 1;
            BinaryPrimitives.WriteUInt32BigEndian(trailer.AsSpan(24, 4), (uint)dataLength);
            trailer.AsSpan(28, dataLength).Fill(0xAB);
            marker.CopyTo(trailer, 28 + dataLength);
            BinaryPrimitives.WriteUInt32BigEndian(trailer.AsSpan(28 + dataLength + 20, 4), (uint)dataLength);
            return trailer;
        }

        // The trailer as DPP puts it into a CR3: in a CNOP box in a uuid box of its own
        internal static byte[] RecipeBox(byte[] trailer)
        {
            var box = new byte[32 + trailer.Length];
            BinaryPrimitives.WriteUInt32BigEndian(box.AsSpan(0, 4), (uint)box.Length);
            Encoding.ASCII.GetBytes("uuid").CopyTo(box, 4);
            new byte[] { 0x21, 0x0f, 0x16, 0x87, 0x91, 0x49, 0x11, 0xe4, 0x81, 0x11, 0x00, 0x24, 0x21, 0x31, 0xfc, 0xe4 }.CopyTo(box, 8);
            BinaryPrimitives.WriteUInt32BigEndian(box.AsSpan(24, 4), (uint)(trailer.Length + 8));
            Encoding.ASCII.GetBytes("CNOP").CopyTo(box, 28);
            trailer.CopyTo(box, 32);
            return box;
        }

        private static readonly byte[] content = Enumerable.Range(0, 1000).Select(n => (byte)n).ToArray();

        [Test]
        public void TheContentEndsBeforeDppsRecipe()
        {
            HashFile.ContentLength(content).Should().Be(1000, "there's no recipe");
            HashFile.ContentLength(content.Concat(RecipeTrailer(500)).ToArray()).Should().Be(1000);
            HashFile.ContentLength(content.Concat(RecipeBox(RecipeTrailer(500))).ToArray()).Should().Be(1000, "in a CR3 its box goes too");
        }

        [Test]
        public void OnlyAWholeRecipeIsLeftOut()
        {
            var wrongHeader = RecipeTrailer(500);
            wrongHeader[27] ^= 1;
            HashFile.ContentLength(content.Concat(wrongHeader).ToArray()).Should().Be(1000 + wrongHeader.Length, "the header's length doesn't match");

            var noHeader = RecipeTrailer(500);
            noHeader[0] = (byte)'X';
            HashFile.ContentLength(content.Concat(noHeader).ToArray()).Should().Be(1000 + noHeader.Length, "the footer alone isn't a recipe");

            var tooLong = RecipeTrailer(500);
            BinaryPrimitives.WriteUInt32BigEndian(tooLong.AsSpan(tooLong.Length - 64 + 20, 4), 5000);
            HashFile.ContentLength(content.Concat(tooLong).ToArray()).Should().Be(1000 + tooLong.Length, "it would start before the file");
        }

        private static string Md5(byte[] bytes)
        {
            return Convert.ToBase64String(MD5.HashData(bytes));
        }

        [TestCase(100_000)]
        [TestCase(1024 * 1024)]
        [TestCase(1024 * 1024 + 7)]
        public void TheHashesOfAFileFedInChunksAreItsHashes(int chunkLength)
        {
            // As a copy streams a file by, in chunks of any length: the same hashes as of the file in memory, with and without
            // DPP's recipe, for sizes around the 1 MB held back at the end
            foreach (var length in new[] { 0, 100, 1024 * 1024 - 5000, 1024 * 1024, 1024 * 1024 + 1, 3 * 1024 * 1024 + 12345 })
            {
                var photo = new byte[length];
                new Random(length).NextBytes(photo);
                foreach (var bytes in new[] { photo, photo.Concat(RecipeTrailer(8000)).ToArray() })
                {
                    using var hasher = new HashFile.ChunkHasher();
                    for (int start = 0; start < bytes.Length; start += chunkLength)
                    {
                        var chunk = bytes[start..Math.Min(bytes.Length, start + chunkLength)];
                        hasher.Append(chunk, chunk.Length);
                    }
                    hasher.Finish().ToText().Should().Be(HashFile.Compute(bytes).ToText(), $"{bytes.Length} bytes");
                }
            }
        }

        [TestCase(0)]
        [TestCase(100)]
        [TestCase(1024 * 1024 - 5000)]
        [TestCase(1024 * 1024)]
        [TestCase(1024 * 1024 + 1)]
        [TestCase(3 * 1024 * 1024 + 12345)]
        public void BothHashesComeFromOneRead(int length)
        {
            // Sizes around the 1 MB held back at the end: the file hash is the file's MD5, the content hash the MD5 of the file
            // without the recipe, i.e. of the file as it was before DPP appended it
            var photo = new byte[length];
            new Random(length).NextBytes(photo);
            var path = Path.Combine(tempFolderPath, "photo.cr2");
            File.WriteAllBytes(path, photo);

            var original = HashFile.Compute(new FileInfo(path));
            original.FileHash.Should().Be(Md5(photo));
            original.ContentHash.Should().Be(Md5(photo));

            var edited = photo.Concat(RecipeTrailer(8000)).ToArray();
            File.WriteAllBytes(path, edited);
            var hashes = HashFile.Compute(new FileInfo(path));
            hashes.FileHash.Should().Be(Md5(edited));
            hashes.ContentHash.Should().Be(Md5(photo));
        }
    }
}
