using System.ComponentModel.DataAnnotations;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;

namespace FDR.Tuning
{
    // How a photo is judged: an animal by its head, its eye and its outline, a person in much the same way, and everything else where the camera
    // focused
    [JsonConverter(typeof(StringEnumConverter), typeof(SnakeCaseNamingStrategy))]
    public enum PhotoGroup
    {
        Animals,
        People,
        [Display(Name = "Everything else")]
        EverythingElse
    }

    public static class PhotoGroups
    {
        // By the user's answer, null for one taken out
        public static PhotoGroup? Of(CategoryAnswer answer) => answer switch
        {
            CategoryAnswer.Bird or CategoryAnswer.Mammal or CategoryAnswer.OtherAnimal => PhotoGroup.Animals,
            CategoryAnswer.People => PhotoGroup.People,
            CategoryAnswer.Skip => null,
            _ => PhotoGroup.EverythingElse
        };
    }

    // The keywords the user gives to the photos of the first two groups, in any of the library's languages
    public sealed record GroupKeywords(string Animals, string People)
    {
        // Why they can't be used, or null
        public string? Error => Animals.Length == 0 || People.Length == 0 ? "Give a keyword for both."
            : new[] { Animals, People }.Any(keyword => keyword.IndexOfAny([',', '\n']) >= 0) ? "Give one keyword for each, without a comma."
            : StringComparer.CurrentCultureIgnoreCase.Equals(Animals, People) ? "Give two different keywords."
            : null;

        internal static IReadOnlySet<string> In(IEnumerable<string> keywordLists) =>
            keywordLists.SelectMany(list => list.Split([',', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)).ToHashSet(StringComparer.CurrentCultureIgnoreCase);

        // Null without any keyword, as then it isn't known what the photo shows. One of an animal with a person is the animal's.
        internal PhotoGroup? GroupOf(IEnumerable<string> keywordLists)
        {
            var keywords = In(keywordLists);
            return keywords.Count == 0 ? null : keywords.Contains(Animals) ? PhotoGroup.Animals : keywords.Contains(People) ? PhotoGroup.People : PhotoGroup.EverythingElse;
        }
    }
}
