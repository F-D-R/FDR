using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace FDR.Tools.Library
{
    // A folder of the library, its path written with a variable, e.g. <library>/Photos
    internal sealed record LibraryRoot(long ID, string Path)
    {
        // The start of the last update that went through all of it, in UTC
        public DateTime? LastFullUpdate { get; init; }
    }

    // A picture by its base name, with its shooting info, null where it isn't known. Its size is the original one, upright.
    internal sealed class LibraryPicture(string id)
    {
        public string ID { get; } = id;

        public PhotoInfo Info { get; set; } = new();
    }

    // A RAW, a JPG or a HEIC at its place: the root, the folder below it, with "/", and its name
    internal sealed class LibraryFile
    {
        // 0 until it's saved
        public long ID { get; set; }

        public required string PictureID { get; set; }

        public required long RootID { get; set; }

        public required string Folder { get; set; }

        public required string Name { get; set; }

        public long? Size { get; set; }

        // In UTC
        public DateTime? Modified { get; set; }

        // Of its content, as its hash file has it
        public string? Hash { get; set; }

        // Upright
        public int? Width { get; set; }

        public int? Height { get; set; }

        public int? Orientation { get; set; }

        // Only if it isn't the picture's
        public DateTime? Captured { get; set; }

        public string? Error { get; set; }

        // In UTC
        public DateTime? MissingSince { get; set; }
    }

    // A row of a table with all its fields, the texts too
    internal sealed record LibraryRow(string Table, IReadOnlyList<(string Field, object Value)> Values)
    {
        public bool Equals(LibraryRow? other) => other != null && Table == other.Table && Values.SequenceEqual(other.Values);

        public override int GetHashCode() => HashCode.Combine(Table, Values.Count);
    }

    // Which library a backup is of, on which computer it was made and when, in UTC; null for what it doesn't tell
    internal sealed record LibraryStamp(string? LibraryID, string? Computer, DateTime? Made)
    {
        public bool IsOfANewerVersion { get; init; }
    }

    // The photo library, an SQLite file on this computer (see docs/analysis.md, The photo library with keywords)
    internal sealed class LibraryDatabase : IDisposable
    {
        public const string FileName = "library.db";

        // The structure's version, SQLite's user_version. One higher with each change of the tables.
        internal const int Version = 3;

        // A date and time, to the fraction it has: 2024-05-17T10:11:12.34
        private const string TimeFormat = "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF";

        private const string LanguageStructure = """
            create table language (
                code text primary key,                    -- en
                name text not null,                       -- in the language itself: English
                position integer not null,                -- the order in which an empty text is looked for in them
                is_deleted integer not null default 0     -- 1 if it isn't used anymore; its texts are kept
            );
            """;

        // The list the user chooses keywords from
        private const string KeywordStructure = """
            create table keyword (
                id integer primary key,
                parent_id integer references keyword (id),  -- null on the first level
                letter text not null,                     -- what chooses it on its level; with the ones above it it's its code
                position integer,                         -- the lines with one come first on their level, then the others by their letters
                list_text text not null,
                keyword_en text                           -- what a picture gets from it, if anything
            );
            create unique index keyword_letter on keyword (coalesce(parent_id, 0), letter);
            """;

        // What changes the tables of each earlier version into the next one's, the first's first
        private static readonly System.Action<LibraryDatabase>[] Conversions =
        [
            database => database.Command($"""
                alter table language rename to language_before;
                {LanguageStructure}
                insert into language (code, name, position) select code, case code when 'en' then 'English' else code end, position from language_before;
                drop table language_before;
                """).ExecuteNonQuery(),
            database =>
            {
                database.Command(KeywordStructure).ExecuteNonQuery();
                foreach (var language in database.Languages().Where(language => language.Code != "en")) database.AddKeywordField(language);
            }
        ];

        private const string Structure = $"""
            create table root (
                id integer primary key,
                path text not null unique                 -- with a variable: <library>/Photos
            );
            {LanguageStructure}
            create table picture (
                id text primary key collate nocase,       -- the base name: 240517_001
                captured text,                            -- 2024-05-17T10:11:12.34, the camera's clock
                time_zone text,                           -- +02:00
                camera text,                              -- as in the EXIF, with the maker if the model doesn't have it
                lens text,                                -- as in the EXIF
                iso integer,
                aperture real,                            -- 5.6
                shutter_speed real,                       -- seconds: 0.0005 is 1/2000
                focal_length real,                        -- mm
                exposure_compensation real,               -- -0.67
                focus_distance real,                      -- metres
                latitude real,                            -- degrees, south negative
                longitude real,                           -- degrees, west negative
                altitude real,                            -- metres
                width integer,                            -- the original size, upright
                height integer,
                title_en text,
                description_en text,
                location_en text,
                keywords_en text                          -- a list of words
            );
            create table file (
                id integer primary key,
                picture_id text not null collate nocase references picture (id),
                root_id integer not null references root (id),
                folder text not null,                     -- below the root, with "/": 2024/240517_Place/RAW
                name text not null,                       -- 240517_001.cr3
                size integer,                             -- bytes
                modified text,                            -- the modify date, in UTC
                hash text,                                -- of the content, from the hash file
                width integer,                            -- upright
                height integer,
                orientation integer,                      -- as in the EXIF, 1 to 8
                captured text,                            -- only if it isn't the picture's
                error text,
                missing_since text,                       -- in UTC
                title_en text,                            -- the texts only where they replace the picture's
                description_en text,
                location_en text,
                keywords_en text,
                unique (root_id, folder, name)
            );
            create index file_picture on file (picture_id);
            create index file_hash on file (hash);
            {KeywordStructure}
            create table info (
                name text primary key,
                value text
            );
            insert into language (code, name, position) values ('en', 'English', 1);
            """;

        private readonly SqliteConnection connection;
        private readonly Dictionary<string, SqliteCommand> commands = [];
        private SqliteTransaction? transaction;
        private List<string>? textFields;

        private LibraryDatabase(SqliteConnection connection) => this.connection = connection;

        public void Dispose()
        {
            foreach (var command in commands.Values) command.Dispose();
            connection.Dispose();
        }

        // Made if there's none yet. One of a newer program, or a file that isn't a library, is left as it is.
        public static LibraryDatabase Open(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            CheckSystem();
            System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            return Open(path, SqliteOpenMode.ReadWriteCreate, database => database.InTransaction(() =>
            {
                if (database.HasItsTables(path)) database.Convert();
                else
                {
                    database.Command(Structure).ExecuteNonQuery();
                    database.Command($"pragma user_version = {Version}").ExecuteNonQuery();
                }
            }));
        }

        // Null if there's none yet, as none is made. It isn't opened as read-only, or one whose update was cut off couldn't be read
        // until the next update, nor one of an earlier version.
        public static LibraryDatabase? OpenToRead(string path) => OpenToRead(path, true);

        private static LibraryDatabase? OpenToRead(string path, bool isConverted)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            CheckSystem();
            if (!File.Exists(path)) return null;
            var isMade = false;
            var database = Open(path, SqliteOpenMode.ReadWrite, database =>
            {
                isMade = database.HasItsTables(path);
                if (isMade && isConverted && database.IsOfAnEarlierVersion) database.InTransaction(database.Convert);
            });
            if (isMade) return database;
            database.Dispose();
            return null;
        }

        // Null, or the type's own nothing, if there's no library yet
        public static T? Read<T>(string path, Func<LibraryDatabase, T> read) => Read(path, read, true);

        // One of an earlier version isn't converted by it
        public static T? ReadAsItIs<T>(string path, Func<LibraryDatabase, T> read) => Read(path, read, false);

        private static T? Read<T>(string path, Func<LibraryDatabase, T> read, bool isConverted)
        {
            using var database = OpenToRead(path, isConverted);
            if (database == null) return default;
            try
            {
                return read(database);
            }
            catch (SqliteException exception)
            {
                throw ErrorOf(path, "read", exception);
            }
        }

        public static LibraryCondition ConditionOf(string path)
        {
            try
            {
                return Read(path, database => database.IsDamagedBy("quick_check") ? LibraryCondition.Damaged : database.HasPictures ? LibraryCondition.Works : LibraryCondition.WithoutPictures);
            }
            catch (DamagedLibraryException)
            {
                return LibraryCondition.Damaged;
            }
        }

        public static Exception ErrorOf(string path, string action, SqliteException exception) => TellsOfDamage(exception)
            ? new DamagedLibraryException($"The library {path} is damaged. The web's Library page shows what you can do.", exception)
            : new InvalidDataException($"The library {path} can't be {action}: {exception.Message}", exception);

        public static bool TellsOfDamage(SqliteException exception) => exception.SqliteErrorCode is Damaged or NotADatabase;

        // The SQLite used is Windows' own
        private static void CheckSystem()
        {
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("The photo library works only on Windows so far.");
        }

        private static SqliteConnection ConnectionTo(string path, SqliteOpenMode mode) =>
            new(new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false, ForeignKeys = true, DefaultTimeout = 30 }.ToString());

        private static LibraryDatabase Open(string path, SqliteOpenMode mode, Action<LibraryDatabase> check)
        {
            var database = new LibraryDatabase(ConnectionTo(path, mode));
            try
            {
                database.connection.Open();
                check(database);
                return database;
            }
            catch (SqliteException exception)
            {
                database.Dispose();
                throw ErrorOf(path, "opened", exception);
            }
            catch
            {
                database.Dispose();
                throw;
            }
        }

        // As it is at one moment, with what info says otherwise in the copy. False if the copy is damaged, and so the library.
        public bool CopyTo(string path, IReadOnlyList<(string Name, string? Value)> info)
        {
            using var copy = new LibraryDatabase(ConnectionTo(path, SqliteOpenMode.ReadWriteCreate));
            copy.connection.Open();
            List<long> counts = [];
            InTransaction(() =>
            {
                counts = Counts();
                connection.BackupDatabase(copy.connection);
            }, true);
            foreach (var (name, value) in info) copy.SaveInfo(name, value);
            return !copy.IsDamagedBy("integrity_check") && copy.Counts().SequenceEqual(counts);
        }

        // SQLite's quick_check takes less than half of the time of integrity_check, as it doesn't compare the indexes with the rows
        public bool IsDamagedBy(string check) => Command($"pragma {check}(1)").ExecuteScalar() is not "ok";

        // The rows of each table and what they have in each field, also of an earlier version's
        private List<long> Counts() => Rows("select name from sqlite_master where type = 'table' and name <> 'info' order by name").Select(row => row.GetString(0)).ToList()
            .SelectMany(table => Rows($"select count(*), {string.Join(", ", Rows($"select name from pragma_table_info('{table}')").Select(row => $"count({row.GetString(0)})"))} from {table}").SelectMany(row => Enumerable.Range(0, row.FieldCount).Select(row.GetInt64)).ToList()).ToList();

        // Null for a file that isn't a library. Only read, as an earlier version's backup stays as it is.
        public static LibraryStamp? StampOf(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            CheckSystem();
            using var database = new LibraryDatabase(ConnectionTo(path, SqliteOpenMode.ReadOnly));
            try
            {
                database.connection.Open();
                return new LibraryStamp(database.InfoOf(LibraryID), database.InfoOf(BackupComputer), TimeOf(database.InfoOf(BackupTime))) { IsOfANewerVersion = database.StructureVersion > Version };
            }
            catch (SqliteException exception) when (exception.SqliteErrorCode == NoSuchTable || TellsOfDamage(exception))
            {
                return null;
            }
            catch (SqliteException exception)
            {
                throw new IOException($"{path} can't be read: {exception.Message}", exception);
            }
        }

        // SQLite's error codes
        private const int NoSuchTable = 1, Damaged = 11, NotADatabase = 26;

        private long StructureVersion => (long)Command("pragma user_version").ExecuteScalar()!;

        public bool IsOfAnEarlierVersion => StructureVersion < Version;

        // Another program may have done it meanwhile
        private void Convert()
        {
            for (var version = StructureVersion; version < Version; version++)
            {
                Conversions[version - 1](this);
                Command($"pragma user_version = {version + 1}").ExecuteNonQuery();
            }
        }

        // Those of an earlier version too. False if it's empty.
        private bool HasItsTables(string path)
        {
            var version = StructureVersion;
            if (version > Version) throw new InvalidDataException($"The library {path} was made by a newer version of the program, which this one can't open. It's left as it is.");
            if (version > 0) return true;
            if ((long)Command("select count(*) from sqlite_master").ExecuteScalar()! > 0) throw new InvalidDataException($"{path} isn't a photo library. It's left as it is.");
            return false;
        }

        // All of it is saved, or nothing. One that only reads doesn't keep others from reading.
        public void InTransaction(System.Action action, bool isOnlyReading = false)
        {
            using (transaction = connection.BeginTransaction(isOnlyReading))
                try
                {
                    action();
                    transaction.Commit();
                }
                finally
                {
                    transaction = null;
                }
        }

        // Each is prepared once, as the same few run for hundreds of thousands of rows
        private SqliteCommand Command(string text, params (string Name, object? Value)[] parameters)
        {
            if (!commands.TryGetValue(text, out var command))
            {
                command = connection.CreateCommand();
                command.CommandText = text;
                foreach (var (name, _) in parameters) command.Parameters.Add(new SqliteParameter() { ParameterName = "$" + name });
                commands.Add(text, command);
            }
            command.Transaction = transaction;
            for (var n = 0; n < parameters.Length; n++) command.Parameters[n].Value = parameters[n].Value ?? DBNull.Value;
            return command;
        }

        private IEnumerable<SqliteDataReader> Rows(string text, params (string Name, object? Value)[] parameters)
        {
            using var reader = Command(text, parameters).ExecuteReader();
            while (reader.Read()) yield return reader;
        }

        // What info calls the time of a root's last full update, before the root's id
        private const string LastFullUpdateOf = "last_full_update_";

        // What tells the library from its copies, and the one it was copied from
        public const string LibraryID = "library_id", CameFrom = "came_from";

        // Only in a backup
        public const string BackupComputer = "backup_computer", BackupTime = "backup_time";

        private const string UserChanges = "user_changes";

        public string? InfoOf(string name) => Command("select value from info where name = $name", ("name", name)).ExecuteScalar() as string;

        public void SaveInfo(string name, string? value) =>
            Command("insert into info (name, value) values ($name, $value) on conflict (name) do update set value = excluded.value", ("name", name), ("value", value)).ExecuteNonQuery();

        public static string NewID() => Guid.NewGuid().ToString("N");

        // One without gets it now: it's needed only for a backup
        public string GiveID()
        {
            Command("insert into info (name, value) values ($name, $value) on conflict (name) do nothing", ("name", LibraryID), ("value", NewID())).ExecuteNonQuery();
            return InfoOf(LibraryID)!;
        }

        // How many times the user changed something that can't be read from the photos again
        public long ChangesOfTheUser => long.Parse(InfoOf(UserChanges) ?? "0", CultureInfo.InvariantCulture);

        public void CountAChangeOfTheUser() => SaveInfo(UserChanges, (ChangesOfTheUser + 1).ToString(CultureInfo.InvariantCulture));

        // By this connection since it was opened
        public long RowsChanged => (long)Command("select total_changes()").ExecuteScalar()!;

        public bool HasPictures => Command("select 1 from picture limit 1").ExecuteScalar() != null;

        public List<LibraryRoot> Roots() => Rows("select id, path, value from root left join info on name = $name || id order by path", ("name", LastFullUpdateOf))
            .Select(row => new LibraryRoot(row.GetInt64(0), row.GetString(1)) { LastFullUpdate = TimeOf(row[2]) }).ToList();

        public LibraryRoot AddRoot(string path) => new(Insert("insert into root (path) values ($path)", ("path", path)), path);

        private long Insert(string text, params (string Name, object? Value)[] parameters)
        {
            Command(text, parameters).ExecuteNonQuery();
            return (long)Command("select last_insert_rowid()").ExecuteScalar()!;
        }

        public void SaveFullUpdate(LibraryRoot root, DateTime started) => SaveInfo(LastFullUpdateOf + root.ID.ToString(CultureInfo.InvariantCulture), TextOf(started));

        // A root's files get into another one, above it: the folder is the root's in that one
        public void MoveRoot(LibraryRoot root, LibraryRoot into, string folder)
        {
            Command("update file set root_id = $into, folder = $folder || case folder when '' then '' else '/' || folder end where root_id = $root", ("into", into.ID), ("folder", folder), ("root", root.ID)).ExecuteNonQuery();
            Command("delete from root where id = $root", ("root", root.ID)).ExecuteNonQuery();
            Command("delete from info where name = $name || $root", ("name", LastFullUpdateOf), ("root", root.ID)).ExecuteNonQuery();
        }

        public IEnumerable<LibraryFile> Files() => FilesIn(Rows(FileFields));

        public List<LibraryFile> FilesOf(string pictureID) => FilesIn(Rows(FileFields + " where picture_id = $id", ("id", pictureID))).ToList();

        public LibraryFile? FileOf(long id) => FilesIn(Rows(FileFields + " where id = $id", ("id", id))).SingleOrDefault();

        public List<LibraryFile> MissingFilesIn(PictureFolder folder) =>
            FilesIn(Rows(FileFields + " where root_id = (select id from root where path = $root) and folder = $folder and missing_since is not null", ("root", folder.Root), ("folder", folder.Path))).ToList();

        private const string FileFields = "select id, picture_id, root_id, folder, name, size, modified, hash, width, height, orientation, captured, error, missing_since from file";

        private static IEnumerable<LibraryFile> FilesIn(IEnumerable<SqliteDataReader> rows)
        {
            var folders = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                var folder = row.GetString(3);
                if (!folders.TryGetValue(folder, out var one)) folders.Add(one = folder);
                yield return new LibraryFile()
                {
                    ID = row.GetInt64(0), PictureID = row.GetString(1), RootID = row.GetInt64(2), Folder = one, Name = row.GetString(4), Size = row[5] as long?, Modified = TimeOf(row[6]), Hash = row[7] as string,
                    Width = NumberOf(row[8]), Height = NumberOf(row[9]), Orientation = NumberOf(row[10]), Captured = TimeOf(row[11]), Error = row[12] as string, MissingSince = TimeOf(row[13])
                };
            }
        }

        // Null if there's none, also when it was there before
        public (LibraryRoot Root, string Folder, string Name)? PlaceOf(long fileID) => Rows("select root_id, path, folder, name from file join root on root.id = root_id where file.id = $id", ("id", fileID))
            .Select(row => ((LibraryRoot, string, string)?)(new LibraryRoot(row.GetInt64(0), row.GetString(1)), row.GetString(2), row.GetString(3))).SingleOrDefault();

        public IEnumerable<LibraryPicture> Pictures() => PicturesIn(Rows(PictureFields));

        public LibraryPicture? Picture(string id) => PicturesIn(Rows(PictureFields + " where id = $id", ("id", id))).SingleOrDefault();

        private const string PictureFields = "select id, captured, time_zone, camera, lens, iso, aperture, shutter_speed, focal_length, exposure_compensation, focus_distance, latitude, longitude, altitude, width, height from picture";

        private static IEnumerable<LibraryPicture> PicturesIn(IEnumerable<SqliteDataReader> rows) => rows.Select(row => new LibraryPicture(row.GetString(0))
            {
                Info = new PhotoInfo()
                {
                    Captured = TimeOf(row[1]), TimeZone = NameOf(row[2]), Camera = NameOf(row[3]), Lens = NameOf(row[4]), Iso = NumberOf(row[5]), Aperture = row[6] as double?, ShutterSpeed = row[7] as double?, FocalLength = row[8] as double?,
                    ExposureCompensation = row[9] as double?, FocusDistance = row[10] as double?, Latitude = row[11] as double?, Longitude = row[12] as double?, Altitude = row[13] as double?, Width = NumberOf(row[14]), Height = NumberOf(row[15])
                }
            });

        // The pictures with a file that's there, the names of those files, with "/" between them, their folders, and the picture's texts
        // in these languages, as far as it has them
        public IEnumerable<(LibraryPicture Picture, string FileNames, IReadOnlyList<PictureFolder> Folders, IReadOnlyList<PictureText> Texts)> PicturesToCount(IReadOnlyList<LibraryLanguage> languages)
        {
            var roots = Roots().ToDictionary(root => root.ID.ToString(CultureInfo.InvariantCulture), root => root.Path);
            // A list is made once for all the pictures of the same folders
            var folders = new Dictionary<string, IReadOnlyList<PictureFolder>>();
            IReadOnlyList<PictureFolder> FoldersOf(string text)
            {
                if (!folders.TryGetValue(text, out var found)) folders.Add(text, found = text.Split("//").Distinct().Select(folder => folder.Split(':', 2)).Select(parts => new PictureFolder(roots[parts[0]], parts[1])).ToArray());
                return found;
            }
            const int FirstText = 12;
            var texts = languages.SelectMany(language => LibraryTexts.Properties.Select(property => (Property: property, Language: language, Field: $", picture.\"{LibraryTexts.FieldOf(property, language)}\""))).ToList();
            IReadOnlyList<PictureText> TextsOf(SqliteDataReader row)
            {
                List<PictureText>? found = null;
                foreach (var (n, (property, language, _)) in texts.Index())
                    if (!row.IsDBNull(FirstText + n)) (found ??= []).Add(new PictureText(property, language, row.GetString(FirstText + n)));
                return found ?? (IReadOnlyList<PictureText>)[];
            }
            return Rows($"""
                select picture.id, picture.captured, camera, lens, iso, aperture, shutter_speed, focal_length, picture.width, picture.height, group_concat(name, '/'), group_concat(root_id || ':' || folder, '//'){string.Concat(texts.Select(text => text.Field))}
                from picture join file on picture_id = picture.id where missing_since is null group by picture.id
                """).Select(row => (new LibraryPicture(row.GetString(0))
                {
                    Info = new PhotoInfo()
                    {
                        Captured = TimeOf(row[1]), Camera = NameOf(row[2]), Lens = NameOf(row[3]), Iso = NumberOf(row[4]), Aperture = row[5] as double?, ShutterSpeed = row[6] as double?, FocalLength = row[7] as double?,
                        Width = NumberOf(row[8]), Height = NumberOf(row[9])
                    }
                }, row.GetString(10), FoldersOf(row.GetString(11)), TextsOf(row)));
        }

        // The pictures with keywords, each with its lists in these languages, as far as it has them
        public IEnumerable<(string PictureID, IReadOnlyList<string> Keywords)> PicturesWithKeywords(IReadOnlyList<LibraryLanguage> languages)
        {
            var fields = string.Concat(languages.Select(language => $"\"{LibraryTexts.FieldOf(LibraryProperty.Keywords, language)}\", "));
            return Rows($"select id, {fields}null from picture where coalesce({fields}null, null) is not null")
                .Select(row => (row.GetString(0), (IReadOnlyList<string>)Enumerable.Range(1, languages.Count).Where(n => !row.IsDBNull(n)).Select(row.GetString).ToList()));
        }

        // The photos that are there but can't be read, with why
        public IEnumerable<(string Path, string Error)> Unreadable() => Rows("""
            select path || '/' || case folder when '' then '' else folder || '/' end || name, error from file join root on root.id = root_id where error is not null and missing_since is null order by 1
            """).Select(row => (row.GetString(0), row.GetString(1)));

        private static int? NumberOf(object value) => value is long number ? (int)number : null;

        // The same few on hundreds of thousands of pictures
        private static string? NameOf(object value) => value is string name ? string.Intern(name) : null;

        private static DateTime? TimeOf(object? value) => value is string text && DateTime.TryParseExact(text, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;

        public static string? TextOf(DateTime? time) => time?.ToString(TimeFormat, CultureInfo.InvariantCulture);

        // Its texts aren't touched
        public void Save(LibraryPicture picture)
        {
            ArgumentNullException.ThrowIfNull(picture);
            var info = picture.Info;
            Command("""
                insert into picture (id, captured, time_zone, camera, lens, iso, aperture, shutter_speed, focal_length, exposure_compensation, focus_distance, latitude, longitude, altitude, width, height)
                values ($id, $captured, $time_zone, $camera, $lens, $iso, $aperture, $shutter_speed, $focal_length, $exposure_compensation, $focus_distance, $latitude, $longitude, $altitude, $width, $height)
                on conflict (id) do update set captured = excluded.captured, time_zone = excluded.time_zone, camera = excluded.camera, lens = excluded.lens, iso = excluded.iso, aperture = excluded.aperture,
                    shutter_speed = excluded.shutter_speed, focal_length = excluded.focal_length, exposure_compensation = excluded.exposure_compensation, focus_distance = excluded.focus_distance,
                    latitude = excluded.latitude, longitude = excluded.longitude, altitude = excluded.altitude, width = excluded.width, height = excluded.height
                """, ("id", picture.ID), ("captured", TextOf(info.Captured)), ("time_zone", info.TimeZone), ("camera", info.Camera), ("lens", info.Lens), ("iso", info.Iso), ("aperture", info.Aperture),
                ("shutter_speed", info.ShutterSpeed), ("focal_length", info.FocalLength), ("exposure_compensation", info.ExposureCompensation), ("focus_distance", info.FocusDistance),
                ("latitude", info.Latitude), ("longitude", info.Longitude), ("altitude", info.Altitude), ("width", info.Width), ("height", info.Height)).ExecuteNonQuery();
        }

        // Its texts aren't touched. Its picture has to be saved first.
        public void Save(LibraryFile file)
        {
            ArgumentNullException.ThrowIfNull(file);
            (string, object?)[] values = [("picture_id", file.PictureID), ("root_id", file.RootID), ("folder", file.Folder), ("name", file.Name), ("size", file.Size), ("modified", TextOf(file.Modified)), ("hash", file.Hash),
                ("width", file.Width), ("height", file.Height), ("orientation", file.Orientation), ("captured", TextOf(file.Captured)), ("error", file.Error), ("missing_since", TextOf(file.MissingSince))];
            if (file.ID != 0)
                Command("""
                    update file set picture_id = $picture_id, root_id = $root_id, folder = $folder, name = $name, size = $size, modified = $modified, hash = $hash, width = $width, height = $height,
                        orientation = $orientation, captured = $captured, error = $error, missing_since = $missing_since where id = $id
                    """, [.. values, ("id", file.ID)]).ExecuteNonQuery();
            else
                file.ID = Insert("""
                    insert into file (picture_id, root_id, folder, name, size, modified, hash, width, height, orientation, captured, error, missing_since)
                    values ($picture_id, $root_id, $folder, $name, $size, $modified, $hash, $width, $height, $orientation, $captured, $error, $missing_since)
                    """, values);
        }

        // Out of the way of the files that get their places in the same save: no folder is named so
        public void TakeFromItsPlace(LibraryFile file) => Command("update file set folder = '//', name = id where id = $id", ("id", file.ID)).ExecuteNonQuery();

        public void Delete(LibraryFile file) => Command("delete from file where id = $id", ("id", file.ID)).ExecuteNonQuery();

        public void Delete(LibraryPicture picture) => Command("delete from picture where id = $id", ("id", picture.ID)).ExecuteNonQuery();

        // In their order, the deleted ones too
        public List<LibraryLanguage> Languages() => Rows("select code, name, is_deleted from language order by position")
            .Select(row => new LibraryLanguage(row.GetString(0), row.GetString(1), row.GetBoolean(2))).ToList();

        // In this order, with all that are there already. A new one gets its texts' fields.
        public void Save(IReadOnlyList<LibraryLanguage> languages)
        {
            var known = Languages().Select(language => language.Code).ToHashSet();
            foreach (var (n, language) in languages.Index())
            {
                Command("""
                    insert into language (code, name, position, is_deleted) values ($code, $name, $position, $is_deleted)
                    on conflict (code) do update set name = excluded.name, position = excluded.position, is_deleted = excluded.is_deleted
                    """, ("code", language.Code), ("name", language.Name), ("position", n + 1), ("is_deleted", language.IsDeleted)).ExecuteNonQuery();
                if (known.Contains(language.Code)) continue;
                foreach (var table in new[] { "picture", "file" })
                    foreach (var property in LibraryTexts.Properties) Command($"alter table {table} add column {LibraryTexts.FieldOf(property, language)} text").ExecuteNonQuery();
                AddKeywordField(language);
            }
            textFields = null;
        }

        private void AddKeywordField(LibraryLanguage language) => Command($"alter table keyword add column {LibraryKeywords.FieldOf(language)} text").ExecuteNonQuery();

        // In their order, with the keywords in the deleted languages too
        public IReadOnlyList<KeywordLine> Keywords()
        {
            var languages = Languages();
            return LibraryKeywords.InOrder(Rows($"""
                with recursive line (id, code) as (
                    select id, letter from keyword where coalesce(parent_id, 0) = 0
                    union all
                    select keyword.id, code || letter from line join keyword on coalesce(parent_id, 0) = line.id
                )
                select code, position, list_text{string.Concat(languages.Select(language => $", {LibraryKeywords.FieldOf(language)}"))} from line join keyword on keyword.id = line.id
                """).Select(row => new KeywordLine(row.GetString(0), row.IsDBNull(1) ? null : row.GetInt32(1), row.GetString(2),
                    languages.Index().Where(language => !row.IsDBNull(language.Index + 3)).ToDictionary(language => language.Item.Code, language => row.GetString(language.Index + 3)))));
        }

        // Instead of all that are there. Nothing refers to a line but the ones below it, so each can get a new id.
        public void SaveKeywords(IReadOnlyList<KeywordLine> lines)
        {
            Command("delete from keyword").ExecuteNonQuery();
            var languages = Languages();
            var fields = languages.Select(LibraryKeywords.FieldOf).ToList();
            var ids = new Dictionary<string, long>();
            foreach (var line in lines.OrderBy(line => line.Code.Length))
                ids[line.Code] = Insert($"""
                    insert into keyword (parent_id, letter, position, list_text{string.Concat(fields.Select(field => ", " + field))})
                    values ($parent_id, $letter, $position, $list_text{string.Concat(fields.Select(field => ", $" + field))})
                    """, [("parent_id", line.Code.Length == 1 ? null : ids[line.Code[..^1]]), ("letter", line.Code[^1..]), ("position", line.Position), ("list_text", line.ListText),
                        .. languages.Select(language => (LibraryKeywords.FieldOf(language), (object?)line.Keywords.GetValueOrDefault(language.Code)))]);
        }

        // The fields of the texts in every language, the deleted ones too
        private List<string> TextFields => textFields ??= Languages().SelectMany(language => LibraryTexts.Properties.Select(property => $"\"{LibraryTexts.FieldOf(property, language)}\"")).ToList();

        // When a picture was taken and its texts in these fields, without the empty ones. Null if it isn't in the library.
        public (DateTime? Captured, IReadOnlyDictionary<string, string> Texts)? TextsOf(string pictureID, IReadOnlyList<string> fields) =>
            Rows($"select captured{string.Concat(fields.Select(field => $", \"{field}\""))} from picture where id = $id", ("id", pictureID))
                .Select(row => ((DateTime?, IReadOnlyDictionary<string, string>)?)(TimeOf(row[0]), TextsIn(row, fields))).SingleOrDefault();

        // A file's own ones. Null if it isn't a file of the picture.
        public IReadOnlyDictionary<string, string>? TextsOf(long fileID, string pictureID, IReadOnlyList<string> fields) =>
            Rows($"select id{string.Concat(fields.Select(field => $", \"{field}\""))} from file where id = $id and picture_id = $picture", ("id", fileID), ("picture", pictureID)).Select(row => TextsIn(row, fields)).SingleOrDefault();

        // From the second column on
        private static IReadOnlyDictionary<string, string> TextsIn(SqliteDataReader row, IReadOnlyList<string> fields) =>
            fields.Index().Where(field => !row.IsDBNull(field.Index + 1)).ToDictionary(field => field.Item, field => row.GetString(field.Index + 1));

        // The pictures with a file that has one of these texts, also if it's missing
        public IEnumerable<string> PicturesWithTextsOfFiles(IReadOnlyList<string> fields) =>
            Rows($"select distinct picture_id from file where {string.Join(" or ", fields.Select(field => $"\"{field}\" is not null"))}").Select(row => row.GetString(0));

        public void SaveText(string pictureID, string field, string? text) => Command($"update picture set \"{field}\" = $text where id = $id", ("text", text), ("id", pictureID)).ExecuteNonQuery();

        public void SaveText(long fileID, string field, string? text) => Command($"update file set \"{field}\" = $text where id = $id", ("text", text), ("id", fileID)).ExecuteNonQuery();

        public bool HasTexts(LibraryPicture picture) => HasTexts("picture", picture.ID);

        public bool HasTexts(LibraryFile file) => HasTexts("file", file.ID);

        private bool HasTexts(string table, object id) => Command($"select coalesce({string.Join(", ", TextFields)}) is not null from {table} where id = $id", ("id", id)).ExecuteScalar() is 1L;

        public bool HaveTheSameTexts(LibraryPicture picture, LibraryPicture other) =>
            Command($"select {string.Join(" and ", TextFields.Select(field => $"one.{field} is other.{field}"))} from picture one, picture other where one.id = $one and other.id = $other", ("one", picture.ID), ("other", other.ID)).ExecuteScalar() is 1L;

        // A picture's empty texts are filled in from another one's. Where both have one, the files that come from the other keep its
        // text as their own.
        public void JoinTexts(LibraryPicture from, LibraryPicture into, IEnumerable<LibraryFile> files)
        {
            var moved = files.ToList();
            foreach (var field in TextFields)
            {
                Command($"update picture set {field} = coalesce({field}, (select {field} from picture where id = $from)) where id = $into", ("from", from.ID), ("into", into.ID)).ExecuteNonQuery();
                foreach (var file in moved)
                    Command($"""
                        update file set {field} = coalesce({field}, nullif((select {field} from picture where id = $from), (select {field} from picture where id = $into))) where id = $id
                        """, ("from", from.ID), ("into", into.ID), ("id", file.ID)).ExecuteNonQuery();
            }
        }

        // As they are, with all their fields
        public IReadOnlyList<LibraryRow> RowsOf(IEnumerable<string> pictureIDs, IEnumerable<long> fileIDs) => pictureIDs.SelectMany(id => RowsOf("picture", id)).Concat(fileIDs.SelectMany(id => RowsOf("file", id))).ToList();

        private List<LibraryRow> RowsOf(string table, object id) => Rows($"select * from {table} where id = $id", ("id", id))
            .Select(row => new LibraryRow(table, Enumerable.Range(0, row.FieldCount).Select(n => (row.GetName(n), row[n])).ToList())).ToList();

        // Also one that was deleted since
        public void PutBack(LibraryRow row)
        {
            var fields = row.Values.Select(value => value.Field).ToList();
            Command($"insert into {row.Table} ({string.Join(", ", fields)}) values ({string.Join(", ", fields.Select((_, n) => $"$value{n}"))}) on conflict (id) do update set {string.Join(", ", fields.Select(field => $"{field} = excluded.{field}"))}",
                row.Values.Select((value, n) => ($"value{n}", (object?)value.Value)).ToArray()).ExecuteNonQuery();
        }

        // The texts of several pictures go to others at once, so two can exchange theirs
        public void CopyTexts(IReadOnlyList<(LibraryPicture From, LibraryPicture To)> copies)
        {
            var fields = TextFields;
            var texts = copies.Select(copy => Rows($"select {string.Join(", ", fields)} from picture where id = $id", ("id", copy.From.ID)).Select(row => fields.Select((_, n) => row[n]).ToArray()).Single()).ToList();
            foreach (var (copy, values) in copies.Zip(texts))
                Command($"update picture set {string.Join(", ", fields.Select((field, n) => $"{field} = $text{n}"))} where id = $id", [.. values.Select((value, n) => ($"text{n}", (object?)value)), ("id", copy.To.ID)]).ExecuteNonQuery();
        }
    }
}
