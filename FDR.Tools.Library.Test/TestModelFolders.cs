using System;
using System.IO;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;

namespace FDR.Tools.Library.Test
{
    // AI model folders for the library's and the web's tests: made-up files, but the native library if one is given, with
    // model.json naming them with their fingerprints, as the package's would
    public static class TestModelFolders
    {
        public const string LearnedFileName = "head.json";

        // model.json changed as the test says, e.g. another format
        public static void Write(Platform platform, string folder, Action<JObject>? change = null, string? runtime = null)
        {
            Directory.CreateDirectory(folder);
            var files = new JObject();
            foreach (var name in new[] { AiModel.ModelFileName, AiModel.RuntimeFileNameOn(platform), LearnedFileName })
            {
                var path = Path.Combine(folder, name);
                if (runtime != null && name == AiModel.RuntimeFileNameOn(platform))
                    File.Copy(runtime, path);
                else
                    File.WriteAllText(path, $"made-up {name}");
                files[name] = FingerprintOf(path);
            }
            var description = new JObject { ["Version"] = 1, ["System"] = AiModel.SystemOf(platform), ["Format"] = AiModel.Format, ["Runtime"] = AiModel.RuntimeVersion, ["Files"] = files };
            change?.Invoke(description);
            File.WriteAllText(Path.Combine(folder, AiModel.DescriptionFileName), description.ToString());
        }

        public static string FingerprintOf(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

        // From the test project's ONNX Runtime package, for the system the tests run on
        public static string NativeLibraryOn(Platform platform, string name) => Path.Combine(AppContext.BaseDirectory, "runtimes", AiModel.SystemOf(platform), "native", name);
    }
}
