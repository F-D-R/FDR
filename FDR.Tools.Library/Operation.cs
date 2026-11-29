using System.ComponentModel.DataAnnotations;

namespace FDR.Tools.Library
{
    // What FDR does: on the command line these are the commands (see CommandLine), in the web the runs. Help, Rehash and Web are
    // the command line's own: the web hashes with a Force checkbox, and it is the web. The order is the help's order.
    public enum Operation
    {
        [CommandLineValue("[<command>]")]
        [Display(Description = "Generic help (this screen) or optionally help about a given command")]
        Help,

        [CommandLineValue("[<folder>]")]
        [Display(Description = "Import memory card content or optionally the content of a folder")]
        Import,

        [CommandLineValue("<folder>")]
        [Display(Description = "Create hash of files in a folder")]
        Hash,

        [CommandLineValue("<folder>")]
        [Display(Description = "Recreate hashes of all files in a folder")]
        Rehash,

        [CommandLineValue("<folder>")]
        [Display(Description = "Verify the files in a folder against their saved hash")]
        Verify,

        [CommandLineValue("<folder>")]
        [Display(Description = "Compare the files of a folder to a reference one")]
        Diff,

        [CommandLineValue("<folder>")]
        [Display(Description = "Delete unnecessary raw, hash and err files")]
        Cleanup,

        [CommandLineValue("<folder>")]
        [Display(Description = "Rename image files based on a given configuration")]
        Rename,

        [CommandLineValue("<folder>")]
        [Display(Description = "Resize image files based on a given configuration")]
        Resize,

        [CommandLineValue("<folder>")]
        [Display(Description = "Print folder info to the output")]
        FolderInfo,

        [CommandLineAlias("ui")]
        [Display(Description = "Start the web application")]
        Web
    }
}
