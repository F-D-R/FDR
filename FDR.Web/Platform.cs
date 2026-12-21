namespace FDR.Web
{
    // Whether the web runs on Windows, where FastStone's marks are set, for the pages to ask. A service of its own, so the tests
    // can register another and see the web as on Linux.
    public sealed class Platform
    {
        public Platform(bool isWindows)
        {
            IsWindows = isWindows;
        }

        public bool IsWindows { get; }
    }
}
