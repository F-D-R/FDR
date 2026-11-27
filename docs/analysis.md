# FDR solution analysis (2026-11-27)

Scope: FDR (CLI), FDR.Tools.Library, FDR.Tools.Library.Test, FDR.Web. FDRTools (legacy VB WinForms) is left out; it is no longer built (52db0bd), but some of its features are not ported yet.

Each fix gets its own commit. Tick an item when its commit lands.

Re-analysed from scratch later the same day, at 8b8a026: the new items (11 onwards) are in the last section, and corrections to the items above are marked "Re-analysis".

## Baseline

- Build: 0 errors. 12 warnings, all about known vulnerabilities in SixLabors.ImageSharp 3.1.11 (4 high, 2 moderate).
- Tests: 253 in total. `ImportYearMonth` is skipped ("Monthly folders don't work yet"). `RenameFilesInFolderToSameNameStopOnErrorFalse` is flaky (failed 3 of 7 runs; see bug 1).
- .NET 8 support ended on 10 November 2026. .NET 10 is the current long-term release (FDR moved to it on 2026-11-27).

## Hosting

- FDR is built and run on a Windows notebook.
- The photos are on a NAS, so every file open, read, date or attribute change is a network round trip. Performance work should count those, not only processor time.
- The Raspberry Pi isn't used any more. It was meant to run regular Verify jobs because it was always on.

## How it fits together

- **FDR** (command-line tool): reads the arguments and calls the library. `-web` starts FDR.Web.
- **FDR.Tools.Library**: all the actual work.
  - Import: finds DCIM folders, picks a config by rules, copies files into date folders, then runs follow-up actions.
  - Rename, Move and Resize: driven by name patterns.
  - Hash, Verify and Diff: use hidden `.md5` files next to each photo.
  - Cleanup: deletes RAW files whose JPG was deleted, plus leftover `.md5`/`.error` files.
  - Config: named configs are read from `appsettings.json`.
- **FDR.Web** (Razor Pages): doesn't run the work itself. It writes the form into a temp config file, starts `FDR.exe` as a child process, and shows that process's console output on the Output page.
- **Tests**: NUnit with FluentAssertions, working on real files in temp folders.
- **Deployment**: `copy_to_pi.bat` copies the Release builds to a Raspberry Pi (not used any more).

## Bugs reproduced

- [x] **1. Two files that get the same new name: either one can win** ([Rename.cs:522](../FDR.Tools.Library/Rename.cs)). This only happens with a pattern that can give two files the same name, such as a pattern without `{counter}` (for example the `exif` config with photos taken in the same second). The files are moved in parallel, so either file can get the name. With `StopOnError=false` the other one keeps its old name, which is accepted. Nothing is overwritten.
  - [x] `RenameFilesInFolderToSameNameStopOnErrorFalse` assumed the older file always wins, so it failed at random. It now checks only what is guaranteed: one file gets the name, the other keeps its own, and nothing is lost.
  - [x] Optional: the skipped file isn't reported, so you don't see which files weren't renamed. Fixed with the rename messages: a yellow warning names it.
- [x] **2. Running a counter rename a second time throws** ([Rename.cs:355](../FDR.Tools.Library/Rename.cs)). *Won't fix: running a rename twice isn't supported.* When a file already has the right name, the counter isn't increased, so the next file is given the same name. Three files renamed to `000101_01…03` fail on the second run with an `IOException`. That's acceptable as long as no file is harmed, and none is: every rename, move and copy in the library refuses to overwrite an existing file.
  - Several sources into the same day: import all but the last source with `-noactions`, and every source after the first with `-force`. The actions then run once, on the last import, over all files.
  - If an import or rename stops with an error, delete the imported folder by hand and redo the import; the source files are still intact. The leftover files usually help find the cause first.
  - Re-analysis correction: one copy does overwrite. Diff's copies into its `diff\` and `plus\` folders go through `Common.CopyFile`, which calls `File.Copy` with overwrite ([Common.cs:267](../FDR.Tools.Library/Common.cs)). Those are copies made by Diff itself, so no photo is harmed; see item 16.
- [x] **3. Resize loses the subfolder for non-JPG files** ([Resize.cs:122](../FDR.Tools.Library/Resize.cs)). The `.jpg` path is rebuilt from the source folder, so the `tv` config writes the resized TIFs next to the originals instead of into `TV\`. `Path.ChangeExtension` fixes it.
  - Fixed with `Path.ChangeExtension`. Outputs that earlier `tv` runs left next to the original TIFs (`<name>tv.jpg`) are not cleaned up; delete them by hand if needed.
- [x] **4. `StopOnError=false` has no effect in Resize** ([Resize.cs:126](../FDR.Tools.Library/Resize.cs)). `.Wait()` wraps every error in an `AggregateException`, but the code only catches `IOException`. One corrupt JPG stops the whole batch.
  - Fixed: the original error is rethrown, any error skips the file with `StopOnError=false`, and each skipped file is reported in red ("Failed to resize …, skipping it: …").

## Likely bugs, from reading the code only (not run)

- [x] **5. The Output auto-refresh blanks the output.** Confirmed in the browser, then fixed: every page redirects with the process id, the Output page shows the latest process without an id, finished processes stay in the list until removed ("Remove" button), View and Cancel/Remove work by id, and the polling stops when the process has finished. Only the Hash page redirects with an `id`. Every other page sends `id=0`, which no process has, so each poll returns an empty string. A reload also removes finished processes, so their output gets blanked too. [Output.cshtml.cs:29](../FDR.Web/Pages/Output.cshtml.cs) compares an id with the list length.
- [x] **6. Import from the web probably hangs.** `SelectImportConfig` always waits for a key press ([Import.cs:276](../FDR.Tools.Library/Import.cs)); `-auto` only skips choosing the source. The prompt has no line break, so it never shows on the Output page either. Confirmed from the command line, then fixed: with `-auto` the config found by the rules is used, or the only config given (the web sends just the selected one). If neither applies, the import stops with a red message instead of waiting. A web import of a scratch card now runs to the end.
- [x] **7. `Processes` isn't thread-safe** ([Process.cs:146](../FDR.Web/Process.cs)). Fixed: the list is private and every access is locked, the Output page draws from a copy, each process's output is locked too, and the output handler writes into its own `ProcessInfo`, created before the process starts.
  - The shared list is changed by both web requests and output callbacks, without locking.
  - The first output lines can be lost, because the process is added to the list only after it has started.
  - ~~Cancel works by list position, and positions shift when finished processes are removed.~~ Fixed with bug 5: it works by id now.
- [x] **8. An interrupted import can't be resumed.** Decided: a clean stop on Ctrl+C, and a marker that makes the next run warn about an unfinished import. Resuming stays manual: delete the folder and import again.
  - [x] Ctrl+C kills the process: the cancellation token never reaches Import. Fixed: the first Ctrl+C during an import lets the current file finish, then stops with a red "Import cancelled after N of M files! Delete the imported folder(s) and import again."; a second Ctrl+C stops at once. The web Cancel still kills the process.
  - [x] Hash, Verify, Diff and Resize stop the same way on the first Ctrl+C: the files in progress finish, no new ones start, and the run ends with "… cancelled after N of M files!" in yellow, as a warning rather than an error, since the user asked for it (exit code 1, because the run didn't finish). Before, Ctrl+C stopped them at once, which could leave an empty `.md5` file (then skipped by the next Hash and reported as changed by Verify) or a half-written resized image. Cancellation doesn't need async: the sync parallel loops take the token too. Rename, Cleanup and the other operations still stop at once.
  - [x] Marker for unfinished imports, so the next run warns in red instead of the yellow "Destination exists … ignoring". Done: a hidden `.<folder>.importing` file next to each destination folder while its import runs, deleted when the copy and the actions are done. The next run then skips that date with a red warning and ends with an error (exit code 1). Checked with an import killed halfway, like a web Cancel.
  - Not done (not chosen): checking the copies against the originals.
  - The next normal import then skips any date whose folder already exists, half-copied or not.
  - Copied files aren't checked against the originals, even though the hashing code exists.
- [ ] **9. `year_month` runs the actions once per day on the same month folder** ([Import.cs:223](../FDR.Tools.Library/Import.cs)). *Deferred: monthly folders aren't designed yet.* This is the known TODO behind the skipped `ImportYearMonth` test. Removing duplicate folder names would stop the repeated renames, but the test also expects the counter to restart every day, which the rename doesn't support. Needs a design first.
  - Re-analysis: one of the import configs in `appsettings.json` uses `year_month`, so this can hit a real command-line import (the web imports run without actions). Reproduced with a scratch import of four photos from two days of one month and a `{edate:yyMMdd}_{counter:auto}` rename: the first rename gives `240501_1`, `240501_2`, `240502_3`, `240502_4` (the counter runs through the month), the second one fails with "Failed to rename 240501_2.jpg to 240501_1.jpg", the import ends with an error after the copy and leaves the unfinished-import marker. A card with photos of a single day works.
  - A stopgap until the design: run the actions once per distinct folder. The import then succeeds, with the counter running through the month as in the first rename above.
- [x] **10. Smaller issues.**
  - [x] Hash and Verify update their counters from parallel threads without `Interlocked`, so the summary totals can come out too low. Confirmed (one of 5 re-hashes of 3000 files reported 2999), then fixed with `Interlocked` in Hash, Verify and Diff: 10 of 10 runs reported 3000. The `i++` progress counters in Rename and Import's parallel loops are left as they are; they only affect the percentage shown.
  - [x] `IsValidImage` never disposes the images it loads, eight at a time ([Verify.cs:72](../FDR.Tools.Library/Verify.cs)). That uses a lot of memory on a Pi. Fixed: re-hashing 30 images of 4000×3000 peaked at 378–386 MB instead of 566–697 MB.
  - [x] `TimedScope` throws away the result of `Replace` (fixed with the rename messages) ([Common.cs:539](../FDR.Tools.Library/Common.cs)). Nothing depends on it yet.

## Design and maintenance

- [x] **Resize processes one image at a time.** Done: as many images at a time as there are processors (4 on a Pi), at most 8. Measured with 30 photos of 4000×3000: about 1.9 s instead of 5.5 s from the command line. More than 8 at a time brought no speed-up, and each image at a time needs about 40 MB more memory (more for larger photos). A `{counter}` in the pattern still follows the file order. With `StopOnError=true` the run stops at an error, but images already being resized at that moment can still finish.
- [ ] **Parallelism is hard-coded**: 8 at a time in Import (EXIF dates), Rename, Hash and Verify, at most 8 (but no more than the processors) in Resize, 4 in Diff and Cleanup. Could become one setting if the NAS or the notebook needs a different number. Rename and Import's EXIF loading still split their file lists into fixed ranges; Hash, Verify, Diff and Resize hand out one file at a time.
- [x] **Unify async and sync.** Done: the library is synchronous (Hash, Verify, Diff, Resize); only the web app's process handling stays async. The async twins and their tests are gone, and so is the `Task.WaitAll` inside an async step in Diff.
  - A plain conversion was up to 40% slower when decoding images, for two reasons, not because of async itself. ImageSharp's `LoadAsync` reads the whole file into memory first, while `Load(path)` reads it in 4 KB pieces. And `Parallel.ForEach` on a list splits it into fixed ranges, so the threads that got the large photos did all the work.
  - Fixed by reading each image into memory before decoding, hashing through a buffer the size of the file (at most 1 MB), and handing out one file at a time. Compared directly with the async build: Verify about 17% faster, rehashing images about 7% faster, Resize the same, rehashing 3000 tiny files about 5% slower.
  - The large reads should also help on the NAS (fewer round trips per photo). Not measured there yet.
- [ ] **Performance**: several lookups compare every file against every other file ([Verify.cs:111](../FDR.Tools.Library/Verify.cs), `Common.Merge`, and Cleanup's per-file regex scans). Fine for one day's import, slow across a whole library. A dictionary keyed by path fixes it.
  - Re-analysis: Rename's additional-files lookup does the same ([Rename.cs:366](../FDR.Tools.Library/Rename.cs)), with a culture-sensitive `StartsWith` per file pair. Cleanup builds three new regexes per RAW file and runs each over the whole file list.
  - Measured with Hash on a local folder where every photo already has its hash file, so only the lookups run: 5,000 photos took 1.2 s, 20,000 took 19 s (4 times the files, 16 times the time). At that rate a library of 100,000 photos spends about 8 minutes on the lookups alone, before any network access.
- [ ] **The library writes straight to the console** (`Msg`, `Progress`, `ReadKey`). That's the main obstacle to running operations inside the web app instead of starting `FDR.exe`. Progress reporting and logging hooks would remove it.
- [ ] **Shared config objects get changed**: `{counter:auto}` edits the shared `FilenamePattern` and doesn't restore it if an error occurs. `-noactions` empties the config's `Actions` list.
- [x] **Commented-out code** removed: experiments and debug leftovers in `Program.cs`, `Raw.cs`, the web home page, the menu and the Verify page (with the live leftovers next to them: empty test headings, an unused `OnProcessExit`, an AJAX demo). An outdated commented-out check in `MoveConfigTest` now checks today's behaviour. Kept: the `TODO` notes and the comments in `FTP.cs`.
- [ ] **Unused code**:
  - `Rename.RenameFile` and `DummyProcess`.
  - The empty `SelectFolder` handlers in the page models.
  - Re-analysis, also unused: `Common.EchoFiles`, `Common.GetPropertyDisplayName` and `GetPropertyInformation`. Used only by tests: `ExifFile.CalculateNewLocation` (a copy of `Rename.CalculateFileName`), `ExifFile.CopyTo`, `CopyToNewLocation` and `MoveTo`, `Rename.RenameFolder` and `RenameConfig.HasExifDate`.
- [x] **Version 8.1.4.0 is repeated in three .csproj files.** A shared `Directory.Build.props` would keep it in one place. Done: `Directory.Build.props` in the solution folder sets `Version`, which also gives the assembly and file version. The test project now carries it too. With the move to .NET 10 the version became 10.0.0.0, because the major version follows the .NET version. FDRTools (old-style project) doesn't use the file.
- [ ] **Older packages**: the tests use NUnit 3.13, and the web project references two old unobtrusive-ajax packages.
  - Re-analysis: the two web packages are gone (a69f135). Still old: NUnit 3.13.3 (latest 5.0.0), NUnit3TestAdapter 4.2.1 (6.3.1) and Microsoft.NET.Test.Sdk 17.14.1 (18.12.0) in the tests; minor updates for MetadataExtractor (2.8.1 → 2.9.3), Newtonsoft.Json (13.0.3 → 13.0.4) and FluentAssertions (8.5 → 8.11). No package has a known vulnerability or is deprecated. FluentAssertions 8 is free only for non-commercial use, which fits a personal project.
- [x] **ImageSharp update** to a version without the known vulnerabilities. Done: 4.1.4, with the licence key in `sixlabors.lic` in the solution folder (ignored by git; the library project points to it with `SixLaborsLicenseFile`). Debug, Release and publish builds pass the licence check, the six advisories are gone, and the licence file isn't copied into the publish output. Speed is the same for Hash and Verify; Resize is about 3–6% slower.
  - The licence file is the same Six Labors Split License in 3.1.11, 3.2.1 and 4.1.4 (Apache 2.0 for individuals and open-source projects). But from 3.2.0 the package checks for a signed licence key at build time: Debug builds only warn, Release and publish builds fail without `SixLaborsLicenseKey`, `SixLaborsLicenseFile` or a `sixlabors.lic` file.
  - Every version that fixes the six advisories (3.2.x, 4.1.2 and later) has that check. 3.1.12 has no check but still has all six advisories.
  - ImageSharp 4 also rejects an empty EXIF profile. The test helper and the rename preview now fill the profile before assigning it, which works with 3.x and 4.x.
  - A clone without `sixlabors.lic` builds in Debug, but Release and publish builds fail until a licence file is put in the solution folder.
- [x] **Move to .NET 10** (only the notebook; the Pi isn't used any more). Done in three commits: the unused jQuery packages removed, `GetFiles` matching names itself, then all four projects on `net10.0`. Debug and Release build without warnings, all tests pass, the command line, the web app (including a resize started from the page) and a publish work, and the speed is the same as on .NET 8. `copy_to_pi.bat` still copied the `net8.0` folders (unused now); it copies the `net10.0` ones since the re-analysis, and the old `net8.0` outputs are deleted. Tried first in a temporary copy: all packages work on .NET 10 (they target .NET Standard 2.0, .NET 6 or .NET 8), Debug and Release build, the command line works, and 268 of 269 tests pass. Two things to do with the move:
  - .NET 10 also reports vulnerabilities of indirect packages: jQuery 1.8.0 (five moderate) comes in through `jQuery.Ajax.Unobtrusive` and `Microsoft.jQuery.Unobtrusive.Ajax`. Both are unused (the pages load the scripts from the CDN), so they can go.
  - .NET 10 behaves differently in case-sensitive folders: a case-insensitive search in one folder (`*.AAA`) finds no `1.aaa` there; a recursive search still does. Normal Windows folders aren't affected, but the tests' temp folder is case-sensitive, so `GetFilesFindSome` fails. Fix: let `Common.GetFiles` match the names itself instead of relying on the operating system's filter.
- [ ] **Port the remaining FDRTools features** (later). FDRTools still has features the library doesn't cover yet, such as FTP publishing. `FTP.cs` and the `PublishConfigs` section in `appsettings.json` are the unfinished start of that port, not unused code.
- **The web app has no sign-in.** It can browse the whole disk and run Cleanup, which deletes files. It's only safe because Kestrel listens on `localhost` only; keep it that way, or add authentication before opening it to the network.

## NAS: fewer network round trips (candidates, not measured on the NAS yet)

- [ ] **Hash and Verify read each new photo twice**: once in full to check it decodes as an image ([Verify.cs:114](../FDR.Tools.Library/Verify.cs) in Hash, [Verify.cs:179](../FDR.Tools.Library/Verify.cs) in Verify), once for the MD5 ([Verify.cs:115](../FDR.Tools.Library/Verify.cs), [Verify.cs:156](../FDR.Tools.Library/Verify.cs)). Reading it once and doing both from memory would halve the network reads for new photos.
- [ ] **Verify asks the NAS what the folder listing already knows**: whether the `.md5` file exists ([Verify.cs:158](../FDR.Tools.Library/Verify.cs)) and its date ([Verify.cs:169](../FDR.Tools.Library/Verify.cs)), two extra round trips per photo.
  - Re-analysis: Diff does the same with both hash files ([Verify.cs:228](../FDR.Tools.Library/Verify.cs), [Verify.cs:238](../FDR.Tools.Library/Verify.cs), [Verify.cs:241](../FDR.Tools.Library/Verify.cs)), and Cleanup checks every `.md5` file's photo with `File.Exists` ([Raw.cs:174](../FDR.Tools.Library/Raw.cs)), one round trip per hash file, so per photo across a hashed library.
- [ ] **Writing a hash file takes about 5 file operations** per photo: an existence check, the write, setting the date, then getting and setting the hidden attribute.
- [ ] **Re-measure the parallel settings on the NAS.** Resize's "at most 8" and the hashing timings were measured on a local disk. Over the network, more files at a time may hide the latency better. Measure with test images copied to a NAS folder, not with the real photos.

## Open GitHub issues

- [x] **#23 Cleanup leaves RAW files whose names start another picture's name** (`xxxxxx_10` kept because of `xxxxxx_100.jpg`). Fixed: a JPG counts for a RAW if its name is the same, or if the character after the RAW's name isn't a digit, so edits like `xxxxxx_10m` or `xxxxxx_10 crop` still keep their RAW.
- [ ] **#31 Monthly import structure doesn't work**: bug 9, deferred until monthly folders are designed.
- [ ] **#29 Optional counter, used only when a file with the same name exists**: would also rename the second of two photos that get the same name (bug 1), e.g. burst photos with the `exif` config. *Postponed: not wanted for now.*
- [ ] **#10 Rename by configurable order (created, last write, EXIF)**: the `TODO: configurable ordering` notes in Rename and Resize.
- [ ] **#5 Implement publishing**: porting the FTP publishing from FDRTools (later).

## Suggested order

Bugs 1–4, then the Output page (5–7), then the ImageSharp update and the move to .NET 10.

## Follow-ups found while fixing

- [x] **Publishing the web app leaves out libraries `FDR.exe` needs.** The published `FDR.exe` failed with "Could not load file or assembly 'Microsoft.Extensions.Configuration'". The web app gets those libraries from ASP.NET Core, so publish leaves them out, but `FDR.exe` runs on plain .NET. Only the build worked, through a Windows-only `copy` in a `PostBuild` step. Fixed: `FDR.exe` reads the Kestrel URL with Newtonsoft.Json, the `Microsoft.Extensions.Configuration.Json` package and the `PostBuild` step are gone (`appsettings.json` reaches the web's output from the FDR project anyway), and the published `FDR.exe` runs.
- [x] **Tests leave folders behind for the next test** ([TempFolderTestBase.cs](../FDR.Tools.Library.Test/TempFolderTestBase.cs)). `TearDown` deleted only files, so a folder created by one test was still there in the next one (found with the import wizard tests: an import skips an existing date folder). Fixed: `TearDown` empties the temp folder completely, and `ActionsTest` and `CleanupFolderTest` create their folders before each test instead of once per class.
- [ ] **Overwritten console lines leave text behind when they wrap.** "Loading files from <folder>..." ends with `\r` so the next line overwrites it. With a long folder path the line wraps, `\r` only goes back to the start of the last row, and "Loaded N files…" ends up glued to the rest of the earlier text. Cosmetic.
- [ ] **Test helper treats `.JPG` as a text file** ([TestFile.cs:124](../FDR.Tools.Library.Test/TestFile.cs)). `ValidateContent` compares the extension with `.jpg` case-sensitively, so a test that creates `x.JPG` fails when it reads the image as text. Tests use lowercase `.jpg` for now.
- [x] **The command line shows errors as unhandled exceptions** ([Program.cs](../FDR/Program.cs)). Fixed: errors are printed as a red `Error: …` line on the standard output (the inner messages for wrapped errors), the stack trace only with `-verbose`, and the exit code is 1. The separator mix is still open. With `StopOnError=true` an error ends the run with "Unhandled exception" and a stack trace. A catch in `Program.cs` that prints the message in red would be easier to read. It would also make such errors visible on the web Output page: the web captures only the standard output of `FDR.exe` ([Process.cs:144](../FDR.Web/Process.cs)), so today a run that stops with an error just ends there without a message. Paths in messages also mix separators (`folder\web/pic.jpg`), because patterns use `/`.
- [x] **Progress shows as separate lines on the web Output page.** The console overwrites the progress line with `\r`, but the web reads each `\r` as a new line, so a 30-file resize shows 30 percentage lines. Fixed: the web reads the raw output and lets a `\r` without `\n` overwrite the line, as on the console. The same 30-file resize now shows 4 lines, with one progress line updating in place.
- [x] **Misleading messages after a failed rename.** "Renamed 2 files." is printed even when a move failed, because `TimedScope` prints its closing message when it's disposed, also on an exception. The error itself ("Cannot create a file when that file already exists.") doesn't say which file. Fixed:
  - "Renamed X files." counts only the successful moves (`TimedScope` can build its end message at the end).
  - A failed file is named: as a yellow warning with `StopOnError=false`, in the error with `StopOnError=true`.
  - Rename ends with a statistics line like Verify and Cleanup: green "succeeded: X files were renamed", or yellow "succeeded with N warnings".
  - Import's "Copied N files to …" now counts the copied files too (done with the clean Ctrl+C stop).
- [x] **Resize can overwrite an original file** ([Resize.cs:77](../FDR.Tools.Library/Resize.cs)). It's the only write in the library that overwrites. If a resize pattern resolves to the source file's own path (for example `{name}` on a JPG, with no subfolder or suffix), the source is replaced by the resized copy. That can be intentional (resizing copies in place), and the code can't tell originals from copies. None of the configs in `appsettings.json` do this; they all write to a subfolder or add a suffix. Found by reading the code, not run.
  - Plan: by default Resize doesn't overwrite. `-force` allows it, as it already allows recreating hashes with `-rehash`. The import's `-force` is not passed on to its resize actions, so the multi-source import process can't overwrite by accident. Needs bug 4 fixed first, or the "file exists" error stops the batch even with `StopOnError=false`.
  - Decided: without `-force`, Resize doesn't write over **any** existing file, not just the source. Existing outputs make it stop, or are skipped with `StopOnError=false`, so a re-run resizes only the new photos. Regenerating outputs needs `-force`.
  - Steps, one commit each:
    - [x] Bug 4.
    - [x] The overwrite check with `-force` in the library and the command line.
    - [x] A Force checkbox ("Overwrite existing files") on the web Resize page, done in the same commit as the command line.

## Re-analysis (2026-11-27, at 8b8a026)

Same scope, from scratch, after the fixes above. The numbers continue from the first analysis. "Reproduced" means a scratch program or a run outside the repo showed it; "reading only" means it comes from the code and wasn't run.

### Baseline

- Build: Debug and Release, 0 warnings, 0 errors. Built with the .NET 11 SDK, the only SDK on the notebook that targets .NET 10 (there's no `global.json`).
- Tests: 270, of which 269 pass and 1 is skipped (`ImportYearMonth`). All 7 runs (6 Debug, 1 Release) passed, including the formerly flaky rename test.
- Packages: no known vulnerabilities, nothing deprecated. Available updates are listed under "Older packages".
- The web app's Kestrel endpoint is `https://localhost`, as the security note above requires.

### Bugs reproduced

- [ ] **11. Rename and Move break the hash files.** *Reopened, to be fixed later.* First decided as won't fix, because rename and move normally run during the import, before any hash file exists. Reopened because a pattern can move a photo to another drive or share, where the move is a copy, and only a hash file that travels with the photo can show damage in that copy. Running Cleanup and Hash after a rename or move by hand isn't a real workaround: the new hashes would accept, and so hide, any damage done before them. A hash file is a hidden file next to its photo, named `.<photo name>.md5`. Rename and Move don't treat it as part of the photo:
  - With the `*.*` filter (every rename config) the hidden `.md5` files are listed like photos ([Common.cs:148](../FDR.Tools.Library/Common.cs) skips only system files) and renamed by the pattern. They even take counter numbers: two hashed photo pairs renamed with `{edate:yyMMdd}_{counter:auto}` became `240501_2.*` and `240501_5.*`, next to the hidden `240501_1.md5`, `_3.md5`, `_4.md5` and `_6.md5`.
  - With a narrower filter (the `raw` move, `*.CR?|*.DNG`) the photos move and their `.md5` files stay behind under the old name.
  - Either way no photo has its hash any more. Verify then reported success and wrote new hashes for the renamed photos as if they were new, so damage done before the rename would go unnoticed. Cleanup later deletes the old hash files as orphans. `.error` files and the import's `.importing` markers match `*.*` too.
  - Imports with the current configs aren't affected, because none of them hashes before its rename and move. Renames and moves of folders that were already hashed are.
  - A pattern can also point out of the folder: `..` in a move's `RelativeFolder` (the help mentions it) or an absolute path in any pattern (accepted, because `Path.Combine` keeps a rooted name). Both reproduced on one drive: the photos left the folder and their hash files stayed. On one drive or share a move is only a rename, and no data is copied. If the destination is on another drive or share, `File.Move` copies the photo and deletes the original (as the .NET documentation describes; not tried here) without checking the copy. Damage in that copy could only be found if the hash file travelled with the photo.
  - Fix: leave the hidden helper files out of the rename list, and move each photo's `.md5` (and `.error`) together with the photo.
- [x] **12. `{counter:auto}` counts RAW and JPG files separately** ([Rename.cs:488](../FDR.Tools.Library/Rename.cs)). *Won't fix: at rename time a folder usually holds only RAW files; the JPGs are converted from them later.* The number of digits comes from the number of files the filter matches, but a RAW+JPG pair gets one number. 50 photos shot as RAW+JPG are 100 files, so they were named `240501_001` … `240501_050` instead of `_01` … `_50`; 5 pairs get two digits. If that isn't intended, count the photos that get a number instead of the files.
- [x] **13. A folder with a trailing backslash breaks the web's command line** ([Process.cs:142](../FDR.Web/Process.cs)). *Decided: fix.* Fixed: the web passes every argument through `ProcessStartInfo.ArgumentList`, which quotes it correctly. Checked with the web's own `Processes.Start` from a scratch program: Hash, Diff and Rename (with its temp config file) on folders with a space and a trailing backslash failed with "Folder doesn't exist!" before and run to the end now. Not checked in the browser. The web puts each folder between quotes by hand, e.g. `-hash "D:\Photos\" -verbose`. Windows reads `\"` as a literal quote, so `FDR.exe` gets a folder ending in `" -verbose` and prints "Folder doesn't exist!". Reproduced with the same command line. It happens with any folder typed or pasted with a trailing backslash, and probably with a whole drive picked in the folder popup (its value is `D:\`; reading only). Fix: `ProcessStartInfo.ArgumentList`, which quotes each argument correctly.
- [x] **14. Errors found before the work starts end with exit code 0** ([Program.cs:186](../FDR/Program.cs)). *Decided: fix.* Fixed: these errors now end with exit code 1, through two small helpers in `Program.cs`; `Import.ImportWizard` returns whether the import ran, so no source, no configuration or an abort give exit code 1 too. Unknown options and stray values now stop with "Unknown parameter: …!" and the help hint, and exit code -1, like a missing parameter. Checked with the Debug build: a missing folder or reference folder, a missing or unknown `-config` for Rename and Resize, and an `-auto` import with no matching configuration gave exit code 0 before and 1 now; `-forse` and a stray value ran Verify before and stop now; a good Verify still ends with 0. The wizard tests check its return value. Found meanwhile: item 22. "Folder doesn't exist!", a missing or unknown `-config`, "There are no import configurations!", and in Import "No source has been found!", "Import aborted..." and the `-auto` "No import configuration matches" are printed in red, then the program returns normally. Reproduced: the run in item 13 ended with exit code 0. The web doesn't look at the exit code, but scripts and scheduled runs do, and that's where a silent failure hurts. Unknown options are also ignored without a word, so a mistyped `-force` just runs without it (reading only).
- [x] **15. `FDR.exe` crashes at once when `appsettings.json` is missing or broken** ([Program.cs:38](../FDR/Program.cs)). *Decided: an early check that prints an error message and ends with an error code.* Fixed: `FDR.exe` reads the file first thing, and if it's missing, isn't valid JSON or can't be read, it prints "FDR Tools … - ERROR" and a red "Error: the settings file … doesn't exist" (or "… isn't valid JSON: …", with the parser's message) on the standard output, so the web shows it too, and ends with exit code 1. This stops `-help` as well. Checked with a copy of the build: a good file runs as before (exit code 0); a stray comma or a deleted file now gives the message and exit code 1, with nothing on the error output. The `Assembly.Location` note below is left open; it matters only for a single-file publish. The Kestrel URL for `-web` is read at startup, outside the error handling (with Newtonsoft.Json since 8d2e097, before that with the configuration library, same place), so even `-help` ends with "Unhandled exception. Newtonsoft.Json.JsonReaderException …" and a stack trace on the error output, which the web doesn't show. Reproduced with a copy of the build: a stray comma at the end of the file is enough. Fix: read the URL only for `-web`, inside the `try`. Related (reading only): `AppConfig.Load` finds `appsettings.json` through `Assembly.Location` ([AppConfig.cs:26](../FDR.Tools.Library/AppConfig.cs)), which is empty in a single-file publish; `Program.cs` already uses `AppContext.BaseDirectory`.
- [ ] **16. Diff takes a reference hash file for the reference photo** ([Verify.cs:238](../FDR.Tools.Library/Verify.cs), [Verify.cs:259](../FDR.Tools.Library/Verify.cs)). *Revisited after the first decision ("won't fix: hash files are only for checking the content"); to be fixed later.* Diff compares the hash files of the two folders and never looks at the reference photo itself, until it has to copy it. So when the reference still has the hash file of a photo that is gone from it (deleted by hand before Cleanup ran, or moved or renamed after hashing, see item 11):
  - Same content: the photo counts as matching, and Diff doesn't report that it's missing from the reference.
  - Changed content: Diff copies both versions into `diff\`, the copy of the missing reference photo throws, and the whole comparison stops with "Could not find file …", without its summary.
  - Both reproduced, next to a changed photo (copied into `diff\`) and a photo only in the compared folder (copied into `plus\`), which work as intended.
  - Fix: check the reference photo too, from one listing of the reference folder (which also replaces the per-photo `File.Exists` calls on the NAS), and report a missing reference photo like one without a hash file, in `plus\`.
  - Also (reading only): Diff writes its `diff\` and `plus\` copies into the folder it compares and overwrites earlier ones, so a later Hash or Diff of that folder picks the copies up. Diff has no tests.
- [x] **17. Verify doesn't notice a missing photo, and Cleanup then deletes its hash file** ([Verify.cs:139](../FDR.Tools.Library/Verify.cs), [Raw.cs:174](../FDR.Tools.Library/Raw.cs)). *Won't fix: hash files are only for checking the content of the photos, not for tracking which photos exist.* Verify goes through the photos it finds, so a photo deleted or lost on the NAS isn't reported. With one of two hashed photos deleted, Verify printed "Verification of 1 files … succeeded", and Cleanup then deleted the orphan hash file, the only trace that the photo existed. Reproduced. For an archive check that's the case most worth reporting. The proposal was: Verify reports hash files without a photo as errors, with their names; Cleanup names the hash files it deletes.
- [x] **18. An action naming a missing config gives a meaningless error** ([Action.cs:88](../FDR.Tools.Library/Action.cs)). *Decided: fix, with a hint on what to correct.* Fixed: the action says what's wrong and how to correct it ("The rename action's Config "typo" isn't one of the RenameConfigs! Add it there, or correct the name."), the configuration validation adds the section and the name of the configuration, and loading adds the file. The same reproduction now prints "Error: The settings file …\bad.json has an error in ImportConfigs "i": The rename action's Config "typo" isn't one of the RenameConfigs! Add it there, or correct the name." Every other configuration error is placed the same way now, e.g. an empty `FilenamePattern` in a rename config. The action's errors are `InvalidDataException`s like the other configuration errors (they were `ArgumentOutOfRangeException`s); the tests check the new type and messages, and a new test loads a file with such a typo. A typo in an action's `Config` in `appsettings.json` stops every command that loads the configuration, not just imports, with "Error: Specified argument was out of the range of valid values." Reproduced with a rename. The message should name the import config, the action and the missing name.
- [ ] **19. The two `GetFiles` match a filter differently** ([Common.cs:166](../FDR.Tools.Library/Common.cs)). *To be fixed later, with the performance item.* Every operation filters twice. First the folder version, `GetFiles(DirectoryInfo, filter, recursive)` ([Common.cs:139](../FDR.Tools.Library/Common.cs)), lists the disk, usually with `*.*`. It got the case-sensitivity fix in 2e95341 and matches names with `FileSystemName`. Then the list version, `GetFiles(List<ExifFile>, DirectoryInfo, filter, recursive)` ([Common.cs:166](../FDR.Tools.Library/Common.cs)), picks the files of the operation from that list in memory: Hash's and Verify's photo types, the rename filter, Cleanup's RAW, `.md5` and `.error` files and its per-RAW lookups. It wasn't part of that fix and still builds regexes. It was already case-insensitive, so the .NET 10 change didn't affect it. Reproduced:
  - Recursive, with a filter that starts with a name: `IMG*.JPG` also matches `xIMG_2.JPG` and `sub\xIMG_4.JPG`, because the regex allows any text before the name.
  - A file that matches two patterns (`*.JPG|IMG*`) is listed twice, so Resize or Hash would process it twice at the same time.
  - The configs in `appsettings.json` don't hit either case: their filters start with `*` and don't overlap. A rename config with a filter like `IMG*.*` and `Recursive` would.
  - Why there are two: the list version filters a list already in memory. During an import every action uses the import's list, whose files already have their EXIF dates and follow the renames, and Cleanup looks up the JPG, hash and error file of each RAW in it, so nothing is listed from the NAS twice.
  - Fix: let the list version match like the folder version, with `FileSystemName` on the name plus a check that the file is in the folder (or below it when recursive). That fixes both cases, keeps the results of the current configs, and drops the regex built on every call (Cleanup builds three per RAW file and runs each over the whole list).

### Likely bugs, from reading the code only (not run)

- [ ] **20. The web Cancel can leave a half-written file.** Cancel kills `FDR.exe` ([Process.cs:220](../FDR.Web/Process.cs)), so a resized image being written, or a hash file between its write and its date, is cut off. The next Resize without `-force` then skips the broken output as existing (with a red message). The command line's first Ctrl+C avoids this. A clean stop from the web needs a way to ask `FDR.exe` to stop, for example a line on its standard input.
- [ ] **21. Smaller issues.**
  - Cleanup prints the green "succeeded" line even when it was stopped ([Raw.cs:29](../FDR.Tools.Library/Raw.cs)).
  - The web Rename page's example uses one temp file (`rename_example.jpg`) for every request, and each change in the pattern sends one, so requests can delete each other's file. A pattern like `{name:5,10}` on a shorter name puts an error page into the example field.
  - A `?config=` that doesn't exist gives an error page on the Import, Rename and Resize pages (`FirstOrDefault().Value.Clone()`).
  - Parallel threads set the console colour without a lock, so a red message can come out in another colour (Resize, Rename). The web shows no colours.
  - Help text: the `DestStructure` list leaves out `year_month_day`, and `-import [<function>]` should read `[<folder>]`.
  - `{counter:auto}` in a resize pattern gives no padding, because only Rename replaces `auto`. No config uses it.

### NAS: fewer network round trips (candidates, not measured on the NAS)

- [ ] **Import touches each photo several times after the copy.** Per photo: a folder check ([Import.cs:103](../FDR.Tools.Library/Import.cs)), the copy, then the creation date and the last write date in two separate calls ([Import.cs:109](../FDR.Tools.Library/Import.cs); the copy already keeps the last write date). The rename and the RAW move then check each file's existence twice ([Rename.cs:349](../FDR.Tools.Library/Rename.cs), and `file.Exists` in [Rename.cs:260](../FDR.Tools.Library/Rename.cs) on the fresh `FileInfo` left by the copy). About four calls per photo could go: the folder check once per date, one date call, and no existence checks for files the listing has just found.
- [ ] **Cleanup lists the RAW folder after every deleted RAW file** ([Raw.cs:133](../FDR.Tools.Library/Raw.cs)) to see whether it's empty, inside a lock that holds up the other threads. Once per folder at the end would do.
- [ ] **Resize checks two things per photo that it handles anyway**: whether the output exists ([Resize.cs:32](../FDR.Tools.Library/Resize.cs); without `-force` the `CreateNew` open refuses an existing file by itself), and whether the output folder exists ([Resize.cs:35](../FDR.Tools.Library/Resize.cs); once per folder would do).
- [ ] **EXIF dates are read in 4 KB pieces** ([ExifFile.cs:82](../FDR.Tools.Library/ExifFile.cs)). `ImageMetadataReader.ReadMetadata(path)` opens the file with the default buffer and also asks for its file details. During an import that happens on the card, but a rename of a NAS folder reads every file's EXIF over the network. Opening the file with a larger buffer (64 KB covers a JPG's EXIF block) and passing the stream would need fewer reads.

### Design and maintenance

- [ ] **Named arguments** in 8 places, against the code style: `Processes.Start(operation: …)` in all seven page models, and `newline: false` in [Common.cs:573](../FDR.Tools.Library/Common.cs).
- [ ] **Leftovers outside the code**: `package-lock.json` in the solution folder (an npm leftover listing jQuery and jquery-ajax-unobtrusive, with no `package.json`); the Docker launch profile and `.dockerignore`, with no Dockerfile; `"commandLineArgs": "param=valami"` in the `https` launch profile; the empty `Pages\Shared\Components` folder entry and the unused `UserSecretsId` in `FDR.Web.csproj`; the unobtrusive-ajax script, loaded on every form page but unused (no `data-ajax` attributes). `copy_to_pi.bat` is covered above.
- [ ] **Duplicated code**: the three `Evaluate…Pattern` methods in Rename repeat the same placeholder handling, `ExifFile` repeats `Common`'s EXIF date reading, and `ExifFile.CalculateNewLocation` repeats `Rename.CalculateFileName`. With one evaluator a placeholder fix would be made once.
- [ ] **Test gaps**: Diff has no tests, nor do the web app and the command line. The scratch reproduction of item 19 would make a good test to add with its fix.

### Security

- [ ] **Scripts and styles from the CDN without integrity checks.** jQuery, Select2, jQuery Validation, unobtrusive-ajax and Font Awesome come from `cdn.jsdelivr.net` without `integrity` hashes; only Bootstrap has them ([_Layout.cshtml](../FDR.Web/Pages/Shared/_Layout.cshtml), [_ValidationScriptsPartial.cshtml](../FDR.Web/Pages/Shared/_ValidationScriptsPartial.cshtml), [_Select2Script.cshtml](../FDR.Web/Pages/Shared/_Select2Script.cshtml)). A changed file there would run with the page's rights: browse the disk and start Cleanup on any folder. The pages also need the internet to work. Serving the files from `wwwroot/lib`, or adding the hashes, fixes it.
- [ ] **`AllowedHosts` is `*`.** With Kestrel on `localhost` only the risk is low, but `localhost` there would also refuse requests that arrive under another host name (DNS rebinding). Cheap defence in depth.

### Found while fixing

- [ ] **22. `-help` fails when its output is redirected** ([Common.cs:76](../FDR.Tools.Library/Common.cs)). The help wraps its text to `Console.WindowWidth`, which throws when the output isn't a console window, so `FDR.exe -help > help.txt` or `FDR.exe -help | more` print "Error: The handle is invalid." and end with exit code 1. Reproduced. The web would hit it too, but no page starts the help. Fix: use a fixed width (e.g. 80) when `Console.IsOutputRedirected`.

### Corrections to the items above

Made in place, marked "Re-analysis":
- Bug 2 said every copy in the library refuses to overwrite; Diff's copies do overwrite (harmless, item 16).
- Bug 9: an import config uses `year_month`, and the effect is reproduced; a stopgap is suggested.
- Older packages: the web packages are gone; current versions listed.
- Performance: Rename's lookup added, and the growth measured.
- The line references of the open items (Verify, Import, test helper) follow the current code, and the unused-code list is longer.

### Suggested order

Updated after the decisions on items 11–19 (12 and 17 won't be fixed; 11, 16 and 19 later):

1. Item 13 (trailing backslash on the web): one change to `ArgumentList`.
2. Items 15, 14 and 18 (command-line errors): small, one commit each. Item 22 (help when redirected) fits here too.
3. Later: item 11 (hash files travel with their photos), item 16 (Diff), and item 19 (`GetFiles`) together with the performance item (dictionary lookups); no config hits item 19 today.
4. The bug 9 stopgap, if wanted.
5. The NAS candidates, measured with test images in a NAS folder.
6. The maintenance and security items when convenient.
