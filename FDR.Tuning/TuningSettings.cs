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

    [JsonObject(ItemNullValueHandling = NullValueHandling.Ignore)]
    public sealed class TuningSettings
    {
        // With a variable, e.g. <library>/Tuning. Without a default, so it's chosen on purpose: the answers can't be made again.
        public string WorkFolder { get; set; } = "";

        public string AnimalKeyword { get; set; } = "animal";

        public string PeopleKeyword { get; set; } = "people";

        [JsonIgnore]
        public GroupKeywords GroupKeywords => new(AnimalKeyword, PeopleKeyword);
    }
}
