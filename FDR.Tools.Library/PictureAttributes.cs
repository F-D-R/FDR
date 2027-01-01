using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FDR.Tools.Library
{
    // Something the camera recorded about a picture, as the user reads it, e.g. "Aperture" and "f/5.6"
    public sealed record PictureAttribute(string Name, string Text);

    public static class PictureAttributes
    {
        // The ones that are known. Null if there's no library yet, or no picture with this base name in it.
        public static IReadOnlyList<PictureAttribute>? Read(string libraryPath, string baseName) =>
            LibraryDatabase.Read(libraryPath, database => database.Picture(baseName) is { } picture ? Of(picture.Info) : null);

        internal static IReadOnlyList<PictureAttribute> Of(PhotoInfo info)
        {
            (string Name, string? Text)[] all =
            [
                ("Shooting time", info.Captured is { } captured ? $"{TextOf(captured)} {info.TimeZone}".TrimEnd() : null),
                (LibraryProperty.PictureSize.GetDisplayName(), info is { Width: { } width, Height: { } height } ? Text($"{width} × {height} pixels") : null),
                (LibraryProperty.Camera.GetDisplayName(), info.Camera),
                (LibraryProperty.Lens.GetDisplayName(), info.Lens),
                (LibraryProperty.FocalLength.GetDisplayName(), info.FocalLength is { } focalLength ? FocalLengthOf(focalLength) : null),
                ("Focus distance", info.FocusDistance is { } distance ? Text($"{distance:0.##} m") : null),
                (LibraryProperty.Aperture.GetDisplayName(), info.Aperture is { } aperture ? ApertureOf(aperture) : null),
                (LibraryProperty.ShutterSpeed.GetDisplayName(), info.ShutterSpeed is { } shutterSpeed ? ShutterSpeedOf(shutterSpeed) : null),
                (LibraryProperty.Iso.GetDisplayName(), info.Iso is { } iso ? Text($"{iso}") : null),
                ("Exposure compensation", info.ExposureCompensation is { } compensation ? ExposureCompensationOf(compensation) : null),
                ("GPS position", info is { Latitude: { } latitude, Longitude: { } longitude } ? Text($"{latitude:0.#####}, {longitude:0.#####}") : null),
                ("Altitude", info.Altitude is { } altitude ? Text($"{altitude:0.#} m") : null)
            ];
            return all.Where(attribute => attribute.Text != null).Select(attribute => new PictureAttribute(attribute.Name, attribute.Text!)).ToList();
        }

        // With its hundredths, if the camera wrote them
        public static string TextOf(DateTime time) => time.ToString(time.Ticks % TimeSpan.TicksPerSecond > 0 ? "yyyy-MM-dd HH:mm:ss.ff" : "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

        internal static string FocalLengthOf(double focalLength) => Text($"{focalLength:0.#} mm");

        internal static string ApertureOf(double aperture) => Text($"f/{aperture:0.#}");

        // As the cameras show it: a fraction up to 1/4 s, and longer ones in seconds
        internal static string ShutterSpeedOf(double seconds) => seconds > 0 && seconds < 0.28 ? Text($"1/{1 / seconds:0} s") : Text($"{seconds:0.#} s");

        internal static string ExposureCompensationOf(double compensation) => Text($"{compensation:+0.#;-0.#;0} EV");

        private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
    }
}
