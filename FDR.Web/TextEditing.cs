using FDR.Tools.Library;

namespace FDR.Web
{
    // What a page needs to have the pictures' texts typed: the languages in use, and the list for "Add keywords", each line followed
    // by the ones below it
    public sealed record TextEditing(IReadOnlyList<LibraryLanguage> Languages, IReadOnlyList<KeywordLine> Keywords);
}
