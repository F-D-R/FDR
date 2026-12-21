using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.ML.OnnxRuntime;
using Newtonsoft.Json;

namespace FDR.Tools.Library
{
    // The AI model's settings in Rate's: whether it's used, and the folder it was unzipped into, both this computer's own
    public sealed class AiModelSettings
    {
        [Display(Name = "Use AI model", Description = "Measures the sharpness at the eye the AI model finds, which does better than the camera's AF place but takes about 4 s a photo. Off, or without the model, Rate measures it at the camera's AF place.")]
        [Sync(SyncType.ThisComputersOwn, Reason)]
        public bool Use { get; set; } = true;

        [Display(Name = "Model folder", Description = "The folder the AI model was unzipped into. Empty: the default place, shown below it.")]
        [Sync(SyncType.ThisComputersOwn, Reason)]
        [FolderSetting]
        public string? Folder { get; set; } = "";

        private const string Reason = "whether the AI model is installed, and worth its time, differs from computer to computer";

        internal IEnumerable<string> Errors()
        {
            if (!string.IsNullOrEmpty(Folder) && !Path.IsPathFullyQualified(Folder))
                yield return $"{nameof(RateSettings)}.{nameof(RateSettings.AiModel)}.{nameof(Folder)}: It has to be a full path, e.g. {(OperatingSystem.IsWindows() ? @"C:\Model" : "/opt/model")}, or empty for the default place, not \"{Folder}\".";
        }
    }

    public enum AiModelStateType
    {
        NotInstalled,
        CantBeUsed,
        Installed,
    }

    // What the model folder holds, as checked: the package's version and system while it's installed, else why it can't be used.
    // The folder is null where the system has no place for it.
    public sealed record AiModelState(AiModelStateType Type, string? Folder, int? Version, string? System, string? Reason)
    {
        // As the Rate tab shows it
        public string Status => Type switch
        {
            AiModelStateType.Installed => $"Installed: version {Version}, for {AiModel.NameOfSystem(System!)}.",
            AiModelStateType.NotInstalled => $"Not installed in {Folder}. Without it, Rate measures the sharpness at the camera's AF place.",
            _ => $"Can't be used: {Reason}.",
        };
    }

    // The AI model's folder (see docs/model.md): model.json describes it, the package's version, the system it's for, the learned
    // files' format, ONNX Runtime's version and each file's fingerprint, so files of two packages mixed are refused, as the learned
    // files fit only their model and would measure nonsense without an error. Nothing here writes into the folder.
    public static class AiModel
    {
        public const string DescriptionFileName = "model.json";

        public const string ModelFileName = "model.onnx";

        public const string InstallPage = "https://github.com/F-D-R/FDR/blob/master/docs/model.md";

        // The learned files' format this program reads
        internal const int Format = 1;

        // The version of ONNX Runtime's .NET part, which the package's native library has to be, as they come from the same version
        public static string RuntimeVersion { get; } = typeof(OrtEnv).Assembly.GetName().Version!.ToString(3);

        internal static readonly string[] OwnFolder = ["FDR", "Model"];

        // Where the model is looked for, the default place while the setting is empty; null where the system has none, e.g. for a
        // Linux service without a home folder
        public static string? FolderOf(Platform platform, string? folder) => !string.IsNullOrEmpty(folder) ? folder
            : string.IsNullOrEmpty(platform.LocalApplicationDataFolderPath) ? null : Path.Combine([platform.LocalApplicationDataFolderPath, .. OwnFolder]);

        // As .NET names a system, e.g. win-x64, as ONNX Runtime's package has its native libraries
        internal static string SystemOf(Platform platform) => $"{(platform.IsWindows ? "win" : "linux")}-{RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()}";

        // E.g. "Windows x64", "Linux ARM64"
        internal static string NameOfSystem(string system)
        {
            var parts = system.Split('-', 2);
            var name = parts[0] switch { "win" => "Windows", "linux" => "Linux", "osx" => "macOS", _ => parts[0] };
            return parts.Length == 1 ? name : $"{name} {(parts[1].StartsWith("arm", StringComparison.OrdinalIgnoreCase) ? parts[1].ToUpperInvariant() : parts[1])}";
        }

        internal static string RuntimeFileNameOn(Platform platform) => platform.IsWindows ? "onnxruntime.dll" : "libonnxruntime.so";

        // Its files and their fingerprints, without loading anything, as the pages show it
        public static AiModelState Check(Platform platform, string? folder)
        {
            ArgumentNullException.ThrowIfNull(platform);
            var modelFolder = FolderOf(platform, folder);
            if (modelFolder == null) return CantBeUsed(null, "this system has no place for this computer's own data, so the model folder has to be set");
            string[] names;
            try
            {
                names = Directory.Exists(modelFolder) ? Directory.GetFiles(modelFolder).Select(path => Path.GetFileName(path)).ToArray() : [];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return CantBeUsed(modelFolder, $"its folder can't be read: {ex.Message}");
            }
            // Exactly, as Linux tells letter case apart
            if (!names.Contains(DescriptionFileName, StringComparer.Ordinal)) return new(AiModelStateType.NotInstalled, modelFolder, null, null, null);

            Description? description;
            try
            {
                description = JsonConvert.DeserializeObject<Description>(File.ReadAllText(Path.Combine(modelFolder, DescriptionFileName)));
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                return CantBeUsed(modelFolder, $"{DescriptionFileName} can't be read: {ex.Message}");
            }
            if (description?.Version is not > 0) return CantBeUsed(modelFolder, $"{DescriptionFileName} doesn't say the package's version");
            if (string.IsNullOrEmpty(description.System)) return CantBeUsed(modelFolder, $"{DescriptionFileName} doesn't say the system it's for");
            var system = SystemOf(platform);
            if (description.System != system) return CantBeUsed(modelFolder, $"it's the package for {NameOfSystem(description.System)}; this computer needs the one for {NameOfSystem(system)}");
            if (description.Format is not { } format) return CantBeUsed(modelFolder, $"{DescriptionFileName} doesn't say its format");
            if (format > Format) return CantBeUsed(modelFolder, $"its format ({format}) needs a newer version of this program");
            if (format < Format) return CantBeUsed(modelFolder, $"its format ({format}) is an older package's, which this program no longer reads");
            if (string.IsNullOrEmpty(description.Runtime)) return CantBeUsed(modelFolder, $"{DescriptionFileName} doesn't say its ONNX Runtime version");
            if (description.Runtime != RuntimeVersion) return CantBeUsed(modelFolder, $"its ONNX Runtime is {description.Runtime}; this program needs {RuntimeVersion}");
            var files = description.Files ?? [];
            foreach (var needed in new[] { ModelFileName, RuntimeFileNameOn(platform) })
                if (!files.ContainsKey(needed)) return CantBeUsed(modelFolder, $"{DescriptionFileName} doesn't name {needed}");
            foreach (var (name, fingerprint) in files)
            {
                if (!names.Contains(name, StringComparer.Ordinal)) return CantBeUsed(modelFolder, $"{name} is missing");
                try
                {
                    if (!string.Equals(FingerprintOf(Path.Combine(modelFolder, name)), fingerprint, StringComparison.OrdinalIgnoreCase))
                        return CantBeUsed(modelFolder, $"{name} isn't the file {DescriptionFileName} names");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return CantBeUsed(modelFolder, $"{name} can't be read: {ex.Message}");
                }
            }
            return new(AiModelStateType.Installed, modelFolder, description.Version, description.System, null);
        }

        // Before a run uses it: its files, then its native library loaded and asked its version
        public static AiModelState CheckBeforeUse(Platform platform, string? folder)
        {
            var state = Check(platform, folder);
            if (state.Type != AiModelStateType.Installed) return state;
            return RuntimeErrorOf(Path.Combine(state.Folder!, RuntimeFileNameOn(platform))) is string error ? CantBeUsed(state.Folder, error) : state;
        }

        // Let go again, so nothing stays loaded, nor the file locked, before the model is used
        private static string? RuntimeErrorOf(string path)
        {
            var name = Path.GetFileName(path);
            IntPtr library;
            try
            {
                library = NativeLibrary.Load(path);
            }
            catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
            {
                return $"{name} can't be loaded: {ex.Message}";
            }
            try
            {
                // OrtGetApiBase gives the address of two functions, the second of which tells the version
                if (!NativeLibrary.TryGetExport(library, "OrtGetApiBase", out var getApiBase)) return $"{name} isn't ONNX Runtime";
                var apiBase = Marshal.GetDelegateForFunctionPointer<NativeFunction>(getApiBase)();
                var version = Marshal.PtrToStringUTF8(Marshal.GetDelegateForFunctionPointer<NativeFunction>(Marshal.ReadIntPtr(apiBase, IntPtr.Size))());
                return version == RuntimeVersion ? null : $"{name} is ONNX Runtime {version}; this program needs {RuntimeVersion}";
            }
            finally
            {
                NativeLibrary.Free(library);
            }
        }

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate IntPtr NativeFunction();

        private static AiModelState CantBeUsed(string? folder, string reason) => new(AiModelStateType.CantBeUsed, folder, null, null, reason);

        // Reused while a file's size and date stay the same, as about 110 MB take a while, and the Rate tab asks while a folder is typed
        private static readonly ConcurrentDictionary<string, (long Length, DateTime Written, string Fingerprint)> fingerprints = new();

        private static string FingerprintOf(string path)
        {
            var file = new FileInfo(path);
            if (fingerprints.TryGetValue(path, out var known) && known.Length == file.Length && known.Written == file.LastWriteTimeUtc) return known.Fingerprint;
            string fingerprint;
            using (var stream = file.OpenRead()) fingerprint = Convert.ToHexStringLower(SHA256.HashData(stream));
            fingerprints[path] = (file.Length, file.LastWriteTimeUtc, fingerprint);
            return fingerprint;
        }

        // model.json, each file by its name with its SHA-256
        private sealed class Description
        {
            public int? Version { get; set; }

            public string? System { get; set; }

            public int? Format { get; set; }

            public string? Runtime { get; set; }

            public Dictionary<string, string>? Files { get; set; }
        }
    }
}
