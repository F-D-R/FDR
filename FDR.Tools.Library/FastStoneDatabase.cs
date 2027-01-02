using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Data.Sqlite;

namespace FDR.Tools.Library
{
    // FastStone Image Viewer's database, FSIV.db, an SQLite file in which FastStone keeps each folder it has opened (FolderList) and
    // a row for each of its files (FileList), with the file's marks, the tag (isTag) and a rating of 1 to 5 (ratings), by the
    // folder's path in capitals with a backslash at the end and the file's name in capitals. Opened only while FastStone is
    // closed, as it locks the database for itself while it runs; the layout of version 10 (DBSettings), any other refused.
    // Windows only, as FastStone is: SQLite is Windows' own (winsqlite3), so no SQLite of its own comes with the program.
    internal sealed class FastStoneDatabase : IDisposable
    {
        internal const string ProgramName = "FSViewer";
        internal const int KnownVersion = 10;

        // The columns Measure reads or writes, and those of a bare row it adds, as FastStone adds one itself for a file it hasn't read
        // yet: its name, the tag and the rating, the rest 0, filled in by FastStone on its next visit
        private static readonly string[] BareRowColumns = ["itemNO", "isFolder", "XP_rating", "fileTime", "exifTime", "fileSize", "width", "height", "pages", "imageType", "imgSize1", "imgSize2"];
        private static readonly (string Table, string[] Columns)[] ColumnsUsed =
        [
            ("DBSettings", ["version"]),
            ("FolderList", ["folderID", "folderName", "lastAccess"]),
            ("FileList", ["ID", "folderID", "fileName", "isTag", "ratings", .. BareRowColumns]),
        ];

        // Why the marks can't be set: FastStone open, its database locked by it, or a database Measure doesn't know
        internal sealed class UnavailableException(string message, bool open) : IOException(message)
        {
            internal bool Open { get; } = open;
        }

        // A file's row: its ID and its marks
        internal sealed record Row(long ID, FastStone.Marks Marks);

        // A folder as FastStone keeps it, its name and its ID, null if FastStone doesn't know it, with its files' rows by their names
        internal sealed record Folder(string Name, long? ID, IReadOnlyDictionary<string, Row> Rows);

        private readonly SqliteConnection connection;

        private FastStoneDatabase(SqliteConnection connection) => this.connection = connection;

        public void Dispose() => connection.Dispose();

        internal static bool ProgramRuns() => Runs(ProgramName);

        internal static bool Runs(string programName)
        {
            var processes = Process.GetProcessesByName(programName);
            foreach (var process in processes) process.Dispose();
            return processes.Length > 0;
        }

        // Opens it and checks its layout, and every file's marks if asked, so a database of another version is refused as a whole
        internal static FastStoneDatabase Open(string path, bool everyFile)
        {
            if (!File.Exists(path))
                throw new UnavailableException($"there's no {Path.GetFileName(path)} in {Path.GetDirectoryName(path)}: set the folder where FastStone keeps its database ({nameof(RateSettings)}.{nameof(RateSettings.FastStoneMarks)}.{nameof(FastStoneMarkSettings.DatabaseFolder)})", false);
            var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false, DefaultTimeout = 2 }.ToString());
            var database = new FastStoneDatabase(connection);
            try
            {
                connection.Open();
                database.Check(everyFile ? null : []);
                return database;
            }
            catch (SqliteException exception)
            {
                database.Dispose();
                throw UnavailableOf(exception);
            }
            catch
            {
                database.Dispose();
                throw;
            }
        }

        // FastStone locks the database while it runs: busy then
        internal static UnavailableException UnavailableOf(SqliteException exception) => exception.SqliteErrorCode is 5 or 6
            ? new UnavailableException("FastStone is open, as its database is locked", true)
            : new UnavailableException($"its database can't be read: {exception.Message}", false);

        // The layout and version Measure knows, and the marks of the folders given, every folder's if none
        internal void Check(IReadOnlyCollection<long>? folderIDs)
        {
            try
            {
                foreach (var (table, columns) in ColumnsUsed)
                {
                    var there = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    using (var command = Command($"PRAGMA table_info({table})"))
                    using (var reader = command.ExecuteReader())
                        while (reader.Read()) there.Add(reader.GetString(1));
                    if (columns.FirstOrDefault(column => !there.Contains(column)) is { } missing)
                        throw new UnavailableException(there.Count == 0 ? $"its database has no {table}, so it's of a version Measure doesn't know" : $"its database has no {table}.{missing}, so it's of a version Measure doesn't know", false);
                }
                var versions = new List<object>();
                using (var command = Command("SELECT version FROM DBSettings"))
                using (var reader = command.ExecuteReader())
                    while (reader.Read()) versions.Add(reader.GetValue(0));
                if (versions.Count != 1 || versions[0] is not long version || version != KnownVersion)
                    throw new UnavailableException($"its database is of version {string.Join(", ", versions.Select(value => Convert.ToString(value, CultureInfo.InvariantCulture)))}, which Measure doesn't know, only {KnownVersion}", false);
                var where = "(typeof(isTag) <> 'null' AND isTag NOT IN (0, 1)) OR (typeof(ratings) <> 'null' AND (typeof(ratings) <> 'integer' OR ratings NOT BETWEEN 0 AND 5))";
                if (folderIDs != null) where = $"folderID IN ({string.Join(", ", folderIDs.Select(id => id.ToString(CultureInfo.InvariantCulture)))}) AND ({where})";
                var odd = new List<string>();
                using (var command = Command($"SELECT DISTINCT quote(isTag), quote(ratings) FROM FileList WHERE {where} LIMIT 5"))
                using (var reader = command.ExecuteReader())
                    while (reader.Read()) odd.Add($"{reader.GetString(0)} and {reader.GetString(1)}");
                if (odd.Count > 0)
                    throw new UnavailableException($"its database has tags and ratings Measure doesn't know ({string.Join("; ", odd)}), maybe of another version", false);
            }
            catch (SqliteException exception)
            {
                throw UnavailableOf(exception);
            }
        }

        // The names FastStone may know a folder by, in the order looked up: in capitals, letter for letter, with a backslash at the
        // end; a \\server\share path first by the drive letter mapped to it, as FastStone shows it, the longest share first
        internal static List<string> NamesOf(string path, IEnumerable<(string Drive, string Share)> mappedDrives)
        {
            var given = Path.TrimEndingDirectorySeparator(path);
            var names = new List<string>();
            if (given.StartsWith(@"\\", StringComparison.Ordinal))
                foreach (var (drive, share) in mappedDrives.OrderByDescending(mapped => mapped.Share.Length).ThenBy(mapped => mapped.Drive, StringComparer.OrdinalIgnoreCase))
                {
                    var root = Path.TrimEndingDirectorySeparator(share);
                    if (given.Equals(root, StringComparison.OrdinalIgnoreCase) || given.StartsWith(root + @"\", StringComparison.OrdinalIgnoreCase))
                        names.Add(Named(drive.TrimEnd('\\') + given[root.Length..]));
                }
            names.Add(Named(given));
            return names;

            static string Named(string folder) => folder.ToUpperInvariant() + @"\";
        }

        // The network drives mapped on this computer, each with the share it stands for
        internal static IReadOnlyList<(string Drive, string Share)> MappedDrives()
        {
            if (!OperatingSystem.IsWindows()) return [];
            var mapped = new List<(string Drive, string Share)>();
            foreach (var drive in DriveInfo.GetDrives().Where(drive => drive.DriveType == DriveType.Network))
            {
                var name = drive.Name.TrimEnd('\\');
                var share = new StringBuilder(1024);
                int length = share.Capacity;
                if (WNetGetConnection(name, share, ref length) == 0) mapped.Add((name, share.ToString()));
            }
            return mapped;
        }

        [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
        private static extern int WNetGetConnection(string localName, StringBuilder remoteName, ref int length);

        internal SqliteTransaction Begin()
        {
            try
            {
                return connection.BeginTransaction();
            }
            catch (SqliteException exception)
            {
                throw UnavailableOf(exception);
            }
        }

        // The folder by the first of its names FastStone knows, the lowest ID if it has several entries of it, or the first name
        internal Folder Find(IReadOnlyList<string> names)
        {
            foreach (var name in names)
            {
                long? id;
                using (var command = Command("SELECT MIN(folderID) FROM FolderList WHERE folderName = $name"))
                {
                    command.Parameters.AddWithValue("$name", name);
                    id = command.ExecuteScalar() is long found ? found : null;
                }
                if (id == null) continue;
                var rows = new Dictionary<string, Row>(StringComparer.Ordinal);
                using (var command = Command("SELECT ID, fileName, isTag, ratings FROM FileList WHERE folderID = $id ORDER BY ID"))
                {
                    command.Parameters.AddWithValue("$id", id);
                    using var reader = command.ExecuteReader();
                    while (reader.Read())
                        rows.TryAdd(reader.GetString(1), new Row(reader.GetInt64(0), new FastStone.Marks(!reader.IsDBNull(2) && reader.GetInt64(2) == 1, reader.IsDBNull(3) ? 0 : (int)reader.GetInt64(3))));
                }
                return new Folder(name, id, rows);
            }
            return new Folder(names[0], null, new Dictionary<string, Row>());
        }

        // A new folder entry, as FastStone makes one, its last access now, in the date and time format FastStone keeps it in
        internal long AddFolder(string name, DateTime now)
        {
            using var command = Command("INSERT INTO FolderList (folderName, lastAccess) VALUES ($name, $lastAccess); SELECT last_insert_rowid()");
            command.Parameters.AddWithValue("$name", name);
            command.Parameters.AddWithValue("$lastAccess", PackedTimeOf(now));
            return (long)command.ExecuteScalar()!;
        }

        internal void AddRow(long folderID, string fileName, FastStone.Marks marks)
        {
            using var command = Command($"INSERT INTO FileList (folderID, fileName, isTag, ratings, {string.Join(", ", BareRowColumns)}) VALUES ($folderID, $fileName, $isTag, $ratings, {string.Join(", ", BareRowColumns.Select(_ => "0"))})");
            command.Parameters.AddWithValue("$folderID", folderID);
            command.Parameters.AddWithValue("$fileName", fileName);
            command.Parameters.AddWithValue("$isTag", marks.Tag ? 1 : 0);
            command.Parameters.AddWithValue("$ratings", marks.Rating);
            command.ExecuteNonQuery();
        }

        internal void SetMarks(long rowID, FastStone.Marks marks)
        {
            using var command = Command("UPDATE FileList SET isTag = $isTag, ratings = $ratings WHERE ID = $id");
            command.Parameters.AddWithValue("$id", rowID);
            command.Parameters.AddWithValue("$isTag", marks.Tag ? 1 : 0);
            command.Parameters.AddWithValue("$ratings", marks.Rating);
            command.ExecuteNonQuery();
        }

        // The local time packed into 32 bits, as FAT keeps a file's time and FastStone the folder's last access: the year from 1980
        // in the top 7 bits, the month, the day, the hour, the minute, and the seconds halved in the lowest 5
        internal static int PackedTimeOf(DateTime time) =>
            ((time.Year - 1980) << 25) | (time.Month << 21) | (time.Day << 16) | (time.Hour << 11) | (time.Minute << 5) | (time.Second / 2);

        private SqliteCommand Command(string text)
        {
            var command = connection.CreateCommand();
            command.CommandText = text;
            return command;
        }
    }
}
