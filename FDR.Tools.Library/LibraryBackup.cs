using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Data.Sqlite;
using Newtonsoft.Json;

namespace FDR.Tools.Library
{
    // How the backup of the photo library stands, with times in UTC
    public sealed record LibraryBackupState(string Path)
    {
        // Of this library in this folder, null if none was made yet
        public DateTime? LastBackup { get; init; }

        // Whether something the user changed isn't in it
        public bool IsNeeded { get; init; }

        // Why the last try failed
        public string? Error { get; init; }

        // Whether that's why
        public bool IsLibraryDamaged { get; init; }

        // Whether the folder has a file that isn't of this library, so it isn't replaced, with what it tells
        public bool IsOfAnother { get; init; }

        public string? OtherComputer { get; init; }

        public DateTime? OtherMade { get; init; }
    }

    // The backup in the folder, to start a library from, and why that can't be done. Null for what it doesn't tell of itself, in UTC.
    public sealed record LibraryBackupFile(string Path)
    {
        public string? Problem { get; init; }

        public string? Computer { get; init; }

        public DateTime? Made { get; init; }
    }

    // What the Settings page tells of a folder while it's typed: why it can't be used now, and whether it would be lost with the library
    public sealed record LibraryBackupPlace(string? Problem, bool IsOnTheLibrarysDrive);

    // Keeps one copy of the library in a folder, best on another drive, for the texts, which can't be read from the photos again (see
    // docs/analysis.md, The backup copy)
    public sealed class LibraryBackup
    {
        public const string FileName = "library.backup.db";

        private const int PartSize = 1 << 20;

        // Read from the drive itself, not from what Windows keeps of it in memory. It needs places in memory and in the file, and
        // sizes, that are multiples of the drive's sectors.
        private const FileOptions NoBuffering = (FileOptions)0x20000000;
        private const int SectorSize = 4096;

        private readonly string libraryPath;
        private readonly string folder;

        public LibraryBackup(string libraryPath, string folder)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(libraryPath);
            ArgumentException.ThrowIfNullOrWhiteSpace(folder);
            this.libraryPath = libraryPath;
            this.folder = folder;
        }

        internal string Computer { get; init; } = Environment.MachineName;

        internal TimeProvider Clock { get; init; } = TimeProvider.System;

        internal TimeSpan TimeLimit { get; init; } = ConfigSync.TimeLimit;

        internal Func<string, bool> FolderExists { get; init; } = Directory.Exists;

        // Between the copy's writing and its reading back
        internal Action<string>? Written { get; init; }

        private DateTime Now => Clock.GetUtcNow().UtcDateTime;

        public string BackupPath => Path.Combine(folder, FileName);

        // What was done last, beside the library, as the folder may not be there now
        private string NotePath => libraryPath + ".backup.json";

        private sealed record Note(string Folder, string? LibraryID)
        {
            public DateTime? LastBackup { get; init; }

            public long Changes { get; init; }

            public string? Error { get; init; }

            public bool IsLibraryDamaged { get; init; }

            public DateTime? LookAgain { get; init; }

            public LibraryStamp? Another { get; init; }
        }

        // Of another folder or library it's worth nothing
        private Note NoteFor(string? libraryID)
        {
            try
            {
                if (JsonConvert.DeserializeObject<Note>(File.ReadAllText(NotePath)) is { } note && note.LibraryID == libraryID && ConfigService.PathsAreSame(note.Folder ?? "", folder)) return note;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
            {
                // Then a backup more is made
            }
            return new Note(folder, libraryID);
        }

        private void Save(Note note) => Common.WriteThroughAHiddenFile(NotePath, new UTF8Encoding(false).GetBytes(JsonConvert.SerializeObject(note, Formatting.Indented)));

        public LibraryBackupPlace Place()
        {
            var root = Path.GetPathRoot(folder);
            return new LibraryBackupPlace(ProblemOfTheFolder(), root != null && ConfigService.PathsAreSame(root, Path.GetPathRoot(libraryPath) ?? ""));
        }

        private string? ProblemOfTheFolder()
        {
            var (isThere, reason) = TimedLook.At(() => FolderExists(folder), TimeLimit);
            return reason ?? (isThere ? null : $"the folder {folder} isn't there");
        }

        // A save makes a backup only once a day, as it takes time
        public static bool IsDueAfterASave(LibraryBackupState state) => IsDueAfterASave(state, DateTime.UtcNow);

        internal static bool IsDueAfterASave(LibraryBackupState state, DateTime now)
        {
            ArgumentNullException.ThrowIfNull(state);
            return state.LastBackup is not { } last || now - last > TimeSpan.FromDays(1);
        }

        // Null while there's no library, or none with pictures
        public LibraryBackupState? State() => LibraryDatabase.Read(libraryPath, library => library.HasPictures ? StateOf(library) : null);

        private LibraryBackupState StateOf(LibraryDatabase library)
        {
            var note = NoteFor(library.InfoOf(LibraryDatabase.LibraryID));
            return new LibraryBackupState(BackupPath)
            {
                LastBackup = note.LastBackup, IsNeeded = note.LastBackup == null || note.Changes != library.ChangesOfTheUser, Error = note.Error, IsLibraryDamaged = note.IsLibraryDamaged,
                IsOfAnother = note.Another != null, OtherComputer = note.Another?.Computer, OtherMade = note.Another?.Made
            };
        }

        // Makes the backup, if one is needed and is due by its state; how it went is in the state then. The old one is replaced only by a
        // whole one, and one of another library only if the user wants that. Nothing while another program is making it.
        public void Make(Predicate<LibraryBackupState> isDue, bool withReplacingAnother, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(isDue);
            LibraryDatabase.ReadAsItIs(libraryPath, library =>
            {
                if (library.HasPictures) Make(library, isDue, withReplacingAnother, token);
                return true;
            });
        }

        // A library of an earlier version gets a new structure when it's opened the next time. Its backup should have all that's in it
        // before that.
        public void MakeBeforeTheStructureChanges(Predicate<LibraryBackupState> isDue, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(isDue);
            LibraryDatabase.ReadAsItIs(libraryPath, library =>
            {
                if (library.IsOfAnEarlierVersion && library.HasPictures) Make(library, isDue, false, token);
                return true;
            });
        }

        private void Make(LibraryDatabase library, Predicate<LibraryBackupState> isDue, bool withReplacingAnother, CancellationToken token)
        {
            using var making = TakeLockIfFree();
            if (making == null) return;
            var note = NoteFor(library.GiveID());
            // A folder that couldn't be reached isn't tried again for a while, unless the user asks for it
            if (!withReplacingAnother && (note.LookAgain > Now || StateOf(library) is var state && (!state.IsNeeded || !isDue(state)))) return;
            note = note with { Error = null, IsLibraryDamaged = false, LookAgain = null, Another = null };
            try
            {
                if (ConfigService.PathsAreSame(BackupPath, libraryPath)) throw new IOException("it's the library itself");
                if (ProblemOfTheFolder() is { } problem) note = note with { Error = $"The backup folder couldn't be reached: {problem}.", LookAgain = Now + ConfigSync.Pause };
                else if (!withReplacingAnother && File.Exists(BackupPath) && LibraryDatabase.StampOf(BackupPath) is var there && !MayReplace(there, library)) note = note with { Another = there ?? new LibraryStamp(null, null, null) };
                else note = note with { Changes = Copy(library, token), LastBackup = Now };
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or SqliteException)
            {
                var isLibraryDamaged = exception is DamagedLibraryException || exception is SqliteException error && LibraryDatabase.TellsOfDamage(error);
                note = note with { Error = $"The backup couldn't be made: {(isLibraryDamaged ? "the library is damaged" : exception.Message.TrimEnd('.'))}.", IsLibraryDamaged = isLibraryDamaged };
            }
            Save(note);
        }

        // For one program at a time
        internal static FileStream TakeLock(string libraryPath, string messageIfTaken) => LibraryLock.Take(libraryPath + ".backup", messageIfTaken);

        private FileStream? TakeLockIfFree()
        {
            try
            {
                return TakeLock(libraryPath, "");
            }
            catch (IOException)
            {
                return null;
            }
        }

        // The backup this library made on this computer, or the one of the library it was copied from. So of the libraries that came from
        // the same backup, only the first one goes on with it.
        private bool MayReplace(LibraryStamp? there, LibraryDatabase library)
        {
            if (there?.LibraryID == null) return false;
            if (there.LibraryID == library.InfoOf(LibraryDatabase.CameFrom)) return true;
            return there.LibraryID == library.InfoOf(LibraryDatabase.LibraryID) && string.Equals(there.Computer, Computer, StringComparison.OrdinalIgnoreCase);
        }

        // Made on this computer first, so the state of one moment doesn't have to wait for a slow folder. Returns the number of the user's
        // changes in it.
        private long Copy(LibraryDatabase library, CancellationToken token)
        {
            var (copyPath, writtenPath) = (libraryPath + ".backup.tmp", BackupPath + ".tmp");
            try
            {
                File.Delete(copyPath);
                if (!library.CopyTo(copyPath, [(LibraryDatabase.BackupComputer, Computer), (LibraryDatabase.BackupTime, LibraryDatabase.TextOf(Now))])) throw new DamagedLibraryException("The library is damaged.");
                var changes = LibraryDatabase.ReadAsItIs(copyPath, copy => copy.ChangesOfTheUser);

                var hash = Write(copyPath, writtenPath, token);
                Written?.Invoke(writtenPath);
                if (!HashOnTheDrive(writtenPath, token).AsSpan().SequenceEqual(hash)) throw new IOException("what was written into the folder can't be read back the same");
                ConfigService.MoveOver(writtenPath, BackupPath);
                return changes;
            }
            finally
            {
                foreach (var path in new[] { copyPath, copyPath + "-journal", writtenPath }) DeleteIfPossible(path);
            }
        }

        // Null if the folder has none
        public LibraryBackupFile? Find()
        {
            var file = new LibraryBackupFile(BackupPath);
            if (ProblemOfTheFolder() is { } problem) return file with { Problem = $"The backup folder couldn't be reached: {problem}." };
            if (!File.Exists(BackupPath)) return null;
            try
            {
                if (LibraryDatabase.StampOf(BackupPath) is not { } stamp) return file with { Problem = $"{BackupPath} isn't a photo library, or it's damaged." };
                if (stamp.IsOfANewerVersion) return file with { Problem = $"{BackupPath} was made by a newer version of the program, which this one can't open." };
                return file with { Computer = stamp.Computer, Made = stamp.Made };
            }
            catch (IOException exception)
            {
                return file with { Problem = exception.Message };
            }
        }

        // Makes a library of the backup. It's one of its own, which goes on with the backup it came from.
        internal void CopyBack(string path)
        {
            if (Find() is not { } found) throw new FileNotFoundException($"{BackupPath} isn't there anymore.");
            if (found.Problem != null) throw new InvalidDataException(found.Problem);
            Write(BackupPath, path, CancellationToken.None);
            try
            {
                var isWhole = LibraryDatabase.Read(path, library =>
                {
                    if (library.IsDamagedBy("integrity_check")) return false;
                    library.InTransaction(() =>
                    {
                        library.SaveInfo(LibraryDatabase.CameFrom, library.InfoOf(LibraryDatabase.LibraryID));
                        library.SaveInfo(LibraryDatabase.LibraryID, LibraryDatabase.NewID());
                        foreach (var name in new[] { LibraryDatabase.BackupComputer, LibraryDatabase.BackupTime }) library.SaveInfo(name, null);
                    });
                    return true;
                });
                if (!isWhole) throw new DamagedLibraryException("");
            }
            catch (DamagedLibraryException exception)
            {
                throw new InvalidDataException($"The backup {BackupPath} is damaged, so the library can't be started from it.", exception);
            }
        }

        // The next backup writes over it otherwise
        private static void DeleteIfPossible(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }

        // Returns the hash of what was read
        private static byte[] Write(string path, string writtenPath, CancellationToken token)
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan);
            using var target = new FileStream(writtenPath, FileMode.Create, FileAccess.Write, FileShare.None, 1);
            var part = new byte[PartSize];
            while (source.Read(part) is > 0 and var read)
            {
                token.ThrowIfCancellationRequested();
                hash.AppendData(part, 0, read);
                target.Write(part, 0, read);
            }
            target.Flush(true);
            return hash.GetHashAndReset();
        }

        private static byte[] HashOnTheDrive(string path, CancellationToken token)
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, OperatingSystem.IsWindows() ? NoBuffering : FileOptions.None);
            var memory = GC.AllocateUninitializedArray<byte>(PartSize + SectorSize, true);
            var start = (int)(-Marshal.UnsafeAddrOfPinnedArrayElement(memory, 0).ToInt64() & (SectorSize - 1));
            for (long read = 0; ;)
            {
                token.ThrowIfCancellationRequested();
                var part = memory.AsSpan(start, PartSize);
                var length = RandomAccess.Read(file, part, read);
                hash.AppendData(part[..length]);
                read += length;
                // Only the file's last part is shorter
                if (length < PartSize) return hash.GetHashAndReset();
            }
        }
    }
}
