namespace FDR.Web
{
    // A page in the menu, with its icon's style (Font Awesome)
    public sealed record MenuItem(string Page, string Name, string Icon, bool IsInBar)
    {
        // The pages of a sub-menu, which has no page of its own
        public IReadOnlyList<MenuItem> Items { get; init; } = [];
    }

    // The button's list has every page, in sections with a line between them. The most used ones are in the bar too, which has room
    // for no more than these.
    public static class Menu
    {
        public static IReadOnlyList<IReadOnlyList<MenuItem>> Sections { get; } =
        [
            [
                new("/Import", "Import", "fa-file-import", true),
                new("/Convert", "Convert", "fa-file-image", true),
                new("/Rename", "Rename", "fa-tag fa-flip-horizontal", true),
                new("/Resize", "Resize", "fa-up-right-and-down-left-from-center", true),
                new("/Rate", "Rate", "fa-star", true),
                new("/Hash", "Hash", "fa-key", false),
                new("/Verify", "Verify", "fa-check", true),
                new("/Diff", "Diff", "fa-not-equal", false),
                new("/Cleanup", "Cleanup", "fa-trash-can", true)
            ],
            [
                new("/Library", "Library", "fa-images", false),
                new("/Library/Problems", "Problems", "fa-triangle-exclamation", false),
                new("/Library/Statistics", "Statistics", "fa-chart-column", false),
                new("", "Data", "fa-database", false)
                {
                    Items =
                    [
                        new("/Library/Pictures", "Pictures", "fa-pen-to-square", false),
                        new("/Library/Keywords", "Keywords", "fa-sitemap", false),
                        new("/Library/Languages", "Languages", "fa-language", false)
                    ]
                }
            ],
            [
                new("/Output", "Output", "fa-message", true),
                new("/Settings", "Settings", "fa-gears fa-flip-horizontal", true)
            ]
        ];
    }
}
