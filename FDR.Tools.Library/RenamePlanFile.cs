using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace FDR.Tools.Library
{
    // The plan of a rename, written into the renamed folder before anything moves and deleted once every file has moved. A run
    // that doesn't get that far (a move that fails, a lost connection, Ctrl+C, a crash) leaves it behind, and the next rename of
    // the folder finishes it first, as it was planned: a file left apart from its group (its RAW renamed, its JPG not) gets the
    // group's name, which a fresh plan couldn't give it, as it no longer shares a name with the group. It's hidden, like the hash
    // files, and its paths are relative to the folder, so it works through another drive letter or share name too.
    internal static class RenamePlanFile
    {
        internal const string FileName = ".renaming";

        // A planned move: where the file was, where it goes out of the way first when it's in the way of another (null if it
        // isn't), and its new location, relative to the folder; its size and date tell it from another file that may have
        // taken one of those places since
        internal sealed record PlannedMove(string From, string? Via, string To, long Length, DateTime LastWriteTimeUtc);

        internal static string PathIn(DirectoryInfo folder)
        {
            return Path.Combine(folder.FullName, FileName);
        }

        // Only when there's none: a plan file left by an earlier run is finished and deleted before a new one is written
        internal static void Write(DirectoryInfo folder, IEnumerable<PlannedMove> moves)
        {
            var path = PathIn(folder);
            using (var writer = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)))
                writer.Write(JsonConvert.SerializeObject(moves.OrderBy(move => move.From, StringComparer.OrdinalIgnoreCase), Formatting.Indented));
            File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.Hidden);
        }

        // The moves of the plan file, or an InvalidDataException if it can't be read: one cut short while it was written, before
        // anything moved
        internal static List<PlannedMove> Read(DirectoryInfo folder)
        {
            try
            {
                var moves = JsonConvert.DeserializeObject<List<PlannedMove>>(File.ReadAllText(PathIn(folder))) ?? throw new InvalidDataException("It's empty.");
                if (moves.Any(move => move == null || move.From == null || move.To == null)) throw new InvalidDataException("A move has no file or no new location.");
                return moves;
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException(ex.Message, ex);
            }
        }
    }
}
