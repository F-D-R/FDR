namespace FDR.Web.Shared
{
    public static class LibraryErrors
    {
        // One the user can do something about, so a page shows its message
        public static bool IsOfTheLibraryOrTheSettings(this Exception exception) => exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or PlatformNotSupportedException;
    }
}
