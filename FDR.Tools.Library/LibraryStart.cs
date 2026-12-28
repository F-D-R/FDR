using System;
using System.Globalization;
using System.IO;
using System.Threading;

namespace FDR.Tools.Library
{
    public enum LibraryCondition { NotThere, WithoutPictures, Damaged, Works }

    public sealed class DamagedLibraryException : IOException
    {
        public DamagedLibraryException(string message, Exception? innerException = null) : base(message, innerException)
        {
        }
    }

    // Gives the user a library to go on with when there's none, or it's damaged: from its backup, or an empty one. What was there is kept
    // under another name.
    public sealed class LibraryStart
    {
        private readonly string libraryPath;
        private readonly LibraryBackup? backup;

        public LibraryStart(string libraryPath, LibraryBackup? backup)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(libraryPath);
            this.libraryPath = libraryPath;
            this.backup = backup;
        }

        internal TimeProvider Clock { get; init; } = TimeProvider.System;

        public LibraryCondition ConditionBy(LibraryCache cache)
        {
            ArgumentNullException.ThrowIfNull(cache);
            return WithTheBackupsFinding(cache.ConditionOf(libraryPath));
        }

        // The backup checks more than the library's condition does, as it has the time
        private LibraryCondition WithTheBackupsFinding(LibraryCondition condition) => condition == LibraryCondition.Works && backup?.State() is { IsLibraryDamaged: true } ? LibraryCondition.Damaged : condition;

        // An update makes a library if there's none, and the user could notice only later that the texts aren't in it
        public void CheckBeforeAnUpdate()
        {
            backup?.MakeBeforeTheStructureChanges(_ => true, CancellationToken.None);
            using (var library = LibraryDatabase.OpenToRead(libraryPath))
                if (library != null) return;
            if (backup?.Find() is not { } found) return;
            throw new InvalidDataException(found.Problem == null
                ? $"There's no library at {libraryPath}, but there's a backup of one: {found.Path}{MadeOf(found)}. The web's Library page can start the library from it, or start an empty one."
                : $"There's no library at {libraryPath}, and it can't be started from its backup now. {found.Problem} The web's Library page can start an empty one.");
        }

        private static string MadeOf(LibraryBackupFile found) => found.Made is { } made ? $", made on the computer {found.Computer} at {made.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}" : "";

        // Both return where the file that was there is now, null if there was none
        public string? FromTheBackup() => Start(path => (backup ?? throw new InvalidDataException("The library has no backup folder.")).CopyBack(path));

        public string? Empty() => Start(path => LibraryDatabase.Open(path).Dispose());

        private string? Start(Action<string> make)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(libraryPath)!);
            using var changing = LibraryLock.Take(libraryPath, LibraryLock.IsBeingUpdated);
            using var backingUp = LibraryBackup.TakeLock(libraryPath, "The backup of the library is being made. Try it again when that's done.");
            if (WithTheBackupsFinding(LibraryDatabase.ConditionOf(libraryPath)) == LibraryCondition.Works) throw new InvalidDataException("The library works, so it isn't replaced. Reload the page.");

            var newPath = ConfigService.TemporaryPathOf(libraryPath);
            try
            {
                make(newPath);
                return PutInItsPlace(newPath);
            }
            finally
            {
                foreach (var leftover in new[] { newPath, JournalOf(newPath) }) File.Delete(leftover);
            }
        }

        // What SQLite would finish or take back in the library when it's opened next. It would damage another file with the library's name.
        private static string JournalOf(string path) => path + "-journal";

        private string? PutInItsPlace(string newPath)
        {
            var isThere = File.Exists(libraryPath);
            var keptPath = $"{libraryPath}.replaced-{Clock.GetLocalNow().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}";
            Move(libraryPath, keptPath);
            try
            {
                Move(JournalOf(libraryPath), JournalOf(keptPath));
                File.Move(newPath, libraryPath, false);
            }
            catch
            {
                Move(keptPath, libraryPath);
                Move(JournalOf(keptPath), JournalOf(libraryPath));
                throw;
            }
            return isThere ? keptPath : null;
        }

        private static void Move(string path, string newPath)
        {
            if (File.Exists(path)) File.Move(path, newPath, false);
        }
    }
}
