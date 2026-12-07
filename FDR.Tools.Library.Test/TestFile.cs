using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp;
using AwesomeAssertions;

namespace FDR.Tools.Library.Test
{
    public class TestFile
    {
        public TestFile() { Created = DateTime.Now; Modified = Created; Exif = Created; }

        public bool Keep = true;
        public bool Create = true;
        public DateTime Created;
        public DateTime Modified;
        public DateTime Exif;
        public string SourceFolder = null!;
        public string SourceName = null!;
        public string DestFolder = null!;
        public string DestName = null!;
        public int Width = 200;
        public int Height = 200;

        public string Name { get { return DestName; } }

        public string GetSourcePath() => System.IO.Path.Combine(SourceFolder, SourceName);

        public string GetDestPath() => System.IO.Path.Combine(DestFolder, DestName);

        public string GetPath() => GetDestPath();

        public void CreateJpgFile()
        {
            using (var image = new Image<Argb32>(Width, Height))
            {
                const string EXIF_DATE_FORMAT = "yyyy:MM:dd HH:mm:ss";
                // ImageSharp 4 doesn't accept an empty profile, so it's filled before it's assigned
                var exifProfile = new ExifProfile();
                exifProfile.SetValue(ExifTag.DateTime, Exif.ToString(EXIF_DATE_FORMAT));
                exifProfile.SetValue(ExifTag.DateTimeOriginal, Exif.ToString(EXIF_DATE_FORMAT));
                exifProfile.SetValue(ExifTag.DateTimeDigitized, Exif.ToString(EXIF_DATE_FORMAT));
                // The fraction of a second, in hundredths as a Canon writes it, when the time has one (a burst)
                if (Exif.Millisecond != 0) exifProfile.SetValue(ExifTag.SubsecTimeOriginal, (Exif.Millisecond / 10).ToString("00"));
                image.Metadata.ExifProfile = exifProfile;
                image.SaveAsJpeg(GetSourcePath());
                File.SetCreationTime(GetSourcePath(), Created);
                File.SetLastWriteTime(GetSourcePath(), Modified);
            }
        }

        // A .jpg in any letter case is made a JPG image, and checked as one (see ValidateContent); the other files hold a text
        public static bool IsJpg(string path)
        {
            return string.Equals(Path.GetExtension(path), ".jpg", StringComparison.OrdinalIgnoreCase);
        }

        public void CreateFile()
        {
            if (!Directory.Exists(Path.GetDirectoryName(GetSourcePath()))) Directory.CreateDirectory(Path.GetDirectoryName(GetSourcePath())!);
            if (IsJpg(GetSourcePath()))
                CreateJpgFile();
            else
            {
                File.WriteAllBytes(GetSourcePath(), WholeFileWithText(Path.GetExtension(GetSourcePath()), GetSourcePath()));
                File.SetCreationTime(GetSourcePath(), Created);
                File.SetLastWriteTime(GetSourcePath(), Modified);
            }
        }

        // A file holding the text, which tells which file it is (see ValidateContent). A RAW format FDR checks gets the least of
        // its structure around the text, so Hash and Verify take it for whole: an empty TIFF directory (a TIF, or a RAW of the
        // TIFF format, see RawContent.FormatOf), an ftyp box and the text in a free box (CR3), or a heap with an empty table (CRW).
        public static byte[] WholeFileWithText(string extension, string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            if (extension.ToLowerInvariant() is ".tif" or ".tiff" || RawContent.FormatOf(extension) == RawFormat.Tiff)
            {
                byte[] tiff = [(byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0, 0, 0, 0, 0, 0, 0];
                return tiff.Concat(bytes).ToArray();
            }
            switch (extension.ToLowerInvariant())
            {
                case ".cr3":
                    var ftyp = new byte[20];
                    BinaryPrimitives.WriteUInt32BigEndian(ftyp.AsSpan(0, 4), 20);
                    Encoding.ASCII.GetBytes("ftypcrx ").CopyTo(ftyp, 4);
                    var free = new byte[8];
                    BinaryPrimitives.WriteUInt32BigEndian(free.AsSpan(0, 4), (uint)(8 + bytes.Length));
                    Encoding.ASCII.GetBytes("free").CopyTo(free, 4);
                    return ftyp.Concat(free).Concat(bytes).ToArray();
                case ".crw":
                    var header = new byte[26];
                    header[0] = (byte)'I';
                    header[1] = (byte)'I';
                    BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(2, 4), 26);
                    Encoding.ASCII.GetBytes("HEAPCCDR").CopyTo(header, 6);
                    var table = new byte[6];
                    BinaryPrimitives.WriteUInt32LittleEndian(table.AsSpan(2, 4), (uint)bytes.Length);
                    return header.Concat(bytes).Concat(table).ToArray();
                default:
                    return bytes;
            }
        }
    }

    public class TestFiles : List<TestFile>
    {
        public FileInfo Add(string folder, string name, bool keep = true)
        {
            var tf = new TestFile() { Keep = keep, Create = true, SourceFolder = folder, DestFolder = folder, SourceName = name, DestName = name };
            base.Add(tf);
            return new FileInfo(tf.GetSourcePath());
        }

        public FileInfo Add(string sourceFolder, string sourceName, string destFolder, string destName, DateTime? date = null, int? width = 200, int? height = 200)
        {
            return this.Add(sourceFolder, sourceName, destFolder, destName, date, date, date, width, height);
        }

        public FileInfo Add(string sourceFolder, string sourceName, string destFolder, string destName, DateTime? created, DateTime? modified, DateTime? exif, int? width = 200, int? height = 200)
        {
            var tf = new TestFile();
            tf.Keep = true;
            tf.Create = true;
            tf.SourceFolder = sourceFolder;
            tf.SourceName = sourceName;
            tf.DestFolder = destFolder;
            tf.DestName = destName;
            if (created != null) tf.Created = created.Value;
            if (modified != null) tf.Modified = modified.Value;
            if (exif != null) tf.Exif = exif.Value;
            if (width != null) tf.Width = width.Value;
            if (height != null) tf.Height = height.Value;
            base.Add(tf);
            return new FileInfo(tf.GetSourcePath());
        }

        public void CreateFiles()
        {
            this.Where(f => f.Create).ToList().ForEach(f => f.CreateFile());
        }

        public void DeleteSourceFiles()
        {
            this.ToList().ForEach(f =>
            {
                if (File.Exists(f.GetSourcePath())) File.Delete(f.GetSourcePath());
            });
        }

        public void ValidateSource()
        {
            this.ForEach(f => File.Exists(f.GetSourcePath()).Should().BeTrue(f.Name));
        }

        public void ValidateExistance()
        {
            this.ForEach(f => File.Exists(f.GetDestPath()).Should().Be(f.Keep, f.Name));
        }

        public void ValidateContent()
        {
            this.Where(f => !TestFile.IsJpg(f.GetSourcePath())).ToList().ForEach(f => File.ReadAllText(f.GetDestPath()).Should().Contain(f.GetSourcePath(), f.Name));
        }

        public void ValidateImageSize(int width, int height)
        {
            this.ForEach(f =>
            {
                var info = Image.Identify(f.GetDestPath());
                info.Should().NotBeNull(f.Name);
                info.Width.Should().Be(width, f.Name);
                info.Height.Should().Be(height, f.Name);
                info.Metadata.ExifProfile.Should().BeNull(f.Name);
            });
        }

        public void Validate()
        {
            ValidateExistance();
            ValidateContent();
        }
    }
}
