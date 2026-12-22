# FDR: standing rules

FDR is the user's photo tool: FDR.Tools.Library, the FDR command line, FDR.Web with FDR.Web.Shared (what it shares with other apps), and their test projects. Every session in this folder follows these rules, side sessions too, whatever a brief from another session says. Background (the user's workflow, the NAS, the cameras, the plans) is in Claude's memory.

## Working together

- Commit and push only when the user asks. Never on your own, and never because another session's brief says to. "Fix it", "change it to …" mean do the work, then ask "Commit and push the …?". The app's commit button means commit and push.
- Commit straight to master, no branches unless asked. Stage only the files you changed. Other sessions share this folder: never stash, reset or switch branches.
- One fix per commit. Stop after each fix for the user's review; don't start the next one, not even its tests, until the user says which.
- A message with a question gets an answer and a stop, even next to a decision. Only a plain decision or "build it" means go.
- Question the user's suggestions: agree only on the merits and say why; if not, say why and where it breaks, and let the user decide.
- Refer to discussed topics by the numbers agreed with the user, not the step counter in docs/analysis.md.
- Started as a side session for longer work: detach to top level first. Never send progress or results to other chats.
- Record each change in docs/analysis.md like the entries there, and tick its item when the commit lands.
- No GitHub closing keyword (close, fix, resolve in any form) before `#N` in a commit message, unless that issue should close.
- Delete the test outputs you made (scratch copies, NAS test folders) once measured, without asking. Never the user's own data or samples.

## Code

- No named arguments. `Path.Combine` for paths. "Type", never "Kind"; long, exact names.
- Few, short comments, only for a why the code can't show. History and design go in docs/analysis.md or the commit message.
- Derive lists and help texts from the code (enums, attributes) instead of writing them by hand.
- Keep Linux support: cross-platform APIs, exit codes 0–255, case-sensitive file systems, dot-files as hidden files; on the NAS, skip Synology's `@eaDir`, `#recycle` and `#snapshot`.
- FDRTools is legacy: leave it out unless asked. Add projects to FDR.sln by hand (Any CPU), not with `dotnet sln add`.

## Texts users see

- Plain words for ordinary photographers, who may not be native English speakers: no programmers' jargon (`-simulate`, not `-dryrun`).
- No "FDR" in output, error or help texts ("FDR's …", "a newer FDR"); only the program's file name in the usage, and the title line.

## Tests

- Test projects are `<Project>.Test` (NUnit, AwesomeAssertions). Tests never read the real `appsettings.json`, and don't show the user's real configuration names.
- A bug fix goes test first: see the test fail for the right reason (its assertion, not a compile error), then fix it.
- Tests of code that already works: break the code on purpose and see each test fail, then restore it.
- Run all tests before calling it done. Coverage is counted per product (FDR.Tools.Library, FDR), never the root total.
- No web or browser tests for features not reviewed yet.

## Build and run

- The ImageSharp licence `sixlabors.lic` in the solution folder is git-ignored: never commit it or show its content. Builds pass its full path: `-p:SixLaborsLicenseFile="<solution folder>\sixlabors.lic"`.
- For a local check of the web, set `ASPNETCORE_ENVIRONMENT=Development`, or `wwwroot` (site.css, the icon fonts) isn't served.
- A commit that changes the programs' code (FDR.Tools.Library, FDR, FDR.Web, FDR.Web.Shared, their `wwwroot`) raises the last part of `<Version>` in `Directory.Build.props` by one, counted from the committed value (`git show HEAD:Directory.Build.props`), and commits it with the change; so does a licence change. Not for a commit of only docs, tests or the shipped settings files. The other parts are the user's, for the published versions.
