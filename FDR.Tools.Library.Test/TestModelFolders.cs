using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;

namespace FDR.Tools.Library.Test
{
    // AI model folders for the library's and the web's tests: made-up files, the learned ones of zeros at their sizes, but the
    // native library if one is given, with model.json naming them with their fingerprints, as the package's would; those for a graphics
    // card if they're asked for
    public static class TestModelFolders
    {
        // model.json changed as the test says, e.g. another format; files of the contents given, e.g. TinyModel's
        public static void Write(Platform platform, string folder, Action<JObject>? change = null, string? runtime = null, IReadOnlyDictionary<string, byte[]>? contents = null, bool forGraphicsCards = false)
        {
            Directory.CreateDirectory(folder);
            var files = new JObject();
            foreach (var name in new[] { AiModel.ModelFileName, AiModel.RuntimeFileNameOn(platform) }.Concat(AiModel.LearnedFiles.Keys)
                .Concat(forGraphicsCards ? AiModel.GraphicsCardFileNamesOn(platform) : []))
            {
                var path = Path.Combine(folder, name);
                if (runtime != null && name == AiModel.RuntimeFileNameOn(platform))
                    File.Copy(runtime, path);
                else if (contents != null && contents.TryGetValue(name, out var content))
                    File.WriteAllBytes(path, content);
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

        // head.bin with a finder of zeros and the place correction given
        public static byte[] HeadFile(float[] places)
        {
            var numbers = new float[AiModel.Finder + places.Length];
            places.CopyTo(numbers, AiModel.Finder);
            return MemoryMarshal.AsBytes(numbers.AsSpan()).ToArray();
        }

        public const float Summary = 1000;

        // A tiny ONNX model of DINOv2's shape: any square in, a summary of Summary first, then for each 14-pixel patch its numbers,
        // which are its own pixels as they came in, one colour of one pixel each, as SpaceToDepth puts the patch's pixel (row,
        // column), colour c, in channel (row * 14 + column) * 3 + c; so a test works out what a look gives. ONNX's file is a
        // protocol buffer, written here by hand.
        public static byte[] TinyModel(int numbers = AiModel.NumbersOfAPatch, float summary = Summary)
        {
            byte[] graph =
            [
                .. Field(1, Node("SpaceToDepth", ["pixel_values"], ["blocks"], Attribute("blocksize", AiModel.PatchSize))),
                .. Field(1, Node("Slice", ["blocks", "starts", "ends", "axes"], ["patches"])),
                .. Field(1, Node("Reshape", ["patches", "shape"], ["rows"])),
                .. Field(1, Node("Transpose", ["rows"], ["columns"], Attributes("perm", 0, 2, 1))),
                .. Field(1, Node("Concat", ["summary", "columns"], ["last_hidden_state"], Attribute("axis", 1))),
                .. Text(2, "tiny"),
                .. Field(5, Tensor("starts", [1], 0)),
                .. Field(5, Tensor("ends", [1], numbers)),
                .. Field(5, Tensor("axes", [1], 1)),
                .. Field(5, Tensor("shape", [3], 1, numbers, -1)),
                .. Field(5, FloatTensor("summary", [1, 1, numbers], Enumerable.Repeat(summary, numbers).ToArray())),
                .. Field(11, ValueInfo("pixel_values", ["batch", "colors", "height", "width"])),
                .. Field(12, ValueInfo("last_hidden_state", [])),
            ];
            return [.. Number(1, 8), .. Field(8, Number(2, 13)), .. Field(7, graph)];

            static byte[] Node(string operation, string[] inputs, string[] outputs, params byte[][] attributes) =>
                [.. inputs.SelectMany(input => Text(1, input)), .. outputs.SelectMany(output => Text(2, output)), .. Text(4, operation), .. attributes.SelectMany(attribute => Field(5, attribute))];
            static byte[] Attribute(string name, long value) => [.. Text(1, name), .. Number(20, 2), .. Number(3, value)];
            static byte[] Attributes(string name, params long[] values) => [.. Text(1, name), .. Number(20, 7), .. values.SelectMany(value => Number(8, value))];
            static byte[] Tensor(string name, long[] dimensions, params long[] values) =>
                [.. dimensions.SelectMany(dimension => Number(1, dimension)), .. Number(2, 7), .. Text(8, name), .. Field(9, MemoryMarshal.AsBytes(values.AsSpan()).ToArray())];
            static byte[] FloatTensor(string name, long[] dimensions, float[] values) =>
                [.. dimensions.SelectMany(dimension => Number(1, dimension)), .. Number(2, 1), .. Text(8, name), .. Field(9, MemoryMarshal.AsBytes(values.AsSpan()).ToArray())];
            static byte[] ValueInfo(string name, string[] dimensions) =>
                [.. Text(1, name), .. Field(2, Field(1, [.. Number(1, 1), .. (dimensions.Length == 0 ? [] : Field(2, dimensions.SelectMany(dimension => Field(1, Text(2, dimension))).ToArray()))]))];
            static byte[] Text(int field, string text) => Field(field, Encoding.UTF8.GetBytes(text));
            static byte[] Number(int field, long value) => [.. Key(field, 0), .. Varint((ulong)value)];
            static byte[] Field(int field, byte[] content) => [.. Key(field, 2), .. Varint((ulong)content.Length), .. content];
            static byte[] Key(int field, int wireType) => Varint((ulong)(field << 3 | wireType));
            static byte[] Varint(ulong value)
            {
                var bytes = new List<byte>();
                do
                {
                    var low = (byte)(value & 0x7F);
                    value >>= 7;
                    bytes.Add(value == 0 ? low : (byte)(low | 0x80));
                }
                while (value != 0);
                return bytes.ToArray();
            }
        }

        // From the test project's ONNX Runtime package, for the system the tests run on
        public static string NativeLibraryOn(Platform platform, string name) => Path.Combine(AppContext.BaseDirectory, "runtimes", AiModel.SystemOf(platform), "native", name);
    }
}
