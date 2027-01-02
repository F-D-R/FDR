using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace FDR.Tools.Library
{
    // The measurements of a folder as an Excel workbook, a row for each photo measured. Its columns are in the order each value is made
    // from the others, so they hold when the model comes, whose size in the frame is empty until then.
    internal static class MeasurementsWorkbook
    {
        private static readonly IReadOnlyList<WorkbookColumn> WorkbookColumns = [
            new("Photo", WorkbookColumnType.Text, 24), new("Measured at", WorkbookColumnType.Text, 42), new("Size in frame", WorkbookColumnType.Number, 13),
            new("Sharpness", WorkbookColumnType.Number, 10), new("Pose", WorkbookColumnType.Number, 7), new("Movement", WorkbookColumnType.Number, 11),
            new("Level", WorkbookColumnType.Number, 7), new("Level text", WorkbookColumnType.Text, 11), new("No level reason", WorkbookColumnType.Text, 28)];

        internal static IEnumerable<string> Columns => WorkbookColumns.Select(column => column.Name);

        // A photo's name without the extension, where its sharpness was measured, the sharpness in thousandths with a level by it, its
        // pose and movement, and its level, or why it has none
        internal sealed record Row(string Photo, string? MeasuredAt, int? Sharpness, int Pose, int? Movement, Level? Level, WhyNoLevel? WhyNone);

        // The rows in the order of the names, the same from every computer, Linux too
        internal static byte[] ContentOf(IEnumerable<Row> rows)
        {
            return Workbook.ContentOf("Measurements", WorkbookColumns, rows.OrderBy(row => row.Photo, StringComparer.OrdinalIgnoreCase).ThenBy(row => row.Photo, StringComparer.Ordinal)
                .Select(row => (IReadOnlyList<string>)[row.Photo, row.MeasuredAt ?? "", "", NumberOf(row.Sharpness), NumberOf(row.Pose), NumberOf(row.Movement), NumberOf((int?)row.Level),
                    row.Level?.GetDisplayName() ?? "", row.WhyNone?.GetDisplayName() ?? ""]));
        }

        private static string NumberOf(int? number) => number?.ToString(CultureInfo.InvariantCulture) ?? "";

        // Only when it differs from the workbook there, so an unchanged one keeps its date, read also while another program has it
        // open, as Excel does. True if written.
        internal static bool Write(DirectoryInfo folder, string name, byte[] content)
        {
            var path = Path.Combine(folder.FullName, name);
            if (File.Exists(path))
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var written = new MemoryStream();
                stream.CopyTo(written);
                if (Workbook.HaveTheSameContent(written.ToArray(), content)) return false;
            }
            Common.WriteThroughAHiddenFile(path, content);
            return true;
        }
    }
}
