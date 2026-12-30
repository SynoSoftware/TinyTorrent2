# Review fixes

The review of `app` at commit 2d433e20, 30 December 2026. It covers the source under `app`, without `lib/TableView`, the engine and the installer. The findings come from reading the source. With all fixes in place, the app and the engine compile and every app check script passes: https://github.com/SynoSoftware/TinyTorrent2/actions/runs/52851306941. Nobody has run the app with the fixes.

Eleven readers made 133 findings. Four other reviewers then challenged every finding and every proposed fix. The serious and medium findings were checked once more in the code, and all of them hold. The result is 110 items: 4 findings became part of another item, 18 were dropped, and 1 is uncertain.

How to use this list:
- Read the code again before you fix an item, because line numbers move.
- Items stand in each group in order of their benefit to the product.
- "From the check" gives the challenger's reasons and corrections. Where it speaks of "the written fix" or "the proposed fix", it means a first proposal that this list has replaced.
- "Fix, corrections" adds to the fix above it, and wins where the two differ.
- When an item is done, set its state to fixed. When this list is finished, delete the file, as `docs/README.md` says.

## Decisions for the owner

| | Question | Recommended answer | Owner's answer | Item |
|---|---|---|---|---|
| A | The contract promises Zoom in, Zoom out and Fit in the peer map's menu. They never existed. Add them? | No. Correct the contract, because the wheel, the double-click, the keys and the Fit button do it. | as recommended | item 95 |
| B | A sentence beside one of the owner's rulings describes the old message bar layout. Remove it? | Yes. The ruling itself stays whole. | as recommended | item 90 |
| C | Is the script `LibraryTiming.ps1` still wanted? Nothing names it. | No. Delete it. | as recommended | item 110 |

If the answer to A is yes, item 95 becomes: add the three commands with their shortcut text to `PeerMenu`, with texts in every language, and keep the sentence.

Settled in the review, and not open:
- item 29: a click on a partly ticked folder ticks the whole folder. The product's rule for a mixed choice in a menu already says so, and Select all does it.
- item 93: automatic identification does not use a saved choice without a search. Commit 2f41baf1 made that change on purpose.
- item 89: the native measuring path stays, behind a switch, because `Performance.md` keeps it on purpose.

## Items to do together

- item 1 before item 13: each fix is needed, because `Inception.en.2010.srt` has a correct language label.
- item 44 with item 80: the same part of `Acquire`.
- item 7, then item 47 (its text is true only then), then item 66.
- item 39 with item 50: both change `Updates.CheckRelease`.
- item 6 with item 70: both change `CloseWindow`.
- item 33, item 49 and item 48: `Inspector.Disconnect` and the owner of `History`.
- item 28, item 35 and item 29: the file list that Add and the inspector share.
- item 34 with item 37: both separate errors that are not about adding from `_failure`.
- item 15 with item 42: both need the read at each visit to Settings.
- item 8 with item 93: both correct `docs/contracts/library/providers.md`.
- item 41 before or with item 20: after item 20, a used-up OMDb allowance reaches the dialog as the exception that item 41 catches.
- item 67, then item 68 as a move without other edits. item 64 with item 72. item 86 with item 73.
- item 95 with item 96: two sentences of `docs/contracts/peer-location.md`.

## Serious (`serious`, items 1 to 2)

### 1. A subtitle file with a number after its language can use up all memory at every start
- **State:** fixed
- **Where (under `app/src/Subtitles`):** `Acquisition\Targets.cs`, `Targets` 56-81 and `Grouped` 146-166; `SubtitleFile.cs`, `Rank` 264-281; the record is written in `Acquisition\Discovery.cs` 549-559
- **What happens:**
  1. A movie folder holds a subtitle such as `Inception.en.2010.srt` or `Movie.en.20231105.srt`. The person or a torrent put it there.
  2. The folder scan records it as a found English subtitle.
  3. `Targets` reads every recorded path. `Rank` takes the number after `.en.` as the subtitle's rank: 2010, or 20,231,105. The highest rank becomes the rank count for everything.
  4. `Grouped` then makes one `Target` for each language, each rank and each movie. For 500 movies, 5 languages and rank 2010, that is 5 million objects, each with its own path string. For the date it is billions.
  5. The app uses gigabytes, stalls or ends with out-of-memory. The one database connection is held during this, so Library waits too.
  6. The record stays in the database, so the same happens at every later reconciliation and every start.
- **From the check:** true. I followed the whole path.
  - `Acquisition\Discovery.cs` 551-557 records a found file under its own path. `SubtitleFile.Rank` (265-281) accepts any integer above 1. `Targets.cs` 67-77 takes the maximum over every recorded path, and `Grouped` 159-165 builds every combination. I found no limit on the way.
  - It does not need an odd name. "No" is a language label (Norwegian). A folder with `Dr.No.1962.1080p.BluRay.mkv` and `Dr.No.1962.srt` records the subtitle as Norwegian, because of item 13. `Rank` then reads `.no.1962` as rank 1962.
  - I timed a copy of `Grouped` and `TargetIndex`: 100 movies x 3 languages x 1,962 ranks gives 588,600 targets, 3.3 s and 727 MB allocated. That happens at each file change, not only at the start. A date such as `20231105` cannot fit in memory at all.
- **Fix:** smaller than written, and it needs no redesign. It also removes most of the repeated work under "Also" below.
  1. In `Targets`, read languages and ranks only from what TinyTorrent created or asked for:
     `SELECT s.path,s.language FROM subtitle_output_sources s JOIN subtitle_outputs o USING(path,language) WHERE o.created=1 UNION SELECT path,language FROM subtitle_jobs;`
  2. Give `TargetIndex` a dictionary from `(Origin, Index)` to `Video`, filled from `target.Videos`. `EffectiveLanguages` is never empty, so every video is in it.
  3. In `ReconcileFiles`, move the branch for a group without a created file (`Files.cs` 67-110) before `destinations` is worked out, and let it take the video from that dictionary. It needs only the video's current path, never a rank or a language.
- **Conditions:** without step 3, a found file with a rank would no longer find its video, and a moved movie would keep its old record. Created extras (`Movie.en.2.srt` and higher, also above the automatic limit) still move and are deleted with their movie. `Destination` always ends a created name with `.<language>[.<rank>].srt`, so a number in the video's own name is never read as a rank there.
- **Also, with the same change:** Each reconciliation builds every movie × every recorded language × at least four ranks
  - What happens: a reconciliation runs each time the torrent source or the disk source publishes a file change (`Shell\Features.cs` 246-275, `Refresh`, `Reconcile`). `Targets` makes an object for every combination, although nearly none has a job or a file. A person with 500 movies whose torrents bring subtitles in 20 languages gets 500 × 20 × 4 = 40,000 targets for one file change. Each is put into several dictionaries, one of them keyed by the whole record. All are dropped after the pass. Then the loop at `Storage.cs` 202-228 runs two statements for each movie in each wanted language, although only a requested job without a match, or a torrent that just finished, can need them.
  - Fix: the fix of item 1. It takes the languages of found files out of the list, so 500 movies with subtitles in 20 languages give 4,000 targets (15 ms) and not 40,000 (212 to 249 ms). Do not replace the array and `TargetIndex` with a new structure. After item 1 that saves about 15 ms in the background, and it rewrites the code that moves the person's files.
  - Conditions: as item 1. The order in which several movies claim one created file does not change, because the array stays.
- **Also, with the same change:** Reconciliation starts a database transaction for each found subtitle, also when nothing moved
  - What happens: for each group of found files the code calls `Run`, which waits for the one connection and starts a transaction. Inside, it runs `Current` before it compares the two paths. The comparison needs no database, and for a movie that did not move it ends the work.
  - Fix: smaller than written. With the video dictionary of item 1, first select the sources of the group whose `Movie` differs from their video's `FinalPath`. When there are none, `continue` without a `Run`. For the rest, keep the present `Run` as it is. In `ReconcileJobs`, move the equal-path test (461) before `Current` (458). Collecting all groups in one transaction is not needed, because few movies move.
  - Conditions: a movie that moved after the snapshot is still skipped by `Current`.

### 2. A crafted or damaged subtitle file can stop all subtitle work, again at every start
- **State:** fixed
- **Where (under `app/src/Subtitles`):** `SubtitleFile.cs`, `Cue` 481-485, used by `Decode` 337
- **What happens:**
  1. The pattern starts with `(?m)^\s*\d+\s*\r?\n`. `\s*` also matches line breaks. For a file of empty lines, the search starts at each line and reads to the end each time, so the time grows with the square of the size.
  2. A supplier's file may unpack to 16 MB (`ProviderHttp.FileLimit`). A very small ZIP can hold 16 MB of empty lines.
  3. The worker checks the file while it holds `_operation`. Find, Stop, Choose, subtitle settings and reconciliation all wait for `_operation`. One processor core stays busy.
  4. Neither the 60-second search limit nor Stop ends it, because `IsMatch` takes no cancellation and has no time limit.
  5. The job is still Pending after a restart, and the saved search answer or the held reference names the same file. A search the person started therefore hangs again.
- **From the check:** true. My timing agrees: 10,000 empty lines 155 ms, 20,000 lines 498 ms. The time grows with the square of the size. `Acquire` runs `Decode` while it holds `_operation`. `Hold` has already saved the reference, so the job starts again with the same file after a restart.
- **Fix:** change only the start of the pattern, from `^\s*` to `^[^\S\n]*` (blanks, but no line break):
  `(?m)^[^\S\n]*\d+\s*\r?\n\d{2,}:…` with the rest unchanged.
  This accepts exactly the same files as today, because `^` already matches at the start of the number's own line. The written fix also refuses files that are accepted now, such as those with two empty lines between the number and the time.
- **Conditions:** I ran this pattern on 13 to 16 MB of empty lines, CRLF lines, spaces, digits, numbered lines and cues without text. Each took 2 to 4 s, so the time follows the size. Six small samples gave the same answer with both patterns.

## Medium (`medium`, items 3 to 24)

### 3. Enter or Add right after typing a folder in the Add dialog does nothing
- **State:** fixed
- **Where (under `app/src`):** `Torrents/AddDraft.cs`, `AreValid` (255-265), `Pass` (1139-1192), `Submit` (876-899), `Confirm` (823-873); `Torrents/AddDialog.xaml.cs`, `OnDestinationLoaded` (138-173)
- **What happens:** The person opens the Add dialog for a torrent, types another folder and presses Enter. Each keystroke changes the draft's folder. `AreValid` then is false until every source with metadata has been checked against that exact folder. Only the poll, once a second, makes that check. Until then Add is disabled, so Enter is ignored without a sign, and a quick click on Add hits a disabled button. The wait is up to one second plus one engine round trip for each source. The button also turns off and on while the person types.
- **From the check:** True, step by step. `TextChanging` in `AddDialog.xaml.cs:154-158` writes each keystroke to `AddDraft.Destination`. The setter raises `PropertyChanged`, and `ShowDraft` (`Shell/MainWindow/Dialogs.cs:169`) sets the button from `CanSubmit`. `AreValid` (`Torrents/AddDraft.cs:255-265`) is then false for a source with metadata, until `Pass` has read `preview_detail` at the new folder. `Poll` runs `Pass` once a second. ContentDialog's Enter handling presses the default button only when it is enabled (`ContentDialog_Partial.cpp`, `VirtualKey_Enter`), and nothing keeps the Enter for later. `docs/contracts/ui/torrents.md:360` promises that Enter in the folder field invokes Add. Typing a folder and pressing Enter at once is ordinary use.
- **Fix:** The idea is right, but the method must not come from `Pass`. `Pass` uses `Read(Consumer.Draft, ...)`, and `AddDraft.Close` withdraws an unsent read of that consumer (`Close`, `PipeClient.Withdraw`). A submit that waited on it could end with a cancellation shown as "Torrent not added". `Submit` already holds the right code for a duplicate reply (1005-1021): `Send("preview_detail", ..., Requester.Window)`, `Apply`, and `Acquire` when the preview has expired.
  1. Move those lines into `private async Task Recheck(AddSource source, string previewId, string destination)`. The duplicate branch calls it.
  2. In `Confirm`, after the loop's `Acquire`, call it for a source with a `PreviewId`, `MetadataReady`, content that is not `Present`, and `SharedDestination != _destination`.
  3. Remove the `SharedDestination` condition, with its two alternatives, from `AreValid`.
  4. Leave `Pass` as it is. It still updates the shared-files line while the person types.
  5. Correct the comment at `AddDialog.xaml.cs:138-141`. The reason that remains is that a ComboBox commits typed text only on Enter or focus loss.
- **Conditions:** `Sharing(Sources)` is read before `Confirm`, so a source checked at another folder starts with an empty list, and `Confirm` refuses the first Add when it finds shared names. The dialog then shows the shared-files line, and the next Add goes through, as for a typed magnet today. An empty folder keeps Add disabled. A folder the engine refuses still comes back through `_destinationFailure`.

### 4. "Skip files" ignores the patterns when there is more than one line
- **State:** fixed
- **Where (under `app/src`):**
  - `app\src\Settings\SettingsPage.xaml` L1269-1278, the `Patterns` text box
  - `app\src\Shared\Setting.cs`, `Setting.TryValue` L458-462, `Setting.InputOf` L248-254, `Setting.HasDraft` L112-115
  - `engine\src\Content.cpp`, `SkipMasks` L43-54
- **What happens:** The person turns on Exclude and types `*.nfo`, Enter, `*.url`. The hint says "One pattern per line". The WinUI text box separates lines with a carriage return (`\r`). The app saves that text unchanged. The engine splits only at a line feed (`\n`), so it reads one single pattern, `*.nfo\r*.url`. No file name matches it. The Add preview and the added torrent then select files that the person asked to skip, and they download. One single pattern works, so the fault looks random.
  - Second effect: The saved default is `*.tmp\nThumbs.db`. When the page shows it, the text box writes its own `\r` form back into `Input`. `Input` then differs from the confirmed text, so the setting has a draft that nobody typed. With Exclude on, leaving Settings saves that draft (`Editor.PrepareLeave` calls `Setting.Depart`). So opening Transfers once can break patterns that worked.
- **From the check:** True. `SkipMasks` (`engine/src/Content.cpp:43-54`) splits only at `\n` and trims `\r` only at the ends of a line. The WinUI text box separates lines with `\r`, and `Setting.TryValue` only trims the text. Two typed lines are therefore one mask that matches no file. Every caller of `SkipMasks` is affected: the preview, the add and the saved torrent facts. `Inspector.TrackerInput` already converts line ends for the same kind of box, so the omission is not intended. Skip files is an ordinary setting, and its failure is silent: unwanted files download.
- **Fix:** The engine change is the repair.
  1. In `SkipMasks`, replace each `\r` with `\n` in the wide text before the `getline` loop. Blank lines are already ignored, so CRLF needs no case. The trim set then needs only space and tab. This also repairs settings and torrents that already hold the `\r` form.
  2. In the app, let `Setting.InputOf` give text with `\r` and `Setting.TryValue` give it back with `\n`. This only stops the draft that nobody typed, which is otherwise saved when the person leaves Settings. It can follow later, because after step 1 both forms mean the same to the engine.
- **Conditions:** Do not convert in the `Input` setter, because the box and `Input` would then differ and the caret could move. Escape (`editor.Text = setting.Input`) and `Submission.IsCurrent`, which compares `Input`, keep working. A saved single-line pattern does not change.

### 5. A correct subtitle that is not UTF-8 is refused after its download is spent
- **State:** fixed
- **Where (under `app/src/Subtitles`):** `SubtitleFile.cs`, `Decode` 335-339 and `Text` 342-371; the result is handled in `Supplier.cs` `Answer` 279-298 and `Acquisition\Acquire.cs` 502-506 and 361-370
- **What happens:** SubDL and SubSource give the uploader's own file. Many older SRT files use Windows-1250, 1251, 1252 or 1256. The reply names no character set for a ZIP entry, so `Text` decodes with strict UTF-8 and throws at the first accented letter. The person sees an error that the supplier's data can't be read. The job ends as Failed, the subtitle is marked unusable, and one download of the daily allowance is gone. A wrong or unknown character set name in the reply header does the same to a correct file.
- **From the check:** true. This is the finding that most people would notice.
  - SubDL and SubSource deliver the uploader's own file. SubSource always sends a ZIP, and neither names a character set for the file inside. `Text` (361-371) then uses strict UTF-8, so the first accented letter of a Windows-1250 or 1251 file throws. `Supplier.Answer` turns that into `Format`. `Acquire.cs` 502-506 marks the subtitle unusable, and 361-370 ends the job as Failed. One of SubDL's 50 daily downloads is gone.
  - It is unintended. `docs/contracts/subtitles/files.md` says "otherwise save the supplier's text unchanged, because guessing an encoding can corrupt a correct file".
- **Fix:** in `Decode`, call `Text(bytes, Encoding.Latin1.WebName)`, and remove the `charset` parameter from `Decode` and its reading in `Supplier.Decode` 303-307. `Text` already looks at the byte-order mark first, so UTF-8 and UTF-16 files with a mark are read as now. Nothing else changes.
- **Conditions:** the bytes that are saved stay the original ones. HTML pages, binary files (a zero byte) and files without a cue stay refused. `Identify` keeps its own strict reading with the ANSI fallback.

### 6. The question about an unfinished draft can open inside a minimized window, so Exit or Close seems to do nothing
- **State:** fixed
- **Where (under `app/src`):** `Shell/MainWindow.cs`, `CloseWindow`, lines 842-851 and 864-868. Compare `ConfirmExit`, line 754, and `BringToFront`, lines 719-730.
- **What happens:**
  1. The person has the Move or Add dialog open with input in it, and minimizes the window.
  2. The person chooses Exit in the tray menu, or Close on the taskbar button.
  3. `CloseWindow` closes the dialog and calls `resolve()`. That opens the question "move, discard or cancel?" (`AskDraft`).
  4. Nothing restores the window, so the question is drawn in a window that is still minimized. The person sees no reaction.
  5. For Exit, the window has already sent `close_reply` `waiting`. The engine then removes its time limit and waits without end for an answer to a question that nobody sees.
- **From the check:** True. `CloseWindow` does not hide the window while a dialog is open (825). It calls `ResolveDraft`, which opens the question with the window still minimized. `engine/src/Desktop/Window.cpp` 479-481 removes the time limit after `waiting`. `docs/contracts/engine/lifetime.md` 323-330, an Owner ruling, says to show the window again when an edit decision needs the person. The proposed place, `AskDraft`, is wrong: `CaptureDialogLayout.cs` 213 calls it for pictures.
- **Fix:**
  1. In `Shell/MainWindow/Dialogs.cs`, `ResolveDraft`, in the `ClosePolicy.Ask` case, call `BringToFront()` directly before `AskDraft`. Skip it under `IsCaptureReview`, as `ActivateRequested` and `ConfirmExit` do.
  2. In the `!accepted` branch of `CloseWindow`, use `BringToFront()` in place of the `AppWindow.Show()` check.
  3. Leave the check in the `RemainingDraft` loop. The Add and Move drafts of that loop reach step 1 too, and the inspector's draft asks no question there.
  4. In the engine, call `AllowForeground(client_->processId)` in `Window::Close` before it sends `close`, as `Window::Confirm` does.
- **Conditions:** a close with nothing to ask stays hidden and does not flash. The `Save` and `Discard` policies ask nothing, so they do not restore the window. A maximized window must come back maximized; `Window.Activate` does that (`3rdParty/microsoft-ui-xaml`, `DesktopWindowImpl.cpp` 403-425). The capture journey "Exit with unfinished magnet" goes through this path.

### 7. A message bar that the person closed stays closed when the same problem happens again later
- **State:** fixed
- **Where (under `app/src`):** `Shell\MainViewModel\Notifications.cs`, `SyncStatus` (139-152), `DismissStatus` (154-160), `_dismissedStatus` (72-75), `ObserveMissing` (233-240)
- **What happens:**
  1. The engine stops. The bar "Downloads stopped" shows with Restart. The person closes it.
  2. The engine runs again, and the bar's problem is over.
  3. Hours later the engine stops again for the same reason. No bar shows, so the person sees no message and no Restart button. The list only stops changing.
  The same happens to a torrent that stops again with the same error, to a second group of the same number of torrents with the same shared reason, and to a drive that disappears again with the same number of torrents.
  The reverse also happens: a closed bar comes back when the person changes the language, although the problem did not change, because the comparison uses the translated text.
- **From the check:** True. `Status`, `StatusAction` and `DialogButton` are records that compare by value, and each command is one instance. So the second occurrence of a problem equals the first. `_dismissedStatus` is cleared only at `Shell/MainViewModel/Notifications.cs` 190, 202 and 238. The disconnect handler (`Shell/MainViewModel.cs` 769-790) and the snapshot code never clear it. `docs/contracts/ui/feedback.md` says "Close until the condition changes". A plausible case: the person closes the bar about a stopped torrent, uses Retry on the row, and the torrent stops again with the same error. No bar shows.
- **Fix:** one change for both parts of this item. The proposed identity "from the facts, not the text" is heavier than needed, because a `FeatureFailure` holds an exception and a `MissingCondition` holds a dictionary, and both compare by reference. Use this instead:
  1. Give `Status` a kind, an enum: Engine, Storage, Stopped, Location, Missing, Features, Discovery, Subtitles, Language.
  2. Add an iterator that yields every lasting status in the priority order of `feedback.md`. The engine, storage, subtitle and language statuses each get a method, as the other five have. `CurrentStatus` returns the first one, closed or not.
  3. Replace `_dismissedStatus` with a dictionary from kind to the closed `Status`. `SyncStatus` shows the first status that is not closed with equal content and not snoozed. The snooze test moves here.
  4. In `SyncStatus`, forget a kind's closed entry when its status is listed with other content, or is not listed any more.
  5. Two cases are not an end of the problem. While the engine is not connected and ready, the lower kinds are not listed. While the page is not Library, Discovery is not listed. Keep the closed entries in both cases.
  6. `DismissStatus`, `AnswerMissing` and `SnoozeLocations` act on the shown status (`AppStatus`), not on `CurrentStatus`.
  7. When the language changes, replace each closed entry with the same kind's new status in `Publish()`, after `Text.Publish`.
- **Conditions:**
  - Step 6 is required. Without it, Close or Snooze on a bar that stands behind a closed one acts on the wrong problem.
  - Snooze still covers changing counts. A Files missing answer still closes the bar at the click and brings it back when the command fails.
  - `AppStatus` keeps its last content while the bar hides. The capture build's `PresentedStatus` stays first.
  - The engine sends its conditions again after the window reconnects (`engine/src/Desktop/Window.cpp`, about 414). A closed bar can then return. That is acceptable.
- **Also, with the same change:** A closed bar hides every less important problem behind it
  - What happens: three torrents stop, and the person closes that bar to handle them later. The Library database then becomes read-only. No bar shows, so Library does not work and the person sees neither the cause nor the Repair button. The same closed bar also hides an unavailable drive, missing files, paused subtitles and an unsaved language, for as long as the stopped torrents wait.
    A second effect: the window remembers only one closed bar. Close the drive warning, then close a stopped-torrents bar that appears above it. When the stopped torrents continue, the drive warning returns although the person closed it.
  - Conditions: the priority order stays. `Settings/Overview.cs` 39, `Torrents/AddDraft.cs` (about 240) and `Torrents/FileDialog.xaml` 496-497 read `CurrentStatus` and need the most important problem also when its bar is closed. The finding missed the reader in `Settings/Overview.cs`.

### 8. While the online provider waits, the IMDb data on this computer identifies nothing
- **State:** fixed
- **Where:** `app/src/Library/VideoLookup.cs`: `Refresh` 335-392, `PrepareSweep` 1182-1222, `ServeSweep` 1227-1327 (the wait at 1242-1248, the catch that sets `sweep.RetryAt` at 1283-1286), `NextSource` 1332-1337
- **What happens:** Automatic downloads are on and the IMDb data is installed. TMDB answers 429, or the laptop is offline, so the provider gets a hold with a retry time.
  1. `PrepareSweep` takes the first source that has pending files. That is the online provider.
  2. Its first file fails with a retry time. `ServeSweep` stores the time in the sweep and waits for it.
  3. The sweep stays in `_sweep`, so `Refresh` returns early for every scroll. The IMDb data is never asked.
  4. When the hold ends, the online request fails again and the next wait starts. Backoff grows from 30 seconds to an hour, and a remote wait can be longer.

  The person sees files without title, type or year, although the data that identifies them is on their disk and needs no network.
- **Fix:** In `VideoLookup`, a hold ends the pass of the source that is held, not the whole sweep. The sweep goes on with the next source, and returns to the held source when its time comes. Give the sweep one pass for each source with its own `RetryAt`, serve the first source that is not waiting, and wait only when every source with files waits. Go on to the next source after an untimed failure too. This removes the special case in `NextSource`.
- **Fix, corrections:** One pass for each source with its own `RetryAt`, serve the first source that is not waiting, and wait only when every source with files waits. Go on after an untimed failure too. Correct line 340 to "that provider's background work". `ServeBatch` already skips held work in this way, so follow it. Do the part under "Also" in the same change.
- **Conditions:** Online first, IMDb for the rest. A held provider gets no request before its time. The status still shows the wait. A file that IMDb matches meanwhile stays eligible for the online provider, as `Eligible` already allows. A provider that failed without a retry time is not asked again until Retry.
  Cancel ends every pass. The person sees one operation, and its text still tells about the wait. A held source gets no request before its time. A finished pass must not start a new sweep unless `_again` is set, or an offline laptop would loop. Files that IMDb matched stay eligible for the online provider.
- **Also, with the same change:** A damaged IMDb file raises a new failure toast at each scroll
  - What happens: `imdb.db` is damaged or cannot be read. The sweep asks it for the first file and gets a `ProviderException` without a retry time. The operation ends as failed and a toast appears. At the next scroll or row refresh the same file is asked again and fails again. The new toast replaces the old one and is announced to a screen reader again, for as long as the person scrolls with unidentified videos on screen.
  - Fix: `VideoLookup` keeps the untimed failure of each source, not only of the online provider. `Refresh` leaves a failed source out until `Reload` or Retry clears it. One rule then serves both sources.
  - **Fix, corrections:** The pass of each source keeps its own untimed failure, and `Refresh` leaves that source out until `Reload` or Retry.
  - Conditions: A damaged IMDb file never blocks the online provider, and the failure is still reported once. Installing or updating the data clears it.
    The failure is reported once. Installing or updating the IMDb data clears it. It never blocks the online provider.

### 9. The inspector shows "1 selected" and no torrent, although one torrent is selected
- **State:** fixed
- **Where (under `app/src`):** `Shell\Inspector\Selection.cs`, `FollowSelection`, lines 115-128; together with `Shell\Inspector.cs`, `Show`, line 431.
- **What happens:**
  1. Torrent A is selected and inspected. The person collapses the inspector to its header.
  2. A is removed from the list.
  3. The person selects torrent B.
  4. The person expands the inspector with its header button.
  5. The inspector shows the empty state with the count "1 selected". General, Files, Trackers and Pieces are disabled. Clicking B again changes nothing. The inspector recovers only when the person selects something else, or runs Properties.
  - The same happens after a page change or minimizing, when the inspected torrent is removed meanwhile and another torrent is selected before the inspector's next frame. A toast that reveals a torrent does this.
  - It also happens after Cancel of a tracker edit whose torrent was removed, when the person selects B before the next snapshot.
- **Fix:** in `FollowSelection`, keep the old selection before the removed target is dropped, and use it for the decision to show another subject:
  ```
  var previous = _selection;
  if (_target is not null && !_owner.Contains(_target))
      Show(null, allPeers: ShowsAllPeers, selection: PeerSelection);
  if (!previous.SequenceEqual(selected) && ChangesSubject(previous, selected))
      Show(selected.Count == 1 ? selected[0] : null);
  else if (!_selection.SequenceEqual(selected) && _target is null && !HasPeerScope)
      RefreshScope(chosen: !OnlyDrops(_selection, selected));
  ```
- **Fix, corrections:** I traced it for these cases:
  - Removed A, selected B: B is shown.
  - The only selected torrent is removed, nothing selected: no `RefreshScope`, as now.
  - A peer scope on the map: it stays when its torrent is removed.
  - An unfinished edit of a removed torrent: `Show` refuses, as now.
- **Conditions:** the second test must keep reading `_selection`, not `previous`. Otherwise removing the only selected torrent runs `RefreshScope`, which moves the person from General to Peers. A peer scope on the map must survive the removal of its torrent. An unfinished edit must keep its removed torrent.
  the second test keeps reading `_selection`, as the finding says.

### 10. The Remove dialog waits for the disk or network that holds the .torrent files
- **State:** fixed
- **Where (under `app/src`):** `Torrents/FileDraft.cs`, `RefreshScope` (116-161) and `MeasureTorrentFiles` (258-274); `Torrents/RemovalDraft.cs:25`; `Shell/MainWindow/Actions.cs:518-520`
- **What happens:** The person presses Delete. The window asks the engine for the file scope, then reads the size of each selected torrent's .torrent file from disk, one after another, and opens the dialog only when all are read. When a .torrent file came from a network share that is offline, or from a drive that sleeps, nothing appears until Windows gives up or the drive starts. During that time `HasDialog` is true, so the window's shortcuts and other dialogs are refused too.
- **From the check:** True. `ShowRemoval` (`Shell/MainWindow/Actions.cs:518-520`) waits for `RefreshScope` before it creates the dialog. `RefreshScope` waits for `MeasureTorrentFiles` (`Torrents/FileDraft.cs:128`), which reads each .torrent file one after another without a limit. Two contracts say that the dialog opens at once because the engine answers without the disk (`docs/contracts/pipe-api.md`, File-operation callers; `docs/contracts/ui/torrents.md:865`). The usual case is a .torrent file on a hard disk that sleeps, which gives a wait of seconds at each Delete. The offline share is the worse and rarer case.
- **Fix:** The late fill is not worth its state. The value is the size of some .torrent files, a few kilobytes.
  1. In `RefreshScope`, start the measuring and wait for the first of it and a 300 ms delay.
  2. When the measuring is first, use its result as today.
  3. When the delay is first, keep the locations as the engine gave them, with an unknown size. Ignore the late result.
  4. `FileLocation.TorrentFileSize` becomes `long?`. `RemovalDraft.TorrentFilesSize` is empty when any size is unknown. `ValueLine` and `Lines` already accept an empty text.
- **Conditions:** The .torrent row is there when the dialog opens and never appears or disappears later. A recorded file that has gone can then be counted, which the engine contract allows ("may have moved or gone since"). Move does not measure (`MeasuresSources` is false) and does not change.

### 11. A decimal typed with the other separator is saved ten times too large, without a message
- **State:** fixed
- **Where (under `app/src/Shared`):** `app/src/Shared/Strings.cs`, `TryInteger` 300-307 and `TryNumber` 309-317. Callers: `Shared/Setting.cs` `TryValue` 458-505 and `SelectUnit` 235; `Strings.TryRate` 320-327; `Torrents/SpeedLimit.cs` 180; `Settings/ConnectionSetup.cs` 767; `Settings/Proxy.cs` 302.
- **What happens:** Windows uses a region with a decimal comma, such as the Netherlands, Spain or Brazil. The person types `2.5` in an upload limit in MB/s and leaves the field. The app reads the dot as a thousands separator, so it saves 25 MB/s. A ratio limit of `1.5` becomes 15. In an English region `1,5` becomes 15 and `0,5` becomes 5. No error shows. The only sign is that the field then shows 25.
- **From the check:** true. I ran the calls: nl-NL `1.5` gives 15, es-ES `2.5` gives 25, pt-BR `0.5` gives 5, en-US `1,5` gives 15. `Setting.TryValue` checks only the range. The person sees the wrong value only if they look at the field again.
- **Fix:** remove `AllowThousands` from `TryNumber` only. Keep it in `TryInteger`. The fields that use `TryInteger` take whole numbers, such as connection limits and ports. There `1,000` is a correct input, and the app itself shows a count limit as `1,000` (`localisation.md` 164). Removing it there would refuse correct input and prevent almost no mistake.
- **Conditions:** the region's own decimal separator still works. `1,000` in a speed field in KiB/s is then refused with the field's message, not saved wrong. No field writes a thousands separator itself.

### 12. The IMDb data does not find a title with an apostrophe when the file name leaves the apostrophe out
- **State:** fixed
- **Where:** `app/src/Library/Imdb/Provider.cs` `Search` 24-72; the index in `app/src/Library/Imdb/Dataset.cs` 475-478; `app/src/Library/VideoLookup/Identification.cs` `Queries` 204-229
- **What happens:** The file is `Oceans.Eleven.2001.1080p.mkv` and only the IMDb data is installed. The query is `"Oceans" "Eleven"`. The full-text index stores "Ocean's Eleven" as the words `ocean`, `s`, `eleven`. The word `oceans` is not in it, so nothing matches and the file is recorded as not found. Schindlers List, Pans Labyrinth and every similar release name fail the same way. The row can still show an IMDb rating, because `Dataset.RatingsByName` finds the same movie by `title_key`. The person then sees a rating beside a "not found" dash.
- **Fix:** In `Imdb.Provider.Search`, take the titles whose `title_key` or `original_key` equals `$title` as well as the full-text matches, as a UNION of row IDs before the join. Both columns are already indexed (`Dataset.cs` 778-779), so the data file does not change.
- **Fix, corrections:** A UNION of the row IDs of the key matches and the full-text matches, then the join. The indexes `titles_by_key` and `titles_by_original` exist.
- **Conditions:** Exact titles first, then by votes, at most 50, and the year filter applies to both parts. One title appears once.
  Write the two key tests as separate parts of the UNION, so that each uses its index. The year filter applies to every part, exact titles come first, the limit stays 50. The early return for an empty word list stays. No migration and no new download are needed, and earlier misses end with the session because `video_attempts` is a temporary table.

### 13. A subtitle named by the movie's title can get a wrong language
- **State:** fixed
- **Where (under `app/src/Subtitles`):** `SubtitleFile.cs`, `Identify` 64-100
- **What happens:** the folder holds `It.Follows.2014.1080p.mkv` and `It.Follows.2014.720p.srt`. The subtitle's name does not start with the video's file name, so all its words are read as language labels. "It" is Italian. Library shows an English subtitle as Italian. `No.Country.for.Old.Men…srt` becomes Norwegian. The text of the file, which would give the right language, is never read.
- **Fix:** compute the names once with the title removed, `Rest(name) ?? FileName.TrimTitle(name, release.Title)`, and use them for both the forced check and the language.
- **Fix, corrections:** `names = found.Select(name => Rest(name) ?? FileName.TrimTitle(name, release.Title))`, used for the forced check and for the language.
- **Conditions:** `English.srt`, `Subs\2_English.srt` and `Movie.en.srt` keep their language.
  `TrimTitle` returns the whole name when it does not start with the title, so `English.srt` and `2_English.srt` keep their language. A subtitle that gets no label any more has its text read, which is the existing next step.

### 14. TMDB never takes over a TV episode that the IMDb data identified, and its requests are wasted
- **State:** fixed
- **Where:** `app/src/Library/Tmdb/Provider.cs` 180-183 (`ImdbId`) and 240-244 (`append_to_response`); `app/src/Library/VideoLookup/Identification.cs` 81-83; `app/src/Library/Store/Identification.cs` `Begin` 285-308
- **What happens:** The IMDb data identified an episode. The person then turns on automatic downloads with TMDB, or runs Fetch metadata on several episodes.
  1. `Begin` reads the series' IMDb ID from the existing match as `KnownTitle`.
  2. TMDB is asked for the search, the series and each episode, and finds the right one.
  3. The TMDB answer has no IMDb ID for a series, so `video?.ImdbId != title` is always true and the answer is dropped.
  4. The attempt is saved as "no match".

  The person gets no episode name from TMDB, no synopsis and no cast, and the batch dialog then lists the episodes under "Not found last time" although TMDB has them.
- **From the check:** True. `Library/VideoLookup/Identification.cs:81-83` drops the answer when `video?.ImdbId` differs from the known title, `Library/Tmdb/Provider.cs:180-183` returns null for every series, and the IMDb data stores the series' ID on an episode. A person who starts with the IMDb data and then turns on TMDB gets no episode name, synopsis or cast. The batch dialog then says the episode was not found.
- **Fix:** The written fix leaves open how records saved earlier are repaired. They are kept, so they would fail for ever.
  1. Add `external_ids` to `append_to_response` for a series, and set `ImdbId` from `external_ids.imdb_id` when the kind is a series.
  2. When a saved series record has no `external_ids`, read `tv/{id}/external_ids` as a record of its own through the same `Read`, and add it to `Records`. A new series then costs no extra request and an old one costs one.
- **Conditions:** The URL of the extra record must use the plain `?language=` form and not `append_to_response`. A series without an IMDb ID gives an empty value, which must stay null and must not cause a request each time. TMDB episodes then show the IMDb rating of the series, as episodes from the IMDb data do now. Movies do not change.

### 15. Settings reads the network adapters, the Windows handlers and the Library folder tree once, and shows that old answer on every later visit
- **State:** fixed
- **Where (under `app/src`):**
  - `app\src\Settings\SettingsPage.xaml.cs`, `OnLoaded` L81-97 (`RefreshAdapters`, `Registration.Observe`)
  - `app\src\Settings\FoldersPage.xaml.cs`, `Loaded` handler L73-82 (`Model.Open`)
  - `app\src\Settings\SettingsPage.xaml.cs`, `ShowChild` L375-393
  - `app\src\Shell\MainWindow\Workspace.cs`, `GetSettingsPage` L238-264 and `UpdatePage` L304-313
- **What happens:** These reads run in `Loaded`. The window creates each page once and afterwards only hides and shows it. Hiding does not unload a page, so `Loaded` does not run again. Until the window is closed:
  - Adapters: The person opens Settings, then connects a VPN whose adapter appears only while it is connected. They return to Settings, Network. The VPN is not in the list, so they cannot choose it. An adapter marked unavailable also stays marked after it returns.
  - Library folders: The person opens the page while gozler is stopped or not installed. The header says so and the tree is empty. They start or install gozler and open the page again. It still shows the old failure and an empty tree. The page has no Retry.
  - Windows integration: The person changes the app for torrent files in Windows and returns to Settings. The page still names the old app. The rows exist so that the person sees what a click starts (`settings.md` L606-609).
- **From the check:** True. The window hides pages through `Visibility` (`Controls/Motion.cs`), so `Loaded` runs once. `RefreshAdapters` has one caller (`Settings/SettingsPage.xaml.cs:95`) and `FolderTree.Open` has one. The comment at `Settings/FolderTree.cs:24-25` says a failure "ends the tree until the page opens again", and that does not happen. A VPN adapter that appears after the first visit cannot be chosen, and Library folders shows an old gozler failure without a way to retry.
- **Fix:** The written fix would open the folder tree on every visit. `Open` rebuilds the roots and loses the expanded folders and the scroll position, so it needs a narrower rule.
  1. In `SettingsPage.RefreshSubtitles` (`Settings/SettingsPage/Subtitles.cs:19-36`) keep the last value of `visible`. When it changes from false to true, start `Model.RefreshAdapters()` and `Model.Registration.Observe()`. Remove both from `OnLoaded`. `Editor.ShowPlugins` already reads once on the same edge.
  2. For folders, let the Folders branch of `UpdatePage` (`Shell/MainWindow/Workspace.cs:304-313`) call one method of the page. It opens the tree again only when the tree has a failure, or when a drive was being indexed or could not be read. Leave the `Loaded` and `Unloaded` handlers as they are.
- **Conditions:** `RefreshSubtitles` also runs for a language change and a category change, and neither may start a read. `Observe` sets `IsPending`, so the two switches are disabled for a moment at each visit; search navigation focuses the row and not the switch, so it still works. The old values stay on screen until the new answer arrives.

### 16. A video that cannot be read for its hash keeps its search "Searching" for ever
- **State:** fixed
- **Where (under `app/src/Subtitles`):** `Acquisition\Acquire.cs`, `Acquire` 283-297; `SubtitleFile.cs`, `Hash` 437-476; `Acquisition\Jobs.cs`, `SetOutcome` 173-174
- **What happens:** with OpenSubtitles the app reads the start and end of the finished video. If that fails, `Hash` returns null and the job becomes Pending for one minute, then tries again, without end. The person gets no message, the batch never completes, and the app never does the search by release name that would work. This happens when the file denies reading, when its size on disk differs from the torrent's, or as long as another program has it open for writing.
- **From the check:** true. `Hash` returns null for a file that denies reading, for a size that differs from the torrent's, and while another program has the file open for writing. `Acquire.cs` 291-296 then tries again every minute, without end and without a message. It also blocks the person: `CanFind` is false while a requested job is unfinished (`Acquire.cs` 18, `Work.cs` 81), so no other Find can start until Stop.
- **Fix:**
  1. Remove the block at 291-296, so the search goes on with `Hash = null`.
  2. Open the file in `Hash` with `FileShare.ReadWrite | FileShare.Delete`.
  3. In `Lookup.cs` 142, use `if (supplier.SupportsHash && lookup.Stage == SubtitleStage.Release) return [];`. With the written fix, `lookup.Hash is null` is still true there, so the person would get only an exact release match and never the best guess. In the complete stage nothing better can come later.
- **Conditions:** `ValidateLookup` still runs before and after the read, so a movie that moved still cancels the step. A missing file still ends as Missing. For every other lookup, step 3 gives the same answer as now, because the worker has a hash exactly when the stage is Complete.

### 17. A full download disk spends one download of the allowance at each reconciliation
- **State:** fixed
- **Where (under `app/src/Subtitles`):** `SubtitleFile.cs`, `Probe` 379-390; `Acquisition\Acquire.cs`, `Download` 478-512 and `SaveFailed` 390-404; `Acquisition\Storage.cs` 198-200
- **What happens:** before a download, `Probe` creates an empty file to see whether the folder accepts it. An empty file also works on a full disk. The app then spends a download, and writing the file fails. The job waits as Unavailable. The next reconciliation makes it due again, and the same download is spent again. When the disk is full, other torrents still change, so this repeats until the daily allowance is used up.
- **Fix:** give the probe file a size, for example 1 MB with `FileStreamOptions.PreallocationSize`, which fails at creation when the disk has no room. `Probe` stays the one owner of this check.
- **Fix, corrections:** I settled the open question. A `FileStream` with `CreateNew`, `DeleteOnClose`, a buffer of 1 and a `PreallocationSize` above the free space failed at creation with "disk full" (0x80070070) and left no file. The same call with 1 MB succeeded.
- **Conditions:** the probe file is still deleted when it closes, and a file system without preallocation still passes.
  `Probe` still throws an `IOException`, so `SaveFailed` handles it. A disk with less than 1 MB free is then refused although a small subtitle could fit, which is right.

### 18. OpenSubtitles may drop every subtitle of an episode whose file name holds the show's year
- **State:** fixed
- **Where (under `app/src/Subtitles`):** `Suppliers\OpenSubtitles.cs`, `Search` 165; the same doubt in `Suppliers\SubSource.cs` 89 and `Suppliers\SubDL.cs` 80 (a series' year)
- **What happens:** for `Doctor.Who.2005.S10E01.mkv` the host compares 2005 with the year the supplier reports. If OpenSubtitles reports the episode's own year (2017), `Supplier.Fits` drops the subtitle, also when the file's hash matches exactly. The person sees "no match" for every such episode.
- **From the check:** the contradiction is real, and for OpenSubtitles the check gives nothing.
  - `OpenSubtitles.Titles` 259-269 reports no year for a show, on purpose. `Search` 165 reports one for an episode, and `Supplier.Fits` 479 compares it with the file's year.
  - A title search has already chosen the show by its ID (`parent_feature_id`), and a hash search names the file. So the year of an episode can only remove correct subtitles. This holds whatever the year means.
  - The example is weak. For `Doctor.Who.2005` two shows have the same title, so `Choose` (507-519) already finds no single one, except in a hash search. A show whose title has one listing, in a file such as `The.Good.Doctor.2017.S03E01`, is the case that the fix helps.
- **Fix:** OpenSubtitles only: `Year = movie ? (int?)Number(feature, "year") : null`. Leave SubSource and SubDL as they are. There the year chooses between shows of the same title before anything else has, so removing it can lose a match that works today.
- **Conditions:** movies still compare the year.

### 19. City data cannot be downloaded when Windows uses a non-Gregorian calendar
- **State:** fixed
- **Where (under `app/src`):** `Shared\Geolocation.cs`, `Fetch`, line 231
- **What happens:** The person's Windows regional format is Thai, Arabic (Saudi Arabia) or Persian. They choose Get city
  data, or Download in Settings. The app asks DB-IP for `dbip-city-lite-2569-12.mmdb.gz` (Thai) instead of
  `2026-12`. The month before gives a wrong name too, so both requests answer 404 and the download fails every time.
  The person cannot get city data at all.
- **Fix:** Build the month text with the invariant culture:
  `month.ToString("yyyy-MM", CultureInfo.InvariantCulture)`. Nothing else changes. `app\CountryData.ps1` line 15 has
  the same form, but it runs only on a build machine; pass the invariant culture there too.
- **Fix, corrections:** InvariantCulture`. In `app/CountryData.ps1` make the same change in line 15.
- **Conditions:** UTC month and the previous-month fallback stay.
  UTC and the fallback to the month before stay.

### 20. OMDb's used-up daily allowance is treated as a refused key, so lookups stop instead of waiting
- **State:** fixed
- **Where:** `app/src/Library/Omdb/Provider.cs` `Refusal` 213-225; `app/src/Library/VideoLookup/Requests.cs` `Get` 13-32 and `Send` 40-86; `app/src/Shared/Network/ProviderHttp/Replies.cs` `Classify` 11-45
- **What happens:** OMDb allows a fixed number of requests a day for each key, and many people share the built-in key. When the allowance is used up, OMDb is reported to answer with status 401 and the text "Request limit reached!". `Classify` turns every 401 into Refused and records an Attention hold with no end. The person reads that the provider refused the key. Automatic lookups stay off until the person presses Retry or changes the key, although nothing is wrong with the key and OMDb answers again the next day.
- **From the check:** The handling is certain: `Replies.Classify` turns every 401 into a refused key with a hold that has no end, before anyone reads the body. That OMDb sends 401 for a used-up allowance rests on reports of other projects. Some report 401 and some report 200, so both forms must work. The built-in key is shared, so exhaustion is plausible, but only for a person who chose OMDb instead of the default TMDB.
- **Fix:** Use the existing `ProviderCall.Quota`, without a change to the adapters' contract. In `VideoLookup.Get` (`Library/VideoLookup/Requests.cs:13-32`) set `Quota` for a 401 reply only. Parse the body. When it is not a JSON object, return null. When `refusal(data)` is `VideoFailure.Exhausted`, return a quota for the whole access path (an empty operation) with the reply's `RetryAt`. Correct the comment at `Library/Omdb/Provider.cs:213`.
- **Conditions:** "Invalid API key!" with 401 still needs attention. The 200 form keeps its present path, which `app/tests/SourceChecks.ps1:1447-1470` checks. A wait without a stated end takes the policy's default of one hour. A hold that is already saved as needing attention stays until the person presses Retry.

### 21. With a chosen network adapter, a failed IPv6 name lookup throws away the IPv4 address already found
- **State:** fixed
- **Where (under `app/src/Shared`):** `app/src/Shared/Network/ProviderHttp/Dns.cs`, `Resolve` 15-84; `app/src/Shared/Network/ProviderHttp.cs`, `ConnectAdapter` 429-431 and `Connect` 390-410.
- **What happens:** The person chooses an adapter, such as a VPN. The app asks its DNS server for the IPv4 address and then for the IPv6 address. Some DNS servers and VPN resolvers answer the second question with an error. The app then drops the IPv4 address that it has, and says that the adapter cannot reach the provider. Video information, subtitles, the update check and data downloads all fail through that adapter, although the connection works. A slow IPv6 answer also uses up the connection's time limit.
- **From the check:** the code is certain. `Dns.cs` 49 throws for every status except success, "no records" and "no such name", and the IPv4 addresses in `addresses` are lost. `Connect` 397-409 then says that the adapter cannot reach the provider.
- **Fix:** Pass `Resolve` the address families of the adapter's local addresses, and ask only for those. Keep the first lookup error, and throw it only when no address was found at all.
- **Fix, corrections:** An adapter with IPv6 switched on nearly always has a link-local address (`fe80::`), so "ask for the families of the local addresses" would still ask the IPv6 question on an IPv4-only VPN. Ask for type 28 only when `local` holds an IPv6 address that is not link-local, which is the pairing rule that `ConnectAdapter` uses. Keep the first error, and throw it only when no address was found.
- **Conditions:** Names are still resolved only through the chosen adapter. Cancellation still ends the lookup.
  names are still resolved only through the chosen adapter. Cancellation still ends the lookup at once.

### 22. A file name with non-Latin digits stops Library from reading the other torrents' files
- **State:** fixed
- **Where (under `app/src/Shared`):** `app/src/Shared/FileName.cs`, `Interpret` 275-286 and the patterns `Episode` 293-299, `EpisodeNumber` 301 and `Year` 304. It is reached from `FileSources.FileWriter.Save` 797 for torrent files and disk files.
- **What happens:** A torrent holds a file named, for example, `Season ١` or `١x٠٢` with Arabic digits, or with full-width digits. The pattern matches, and then `int.Parse` throws `FormatException`. `LibrarySource.Run` ends its pass. The next snapshot starts it again and it takes the same torrent first, so it fails again. The torrents that come after it are never read, and Library stays not ready. For a disk file the result is the one in item 23.
- **Fix:** Write `[0-9]` instead of `\d` in `Episode`, `EpisodeNumber` and `Year`, including their lookarounds. Such a name is then a title without a season or year.
- **Fix, corrections:** `[0-9]` for each `\d` in `Episode`, `EpisodeNumber` and `Year`.
- **Conditions:** Names with ordinary digits give the same season, episode and year as now.
  names with ordinary digits give the same result.

### 23. One media file with a damaged name stops disk discovery for the files after it
- **State:** fixed
- **Where (under `app/src/Shared`):** `app/src/Shared/FileName.cs`, `Normalize` 107-114; `app/src/Shared/FileSources.cs`, `FileWriter.Save` 817; `app/src/Shared/DiskSource.cs`, `Read` 627-631 and `RefreshOnce` 348-360.
- **What happens:** Windows allows a file name that holds half of a two-part Unicode character (an unpaired surrogate). Damaged archives and old tools leave such names. When one video, music or subtitle file on a fixed drive has one, and Library discovers files on the disk, `Normalize` throws. The database job rolls back, so up to 2,000 files of that job are lost, and the later jobs do not run. Library says that gozler failed. Retry fails in the same way every time, until the person finds and renames a file that no message names.
- **Fix:** In `DiskSource.Read`, leave out an item that has `path_u16`, and remove the code that rebuilds the name. SQLite stores text as UTF-8, which cannot hold such a name, so a saved path could never match the file again. Every other file is then found.
- **Fix, corrections:** It also removes code.
- **Conditions:** An item without `path_u16` is read as now. A torrent's files do not take this path.
  an item without `path_u16` is read as now. The file with the damaged name does not show in Library, and `docs/contracts/library/disk.md` should say so in one sentence.

### 24. After the PC clock is set back, provider requests wait silently for as long as the clock was ahead
- **State:** fixed
- **Where (under `app/src/Shared`):** `app/src/Shared/Network/RequestPolicy/Access.cs`, `Reserve` 41-57 and 88, `Full` 172-193, `Judge` 130-137.
- **What happens:** The PC clock is some hours ahead, for example after another operating system set it on a dual-boot PC. The app sends a request to a provider and saves its start time. Windows then corrects the clock. The newest saved start now lies in the future, so `Reserve` returns "last start plus one second minus now", which is hours, and waits that long. The work shows as running, with no reason and no retry time. The wait comes back after a restart, because the time is saved. Above about 49 days `Task.Delay` throws instead. A saved hold also lasts longer than its 24-hour maximum by the same amount.
- **From the check:** true. `Access.cs` 51-57 computes the wait from the newest saved start without an upper limit, and 88 waits with only the caller's cancellation. A subtitle search ends after its own 60 seconds. A Library lookup and a download wait for hours and show no reason.
- **Fix:** count only starts up to now. In `Reserve`, add `AND started<=$now` to the `SELECT MAX(started)`, and bind `$now` before it. In `Full`, add `AND started<=$now`. Do not delete the later rows; the existing `DELETE` removes them when they are a day old.
  Do not change `Judge`. A provider's wait is stored as exactly now plus 24 hours. After an ordinary clock correction of one second, the written rule would treat that wait as ended and send a request during a used-up quota. The contract also says that the cap "does not rewrite existing stored holds". A hold shows its retry time, so it is not silent.
- **Conditions:** one second between requests after a restart, and the rate windows, stay. The check in memory uses a clock that cannot go back.

## Small (`small`, items 25 to 62)

### 25. A maximized window opens restored after it was closed while minimized
- **State:** fixed
- **Where (under `app/src`):** `Shell/MainWindow/Placement.cs`, `WritePlacement`, lines 277-279; `RememberBounds`, lines 123-137.
- **What happens:** the person works maximized, minimizes the window, then chooses Exit in the tray or Close on the taskbar. The next start opens the window at its smaller restored size.
- **Fix:** keep a `_maximized` field beside `_normalBounds`. Set it in `RememberBounds`: `Restored` sets false, `Maximized` sets true, `Minimized` leaves it. Save the field, and remove the presenter check from `WritePlacement`.
- **Fix, corrections:** A `_maximized` field that `RememberBounds` sets for Restored and Maximized and leaves for Minimized.
- **Conditions:** hiding the window before the save must not change the value. `RememberBounds` already runs in `WritePlacement`.
  a restore from a saved maximized state must set the field before the first save.

### 26. An added torrent is not shown when another dialog follows the first one
- **State:** fixed
- **Where (under `app/src`):** `Shell/MainWindow/Workspace.cs`, `RevealTorrents`, lines 58-63; `Shell/MainWindow/Dialogs.cs`, `Interact`, lines 58-65.
- **What happens:** the person confirms the merge question, or adds a torrent, while another source arrived in the meantime. The first dialog closes and the Add dialog for the waiting source opens at once. The first torrent is never selected or scrolled into view. "Show torrent" on a toast is lost in the same way.
- **Fix:** wait in a loop: `while (_interaction is { } interaction) await interaction.Completion.Task;`. The comment "once any open dialog completes" is then true.
- **Fix, corrections:** The `while` loop in `RevealTorrents`.
- **Conditions:** the torrents can be removed during the wait. `Model.Select` already refuses torrents that are gone.
  several waiting reveals continue in their order. Torrents that are gone are refused by `Model.Select`.

### 27. An unrelated command removes the message that says when resumed torrents start
- **State:** fixed
- **Where (under `app/src`):** `Shell\MainViewModel.cs`, `SendTo` (1157-1174), line 1168
- **What happens:** all transfers are paused by the schedule. The person resumes torrent A, and a toast says when A starts and offers Resume. The person then verifies, pauses or retries torrent B. The toast about A disappears, although A still waits.
- **Fix:** in `SendTo`, set `_waiting` for resume and force while transfers are paused. For pause, take the paused torrents out of `_waiting`, and clear it when none is left. Leave it alone for every other command.
- **Fix, corrections:** In detail: resume and force set `_waiting` to the torrents while the session is paused, else to null. Pause removes its torrents from a non-empty `_waiting` and sets null when none is left. Every other command leaves it alone.
- **Conditions:** after Resume all, `_waiting` is an empty array that means "all", so pausing one torrent must not be read as "none left". Announce `ResumeMessage` only after a resume or force command; another command announces its own acceptance. A disconnect still clears it.
  an empty array means "all torrents" and must not be read as "none left". Announce `ResumeMessage` only after resume or force. A disconnect still clears `_waiting`.

### 28. A file choice made in search results reopens the folders the person closed
- **State:** fixed
- **Where (under `app/src`):** `Controls/FileSelection.cs`, `Send` (597-609), `Query` (484-502), `Reload` (180-189), `Restore` (506-540), `Expanded` (543-550), `FileNode.Open` (855-860)
- **What happens:** The person searches the files, collapses a folder in the results and then unticks another file. The results are built again from a new engine reply, and every folder in it opens. The collapsed folder is open again and the rows below it move under the pointer. The same loss happens in a torrent with more than 10,000 rows when the search is cleared or a refused choice reloads the rows: a folder that the person had closed, in a level that fits, is open again.
- **From the check:** True. `Send` (`Controls/FileSelection.cs:597-609`) calls `Query`, `Query` calls `Build`, and `FileNode.Open` sets `IsExpanded = true`. No code keeps the closed state. The cause is wider than the finding says: one tick replaces up to 10,000 rows to refresh one number, the wanted count of the matches. The rebuild has a second fault that nobody listed. `Send` takes `_generation` before its edit. A second tick made while the first tick's `tree` reply is on its way sees another generation when its own reply arrives, returns early, and reads nothing again. The rows come from a reply that the engine can have made before the second edit. In Add, that row shows the person's choice undone, although the engine has it, until the next choice. The window is one round trip, so this is rare.
- **Fix:** Do not rebuild for a choice.
  1. In `Send`, always run `Apply(reply, false)`.
  2. With a search, then read the same query again. Walk the reply's `folder` object and call `Read` on the row that already exists: `_folders` by path, `_files` by index. Set `_matches = matches with { Wanted = match_wanted }` and call `Refresh(notify: false)`. The same text over the same files gives the same rows, so nothing else changes.
  3. `Reload` with a search uses the same path, so a refused choice also keeps the folders.
  4. `Query` with a new text still builds.
  5. For a tree above the window, in `Restore` after `BuildTree`: `Forget` each folder in a copy of `_opened` that is not in `restore` and is still in `_opened`. Do not only set `IsExpanded = false`, as the finding proposes. The contract says that collapsing such a folder forgets its rows, and a closed folder that keeps its rows takes window space.
- **Conditions:** A new query opens its results. The reply is dropped when the text changed meanwhile, as `ReadCurrent` does now. Clearing a search still opens the folders in the order they were opened. The inspector still shows its unsent choices.

### 29. A click on a partly ticked folder skips all its files, while Select all ticks them
- **State:** fixed
- **Where (under `app/src`):** `Controls/FileBrowser.xaml`, the Wanted check box of a row; `Controls/FileSelection.cs`, `FileNode.Wanted` (776-792); `Controls/FileBrowser.xaml.cs`, `OnAll` (152-156)
- **What happens:** A folder with some files ticked shows a mixed check box. A click on it, meant to take the whole folder, unticks every file, and the person's choices in that folder are lost. A click on the mixed Select all box above the list does the opposite: it ticks everything.
- **Fix:** One rule for both: a mixed box becomes ticked. Bind the row's box one way and handle its click as `OnAll` does, with `Wanted != true`.
- **Fix, corrections:** The handler must also set the box again from the row, `box.IsChecked = node.Wanted`, as `OnAll` does, because a choice that changes nothing raises no change. Add one sentence to the file browser contract: a click or Space on a mixed box ticks it.
- **Conditions:** Space on the box follows the same rule. Want keeps the priority of files that already have one, so ticking a mixed folder loses nothing.
  Space and the mouse follow one rule. A disabled or detached list leaves the box as it was. The `Wanted` setter goes when nothing else writes it.

### 30. Pieces shows another torrent's map
- **State:** fixed
- **Where (under `app/src`):** `Torrents\PiecesMap.xaml.cs`, `Draw`, lines 236-237.
- **What happens:** the person looks at Pieces of torrent A, changes to General, selects torrent B and returns to Pieces. A's squares appear under B's name, beside the status Loading, until B's pieces are read. When B's read fails, A's squares stay.
- **Fix:** delete lines 236-237. Null data then fails the next test (`_data is not { Count: > 0 }`), and `Clear` runs.
- **Fix, corrections:** Delete the two lines.
- **Conditions:** changing the selected row while Pieces is open must keep the old picture until the new one is drawn. It does, because of the return at line 423.
  a row change while Pieces is open keeps the old picture, because `InspectorPane.Refresh` returns while `IsReplacing` (`InspectorPane.xaml.cs` 423). After an engine restart the map is empty until the new pieces arrive. That is correct, because the new session has sent nothing yet.

### 31. The Speed limit dialog shows the old limits while it closes after Save
- **State:** fixed
- **Where (under `app/src`):** `Torrents\SpeedLimit.cs`, `Submit`, line 127.
- **What happens:** a torrent has a limit of 1 MB/s. The person types 5 and presses Save. The engine accepts it, and the field changes back to 1 while the dialog plays its close animation. It looks as if the save failed.
- **Fix:** replace the `Discard` call with taking the accepted input as the new start: `_download = _download with { Input = _downloadInput }`, and the same for `_upload`. The typed text stays, and `HasDraft` becomes false.
- **Fix, corrections:** `_download = _download with { Input = _downloadInput }`, and the same for `_upload`.
- **Conditions:** `HasDraft` must be false after a successful save, so that a window that closes at the same moment does not send the limits again.
  `HasDraft` is false directly after the save. `Begin` sets both fields again for the next dialog, so the kept text cannot reach another torrent.

### 32. Answering No to Windows' permission prompt is reported as a failure
- **State:** fixed
- **Where (under `app/src`):** `Shell/MainWindow/Opening.cs`, `OpenPath`, lines 53-60. Its callers are `Open` (25) and `Shell/MainWindow/Library.cs` line 67.
- **What happens:** the person opens a downloaded installer. Windows asks for administrator permission and the person answers No. TinyTorrent shows an error toast. In Library, the row gets the error icon and "opening error". The person did nothing wrong and nothing failed.
- **Fix:** in `OpenPath`, complete with null when the error is 1223. That one place serves both callers. Move the `Declined` constant to one place that both files use.
- **Fix, corrections:** In `OpenPath`, complete with null for 1223. A named constant in `Opening.cs` is enough; a shared owner for one number is optional.
- **Conditions:** every other error is still reported.
  every other error is still reported.

### 33. After the engine disconnects, the peers table shows old speeds as if they were current
- **State:** fixed
- **Where (under `app/src`):** `Shell\Inspector.cs`, `Disconnect`, lines 532-543; `Torrents\Peer.cs`, `DownloadText` and `UploadText`, lines 35-38.
- **What happens:** Peers is open and the engine stops or the pipe closes. Torrent rows change their speeds to a dash and the peer map empties. The peers table keeps every row with its last speed and the state Connected, until the engine answers again.
- **From the check:** True. `Inspector.Disconnect` (532-543) changes no peer, and `Torrents/Peer.cs` 35-38 looks only at the peer's own state. `docs/contracts/ui/torrents.md` 213-216 says that old rates must not appear current. The proposed fix breaks the first half of the same sentence, "Retain ... last-known read-only values": the state Known hides progress and totals, and its hint says "Address found, not connected", which nobody knows at that time. Zero rates would also change the sort order.
- **Fix:** use the state that says what is true. `PeerState.Unknown` exists, with its own icon and the text "Unknown".
  1. In `Peer`, `DownloadText` and `UploadText` show the dash for Known and for Unknown.
  2. Add `Peer.Disconnect()`. For a peer whose state is not Known, it copies the values, sets only `State` to Unknown, and calls `Apply` with the result of `Compare`. The rates stay in the record.
  3. `Inspector.Disconnect` calls it for each peer in `Peers`, also when the inspector is collapsed.
- **Conditions:** progress, totals, client and row order stay. The table needs no `RowsUpdated`, because the sort values of the rate columns do not change. The next reply compares against the new record and restores the state and the texts by itself. The summary's counts stay as last-known values. The map already drops its peers while the engine is away.

### 34. A failed "Set as default" reports the added torrents as not added
- **State:** fixed
- **Where (under `app/src`):** `Torrents/AddDraft.cs`, `Submit` (1039-1053)
- **What happens:** The person ticks Set as default download folder and clicks Add. The engine adds the torrents. Then saving the default folder fails, for example because the connection drops or the engine cannot write its settings. The dialog stays open and empty with "Torrent not added". The torrents were added.
- **Fix:** Give the save its own catch. Report its error through `_owner.Notifications.Report`, then run `Clear()` and return true.
- **Fix, corrections:** `_owner.Notifications.Report(error, "failed_settings", null, null)`. The plain `Report(error)` gives a lost connection the general title, because `ErrorTitle` knows a command only for a `CommandException`. Then run `Clear()`, announce, and return true.
- **Conditions:** The person still sees that the default folder was not saved. A failed add still keeps the dialog open.
  The failure must not skip `Clear()`. A failed add still keeps the dialog open.

### 35. The priority menu can change the files of another torrent
- **State:** fixed
- **Where (under `app/src`):** `Controls/FileBrowser.xaml.cs`, `ShowPriority` (170-197)
- **What happens:** The person opens the priority menu on files in the inspector. While it is open, the inspector changes to another torrent, for example because a pasted batch finishes and the window reveals the added torrents. The person then picks Don't download. The menu holds the rows of the first torrent but sends the choice through the browser's current model, so files with the same numbers in the new torrent are skipped.
- **Fix:** Read `Model` into a local variable when the menu opens and use it for the enabled check, the texts and `Choose`. A model that the inspector has left is detached, so its `Choose` does nothing.
- **Conditions:** The menu still stays open after a choice and still shows the new check mark.
  `Inspector.Clear` detaches the old model, so its `Choose` does nothing. In Add the old model stays attached to its source, so the choice goes to the torrent the menu was opened for. The menu's `() => Model.Text` can stay.

### 36. Preview moves the focus to the folder box
- **State:** fixed
- **Where (under `app/src`):** `Torrents/AddDialog.xaml.cs`, `OnPreview` (203-207) and `FocusError` (209-224)
- **What happens:** The chosen folder is on a drive that is not available. The person pastes a magnet link and clicks Preview. The preview works, but the focus jumps to the folder box, and the folder side opens again if the person had hidden it.
- **Fix:** In `OnPreview`, set the focus only when `HasMagnetError` is true. `FocusError` stays for a refused Add and for the dialog's opening.
- **Conditions:** A refused magnet still takes the focus back to its box.
  A refused magnet takes the focus back. A refused Add and the dialog's opening still use `FocusError`.

### 37. The Add dialog keeps an error after its cause has gone, under the wrong title
- **State:** fixed
- **Where (under `app/src`):** `Torrents/AddDraft.cs`, `Fail` (417-423), `Problem` (239-245), `Pass` (1139-1192)
- **What happens:** The person opens a folder, searches or ticks a file in the Add dialog while the connection drops. The error bar shows "Torrent not added" with the connection error, although nobody pressed Add. After the reconnect the preview is read again and the kept choice is sent again, but the bar stays until the person presses Add, adds another source or cancels.
- **From the check:** True. `Fail` (`Torrents/AddDraft.cs:417-423`) writes `_failure`, and `Problem` titles every `_failure` with `failed_add`. After a reconnect `Pass` calls `Acquire`, which does not clear it. It needs a choice or a folder read in flight when the connection drops, or a refusal.
- **Fix:** State on each source and a new title in six languages are more than this needs. Add one field, `_fileFailure`, on the draft.
  - `Fail` sets it instead of `_failure`.
  - `Problem` shows it after the `_failure ?? StoppedFailure` case, as `Headline.Of(_strings.Error(_fileFailure))`. The error's own first sentence is then the title, so no text is added.
  - Clear it when `Edit` succeeds, when `Prepare` has applied a preview, and where `_failure` is cleared.
- **Conditions:** Do not clear it in `ReadTree`. After a refused choice, `Files.Reload()` reads the rows at once, and a clear there would remove the error before the person reads it. The error must not disable Add.

### 38. The two map buttons can stay disabled after a dialog closes
- **State:** fixed
- **Where (under `app/src`):** `Shell/MainWindow/Connections.cs`, `CanShowMap`, lines 34-39; `Shell/MainWindow.cs`, `RefreshMaps`, lines 516-524.
- **What happens:** a notice of the model arrives while a dialog is open, for example because the person types a folder in Move. The two map buttons in the toolbar become disabled. The person cancels the dialog. The buttons stay grey until the next notice of the model or the inspector. During transfers that is about a second. With everything paused it can take until the limits' once-a-minute refresh.
- **Fix:** remove `!HasDialog` from `CanShowMap`. It protects nothing: a dialog covers the toolbar, `AddShortcut` (576) and `OnSearchSubmitted` (560) already refuse while a dialog is open, and `PrepareNavigation` refuses the navigation.
- **Fix, corrections:** Remove `!HasDialog`.
- **Conditions:** Ctrl+M must still do nothing behind a dialog. `AddShortcut` ensures it.
  Ctrl+M still does nothing behind a dialog, because `AddShortcut` (576), `OnSearchSubmitted` (560) and `PrepareNavigation` refuse.

### 39. A manual update check without a connection to the engine stops that day's automatic check
- **State:** fixed
- **Where (under `app/src`):** `Shell\Updates.cs`, `CheckRelease` (139-165)
- **What happens:** the engine is stopped or its network route is not confirmed yet. The person chooses Help > Check for updates. The window says that it could not check, and no request leaves. The attempt is still saved as today's check, so the automatic check does not run for 24 hours after the connection returns.
- **Fix:** save the attempt after both tests (`CanCheck`, and the setting for an automatic check), directly before `Release.Latest`.
- **Fix, corrections:** Save directly before `Release.Latest`, after both tests.
- **Conditions:** a failed request still counts as the day's attempt. The version that an earlier check found stays. The manual check still reports its failure.
  a request that failed still counts as the day's attempt. `StateFile.Save` does not throw for a disk error, so the move adds no new failure inside the `try`.

### 40. After a language change the title bar can be wider than the window, except on Settings
- **State:** fixed
- **Where (under `app/src`):** `Shell/MainWindow/Chrome.cs`, `UpdateMinimum`, lines 572-583.
- **What happens:** the window is at its minimum width and shows Torrents or Library. The person chooses a language with longer menu names from the title-bar button. The minimum width grows, but Windows applies a new minimum only at the next resize by the person. The title bar's parts no longer fit and overlap or are cut. On Settings the same choice widens the window at once.
- **Fix:** replace the page condition by the window's state: `presenter.State == OverlappedPresenterState.Restored && AppWindow.Size.Width < minimum.Width`. The new state condition also stops the resize of a minimized window, whose `Size` is not its real size.
- **Fix, corrections:** Test `OverlappedPresenterState.Restored` instead of the page.
- **Conditions:** the person's own language or text-size change is the cause of the resize, so the rule against controls that move by themselves still holds.
  a minimized or maximized window is not resized. On a work area that is narrower than the minimum, the window exceeds it, as it does on Settings now. `UpdateMinimum` also runs when the scale changes, so a move between monitors is the case to look at.

### 41. Fetch metadata shows only an error, not the saved matches, while the provider waits
- **State:** fixed
- **Where:** `app/src/Library/VideoLookup.cs` `Search` 430-486 (the catch at 482-486); `app/src/Library/VideoLookup/Requests.cs` `Translate` 92-95; `app/src/Library/VideoLookup/Identification.cs` 259-263
- **What happens:** The provider is in a remote wait or a backoff. The person opens Fetch metadata for a movie whose title already has saved choices, for example another file of the same movie. The dialog shows the wait and an empty list, so the person cannot choose the match that Library already holds.
- **Fix:** In `Search`, catch both types when saved choices exist and the search is automatic.
- **Conditions:** Fetch pressed by the person still reports the error. With no saved choice the wait is still shown.
  The dialog reads the protection state afterwards, so its button still explains the wait. Fetch pressed by the person still reports the error. With no saved choice the wait is shown as now.

### 42. The two Windows integration switches show Off and do nothing while their state is unknown
- **State:** fixed
- **Where (under `app/src`):**
  - `app\src\Settings\Registration.cs`, `CanChange` L30, `Register` L137-140
  - `app\src\Settings\WindowsIntegration.xaml.cs`, `OnStartup` L47-52, `OnHandlers` L54-59
  - `app\src\Settings\WindowsIntegration.xaml` L33-47, L65, L78 and L101-115
- **What happens:** The person opens Settings for the first time while the engine is disconnected or still loading, or the first read fails. The state is then unknown. The switches show Off and the app rows say "No default app set", which can be false. When the engine is ready, the switches become enabled. A click moves the switch to On, but the handler returns because `IsKnown` is false. Nothing is sent, no error appears, and the text beside the switch still says Off. This stays until the window is closed or brought forward from the tray (see item 15).
- **From the check:** True. `Registration.CanChange` does not test `IsKnown`, while both handlers in `Settings/WindowsIntegration.xaml.cs` return without a word when it is false. It needs a disconnect, a slow load or a failed first read. item 15 repairs most cases, because each visit reads again.
- **Fix:** Do it together with item 15.
  1. `CanChange` becomes `_owner.CanEdit && IsKnown && !IsPending`. The observing read tests only `_owner.CanEdit && !IsPending`.
  2. Show `Strings.NoValue` for the states and app names while they are unknown, as `Overview` does.
  3. When `CanEdit` changes from false to true, the page is visible and the state is unknown, read once.
  4. Remove the two `IsKnown` tests in the handlers.
- **Conditions:** Step 3 acts on the change of `CanEdit` and not on each snapshot, because a read that keeps failing would raise a toast every second. A refused change still puts the switch back.

### 43. One unreadable subtitle file hides every subtitle in its folder
- **State:** fixed
- **Where (under `app/src/Subtitles`):** `Acquisition\Discovery.cs`, `Scan` 446-511
- **What happens:** a folder holds five subtitle files, and another program has the unlabelled one locked. `Identify` throws, and the catch around the whole folder skips all five. Library shows no new subtitle for these movies. For a torrent folder read with its subfolders, this covers every movie of the torrent.
- **Fix:** catch around `Identify` for one file, count the failure, and record the others. For a movie with an unreadable file, keep its existing found records and write no scan marker, so it is read again.
- **Fix, corrections:** Catch around the `Identify` call. Count one failure and remember the movies of `matches` that are in `accepted`. In the recording step, for those movies, skip the `DELETE` and the `subtitle_scans` marker but still insert what was found, and add their keys to `_skippedScans`.
- **Conditions:** `SourceChecks.ps1` requires that an unreadable scan keeps the coverage that was recorded before, and that it counts as unreadable.
  `SourceChecks.ps1` 1551-1556 locks one file and demands that the coverage does not shrink and that `Unreadable` is above zero. Both hold. The text says "Unreadable locations", which also fits a file. Change the sentence in `files.md` that says a folder that cannot be read keeps its records, so that it covers one file too.

### 44. A waiting subtitle is downloaded and saved beside a movie that is gone
- **State:** fixed
- **Where (under `app/src/Subtitles`):** `Acquisition\Acquire.cs`, `Acquire` 216-233 before 237-269
- **What happens:** a search chose three subtitles, and the allowance ended after the first. The person deletes the movie file in Explorer. When the allowance returns, the two others are downloaded, and saved alone in the folder.
- **From the check:** true. The branch for a stored reference (216-233) returns before the check at 237-269, and `Validate` asks only the database. The contract says "so no subtitle is saved beside nothing".
- **Fix:** move the check for the movie file (237-269) before the branch for the stored reference.
- **Fix, corrections:** Move the check, but do not apply the hash condition to a job that holds a reference:
  `var hashing = target.Reference is null && Supplier?.SupportsHash == true && stage == SubtitleStage.Complete;`
  Without this, a job that only has to download would also need `CanHash`, and would wait a minute at a time while the file cannot be hashed.
- **Conditions:** a torrent that is still moving its files keeps the job Pending. The test that waits for a moving file must still pass.
  a torrent that is still moving its files keeps the job Pending.

### 45. "Couldn't write to the download folder" can stay after the subtitle was saved
- **State:** fixed
- **Where (under `app/src/Subtitles`):** `Acquisition.cs` 72-74 and 84; `Acquisition\Acquire.cs` 394-402 and 513-516; `Acquisition\Storage.cs` 199, 238-239, 248; `Acquisition\Work.cs` 70-80
- **What happens:** a save fails and the message bar appears. The person corrects the folder and uses Find again. The subtitle is saved, but the bar stays until the next file change or Retry.
- **From the check:** true, but only after Find. Retry in the message bar runs a reconciliation, which clears `_saveFailed`.
- **Fix:** do not merge the two fields. `RefreshWork` (`Work.cs` 19-80) already reads every active job after each job and each Find. Note there whether any row has the outcome `Unavailable`, and set `_saveFailed = false` when none has. That is one more line in the loop and one after it.
- **Conditions:** a job that waits for a folder is always `Unavailable` (`SaveFailed`), so the bar stays while one waits, and `Storage.cs` 199 still makes those jobs due. `RefreshWork` always runs while `_operation` is held, as every other write of the field does.

### 46. The language filter in Settings does not search by word starts
- **State:** fixed
- **Where (under `app/src/Subtitles`):** `Settings.cs`, `FilterLanguages` 497-517
- **What happens:** "an" shows German, Romanian and Albanian. A name with an accent is not found without the accent.
- **Fix:** `FileName.Matches(FileName.Normalize(name), FileName.SearchWords(_language.Text))`, and keep the language tag as a second match.
- **Fix, corrections:** An empty box gives no words, and `Matches` is then true for each name.
- **Conditions:** an empty box shows all languages.
  the language tag stays as a second match.

### 47. The Close button of the message bar has no tooltip
- **State:** fixed
- **Where (under `app/src`):** `Shell/MainWindow/Chrome.cs`, `RefreshText`, line 646; `Shell/MainWindow.xaml`, lines 838-842.
- **What happens:** the other buttons of the message bar have a tooltip. Close has none, so the person cannot learn what closing the message does to the condition it reports.
- **Fix:** set a tooltip in `RefreshText`, as `ClearFiltersButton` does, with one short new text in every language that says what Close does, for example whether the message returns while the condition lasts.
- **Fix, corrections:** Use it also as the help text, and add it to every language.
- **Conditions:** the text must not repeat "Close".
  do it with or after item 7. Before it the sentence is false.

### 48. The Speed view reads the whole day of history again at every refresh
- **State:** fixed
- **Where (under `app/src`):** `Shell\Inspector.cs`, `ReadHistory`, lines 1031-1060; `Read`, 601-615; `RefreshLoading`, 1629-1634.
- **What happens:** with Speed open, every refresh interval (one second by default) reads and parses the day, which is about 1,440 samples and at most 8,640, and then the last five minutes. The day gains one sample a minute by default. Each read also refreshes every binding of the inspector and the pane when it starts and again when it ends, unless both fall in one frame.
- **From the check:** True. `ReadHistory` sends both requests on each call (`Shell/Inspector.cs` 1040 and 1050), and `IsServed` is false for Speed, so every snapshot starts a read. `AGENTS.md` says that work follows the change. The time was not measured.
- **Fix:** two separate steps:
  1. Keep the last day reply in a field `_day` beside `History`. In `ReadHistory`, read the day when `_day` is null and show it when `History` is null, as now. Then read the five minutes. When no sample of `_day` ends where a recent sample ends, read the day again and join. Set `_day` to null where `History` is cleared.
  2. In `RefreshLoading`, return early when the section is Speed, `History` is not null and `_failure` is null. Leave `IsLoading` as it is.
- **Conditions:** the first view shows the day before the five minutes arrive. Step 2 keeps Retry correct, because a read that follows a failure still refreshes. A young history without a shared end reads the day each time, as now. The kept day can hold a few minutes more than 24 hours.

### 49. The Speed chart goes blank when the engine disconnects
- **State:** fixed
- **Where (under `app/src`):** `Shell\Inspector.cs`, `Disconnect`, line 541 (`History = null`).
- **What happens:** the person looks at the Speed view, perhaps at a past hour. The engine stops. The chart becomes empty and the past view is lost.
- **From the check:** The defect is true. The clear at `Shell/Inspector.cs` 541 is from 7 October 2026 (dca08525), and its commit message does not mention it. The contract text about a chart that stops "when ... the engine is gone" is from December (18ea136b, e0386636), so the newer design expects the samples to stay. Deleting the line alone causes a new fault: without a marker, the live legend shows the newest average as the present speed (`Torrents/SpeedGraph.xaml.cs` 505-515). That breaks "old rates must not appear current".
- **Fix:** delete line 541, and tell the chart that its data is not current:
  1. Add `internal bool IsCurrent` to `SpeedGraph`, with a setter like `Interval` that calls `Stand()` and `Update()`.
  2. `InspectorPane.Refresh` sets it from `Model.IsAvailable` beside `Speed.Interval`.
  3. `Slides` also needs `IsCurrent`, so the live view stands at the newest sample.
  4. The test for `at` in `UpdateMarker` also accepts `!IsCurrent`, so the legend names the time of the value. The comment there already asks for that.
- **Conditions:** another target, another scope and a new engine session still clear the history (`Clear`, `RefreshScope`, `Observe`). A restarted engine is a new session, so the chart is still read again then. The gain is the time until the engine returns.

### 50. Turning automatic update checks off during a check shows an error about the connection
- **State:** fixed
- **Where (under `app/src`):** `Shell\Updates.cs`, `Observe` (71-81) and the cancellation handler of `CheckRelease` (187-195)
- **What happens:** the window opens and the daily check runs, for at most eight seconds. The person turns Check for updates off in that time. An error toast that does not close by itself says "Couldn't check for updates", "Check your connection and try again". The person caused the stop, and the connection works.
- **Fix:** in the handler, report `Cancelled` when the check is automatic and the setting is off. The timeout and a lost route keep `Failed`. Correct the comment at 189-190.
- **Fix, corrections:** Use `Cancelled` when `work.IsCancelling`, or when the check is automatic and the setting is off. Correct the comment at 189-190.
- **Conditions:** a manual check does not depend on the setting.
  a timeout and a lost route stay `Failed`. A manual check ignores the setting. Do it with item 39, because both change `CheckRelease`.

### 51. Saving an unchanged proxy removes its check result for a moment
- **State:** fixed
- **Where (under `app/src`):** `app\src\Settings\Proxy.cs`, `Submit` L217-224
- **What happens:** The person opens Edit proxy server, changes nothing and selects Save. The "working" or "failing" mark beside the proxy disappears. It returns with the next snapshot, one to ten seconds later. The mark suggests a new check, but none runs.
- **From the check:** True. `Proxy.Submit` (`Settings/Proxy.cs:217-224`) clears `_status` after every save, while the comment above it says the check of an unchanged proxy continues.
- **Fix:** After the save, write `if (server != _saved) _status = null;` and then `_saved = server;`. Test after the wait and not before it. A snapshot that arrives during the save may already hold the new proxy and its new result, and that result must then stay.
- **Conditions:** A changed proxy loses its old result at once. The engine also resets its own outcome for a changed route (`engine/src/Engine/Policy.cpp:309`).

### 52. A wrong title can cost more than one request
- **State:** fixed
- **Where (under `app/src/Subtitles`):** `Supplier.cs`, `Search` 260-264
- **What happens:** SubDL answers with another movie's title, and the first page has no SRT file in the wanted language. The loop goes on to the next page, up to the last, and spends requests on a title that is already known to be wrong.
- **From the check:** true. The contract says that a wrong title costs one request. The present test (`SourceChecks.ps1` 1418-1426) covers only a page that has candidates.
- **Fix:** simpler than written: `if (!named || page >= reply.Pages) break;`. `named` is false only for another title, or for a SubDL page without a title, and such a page always reports one page.
- **Conditions:** the answer that is saved stays the same, because later pages of a wrong title were dropped anyway.

### 53. A long video name makes the save fail, although the subtitle's name fits
- **State:** fixed
- **Where (under `app/src/Subtitles`):** `SubtitleFile.cs`, `Temporary` 392-393, used by `Probe` and `Publish`
- **What happens:** the temporary name is the final name plus 37 characters. Windows allows 255 characters in one name. For a subtitle name of 219 characters or more, `Probe` fails and the person reads "Couldn't write to the download folder. Check its permissions." The folder is fine.
- **Fix:** name the temporary file by the GUID alone in the same folder: `Path.Combine(Path.GetDirectoryName(path)!, guid + ".tmp")`.
- **Conditions:** it stays in the destination folder, so the move stays atomic.
  the temporary file stays in the destination folder, so the move stays atomic.

### 54. One bad link in a SubDL answer drops all its subtitles and holds every search
- **State:** fixed
- **Where (under `app/src/Subtitles`):** `Suppliers\SubDL.cs`, `Search` 114-120
- **What happens:** one file in the answer has no address, or an address on another host. The supplier code throws, so the good files are lost, and `Supplier.Candidates` 210-218 puts all SubDL searches on hold.
- **From the check:** true: `SubDL.cs` 114-120 throws in a loop where every other incomplete entry is skipped. The answer is lost, SubDL searches go on hold, and the next search gets the same answer. No such answer has been seen, so this is protection only.
- **Fix:** skip the file, but remember that a link was bad. After the loops, throw `Format` when a bad link was seen and `candidates` is empty. The written fix would save "no subtitles" as a valid answer if SubDL moved all its files to another host, and that saved answer would block later searches.
- **Conditions:** an address on another host is still never used.

### 55. The window does not respond while the administrator prompt for Fix is open
- **State:** fixed
- **Where (under `app/src/Shared`):** `app/src/Shared/Engine/EngineProcess.cs`, `RepairMachine` 194-212; called from `app/src/Settings/Registration.cs` 124.
- **What happens:** The person presses Fix for file handlers of all users. Windows shows its administrator prompt. Until the person answers, the TinyTorrent window does not draw or take input.
- **Fix:** Start the process in `Task.Run` in `RepairMachine`, as `GozlerSetup.Run` does.
- **Conditions:** A declined prompt still leaves the handlers reported.
  a declined prompt still throws `Win32Exception` through the `await`, and the existing `catch` handles it.

### 56. The zoom level and Fit button disappear while the pointer is on them
- **State:** fixed
- **Where (under `app/src`):** `Torrents\PeerMap.xaml.cs` lines 82-84 and 96-104; `Torrents\PeerMap\Navigation.cs`, `ShowNavigation` and
  `HoldNavigation`, lines 69-87
- **What happens:** The person clicks the map, presses Plus, and moves the pointer onto the Fit button. The timer stops,
  as intended. They press Plus again with the pointer still there. `ShowNavigation` calls `HoldNavigation`, which
  starts the three-second timer again. The button then disappears under the pointer.
- **From the check:** True. `HoldNavigation` (`Torrents/PeerMap/Navigation.cs:78-87`) tests the focus but not the pointer, and `ShowNavigation` calls it at each zoom. `docs/contracts/peer-location.md:740-742` says the control does not hide while the pointer is over it. The doubt about the focus state is settled by the WinUI source: no key press changes `FocusState` from Pointer to Keyboard. It needs the Plus or Minus key while the pointer rests on the button, so it is rare.
- **Fix:** No new field is needed. The panel has no background and its label takes no pointer, so only `FitButton` can be under the pointer. Add `&& !FitButton.IsPointerOver` to the conditions in `HoldNavigation`, and let `PointerEntered` and `PointerExited` both call `HoldNavigation`.
- **Conditions:** The button sets `IsPointerOver` before the panel's handler runs, because a control's own handler comes before the bubbling event. Tab still reaches the button. If the panel ever gets a background, the rule needs the panel's own pointer state.

### 57. Turning Advanced mode off closes an open period that has no day selected
- **State:** fixed
- **Where (under `app/src`):** `app\src\Settings\SettingsPage.xaml.cs`, `ShowAdvanced` L545-556; `app\src\Settings\Editor.cs`, `PrepareLeave` L989-995; `app\src\Settings\Schedule.cs`, `Depart` L222-239
- **What happens:** The person opens a period and clears its days to choose others. Before choosing, they turn Advanced mode off. The period closes and its unsaved mode and times are lost. They did not close the period or leave Settings, and periods are not advanced settings. The contract says such input "stays on screen beside its error" until the person closes the period or leaves Settings (`settings.md` L536-539).
- **Fix:** Turning Advanced mode off should finish only the setting fields that it can hide. Split the settings part out of `PrepareLeave` and call only that part from `ShowAdvanced`. Leaving Settings keeps calling both.
- **Fix, corrections:** Move the settings part of `Editor.PrepareLeave` (`Settings/Editor.cs:989-995`) into its own method and call only that from `ShowAdvanced`.
- **Conditions:** Valid text in an advanced field must still save when its row is hidden, and invalid text there must still return to the saved value.
  Leaving Settings still runs both parts. A valid value in an advanced field is still saved before its row hides.

### 58. The week ignores a click, a key or the context menu while a period is saving
- **State:** fixed
- **Where (under `app/src`):** `app\src\Settings\Schedule.cs`, `CanSchedule` L46 and `Reschedule` L179-186; `app\src\Settings\Week.cs`, `OnWeek` L104-116, `OnPointerPressed` L577, `OnContextRequested` L762, `OnKeyDown` L809
- **What happens:** The person moves one period and at once presses another. If the first save has not ended, the press does nothing. Arrow keys and Enter are also dropped. The contract promises the opposite: "Period changes run in the order they are asked for, so a click made during one is never lost" (`settings.md` L543-544).
- **From the check:** True, but rare. `CanSchedule` contains `!IsPending` (`Settings/Schedule.cs:46`), and `docs/contracts/ui/settings.md:543-544` says a click made during a change is never lost. A person must click while a save runs, and a save is normally short. The written fix is incomplete. A save replaces every `SchedulePeriod` object. `Week.OnWeek` (`Settings/Week.cs:104-116`) cancels a drag whose period object is gone, so a drag that begins during a save is lost when that save ends. `Reschedule` then compares `OpenPeriod == period`, which is false for a replaced object.
- **Fix:**
  1. Remove `!IsPending` from `CanSchedule`.
  2. In `OnWeek`, when the number of periods is unchanged, give the drag the period at the same position. Cancel it only when the number changed or the schedule no longer applies. The drag must remember its position, because the old object cannot be found later.
  3. Write `Reschedule` like `Open`: take the index and the count, call `ChangePeriod`, and when the count is still the same, call `Edit(index)` if needed and then `Draft.SetSpan(span)`.
- **Conditions:** A period added or deleted meanwhile must never be taken for the pressed one; the count check protects that. Escape still cancels the drag. Do this only when the schedule is being changed anyway, because the drag code is easy to break and the gain is small.

### 59. A search answered by its second spelling is not marked as rejected
- **State:** fixed
- **Where:** `app/src/Library/VideoLookup/Identification.cs` `Match` 167-188, `Search` 191-207; `app/src/Library/VideoLookup.cs` 465-477
- **What happens:** A punctuated title gets an empty answer, and the second query with separated words returns candidates that do not fit. `Match` marks the first query as rejected. The candidates belong to the second query, which stays unmarked. After the person resets search protection, the next Fetch asks the provider for the first spelling, then reuses the old unfitting candidates of the second and stops again.
- **Fix:** `Search` returns the key of the query that answered, and the three `RejectSearch` calls use it. The recomputed key and its year condition in `VideoLookup.Search` go away.
- **Fix, corrections:** Put the key on the answer: `SearchOne` sets a nullable `RequestKey` on `VideoSearch`, for a saved answer and for a new one, and the three `RejectSearch` calls use it.
- **Conditions:** A local provider has no request key and is not marked.
  A source on this computer has no key and marks nothing.

### 60. A screen reader does not hear the result of a subtitle scan
- **State:** fixed
- **Where (under `app/src`):** `Controls/CheckStatus.xaml.cs`, `Refresh` (11-22); `Controls/CheckStatus.xaml:46-54`; the result comes from `Subtitles/Settings.cs:398-403`
- **What happens:** The person starts a scan. The text changes to "Scanning" and later to the number of subtitles found. A screen reader says neither.
- **Fix:** In `CheckStatus.Refresh`, raise `LiveRegionChanged` for `Message` when the text changed and is not empty, as `FieldHeader` does.
- **Conditions:** `Refresh` also runs when nothing changed, so an unchanged text must stay silent.
  An unchanged or empty text stays silent. The proxy and account dialogs use the same control and will then say "Checking". They pass an empty text afterwards, so their result is not spoken twice.

### 61. A window at the edge between two monitors can come back in the wrong place
- **State:** fixed
- **Where (under `app/src`):** `Shell/MainWindow/Placement.cs`, `RestorePlacement`, lines 155-161.
- **What happens:** the left monitor is at 100% and the primary one, on the right, at 150%. The window was saved at its minimum width against the right edge of the left monitor. At the next start it comes back 1.5 times as large.
- **From the check:** The wrong scale is real, but the claimed result is probably not. WinUI applies the rectangle that Windows suggests when the scale changes (`DesktopWindowImpl.cpp` 909-924). The move onto the 100% monitor therefore shrinks the window again. The likely fault is the right size about 360 pixels too far left, not a window 1.5 times as large.
- **Fix:** the first move only has to put the window on the right monitor. Move it to the work area's top-left corner (`new PointInt32(area.X, area.Y)`), then read the DPI, then `MoveAndResize` as now. This removes the two clamps at 157-158.
- **Fix, corrections:** Move to the work area's top-left corner, read the scale, then `MoveAndResize`.
- **Conditions:** the window is cloaked at this time, so the extra position is not seen.
  the window is cloaked at that time. The first move must use the saved monitor's work area.

### 62. A damaged country download stops the build although an older copy exists
- **State:** fixed
- **Where (under `app/src`):** `app\CountryData.ps1` lines 23-46
- **What happens:** DB-IP, a proxy or a sign-in page answers 200 with something that is not a gzip file, or the archive is
  damaged. The unpacking throws, and the whole build fails. The previous month's file in the cache is not used.
- **Fix:** Put the download and the unpacking in one `try`, with one `catch` that writes the message and continues, and
  one `finally` that removes the archive and the `.part` file. This also removes a partial archive that a failed
  download leaves behind now.
- **Fix, corrections:** One `try` for the download and the unpacking, one `catch` that prints and continues, one `finally` that removes both temporary files.
- **Conditions:** `$source` is set only after the move. The script still throws when no copy exists.
  `$source` is set only after the move. The script still fails when no copy exists.

## Cleanup: simpler code (`cleanup`, items 63 to 88)

### 63. The Pieces map works out the same answer several times for each update
- **State:** fixed
- **Where (under `app/src`):** `Torrents\PiecesMap.xaml.cs`: `Show` 143-172, `Refresh` 599-604, `ShowCount` 606-637, `ShowSelection` 677-693, `ShowDetail` 695-715, end of `Draw` 310.
- **What happens:** one changed update runs `Conclude` up to three times on the UI thread: in `Show`, in the `ShowSelection` that `Show` starts, and in the `ShowSelection` after the drawing. Each run walks all pieces, and all files when a piece is unavailable. The counts of all pieces are also made three times. With a chosen square, `Describe` walks all files up to six times.
- **Fix:** keep the conclusion and the total counts in two fields that `Show` sets when the data or the language changes. `ShowSelection` and `ShowCount` read them. Let `Refresh` call `ShowDetail` once, after it has placed the selection and the pointed square. This removes the repeated walks and makes `Show` the one place that decides the answer.
- **Fix, corrections:** Two fields, the conclusion and the counts, set in the `changed || languageChanged` block of `Show`. `Refresh` calls `ShowDetail` once.
- **Conditions:** the automation value must still change when only the conclusion changes. The texts must follow a language change.
  `Select` and the pointer handlers call `ShowDetail` themselves after the change. `Conclude` depends only on data that `SameMap` compares, so the fields cannot become old. For null data the fields hold the loading conclusion and no counts.

### 64. Four places handle a lost graphics device, and three of them let the pass go on
- **State:** fixed
- **Where (under `app/src`):** `Torrents\MapPainter.cs`: `Run` lines 228-231, `Draw` lines 482-499, `DrawPhases` lines 573-576;
  `Torrents\MapRenderer.cs`, `RebuildStrokes` lines 315-328
- **What happens:** `Run` already catches a lost device, calls `RaiseDeviceLost` and waits for the next request. `Draw`
  and `DrawPhases` catch the same error first and return normally, so `Render` continues on the lost device: it can
  report the map ready, and with stale strokes left it sets a zero delay and draws again at once. `RebuildStrokes`
  catches it, forgets its queues and asks for another drawing, so that the next drawing finds the device lost. The
  worker can therefore repeat failing passes until the control delivers its new device. `Draw` also needs four exits
  that each return the picture.
- **From the check:** True. `Run` (`Torrents/MapPainter.cs:228-231`) already handles a lost device, and the three inner handlers return normally, so the pass goes on. The written fix is right but leaves the renderer in use until the new surface arrives. `MapLand.Restroke`, `MapLand.Filled` and `Paint.Rebuild` dispose the old geometry before they create the new one. When the creation fails, the old, disposed object stays stored, and a later pass on the old surface could draw with it. That error is not a lost device, and it would end the app.
- **Fix:** Keep only the handler in `Run`. Add `_surface = null;` to it, so that the next pass drops the renderer and its geometry through the code that already does so for a new surface (271-278). Give `Draw` the `try`/`finally` that `DrawPhases` has. Remove the device catches in `Draw`, `DrawPhases` and `RebuildStrokes`, and `MapLand.ForgetStaleBorders`.
- **Conditions:** The picture is returned exactly once; `picture` is set to null before `Publish`, which returns it itself when it fails. `MapArcs.ForgetUnstyled` stays. A capture's own drawing now gets the error, which its caller already takes. The new surface still sends a request, so the map draws again.

### 65. The game loop still makes objects at every frame
- **State:** fixed
- **Where (under `app/src`):** `Torrents\MapMotion.cs`: `OnUpdate` lines 397-468, `DrawDots` line 608; `Torrents\MapDots.cs`: `Advance`
  lines 127-168, `Flying` line 62
- **What happens:** While dots move, each frame makes a few small objects and drops them. The owner ruling in `AGENTS.md`
  ("every stage that ... makes an object only to drop it, is fixed") names this case.
- **From the check:** True, and the list was incomplete. `Report` (`Torrents/MapMotion.cs:516`) also makes an object at every frame, because its lambda captures `measured`, whose scope starts before the early return. The total is about five small objects for each frame (counted from the code, not measured), so a person will not notice it alone. The Owner ruling in `AGENTS.md` names this kind of waste, and the fix is short.
- **Fix:**
  1. Move the queued `Sleep` call and the queued `Measured` call each into a small method that takes the values.
  2. In `MapDots.Advance`, remove landed dots with a loop from the last index to the first and `RemoveAt`. It is simpler than moving entries and calling `RemoveRange`, and only a few dots land in a frame.
  3. Loop over `Flying` by index in `DrawDots`.
- **Conditions:** `Sleep` gets the revision that was read at the start of the update. The dots keep their order. `RemoveAll` in `Update` can stay, because it runs only for new rates.

### 66. Outside a snapshot, every single change notice rebuilds the message bar's text and every toast
- **State:** fixed
- **Where (under `app/src`):** `Shell\MainViewModel.cs`: the subscription at 803-807, `RefreshRates` (1453-1463), `RefreshIncoming` (1465-1475), `RefreshLimits` (1477-1499), `OnSettingsSaved` (1392-1407)
- **What happens:** the view model listens to its own `PropertyChanged` and runs `SyncMessages` for each notice. One saved setting raises 34 notices (6, plus 8 and 20 from the two methods it calls), so the window builds the status text and describes every shown toast 34 times in one turn, with the same result. A snapshot already does this once, through `_applyingSnapshot`. The hidden subscription also makes the order hard to follow: raising `AppStatus` runs `SyncStatus` again inside itself, which the comment at 137-138 has to explain.
- **From the check:** True. `OnSettingsSaved` raises 34 notices (6 + 8 + 20), and the subscription at `Shell/MainViewModel.cs` 803-807 runs `SyncMessages` for each. The proposed `TurnCallback` is the weaker fix: it makes the sync late, and the "starts later" toast is announced directly after it should exist.
- **Fix:** keep the synchronous order and reuse the guard that exists. Generalise `_applyingSnapshot` to "notices are being gathered". `Apply` and `OnSettingsSaved` both raise their notices under it and call `SyncMessages()` once at the end.
- **Conditions:** when settings are saved inside a snapshot, the inner call must not end the outer guard or sync twice. The guard must be released in a `finally`. `DismissStatus`, `AnswerMissing` and `SnoozeLocations` still sync at the click.

### 67. State that only the capture review reads runs in the shipped map
- **State:** fixed
- **Where (under `app/src`):** `Torrents\PeerMap.xaml.cs`: `_ready`, `Ready`, `WaitForReady`, and lines 336-337, 436, 440-444, 524;
  `Torrents\MapPainter.cs`: `_ready`, `Ready`, and lines 134-139, 191, 243, 386-393; `Torrents\MapMotion.cs`
  lines 153-154; `Torrents\MapWork.cs`: `_released`, `Released`, `Dispose`; `Torrents\MapModel.cs`,
  `Arrangement.Clear`, lines 517-529; `Torrents\PeerMap.xaml.cs` lines 450 and 535
- **What happens:** A reader must follow two "ready" promises through queueing, preparing, stopping, submitting and
  rendering, and must work out what waits for them. Nothing in the product does. The same is true of the worker's
  release: `Stop` and `Prepare` start a thread-pool task that clears the worker's dictionaries and completes
  `Released`.
- **From the check:** Half of it is worth doing. The release of `MapWork` serves only the captures: it holds no native memory, and after `Stop` nothing refers to it. The other half is not a gain. The two "ready" promises are touched in about ten places, so `#if CAPTURE` around them would make the code harder to read. A polled value would need the same fact.
- **Fix:** Remove `IDisposable`, `Dispose`, `_released` and `Released` from `MapWork`, and `Arrangement.Clear`. Make `Arrangement._world` read-only. Remove both `Task.Run(work.Dispose)` calls in `Torrents/PeerMap.xaml.cs` (450 and 535) with their comparisons. Leave `Ready`, and leave `MapPainter.Released`.
- **Conditions:** `Shell/MainWindow/CapturePeers.cs` 632 and 2022 await `MapWork.Released`. At 632, wait until the map's `_working` is null instead, because that fixture blocks a preparation. At 2022, remove the wait. An error in `Prepare` still ends the app as now.

### 68. The map's worker lives inside the UI model, behind a wrapper
- **State:** fixed
- **Where (under `app/src`):** `Torrents\MapModel.cs` lines 273-839 (`Arrangement`), 890-1003 and 1149-1167; `Torrents\MapWork.cs`, whole
- **What happens:** `MapModel.cs` has 1,168 lines and holds three things: the model that the Inspector updates on the UI
  thread, the grouping that runs on a worker, and the facts that every other map file reads. A reader cannot tell
  which thread a member belongs to without following its callers. `MapWork`, which the contract names as the worker
  that owns grouping, holds only the last scale, view and grouping and one 40-line method. The rule for when to place
  again, merge again or keep the last result is therefore split over two classes: `Arrangement.Changed` and `_merged`
  in one, and `_scale`, `_shown`, `_grouping` and `_presentation` in the other.
- **From the check:** True. `Arrangement` is about 570 of the 1,168 lines in `Torrents/MapModel.cs`, `MapWork` is its only user, and the contract names `MapWork` as the owner of the grouping. One detail is wrong: `Reach` is also used by `Presentation.Marks` (237), and `Observation` by `Group`, so both stay in `MapModel`.
- **Fix:** Move `Arrangement` into `MapWork` with `Contribution`, `Distribute` and the region rules. Store the last view and grouping only in `_merged` and the last scale only in `_regionsFor`; `Prepare` compares with those. Do it in the same change as item 67 and as a move without other edits, so that it can be reviewed.
- **Conditions:** The two merge rules stay different: a new scale, meridian, subject, detail or grouping merges every place, and any other change keeps each landing. A cancelled regroup still forces the next one, so `_subject` stays reset until the groups are whole. `app/tests/DistributionChecks.ps1` finds `Distribute` on `MapModel` and changes; `Reach` stays there. `CaptureComposition.cs:233-250` reads `MapWork.Input`.

### 69. Seventeen commands spell out a completed task that the command class already supplies
- **State:** fixed
- **Where (under `app/src`):** `Shell\MainViewModel.cs` 421-704: `Restart`, `DeleteDatabase`, `UpdateGozler`, `Add`, `CloseWindow`, `AddMagnet`, `ReviewStarted`, `SwitchFilters`, `SwitchToolbar`, `Remove`, `ClearFilters`, `DownloadSubtitles`, `OpenDataFolder`, `ShowTorrents`, `ShowErrors`, `ShowLibrary`, `ShowAbout`; `Shell\MainViewModel\Finding.cs`: `ClearFinding` (178-182), `Jump` (184-190), `RequestSettings` (192-196); `Shell\Notifications.cs` 271-277
- **What happens:** each command is a block of up to eight lines whose last line is `return Task.CompletedTask;`. The three methods return a task although they finish at once, so callers await something that never waits.
- **Fix:** use the `Action` constructor for the seventeen commands and the one in `ShowFollowed`, for example `ShowTorrents = new RelayCommand(() => TorrentsRequested?.Invoke(this, EventArgs.Empty), () => true)`. Make `ClearFinding`, `Jump` and `RequestSettings` return nothing, and `ShowSetting` with them. About 60 lines go away.
- **Conditions:** `ResolvePause` chooses between a method that waits and one that does not, so it keeps its task form. `Shell\MainWindow\Workspace.cs` 65 loses its `await`. `ShowNotificationSettings` and the search-limit toast return the task of `RequestSettings`, so they change with it.
  `ResolvePause` (589-593) chooses between a method that waits and one that does not. When `ShowSetting` returns nothing, its body must become a statement lambda that returns a task. Callers to update: `Inspector.cs` 326 and 330; `MainViewModel.cs` 591, 595, 613, 623, 625, 768; `Finding.cs` 199 and 456; `MainViewModel/Notifications.cs` 468; `Shell/Notifications.cs` 347; `MainWindow/Workspace.cs` 65.

### 70. `CloseWindow` waits for a draft question that cannot be open
- **State:** fixed
- **Where (under `app/src`):** `Shell/MainWindow.cs`, lines 828-832; `Shell/MainWindow/Dialogs.cs`, lines 21 and 45.
- **What happens:** closing is the hardest flow of the window to follow, and this branch describes a state that does not exist.
- **From the check:** The branch at `Shell/MainWindow.cs` 828-832 is dead, because a second `CloseWindow` returns at `BeginClose`. The finding missed that `Capture.cs` 1615, 1632, 1667 and 1680 read `DialogInteraction.IsDraftDecision`. Removing the property breaks the capture build.
- **Fix:** remove only the branch. Keep the property and the parameter `isDraftDecision`.
- **Conditions:** do it with item 6, because both change `CloseWindow`.

### 71. The class that presents toasts also reads the engine's raw message
- **State:** fixed
- **Where (under `app/src`):** `Shell\Notifications.cs`, `Receive` (128-244); `Shared\Engine\PipeClient.cs`, the `Toast` event
- **What happens:** `Receive` is 117 lines that mix three jobs: reading JSON fields by name, deciding between the message bar and a toast by comparing strings ("missing", "stopped", "completed", "error"), and choosing the text. A reader cannot see which fields belong to which kind of message, and an unknown kind is dropped without a trace.
- **From the check:** True that `Notifications.Receive` mixes conditions of the message bar with toasts. The proposed full typed layer is too large. The app reads the engine's JSON in its consumer elsewhere too (`ApplySnapshot` takes a `JsonElement`), so one typed message would be a second way to do the same job.
- **Fix:** move only the condition block (`Shell/Notifications.cs` 138-187) into `MainViewModel`, beside `ObserveStopped`, `ObserveLocation` and `ObserveMissing`. The `_client.Toast` handler (`Shell/MainViewModel.cs` 762) sends a condition there and everything else to `Notifications.Receive`.
- **Conditions:** the pipe message does not change. A resolved condition still gives null to the matching `Observe` method.

### 72. The renderer copies the map's input field by field
- **State:** fixed
- **Where (under `app/src`):** `Torrents\MapPainter.cs`, `Render`, lines 288, 304-320; `Torrents\MapRenderer.cs` lines 62-66, 113
- **What happens:** `MapMotion.Input` is immutable and already carries the model, animation, dot total, arc limit,
  animation permission and High Contrast. `Render` copies six of these into settable members of `MapRenderer`, which
  also has defaults that are never used. A new map choice must be added to the input, to the renderer, to the copy
  and to the list that decides whether to prepare; forgetting the copy fails silently. `first` adds a condition that
  is always covered by `modelChanged`.
- **Fix:** Give `MapRenderer` one method that takes the `Input`, and read the choices from it. Remove the five settable
  properties, `UseModel` and `first`. `Draw` and `DrawLand` can then take the palette from the same input.
- **Fix, corrections:** One method on `MapRenderer` that takes the `MapMotion.Input`.
- **Conditions:** The constructor's model sets the first meridian through the view, so keep that order. A change of
  palette or background still draws without preparing the routes again.
  The scene keeps the colours of the last drawing and not those of the newest input. `DefaultLimit` stays, because the settings use it. The constructor still sets the first meridian from the view.

### 73. Two states and a few options repeat what something else already says
- **State:** fixed
- **Where (under `app/src`):** `Torrents\PeerMap.xaml.cs`: `_version` (lines 25, 323, 416, 434, 521), `Invalidate` (line 330);
  `Torrents\MapDots.cs`, type parameter `TRoute`; `Torrents\MapRenderer.cs`: `Inspect` lines 331 and 344, and
  `HitTest` lines 388-390
- **What happens:**
  - `_version` and `_preparationQueued` both say "a change came since the last capture". `QueuePreparation` sets both.
    The loop in `Prepare` clears the flag just before it captures, so `version != _version` there means exactly that
    the flag is set. `Stop` also raises the number, but the loop has already returned by then because `_work` is null.
  - `Invalidate` only calls `Publish`, so one act has two names.
  - `MapDots` is generic, but the map uses only `MapDots<DestinationKey>`. Only a capture check uses it with `object`.
  - The view is optional in `Inspect` and `HitTest`, and every caller passes it. The fallback to the renderer's own
    view would give the wrong size, because that view includes the picture's margin.
- **Fix:** Keep `_preparationQueued` and remove `_version`. Keep one of `Invalidate` and `Publish`. Make `MapDots` use
  `DestinationKey`. Make the view a required parameter and remove the fallbacks.
- **Fix, corrections:** In `Prepare`, `if (_preparationQueued) continue;` takes the place of the version test.
- **Conditions:** `CapturePeers.cs` lines 381-404 use `MapDots<object>` and need real keys. The capture reads
  `_preparationQueued` by name.
  `Stop` still clears the flag. `CapturePeers.cs` 381-404 uses `MapDots<object>` and needs two real keys, such as `new("NL", null, false)`.

### 74. `AddShortcut` has a `target` that no caller passes
- **State:** fixed
- **Where (under `app/src`):** `Shell/MainWindow.cs`, lines 564-587.
- **What happens:** the reader must work out when `owner` is not `Root`. It never is. `KeyboardAcceleratorPlacementMode` is also set again for every shortcut.
- **Fix:** remove `target` and `owner`, add the accelerator to `Root`, and set `Root.KeyboardAcceleratorPlacementMode` once in the constructor.
- **Conditions:** `Root.KeyboardAcceleratorPlacementMode` must be set before the first shortcut can show a tooltip.

### 75. Three members that nothing uses
- **State:** fixed
- **Where (under `app/src`):** `Shell\Inspector.cs` 283-284, `Restart` and `CanRestart`; `Torrents\Torrent.cs` 260 and 422, `RemainingText` and its change notice.
- **What happens:** the inspector offers a Restart that no view shows, and each change of a torrent's size or progress raises a notice that nothing reads.
- **Fix:** delete the members and the notice.
- **Conditions:** `Torrent.Remaining` stays, because `Eta` reads it (`Torrents/Torrent.cs` 50).

### 76. Unused code
- **State:** fixed
- **Where (under `app/src`):** `Shell\MainViewModel\About.cs` 31, `VersionText`; `Shell\MainViewModel\Finding.cs` 161-176, the result of `Project`
- **What happens:** nothing reads `VersionText`. `Project` returns whether the list changed, and neither caller uses the answer (`Shell\MainViewModel.cs` 1008, `Finding.cs` 69).
- **Fix:** delete `VersionText`. Make `Project` return nothing.
- **Conditions:** `Notifications.Describe` formats the same version text itself and stays.

### 77. Every progress report of background work measures the status bar's numbers again
- **State:** fixed
- **Where (under `app/src`):** `Shell/MainWindow/Work.cs`, `OnWorkObservation`, line 91, and lines 68, 97 and 173; `Shell/MainWindow/Chrome.cs`, `QueueStatus`, lines 138-143, and the comment at 21-24.
- **What happens:** `_reservedDigits` keeps the measured width of each number, so that an update does not measure text again. While a download or a metadata batch runs, each progress report clears it. The keeping then has no effect exactly while the bar updates most.
- **Fix:** clear `_reservedDigits` only in the two places that change a width: `OnTextScaling` and `RefreshText`. `QueueStatus` keeps only `_laidOutStatus = null` and `ObserveStatus()`.
- **Conditions:** `RefreshText` and `OnTextScaling` must clear it before the next layout.
  `OnTextScaling` and `RefreshText` clear it before the next layout.

### 78. The peer menu works out each choice's group from the text of its key
- **State:** fixed
- **Where (under `app/src`):** `Shell\InspectorPane\Peers.cs`, `Choice`, lines 229-246.
- **What happens:** `Choice` compares the translation key with a list of names and prefixes to find the radio group. A new choice with an unexpected key falls into "PeerSpeedCorner" without an error, and then two groups exclude each other's choices.
- **Fix:** give `Choice` a `group` argument and pass it from each caller. Delete the switch.
- **Fix, corrections:** A `group` argument, and the switch goes away.
- **Conditions:** the group names stay as they are, because they join the choices in the menu.
  the group names stay the same.

### 79. The schedule keeps an error path that can never show
- **State:** fixed
- **Where (under `app/src`):** `app\src\Settings\Schedule.cs` L54-61 (`Message`, `PeriodMessage`, `PeriodsMessage`); `app\src\Settings\Scheduler.xaml` L126; `app\src\Settings\Scheduler.cs`, `ShowPeriod` L187
- **What happens:** `PeriodsMessage` is meant to show a duplicate-period error while no period is open. That state cannot occur, so a reader has to follow three message properties and a branch that never runs.
- **Fix:** Remove `PeriodsMessage` and `Message`. `PeriodMessage` returns the duplicate text directly. Remove the `Error` binding from `PeriodsRow`, and let `ShowPeriod` bring `_editor.Feedback` into view.
- **Fix, corrections:** Also remove the `x:Name` of `PeriodsRow` when nothing uses it any more.
- **Conditions:** The duplicate message in the open period stays.
  `HasError` stays, because the capture checks read it. The duplicate message in the open period stays.

### 80. The worker's loop is hard to follow
- **State:** fixed
- **Where (under `app/src/Subtitles`):** `Acquisition\Acquire.cs`, `Pump` 54-150 and `Acquire` 195-388
- **What happens:** in `Pump`, `while (CanAcquire)` ends with `break` on each path but one, so it is not a loop over jobs; it repeats only when a job lost its run. The body is six levels deep. `Acquire` is about 190 lines and holds five separate steps: already present, stored reference, movie file, hash, search and store.
- **Fix:** extract one method that runs the next due job and returns how long to wait. `Pump` keeps waiting, the gate and the failures. In `Acquire`, extract "find the movie file or end the job" and "hold the matches". This is also the place for the correction of item 44.
- **Fix, corrections:** The new method returns `TimeSpan.Zero` in that one case, which gives the same second look. Do the part in `Acquire` together with item 44, not alone.
- **Conditions:** after each job the worker releases `_operation`, so the person's operation can go first.
  the four `catch` blocks and the release of `_operation` stay in `Pump`.

### 81. The plugin boundary passes host internals and states some rules twice
- **State:** fixed
- **Where (under `app/src/Subtitles`):** `ISupplier.cs` 39-43; `Suppliers\OpenSubtitles.cs` 28-41 and 221-225; `Supplier.cs` 20-26
- **What happens:**
  - `Question(SubtitleLookup)` gives a supplier the host's lookup, with `Validate`, `Fresh` and `GivesWay`. The supplier needs only the file name.
  - OpenSubtitles writes the rule for its search text twice: the release name for a movie, the title for an episode. If one copy changes, saved answers are kept under the wrong question.
  - `CreateAll` and `AllLanguages` each list the three suppliers. A fourth supplier added to one only loses its language names.
- **From the check:** the first two points are true. The third is true but not worth a change, and its fix has a trap: `OpenSubtitles` keeps its sign-in sessions in the instance (line 18), so one static list of suppliers would share them between every `Acquisition`.
- **Fix:** give `Question` the `Release` and the file name, so OpenSubtitles and SubSource also stop interpreting the name again. Put the search text of OpenSubtitles (31 and 223) in one private method. Leave `CreateAll` and `AllLanguages`.
- **Conditions:** the text that `Question` returns must stay the same, letter for letter, or every saved answer is asked again.

### 82. `DataDownload.Execute` handles an error that cannot occur
- **State:** fixed
- **Where (under `app/src/Shared`):** `app/src/Shared/DataDownload.cs`, `Execute` 222-239 and `Discard` 282-289.
- **What happens:** The `finally` block holds a second `try`, `catch` and `finally`. The `catch` sets the run to failed and reports a second error when the unfinished file cannot be deleted. `Discard` already ignores that failure on purpose, so the `catch` never runs. A reader must work out that a finished run cannot turn into a failed one here.
- **Fix:** Reduce the block to `if (!run.Installed) await Task.Run(() => Discard(building));` followed by `await run.End();`, and remove the inner `try`, `catch` and `finally`.
- **Conditions:** An unfinished file that another program holds is still left for the next build.
  `run.End()` still runs last.

### 83. Pane sets its header's parts on every measure
- **State:** fixed
- **Where (under `app/src`):** `Controls/Pane.cs`, `MeasureOverride` (319-334), `OnChromeChanged` (238-246), `RefreshChrome` (261-317)
- **What happens:** The margins, alignment and visibility of the header parts depend only on whether `Navigation` and `Actions` are set. They are written in `MeasureOverride`, so they run on each layout pass, and `OnChromeChanged` must call `InvalidateMeasure` to reach them. `RefreshChrome` already sets the rest of the header when these properties change.
- **Fix:** Move the block into `RefreshChrome` and delete the override and the `InvalidateMeasure` call. Write `Dock.Left` and so on: C# allows the short name when a property has the name of its type.
- **Fix, corrections:** Add `_identity`, `_navigation` and `_actions` to the null check in `RefreshChrome`. Keep the comment about the empty presenter. The shorter `Dock` names are optional.
- **Conditions:** The template parts must be found before the first `RefreshChrome`, as they are for the other parts.
  The header parts are right on the first showing and after `Navigation` or `Actions` changes.

### 84. Small leftovers in the Add draft and in App.xaml
- **State:** fixed
- **Where (under `app/src`):** `Torrents/AddDraft.cs:249` with `AddDialog.xaml:443`; `AddDraft.cs:1268`; `App.xaml:955-957`
- **What happens:**
  - `Severity` always returns Error, but the dialog binds to it as if it could change.
  - `Clear` calls `Files.Clear()` after `Sources.Clear()`. `Files` is then `_emptyFiles`, which nothing ever fills, so the call does nothing.
  - The icon of a collapsed pane's toggle writes 16 three times instead of using `TinyTorrentInlineIconSize`. The comment at App.xaml 208-209 says every icon takes its size from a role.
- **From the check:** The first two points are true: `Severity` has one value, and `Files` is `_emptyFiles` once `Sources` is empty. `FileSelection.Clear` has no other caller. The third point is wrong. `docs/contracts/ui.md` says "The filter and inspector strips keep their sixteen-pixel glyph, because their clip is part of the strip's geometry", and `Pane.RefreshChrome` writes the same 16 for the clip. With the token, a later change of the icon role would cut the glyph.
- **Fix:** Write `Severity="Error"` in `AddDialog.xaml` and delete the property. Delete `Files.Clear()` in `AddDraft.Clear` and the method `FileSelection.Clear`. Leave App.xaml 955-957.
- **Conditions:** none

### 85. Single elements repeat what their shared text style already sets
- **State:** fixed
- **Where (under `app/src`):** 44 TextBlocks. In App.xaml: 1191, 1229, 1331, 1348, 1674. In Controls: `CheckStatus.xaml:46`, `FieldHeader.xaml:12`, `FileBrowser.xaml:21` and `109`. Elsewhere: `Settings/ConnectionPage.xaml:192`, `FoldersPage.xaml:92`, `Scheduler.xaml:31, 62, 80, 98, 109`, `SettingsPage.xaml:266, 1398`, `SpeedLimits.xaml:42, 55`, `WindowsIntegration.xaml:33, 101`, `Shared/WorkStatus.xaml:26`, `Shell/InspectorPane.xaml:277`, `Shell/MainWindow.xaml:548, 1142, 1208, 1259, 1277, 1297, 1317, 1335, 1364, 1370, 1387, 1405, 1442, 1460`, `Torrents/PiecesMap.xaml:155, 184, 205, 226, 255, 286`
- **What happens:** These elements use `TinyTorrentBodyTextStyle`, `TinyTorrentGroupTitleTextStyle`, `TinyTorrentIdentityTextStyle`, `TinyTorrentStatusTextStyle` or a style based on them, and then set `TextTrimming`, `TextWrapping` or `VerticalAlignment` to the same value again. A reader cannot tell which attribute is a real exception. The owner ruling in `docs/contracts/ui.md` says shared styles decide the vertical centre, "not individual elements".
- **From the check:** I printed the style and the attributes at all 44 places. Each has at least one attribute that its style already sets. The ruling "shared styles decide it, not individual elements" supports the removal. Two statements in the finding need correction. "Nothing changes on screen" is not true for the new setter: text in `TinyTorrentTitleDetailTextStyle` that is cut today will end in an ellipsis, and `TinyTorrentDescriptionTextStyle` inherits it. That is what the interface wants, but it is a change. `Shell/InspectorPane.xaml:277` keeps its `VerticalAlignment="Top"`, a real exception.
- **Fix:** Add `TextTrimming="CharacterEllipsis"` to `TinyTorrentTitleDetailTextStyle`. Delete the repeated attributes in the list, the setter at 711 and the hand-made trimming on that style's users.
- **Fix, corrections:** Xaml:104`, which the list leaves out. Do it in one edit with no other change in it.
- **Conditions:** Nothing changes on screen. Keep an attribute that differs from the style. `TinyTorrentPageTitleTextStyle` sets no vertical alignment, so an element that adds one there keeps it.
  Keep every attribute whose value differs from the style.

### 86. Map boxes have two types, and the shared one belongs to the renderer
- **State:** fixed
- **Where (under `app/src`):** `Torrents\MapRenderer.cs` lines 434-491 (`DistanceSquared`, `Extent`); `Torrents\MapArcs.cs` lines 256,
  753-772, 844-868; `Torrents\MapMotion.cs` lines 475, 558, 757-760; `Torrents\MapViewport.cs`, `Shows`, lines 177-188
- **What happens:** A box in map coordinates is an `Extent` in the land and the arcs, and a `Rect` in the dots and the
  view. Setting `Route.Arc` turns the arc's bounds from `Rect` to `Extent`, to `Rect` for `GreatCircle.Bounds`, and
  back to `Extent`; `Route.Bounds` then makes a `Rect` again for the dots. The question "does this box show in any of
  the three turns of longitude" is written separately in `MapView.Shows`, `MapArcs.Shows`, and in `TraceOutline` and
  `Filled` of `MapLand`. `MapCanvas`, `MapLand` and `MapArcs` must also import the renderer that composes them, only
  to reach `Extent`.
- **From the check:** True for the two types: the same box goes from `Rect` to `Extent` to `Rect` to `Extent` in the `Arc` setter (`Torrents/MapArcs.cs:845-868`), and then to `Rect` again. The claim that four places repeat one question is too wide. `MapView.Shows`, `MapArcs.Shows` and the loop in `MapLand.TraceOutline` (306-311) ask "does it show in any turn". `MapLand.Filled` counts the turns, and the drawing loops need the turn itself, so they stay.
- **Fix:** Move `Extent` and `DistanceSquared` beside `MapView`. Let `GreatCircle.Bounds`, `MapMotion.Route` and `MapView.Shows` use `Extent`. Give `Extent` one method for "in any turn" and use it in the three places named above. Remove `MapArcs.Route.Bounds` and the conversions.
- **Conditions:** The margins stay 13 DIPs for dots and 30 DIPs for an arc's glow. The polar case of `GreatCircle.Bounds` still covers -180 to 180. `Shell/MainWindow/CapturePeers.cs` 374-380 calls `Shows` and `Bounds` with a `Rect` and changes too.

### 87. A Library column is defined in three separate lists that must agree
- **State:** fixed
- **Where:** `app/src/Library/LibraryTable.xaml.cs`: `Create` 140-245 (sort keys), `Columns` 277-329 (order and visibility), `Define` 331-411 (template, width, alignment)
- **What happens:** To add or change a column, a person edits three places joined by a string ID. The compiler does not notice a missing one; the page then throws "Unknown Library column" when that view opens. Nine sort cases repeat the same three lines with another property.
- **Fix:** One static list of column definitions, each with its ID, template key, width, alignment, shrink rule and an action that sets its sort key. A text sort helper replaces the nine repeated cases. The per-view lists keep only order and visibility and refer to the definitions, not to strings. Both switches and both throws go away.
- **Fix, corrections:** Make each definition a named static member, so that a view's list refers to it and the compiler finds a missing one.
- **Conditions:** The saved column IDs stay the same, because saved layouts use them.
  The IDs do not change, because saved layouts and the default sort use them. A rating column's sort key still comes from `RatingSource`. The artist column keeps its comparer, and the resolution column keeps its product. The first column of each view cannot be hidden.

### 88. The information card is built by one constructor of about 540 lines that holds two different pages
- **State:** fixed
- **Where:** `app/src/Library/Details.cs` 27-566
- **What happens:** `showsFile` selects between the File page and the Info page, which share only a few field helpers. The Info page then branches again for audio and video. State that belongs to one page (`shownOrigins`, `shownEpisodes`, `previousCast`, the cast layout) lives in local variables captured by a list of `_refresh` closures, and the order in which closures are added matters: the check at 309 for a visible right column depends on fields that are added after the closure. A reader must hold the whole constructor to change one field.
- **Fix:** One class for the File page and one for the Info page, each with its controls as fields and one `Refresh` method in place of the closure list. The value, link and field helpers move to one shared static owner. The cast layout stays with the Info page. This removes `showsFile`, the closure list and the null checks in `MeasureOverride`.
- **Fix, corrections:** One class for each page, controls as fields, one `Refresh` for each.
- **Conditions:** A refresh keeps the controls, so a text selection survives, as `presentation.md` asks. Commands still stop when the selection changes.
  A refresh changes the existing controls and does not make new ones, so a text selection survives. The viewport's `SizeChanged` handler is still removed on disposal. The measuring stays with the video Info page. The test for a visible right column runs after its fields are refreshed.

## Tests and documents (`tests`, items 89 to 110)

### 89. A performance review without -Replay takes the real mouse, keyboard and foreground
- **State:** fixed
- **Where:** app/tests/Capture.ps1, lines 33-39 (no refusal); app/src/Shell/MainWindow/CapturePerformance.cs, lines 53-54, 412, 506; app/tests/Performance.ps1, the non-replay branches.
- **What happens:** `Capture.ps1 -Review performance-map -Configuration Release` (with or without `-InputOnly`) sends global input to the owner's desktop for the whole journey.
- **From the check:** True. `Performance.md` says "Do not run it on the owner's desktop", and nothing refuses it. A forgotten `-Replay` takes the owner's mouse and foreground. `Capture.ps1` already has the right pattern: `traffic` refuses to run without `-Transfer`.
- **Fix:** Add a switch `-DesktopInput`. A performance review without `-Replay` and without `-DesktopInput` throws and names both. Say so in `Performance.md`. Do not remove the native path now, because `Performance.md` keeps it on purpose.
- **Conditions:** `-Replay`, `-Hold` and `-Analyze` behave as today.

### 90. The interface contract describes a message bar layout that the app no longer has
- **State:** fixed
- **Where (under `app/src`):** `docs/contracts/ui.md:247-248`; `Controls/MessageBarPanel.cs`; `App.xaml:394-596`
- **What happens:** The contract says "The InfoBar keeps WinUI's own layout, which places its severity icon beside the title". The app's InfoBar template uses `MessageBarPanel`, which centres a 32-pixel icon on the title and the message together. A reader who follows the contract would put the old layout back.
- **Fix:** Delete the sentence. The ruling before it then covers the message bar too.
- **Conditions:** The sentence stands in the paragraph of an owner ruling, so the owner should see its removal.
  The sentence stands inside an owner ruling's paragraph. It is an exception, and its removal leaves the ruling whole.

### 91. The contract describes a second start of TinyTorrent differently from the code
- **State:** fixed
- **Where (under `app/src`):** `docs\contracts\ui\workspace.md` 142-145; `App.cs` 114-137 and `ShowOtherWindow` (264-288)
- **What happens:** the contract says that a native Windows error dialog explains a failed forward. The code shows no dialog. It brings the window that is already open to the front, and that window shows why the engine is unavailable.
- **Fix:** the code looks right, because the open window gives the reason and the Restart button, and a dialog would add a step. Change the contract to say so.
- **Fix, corrections:** Change `docs/contracts/ui/workspace.md` 142-145 to say so.
- **Conditions:** none. The commit settles which side is right, so no decision is needed.

### 92. The installer contract leaves out the video information choice
- **State:** fixed
- **Where (under `app/src`):** `docs\contracts\architecture.md`, "Installation and updates" (the paragraphs on the custom type, about 874-890); `installer\Setup.iss` 144-150, 295, 599; `Shell\SetupChoices.cs`, the `Video` case
- **What happens:** the contract says that the Behavior group holds "the two settings, automatic subtitle downloads and media discovery". Setup shows three. The third is "Download video information automatically", which Setup writes to the choices file and the app applies.
- **Fix:** add the third setting to the contract, with the reason it starts off, which now stands only in a comment in `Setup.iss`, and add it to the list of settings that Setup reads from the Library database.
- **Conditions:** none

### 93. The provider contract describes a use of saved choices that the code no longer has
- **State:** fixed
- **Where:** `docs/contracts/library/providers.md` 265-289; `app/src/Library/VideoLookup/Identification.cs` `Match` 150-189
- **What happens:** The contract says automatic identification first reads the saved choices of a title, describes a single one of the right year without a search, and uses one saved choice when the search keeps none. The code never reads saved choices in `Match`; only the Fetch metadata dialog does. The contract also says "An automatic search runs once a session" and that the dialog "always searches again". Search answers are now saved across sessions, and the dialog's first search uses a saved answer.
- **Fix:** The code looks right. Rewrite the section: a saved complete search answers before a request, and saved choices serve only the dialog.
- **Fix, corrections:** A saved complete search answers before a request, and saved choices serve only the Fetch metadata dialog.
- **Conditions:** None in code.
  None in code.

### 94. The settings contract and one comment describe things the code does not do
- **State:** fixed
- **Where (under `app/src`):**
  - `docs\contracts\ui\settings.md` L534 and L590 say that a period's mode is a ComboBox. `PeriodEditor.xaml` L21-39 uses two radio buttons. The code looks right: two choices, both visible.
  - `docs\contracts\ui\settings.md` L274 says that a failed change of the limits choice "appears beside it". `ChooseLimits` reports it only as a notification (`Shell\MainViewModel\Limits.cs` L322-326). The code looks right, because failed saves of other settings are notifications too.
  - `SettingsPage.xaml` L207-208 sends the reader to "Settings in docs/contracts/ui.md" for the owner ruling on the gear marks. The ruling is in `docs/contracts/ui/settings.md`.
- **What happens:** A later agent that follows the contract would replace the radio buttons or add a second error display.
- **Fix:** Correct the two contract passages and the comment's path.
- **Fix, corrections:** The code is right and the text changes.
- **Conditions:** none

### 95. The contract promises zoom commands that the map menu does not have
- **State:** fixed
- **Where (under `app/src`):** `docs\contracts\peer-location.md` lines 748-749; `Shell\InspectorPane\Peers.cs`, `PeerMenu`, lines 102-247
- **What happens:** The contract says "The menu exposes Zoom in, Zoom out and Fit, including shortcut text." The menu has
  layout, map detail, Get city data, Maximum arcs, Place grouping, Animation, Total dots and Speed position. Right-click
  gives no way to zoom or fit.
- **Fix:** The code and the other contract look right, because the wheel, the keys and the Fit button cover the task.
  Remove the sentence.
- **Fix, corrections:** Remove the sentence at `docs/contracts/peer-location.md:748-749`.
- **Conditions:** The shortcuts stay in the map's accessible help, which names them now.
  The map's accessible help still names the keys.

### 96. The contract counts half of the map's full-size bitmaps
- **State:** fixed
- **Where (under `app/src`):** `docs\contracts\peer-location.md` lines 606-609; `Torrents\MapPicture.cs` lines 29-30
- **What happens:** The contract says "There are at most three full-size targets". There are at most three pictures: the
  one shown, the latest completed one and the one being drawn. Each picture has two full-size targets, one for the
  land and one for the arcs, so there are up to six. A person who works out the map's graphics memory from the
  contract gets half of it.
- **Fix:** Write "at most three pictures, each with two full-size targets".
- **Fix, corrections:** "at most three pictures, each with two full-size targets".
- **Conditions:** none

### 97. A comment says that every database call passes one method, and it does not
- **State:** fixed
- **Where (under `app/src/Subtitles`):** `Acquisition.cs` 711-712
- **What happens:** the comment on `Run` says "Every database call passes here, so a SQLite failure is recorded once". `policy.Read`, `Record`, `Succeed` and `Fail` use the database directly (`Acquire.cs` 489-508, `Lookup.cs` 64-66 and 118-120, `Supplier.cs` 133-134, 162, 219, 271). In Check and Choose, such a failure is shown in the dialog but does not set `_databaseFailure`.
- **Fix:** correct the comment: only Acquisition's own statements pass here. The worker already records the others (`Acquire.cs` 125-128).
- **Fix, corrections:** "Every statement of Acquisition itself passes here".
- **Conditions:** none

### 98. The contract says that Check records a backoff, and the code does not
- **State:** fixed
- **Where (under `app/src/Subtitles`):** `docs/contracts/subtitles.md` 129-131; `Supplier.cs`, `Check` 119-135
- **What happens:** the contract says that the host records "a backoff when the supplier cannot read an answer, for a search as for Check and Download". `Candidates` and `Download` call `Backoff`. `Check` does not.
- **Fix:** the code looks right. The person starts each check, and a check passes a backoff anyway, so a recorded one would protect nothing. Remove Check from that sentence of the contract.
- **Fix, corrections:** The sentence becomes "a backoff when the supplier cannot read an answer, for a search and for a download".
- **Conditions:** none

### 99. Two licence links on Credits name versions that the product no longer uses
- **State:** fixed
- **Where (under `app/src`):** `Shell/CreditsPage.xaml.cs`, lines 28 and 37.
- **What happens:** the links open the licence of libtorrent commit `627695bf` and of WinUI 2.3.6. The product is built with other versions.
- **Fix:** link libtorrent's licence on the fork's branch `Synapse/TinyTorrent`, and WinUI's package page without a version, as the other entries do. An update of a dependency then needs no change here.
- **Fix, corrections:** The fork's checkout has a `LICENSE` file at its root.
- **Conditions:** the addresses must exist. They were not opened in this review.
  open both new addresses once before the change is committed. I did not open them.

### 100. The `shell` review records command results and never checks them
- **State:** fixed
- **Where:** `Capture.cs`, `CaptureShell`, 1066-1075 (Pause enabled with no selection), 1152-1165 (Settings and About open, Torrent menu disabled), 1167-1169 (Back), 1179-1189 (filter pane closes and keeps the Paused filter), 1190-1194 (search matches).
- **What happens:** if Pause stays enabled with nothing selected, Back stays on About, closing the pane clears the filter, or search finds nothing, the review passes. The wrong value sits in `review.json` among hundreds of others.
- **Fix:** throw on each of these expectations, as the pause/resume loop just above them does.
- **Fix, corrections:** One `throw` for each expectation. In the same file, move the comment at `Capture.cs` 635-638 from `CommandErrorToast` to `CaptureNotifications`, which it describes.
- **Conditions:** the outcomes stay in the report.
  Whether each expectation holds today is known only from a `shell` run. Join it to the next one the owner asks for.

### 101. The peers review passes when clearing the chosen place leaves the table filtered
- **State:** fixed
- **Where:** app/src/Shell/MainWindow/CapturePeers.cs, lines 1786-1795.
- **What happens:** after `inspector.Places = null`, the journey throws only if the map keeps its chosen destination. `tableCleared` is written to the report and nothing reads it. A table that keeps only the Japan rows passes.
- **Fix:** throw when the table's ItemsSource is not `inspector.Peers` (after `await inspector.PeersReady` and `CaptureLayout`). Drop the outcome record.
- **Fix, corrections:** Wait for `inspector.PeersReady` and the layout, then throw when `table.ItemsSource` is not `inspector.Peers`.
- **Conditions:** none beyond the current journey.
  none beyond the journey.

### 102. `dialog-layout` passes when a dialog accepts invalid input and closes
- **State:** fixed
- **Where:** `CaptureDialogLayout.cs`, `CaptureStates`, 400-414; the invalid states at 232-239 (speed limit "fast"), 250-259 (proxy port 99999), 278 and 286 (incomplete account).
- **What happens:** these states press the primary button and expect the dialog to stay open with an error. If it closes, `CaptureUi` saves a picture of the window without the dialog, later states change a discarded draft, and the run passes.
- **From the check:** True for the speed limit and the proxy. It is not true for the two account states: their `Save` throws ("The capture saves no account"), so an accepted incomplete account keeps the dialog open with a save error, and the proposed check passes.
- **Fix:** In `CaptureStates`, throw when `closed.IsCompleted` after the state's `CaptureUi`, not before it. A submit ends later than the click, and `CaptureUi` waits half a second. For the accounts, let the `Save` function record that it ran, and throw after the state when it did.
- **Conditions:** Every current state leaves its dialog open.

### 103. A restore step in `finally` can replace the journey's real failure
- **State:** fixed
- **Where:** `CaptureEdits.cs`, `CaptureEdits`, 602-657 and `CaptureSelections`, 790-795; `CaptureLibrary.cs`, 467-485 (and 362-368); `Capture.cs`, `CaptureFooter` 2051-2059, `CaptureResumeToast` 1922-1929, `CaptureSchedule` 1576-1586.
- **What happens:** a step fails, `finally` then restores the old values through the same product paths that may be the broken ones, and the restore throws. C# drops the first exception. `review.json` then says, for example, "The edit review did not restore its fixture settings and schedule", or "Sequence contains no elements" from the priority menu opened on an empty selection (`CaptureLibrary.cs` 446-469), and the real cause is lost.
- **From the check:** The masking is true: an exception thrown from `finally` replaces the first one, and `CaptureReview` records only what arrives. The finding wants too much changed. Only two blocks throw on purpose from `finally`, and those are the ones that hide a cause.
- **Fix:** In `CaptureEdits.cs` (602-657) and in the bulk priority step of `CaptureLibrary.cs` (467-485), move the restore and its check behind the `try`, into the normal flow. Keep in `finally` only the hiding of the dialog and the wait for its departure. Leave the other restores.
- **Conditions:** `docs/agents/testing.md` says that the library review restores the original priorities. It still does.

### 104. ImdbChecks' "cancellation changed the installed database" assertion cannot fail
- **State:** fixed
- **Where:** app/tests/ImdbChecks.ps1, lines 128-134.
- **What happens:** the check calls `Build` with the temporary path `imdb-2.db.tmp` and then compares the hash of `imdb-2.db`, a file it created itself by `File.Move`. `Dataset.Build` writes only to the path it is given; installing is done by the caller through `Dataset.Replace`, which the check never runs. A product that installed a half-built database after a cancel would pass.
- **From the check:** True. `Dataset.Build` writes only to the path it gets, `imdb-2.db.tmp`. The hash is of `imdb-2.db`, which the check moved there itself.
- **Fix:** Delete the two hash lines and keep the check that Build stops. Do not drive the product's download path: it needs the network layer replaced, for a rule that reading settles. Remove "preserving the installed copy byte for byte" from `docs/contracts/imdb-datasets.md`, in the sentence about `ImdbChecks.ps1`, because the check never proved it.
- **Conditions:** The cancellation check stays.

### 105. The Library file review's "old Pieces map still takes input" check can never fail
- **State:** fixed
- **Where:** `app/src/Shell/MainWindow/CaptureLibraryFiles.cs`, `CaptureLibraryFiles` local `Switch`, lines 299-333 (`previousCount`, `staleFrames`, the `stale` condition), comment at 296.
- **What happens:** `stale` needs `shown.Count != previousCount`. Both torrents of this fixture have one piece, so the count never differs. The method's own comment says so ("Both torrents have one piece, so a separate step changes the count"). The `InvalidOperationException` "The retained Pieces map still accepts input for another torrent" is unreachable. A reader of the journey believes the torrent switch guards this, and it does not.
- **Fix:** delete `previousCount`, `staleFrames`, the `stale` block with its comment, and the `rendered` parameter of `Sample`. `Switch` then only waits for the new map and records its samples.
- **Conditions:** the `ready` condition and `CapturePieceCountChange` stay.
  `ready` and the samples stay.

### 106. Capture.ps1 waits for ever when artifacts\compilation does not exist
- **State:** fixed
- **Where:** app/tests/Capture.ps1, lines 74-82 (also `Get-Item -LiteralPath $outputs`, line 93). The correct version of the same wait: lib/Output.ps1, `Enter-Build`, lines 8-21.
- **What happens:** take a capture build made without Build.ps1 (the script's own error at line 71 says "Build the app with /p:EnableCapture=true first", and ci.yml builds that way) in a checkout where Build.ps1 never ran. `[IO.File]::Open` throws DirectoryNotFoundException. That is an IOException, so the loop prints "Waiting for another capture review to finish..." every 10 s with no end. Any other IOException does the same.
- **From the check:** True, but no user of the product meets it. It needs a capture build made without `Build.ps1`, in a checkout where `Build.ps1` never ran. `ci.yml` builds that way but does not run `Capture.ps1`. The group is tests, not small.
- **Fix:** No shared function. In `Capture.ps1`, create `artifacts/compilation` before the loop, and rethrow when `HResult` is not `0x80070020`, as `Enter-Build` in `lib/Output.ps1` does.
- **Conditions:** Reviews still take turns, and the `trap` still releases the lock.

### 107. `testing.md` describes the Library file review's fixture as two files
- **State:** fixed
- **Where:** `docs/agents/testing.md` 553-554.
- **What happens:** the text says "its disposable two-file fixture". The fixture has two torrents and five files.
- **Fix:** say "two-torrent fixture".
- **Conditions:** none

### 108. SourceChecks.ps1 is one 1,888-line script for many features
- **State:** fixed
- **Where:** app/tests/SourceChecks.ps1 (one `try` from line 79 to 1871, one PASS line at 1870); docs/agents/testing.md lines 557-559.
- **What happens:** library search, video matching, lookup limits, subtitle jobs and outputs, inventory, language detection, moves and settings share one database and one set of variables. The first failure hides every later case. No part can be run alone, although testing.md asks to run only what a change touched. testing.md still calls it a focused source-membership check.
- **From the check:** Splitting 1,888 lines of one ordered script over a shared database is a large change that no person notices, and each case can depend on the rows before it. Two small points are true: `testing.md:557-559` calls the script a focused source-membership check, and the parameter `'$movie'` at line 847 has no use in its SQL.
- **Fix:** Correct the sentence: the script checks Library sources, matching, subtitles and settings in one run. Remove the parameter. Do not split.
- **Conditions:** none

### 109. A search review failure names the wrong settings page
- **State:** fixed
- **Where:** CaptureSearch.cs, line 254.
- **What happens:** the message says "the same Transfers setting", but `LimitsState` checks the category tagged "Limits" (line 183).
- **Fix:** say "Limits".
- **Fix, corrections:** Do it with another edit of the file.
- **Conditions:** none

### 110. LibraryTiming.ps1 runs the whole of SourceChecks before it times anything
- **State:** fixed
- **Where:** app/tests/LibraryTiming.ps1, line 8.
- **What happens:** it dot-sources SourceChecks.ps1 to get `New-Value`, `Invoke-Value`, `$directory`, `$imdb`, `$query`. Each timing run pays for every source check, and any unrelated failing check stops the timing. No document or workflow mentions LibraryTiming.ps1 (searched .md, .ps1, .yml).
- **From the check:** True that it runs every source check first, and that no document or workflow names it. It was still updated on 12 November for revision 10, so somebody used it then. `testing.md` says that the Library validation programme is cancelled.
- **Fix:** Delete the file, or leave it. New shared helpers for an unused script are not worth writing.
- **Conditions:** `SourceChecks.ps1` does not depend on it.

## Uncertain

A finding without an item:
- K4: a check in the `peers` capture skips without a word when two United States destinations do not share a place at that view. The next `peers` run settles it: look for the outcome "two destinations share one place". When it is there, replace the `if` with a `throw`. When it is missing, set the view so that two show, and then add the `throw`.

Open details of items. The fix is right either way unless the line says otherwise:
- item 18: whether the year that SubSource and SubDL report for a later season is the show's first year. One saved answer for an episode of a later season settles it. Until then those two suppliers stay as they are.
- item 20: whether OMDb answers a used-up allowance with 401, 200 or both. One saved reply settles it. The fix handles both.
- item 14: the field `external_ids.imdb_id` comes from TMDB's public documentation. One saved series reply settles it. The fix depends on it.
- item 21: what Windows returns when a DNS server answers the IPv6 question with an error. One lookup through such a VPN settles it.
- item 6: whether Windows gives the window the foreground after Exit in the tray menu. Open Move with input, minimize, choose Exit in the tray.
- item 40: whether the title bar really overlaps. Look at the minimum width with the longest language.
- item 61: the exact wrong result. Start on two monitors with 100% and 150%.
- item 99: whether the two new addresses open. Open them once before the commit.
- item 35: whether an open priority menu closes when the inspector changes its torrent.
- item 10: how long a sleeping disk or an offline share holds the dialog.
- item 4: whether the text box changes `\n` to `\r` when text is set. Turn on Exclude with the default patterns, open Transfers, leave Settings and read `settings.json`.
- item 58: how long a save lasts, and so how often input is lost.
- item 56: whether the button gets its pointer exit after the panel collapsed under it. Click Fit, move away, zoom again, and see that the button hides after three seconds.
- item 64: that a disposed geometry would end the app was read, not seen. The added line removes the case.
- item 65: how many of the objects .NET already removes by itself. An allocation trace of the moving dots settles it.
- item 48, item 63 and item 1 (the transactions): the time they cost was not measured.
- item 100: whether each expectation holds today. The next `shell` run shows it.
- Whether the window answers the engine after an engine restart while it is minimized. `ShowWhenReady` waits for a rendered frame before it sends `ready`, and whether WinUI renders frames for a minimized window is not known. Restart the engine under a minimized window and read `engine.log`.
- When Win2D raises `GameLoopStopped`. The map frees its pictures only after it. Win2D's source is not in the repository, and nothing points to a fault.

## Dropped

The letter and number are the reader's own label; other lines of this list use it only for these.
- A6 and G7: the window stops while Windows checks a signed installer. The installer is not signed, so nobody meets it.
- A7: one torrent in two "Files not moved" messages. Both messages are true, and the fix would move a toast that the person may be using.
- A9: six repeated lines that prepare a download folder. No fault in either copy.
- B4: the question about unfinished work is late after an engine crash during an open picker. Very rare, and the question comes back by itself.
- B13: two redundant lines around the search text. No fault, and only a run can prove the change safe.
- B14: a 185-line method that builds the Library filters. The move has a real risk and no benefit for the person.
- C9: five repeated lines that load old layouts. That code does not grow.
- E9: Remove deletes .torrent files without a row in the dialog. It follows the person's saved choice, and the fix would keep files that the choice says to delete.
- E12: four repeated lines in three controls. A helper saves little.
- H10: capture sample data inside `Store.cs`. The move removes nothing.
- I17: split `Discovery.cs`. The new class would need about 18 members passed in, and it puts the lock and closing order at risk.
- I18: put the scan on `CancellableWork`. The fix moves the special case and does not remove it.
- J5, J6, K8, K9 and K10: move or share diagnostic capture and test code. No fault is shown, and only long capture runs could check the result. One part stays, in item 100.
