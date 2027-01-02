using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace FDR.Tools.Library
{
    // What each command does, in a few paragraphs: the command line's help shows it after the command's usage and options, and
    // the web its summary on the command's page, at its title. So it's worded for both: "the folder" is the command's value on the command
    // line and the folder field in the web, and other commands are named as the web's pages are titled ("as Hash does"). The
    // settings and the options aren't repeated: the command line lists them, and the web's fields have their own help.
    public static class CommandHelp
    {
        // The start of the description, short enough for the web's page to show at its title: the whole of it but for a description
        // that tells its details after a summary
        public static IReadOnlyList<string> SummaryOf(Operation command) => command == Operation.Measure ? MeasureSummary : DescriptionOf(command);

        // The paragraphs, and the points of a list right after the paragraph that introduces them, each starting with "- "
        public static IReadOnlyList<string> DescriptionOf(Operation command)
        {
            return command switch
            {
                Operation.Import =>
                [
                    "Imports memory card content based on the selected configuration."
                ],
                Operation.Hash =>
                [
                    "Creates hidden hash files for the files in the folder, subfolders included, that have none yet. Each file is checked first (the structure of JPG, TIF, Photoshop's PSD and PSB, and the RAW formats, as what the file holds: a TIFF named .jpg is checked as a TIFF, with a warning; other files, like videos, aren't checked, but an empty file isn't whole in any format):",
                    $"- A whole file gets its hash file. If it was marked {Verify.InvalidMarker} before, it gets its name back, and its error file is deleted.",
                    $"- A file that isn't whole gets no hash. It's marked {Verify.InvalidMarker} in its name (IMG_0001.CR3 becomes IMG_0001{Verify.InvalidMarker}.CR3), and an error file next to it tells why.",
                    "The files that have a hash file already are left to Verify. To hash a file again, e.g. after a change Verify refused but you checked by hand, delete its hash file first."
                ],
                Operation.Verify =>
                [
                    "Verifies the files in the folder, subfolders included, against their hidden hash files:",
                    "- A file that matches its hash is intact. An old hash file is renewed to the current version.",
                    "- A file changed with a newer date is accepted if its format's checks pass: a Canon RAW (CR3, CR2, CRW) whose only change is DPP's recipe, or a JPG, TIF, PSD or PSB that's whole. It gets the new hash, with a warning. Any other change is refused, with an error file that tells why.",
                    $"- A damaged file is marked {Verify.InvalidMarker} in its name, with an error file: one changed with its date kept, one changed but not whole, a Canon RAW whose content changed, or an empty one, even if it matches its hash. Its hash file goes with it.",
                    "- A file without a hash file is checked and hashed as Hash does.",
                    $"A file found fine has its error file deleted, and if it was marked {Verify.InvalidMarker}, it gets its name back, e.g. once a damaged file is restored from the backup over the marked one. On the command line, the run ends with exit code {(int)ExitCode.FinishedWithErrors} if it found errors."
                ],
                Operation.Diff =>
                [
                    "Compares the files of the folder to a reference folder."
                ],
                Operation.Cleanup =>
                [
                    "Deletes, in the folder and its subfolders, the files left over:",
                    $"- The RAW files ({RawContent.Names}) of a RAW folder whose JPG was deleted from the JPG folder. Until a RAW of the same type in that RAW folder has its JPG, that type hasn't been converted, so its RAWs stay, with a warning. A RAW marked {Verify.InvalidMarker} always stays. A RAW deleted takes its hash and error files and its XMP sidecars with it.",
                    "- The hash and error files whose files are gone, and in the RAW folders the XMP sidecars whose files are gone, with no file of their name beside them.",
                    "Given a RAW folder, it also deletes the hash and error files of the JPG folder whose files are gone. Given a JPG folder, it also cleans up the RAWs of the RAW folder beside it, and its hash and error files and XMP sidecars whose files are gone.",
                    $"{WhereTheFoldersAre} {AppConfig.RawFolderEmptyDescription}"
                ],
                Operation.Rename =>
                [
                    "Renames the files in the folder that match the configuration's filter, or moves them, as its filename pattern says.",
                    Rename.UnfinishedRenameHelp
                ],
                Operation.Resize =>
                [
                    "Resizes the files matching a filter in the folder based on the selected configuration and saves the resized files with a configurable new name.",
                    $"A photo marked {Verify.InvalidMarker} (by Hash or Verify) isn't resized, with a warning, as its picture may be damaged."
                ],
                Operation.Measure =>
                [
                    .. MeasureSummary,
                    "Each folder of photos is measured on its own: its photos are the RAWs of its RAW folder that still have a JPG in its JPG folder, their own or a modified one, as Cleanup takes them: IMG_0001c.jpg belongs to IMG_0001.CR3, as no digit follows the RAW's name in it. A RAW without any JPG isn't measured, as it has to be converted first, nor a JPG without a RAW (e.g. a phone's photo, a panorama); each is warned of. A folder of JPGs only, e.g. of resized copies, is measured only when it's the folder given itself.",
                    "Given a RAW or a JPG folder itself, it measures its folder of photos, the one above, as if that was given, without the folder's other subfolders.",
                    WhereTheFoldersAre,
                    "Where the camera focused, its AF place, is read from the photo's RAW: the box of what the camera tracked (the eye, the face, the head or the body), else its AF area, in pixels from the picture's top left corner. Each folder says what its photos' AF places are, each photo's in the details.",
                    $"The AF place is read from the RAWs of: {AutofocusReaders.Description}.",
                    $"It measures the sharpness at each photo's AF place on the RAW's own picture, as a JPG may be edited or cropped: in the {Measuring.SquareSize}-pixel square at the eye, at the sharpest spot of the face, the head or the body; with nothing tracked, at every AF point in focus, taking the median of the sharpest three squares; else at the centre of the AF area. A picture of more than {Measuring.ReferenceHeight} rows is measured scaled down to that many, the size the sharpness was calibrated on. It also measures the light there, reads the exposure, and keeps each colour's averages across the picture, to find the shots of a pose later.",
                    $"With the AI model, a separate download, it measures the sharpness and the light at the eye the model finds instead: starting from where the camera focused, the model finds the animal, its head and the eye on it. If that head isn't clear, or its eye isn't sharp and there are other animals in the picture, it searches the whole picture for other heads, and the sharpest clear one decides. Only the eye itself and what's close around it is measured, and a large eye counts as a little sharper than a small one, as the same blur shows less on it; how much is a setting ({nameof(RateSettings)}.{nameof(RateSettings.SharpnessLimits)}.{nameof(SharpnessLimitSets.EyeSizeCorrection)}, {DefaultRateSettings.SharpnessLimits.EyeSizeCorrection} thousandths for an eye twice as large unless set otherwise, 0 turns it off). Where no eye can be seen on a clear head, the place that looks the most like one is measured. A photo without a clear head is {Level.Trash.GetDisplayName()} if another photo of its burst shows one where the camera focused, as its head is hidden, cut off or blurred then; the shots of a burst are at most {Levels.LongestPauseInABurstSeconds} seconds apart, each from the next. If none of them shows one there, e.g. in a landscape, it's judged at its AF place, as without the model. It takes about 4 seconds a photo on the computer's own processor or about 2 on a separate graphics card, longer where the whole picture is searched, and nothing is sent anywhere. Photos measured without the model are measured again when it's used; turned off ({nameof(RateSettings)}.{nameof(RateSettings.AiModel)}.{nameof(AiModelSettings.Use)}), the photos are judged at their AF places, without measuring them again. Photos measured with an older model than the installed one keep their measurements, and the run says how many there are and how to measure them again. How to install it: {AiModel.InstallPage}",
                    $"Each photo gets a level from its own sharpness: {LevelsDescription}, by the limits in the settings, a set of them for each of these places: {LimitsDescription}. The sharpness is shown in thousandths: a perfectly sharp edge, from dark to light from one pixel to the next, measures 500, a slanted one up to 707. A photo whose camera tracked the body, or recorded only its AF area with no point in focus, gets none, as that doesn't tell how sharp the eye is or where the camera focused, nor one whose RAW holds only a small preview. Each folder says how many photos have each level, each photo's in the details.",
                    $"The measurements are kept in a hidden file in each folder of photos, {MeasurementsFile.FileName}, and taken from it in the next run while the photo's file is unchanged; a renamed photo is found by its hash file, or by its size, date and shooting time. Each folder says how its photos were measured, each photo's measures in the details.",
                    $"The shots of a pose are found by each colour's averages across and down the picture, the background's slow change taken off. Two shots taken within {DefaultRateSettings.Poses.TimeWindowSeconds} seconds of each other are one pose when they're {DefaultRateSettings.Poses.LikenessPercent}% alike or more, with the frame moved up to {DefaultRateSettings.Poses.FrameShiftPercent}% of its width and height, and the camera focused on the same spot, moved with the frame; these are the defaults, set in the settings. With the AI model the head of the animal the camera focused on is compared too: two photos whose heads are different, e.g. turned or with the beak open, aren't of one pose, unless they're of a movement or neither head is clear. The model looks once more at photos measured before their heads were compared, and at those near a photo added later. Each pose gathers around its sharpest shot not in one yet, so it holds the shots alike to that one. A run of shots each of whose neighbours within a second are mostly of other poses is a movement, e.g. a bird flying, when it lasts at least {DefaultRateSettings.Movements.ShortestSeconds.ToString(CultureInfo.InvariantCulture)} s, with {Poses.LeastShotsASecond} shots for each of these seconds.",
                    $"Best means the best of its pose, not a good picture: the sharpest shot of a pose that has the pose's usual light, not much darker nor burnt out, only if it's very sharp; in a movement, up to {DefaultRateSettings.Movements.BestPerMovement} of its sharpest shots, each of another pose and very sharp, instead of the best of each pose. A photo without a level is never Best, but it belongs to its pose. Each folder says how many poses and movements it has, each photo's pose in the details.",
                    $"The Excel list, turned on in the settings ({nameof(RateSettings)}.{nameof(RateSettings.ExcelList)}.{nameof(ExcelListSettings.Write)}, off by default): each folder of photos gets one, named {DefaultRateSettings.ExcelList.Name} unless set otherwise ({nameof(RateSettings)}.{nameof(RateSettings.ExcelList)}.{nameof(ExcelListSettings.Name)}; {{{Rename.PFOLDER}}} is the folder's name, and {{{Rename.PFOLDER}:0,6}} its first 6 characters), with a row for each photo measured, in the order of their names, and these columns: {string.Join("; ", MeasurementsWorkbook.Columns)}. The sharpness is given only with a level that comes from it, the level as its number ({string.Join(", ", Enum.GetValues<Level>().Select(level => $"{(int)level} {level.GetDisplayName()}"))}) and in words, the size in the frame empty for now. It's written only when it changed, so an unchanged list keeps its date. Its columns may change without notice.",
                    $"The XMP sidecars, turned on in the settings ({nameof(RateSettings)}.{nameof(RateSettings.XmpSidecars)}.{nameof(XmpSidecarSettings.Write)}, off by default): each photo's RAW gets its level's rating in its sidecar, named as the RAW with .xmp in place of its extension ({XmpSidecar.NameOf("260823_0101.CR3")} beside 260823_0101.CR3), as Lightroom, Bridge and Capture One read them, and digiKam with its option for it; darktable doesn't, as it reads its own 260823_0101.CR3.xmp. A JPG gets none. The rating of each level is set in the settings ({nameof(RateSettings)}.{nameof(RateSettings.XmpSidecars)}.{nameof(XmpSidecarSettings.Ratings)}), by default {string.Join(", ", Enum.GetValues<Level>().Select(level => $"{level.GetDisplayName()}: {XmpRatings.WordsOf(DefaultRateSettings.XmpSidecars.Ratings.Of(level))}"))}; each one of these: {string.Join(", ", XmpRatings.Choices.OfType<int>().Select(rating => string.Create(CultureInfo.InvariantCulture, $"{XmpRatings.WordsOf(rating)} ({rating})")))}, or empty (null) to leave that level's photos alone. Only the rating changes, and the keywords below if turned on, everything else in a sidecar is kept. A rating already set, by hand or by another program, is kept unless set otherwise ({nameof(RateSettings)}.{nameof(RateSettings.XmpSidecars)}.{nameof(XmpSidecarSettings.ReplaceRatings)}, off by default); {XmpRatings.WordsOf(0)}, 0, counts as none. Its own ratings are updated in each run, unless changed by hand since. When one no longer applies, e.g. as its level is left alone now, what was there before is put back, and a sidecar made just for what Measure writes is deleted, as what was written and what was there before are kept with the measurements. A sidecar is written only when it changes, so an unchanged one keeps its date.",
                    $"The poses as keywords, turned on in the settings ({nameof(RateSettings)}.{nameof(RateSettings.XmpSidecars)}.{nameof(XmpSidecarSettings.PoseKeywords)}, off by default, with the XMP sidecars): each photo measured gets its pose and its movement, if it's in one, as keywords under {XmpSidecar.Parent}, e.g. Pose 012 and Movement 03, numbered with as many digits as the folder has poses and movements, so they sort right. The shots of a pose can then be picked together, and deleting {XmpSidecar.Parent} from the keyword list after the culling deletes them all. They go out with exported pictures, unless left out on export. Everything under {XmpSidecar.Parent} is Measure's: replaced in each run, so one deleted by hand comes back while they're turned on; turned off, the ones it wrote are taken out in the next run. The other keywords are kept.",
                    $"FastStone's marks, turned on in the settings ({nameof(RateSettings)}.{nameof(RateSettings.FastStoneMarks)}.{nameof(FastStoneMarkSettings.Write)}, off by default), on Windows only, as FastStone is: each photo's JPGs get its level's mark in FastStone Image Viewer's database, the tag or a rating, so the culling there starts with them. The modified ones, e.g. IMG_0001c.jpg, get it too, but never the one for {Level.Trash.GetDisplayName()}, and a panorama, named by its first and last photo (IMG_0010-0015p.jpg), gets none. {DefaultRateSettings.FastStoneMarks.Files.GetDisplayName()} by default, or the RAWs, or both ({nameof(RateSettings)}.{nameof(RateSettings.FastStoneMarks)}.{nameof(FastStoneMarkSettings.Files)}: {string.Join(", ", Enum.GetNames<MarkedFiles>()[..^1])} or {Enum.GetNames<MarkedFiles>()[^1]}). The database is {FastStoneMarkSettings.DatabaseFileName} in FastStone's folder, %LOCALAPPDATA%\\{string.Join('\\', FastStoneMarkSettings.OwnFolder)}, unless set otherwise ({nameof(RateSettings)}.{nameof(RateSettings.FastStoneMarks)}.{nameof(FastStoneMarkSettings.DatabaseFolder)}), e.g. where FastStone was told to keep it. FastStone has to be closed: if it's open at the start, Measure stops; if it's opened while it runs, the folders' marks are left out with an error, and running Measure again takes seconds, as the measurements are kept. The mark of each level is set in the settings ({nameof(RateSettings)}.{nameof(RateSettings.FastStoneMarks)}.{nameof(FastStoneMarkSettings.Marks)}), by default {string.Join(", ", Enum.GetValues<Level>().Select(level => $"{level.GetDisplayName()}: {FastStoneMarks.WordsOf(DefaultRateSettings.FastStoneMarks.Marks.Of(level))}"))}; each one of these: {string.Join(", ", FastStoneMarks.Choices.OfType<int>().Select(mark => string.Create(CultureInfo.InvariantCulture, $"{FastStoneMarks.WordsOf(mark)} ({mark})")))}, or empty (null) to leave that level's photos alone. Measure's mark is the file's whole mark: the tag clears the rating, and a rating the tag. A file already tagged or rated is kept unless set otherwise ({nameof(RateSettings)}.{nameof(RateSettings.FastStoneMarks)}.{nameof(FastStoneMarkSettings.ReplaceMarks)}, off by default). Measure's own marks are updated in each run, unless changed by hand since, and Measure takes its tag off a photo rated by hand since. When a mark no longer applies, e.g. as its level is left alone now, what was there before is put back, as what was written and what was there before are kept with the measurements. A folder FastStone hasn't opened yet is added to its list. FastStone keeps the marks by the folder's path and the file's name, so a folder renamed in FastStone keeps them, and one renamed elsewhere loses them there."
                ],
                Operation.Convert =>
                [
                    "Converts the RAW files matching a filter in the folder to JPGs based on the selected configuration. Each JPG is the largest JPEG image its RAW holds (the one the camera made), with the RAW's EXIF data. A RAW whose JPG exists already (e.g. one the camera saved with it) is left alone."
                ],
                Operation.FolderInfo =>
                [
                    "Lists the folder and each of its subfolders with the number and size of their files, by file type (.JPG and .jpg are one), then the same for the whole folder, and at the end its status:",
                    "- the photos and videos, and how many of them have no hash file yet;",
                    $"- the ones marked {Verify.InvalidMarker}, and the error files;",
                    "- the RAW files, the hash and error files and the XMP sidecars that Cleanup would delete, and the RAW files it would keep as their type has no JPG;",
                    "- the imports that didn't finish.",
                    "It changes nothing. With verbose output, the files of the status are named."
                ],
                Operation.Library =>
                [
                    $"Updates the photo library, a list of all your photos ({RawContent.Names}, JPG and HEIC) with their shooting info, kept on this computer. The photos themselves are only read, never changed. It works only on Windows so far.",
                    "Given a folder, it updates that folder with its subfolders, and adds it to the library if it isn't in it yet. Without one, it updates every folder of the library. Hidden files and folders are left out, and so are videos.",
                    "Every folder is listed, but only the new photos, and the ones with another size or modify date than before, are read. So the first update can take hours, and the later ones only minutes. It can be stopped at any time: what was read is saved, and the next update goes on from there.",
                    "- A photo renamed or moved is found again by its hash file, or by its size, modify date and shooting time.",
                    "- A photo that's gone stays in the library, marked as missing. It's found again when it's back.",
                    "- A folder that can't be reached, e.g. as the NAS is turned off, is left out with a warning, and none of its photos is marked as missing."
                ],
                Operation.Help =>
                [
                    "Shows this help: the commands and their options, or for a given command its own help, with what it does and the settings of its configurations."
                ],
                Operation.Web =>
                [
                    "Starts the web, where the commands can be run in a browser, and opens it in the browser. It runs until it's stopped with Ctrl+C."
                ],
                _ => throw new ArgumentOutOfRangeException(nameof(command))
            };
        }

        private static IReadOnlyList<string> MeasureSummary =>
        [
            "Measures how sharp the photos of the folder are, subfolders included, and finds the best of each pose.",
            "A photo to measure is a RAW of the RAW folder with its JPG, also a modified one, in the JPG folder, as the settings set them; each folder of photos is measured on its own.",
            $"The sharpness is measured on the RAW: at the eye of the animal the AI model finds, if it's installed, else where the camera focused: at the eye, the face, the head or the body it tracked, else in its AF area. Each photo gets a level, {LevelsDescription}, by the limits in the settings; the sharpest shot of each pose is {Level.Best.GetDisplayName()}.",
            "The measurements are kept in each folder, and the next run takes them while the photos are unchanged.",
            "Its outputs, each turned on in the settings: an Excel list in each folder, the ratings and the poses as keywords in the RAWs' XMP sidecars, and FastStone's marks, on Windows."
        ];

        // E.g. "Trash, Soft or Sharp"
        private static string LevelsDescription
        {
            get
            {
                var levels = Enum.GetValues<Level>().Where(level => level != Level.Best).Select(level => level.GetDisplayName()).ToList();
                return $"{string.Join(", ", levels.Take(levels.Count - 1))} or {levels[^1]}";
            }
        }

        // The places with limits of their own, e.g. "Eye; Tracked face or head; AF points in focus"
        private static readonly RateSettings DefaultRateSettings = new();

        private static string LimitsDescription => string.Join("; ", typeof(SharpnessLimitSets).GetProperties().Where(property => property.PropertyType == typeof(SharpnessLimits))
            .Select(property => property.GetCustomAttribute<DisplayAttribute>()!.Name));

        private static readonly string WhereTheFoldersAre = $"Where the RAW and the JPG folders are is set in the configurations file, on the web's Settings page: by default the RAWs are in a folder named {AppConfig.DefaultOf(nameof(AppConfig.RawFolder))}, with their JPGs in the folder above it.";

        public static bool IsPoint(string paragraph)
        {
            return paragraph.StartsWith("- ", StringComparison.Ordinal);
        }

        // As the command line shows it: a blank line before each paragraph, and the points right under their paragraph
        public static void Show(IReporter reporter, Operation command)
        {
            foreach (var paragraph in DescriptionOf(command))
            {
                if (!IsPoint(paragraph)) reporter.Info("");
                reporter.Info(paragraph);
            }
        }
    }
}
