namespace FDR.Tuning
{
    // Previous and Next of a list shown in pages, numbered from 1
    public sealed record PageLinks(string Page, int Number, int Pages, Func<int, IDictionary<string, string>> AddressOf)
    {
        public static int PagesOf(int count, int onAPage) => Math.Max(1, (count + onAPage - 1) / onAPage);
    }
}
