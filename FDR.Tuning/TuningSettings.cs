using System.ComponentModel.DataAnnotations;
using FDR.Tools.Library;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;

namespace FDR.Tuning
{
    // What a photo shows, by its main subject
    [JsonConverter(typeof(StringEnumConverter), typeof(SnakeCaseNamingStrategy))]
    public enum SampleCategory
    {
        Animal,
        Landscape,
        People,
        Buildings,
        Vehicles,
        Plants,
        [Display(Name = "Something else")]
        SomethingElse
    }

    public static class SampleCategories
    {
        public static readonly IReadOnlyList<SampleCategory> All = Enum.GetValues<SampleCategory>();

        public static string NameOf(SampleCategory category) => category.GetDisplayName();

        // The ones measured, so their photos are kept as they can be measured again
        public static bool IsAnimal(CategoryAnswer answer) => answer is CategoryAnswer.Bird or CategoryAnswer.Mammal or CategoryAnswer.OtherAnimal;
    }

    // A folder the samples come from, with everything below it. The categories it mostly shows only say where to look for them:
    // what a photo shows is the user's answer.
    [JsonObject(ItemNullValueHandling = NullValueHandling.Ignore)]
    public sealed class SampleFolder
    {
        public string Folder { get; set; } = "";

        public List<SampleCategory> Categories { get; set; } = [];
    }

    // The folders as they're written, with variables, e.g. <library>/2024
    [JsonObject(ItemNullValueHandling = NullValueHandling.Ignore)]
    public sealed class TuningSettings
    {
        // Without a default, so it's chosen on purpose: the answers can't be made again
        public string WorkFolder { get; set; } = "";

        public List<SampleFolder> SampleFolders { get; set; } = [];
    }
}
