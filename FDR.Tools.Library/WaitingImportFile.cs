using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace FDR.Tools.Library
{
    // The imports that wait for another card or for their actions ("Continue later" in the wizard), in a hidden file in their
    // destination root, so the next run finds them without searching the archive for the days' markers. Each names when it was
    // started, which tells it from the others, its configuration, how many cards were copied, and the days they were copied
    // into, which keep their markers until the actions have run. The days are dates without a time or zone, not paths, so the
    // file works through another drive letter, and from another time zone too.
    internal static class WaitingImportFile
    {
        internal const string FileName = ".import.waiting";

        // A photo the import copied: where it is, relative to the destination root, its size and date, which tell whether it's
        // still as it was, and its shooting time with the fraction of a second, as a clock time without a zone, so the actions
        // don't read its EXIF again
        internal sealed record WaitingPhoto(string Path, long Length, DateTime LastWriteTimeUtc, DateTime ShootingTime, TimeSpan Fraction);

        internal sealed record WaitingImport(DateTimeOffset Started, string Config, int Cards, List<DateOnly> Days, List<WaitingPhoto>? Photos = null);

        internal static string PathIn(string destRoot)
        {
            return Path.Combine(destRoot, FileName);
        }

        // The imports waiting in the root, by their start, none if there's no file, or an InvalidDataException if it can't be read
        internal static List<WaitingImport> Read(string destRoot)
        {
            var path = PathIn(destRoot);
            if (!File.Exists(path)) return [];
            try
            {
                var waitings = JsonConvert.DeserializeObject<List<WaitingImport>>(File.ReadAllText(path)) ?? throw new InvalidDataException("It's empty.");
                if (waitings.Any(w => w == null || w.Config == null || w.Days == null)) throw new InvalidDataException("An import has no configuration or no days.");
                if (waitings.Any(w => w.Photos != null && w.Photos.Any(p => p == null || p.Path == null))) throw new InvalidDataException("A photo has no place.");
                return waitings.OrderBy(w => w.Started).ToList();
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"The file of the waiting imports ({path}) can't be read! Delete it to give them up. ({ex.Message})", ex);
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException($"The file of the waiting imports ({path}) can't be read! Delete it to give them up. ({ex.Message})", ex);
            }
        }

        // Writes the import into the file, in place of its earlier state; the file is read again right before, so an import
        // another run wrote meanwhile stays
        internal static void Save(string destRoot, WaitingImport waiting)
        {
            Write(destRoot, Read(destRoot).Where(w => w.Started != waiting.Started).Append(waiting).ToList());
        }

        // Takes the import out of the file, and the file goes with the last one
        internal static void Remove(string destRoot, DateTimeOffset started)
        {
            Write(destRoot, Read(destRoot).Where(w => w.Started != started).ToList());
        }

        private static void Write(string destRoot, List<WaitingImport> waitings)
        {
            var path = PathIn(destRoot);
            if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal);
            if (waitings.Count == 0)
            {
                File.Delete(path);
                return;
            }
            File.WriteAllText(path, JsonConvert.SerializeObject(waitings.OrderBy(w => w.Started), Formatting.Indented));
            File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.Hidden);
        }
    }
}
