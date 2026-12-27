using System.IO;
using Microsoft.Data.Sqlite;

namespace FDR.Tools.Library
{
    internal static class LibraryCopy
    {
        // Written under a temporary name and checked first, so the name never points to half a library. The copy is a library of its
        // own, which may go on with the backup of the one it came from (see LibraryBackup). False if there's no library to copy.
        public static bool Make(string libraryPath, string path)
        {
            using var library = LibraryDatabase.OpenToRead(libraryPath);
            if (library == null) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporaryPath = ConfigService.TemporaryPathOf(path);
            try
            {
                if (library.CopyTo(temporaryPath, [(LibraryDatabase.LibraryID, LibraryDatabase.NewID()), (LibraryDatabase.CameFrom, library.InfoOf(LibraryDatabase.LibraryID))]) is string error) throw new InvalidDataException($"The library {libraryPath} is damaged, so it wasn't copied: {error}");
                File.Move(temporaryPath, path, false);
                return true;
            }
            catch (SqliteException exception)
            {
                throw new IOException($"The library can't be copied to {path}: {exception.Message}", exception);
            }
            finally
            {
                foreach (var leftover in new[] { temporaryPath, temporaryPath + "-journal" })
                    if (File.Exists(leftover)) File.Delete(leftover);
            }
        }
    }
}
