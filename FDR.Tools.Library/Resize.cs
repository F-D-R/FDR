using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Processing;
using SixLabors.ImageSharp.Processing.Processors.Transforms;
using SixLabors.ImageSharp.Formats.Jpeg;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;

namespace FDR.Tools.Library
{
    // Resizing a folder reports through the IReporter it gets; resizing one file and the help text are static
    public sealed class Resize
    {
        // The end of the temporary name a resized image is written under, "." + its name + this, before it gets its name
        internal const string TemporaryEnd = ".resizing";

        private readonly IReporter reporter;

        public Resize(IReporter reporter)
        {
            ArgumentNullException.ThrowIfNull(reporter);
            this.reporter = reporter;
        }

        // The encoder's color type for a configuration's JpgColorType; none for default, so the encoder keeps the source's
        internal static JpegColorType? EncoderColorTypeOf(JpgColorType colorType)
        {
            return colorType switch
            {
                JpgColorType.@default => null,
                JpgColorType.ycbcr_444 => JpegColorType.YCbCrRatio444,
                JpgColorType.ycbcr_422 => JpegColorType.YCbCrRatio422,
                JpgColorType.ycbcr_420 => JpegColorType.YCbCrRatio420,
                JpgColorType.ycbcr_411 => JpegColorType.YCbCrRatio411,
                JpgColorType.ycbcr_410 => JpegColorType.YCbCrRatio410,
                JpgColorType.luminance => JpegColorType.Luminance,
                JpgColorType.rgb => JpegColorType.Rgb,
                JpgColorType.cmyk => JpegColorType.Cmyk,
                JpgColorType.ycck => JpegColorType.Ycck,
                _ => throw new InvalidDataException($"Invalid JPG color type: {colorType}")
            };
        }

        // The resize's filter for a configuration's ResizeSampler: the known resampler of the same name
        internal static IResampler SamplerOf(ResizeSampler sampler)
        {
            return sampler switch
            {
                ResizeSampler.bicubic => KnownResamplers.Bicubic,
                ResizeSampler.box => KnownResamplers.Box,
                ResizeSampler.catmull_rom => KnownResamplers.CatmullRom,
                ResizeSampler.hermite => KnownResamplers.Hermite,
                ResizeSampler.lanczos2 => KnownResamplers.Lanczos2,
                ResizeSampler.lanczos3 => KnownResamplers.Lanczos3,
                ResizeSampler.lanczos5 => KnownResamplers.Lanczos5,
                ResizeSampler.lanczos8 => KnownResamplers.Lanczos8,
                ResizeSampler.mitchell_netravali => KnownResamplers.MitchellNetravali,
                ResizeSampler.nearest_neighbor => KnownResamplers.NearestNeighbor,
                ResizeSampler.robidoux => KnownResamplers.Robidoux,
                ResizeSampler.robidoux_sharp => KnownResamplers.RobidouxSharp,
                ResizeSampler.spline => KnownResamplers.Spline,
                ResizeSampler.triangle => KnownResamplers.Triangle,
                ResizeSampler.welch => KnownResamplers.Welch,
                _ => throw new InvalidDataException($"Invalid resize sampler: {sampler}")
            };
        }

        // How the decoder handles the photo's color profile: as configured, but with ClearMetadata always converted to sRGB, as
        // the profile is cleared, and a photo in another color space (e.g. Adobe RGB) would show wrong colors without it
        internal static SixLabors.ImageSharp.Formats.ColorProfileHandling DecoderColorProfileHandlingOf(ResizeConfig config)
        {
            if (config.ClearMetadata) return SixLabors.ImageSharp.Formats.ColorProfileHandling.Convert;
            return config.ColorProfileHandling switch
            {
                ColorProfileHandling.preserve => SixLabors.ImageSharp.Formats.ColorProfileHandling.Preserve,
                ColorProfileHandling.compact => SixLabors.ImageSharp.Formats.ColorProfileHandling.Compact,
                ColorProfileHandling.convert => SixLabors.ImageSharp.Formats.ColorProfileHandling.Convert,
                _ => throw new InvalidDataException($"Invalid color profile handling: {config.ColorProfileHandling}")
            };
        }

        public static void ShowResizeHelp(IReporter reporter)
        {
            CommandHelp.Show(reporter, Operation.Resize);
            reporter.Info("");
            reporter.Info($"The settings of a resize configuration, in the {nameof(AppConfig.ResizeConfigs)} section of the configurations file:");
            Common.ShowAttributeHelp(reporter, SettingHelp.DescriptionsOf<ResizeConfig>(SettingHelpForm.ConfigurationsFile));
            Rename.ShowFilenamePatternHelp(reporter);
        }

        public void ResizeFile(FileInfo file, string destFullName, ResizeConfig config, bool force = false)
        {
            ArgumentNullException.ThrowIfNull(config);
            config.Validate();
            ArgumentNullException.ThrowIfNull(file);
            if (!file.Exists) throw new FileNotFoundException("File doesn't exist!", file.FullName);
            if (!force && File.Exists(destFullName)) throw new IOException($"Destination file already exists, use {CommandLine.NameOf(CommandLineOption.Force)} to overwrite it: {destFullName}");

            var destFolder = Path.GetDirectoryName(destFullName);
            if (destFolder != null && !Directory.Exists(destFolder))
            {
                reporter.Verbose($"Creating destination folder {destFolder}");
                Directory.CreateDirectory(destFolder);
            }

#if RELEASE
            reporter.Verbose($"Resizing file {file.Name} to {Path.GetFileName(destFullName)}");
#else
            reporter.Verbose($"Resizing file {file.FullName} to {destFullName}");
#endif

            int maxWidth = config.MaxWidth;
            int maxHeight = config.MaxHeight;

            var decoderOptions = new SixLabors.ImageSharp.Formats.DecoderOptions() { ColorProfileHandling = DecoderColorProfileHandlingOf(config) };
            using (Image image = Image.Load(decoderOptions, File.ReadAllBytes(file.FullName)))
            {
                // Turned upright by its orientation first, which the turn removes: a camera stores a portrait shot lying, so the
                // box applies to the photo as it's shown, and the image stands even with its metadata cleared
                image.Mutate(x => x.AutoOrient());

                ResizeMode resizeMode = ResizeMode.Max;
                bool resize = true;
                switch (config.ResizeMethod)
                {
                    case ResizeMethod.fit_in:
                        resize = (image.Width != maxWidth && image.Height != maxHeight) || (image.Width == maxWidth && image.Height > maxHeight) || (image.Height == maxHeight && image.Width > maxWidth);
                        break;
                    case ResizeMethod.max_width:
                        resize = image.Width != maxWidth;
                        maxHeight = int.MaxValue;
                        break;
                    case ResizeMethod.max_height:
                        resize = image.Height != maxHeight;
                        maxWidth = int.MaxValue;
                        break;
                    case ResizeMethod.stretch:
                        resize = image.Width != maxWidth || image.Height != maxHeight;
                        resizeMode = ResizeMode.Stretch;
                        break;
                }

                if (resize)
                    image.Mutate(x => x.Resize(new ResizeOptions() { Size = new Size(maxWidth, maxHeight), Mode = resizeMode, Sampler = SamplerOf(config.ResizeSampler) }));

                // The output is sharpened, resized or not (a photo already of the size)
                if (config.Sharpening == Sharpening.gaussian)
                    image.Mutate(x => x.GaussianSharpen(config.SharpeningSigma));

                if (config.ClearMetadata) ClearMetadata(image);

                var encoder = new JpegEncoder() { Quality = config.JpgQuality, ColorType = EncoderColorTypeOf(config.JpgColorType) };
                // Written under a temporary name next to it, and given its name once it's complete, so a resize cut off while it
                // writes (a lost connection, a crash, a second Ctrl+C) leaves no broken image under that name, which the next run
                // would take for its finished output. The temporary name is a helper file's (a dot in front, see
                // Verify.IsHelperFile), so no command takes a leftover for a photo, and the next resize to the same name writes
                // over it. One more rename per image: about 13 ms on the NAS, next to about 130 ms for the resize.
                var temporaryFullName = Path.Combine(Path.GetDirectoryName(destFullName) ?? "", "." + Path.GetFileName(destFullName) + TemporaryEnd);
                var written = false;
                try
                {
                    using (var output = new FileStream(temporaryFullName, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        written = true;     // it's ours from here, to delete if it doesn't get its name
                        image.Save(output, encoder);
                    }
                    // Without force the name is only taken if it's still free, even if a resize running in parallel has just
                    // written it
                    File.Move(temporaryFullName, destFullName, force);
                }
                catch when (written)
                {
                    try
                    {
                        File.Delete(temporaryFullName);
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    {
                        // Left for the next resize to that name, which writes over it
                    }
                    throw;
                }
            }

            static void ClearMetadata(Image image)
            {
                var md = image.Metadata;
                md.ExifProfile = null;
                md.IccProfile = null;
                md.XmpProfile = null;
                md.IptcProfile = null;
            }
        }

        public void ResizeFilesInFolder(DirectoryInfo folder, ResizeConfig config, List<ExifFile>? allFiles = null, bool force = false, CancellationToken token = default)
        {
            ArgumentNullException.ThrowIfNull(config);
            config.Validate();
            ArgumentNullException.ThrowIfNull(folder);
            if (!folder.Exists) throw new DirectoryNotFoundException($"Folder doesn't exist! ({folder.FullName})");

            var filter = config.FileFilter;
            if (string.IsNullOrWhiteSpace(filter)) filter = "*.*";
            reporter.Info($"Resizing {filter} files in {folder.FullName} ({config.Summary()}) to \"{config.FilenamePattern}\"");

            var dirFiles = Common.GetFilesWithOutput(reporter, folder, "*.*", false, token);
            if (allFiles == null)
                allFiles = dirFiles;
            else
                allFiles.Merge(dirFiles);

            var files = Common.GetFilesWithOutput(reporter, allFiles, folder, filter, false);
            int fileCount = files.Count;

            // In the order of the names, which only {counter} shows: a resize usually follows the rename, whose names are in
            // its order already
            var orderedFiles = files.OrderBy(f => f.FullName).ToList();
            // {counter:auto} gets its number of digits from the files of this run, as in Rename. The rename configuration is a new
            // one, so the configuration given here doesn't change.
            var renameConfig = config.GetNewRenameConfig();
            renameConfig.FilenamePattern = Rename.WithCounterDigits(renameConfig.FilenamePattern, fileCount);
            int done = 0;
            reporter.Progress(0, fileCount);

            // Several images at a time, as many as there are processors (4 on a Pi), at most 8: more brought no speed-up in the
            // measurements, only used more memory (each image needs the memory of a whole decoded photo)
            Common.ParallelForEach(Enumerable.Range(0, orderedFiles.Count), Math.Min(Environment.ProcessorCount, 8), token, finished => $"Resize cancelled after {finished} of {fileCount} files! The files resized so far are complete.", index =>
            {
                var file = orderedFiles[index];
                try
                {
                    // A photo marked invalid is damaged as far as anyone knows, and ImageSharp decodes a damaged JPG without
                    // complaint, so its resized copy would show the damage under a clean name, as a new, whole file. It keeps its
                    // number all the same, so the others get the same names when it's resized after a restore.
                    if (Verify.IsMarkedInvalid(file.Name))
                        reporter.Warning($"{file.Name} is marked {Verify.InvalidMarker}, so it isn't resized: its picture may be damaged.");
                    else
                    {
                        // The counter is the file's place in the ordered list, so it doesn't depend on which resize finishes first
                        var newFullName = Rename.CalculateJpgFileName(file, renameConfig, index + 1);

                        ResizeFile(file.FileInfo, newFullName, config, force);
                    }
                }
                catch (Exception ex)
                {
                    if (config.StopOnError) throw;
                    reporter.Error($"Failed to resize {file.Name}, skipping it: {ex.Message}");
                }
                reporter.Progress(Interlocked.Increment(ref done), fileCount);
            });

        }
    }
}
