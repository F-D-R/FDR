namespace FDR.Web
{
    // A page in the menu, with its icon's style (Font Awesome)
    public sealed record MenuItem(string Page, string Name, string Icon)
    {
        // The pages of a sub-menu, which has no page of its own
        public IReadOnlyList<MenuItem> Items { get; init; } = [];
    }

    public static class Menu
    {
        // The button's list, which has every page, in sections with a line between them
        public static IReadOnlyList<IReadOnlyList<MenuItem>> Sections { get; } =
        [
            [
                new("/Import", "Import", "fa-file-import"),
                new("/Convert", "Convert", "fa-file-image"),
                new("/Rename", "Rename", "fa-tag fa-flip-horizontal"),
                new("/Resize", "Resize", "fa-up-right-and-down-left-from-center"),
                new("/Measure", "Measure", "fa-gauge-high"),
                new("/Hash", "Hash", "fa-key"),
                new("/Verify", "Verify", "fa-check"),
                new("/Diff", "Diff", "fa-not-equal"),
                new("/Cleanup", "Cleanup", "fa-trash-can")
            ],
            [
                new("/Library", "Library", "fa-folder-plus"),
                new("/Library/Problems", "Problems", "fa-triangle-exclamation"),
                new("/Library/Statistics", "Statistics", "fa-chart-column"),
                new("", "Data", "fa-database")
                {
                    Items =
                    [
                        new("/Library/Pictures", "Pictures", "fa-images"),
                        new("/Library/Keywords", "Keywords", "fa-sitemap"),
                        new("/Library/Languages", "Languages", "fa-language")
                    ]
                }
            ],
            [
                new("/Output", "Output", "fa-message"),
                new("/Settings", "Settings", "fa-gears fa-flip-horizontal")
            ]
        ];

        // The most used pages are in the bar too, in its own order. It has room for no more than these.
        public static IReadOnlyList<MenuItem> Bar { get; } =
        [
            .. new[] { "/Import", "/Convert", "/Rename", "/Resize", "/Measure", "/Verify", "/Cleanup", "/Output", "/Library/Pictures", "/Settings" }
                .Select(page => Sections.SelectMany(section => section).SelectMany(item => item.Items.Prepend(item)).Single(item => item.Page == page))
        ];
    }
}
