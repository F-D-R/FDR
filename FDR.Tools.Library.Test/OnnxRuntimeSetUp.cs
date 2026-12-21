using System;
using NUnit.Framework;

namespace FDR.Tools.Library.Test
{
    // ONNX Runtime's native library, loaded once for the whole test run from the test project's own package, as a library once
    // loaded stays held until the program ends and would keep a test's own model folder from being deleted
    [SetUpFixture]
    public class OnnxRuntimeSetUp
    {
        private static readonly Platform ThisComputer = new(OperatingSystem.IsWindows(), "", "");

        public static string RuntimePath { get; } = TestModelFolders.NativeLibraryOn(ThisComputer, AiModel.RuntimeFileNameOn(ThisComputer));

        [OneTimeSetUp]
        public void LoadOnnxRuntime()
        {
            AiModel.LoadRuntime(RuntimePath);
        }
    }
}
