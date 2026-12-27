using System;
using System.Globalization;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    // A photo library with one folder, filled without photos
    public abstract class LibraryTestBase : TempFolderTestBase
    {
        protected const string Camera = "Canon EOS R5";

        private protected LibraryDatabase database = null!;

        protected string LibraryPath => Path.Combine(tempFolderPath, "library.db");

        public override void SetUp()
        {
            base.SetUp();
            database = LibraryDatabase.Open(LibraryPath);
            database.InTransaction(() => database.AddRoot("<library>/Photos"));
        }

        [TearDown]
        public void CloseTheLibrary() => database.Dispose();

        protected static DateTime? TimeOf(string? time) => time == null ? null : DateTime.Parse(time.Length > 13 ? time : "2024-05-17T" + time, CultureInfo.InvariantCulture);

        // A picture with its files as "folder/name", with what's special about each after a "|": its own time, "#" and its hash,
        // "size" and its size, "modified" or "missing" and the day
        protected void Add(string id, string? time, params string[] files) => AddWith(id, new PhotoInfo() { Captured = TimeOf(time), Camera = Camera, Width = 6000, Height = 4000 }, files);

        private protected void AddWith(string id, PhotoInfo info, params string[] files) => database.InTransaction(() =>
        {
            database.Save(new LibraryPicture(id) { Info = info });
            foreach (var parts in files.Select(file => file.Split('|')))
            {
                var above = parts[0].LastIndexOf('/');
                var file = new LibraryFile() { PictureID = id, RootID = 1, Folder = above < 0 ? "" : parts[0][..above], Name = parts[0][(above + 1)..], Size = 1000 };
                foreach (var special in parts.Skip(1))
                    if (special.StartsWith('#')) file.Hash = special;
                    else if (special.StartsWith("size ")) file.Size = long.Parse(special[5..], CultureInfo.InvariantCulture);
                    else if (special.StartsWith("modified ")) file.Modified = DateTime.Parse(special[9..], CultureInfo.InvariantCulture);
                    else if (special.StartsWith("missing ")) file.MissingSince = DateTime.Parse(special[8..], CultureInfo.InvariantCulture);
                    else file.Captured = TimeOf(special);
                database.Save(file);
            }
        });
    }
}
