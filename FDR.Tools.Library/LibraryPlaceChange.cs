using System;
using System.IO;

namespace FDR.Tools.Library
{
    public enum LibraryPlaceChangeType { SamePlace, UsesTheLibraryThere, CopiesTheLibrary, NoLibraryYet }

    // Done before the setting is saved, as the program would start an empty library at a place without one. A library that's there is
    // used as it is, and the one left behind stays.
    public sealed class LibraryPlaceChange : IDisposable
    {
        private readonly FileStream? changing;
        private readonly string? copyPath;
        private bool isKept;

        private LibraryPlaceChange(LibraryPlaceChangeType type, FileStream? changing, string? copyPath)
        {
            Type = type;
            this.changing = changing;
            this.copyPath = copyPath;
        }

        public LibraryPlaceChangeType Type { get; }

        // No path for a setting that can't be read
        public static LibraryPlaceChangeType TypeOf(string? path, string newPath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(newPath);
            if (path != null && ConfigService.PathsAreSame(path, newPath)) return LibraryPlaceChangeType.SamePlace;
            if (File.Exists(newPath)) return LibraryPlaceChangeType.UsesTheLibraryThere;
            return File.Exists(path) ? LibraryPlaceChangeType.CopiesTheLibrary : LibraryPlaceChangeType.NoLibraryYet;
        }

        internal static LibraryPlaceChange Prepare(string? path, string newPath)
        {
            var type = TypeOf(path, newPath);
            if (type == LibraryPlaceChangeType.SamePlace) return new LibraryPlaceChange(type, null, null);

            // Held until the setting is saved, so no update goes on in the library left behind
            var changing = File.Exists(path) ? LibraryLock.Take(path, LibraryLock.IsBeingUpdated) : null;
            try
            {
                if (type == LibraryPlaceChangeType.UsesTheLibraryThere)
                    CheckTheLibraryAt(newPath);
                else if (type == LibraryPlaceChangeType.CopiesTheLibrary && !LibraryCopy.Make(path!, newPath))
                    type = LibraryPlaceChangeType.NoLibraryYet;
                return new LibraryPlaceChange(type, changing, type == LibraryPlaceChangeType.CopiesTheLibrary ? newPath : null);
            }
            catch
            {
                changing?.Dispose();
                throw;
            }
        }

        private static void CheckTheLibraryAt(string path)
        {
            try
            {
                using (LibraryDatabase.OpenToRead(path) ?? throw new InvalidDataException($"{path} isn't a photo library. It's left as it is.")) { }
            }
            catch (DamagedLibraryException exception)
            {
                throw new InvalidDataException($"{path} isn't a photo library, or it's damaged. It's left as it is.", exception);
            }
        }

        // Once the setting is saved
        internal void Keep() => isKept = true;

        public void Dispose()
        {
            if (!isKept && copyPath != null) File.Delete(copyPath);
            changing?.Dispose();
        }
    }
}
