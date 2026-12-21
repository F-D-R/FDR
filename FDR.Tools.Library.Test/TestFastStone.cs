using System.Collections.Generic;
using System.IO;
using Microsoft.Data.Sqlite;

namespace FDR.Tools.Library.Test
{
    // A database of FastStone's layout, version 10, as FastStone keeps it, made in a test's own folder: the tests never touch the
    // real one
    internal static class TestFastStone
    {
        internal const string FolderListTable = "CREATE TABLE FolderList (folderID INTEGER PRIMARY KEY AUTOINCREMENT, folderName TEXT, lastAccess INTEGER)";
        internal const string FileListTable = "CREATE TABLE FileList (ID INTEGER PRIMARY KEY AUTOINCREMENT, folderID INTEGER, itemNO INTEGER, isFolder INTEGER, fileName TEXT, isTag INTEGER, ratings INTEGER, XP_rating INTEGER, fileTime INTEGER, exifTime INTEGER, fileSize INTEGER, width INTEGER, height INTEGER, pages INTEGER, imageType INTEGER, imgSize1 Integer, imgSize2 Integer, img1 BLOB, img2 BLOB)";

        internal static SqliteConnection Connect(string path)
        {
            var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
            connection.Open();
            return connection;
        }

        internal static void Execute(string path, string sql, params (string Name, object? Value)[] parameters)
        {
            using var connection = Connect(path);
            Execute(connection, sql, parameters);
        }

        internal static void Execute(SqliteConnection connection, string sql, params (string Name, object? Value)[] parameters)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value ?? System.DBNull.Value);
            command.ExecuteNonQuery();
        }

        internal static object? Scalar(string path, string sql, params (string Name, object? Value)[] parameters)
        {
            using var connection = Connect(path);
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value ?? System.DBNull.Value);
            return command.ExecuteScalar();
        }

        // FSIV.db in the folder, with its log as FastStone runs it
        internal static string Create(string folderPath, long version = 10)
        {
            Directory.CreateDirectory(folderPath);
            var path = Path.Combine(folderPath, FastStoneMarkSettings.DatabaseFileName);
            using var connection = Connect(path);
            Execute(connection, "PRAGMA journal_mode=WAL");
            Execute(connection, "CREATE TABLE DBSettings (version INTEGER, ThumbnailSizeS INTEGER, ThumbnailSizeB INTEGER)");
            Execute(connection, "INSERT INTO DBSettings VALUES ($version, -1, 3)", ("$version", version));
            Execute(connection, FolderListTable);
            Execute(connection, "CREATE INDEX FolderNameIdx on FolderList (folderName)");
            Execute(connection, FileListTable);
            Execute(connection, "CREATE INDEX FolderIDIdx on FileList (folderID, fileName)");
            return path;
        }

        internal static long AddFolder(string path, string folderName)
        {
            using var connection = Connect(path);
            Execute(connection, "INSERT INTO FolderList (folderName, lastAccess) VALUES ($name, 1570016947)", ("$name", folderName));
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT last_insert_rowid()";
            return (long)command.ExecuteScalar()!;
        }

        // A file as FastStone has it after reading it, its details and thumbnail filled in
        internal static void AddFile(string path, long folderID, string fileName, object? tag, object? rating) =>
            Execute(path, "INSERT INTO FileList (folderID, itemNO, isFolder, fileName, isTag, ratings, XP_rating, fileTime, exifTime, fileSize, width, height, pages, imageType, imgSize1, imgSize2, img2) VALUES ($folderID, 7, 0, $fileName, $tag, $rating, 0, 1570016947, 1570016947, 1234, 16, 12, 1, 1, 160, 120, x'FFD8')",
                ("$folderID", folderID), ("$fileName", fileName), ("$tag", tag), ("$rating", rating));

        // Each row of the folder's: its name, tag and rating; empty if FastStone doesn't know the folder
        internal static List<(string Name, long Tag, long Rating)> RowsOf(string path, string folderName)
        {
            var rows = new List<(string Name, long Tag, long Rating)>();
            using var connection = Connect(path);
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT fileName, isTag, ratings FROM FileList JOIN FolderList USING (folderID) WHERE folderName = $name ORDER BY ID";
            command.Parameters.AddWithValue("$name", folderName);
            using var reader = command.ExecuteReader();
            while (reader.Read()) rows.Add((reader.GetString(0), reader.GetInt64(1), reader.GetInt64(2)));
            return rows;
        }

        internal static List<string> FolderNames(string path)
        {
            var names = new List<string>();
            using var connection = Connect(path);
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT folderName FROM FolderList ORDER BY folderID";
            using var reader = command.ExecuteReader();
            while (reader.Read()) names.Add(reader.GetString(0));
            return names;
        }

        // The name FastStone keeps a local folder by
        internal static string NameOf(string folderPath) => Path.TrimEndingDirectorySeparator(folderPath).ToUpperInvariant() + @"\";
    }
}
