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

        public FileInfo FileInfo { get; private set; }

        public string FullName => FileInfo.FullName;

        public readonly string OriginalFullName;

        public string Name => FileInfo.Name;

        public readonly string OriginalName;

        public string Extension => FileInfo.Extension;

        public string? DirectoryName => FileInfo.DirectoryName;

        public DirectoryInfo? Directory => FileInfo.Directory;

        string? _NewLocation;
        public string? NewLocation
        {
            get { return _NewLocation; }
            set
            {
                if (string.Compare(value, FullName, false) != 0)
                    _NewLocation = value;
            }
        }

        public bool NewLocationSpecified => !string.IsNullOrWhiteSpace(NewLocation);

        public readonly DateTime CreationTimeUtc;

        public readonly DateTime CreationTime;

        public readonly DateTime LastWriteTimeUtc;

        public readonly DateTime LastWriteTime;

        DateTime _ExifTime;
        // The shooting time, in whole seconds as EXIF keeps it; without one the file's older date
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

            _ExifTime = Common.GetExifDate(directories) ?? (CreationTime < LastWriteTime ? CreationTime : LastWriteTime);
            _ExifSubSecond = Common.GetExifSubSecond(directories);
            _IsExifLoaded = true;
        }

        public bool Exists => FileInfo.Exists;

        public void CopyAndSwitchTo(string dest)
        {
            FileInfo = FileInfo.CopyTo(dest);
        }

        public void MoveToNewLocation()
        {
            if (NewLocationSpecified)
            {
                FileInfo.MoveTo(NewLocation!);
                NewLocation = null;
            }
        }

        public void Delete()
        {
            FileInfo.Delete();
        }
    }

}
