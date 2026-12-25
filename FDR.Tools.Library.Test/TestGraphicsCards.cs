using System;
using System.IO;
using Microsoft.ML.OnnxRuntime;

namespace FDR.Tools.Library.Test
{
    // Graphics cards for the tests, never this computer's own: none, or a made-up one, for which the tests' ONNX Runtime opens a
    // model on the processor
    internal static class TestGraphicsCards
    {
        public static readonly GraphicsCard Card = new("Test Card", true, 0);

        public static GraphicsCards None { get; } = With((addOnPath, modelPath) => throw new InvalidOperationException("There's no card to open the model on"), []);

        // Given the add-on's path and the model's
        public static GraphicsCards With(Func<string, string, InferenceSession> open, params GraphicsCard[] cards) => new(() => cards, (card, addOnPath, modelPath) => open(addOnPath, modelPath));

        // Another model than the folder's, e.g. one whose looks fail, which the processor then doesn't get
        public static InferenceSession OpenAnother(string modelPath, byte[] model)
        {
            var path = Path.Combine(Path.GetDirectoryName(modelPath)!, "another.onnx");
            File.WriteAllBytes(path, model);
            return new InferenceSession(path);
        }
    }
}
