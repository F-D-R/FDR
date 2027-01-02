# FDR Tools

Tools for photographers who keep their photos in folders, on a computer or a NAS. FDR Tools copies memory cards into day folders, names the photos by when they were taken, makes JPGs of the RAW files for culling, deletes the RAWs you culled, and keeps the archive safe with checks that find damaged files.

It works on the command line and as a web you open in your own browser, on Windows and Linux.

## What it does

The commands follow a photo's way from the card to the archive:

| Command | What it's for |
|---|---|
| `-import` | Copies a memory card into a folder per day. Skips the photos already imported, can hash and convert while copying, and runs the actions you set, such as a rename. Several cards can go into one import. |
| `-convert` | Makes a JPG of each RAW: the largest JPEG image the camera put inside it, with the RAW's EXIF. Fast, and ready for culling in any viewer. |
| `-rename` | Names the photos by their shooting time, e.g. `261214_001.cr3`, keeping a RAW and its JPG together. With a folder in the pattern, e.g. `RAW/{name}`, it moves them too. |
| `-resize` | Makes smaller copies for the web, a TV or social media. |
| `-measure` | Helps you cull: measures how sharp each photo is where the camera focused, calls it Trash, Soft or Sharp, and finds the best of each pose. It can write this into an Excel list, the RAWs' XMP sidecars and, on Windows, FastStone's marks. It deletes no photos. So far it can judge only those of the Canon EOS R5 and R5 Mark II. More in [How Measure judges a photo](docs/measure.md). |
| `-cleanup` | After culling the JPGs: deletes the RAWs whose JPG you deleted. Try it with `-simulate` first, which deletes nothing. |
| `-hash` | Gives each photo a small hash file next to it, after checking that the photo is whole. |
| `-verify` | Checks the photos against their hash files. A damaged photo gets `_invalid` in its name, and its name back once it's restored. |
| `-diff` | Compares a folder's files with a reference folder, such as its backup, by their hashes. |
| `-folderinfo` | Counts a folder's files by type, and shows what is hashed, marked or left to clean up. |
| `-library` | Keeps a list of all your photos with their shooting info, on this computer. Give it a folder to add that; it then reads only what's new or changed, and finds renamed and moved photos again. Only on Windows so far. |
| `-web` | Starts the web and opens it in the browser. |

Convert takes RAWs from Canon (CR3, CR2, CRW), Nikon (NEF) and Sony (ARW), and DNG. Hash and Verify take these too, and JPG, TIF, HEIC, PSD and PSB files, and videos (MP4, MOV, AVI).

## What you need

- The [.NET 10](https://dotnet.microsoft.com/download/dotnet/10.0) ASP.NET Core Runtime, which runs both the command line and the web.
- Windows or Linux. On Linux, start the command line as `dotnet FDR.dll`.
- For Measure's better results, the AI model, a separate download: see [The AI model](docs/model.md).

## Getting it

There are no ready-made downloads yet, so build it from the source with the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0):

```
git clone https://github.com/F-D-R/FDR.git
cd FDR
dotnet publish FDR.Web -c Release -o <folder>
```

The folder then holds the web and the command line together.

ImageSharp, the library that reads and writes the images, checks for a licence key when it is built in Release. Put your key in a file named `sixlabors.lic` in the solution folder (git ignores it). Its terms are on [Six Labors' site](https://sixlabors.com).

## First steps

```
FDR -help
FDR -help rename
FDR -web
```

- `-help` lists the commands, the options and the exit codes; `-help <command>` shows one command with all its options.
- `-web` opens the web, by default at `http://localhost:5000`. Each command has its page there, and every field has its help.
- `-import` without a folder looks for memory cards and asks what to do.

## Configurations

A configuration is a named set of settings for a command, such as a rename pattern or a resize size. Import, Rename, Resize and Convert each take one with `-config <name>`, and the web's pages offer them in a list.

They are kept in `configurations.json` in the user's settings folder (`%APPDATA%\FDR` on Windows, `~/.config/FDR` on Linux). It is made from `configurations.initial.json`, which comes with the program, on the first start. `ConfigurationsFile` in `appsettings.json` can put it somewhere else.

You can change them on the web: Save and Save as on each command's page, and the Settings page for the rest. Several computers can share their configurations through a central file on the NAS, set on the Settings page; each computer keeps its own copy, so it works when the NAS can't be reached.

The photo library of `-library` is a file of this computer, `library.db` in `%LOCALAPPDATA%\FDR`. The Settings page can put it somewhere else, best on the computer's own drive, and has a folder for its backup, best on another drive, as the texts you give your photos are only in the library. If the library is missing or damaged, the Library page can start it from its backup, or start an empty one. The web's Library page updates it, all of it or a folder, and adds folders to it. The Problems page lists what you have to resolve: different shots with the same name, one shot under more names, photos with another day in their name, and missing files. The Statistics page counts the library's pictures by year, camera, lens, focal length, exposure, size and file types, all of them or those of a trip or a folder.

## For developers

```
dotnet build FDR.sln
dotnet test FDR.sln
```

- `FDR.Tools.Library`: everything the commands do.
- `FDR`: the command line.
- `FDR.Web`: the web, an ASP.NET Core Razor Pages app.
- `FDR.Web.Shared`: the parts of the web another app can use too: the pages' frame and style, the folder selector, and the filters and the photos of the photo library.
- `FDR.Tuning`: the tool for tuning the AI model and Measure's limits, for the development only, not part of a release. `dotnet run --project FDR.Tuning` starts it at http://localhost:5100. Published to a folder, it can run beside a fresh build, with another `"Port"` in the copy's own `appsettings.json`.
- `FDR.Tools.Library.Test`, `FDR.Test`, `FDR.Web.Test`, `FDR.Tuning.Test`: the tests (NUnit).
- `FDRTools`: the old Windows program, no longer built.
- `docs/analysis.md`: the design notes and the record of the changes.

Debug builds work without the ImageSharp key, with a warning.

## Licence

MIT, see [LICENSE](LICENSE). The libraries it uses are under their own licences: ImageSharp under the Six Labors Split License, XmpCore (which comes with MetadataExtractor) under the BSD 3-Clause License, the others under MIT or Apache 2.0, and Font Awesome Free's icons under CC BY 4.0 and its fonts under the SIL OFL 1.1.
