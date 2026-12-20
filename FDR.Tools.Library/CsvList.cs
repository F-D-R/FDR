using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace FDR.Tools.Library
{
    // The CSV list of a folder's ratings, a row for each photo measured, for Excel and other programs. Its columns are in the order
    // each value is made from the others, so they hold when the model comes, whose size in the frame is empty until then.
    internal static class CsvList
    {
        internal static readonly IReadOnlyList<string> Columns = ["Photo", "Measured at", "Size in frame", "Sharpness", "Pose", "Movement", "Level", "Level text", "No level reason"];

        // A photo's name without the extension, where its sharpness was measured, the sharpness in thousandths with a level, its pose
        // and movement, and its level, or why it has none
        internal sealed record Row(string Photo, string? MeasuredAt, int? Sharpness, int Pose, int? Movement, Level? Level, WhyNoLevel? WhyNone);

        // The same bytes from every computer, Linux too: semicolons, whole numbers and CRLF line ends, as the CSV standard has them,
        // the rows in the order of the names; UTF-8 with the byte order mark, without which Excel reads accents wrong
        internal static byte[] ContentOf(IEnumerable<Row> rows)
        {
            var text = new StringBuilder();
            AppendRow(text, Columns);
            foreach (var row in rows.OrderBy(row => row.Photo, StringComparer.OrdinalIgnoreCase).ThenBy(row => row.Photo, StringComparer.Ordinal))
                AppendRow(text, [row.Photo, row.MeasuredAt ?? "", "", NumberOf(row.Sharpness), NumberOf(row.Pose), NumberOf(row.Movement), NumberOf((int?)row.Level),
                    row.Level?.GetDisplayName() ?? "", row.WhyNone?.GetDisplayName() ?? ""]);
            return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text.ToString())];
        }

        private static string NumberOf(int? number) => number?.ToString(CultureInfo.InvariantCulture) ?? "";

        private static void AppendRow(StringBuilder text, IEnumerable<string> values) => text.Append(string.Join(';', values.Select(Quoted))).Append("\r\n");

        // A value with a semicolon, a quote or a line break, as Linux allows them in a file name
        private static string Quoted(string value) => value.IndexOfAny(['"', ';', '\r', '\n']) < 0 ? value : $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

        // Only when it differs from the list there, so an unchanged one keeps its date, read also while another program has it open,
        // as Excel does; whole into a hidden temporary file first, which then takes its place, so a run stopped while writing never
        // leaves half a list. True if written.
        internal static bool Write(DirectoryInfo folder, string name, byte[] content)
        {
            var path = Path.Combine(folder.FullName, name);
            if (File.Exists(path))
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var written = new MemoryStream();
                stream.CopyTo(written);
                if (written.ToArray().AsSpan().SequenceEqual(content)) return false;
            }
            var temporaryPath = Path.Combine(folder.FullName, $".{name}.{Guid.NewGuid():N}.tmp");
            try
            {
                File.WriteAllBytes(temporaryPath, content);
                File.SetAttributes(temporaryPath, File.GetAttributes(temporaryPath) | FileAttributes.Hidden);
                ConfigService.MoveOver(temporaryPath, path);
                File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.Hidden);
            }
            finally
            {
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            }
            return true;
        }
    }
}
