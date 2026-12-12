using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using AwesomeAssertions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Tiff;
using SixLabors.ImageSharp.Formats.Tiff.Constants;
using SixLabors.ImageSharp.PixelFormats;

namespace FDR.Tools.Library.Test
{
    [TestFixture]
    public class FileStructureTest
    {
        // An image of random pixels, so its compressed data is large and every part of it is used
        private static Image<Rgb24> NoiseImage(int width, int height)
        {
            var random = new Random(width * height);
            var image = new Image<Rgb24>(width, height);
            image.ProcessPixelRows(rows =>
            {
                for (int y = 0; y < rows.Height; y++)
                    foreach (ref var pixel in rows.GetRowSpan(y))
                        pixel = new Rgb24((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256));
            });
            return image;
        }

        private static byte[] Jpeg(int width, int height)
        {
            using var image = NoiseImage(width, height);
            using var stream = new MemoryStream();
            image.SaveAsJpeg(stream);
            return stream.ToArray();
        }

        private static byte[] Scrambled(byte[] bytes, int length)
        {
            var copy = (byte[])bytes.Clone();
            new Random(1).NextBytes(copy.AsSpan(bytes.Length / 2, length));
            return copy;
        }

        private static byte[] Cut(byte[] bytes)
        {
            return bytes[..(bytes.Length * 9 / 10)];
        }

        [Test]
        public void AWholeJpgPassesAndADamagedOneDoesnt()
        {
            var jpeg = Jpeg(256, 256);

            FileStructure.FindProblem("a.jpg", jpeg).Should().BeNull();
            FileStructure.FindProblem("a.jpg", Scrambled(jpeg, 4096)).Should().NotBeNull("random bytes break the FF rule");
            FileStructure.FindProblem("a.jpg", Cut(jpeg)).Should().Be("Its compressed data runs to the end without an end marker.");
            FileStructure.FindProblem("a.jpg", jpeg[..2]).Should().Be("It doesn't start like a JPEG image.");
            FileStructure.FindProblem("a.jpg", Encoding.ASCII.GetBytes("not a photo")).Should().Be("It doesn't start like a JPEG image.");
        }

        [Test]
        public void WhatFollowsAJpgsImage()
        {
            var jpeg = Jpeg(64, 64);
            var second = Jpeg(32, 32);

            FileStructure.FindProblem("a.jpg", jpeg.Concat(second).ToArray()).Should().BeNull("further images, as in the Multi-Picture Format");
            FileStructure.FindProblem("a.jpg", jpeg.Concat(Cut(second)).ToArray()).Should().StartWith($"The image after byte {jpeg.Length}: ");
            FileStructure.FindProblem("a.jpg", jpeg.Concat(Encoding.ASCII.GetBytes("a motion photo's video")).ToArray()).Should().BeNull("data FDR doesn't know isn't checked");
            FileStructure.FindProblem("a.jpg", jpeg.Concat(HashFileTest.RecipeTrailer(500)).ToArray()).Should().BeNull("DPP's recipe isn't part of the image");
        }

        // A JPEG image of the given compressed data, without the segments a decoder would need: the check doesn't decode
        private static byte[] JpegWithData(params byte[] data)
        {
            byte[] start = [0xFF, 0xD8, 0xFF, 0xDA, 0x00, 0x08, 1, 1, 0, 0, 63, 0];
            byte[] end = [0xFF, 0xD9];
            return start.Concat(data).Concat(end).ToArray();
        }

        [Test]
        public void TheRestartMarkersComeInOrder()
        {
            FileStructure.FindProblem("a.jpg", JpegWithData(0x12, 0xFF, 0x00, 0x34, 0xFF, 0xD0, 0x56, 0xFF, 0xD1, 0x78, 0xFF, 0xFF, 0xD2, 0x9A)).Should().BeNull("a stuffed FF, fill and restart markers 0, 1, 2");
            FileStructure.FindProblem("a.jpg", JpegWithData(0x12, 0xFF, 0xD0, 0x34, 0xFF, 0xD2, 0x56)).Should().StartWith("A restart marker is out of order");
            FileStructure.FindProblem("a.jpg", [0xFF, 0xD8, 0xFF, 0xD9]).Should().Be("It has no image data.");
        }

        private static byte[] Tiff(TiffCompression compression)
        {
            using var image = NoiseImage(128, 96);
            using var stream = new MemoryStream();
            image.Save(stream, new TiffEncoder() { Compression = compression });
            return stream.ToArray();
        }

        [Test]
        public void AWholeTifPassesAndADamagedOneDoesnt()
        {
            var tiff = Tiff(TiffCompression.None);
            FileStructure.FindProblem("a.tif", tiff).Should().BeNull();
            FileStructure.FindProblem("a.tif", tiff[..(tiff.Length / 2)]).Should().NotBeNull("a strip or a directory now lies outside the file");

            var wrongStart = (byte[])tiff.Clone();
            wrongStart[2] = 0;
            FileStructure.FindProblem("a.tif", wrongStart).Should().Be("It doesn't start like a TIFF file.");

            var wrongDirectory = (byte[])tiff.Clone();
            BinaryPrimitives.WriteUInt32LittleEndian(wrongDirectory.AsSpan(4, 4), (uint)tiff.Length + 100);
            FileStructure.FindProblem("a.tif", wrongDirectory).Should().StartWith("A directory lies outside the file");
        }

        [Test]
        public void TheJpegStripsOfATifAreCheckedAsJpegs()
        {
            // As the lossless JPEG sensor data of a CR2 or a DNG
            var tiff = Tiff(TiffCompression.Jpeg);
            FileStructure.FindProblem("a.cr2", tiff).Should().BeNull();
            FileStructure.FindProblem("a.cr2", Scrambled(tiff, 1024)).Should().StartWith("A strip at byte ");
        }

        [Test]
        public void AWholeArwPassesAndADamagedOneDoesnt()
        {
            // The middle of the file is in the full-size JPEG
            var arw = TestRaws.Arw(Jpeg(64, 48), Jpeg(256, 192));

            FileStructure.FindProblem("a.ARW", arw).Should().BeNull();
            FileStructure.FindProblem("a.arw", Scrambled(arw, 1024)).Should().StartWith("The JPEG preview at byte ", "in any letter case");
            FileStructure.FindProblem("a.ARW", Cut(arw)).Should().NotBeNull("the sensor data now lies outside the file");
        }

        // A CR3 as its boxes go: ftyp, moov with a track whose one sample is the given JPEG, then mdat with the sample in it
        private static byte[] Cr3(byte[] sample)
        {
            static byte[] Box(string type, params byte[][] contents)
            {
                var payload = contents.SelectMany(c => c).ToArray();
                var box = new byte[8 + payload.Length];
                BinaryPrimitives.WriteUInt32BigEndian(box.AsSpan(0, 4), (uint)box.Length);
                Encoding.ASCII.GetBytes(type).CopyTo(box, 4);
                payload.CopyTo(box, 8);
                return box;
            }
            static byte[] Numbers(params uint[] values)
            {
                var bytes = new byte[values.Length * 4];
                for (int n = 0; n < values.Length; n++) BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(n * 4, 4), values[n]);
                return bytes;
            }

            var ftyp = Box("ftyp", Encoding.ASCII.GetBytes("crx "), Numbers(1));
            byte[] Moov(uint sampleOffset) => Box("moov", Box("trak", Box("mdia", Box("minf", Box("stbl",
                Box("stsz", Numbers(0, 0, 1, (uint)sample.Length)),
                Box("stsc", Numbers(0, 1, 1, 1, 1)),
                Box("stco", Numbers(0, 1, sampleOffset)))))));
            var moovLength = Moov(0).Length;
            var mdat = Box("mdat", sample);
            return ftyp.Concat(Moov((uint)(ftyp.Length + moovLength + 8))).Concat(mdat).ToArray();
        }

        [Test]
        public void AWholeCr3PassesAndADamagedOneDoesnt()
        {
            var jpeg = Jpeg(128, 128);
            var cr3 = Cr3(jpeg);

            FileStructure.FindProblem("a.cr3", cr3).Should().BeNull();
            FileStructure.FindProblem("a.cr3", cr3.Concat(HashFileTest.RecipeBox(HashFileTest.RecipeTrailer(500))).ToArray()).Should().BeNull("DPP's box isn't Canon's");
            FileStructure.FindProblem("a.cr3", Cut(cr3)).Should().StartWith("The box mdat runs past its container");
            FileStructure.FindProblem("a.cr3", Scrambled(cr3, 1024)).Should().StartWith("The JPEG of track 1: ");

            var wrongOffset = (byte[])cr3.Clone();
            var stco = cr3.AsSpan().IndexOf("stco"u8);
            BinaryPrimitives.WriteUInt32BigEndian(wrongOffset.AsSpan(stco + 12, 4), (uint)cr3.Length);
            FileStructure.FindProblem("a.cr3", wrongOffset).Should().Be("A sample of track 1 lies outside the file.");
        }

        // A CRW: its header, then one heap holding the JPEG from the raw data and its table, whose place the last 4 bytes give
        private static byte[] Crw(byte[] jpeg)
        {
            var header = new byte[26];
            header[0] = (byte)'I';
            header[1] = (byte)'I';
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(2, 4), 26);
            Encoding.ASCII.GetBytes("HEAPCCDR").CopyTo(header, 6);
            var table = new byte[2 + 10 + 4];
            BinaryPrimitives.WriteUInt16LittleEndian(table.AsSpan(0, 2), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(table.AsSpan(2, 2), 0x2007);
            BinaryPrimitives.WriteUInt32LittleEndian(table.AsSpan(4, 4), (uint)jpeg.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(table.AsSpan(8, 4), 0);
            BinaryPrimitives.WriteUInt32LittleEndian(table.AsSpan(12, 4), (uint)jpeg.Length);
            return header.Concat(jpeg).Concat(table).ToArray();
        }

        [Test]
        public void AWholeCrwPassesAndADamagedOneDoesnt()
        {
            var jpeg = Jpeg(128, 128);
            var crw = Crw(jpeg);

            FileStructure.FindProblem("a.crw", crw).Should().BeNull();
            FileStructure.FindProblem("a.crw", crw.Concat(HashFileTest.RecipeTrailer(500)).ToArray()).Should().BeNull("DPP's recipe isn't part of the heap");
            FileStructure.FindProblem("a.crw", Scrambled(crw, 1024)).Should().StartWith("The JPEG from the raw data: ");
            FileStructure.FindProblem("a.crw", Cut(crw)).Should().NotBeNull("the table's place is in the last 4 bytes");

            var wrongSize = (byte[])crw.Clone();
            BinaryPrimitives.WriteUInt32LittleEndian(wrongSize.AsSpan(crw.Length - 16 + 4, 4), (uint)crw.Length);
            FileStructure.FindProblem("a.crw", wrongSize).Should().StartWith("The data of entry 2007 lies outside its heap");
        }

        [Test]
        public void AWholeFileWithTheWrongEndingIsCheckedAsWhatItHolds()
        {
            // Found on the backup drive: a scanned document, a TIFF saved as .jpg, was marked as damaged
            var jpeg = Jpeg(64, 64);
            var tiff = Tiff(TiffCompression.None);
            var cr3 = Cr3(jpeg);
            var crw = Crw(jpeg);

            FileStructure.FindProblem("a.jpg", tiff).Should().BeNull();
            FileStructure.FindProblem("a.TIF", jpeg).Should().BeNull();
            FileStructure.FindProblem("a.cr2", cr3).Should().BeNull();
            FileStructure.FindProblem("a.cr3", crw).Should().BeNull();
            FileStructure.FindProblem("a.crw", tiff).Should().BeNull();
            FileStructure.FindWrongEnding("a.jpg", tiff).Should().Be("It's a TIFF file, though its name ends in .jpg.");
            FileStructure.FindWrongEnding("a.TIF", jpeg).Should().Be("It's a JPEG image, though its name ends in .TIF.");
            FileStructure.FindWrongEnding("a.cr2", cr3).Should().Be("It's a CR3 file, though its name ends in .cr2.");
            FileStructure.FindWrongEnding("a.cr3", crw).Should().Be("It's a CRW file, though its name ends in .cr3.");

            // A big-endian TIFF and a BigTIFF: their headers, then an empty directory
            byte[] bigEndian = [(byte)'M', (byte)'M', 0, 42, 0, 0, 0, 8, 0, 0, 0, 0, 0, 0];
            byte[] bigTiff = [(byte)'I', (byte)'I', 43, 0, 8, 0, 0, 0];
            FileStructure.FindProblem("a.jpg", bigEndian).Should().BeNull();
            FileStructure.FindWrongEnding("a.jpg", bigEndian).Should().Be("It's a TIFF file, though its name ends in .jpg.");
            FileStructure.FindProblem("a.jpg", bigTiff).Should().BeNull();
            FileStructure.FindWrongEnding("a.jpg", bigTiff).Should().Be("It's a TIFF file, though its name ends in .jpg.");

            FileStructure.FindWrongEnding("a.jpg", jpeg).Should().BeNull();
            FileStructure.FindWrongEnding("a.cr2", tiff).Should().BeNull("a CR2 is a TIFF file");
            FileStructure.FindWrongEnding("clip.mp4", jpeg).Should().BeNull("a format that isn't checked");
        }

        [Test]
        public void ADamagedFileWithTheWrongEndingIsInvalidAsWhatItHolds()
        {
            var tiff = Tiff(TiffCompression.None);
            FileStructure.FindProblem("a.jpg", tiff[..(tiff.Length / 2)]).Should().StartWith("It's a TIFF file, though its name ends in .jpg. A ");

            // Bytes that start like none of the checked formats (here a BMP's) are checked as the name says
            var bitmap = Encoding.ASCII.GetBytes("BM a bitmap");
            FileStructure.FindProblem("a.tiff", bitmap).Should().Be("It doesn't start like a TIFF file.");
            FileStructure.FindWrongEnding("a.tiff", bitmap).Should().BeNull();
        }

        [Test]
        public void OtherFormatsArentChecked()
        {
            FileStructure.IsChecked("clip.mp4").Should().BeFalse();
            FileStructure.FindProblem("clip.mp4", Encoding.ASCII.GetBytes("anything")).Should().BeNull();
            FileStructure.IsChecked("IMG_0001.CR3").Should().BeTrue("in any letter case");
        }
    }
}
