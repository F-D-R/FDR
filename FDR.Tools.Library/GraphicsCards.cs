using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Microsoft.ML.OnnxRuntime;

namespace FDR.Tools.Library
{
    // One of the computer's graphics cards: its name, empty where the system doesn't tell it, whether it's a separate one, and its
    // place among the computer's, the fastest first
    internal sealed record GraphicsCard(string Name, bool Separate, int Place)
    {
        // The fastest separate one. A processor's built-in graphics is never used, as the AI model runs slower on it than on the
        // processor itself.
        public static GraphicsCard? BestOf(IEnumerable<GraphicsCard> cards) => cards.Where(card => card.Separate).MinBy(card => card.Place);

        // From what ONNX Runtime tells of it: on Linux it has no name, and only NVIDIA's are said to be separate
        public static GraphicsCard From(string? vendor, IReadOnlyDictionary<string, string> details)
        {
            string? DetailOf(string name) => details.TryGetValue(name, out var detail) ? detail : null;
            return new(DetailOf("Description") ?? vendor ?? "", DetailOf("Discrete") == "1",
                int.TryParse(DetailOf("DxgiHighPerformanceIndex") ?? DetailOf("card_idx"), NumberStyles.None, CultureInfo.InvariantCulture, out var place) ? place : int.MaxValue);
        }

        // As the messages name it
        public override string ToString() => Name.Length == 0 ? "the graphics card" : $"the graphics card ({Name})";
    }

    // Finds the computer's graphics cards and opens the AI model on one, given the add-on's path and the model's; or a test's own
    // answers
    internal sealed record GraphicsCards(Func<IReadOnlyList<GraphicsCard>> Find, Func<GraphicsCard, string, string, InferenceSession> Open)
    {
        public static GraphicsCards OfThisComputer { get; } = new(FindOnThisComputer, OpenOnThisComputer);

        // ONNX Runtime's add-on for any maker's graphics card, by the name it gives itself
        private const string AddOn = "WebGpuExecutionProvider";

        private static readonly Lock addOnLock = new();

        private static bool addOnLoaded;

        // Without the add-on, so it isn't even loaded on a computer without a separate card
        private static List<GraphicsCard> FindOnThisComputer() =>
            OrtEnv.Instance().GetHardwareDevices().Where(device => device.Type == OrtHardwareDeviceType.GPU).Select(CardOf).ToList();

        private static GraphicsCard CardOf(OrtHardwareDevice device) => GraphicsCard.From(device.Vendor, device.Metadata.Entries);

        private static InferenceSession OpenOnThisComputer(GraphicsCard card, string addOnPath, string modelPath)
        {
            var environment = OrtEnv.Instance();
            // Once, and kept until the program ends, as ONNX Runtime itself (see AiModel.LoadRuntime)
            lock (addOnLock)
            {
                if (!addOnLoaded) environment.RegisterExecutionProviderLibrary(AddOn, addOnPath);
                addOnLoaded = true;
            }
            var device = environment.GetEpDevices().FirstOrDefault(device => device.EpName == AddOn && CardOf(device.HardwareDevice) == card)
                ?? throw new NotSupportedException("ONNX Runtime's add-on for graphics cards can't use it");
            using var options = AiModelSession.Options();
            options.AppendExecutionProvider(environment, [device], new Dictionary<string, string> { ["powerPreference"] = "high-performance" });
            return new InferenceSession(modelPath, options);
        }
    }
}
