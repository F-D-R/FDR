using System.ComponentModel.DataAnnotations;

namespace FDR.Tools.Library
{
    // What FDR does: on the command line these are the commands (see CommandLine), in the web the runs. Help and Web are the
    // command line's own, as the web is the web. The order is the help's, the same as the web's menu. A command names its own options, the ones it
    // can't run without and the ones it may take (MandatoryOptions, OptionalOptions); the shared ones are in CommandLineOption.
    public enum Operation
    {
        [CommandLineValue("[<command>]")]
        [Display(Description = "Show this help, or the help of the given command")]
        Help,

        [CommandLineValue("[<folder>]")]
        [OptionalOptions(CommandLineOption.Config, CommandLineOption.Auto, CommandLineOption.NoActions, CommandLineOption.Force)]
        [Display(Description = "Import memory card content or optionally the content of a folder")]
        Import,

        [CommandLineValue("<folder>")]
        [MandatoryOptions(CommandLineOption.Config)]
        [Display(Description = "Convert RAW files to JPGs (their embedded JPEG images with their EXIF data) based on a given configuration")]
        Convert,

        [CommandLineValue("<folder>")]
        [MandatoryOptions(CommandLineOption.Config)]
        [OptionalOptions(CommandLineOption.Simulate)]
        [Display(Description = "Rename the files in a folder, or move them, based on a given configuration")]
        Rename,

        [CommandLineValue("<folder>")]
        [MandatoryOptions(CommandLineOption.Config)]
        [OptionalOptions(CommandLineOption.Force)]
        [Display(Description = "Resize image files based on a given configuration")]
        Resize,

        [CommandLineValue("<folder>")]
        [OptionalOptions(CommandLineOption.Force)]
        [Display(Description = "Rate the photos in a folder, subfolders included, by how sharp they are, and find the best of each pose")]
        Rate,

        [CommandLineValue("<folder>")]
        [Display(Description = "Check and hash the files in a folder that have no hash yet")]
        Hash,

        [CommandLineValue("<folder>")]
        [Display(Description = "Verify the files in a folder against their hash, and check their changes")]
        Verify,

        [CommandLineValue("<folder>")]
        [MandatoryOptions(CommandLineOption.Reference)]
        [Display(Description = "Compare the files of a folder to a reference one")]
        Diff,

        [CommandLineValue("<folder>")]
        [OptionalOptions(CommandLineOption.Simulate)]
        [Display(Description = "Delete the RAW files whose JPG was deleted, and the hash and error files whose files are gone")]
        Cleanup,

        [CommandLineValue("<folder>")]
        [Display(Description = "Count a folder's files by type, and show its status: hashes, marked files, what Cleanup would delete")]
        FolderInfo,

        [CommandLineValue("[<folder>]")]
        [Display(Description = "Update the photo library, the list of all photos with their shooting info, or only a folder, which is added if it isn't in it yet")]
        Library,

        [CommandLineAlias("ui")]
        [Display(Description = "Start the web, to run the commands in a browser")]
        Web
    }
}
