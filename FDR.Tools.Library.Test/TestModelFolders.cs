using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;

namespace FDR.Tools.Library.Test
{
    // AI model folders for the library's and the web's tests: made-up files, the learned ones of zeros at their sizes, but the
    // native library if one is given, with model.json naming them with their fingerprints, as the package's would
    public static class TestModelFolders
    {
        // model.json changed as the test says, e.g. another format
        public static void Write(Platform platform, string folder, Action<JObject>? change = null, string? runtime = null)
        {
            Directory.CreateDirectory(folder);
            var files = new JObject();
            foreach (var name in new[] { AiModel.ModelFileName, AiModel.RuntimeFileNameOn(platform) }.Concat(AiModel.LearnedFiles.Keys))
            {
                var path = Path.Combine(folder, name);
                if (runtime != null && name == AiModel.RuntimeFileNameOn(platform))
                    File.Copy(runtime, path);
                else if (AiModel.LearnedFiles.TryGetValue(name, out var bytes))
                {
                    using (var file = File.Create(path)) file.SetLength(bytes);
                    files[name] = fingerprintsOfZeros.GetOrAdd(bytes, _ => FingerprintOf(path));
                    continue;
                }
                else
                    File.WriteAllText(path, $"made-up {name}");
                files[name] = FingerprintOf(path);
            }
            var description = new JObject { ["Version"] = 1, ["System"] = AiModel.SystemOf(platform), ["Format"] = AiModel.Format, ["Runtime"] = AiModel.RuntimeVersion, ["Files"] = files };
            change?.Invoke(description);
            File.WriteAllText(Path.Combine(folder, AiModel.DescriptionFileName), description.ToString());
        }

        public static string FingerprintOf(string path)
        {
            using var stream = File.OpenRead(path);
            return Convert.ToHexStringLower(SHA256.HashData(stream));
        }

        // As every test writes the same zeros
        private static readonly ConcurrentDictionary<long, string> fingerprintsOfZeros = new();

        // From the test project's ONNX Runtime package, for the system the tests run on
        public static string NativeLibraryOn(Platform platform, string name) => Path.Combine(AppContext.BaseDirectory, "runtimes", AiModel.SystemOf(platform), "native", name);
    }
}
