# FDR solution analysis (2026-11-27)

Scope: FDR (CLI), FDR.Tools.Library, FDR.Tools.Library.Test, FDR.Web. FDRTools (legacy VB WinForms) is left out; it is no longer built (52db0bd), but some of its features are not ported yet.

Each fix gets its own commit. Tick an item when its commit lands.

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
- [ ] **9. `year_month` runs the actions once per day on the same month folder** ([Import.cs:165](../FDR.Tools.Library/Import.cs)). *Deferred: monthly folders aren't designed yet.* This is the known TODO behind the skipped `ImportYearMonth` test. Removing duplicate folder names would stop the repeated renames, but the test also expects the counter to restart every day, which the rename doesn't support. Needs a design first.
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
- [ ] **Performance**: several lookups compare every file against every other file ([Verify.cs:156](../FDR.Tools.Library/Verify.cs), `Common.Merge`, and Cleanup's per-file regex scans). Fine for one day's import, slow across a whole library. A dictionary keyed by path fixes it.
- [ ] **The library writes straight to the console** (`Msg`, `Progress`, `ReadKey`). That's the main obstacle to running operations inside the web app instead of starting `FDR.exe`. Progress reporting and logging hooks would remove it.
- [ ] **Shared config objects get changed**: `{counter:auto}` edits the shared `FilenamePattern` and doesn't restore it if an error occurs. `-noactions` empties the config's `Actions` list.
- [x] **Commented-out code** removed: experiments and debug leftovers in `Program.cs`, `Raw.cs`, the web home page, the menu and the Verify page (with the live leftovers next to them: empty test headings, an unused `OnProcessExit`, an AJAX demo). An outdated commented-out check in `MoveConfigTest` now checks today's behaviour. Kept: the `TODO` notes and the comments in `FTP.cs`.
- [ ] **Unused code**:
  - `Rename.RenameFile` and `DummyProcess`.
  - The empty `SelectFolder` handlers in the page models.
- [x] **Version 8.1.4.0 is repeated in three .csproj files.** A shared `Directory.Build.props` would keep it in one place. Done: `Directory.Build.props` in the solution folder sets `Version`, which also gives the assembly and file version. The test project now carries it too. With the move to .NET 10 the version became 10.0.0.0, because the major version follows the .NET version. FDRTools (old-style project) doesn't use the file.
- [ ] **Older packages**: the tests use NUnit 3.13, and the web project references two old unobtrusive-ajax packages.
- [x] **ImageSharp update** to a version without the known vulnerabilities. Done: 4.1.4, with the licence key in `sixlabors.lic` in the solution folder (ignored by git; the library project points to it with `SixLaborsLicenseFile`). Debug, Release and publish builds pass the licence check, the six advisories are gone, and the licence file isn't copied into the publish output. Speed is the same for Hash and Verify; Resize is about 3–6% slower.
  - The licence file is the same Six Labors Split License in 3.1.11, 3.2.1 and 4.1.4 (Apache 2.0 for individuals and open-source projects). But from 3.2.0 the package checks for a signed licence key at build time: Debug builds only warn, Release and publish builds fail without `SixLaborsLicenseKey`, `SixLaborsLicenseFile` or a `sixlabors.lic` file.
  - Every version that fixes the six advisories (3.2.x, 4.1.2 and later) has that check. 3.1.12 has no check but still has all six advisories.
  - ImageSharp 4 also rejects an empty EXIF profile. The test helper and the rename preview now fill the profile before assigning it, which works with 3.x and 4.x.
  - A clone without `sixlabors.lic` builds in Debug, but Release and publish builds fail until a licence file is put in the solution folder.
- [x] **Move to .NET 10** (only the notebook; the Pi isn't used any more). Done in three commits: the unused jQuery packages removed, `GetFiles` matching names itself, then all four projects on `net10.0`. Debug and Release build without warnings, all tests pass, the command line, the web app (including a resize started from the page) and a publish work, and the speed is the same as on .NET 8. `copy_to_pi.bat` still copies the `net8.0` folders; it's unused now. Tried first in a temporary copy: all packages work on .NET 10 (they target .NET Standard 2.0, .NET 6 or .NET 8), Debug and Release build, the command line works, and 268 of 269 tests pass. Two things to do with the move:
  - .NET 10 also reports vulnerabilities of indirect packages: jQuery 1.8.0 (five moderate) comes in through `jQuery.Ajax.Unobtrusive` and `Microsoft.jQuery.Unobtrusive.Ajax`. Both are unused (the pages load the scripts from the CDN), so they can go.
  - .NET 10 behaves differently in case-sensitive folders: a case-insensitive search in one folder (`*.AAA`) finds no `1.aaa` there; a recursive search still does. Normal Windows folders aren't affected, but the tests' temp folder is case-sensitive, so `GetFilesFindSome` fails. Fix: let `Common.GetFiles` match the names itself instead of relying on the operating system's filter.
- [ ] **Port the remaining FDRTools features** (later). FDRTools still has features the library doesn't cover yet, such as FTP publishing. `FTP.cs` and the `PublishConfigs` section in `appsettings.json` are the unfinished start of that port, not unused code.
- **The web app has no sign-in.** It can browse the whole disk and run Cleanup, which deletes files. It's only safe because Kestrel listens on `localhost` only; keep it that way, or add authentication before opening it to the network.

## NAS: fewer network round trips (candidates, not measured on the NAS yet)

- [ ] **Hash and Verify read each new photo twice**: once in full to check it decodes as an image ([Verify.cs:162](../FDR.Tools.Library/Verify.cs)), once for the MD5 ([Verify.cs:163](../FDR.Tools.Library/Verify.cs)). Reading it once and doing both from memory would halve the network reads for new photos.
- [ ] **Verify asks the NAS what the folder listing already knows**: whether the `.md5` file exists ([Verify.cs:208](../FDR.Tools.Library/Verify.cs)) and its date ([Verify.cs:219](../FDR.Tools.Library/Verify.cs)), two extra round trips per photo.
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
- [ ] **Test helper treats `.JPG` as a text file** ([TestFile.cs:123](../FDR.Tools.Library.Test/TestFile.cs)). `ValidateContent` compares the extension with `.jpg` case-sensitively, so a test that creates `x.JPG` fails when it reads the image as text. Tests use lowercase `.jpg` for now.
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
