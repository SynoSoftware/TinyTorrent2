# Compilation

A Debug build of the engine and the app takes several minutes on the owner's
15 W laptop and slows everything else on it, and several agents share that
machine. These rules keep builds rare, one at a time, and used.

## Compile last

The [root ruling](../../AGENTS.md#working-rules) lets a task build only when
the owner asks. **Owner ruling: a build the owner asks for comes last.** A
build started early is repeated after the next edit, so finish the edits it
covers first. When later edits depend on a build's answer, such as how a WinUI
control behaves at run time, name that question and ask the owner for the build
before you continue.

1. Finish all the requested code and the
   [focused review passes](#focused-review-passes).
2. Answer every question you can without a build: read the code, its callers
   and the platform documentation. An existing output or a running app shows
   how the product behaved before your edits; it cannot verify them.
   Documentation-only changes need no build.
3. List the unanswered questions that need a build. Tests, app inspection and
   captures must pass the [verification gate](testing.md#verification-must-answer-a-question);
   a clear change earns none of these merely because a build is available.
4. Report that list as unverified. When the owner asks for a build, build
   once, for the whole list, and run every check on its output.

When no remaining question needs a build, source review completes verification.
Otherwise, the work ends with the list reported as unverified; a build the
owner asked for ends when it passes and every listed check has a result.

## Compile and check on GitHub

When the owner asks to compile or check code, run
[check.ps1](../../check.ps1). GitHub compiles the app, runs every
`app/tests/*Checks.ps1` and compiles the engine for Release, and the laptop
stays free. The app and the engine are separate jobs. The script prints both
results when both have ended; the page it links shows the app's after about 3
minutes.

```powershell
.\check.ps1 -Add app\src\Shared\NewClass.cs
```

It sends the working tree, other sessions' edits included, to the branch
`work`, waits for the [CI workflow](../../.github/workflows/ci.yml) and prints
the log of each failed step. `main`, the index and the files stay as they are.

- The repository is public, so everything it sends is public too. Read what
  you send for private data first.
- It lists each untracked file and leaves it here. Name every new source file
  with `-Add`, or the code that uses it does not compile there. `-DryRun` shows
  the list and sends nothing.
- GitHub fetches the table by its commit, so the script stops while
  `lib/TableView` holds uncommitted edits or a commit that is not pushed. A
  table change has [its own check.ps1](../../lib/TableView/check.ps1).
- GitHub's .NET SDK can be newer than the laptop's, so a warning can appear
  only there. Fix it in the code.
- A newer check cancels the one that still runs, and the cancelled script ends
  as failed. Before you start one, ask a session that is checking to wait.
- Once the run is green, delete the branch: `git push origin --delete work`.
- Report the run's link and result.

GitHub compiles the engine only when its files changed, and starts no run for a
change of documentation alone, because its machines are shared and free. The
engine's libraries in `3rdParty` are compiled once and kept in GitHub's
cache. They are compiled again, which takes much longer, after a pin in
[Dependencies.ps1](../../engine/src/Dependencies.ps1) changes or after a week
in which no run compiled the engine or an installer. Every pinned commit must be
on GitHub, the libtorrent fork's included.

GitHub runs no engine: the engine's own checks start one, and the app job uses an
empty file in its place and placeholders for `secrets/keys.json`. The laptop
therefore still builds any version that someone runs from `artifacts`, the
engine's checks, captures and performance measurements. GitHub can also
[generate the installer](../../installer/README.md#generate-it-on-github).

## Build on the laptop

Run [Build.ps1](../../Build.ps1) from the repository root with `pwsh`. One build
covers the whole list:

- Add `-Engine` when only engine code changed and the checks run the engine
  alone, such as [Checks.ps1](../../engine/tests/Checks.ps1): it compiles the
  engine and prints its path. It leaves the app folder alone, because the
  window there may not speak this engine's protocol; to run the window with a
  changed engine, build without `-Engine`. Add `-App` when only app code
  changed: it compiles the app and puts an engine of the current sources
  beside it, copied from any output folder that has one, so the window always
  speaks its engine's protocol. It compiles the engine only when no output
  folder has a current one.
  Without either, both build. Each part ignores edits that only the other part
  reads, so another agent's work on the other part does not rebuild yours.
- Add `-Capture` when the list includes a capture. The capture build compiles
  everything the normal build does, so every check runs on it.
- Add `-Project <path>` for each further project a check needs, such as
  `lib\TableView\tests\TableViewTests.csproj`.
- Add `-ProjectsOnly` with `-Project` when checks need only those projects,
  so neither product is compiled. Pass multiple paths as one PowerShell array;
  this mode cannot be combined with `-Engine` or `-App`.
- Add `-Release` only for optimised measurements or release work.

A build takes minutes, so run it where your tool's command time limit cannot
stop it.

The script owns the shared rules, so follow its output instead of repeating its
work:

- It waits while another build or the installer's build runs, so builds never
  overlap. A build that was stopped leaves no lock behind, because Windows
  releases the lock with its process.
- It fetches a missing `lib/TableView` and stops when that copy does not contain
  the pinned commit, because Git does not move a submodule on a pull. The
  installer's build makes the same check.
- It reuses an output that already matches the current build inputs, so a
  repeated request costs seconds.
- It names each source file saved while it compiled, and gives the file a new
  write time, so the next build compiles it. The output may not contain such a
  file, so build again before a check that depends on it.
- It builds into the first output folder that no running program uses,
  including an app DLL loaded by a benchmark host, so a running app, a capture
  and a benchmark's assembly stay as they are. `artifacts` is a link to another
  drive, so it compares real paths: a program counts whether it was started
  through the link or from that drive. The installer's build follows the same
  rule, which [Output.ps1](../../lib/Output.ps1) owns for both.
- It runs MSBuild at below-normal priority, so the owner's own work stays
  responsive.
- It records each build in `artifacts\compilation\builds.jsonl` and warns when
  generated output appears outside `artifacts\`.

## When a build fails

Read the whole log and fix every error before you build again, because each
attempt costs minutes.

- Errors in your change: fix them.
- Errors in files another agent is changing: leave its files alone and tell
  that agent or the owner when you can. Report your task as blocked by that
  error, with the log path, and build again only after those files change.
- The same error after your fix: stop and report the error, what you changed and
  the log path.
- `3rdParty\` incomplete: stop and report it to the owner.

## Verify the build before launch

Run every check from the output your last `Build.ps1` run printed, and run
`Build.ps1` again only after you edit a build input. An executable from another
folder, or one built before your last edit, shows old code. The check scripts
default to other folders, so pass the printed paths:

- App check scripts: `-BinaryDirectory <folder>`.
- [Checks.ps1](../../engine/tests/Checks.ps1): `-EnginePath <folder>\TinyTorrent.exe`.
- The storage control's transition check builds with
  `-Project engine\tests\Transitions.vcxproj` and runs as
  `Transitions.exe` from its printed output folder. Its Debug build makes
  about 43 million decisions and prints the exact count. An estimate for them is
  400 seconds, from the 343 s that 36.7 million took on 12 November 2026, so
  give the run that long before a time limit stops it.
- [Capture.ps1](../../app/tests/Capture.ps1): `-ArtifactsPath <artifacts>`, and
  `-Configuration Release` after a `-Release` build.

A capture waits while another capture runs, and it stops development instances
of this checkout, so ask the owner first when they are using one.

## Focused review passes

Finish the feature and review it before you compile, not after. Preserve the
user's cumulative steers and their order in the working plan. These passes
supply the default review sequence where the user has not specified one. Each
pass reads the current result of the preceding fixes; three independent
readings of the original diff do not verify those fixes.

1. **Correctness and paths.** Trace every changed behavior from its entry points
   through its callers, state changes and consumers. Follow applicable empty,
   error, cancellation, repeated-operation and lifetime paths, including indirect
   consumers such as capture reflection. Fix defects found within the feature.
   Complete when affected paths have been traced and every finding has a fix or
   an explicit unresolved reason; compilation alone cannot establish this.
2. **Ownership and simplicity.** Apply the existing
   [code principles](../../AGENTS.md#code-style) to the feature as a whole. Check
   that each rule has one authoritative owner and implementation; remove
   duplication, competing state and ceremony without a concrete requirement.
   Refactor when it materially clarifies responsibility or simplifies the code,
   rather than preserving a poor structure to keep the diff small. Reconsider
   relevant deferred findings, while respecting explicit user deferrals and
   leaving unrelated architecture alone. Complete when remaining layers and
   state have a concrete purpose and the feature follows its established owners.
3. **Fresh read after fixes.** Read the resulting code as its next maintainer.
   Recheck paths affected by corrections and simplifications, then apply the
   [naming](naming.md) and [comment](comments.md) policies. Search the
   contracts for the changed rule's terms and update each passage the change
   makes untrue, because a contract that states a rule twice keeps the old
   rule in the passage the change missed. Prefer clear intent
   and straightforward control flow over cleverness. Complete when the corrected
   paths have been revisited and no actionable finding from this pass remains
   unaccounted for.

A new finding means repair and another focused pass over the affected behavior
and its consumers. Continue while new defects or concrete simplifications emerge;
stop repeating a settled review. Scale the work to the change: a small fix can
receive three short, distinct passes without three reports, extra agents or new
tests.

Completion requires the cumulative requested work, these applicable passes and
the needed validation evidence; otherwise report the precise remaining work
without calling the task done.
