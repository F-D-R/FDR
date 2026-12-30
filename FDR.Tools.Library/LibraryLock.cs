using System;
using System.IO;

namespace FDR.Tools.Library
{
    // Only one change of the library at a time, by an update or by hand, also by another program: an update works on what it read
    // at its start
    internal static class LibraryLock
    {
        public const string IsBeingUpdated = "The library is being updated. Try it again when that's done.";

        private static string PathOf(string libraryPath) => libraryPath + ".lock";

        public static FileStream Take(string libraryPath, string messageIfTaken)
        {
            try
            {
                // Right after the lock before its file can still be there
                return ConfigLock.WhileBeingDeleted(() => new FileStream(PathOf(libraryPath), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose));
            }
            catch (IOException exception) when (Directory.Exists(Path.GetDirectoryName(libraryPath)))
            {
                throw new IOException(messageIfTaken, exception);
            }
        }

        public static bool IsTaken(string libraryPath)
        {
            if (!File.Exists(PathOf(libraryPath))) return false;
            try
            {
                using var file = new FileStream(PathOf(libraryPath), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                return false;
            }
            catch (Exception exception) when (exception is FileNotFoundException or UnauthorizedAccessException)
            {
                // Given back meanwhile, so it's gone or still being deleted
                return false;
            }
            catch (IOException)
            {
                return true;
            }
        }
    }
}
