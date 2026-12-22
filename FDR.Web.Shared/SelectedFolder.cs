namespace FDR.Web.Shared
{
    // The folder selected last in a folder selector of the web (its Select), where a selector opened from an empty field starts.
    // One for the whole web, as it's one process: the same for every page, field and browser tab, so the folder of the last run,
    // or one next to it, is at hand on each page, e.g. for the functions run one after the other. Kept until the web stops.
    public sealed class SelectedFolder
    {
        private volatile string? folder;

        public string? Folder
        {
            get => folder;
            set => folder = value;
        }
    }
}
