using MetadataExtractor;
using System;
using System.Collections.Generic;
using System.IO;

namespace FDR.Tools.Library
{
    public class ExifFile
    {
        public ExifFile(FileInfo file)
        {
            FileInfo = file;
            OriginalFullName = file.FullName;
            OriginalName = file.Name;
            CreationTimeUtc = file.CreationTimeUtc;
            CreationTime = file.CreationTime;
            LastWriteTimeUtc = file.LastWriteTimeUtc;
            LastWriteTime = file.LastWriteTime;
        }

        // A file whose shooting time is known already, e.g. kept by a waiting import (see WaitingImportFile), so its EXIF isn't
        // read again
        internal ExifFile(FileInfo file, DateTime exifTime, TimeSpan exifSubSecond) : this(file)
        {
            _ExifTime = exifTime;
            _ExifSubSecond = exifSubSecond;
            _IsExifLoaded = true;
        }

        public FileInfo FileInfo { get; private set; }

        public string FullName => FileInfo.FullName;

        public readonly string OriginalFullName;

        public string Name => FileInfo.Name;

        public readonly string OriginalName;

        public string Extension => FileInfo.Extension;

        public string? DirectoryName => FileInfo.DirectoryName;

        public DirectoryInfo? Directory => FileInfo.Directory;

        public readonly DateTime CreationTimeUtc;

        public readonly DateTime CreationTime;

        public readonly DateTime LastWriteTimeUtc;

        public readonly DateTime LastWriteTime;

        DateTime _ExifTime;
        // The shooting time, in whole seconds as EXIF keeps it, and a phone's video its own clock time (see QuickTimeDate);
        // without one the file's older date
        public DateTime ExifTime
        {
            get
            {
                LoadExif();
                return _ExifTime;
            }
        }

        TimeSpan _ExifSubSecond;
        // The fraction of a second the camera writes in a tag of its own next to the shooting time, or 0 without one: whole
        // seconds can't order the frames of a burst. Read with the shooting time, from the same read.
        public TimeSpan ExifSubSecond
        {
            get
            {
                LoadExif();
                return _ExifSubSecond;
            }
        }

        private bool _IsExifLoaded = false;
        public bool IsExifLoaded => _IsExifLoaded;

        private void LoadExif()
        {
            if (_IsExifLoaded) return;

            IEnumerable<MetadataExtractor.Directory>? directories = null;
            try
            {
                directories = ImageMetadataReader.ReadMetadata(FullName);
            }
            catch { }

            _ExifTime = Common.GetShootingTime(FullName, directories) ?? (CreationTime < LastWriteTime ? CreationTime : LastWriteTime);
            _ExifSubSecond = Common.GetExifSubSecond(directories);
            _IsExifLoaded = true;
        }

        public bool Exists => FileInfo.Exists;

        // Copies the file to a new one, which it then is (see WriteAndSwitchTo)
        public void CopyAndSwitchTo(string dest)
        {
            CopyAndSwitchTo(dest, null);
        }

        // Copies the file as it streams by, in large chunks, each also fed to the hasher if there's one, so the file is read once
        internal void CopyAndSwitchTo(string dest, HashFile.ChunkHasher? hasher)
        {
            WriteAndSwitchTo(dest, output =>
            {
                using var input = Common.OpenReadSequential(FileInfo);
                var buffer = new byte[CopyChunkLength];
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    output.Write(buffer, 0, read);
                    hasher?.Append(buffer, read);
                }
            });
        }

        private const int CopyChunkLength = 1024 * 1024;

        // Writes the file's bytes, read already, to a new file, which it then is
        public void WriteAndSwitchTo(string dest, byte[] bytes)
        {
            ArgumentNullException.ThrowIfNull(bytes);
            WriteAndSwitchTo(dest, output => output.Write(bytes));
        }

        // Every copy is made alike, whether it's written as it streams or from bytes read already: a new file (an existing one
        // isn't overwritten) with the file's creation and modification dates, set on the open file once it's written, which saves
        // two requests on the NAS, and its read-only and hidden marks, as a copy takes them
        private void WriteAndSwitchTo(string dest, Action<FileStream> write)
        {
            var marks = FileInfo.Attributes & (FileAttributes.ReadOnly | FileAttributes.Hidden);
            using (var output = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None, 0))
            {
                write(output);
                output.Flush();
                File.SetCreationTimeUtc(output.SafeFileHandle, CreationTimeUtc);
                File.SetLastWriteTimeUtc(output.SafeFileHandle, LastWriteTimeUtc);
            }
            if (marks != 0) File.SetAttributes(dest, File.GetAttributes(dest) | marks);
            FileInfo = new FileInfo(dest);
        }

        // Moves the file; the list that holds it follows, as its FileInfo is the moved one. Where a file is to go is the business
        // of the run that moves it (see Rename's plan): the file keeps only facts about itself, so nothing of a run is left on
        // it for the next one (item 27).
        public void MoveTo(string location)
        {
            FileInfo.MoveTo(location);
        }

        public void Delete()
        {
            FileInfo.Delete();
        }
    }

}
