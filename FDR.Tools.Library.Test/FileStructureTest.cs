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

        [TestCase(false, 8, TestPhotoshop.ImageCompression.Rle, true)]
        [TestCase(false, 8, TestPhotoshop.ImageCompression.Raw, false)]
        [TestCase(false, 16, TestPhotoshop.ImageCompression.Zip, true)]
        [TestCase(true, 8, TestPhotoshop.ImageCompression.Rle, true)]
        [TestCase(true, 16, TestPhotoshop.ImageCompression.Rle, true)]
        [TestCase(true, 8, TestPhotoshop.ImageCompression.Raw, false)]
        public void AWholePhotoshopFilePasses(bool large, int depth, TestPhotoshop.ImageCompression compression, bool layered)
        {
            var psd = TestPhotoshop.Psd(large, depth, compression, layered);
            FileStructure.FindProblem(large ? "a.psb" : "a.PSD", psd).Should().BeNull();
            FileStructure.FindProblem("a.psb", TestPhotoshop.Psd(false)).Should().BeNull("a PSD named .psb is the same format");
        }

        // The bytes with a number of 2, 4 or 8 bytes written at a place
        private static byte[] WithNumber(byte[] bytes, long at, int length, ulong value)
        {
            var copy = (byte[])bytes.Clone();
            var place = copy.AsSpan((int)at, length);
            if (length == 2) BinaryPrimitives.WriteUInt16BigEndian(place, (ushort)value);
            else if (length == 4) BinaryPrimitives.WriteUInt32BigEndian(place, (uint)value);
            else BinaryPrimitives.WriteUInt64BigEndian(place, value);
            return copy;
        }

        [Test]
        public void ADamagedPhotoshopFileDoesnt()
        {
            var psd = TestPhotoshop.Psd();
            var layersStart = TestPhotoshop.LayersStart(psd);
            var imageStart = TestPhotoshop.MergedImageStart(psd, false);

            FileStructure.FindProblem("a.psd", psd[..^10]).Should().StartWith("The rows of its merged image don't add up to the rest of the file: ");
            FileStructure.FindProblem("a.psd", psd.Concat(new byte[] { 0 }).ToArray()).Should().Be($"The rows of its merged image don't add up to the rest of the file: {psd.Length - imageStart - 2 - TestPhotoshop.Channels * TestPhotoshop.Height * 2} bytes, not {psd.Length - imageStart - 2 - TestPhotoshop.Channels * TestPhotoshop.Height * 2 + 1}.");
            FileStructure.FindProblem("a.psd", psd[..(int)(imageStart + 1)]).Should().Be("Its merged image is missing.");
            FileStructure.FindProblem("a.psd", psd[..(int)(layersStart + 100)]).Should().Be("Its layers run past the end.");
            FileStructure.FindProblem("a.psd", psd[..40]).Should().Be("Its image resources run past the end.");
            FileStructure.FindProblem("a.psd", psd[..28]).Should().Be("Its color data runs past the end.");
            FileStructure.FindProblem("a.psd", psd[..20]).Should().Be("It doesn't start like a Photoshop file.");
            FileStructure.FindProblem("a.psd", Encoding.ASCII.GetBytes("8BPX and the rest of a file")).Should().Be("It doesn't start like a Photoshop file.");
            foreach (var (at, length, value, why) in new (int, int, ulong, string)[] { (4, 2, 3, "version 3"), (12, 2, 0, "no channel"), (12, 2, 57, "57 channels"),
                (14, 4, 0, "no height"), (14, 4, 30_001, "a PSD's height is 30,000 at most"), (18, 4, 0, "no width"), (18, 4, 30_001, "a PSD's width is 30,000 at most"),
                (22, 2, 7, "a depth of 7 bits"), (24, 2, 5, "no color mode 5") })
                FileStructure.FindProblem("a.psd", WithNumber(psd, at, length, value)).Should().Be("Its header is wrong.", why);
            FileStructure.FindProblem("a.psd", WithNumber(psd, TestPhotoshop.HeaderLength, 4, 10_000)).Should().Be("Its color data runs past the end.");
            FileStructure.FindProblem("a.psd", WithNumber(psd, imageStart, 2, 9)).Should().Be("Its merged image has an unknown compression (9).");

            // The image resources: the first one's signature, the second one's length, and the thumbnail
            var resources = TestPhotoshop.ResourcesStart + 4;
            FileStructure.FindProblem("a.psd", WithNumber(psd, resources, 4, 0x3842494E)).Should().Be($"A resource doesn't start right (at byte {resources}).");
            foreach (var signature in new[] { "MeSa", "AgHg", "PHUT", "DCSR" })
                FileStructure.FindProblem("a.psd", WithNumber(psd, resources, 4, BinaryPrimitives.ReadUInt32BigEndian(Encoding.ASCII.GetBytes(signature)))).Should().BeNull($"{signature} is an older program's signature");
            FileStructure.FindProblem("a.psd", WithNumber(psd, resources + 30 + 8, 4, 10_000)).Should().Be($"A resource runs past the image resources (at byte {resources + 30}).");
            var thumbnail = psd.AsSpan().IndexOf(new byte[] { 0xFF, 0xD8, 0xFF });
            var scrambled = Scrambled(psd[..(thumbnail * 2)], 64).Concat(psd[(thumbnail * 2)..]).ToArray();
            FileStructure.FindProblem("a.psd", scrambled).Should().StartWith("The thumbnail: ");
            var thumbnailResource = thumbnail - 28 - 12;
            FileStructure.FindProblem("a.psd", WithNumber(scrambled, thumbnailResource + 4, 2, 0x0409)).Should().StartWith("The thumbnail: ", "Photoshop 4's thumbnail");
            FileStructure.FindProblem("a.psd", WithNumber(scrambled, thumbnail - 28, 4, 0)).Should().BeNull("a thumbnail of pixels isn't checked");
            FileStructure.FindProblem("a.psd", TestPhotoshop.Psd(thumbnail: [0, 0, 0, 1, 0, 0, 0, 16])).Should().Be("The thumbnail is too short.");

            // The layers: the first record's first channel length, and the second record's blend mode signature
            var record = layersStart + 4 + 4 + 2;
            FileStructure.FindProblem("a.psd", WithNumber(psd, record + 18 + 2, 4, 100_000)).Should().Be("The image data of layer 1 runs past the layers.");
            var secondSignature = psd.AsSpan((int)record).IndexOf("8BIMnorm"u8) + record + 1;
            secondSignature += psd.AsSpan((int)secondSignature).IndexOf("8BIMnorm"u8);
            FileStructure.FindProblem("a.psd", WithNumber(psd, secondSignature, 4, 0x3842494E)).Should().Be($"The record of layer 2 is wrong (at byte {secondSignature}).");
            FileStructure.FindProblem("a.psd", WithNumber(psd, layersStart + 4, 4, 100_000)).Should().Be($"The layers run past their section (at byte {layersStart + 4}).");
            var block = psd.AsSpan().IndexOf("8BIMFMsk"u8);
            FileStructure.FindProblem("a.psd", WithNumber(psd, block, 4, 0x3842494E)).Should().Be($"A block of extra information doesn't start right (at byte {block}).");
            FileStructure.FindProblem("a.psd", WithNumber(psd, block, 4, 0x38423634)).Should().BeNull("8B64 is a block's signature too");
            FileStructure.FindProblem("a.psd", WithNumber(psd, block + 8, 4, 100)).Should().Be($"A block of extra information runs past the layers (at byte {block}).");
            FileStructure.FindProblem("a.psd", WithNumber(WithNumber(psd, block + 8, 4, 2), block + 14, 2, 0)).Should().BeNull("the zeros after a block are padding");
            FileStructure.FindProblem("a.psd", WithNumber(psd, block - 4, 4, 100)).Should().Be("The mask of the layers runs past their section.");

            // A negative count of layers: the first channel holds the transparency
            FileStructure.FindProblem("a.psd", WithNumber(psd, record - 2, 2, unchecked((ushort)-2))).Should().BeNull();
            FileStructure.FindProblem("a.psd", WithNumber(WithNumber(psd, record - 2, 2, unchecked((ushort)-2)), record + 18 + 2, 4, 100_000)).Should().Be("The image data of layer 1 runs past the layers.");
            var firstSignature = psd.AsSpan((int)record).IndexOf("8BIMnorm"u8) + record;
            FileStructure.FindProblem("a.psd", WithNumber(psd, firstSignature + 12, 4, 100_000)).Should().Be("The record of layer 1 runs past the layers.");
        }

        [Test]
        public void ADamagedPhotoshopFileOfOtherKindsDoesnt()
        {
            // A PSB's longer lengths, and the layers of a file of 16 bits in their block
            var psb = TestPhotoshop.Psd(true, 16);
            FileStructure.FindProblem("a.psb", psb[..^10]).Should().StartWith("The rows of its merged image don't add up to the rest of the file: ");
            var layers = psb.AsSpan().IndexOf("8BIMLr16"u8);
            FileStructure.FindProblem("a.psb", WithNumber(psb, layers + 8 + 8 + 2 + 18 + 2, 8, 100_000)).Should().Be("The image data of layer 1 runs past the layers.");
            FileStructure.FindProblem("a.psb", WithNumber(psb, layers + 8 + 8 + 2 + 18 + 2, 8, ulong.MaxValue)).Should().Be("The image data of layer 1 runs past the layers.", "a length beyond any file doesn't wrap around");
            FileStructure.FindProblem("a.psb", WithNumber(psb, layers + 4, 4, BinaryPrimitives.ReadUInt32BigEndian("Lr32"u8))).Should().BeNull("a file of 32 bits has its layers in Lr32");
            FileStructure.FindProblem("a.psb", WithNumber(WithNumber(psb, layers + 4, 4, BinaryPrimitives.ReadUInt32BigEndian("Lr32"u8)), layers + 8 + 8 + 2 + 18 + 2, 8, 100_000)).Should().Be("The image data of layer 1 runs past the layers.");
            FileStructure.FindProblem("a.psb", WithNumber(psb, 14, 4, 300_001)).Should().Be("Its header is wrong.", "a PSB's height is 300,000 at most");
            FileStructure.FindProblem("a.psb", WithNumber(psb, 14, 4, 30_001)).Should().Be("The row lengths of its merged image run past the end.", "the height fits a PSB, but not its merged image");

            var raw = TestPhotoshop.Psd(false, 8, TestPhotoshop.ImageCompression.Raw, false);
            var expected = TestPhotoshop.Channels * TestPhotoshop.Height * TestPhotoshop.Width;
            FileStructure.FindProblem("a.psd", raw[..^1]).Should().Be($"Its merged image doesn't fit its size: it has {expected - 1} bytes, not {expected}.");
            FileStructure.FindProblem("a.psd", raw.Concat(new byte[] { 0 }).ToArray()).Should().Be($"Its merged image doesn't fit its size: it has {expected + 1} bytes, not {expected}.");
            var bitmap = TestPhotoshop.Psd(false, 1, TestPhotoshop.ImageCompression.Raw, false);
            FileStructure.FindProblem("a.psd", bitmap).Should().BeNull("a row of 6 pixels of 1 bit takes a byte");
            FileStructure.FindProblem("a.psd", bitmap[..^1]).Should().StartWith("Its merged image doesn't fit its size: ");

            var zip = TestPhotoshop.Psd(false, 16, TestPhotoshop.ImageCompression.Zip);
            FileStructure.FindProblem("a.psd", zip[..(int)(TestPhotoshop.MergedImageStart(zip, false) + 2)]).Should().Be("Its merged image has no data.");
            FileStructure.FindProblem("a.psd", WithNumber(zip, TestPhotoshop.MergedImageStart(zip, false), 2, 3)).Should().BeNull("ZIP with prediction");
        }

        [Test]
        public void APhotoshopFileIsCheckedByItsParts()
        {
            // It can be gigabytes, so it's never read whole: its parts are read from the file as its structure points to them
            FileStructure.IsCheckedByParts("a.PSD").Should().BeTrue();
            FileStructure.IsCheckedByParts("a.psb").Should().BeTrue();
            FileStructure.IsCheckedByParts("a.tif").Should().BeFalse();
            FileStructure.IsChecked("a.psd").Should().BeFalse("it isn't read whole");

            var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
            Directory.CreateDirectory(folder);
            try
            {
                FileInfo Saved(string name, byte[] bytes)
                {
                    var path = Path.Combine(folder, name);
                    File.WriteAllBytes(path, bytes);
                    return new FileInfo(path);
                }
                var psd = TestPhotoshop.Psd(true);
                FileStructure.FindProblemByParts(Saved("whole.psb", psd), out var otherFormat).Should().BeNull();
                otherFormat.Should().BeNull();
                FileStructure.FindProblemByParts(Saved("cut.psb", psd[..^10]), out otherFormat).Should().StartWith("The rows of its merged image don't add up ");
                otherFormat.Should().BeNull();
                FileStructure.FindProblemByParts(Saved("bitmap.psd", Encoding.ASCII.GetBytes("BM a bitmap")), out otherFormat).Should().Be("It doesn't start like a Photoshop file.");
                otherFormat.Should().BeNull("bytes that start like none of the checked formats are checked as the name says");

                // Another format's checks need the whole file in memory, which isn't read for a Photoshop file
                FileStructure.FindProblemByParts(Saved("scan.psd", Tiff(TiffCompression.None)[..20]), out otherFormat).Should().BeNull();
                otherFormat.Should().Be("It's a TIFF file, though its name ends in .psd.");
            }
            finally
            {
                Directory.Delete(folder, true);
            }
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

            var psd = TestPhotoshop.Psd();
            FileStructure.FindProblem("a.tif", psd).Should().BeNull();
            FileStructure.FindWrongEnding("a.tif", psd).Should().Be("It's a Photoshop file, though its name ends in .tif.");
            FileStructure.FindProblem("a.tif", psd[..^10]).Should().StartWith("It's a Photoshop file, though its name ends in .tif. The rows of its merged image ");
            FileStructure.FindProblem("a.psd", tiff).Should().BeNull();
            FileStructure.FindWrongEnding("a.psd", tiff).Should().Be("It's a TIFF file, though its name ends in .psd.");

            FileStructure.FindWrongEnding("a.psb", psd).Should().BeNull("a PSD named .psb is the same format");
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
