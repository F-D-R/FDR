using FDR.Tools.Library;

namespace FDR.Web.Pages
{
    // Measure's settings to show (see the partials beside it), their values, whether the web runs on Windows, and whether they're the
    // Measure page's options, for its run only, without what only the Settings page's Measure tab keeps; with what the model folder holds
    public sealed record RateFieldsModel(RateSettings Settings, bool Windows, bool MeasurePage, AiModelState? AiModelState = null)
    {
        // E.g. Field(nameof(RateSettings.Poses), nameof(PoseSettings.LikenessPercent))
        public RateFieldModel Field(params string[] names) => new(this, RateSettingFields.Of(string.Join('.', names))!);

        // The fields side by side, two at most
        public RateRowModel Row(params RateFieldModel[] fields) => new(fields);

        // E.g. the ratings of the levels, each a field
        public RateGroupModel Group(params string[] names)
        {
            var group = string.Join('.', names);
            return new(group, RateSettingFields.All.Where(field => field.Setting.StartsWith(group + ".", StringComparison.Ordinal)).Select(field => new RateFieldModel(this, field)).ToList());
        }
    }

    public sealed record RateFieldModel(RateFieldsModel Fields, RateSettingField Field)
    {
        public string Id => $"Rate_{Field.Setting.Replace('.', '_')}";

        public string Text => Field.TextIn(Fields.Settings);

        public bool CanBeChanged => Field.CanBeChanged(Fields.Settings, Fields.Windows) && !ModelCantBeUsed;

        // Why it's greyed, if it is, e.g. FastStone's marks off Windows
        public string? Note => ModelCantBeUsed ? Fields.AiModelState!.Status : Fields.Windows ? null : Field.WindowsOnlyNote;

        // The AI model's switch on the Measure page while the model can't be used, as the run would go without it anyway
        private bool ModelCantBeUsed => Fields.MeasurePage && Field.Setting == $"{nameof(RateSettings.AiModel)}.{nameof(AiModelSettings.Use)}"
            && Fields.AiModelState is { Type: not AiModelStateType.Installed };
    }

    public sealed record RateRowModel(IReadOnlyList<RateFieldModel> Fields);

    public sealed record RateGroupModel(string Group, IReadOnlyList<RateFieldModel> Fields);
}
