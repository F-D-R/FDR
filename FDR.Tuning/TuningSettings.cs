using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;

namespace FDR.Tuning
{
    // What the samples taken over from before the tool came as
    [JsonConverter(typeof(StringEnumConverter), typeof(SnakeCaseNamingStrategy))]
    public enum SampleCategory
    {
        Animal,
        Landscape,
        People,
        Buildings,
        Vehicles,
        Plants,
        SomethingElse
    }

    public static class SampleCategories
    {
        // The ones measured, so their photos are kept as they can be measured again
        public static bool IsAnimal(CategoryAnswer answer) => answer is CategoryAnswer.Bird or CategoryAnswer.Mammal or CategoryAnswer.OtherAnimal;
    }

    // The folder as it's written, with a variable, e.g. <library>/Tuning
    [JsonObject(ItemNullValueHandling = NullValueHandling.Ignore)]
    public sealed class TuningSettings
    {
        // Without a default, so it's chosen on purpose: the answers can't be made again
        public string WorkFolder { get; set; } = "";
    }
}
