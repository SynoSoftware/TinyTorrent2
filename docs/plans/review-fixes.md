# Review fixes

The review of the whole repository at commit 28c62b1d, 30 December 2026: `app`, `engine`, the installer, the build and check scripts, and the documents. `lib/TableView` and the libtorrent fork are reviewed in their own repositories; both pins are at the latest version. The findings come from reading the source. Nothing was built or run.

Fifteen readers read the code, and two more compared what they found for things that are implemented twice. That gave, with what the challengers added, 174 findings. Seven other reviewers then challenged every finding of the readers and every proposed fix. The three serious items were checked once more in the code. Six findings come from the challengers themselves (151, 265, 256, 257, 222 and 189), so nobody else has challenged those. The result is 157 items: 4 findings became part of another item, 12 were dropped, and 1 is uncertain.

How to use this list:
- Read the code again before you fix an item, because line numbers move.
- Items stand in each group in order of their benefit to the product.
- "From the check" gives the challenger's reasons and corrections. Where it speaks of "the reader" or "the reader's fix", it means a first proposal that this list has replaced.
- When an item is done, set its state to fixed. The file stays when all items are closed, because the section "Refused" keeps a later review from proposing the same things again.
- Items 1 to 110 belong to the review of `app` of 30 December 2026. All are fixed. Their text is in this file at commit 28c62b1d.

## The second opinion

Another session then attacked the whole list, and this session checked its main objections in the code. The result: 107 items stay, 37 are postponed (only when somebody changes that code anyway, or when their test is done), and 13 are dropped. Each such item says so in its state. Where an item says "Second opinion, this replaces the fix below", follow the second opinion.

## Where it stands

On 30 December 2026, 102 items are fixed, 14 are dropped, 37 are postponed in [review-later.md](review-later.md), and items 245, 248, 268, 269 and 270 were fixed on 31 December 2026. That day the owner also refused item 122 and answered item 260. Other reviewers challenged every fix. Those fixes are committed.

On 31 December 2026 a second review read only the engine's Exit code. It gave items 271 to 278, all fixed on the same day. One reader found 11 points, another reviewer challenged each of them in the code and in 261 logged Exits and added 3, and the reader checked the reviewer's claims again. The result is 8 items, 2 uncertain points and 4 refusals; the third uncertain point and the fifth refusal came out of the challenge. Another reviewer then looked for regressions in the fixes and found one, a window that was closed just before Exit, which is corrected.

None of the listed faults comes from the fixes of items 1 to 110. Nobody has used the app with those fixes yet.

The items that nobody is sure about, 37 of them, are in [review-later.md](review-later.md): the postponed ones, and one that needs an owner ruling. The owner asked for every other open item to be fixed.

## Decisions for the owner

| | Question | Recommended answer | Owner's answer | Item |
|---|---|---|---|---|
| A | May the Add dialog's warning "other torrents also use these files" move to its own line above the error bar? It is hidden in a narrow window now. | Yes. The sketch is in the item. | Decided as recommended. The owner asked for every real problem to be fixed. | item 125 |
| B | Fluent 2 names a gap by its size (`Size80`). Keep our names that say what the gap is (`ButtonSpacing`)? | Yes, as an exception to the token rule. `Size80` says no more than 8, and the owner's pharmacy app uses the same names. | No. On 31 December 2026 the owner asked for the tokens that the Fluent standard defines, defined once for the whole app. | item 194 |
| C | With a proxy or adapter set, may Setup download a missing Microsoft runtime directly? | No. The owner's route ruling forbids a bypass. The person installs the runtime by hand, in the rare release that needs a newer one. | No, already given by the ruling "Network route" | item 135 |
| G | When several torrents are selected, may the details pane stay on General and say how many are selected? Today the third selected torrent moves it to Peers, and a contract sentence asks for that. | Yes. The person did not choose another section, and the second selected torrent does not move it either. | Decided as recommended, as for A. | item 146 |
| H | A window that does not answer Exit for 5 seconds: may the engine end it then, instead of after 9 seconds? Input that was not saved in that window is lost in both cases, unless the window recovers in those 4 seconds. | Yes. The owner said on 31 December 2026 that a delay is worse than losing some data. | Decided as recommended. | item 271 |

If an answer differs:
- H, no: item 271 is dropped.
- A, no: item 125 opens the left side of the dialog by itself, which moves the file list while the person reads it.
- B, no: item 194 uses `Size20` to `Size320`, changes two contracts, and needs a commit in TableView and a new pin. Done on 31 December 2026 for every spacing number, except the maps' own drawing measures. Item 193 does the same for the icon sizes and is still postponed.
- C, yes: item 135 is dropped, and the route ruling in `docs/contracts/architecture.md` gets this exception.

Settled in the reviews, and not open:
- item 29: a click on a partly ticked folder ticks the whole folder. The product's rule for a mixed choice in a menu already says so, and Select all does it.
- item 93: automatic identification does not use a saved choice without a search. Commit 2f41baf1 made that change on purpose.
- item 89: the native measuring path stays, behind a switch, because `Performance.md` keeps it on purpose.

## Items to do together

- item 112 before item 113, item 154 and item 158: they build on its function. item 121 before item 195.
- item 117, item 129 and item 204: `Registration.cpp`.
- item 133 before or with item 135: Setup's message is hidden otherwise.
- item 116 with item 174: how the uninstaller stops the engine.
- item 118 with item 151: one pattern for the year.
- item 115 with item 211: the torrents of the selected Library file.
- item 127 with item 150 and item 229: what draws the map again.
- item 143 with item 189: the title and the text of a failed move. Item 144 goes with them.
- item 186 with item 188 and item 189: the engine's text files.
- item 185, item 193, item 194 and item 222: the design tokens. item 224 also changes `App.xaml`.
- item 234 with item 252: both change the time limit of a capture run.
- item 190 with item 265: the Chinese texts about the proxy.

## Serious (`serious`, items 111 to 113)

### 111. The engine ends by itself when a Windows error text with a letter such as "ú" reaches a popup, for example when the watched folder is missing
- **State:** fixed, challenged and tried in a run
- **Second opinion:** An error text of Windows with a letter such as "ú" ends the engine. The fix is safe.
  - `Store.cpp` keeps `error.what()`, `Watching.cpp` puts it in the notice, the last branch of `Toasts::Message` calls `Wide(toast.detail)`, and `Wide` throws. Nothing catches it before `Main.cpp`. This is the one item that I also call serious.
- **Where:** `engine/src/Store.cpp` 71-81 (the text is taken); `engine/src/Engine/Watching.cpp` 45 and 63-68 (it goes into a notice); `engine/src/Desktop/Toasts.cpp` 470 (`Wide` throws); `engine/src/Desktop/Application.cpp` 696 (nothing catches it); `engine/src/Main.cpp` 146-163 (`Describe`, the only place that knows the problem)
- **What happens:**
  1. Watching is on for `D:\Música`, or for a folder under `C:\Users\José`. The window is closed. The folder is renamed or its USB drive is removed.
  2. Within 5 seconds the scan fails. The text of the C++ library's error holds the path in the ANSI code page of Windows, not in UTF-8.
  3. `Store` copies the text into the outcome, and `WatchFolder` puts it into an "Add failed" notice. Problem notices are on by default.
  4. With the window closed, the engine draws the popup itself. `Wide(toast.detail)` throws "Invalid UTF-8".
  5. Nothing in `Tick`, `Handle` or the window procedure catches it. It reaches the `catch` in `Main.cpp`. The engine ends without its final save and says that TinyTorrent could not start. All transfers stop.
  6. The next start in the background ends in the same way, until the folder is back.
  - With the window open the engine goes on, and the person sees a damaged letter.
- **From the check:**
  - True for errors of the C++ library (`std::filesystem::filesystem_error`, `std::system_error`). The reader measured the byte and the way out of the message loop. I read every step between them.
  - **A second reader's wider claim is wrong.** It says that the repository does not define `BOOST_SYSTEM_USE_UTF8`. `3rdParty/Debug/libtorrent.definitions` and `3rdParty/Release/libtorrent.definitions` both hold it, and `Engine.vcxproj` 200-215 gives those definitions to every engine file. Boost then uses `FormatMessageW` and converts to UTF-8. So the text of an `lt::error_code` is always correct, and "access denied" on a French Windows does not end the engine. The eleven calls of `.message()` that the second reader listed need no change.
  - `std::system_error` asks Windows for English first, so its text is wrong only on a Windows without English messages. A path in a `filesystem_error` is wrong on every Windows.
  - Neither reader listed `Registration.cpp` 930. Its text goes through `Wide` in `Main.cpp` 318. There the exception is caught, but the person reads "Invalid UTF-8" in place of the reason.
- **Fix:**
  1. Move the rule of `Main.cpp`'s `Describe(std::exception const&)` to `Engine.cpp`, beside `Describe(path, error)`. It returns UTF-8: the text itself when it is UTF-8, otherwise the text read in the ANSI code page.
  2. Call it in the two `catch` blocks of `Store`'s worker for `std::system_error` and `std::exception`. The block for `boost::system::system_error` is already correct.
  3. Call it in `Payload.cpp` 862 and 1067, in `Registration.cpp` 930, and in `Main.cpp`.
  - Leave out the reader's step 3 (a special `catch` for `filesystem_error` that builds a nicer sentence). `Describe(path, error)` can throw for a damaged file name. Inside a `catch` on a worker thread that would end the engine again.
  - Do not add a `catch` to `Tick`. It would hide the next fault of this kind.
- **Conditions:** `StorageOutcome::cause` keeps its code, because `Unreachable()` is compared with it. Texts that are code words, such as `recycle_failed`, are plain ASCII and stay unchanged. The same error always gives the same text.

### 112. The end of a move deletes the old files although a torrent that was added during the move uses them
- **State:** fixed, challenged and tried in a run
- **Second opinion:** Real, but medium and not serious. The worst claim of this entry is false.
  - False part: "Pieces that only B downloaded into those files during the copy are lost for good". The check of B needs a turn (`Turns.cpp`, `AssignDrives`), and `DrivesInUse` holds the drives of the move until the whole move ends. So B downloads nothing into those files during the copy. B finds no files afterwards and downloads them again. The full copy is at the destination.
  - True part with real loss: a saved deletion that waits for the person's answer at start holds nothing. A torrent added on those files loses them after Continue.
  - The fix is safe. After the save, `Torrent::Folders()` holds only the new folder, so the old files of the moved torrent still go. `NamesKnown()` is true for waiting torrents and for magnets without metadata, so nothing waits for ever. The give-back already follows the same rule (`Unshared`).
- **Where:** `engine/src/Engine/Removal.cpp`, `ContinueDeletion` 331-373; `engine/src/Engine/Move.cpp`, `SaveMove` 947-970; `engine/src/Engine/Returns.cpp`, `Unshared` 137-153
- **What happens:**
  1. The person moves torrent A from `D:\dl` to `E:\`. The copy takes an hour. At its start, `StartMove` checks once that no other torrent uses A's files.
  2. During the copy the person adds torrent B from a second tracker, with the same files, in `D:\dl`. An addition never waits for a move (owner ruling). The Add dialog names A, and the person continues.
  3. The copy ends. `SaveMove` lists all old files of A for deletion. It leaves out only the files of later members of the same move.
  4. `AddDeletion`, `ContinueDeletion`, `Held` and `Payload::Delete` never compare that list with the torrents in the list. B's files are deleted permanently.
  - The files also exist at `E:\`, but B does not know it. Pieces that only B downloaded into those files during the copy are lost for good.
  - The same gap exists for a saved deletion that waits for the person's answer at start. It is in `asked`, so nothing holds its files. A torrent that the watched folder adds on those files before the person presses Continue loses them.
- **From the check:**
  - True. I followed the list from `SaveMove` to `Payload::Delete` and found no test on the way.
  - Unintended. `docs/contracts/engine/files.md`, "Shared files", says that Delete files and Move must not reach the files of a torrent outside the command, "when either runs".
  - It needs cross-seeding during a long move between two drives, so it is not frequent. The loss is real when it happens.
  - On one drive a move only renames files, which takes milliseconds, so no protection is needed there.
  - I checked the reader's wish that a deletion waits for unread names, because B's name choice waits for deletions on the same drive. It does not lock up: `NamesKnown()` depends on `QueryFiles`, which does not wait for deletions.
  - The reader's fix missed one case: a torrent whose addition is still running is not in the list yet.
- **Fix:** one rule at the one place where every deletion starts.
  1. Turn `Unshared` into a function on paths: "the files that no torrent uses". It takes a list of files and an optional torrent id to ignore. It visits `EachWorking` (listed torrents and removed ones that libtorrent still holds). It asks `Extent` first and builds `Footprint` only for a torrent that can overlap. The give-back calls it with its `destination` paths and its own id, as today.
  2. In `ContinueDeletion`, just before `Delete(deletion, part->first)`, replace `part.files` by the result of this function, without an id to ignore. When no file is left, erase the part, as the code already does for a part without files. Write one log line when files were kept.
  3. In the same `if`, start the part only when `!Adding(part->first)` and `NamesReady(folder)` holds for each folder of the part's job. `CanRemove` and `RemoveDeferred` already wait for the same two things, for the same reason. `Tick` calls `ContinueDeletion` again each time, so nothing needs a new trigger.
  4. Remove the `later` set from `SaveMove`. A later member still has the old folder as its save folder, so the rule keeps its file.
- **Conditions:**
  - A removal still deletes its own files: its torrents have left `torrents` and `removed` when the part starts.
  - A moved torrent needs no exception: its save folder is already the new one.
  - The check reads no disk, and `Payload::Delete` and the Recycle Bin code stay as they are, so no deletion gets slower.
  - The file that a later member shares goes with that member's own cleanup.
  - One visible change: a person who deletes a torrent with its files and adds the same content again before the deletion started keeps the files. The new torrent verifies them. This follows the contract.
  - This guards the loss of a person's files, so one engine check is worth its cost: add a torrent on the source files while a move copies, then see that the files stay.

### 113. Deleting or moving a torrent deletes the files of another torrent that reaches them through another path
- **State:** fixed, challenged and tried in a run
- **Second opinion, this replaces the fix below:** Real, but it needs cross-seeding and two spellings of one folder. The seven-step fix is too large for the code that deletes files.
  - Smaller fix: in the one function of item 112, also compare each file under the real path of its folder (`Locations::RealPath`). Then another torrent's files are never deleted. Leave `StartMove`, `FileScope`, `Footprint` and the dialog alone. This entry says itself that the first version of the large fix had a regression.
  - The smaller fix leaves one gap: a move inside one drive renames the files, so the other torrent no longer finds them. They still exist in the new folder. This is accepted, because the large fix changes the most dangerous code for a rare case.
- **Where:** `engine/src/Engine/Files.cpp`, `Footprint` 1179-1187, `Extent::Of` 1189-1195, `FileScope` 1333-1431; `engine/src/Engine/Move.cpp`, `StartMove` 105-180; `engine/src/Engine/Previews.cpp`, `SharedFiles` 23-72; `engine/src/Paths.cpp`, `FullPath` 10-17
- **What happens:**
  1. `Z:` is mapped to `\\nas\media`, or `C:\Media` is a link to `D:\Media`.
  2. Torrent A saves in `Z:\`. Torrent B saves in `\\nas\media`. Both seed the same files.
  3. The person deletes A with its files. `FileScope` compares the paths as text. `FullPath` follows no link and no mapped letter, so no file counts as shared.
  4. The dialog does not name B, and B's files are deleted. A NAS has no Recycle Bin, so they are gone for ever.
  - A move of A has the same gap: it is not refused with `shared_files`, and its cleanup deletes B's files.
- **From the check:**
  - True. `SamePath` and `PathBefore` compare text only, and no caller resolves a path first.
  - The engine already knows the answer in memory: `Locations::RealPath`. A torrent is added only after its folder's lookup returned, so the answer is there for every torrent.
  - Unintended. The contract sentence "compare its full paths, without case" describes the method. Its purpose, in the same paragraph, is that no other torrent's files are reached. The owner ruling under "Where a folder really is" already classifies storage by its actual place. No owner decision is needed.
  - Rare: it needs cross-seeding and two spellings of one folder. A person who changed from a mapped letter to the UNC path over the years has exactly that.
  - **The reader's fix would cause a regression.** `StartMove` 144-156 refuses a group in which one destination has two source paths. After the fix, moving A alone is refused with "move them together". Moving A and B together would then be refused with `destination_conflict`, because `Z:\x` and `\\nas\media\x` are two texts. The person could not move either torrent.
- **Fix:** let each torrent count at both spellings, so no comparison needs to convert paths back.
  1. Add one function that returns a folder and, when `locations.RealPath` gives another path, that path too.
  2. Use it for the folders in `Footprint` and `Extent::Of`, so every comparison with another torrent gets both spellings.
  3. In `FileScope`, fill `names` with pairs of the torrent's own path and each spelling of its physical and logical path. A file is kept when `used` holds one of its spellings. `scope.files` and `scope.kept` keep the torrent's own paths, because the deletion goes through them.
  4. In `StartMove`, add both spellings of the destination to `destinations`, and compare the sources in `sources` and `targets` by their real path.
  5. In `SharedFiles`, look at both spellings of the destination.
  6. In the function of item 112, compare each file under its own and its real folder. Look the folder up once for each folder, not once for each file.
  7. Change the contract sentence: compare where the files really are, as far as a lookup knows it.
- **Conditions:**
  - Files are still deleted through the torrent's own path, so a link and the folders above it stay.
  - A folder without a lookup answer behaves as today. No drive is read.
  - A and B moved together: the first member places the file, the second finds it in `placed`, and each cleanup keeps what the other still uses. This needs the item 112 rule in place of the `later` set.
  - Two names of one server (`\\nas` and its IP address) still count as two places. The engine cannot know better without asking the server.

## Medium (`medium`, items 114 to 127, 268 and 271)

### 114. Typing in the tracker editor moves the caret to the start of the text after each key when the list has more than one line
- **State:** fixed, challenged and tried in a run
- **Second opinion, this replaces the fix below:** Real. The caret jumps on each key in a tracker list with several lines.
  - Remove the conversion from the setter (`Inspector.cs` 258-271) and join with a carriage return in `BeginTrackers`. In `CommitTrackers` use `_trackerInput.ReplaceLineEndings("\n").Split('\n')`, so that pasted LF, CRLF and CR all split.
- **Where:** `app/src/Shell/Inspector.cs`, `TrackerInput` 258-271, `BeginTrackers` 1348-1366, `CommitTrackers` 1368-1415; `app/src/Shell/InspectorPane.xaml`, text box `TrackerInput` 1249-1257
- **What happens:**
  1. A torrent has two or more trackers. The person selects Edit and types a letter in the second line.
  2. The text box separates lines with a carriage return (CR). The setter of `TrackerInput` changes this to a line feed (LF), stores the text and calls `Refresh()`.
  3. One frame later, `Refresh` raises the "everything changed" notice. The binding writes the LF text back to the box.
  4. WinUI sees a different text and replaces all of it. The caret goes to the start, and undo is empty.
  5. The next letter goes to the start of the first address. A list with one line is not affected.
- **From the check:** True. Each step is in the source.
  - The generated binding does `obj.Text = value` without a comparison (`InspectorPane.g.cs`, `Set_..._TextBox_Text`), and the "everything" branch calls `Update_Model_TrackerInput`.
  - `CTextBox::SetValue` (`3rdParty/microsoft-ui-xaml/src/dxaml/xcp/core/native/text/Controls/TextBox.cpp` 121-172) compares the old and the new string exactly, then calls `SetTextServicesBuffer`. The comment on that method says: "resets the RichEdit state, clearing undo and the selection state". Another caller in the same file saves the selection first, because it "will be changed".
  - Commit 609bbc5b measured that the box returns only CR, also after a text with CRLF was set.
  - It is unintended. The conversion was added in 609bbc5b to save the addresses correctly. The capture test sets the text in one step and never reads the caret.
  - `Shared/Setting.cs` 252 and 464 already solve the same problem for Skip files: the draft holds the form of the box, and the conversion happens only when the text enters or leaves the draft.
- **Fix:** Keep the draft in the form of the text box, as `Setting` does.
  1. In the setter of `TrackerInput`, remove `value = value.ReplaceLineEndings("\n");`.
  2. In `BeginTrackers`, join the addresses with `"\r"` and the tiers with `"\r\r"`.
  3. In `CommitTrackers`, split at `'\r'`.
  4. Add one short comment that the draft uses the line separator of the text box, because a different text written back moves the caret.
- **Conditions:** Opening the editor and changing nothing creates no draft. Four addresses in two tiers are saved as four addresses in two tiers. Text typed while a save runs stays as the new draft. The captures compare only one-line texts with the model, so they do not change.

### 115. The first right-click on a Library file shows "Show in Torrents" and "Leave folder out" disabled, although one of them applies to it
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `MW/Library.cs` 141-149 (`ItemContextRequested`), 208-237 (`ReadOrigins`), 239-255 (`LibraryContextMenu`); `MW/Actions.cs` 260-264 (`FillMenus`); `MW/Discovery.cs` 59-90 (`LeaveOutMenu`); `Library/OriginActions.cs` 10-22; `Controls/MenuItems.cs` 84-139 (`Menu`, `Refresh`)
- **What happens:**
  1. The person right-clicks a Library file that is not selected yet.
  2. The table selects it and asks for the menu in the same call. The menu opens at once.
  3. The torrents of the new file ("origins") are read only later, from the queued menu fill.
  4. The menu was described without them. Show in Torrents has no torrent, and Leave folder out has no folders, so both are disabled.
  5. The read ends a moment later. The menu bar's menu is filled again, but nothing describes the open context menu again. The person must close it and right-click a second time.
- **From the check:** true. It does not depend on a closed inspector, as the reader wrote. An open inspector also reads the origins only after the selection has been drawn, so the first right-click fails there too. `docs/contracts/library/presentation.md` says that Show in Torrents works with the inspector closed, so this is unintended. The reader's fix (wait for the read, then show the menu) causes a regression. TableView holds the clicked row still while its menu is open, and it finds the menu by looking for a new popup immediately after it raises `ItemContextRequested` (`lib/TableView/src/Table/Input.cs` 180-185, `Holding.cs` 183-212). A menu that opens later is not found, so rows could move under the open menu.
- **Fix:** open the menu at once, as now, and describe it again when the origins arrive.
  1. Keep one Library context menu in a field, created with `??=`, as `_selectionMenu` is.
  2. Give `MenuItems` a way to describe an open menu again even when no click kept it open. For example, give `Refresh` a parameter for this. Today the refill runs only after such a click.
  3. In `ConfigureLibrary`, where `Model.Library.PropertyChanged` reports `Origins`, call it for this menu.
- **Conditions:** call it only for `Origins`, not for every menu fill. The number and order of the entries do not change with the origins, so no entry moves: Show in Torrents changes in place from a command to a submenu, and Leave folder out gets its folders in place. The rule of `MenuItems` that an open menu otherwise stays as it opened must hold for the torrent context menu. `Browser` raises `Origins` also when the file has no torrent, which Leave folder out needs. If the read fails, the menu stays as it is.

### 116. Answering No to "Do you want to remove TinyTorrent?" still closes TinyTorrent and removes its file handlers and its start at sign-in
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `installer/Setup.iss`, `InitializeUninstall` 947-958
- **What happens:**
  1. The person selects Uninstall in Installed apps.
  2. Inno runs `InitializeUninstall` before its question. The script closes the engine and removes the handlers and the start at sign-in.
  3. The person answers No, which is the default button. Nothing is uninstalled, but transfers stopped, links no longer open TinyTorrent, and it does not start at sign-in. No message says so.
- **From the check:** Confirmed in Inno's source (`Setup.Uninstall.pas`, `RunSecondPhase`): `InitializeUninstall`, then the question, then `CurUninstallStepChanged(usAppMutexCheck)`, then the removal. Inno's help says that `Abort` ends the uninstall from this step. The source only logs that exception and shows no second message.
- **Fix:**
  1. Delete `InitializeUninstall`.
  2. Add `procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep)`. When the step is `usAppMutexCheck`, call `StopEngine`. On failure show `CloseFailed` with `SuppressibleMsgBox` and call `Abort`.
  3. After a successful stop, call `Registration('unregister_handlers')` and `Registration('disable_startup')`.
- **Conditions:** A refused Exit stops the uninstall before a file goes. `/SILENT` skips the question and still reaches this step. A failed registration cleanup does not stop the removal.

### 117. After an uninstall, or after the person turns "Open torrents with TinyTorrent" off, Windows still sends magnet links to TinyTorrent
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `engine/src/Registration.cpp`: `Registration::UnregisterHandlers` 874-887 (removes), `Registration::Execute` 895-909 (writes), `Handlers` 373-400 (the table)
- **What happens:**
  1. The switch writes the table of `Handlers()`. It also writes three values outside the table: the default of `HKCU\Software\Classes\.torrent`, `URL Protocol` of `HKCU\Software\Classes\magnet`, and `HKCU\Software\Classes\magnet\shell\open\command` with the path of TinyTorrent.exe.
  2. `UnregisterHandlers` removes only the table. Nothing removes the magnet command.
  3. After an uninstall the command names a deleted program, so magnet links fail. After the switch is turned off, magnet links still open TinyTorrent.
- **From the check:** No other code removes these values. The contract (`docs/contracts/engine/lifetime.md` 195-310) says to remove TinyTorrent's entries and leave the shared keys, so this is unintended. The leftover default of `.torrent` alone does no harm, because its class is gone and Windows then asks. It should still go.
- **Fix:**
  1. Add one small function that says whether a command is TinyTorrent's: `command == OpenCommand(Target(command))`, and the target has this executable's file name.
  2. In `UnregisterHandlers`, read `Key(L"magnet") + L"\\shell\\open\\command"`. When the function says yes, delete the tree `Key(L"magnet") + L"\\shell\\open"`.
  3. When the default value of `Key(L".torrent")` is `torrentClass`, delete that value.
- **Conditions:** A command or default that another app wrote stays. The keys `magnet` and `.torrent` stay, because apps share them. `Repair` also calls `UnregisterHandlers` for a partial change; that stays right.

### 118. A movie whose title ends with a year, such as "Blade Runner 2049" or "Wonder Woman 1984", gets the wrong title and year, so Library never identifies it by itself
- **State:** fixed, challenged and tried in a run
- **Second opinion, this replaces the fix below:** Real for well-known films. The proposed pattern breaks two forms that work today.
  - `Akira.1988.1920×1080` and `Movie 2012 1920 x 1080` both get the year 1920 with the proposed pattern.
  - Use: `(?<![0-9]|[0-9]{3}(?:[xX×]| [xX×] ))((?:19|20)[0-9]{2})(?![0-9]|(?:[xX×]| [xX×] )[0-9])(?![ ._]+[(\[]?(?:19|20)[0-9]{2}(?![0-9A-Za-z×]| [xX×] ))`
  - The reader ran it on about 95 written names and 302 real names of this PC. One real name changed, and it became better. I ran ten names again.
  - Accepted loss: `Movie.1982.2007.Final.Cut` gets 2007. Names with two years and no brackets, where the second year is an edition, get worse. They are rarer than the films that get fixed.
- **Where:** `app/src/Shared/FileName.cs`, pattern `Year()` (used by `Interpret` 258-291)
- **What happens:**
  1. `Blade.Runner.2049.2017.1080p.mkv` is read as the title "Blade Runner" with the year 2049.
  2. Every search result has the year 2017. `Confidence` (`Library/VideoLookup/Identification.cs` 483) gives 0 for a different year, so no result matches.
  3. The subtitle suppliers refuse the right movie for the same reason (`Subtitles/Supplier.cs`, `SameYear`).
- **From the check:** True. These are well-known movies, and nearly all their file names hold both years.
  - I ran the old rule, the reader's rule and my rule on 35 written names and on the 261 real video names of this PC. The reader's rule breaks names that work today: `Movie.2012.1920x1080.x264.mkv` becomes "Movie 2012" from 1920, and `Movie.2012.2000MB.mkv` becomes "Movie 2012" from 2000. My rule keeps both.
  - No migration is needed. Identification and subtitles read the title from the file name each time and never from the saved columns. The list of tried files is a temporary table, so files already in Library are tried again after the next start. The rule in `docs/contracts/database.md` is about `FileName.TitleKey`, whose keys are used to find saved rows. `source_files.title` and `year` are only displayed, and only until a provider's answer replaces them. `search` also holds the full path, so a search finds the file as before.
  - What stays without a migration: a file that no provider identifies shows its old title and year until its row is written again. A migration would correct this display, but it raises the database revision, and an older TinyTorrent then refuses the whole Library. That price is too high for this gain.
- **Fix:** Change only the pattern `Year()`. A year does not count when another whole year follows it directly:
  `(?<![0-9]|[0-9][xX])((?:19|20)[0-9]{2})(?![0-9]|[xX][0-9])(?![ ._]+[(\[]?(?:19|20)[0-9]{2}(?![0-9A-Za-z]))`
  `Interpret` stays as it is. Put a comment above the pattern: the title can end with a year, as in Blade.Runner.2049.2017, so of two years in a row the second is the release's. The parts with `x` belong to item 151.
- **Conditions:**
  - Checked results: Blade Runner 2049 from 2017 (with dots and with brackets), Wonder Woman 1984 from 2020, Death Race 2000 from 1975, Fantasia 2000 from 1999, Airport 1975 from 1974, Class of 1984 from 1982. 1917 from 2019, 2012 from 2009, 2001 A Space Odyssey from 1968 and `Movie.1999.Remastered.2019` from 1999 stay right.
  - Accepted: `Blade.Runner.2049.1080p` stays wrong, because the name does not hold the answer. A name with the first year and directly after it the year of a new edition (`Apocalypse.Now.1979.2019.Final.Cut`) and a range written with a dot (`Trilogy.1999.2003`) now read the second year. Both forms are rare, and a hyphen range stays as it is.
  - The subtitle search count of such a title starts again once, because its key holds the title and the year.
  - Add two or three of these names to an existing name check only if one is there; do not build a new test suite for it.

### 119. After the person changes the supplier or the account, waiting searches still wait for the old allowance, and the batch says "Searching…"
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `Acquisition/Jobs.cs`, `ChangeAccount` (297-308), called by `SaveAccount` in `Acquisition.cs`
- **What happens:**
  1. A batch uses up the supplier's daily allowance. Its jobs stay `Pending`, with the reset time as their retry time. That can be hours away.
  2. The person signs in, enters an own key or selects another supplier, to go on now.
  3. `ChangeAccount` makes only the `Unavailable` and `Blocked` jobs due. The `Pending` ones keep the old time.
  4. The new account has no wait, so the batch shows "Searching…". Nothing is sent until the old time.
- **From the check:** true. The reconciliation after the save wakes the worker, but the worker takes only due jobs. It is unintended: the comment above `ChangeAccount` says that another account "tries the waiting ones again", and `ChangeRoute` and `ResetProtection` do include `Pending`. A used-up allowance is the usual reason to change the account.
- **Fix:** at the end of `ChangeAccount`, beside `MakeDue(connection, SubtitleOutcome.Blocked);`, add `MakeDue(connection, SubtitleOutcome.Pending);`.
- **Conditions:** `DropReferences` still runs before it, because it cancels the extra jobs of the old supplier. A wait of the new account still holds: each request is judged again, and the job then gets the new time.

### 120. A click on Open folder in the popup can freeze the engine's own thread for a minute while a network folder does not answer
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `engine/src/Desktop/Toasts.cpp`, `ShowFolder`, lines 21-24; called from `Toasts::Selection` (575, a click on "Download finished") and from the Open folder button (604)
- **What happens:**
  1. The window is closed and a NAS goes offline. The engine shows "Download location unavailable". Its only button is Open folder, and it opens the share that does not answer.
  2. The person clicks it. `ShellExecuteW` waits for the network.
  3. For about a minute the tray menu, the popup and Exit do not react, and the window gets no answer from the engine. Then nothing opens and nothing says why. Transfers inside libtorrent go on.
- **From the check:** proven, both parts.
  - **Which thread:** `wWinMain` (`Main.cpp` 242) makes its thread a single-threaded apartment and creates `Application` on it. `Application::Run` (`Application.cpp` 211-214) is the message loop of that same thread. It delivers the popup's click, and `Popup::Invoke` (`Popup.cpp` 981-996) calls `action.run()` directly. The same loop runs the tray and the requests of the window (`requests_`).
  - **Whether it waits:** I called `ShellExecuteW` in the scratch folder on a thread of the same kind, with a share at an address that never answers. It returned after 63.5 seconds. Of 1,074 messages posted to that thread's window in this time, it handled none. The call reported failure and Windows showed no message.
  - A real NAS that is off can fail sooner. The limit is Windows' network timeout, not the program's.
  - It is unintended: `Application.h` 101-104 keeps other waits for a drive off this thread, and the window opens paths on a thread of its own (`app/src/Shell/MainWindow/Opening.cs` 34-77).
- **Fix:** no thread of our own is needed, because Windows has a flag for this. Replace the body of `ShowFolder` with one `ShellExecuteExW` call: `cbSize`, `fMask = SEE_MASK_ASYNCOK`, `lpVerb = L"open"`, `lpFile = folder.c_str()`, `nShow = SW_SHOWNORMAL`. Microsoft documents the flag as "the call should return immediately". In the same test the call returned after 2 ms and after 139 ms for a share that does not answer. Add one comment line: a folder on a network that does not answer would hold this thread. The reader's detached thread with its own apartment and error handling does the same with more code.
- **Conditions:** the popup stays open after Open folder. Exit does not wait for the call. `ShellExecuteExW` without `SEE_MASK_FLAG_NO_UI` shows Windows' own message when the folder cannot be opened; `ShellExecuteW` shows none today. That is wanted, because now the click does nothing visible. I saw this message in the test for a missing folder. The popup of a refused start (`Main.cpp` 195) and the one in `Window.cpp` 737 use the same function and stay correct, because the popup keeps the process running while Windows opens the local program folder.
- **Settled by:** the documentation says that Windows ignores the flag "in certain cases". I did not test a folder that opens, because that would open a window on the owner's screen. One click on Open folder in the next build shows it.

### 121. While a move runs, the Add dialog names a torrent twice, names torrents that share nothing, and can stop the engine for seconds
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `engine/src/Engine/Files.cpp`, `Holders` 1457-1502; `engine/src/Engine/Previews.cpp`, `SharedFiles` 56-71; `Move::holds` in `engine/inc/Engine/State.h`, filled in `engine/src/Engine/Move.cpp` 157-162; shown by `app/src/Torrents/AddDraft.cs` 1382-1388
- **What happens:**
  1. `SharedFiles` visits every listed torrent with its `Footprint`, which holds the save folder and the move's destination. A moving torrent that shares a file is named here.
  2. `Holders` then looks at the running moves again and names it a second time. The window joins the names as they come: "A, A".
  3. `Holders` tests the files of the whole move and then names every member. When one of 40 moving torrents shares a file, the dialog names 40.
  4. The test compares each new file with each held path. A group move holds four paths for each file. A move of 200 torrents with 100 files each and a new torrent of 500 files make 40 million name comparisons on the engine thread. That repeats when the person picks another folder.
- **From the check:** true, step by step. `Move::holds` has no other reader. The time is an estimate of a few seconds for the numbers above; with small torrents nobody notices it.
- **Fix:**
  1. `Holders` answers only for `deletions`, and tests with `std::binary_search`, because `Deletion::holds` is always sorted (`PrepareDeletion` and `AddDeletion` sort it).
  2. In `SharedFiles`, visit a removed torrent when it has a deletion mode or when `PathWork()` is set. The second case covers one that was removed with its files kept in the middle of its move.
  3. Delete `Move::holds` and the lines that fill it. `StartMove` keeps `to` and `logical` for `destinations` and no longer needs `from` and `origins`.
- **Conditions:** a deletion that still holds files at the destination stays named, also a move's cleanup. A removal that keeps its files stays unnamed. The torrents of a running rename stay named, because their `Footprint` holds the old and the new name.

### 123. While the Library database fails and the IMDb data is installed, Library retries without pause and loads the processor
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `app/src/Library/VideoLookup.cs`, `Refresh`, the line `if (Local is { } local && !_dataFailed) sources.Add(local);` (366). The circle also passes `ServeSweep` and `FinishSweep` in the same file, and `OnWorkerFailed`, `Report`, `RefreshReadiness` and `Pause` in `app/src/Library/Browser.cs`.
- **What happens:**
  1. The IMDb data is installed, and Library shows videos that are not identified.
  2. A database call of the background lookup fails, for example because the disk is full, the file is read-only or the file is damaged.
  3. `ServeSweep` raises `Failed`. `Browser.Report` keeps the failure and calls `Refresh(false, …)` to pause the lookups.
  4. `Refresh` leaves out the online provider when `connected` is false, but not the IMDb data. The old rows stay on screen, so a new sweep starts at once.
  5. The new sweep fails in the same way. Nothing in this circle waits. It ends only when the person repairs the database, leaves Library, or no video is on screen.
  - A second effect needs no failure. While the engine is disconnected, the IMDb lookup still runs and saves matches.
- **From the check:** true. I followed each step. A full disk is a more ordinary cause than damage: reading still works, but `Store.Begin` must write, so each new sweep fails there. It is unintended: `Browser.Pause` is written to stop this work, `FileFacts.Start` has the check, and `docs/contracts/library/presentation.md` ("Engine disconnected") says that metadata changes are disabled. The processor load was not measured.
- **Fix:** in `Refresh`, write `if (connected && Local is { } local && !_dataFailed)`. With no source, `Refresh` already cancels the sweep and returns. Add no delay and no counter.
- **Conditions:** the IMDb data still identifies files while the online provider waits, has failed or is switched off. The sweep starts again when Library is ready, because `RefreshReadiness` then calls `Refresh(true, …)`.

### 124. "Scan torrent folders" cleans the whole Library database once for each movie folder
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `Acquisition/Discovery.cs`, `Scan` (589-592), `Inspect` (its last `_operation` block) and `Rescan` (before `RefreshCounts`)
- **What happens:**
  1. The scan handles one folder at a time. After each folder it runs `Database.Cleanup`, which checks every row of 11 tables, with the media facts of all disk files.
  2. Most torrents have their own folder, so 500 movies mean 500 cleanups. Other Library work waits behind each one.
  3. The check of the movies on screen does the same for each new folder.
- **From the check:** true. I ran the reader's timing again, with the real schema and SQL in Python: 128 ms for one cleanup with 15,000 disk files and 500 movies, so about 64 s more for one scan. With no disk files it is 21 ms, about 11 s. The time in the app was not measured. `Record` in `Acquisition/Storage.cs` avoids the same cost and says why. One statement of the finding is wrong: `Database.ReadStatistics` does count subtitles without a movie. So a stopped scan can leave the statistics a little too high until the next reconciliation.
- **Fix:** each caller cleans once, where it already holds `_operation`.
  1. In `Scan`, delete the block `if (recorded) { Execute(connection, Database.Cleanup); }`.
  2. In `Rescan`, after `Scan` and before `RefreshCounts`, run `Database.Cleanup` once through `Run`.
  3. In `Inspect`, do the same in the `_operation` block, before `RefreshCounts`.
  4. `Discover` needs nothing, because `ReconcileOnce` runs `Cleanup` directly after it.
- **Conditions:** a found subtitle whose last movie the scan removed still disappears after the scan. `Scan` must not take `_operation` itself for this, because `Rescan` and `ReconcileOnce` already hold it.

### 125. In a narrow window the Add dialog never shows the warning that other torrents already use the files
- **State:** fixed, challenged and tried in a run
- **Where:** `app/src/Torrents/AddDialog.xaml` 214-223 (the warning line, inside the left side `Choices`) and 11-15, 435-455 (rows of the dialog); `app/src/Torrents/AddDialog.xaml.cs` `ShowChoices` 116-130, `FocusError` 211-226; `app/src/Torrents/AddDraft.cs` `Submit` 792-801, `Sharing` 808-816, `Confirm` 844-895; `app/src/Shell/MainWindow.cs` 616-625
- **What happens:**
  1. The window is between 720 DIPs (the smallest) and about 810 DIPs wide, for example half of a 1920-pixel screen at 125% scale (768 DIPs).
  2. The person drops a torrent whose files another torrent already uses, for example the same content from a second tracker.
  3. The files are known when the dialog is built, so the dialog hides its left side to give the file names room. The only text that names the other torrents is on that side.
  4. The person presses Add. `Sharing` counts the names as already shown, so Add goes through. The person never saw the warning.
  5. When a name is new at the moment of Add, Add stops. The dialog says nothing, because `FocusError` opens the left side only for a folder error. Add looks broken until the second press.
- **From the check:** true. I followed the text from `AddSource.Shared` to the one TextBlock that shows it. The same happens when the person hides the left side with its button. It is unintended: `docs/contracts/engine/files.md` ("Shared files") says the dialog names the torrents "before the person confirms", and `docs/contracts/ui/torrents.md` (Add) says "Add stops and the dialog names them". It needs a narrow window and shared files together, so few people meet it. What they miss matters: adding verifies the shared files and overwrites the pieces that do not match.
- **Fix:** move the warning TextBlock out of `Choices`. Add one `Auto` row to the dialog's main grid between the body (row 1) and the error bar (which becomes row 3). Put the TextBlock there, over the full width, with `Margin="0,12,0,0"` and otherwise unchanged: same text, style, tooltip, `MaxLines` and `IsShared` visibility. `ShowChoices` and `FocusError` need no change.
- **Conditions:** the line collapses while no torrent shares files. It is visible with the left side hidden by the window, hidden by the person, or shown. When it appears, the file list gets shorter by one line, as it does today for the error bar. Remove the old comment about the empty TextBlock only together with the line; it moves with it.
- **Owner decision:** this moves a line in an approved layout, and your rule asks for a sketch first. The question: may the warning stand under both sides, above the error bar, instead of under "Set as default download folder"? Recommended answer: yes. It is the only place that is visible in every state. The alternative, opening the left side by itself, moves the file list while the person reads it and still misses a warning that arrives later.
  ```
  [ folder and options | files            ]
  Other torrents also use files at this destination: A, B
  [ error bar, only when there is an error ]
                           [ Add ] [ Cancel ]
  ```

### 126. Pieces says "Can finish" when a partly received piece is no longer available from any connected peer
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `app/src/Torrents/Pieces.cs`, `Classify` 66-87; `Conclude` 119-148 reads its result
- **What happens:**
  1. The engine reports each piece in libtorrent's download queue as downloading. A piece stays there while one of its blocks is received, also when nobody sends the rest.
  2. The last peer that has this piece leaves. Other peers stay connected.
  3. `Classify` tests "downloading" before availability, so the piece never becomes Unavailable.
  4. `Conclude` counts only Unavailable pieces. When every other missing piece is available, it says "Can finish".
- **From the check:** True. `piece_picker::abort_download` removes the piece only when no block is requested, finished, writing or hashing. `get_availability` counts connected peers and seeds only. The contract says that a missing piece is unavailable "when no connected peer has it" (`docs/contracts/ui/torrents.md` 1057-1060). The wrong sentence needs a case where all unavailable pieces are partly received. This is the usual end of a torrent whose last seed left, but not a daily event. When another piece is also unavailable, the sentence is right and only the count is too low.
- **Fix:** In `Classify`, give Downloading only when the piece can still arrive:
  `else if (Downloading.TryGetValue(index, out var received) && (received >= 1 || PeerCount == 0 || Availability[index] > 0))`. The tests that follow stay as they are, so the other case becomes Unavailable. State in a short comment that libtorrent keeps a partly received piece in its queue after its last source left.
- **Conditions:** A piece with all blocks received waits only for its check and stays Downloading. With no peers connected, nothing changes. Skipped pieces stay out of the conclusion. The capture fixture gives availability 20 to its downloading pieces, so it does not change.

### 127. The map draws its whole picture again each time the pointer enters or leaves a place or a route, although the picture does not show it
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `app/src/Torrents/MapPainter.cs`, `Render` 306-312, 338-340, 368-381, `PrepareMarkers` 622-650; `app/src/Torrents/MapHighlight.cs`; `docs/contracts/peer-location.md` 396 and the paragraph "The map's picture is drawn again only when" (about 538)
- **What happens:**
  1. The pointer moves onto a marker or a route. The new `Pointed` value makes the highlight differ from the drawn one.
  2. The worker draws all land, borders, glow and arcs again. The pixels are the same.
  3. Only the marker grows, and markers are not in the picture. The game loop draws them.
  4. Leaving the target draws the picture once more. While the worker draws, the moving dots can wait, because both use one Direct2D device.
- **From the check:** True. `Pointed` has one reader, the marker size in `PrepareMarkers`. `MapLand` and `MapArcs` do not read it. The contract lists "inspection" as a reason to draw, but it also says that repeated work without a visible result is wrong. The time of one drawing on the owner's laptop is not measured.
- **Fix:** Take the pointed place out of the highlight. This is simpler than the reader's comparison without it, and `Inspect` needs no new parameter.
  1. Remove `Pointed` from `MapHighlight`, from `Of`, and from the `with` expression in `Render` line 311.
  2. In `PrepareMarkers`, use `input.Pointed` for the size. Add `input.Pointed == earlier.Pointed` to the condition that returns the old markers.
  3. In `Render`, add `|| input.Pointed != completed.Input?.Pointed` to the condition of the publication without a drawing (368-369).
  4. In the contract, remove "inspection" from the two lists of reasons to draw. Say that the pointed place changes only its marker.
- **Conditions:** The pointed marker grows at the next frame. A changed place choice or table selection still draws, because it changes the arcs. The speed line and the help text still follow the pointer, because `PointAt` calls `Describe` itself.
- **Settled by:** a capture of the pointer over a busy map, counting the "draw H" entries, would show how often it happens. The fix does not need it.

### 268. A torrent that is deleted with its files while its first check runs leaves the files on the disk
- **State:** fixed on 31 December 2026. Tried with two pieces of 16 MB each: the installed version left the files behind in 4 of 6 deletions, the new engine in none of 6.
- **Where:** `engine/src/Engine/Alerts.cpp`, `On(lt::state_update_alert)`; `engine/src/Engine/Removal.cpp`, `CanRemove`
- **What happens:**
  1. The person adds a torrent whose files exist already, so TinyTorrent checks them.
  2. Within the first second the person chooses Delete files.
  3. The row goes, but the files stay. They were still there after 150 seconds. After 120 seconds `engine.log` says `verify <id> drive_stalled`. The deletion stays saved in `settings.json` as a task.
- **From the check:** seen in 4 of 4 runs with files of 32 MB, twice on the new engine and twice on the installed one. Four seconds after the add, when the check has ended, the same deletion takes 0.1 seconds. Whether the files go at the next start was not looked at.
- **Cause:** the deletion pauses the torrent and waits until the reads of its check have ended. When every remaining piece is already being read, libtorrent finishes the check and posts no `torrent_paused_alert` (`torrent.cpp`, `on_piece_hashed`). For a listed torrent the next status shows the end. A removed torrent was left out of that status, so its deletion waited for ever.
- **Fix:** the status that shows the end of a check also counts for a removed torrent.
- **Conditions:** the owner ruling "Delete files never waits for other work" in `docs/contracts/engine/files.md`.

### 271. A window that stopped responding stays about 4 seconds longer than Exit needs it
- **State:** fixed on 31 December 2026 and challenged. It compiles, and the checks on GitHub pass; no run tried this case by itself.
- **Where:** `engine/src/Desktop/Window.cpp`, `OnTimer` 623-630 and `OnCloseReply` 480-503; `engine/src/Desktop/Application.cpp`, `EndWindow`
- **What happens:** The window hides itself, so one that stopped responding stays on screen after Exit. After 5 seconds the engine gives up on it and saves, which takes about a second. Then the engine still waits for that window until 9 seconds. The tray icon is already gone, and the dead window is still there.
- **From the check:** True. `lifetime.md` states this wait on purpose, but not as an Owner ruling. How often a window stops responding at Exit is not measured.
- **Fix:** When the 5 seconds pass, end the window's process and save, as `Window::Close` does for a window that has not appeared.
- **Conditions:**
  - A window that answered `closing` keeps its time until 9 seconds, because it saves its last file then. `OnCloseReply` does not clear the deadline for `closing` today, only for `waiting`, so it must clear it there too.
  - A window that answered `waiting` asks the person something and keeps today's behavior.
  - A window that the person closed before Exit is hidden, has no connection and may still save its layout, so it keeps its time too. The check for regressions found this case.
  - A headless engine has no right to end the window. That call then fails, and today's wait stays.
  - The contract paragraph "It has until 1 second before the limit to end by itself" changes with it.

## Small (`small`, items 128 to 191 and 272 to 274)

### 128. A snapshot does the same whole-list work again for every row that waits for a drive
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `engine/src/Engine/Turns.cpp`, `WaitOf` 442-493; called in `engine/src/Engine/Session.cpp`, `Snapshot` 691-699
- **What happens:**
  1. The person verifies all torrents, or moves many, and most of them wait.
  2. For each waiting row, once a second and after commands, `WaitOf` calls `StalledChecks()` (all torrents) or `WaitingMoves()` (all torrents, and it copies the ids of every waiting move).
  3. When the drives are free but files are busy, it also calls `FilesReady`, which searches the list of ids for every torrent.
  4. All rows of one move get the same answer, and each works it out again, on the engine thread.
- **From the check:** true. The work grows with the square of the waiting torrents. In the case of step 3 it grows with the third power, so 500 torrents that wait for busy files can cost much more than the reader's tens of milliseconds. The time was not measured.
- **Fix:** in `Snapshot`, build `StalledChecks()` and `WaitingMoves()` once, only when a row waits, and give them to `WaitOf`. Keep the `DriveWait` of a waiting move by its turn and use it for all its rows.
- **Conditions:** everything is read inside one snapshot. A waiting check still gets its own answer. A row whose work waits for the person's answer returns before the shared part, as now. Leave `PathWorkOf` as it is: it is cheap and has many callers.

### 129. After TinyTorrent's folder is moved, torrent files open again but magnet links stay broken
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `engine/src/Registration.cpp`: `Registration::Repair` 815-857, `RegisterHandlers` 859-872, `Execute` 903
- **What happens:**
  1. The person registers the handlers and later moves the program folder.
  2. At the next start `Repair` rewrites the table for the new path.
  3. The direct magnet command is not in the table and keeps the old path. Magnet links fail.
  4. The program then reports its own old path as "Program not found".
- **From the check:** True. The contract says that a moved copy keeps working and that no entry points to a deleted folder (`lifetime.md` 288-292). I moved it to small, because moving the folder is rare, and the notification leads to a repair in Settings that works with one click. The reader's place for the fix is not enough: a copy that was moved before this fix already has a complete table, so the step must not depend on `HandlersComplete()`.
- **Fix:** Do it together with item 117. In `Repair`, after the check that the request is recorded, and only when the other copy is not kept (`!kept`), read the direct magnet command. When the function of item 117 says that it is TinyTorrent's and `Identify` says `Copy::Missing`, write `OpenCommand()` there. Run this step also when the table is complete.
- **Conditions:** Never write the command when it is absent. Never change another app's command. Never touch `UserChoice`, because a start must not take an association back.

### 130. Starting TinyTorrent in the second after Exit waits 5 seconds and then says that TinyTorrent did not accept the request
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Second opinion, this replaces the fix below:** Real. The proposed wait comes before a second wait of 5 seconds, so it can take 10 seconds.
  - Give the lock to the retry loop of `Pipe::Forward` (`Pipe.cpp` 446-463) and wait on it in place of `Sleep(retryDelay)`. One place changes, and the limit stays 5 seconds.
- **Where:** `engine/src/Desktop/Instance.cpp`, `Claim` 482-517; `engine/src/Pipe.cpp`, `Pipe::Forward` 442-464; `engine/src/Desktop/Application.cpp`, `EndWindow`
- **What happens:**
  1. On Exit the engine closes its pipe, waits for the window and ends libtorrent. It holds the engine lock until its process ends.
  2. A start in that time finds the lock held and tries to forward its request.
  3. There is no pipe. `Pipe::Forward` tries for the whole 5 seconds and never looks at the lock again.
  4. It returns `Refused`, and the popup says that TinyTorrent didn't accept the request. The lock has been free for seconds.
- **From the check:** True. I moved it to small: it needs a start within about 1 to 2 seconds after the pipe closes, and Retry in the popup works. The reader's first fix (try the lock once more after the refusal) removes the message but keeps the 5-second wait. The fix below removes both.
- **Fix:**
  1. In `Claim`, before each call of `Forward`, wait up to 5 seconds in steps of 25 ms until one of two things is true: the engine's pipe exists, or `WaitForSingleObject(lock.get(), 0)` returns `WAIT_OBJECT_0` or `WAIT_ABANDONED`.
  2. When the lock is acquired, leave the loop and continue as the new owner. When the pipe exists, forward as today. When neither happens, forward as today, which ends in the present refusal.
  3. Test the pipe with one small function in `Pipe`: `WaitNamedPipeW` succeeds, or its error is not `ERROR_FILE_NOT_FOUND`. A busy pipe exists.
- **Conditions:** An engine that answers and refuses during Exit stays a refusal, as the contract says. `--exit` keeps its wait of 30 seconds. A starting engine holds the lock before its pipe exists and still gets the full time.

### 131. The popup's More and Close buttons have no tooltip
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `engine/src/Desktop/Popup.cpp`, `Popup::SetTooltips` 740-776
- **What happens:** The function adds tooltips for the action buttons, the location and a cut name. More (…) and Close (X) show only an icon and explain nothing.
- **From the check:** True. The owner's button rule says that an icon-only button has an accessible name and a tooltip. The window's own toast has both.
- **Fix:** Add two tools with the bounds `close_` and `more_` and the texts that `Elements` already uses, `notification.close` and `notification.more`. Add More only when `content_.menu` is not empty.
- **Conditions:** The ids of the tools stay consecutive from 0, because the loop that removes them counts on it.

### 132. When Windows cannot add the tray icon at the first try, TinyTorrent runs without an icon
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `engine/src/Desktop/Tray.cpp`: `Tray::Apply` 138-158, `Tray::Update` 160-177; `engine/inc/Desktop/Tray.h`
- **What happens:**
  1. `Add` runs once. The result of `Shell_NotifyIconW(NIM_ADD)` is not kept.
  2. When it fails, each later change sends `NIM_MODIFY`, which fails too, because no icon exists.
  3. Only the message `TaskbarCreated` adds the icon again. A start in the notification area then has no visible sign and no Exit.
- **From the check:** The missing retry is certain. How often `NIM_ADD` fails at sign-in is not proven. Microsoft documents that the call returns FALSE on failure. A bool is not enough, because after Exit's `Remove` the icon must not come back.
- **Fix:**
  1. Keep one small state for the icon: Hidden, Pending or Shown. `Add` sets Pending and tries. Success gives Shown. `Remove` gives Hidden.
  2. In `Update`, try to add again while the state is Pending. `Update` runs every second.
  3. When `NIM_ADD` fails, try `NIM_MODIFY` once, because an add that timed out may have worked. Success of either gives Shown.
  4. Send `NIM_SETVERSION` after each success, as today after an add.
- **Conditions:** After `Remove` the icon does not return. A headless engine shows none. `TaskbarCreated` still adds the icon again.
- **Settled by:** a log line with the result of `NIM_ADD` at sign-in shows how often this happens. The fix is right without it.

### 133. When Setup fails or is cancelled while it copies files, TinyTorrent stays closed, and after an update from Help nobody sees why
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Second opinion:** After a failed copy nobody sees why. It has one cost that this entry does not name.
  - When the person refuses Exit during an update, Setup's own message then also shows, beside the window's message. That is two messages for one refusal. It is better than silence after a failure. This was read in Inno's current source, not in the version that builds the installer.
- **Where:** `installer/Setup.iss`: `[Setup]`, `PrepareToInstall` 858-900, `CurStepChanged` 913-940; `app/src/Shell/Updates.cs` 285; `docs/contracts/architecture.md` 930-932 and 952-953
- **What happens:**
  1. `PrepareToInstall` closes the running engine. Transfers stop.
  2. The person presses Cancel during the copy, or a file cannot be written. Inno allows Cancel then, because the script does not set `AllowCancelDuringInstall`.
  3. Inno removes the files it added but does not bring back the files it replaced. The folder can hold old and new files together.
  4. Only `ssPostInstall` starts the engine, and a failed Setup never reaches it.
  5. The update from Help uses `/SUPPRESSMSGBOXES`, which hides Inno's failure message. The window that could report the exit code is closed by then.
- **From the check:** Confirmed in Inno's source. I moved it to small, because the copy takes a few seconds and a failure in it is rare. The reader's fix (b), starting the engine again in `DeinitializeSetup`, is wrong: the folder can hold files of two releases, and the contract says never to start an engine and window from different releases.
- **Fix:**
  1. Set `AllowCancelDuringInstall=no` in `[Setup]`.
  2. In `Updates.cs` remove `/SUPPRESSMSGBOXES` and keep `/SILENT /NORESTART /OPEN=1`. Inno then shows its own message with the reason, and Try again where that is possible.
  3. Correct the two contract sentences. Inno replaces files in place and stages nothing. A failed download or check leaves the current version running. A Setup that fails while it copies says why and must be run again.
- **Conditions:** A successful Setup starts the engine once. A successful update shows no question. A command line that an administrator writes can still use `/SUPPRESSMSGBOXES`.

### 134. On a PC whose policy blocks scripts, Setup waits a minute, downloads a runtime that is already there, and then refuses to install
- **State:** dropped
- **Second opinion:** It changes how the check starts on every PC, for a policy that almost no home PC has.
  - A hidden `powershell -Command` that runs a script block from an unsigned installer also looks like malware to antivirus programs. I did not test that.
- **Where:** `installer/Requirements.ps1`; `installer/Setup.iss`: `WindowsReady`, `StartWindowsCheck`, `WindowsReadyAtStart` 668-715, `InstallRuntime` 817-824
- **What happens:**
  1. A company sets the execution policy by group policy. This wins over `-ExecutionPolicy Bypass`.
  2. PowerShell does not run the script and ends with code 1.
  3. `Requirements.ps1` uses the same code 1 for "the runtime is missing". Setup reads "blocked" as "missing".
  4. The early check writes no result file, so Setup waits 60 seconds. It downloads the runtime, checks again, gets 1 again and stops.
- **From the check:** I tested the exit code: `powershell.exe -ExecutionPolicy Restricted -File` ends with 1 and writes no result. A new exit code alone would only change the message; such a PC still could not install. I tested a form that runs under the policy Restricted: `-Command` with a script block made from the file's text. It ran, passed its exit code through and wrote its result, also in a folder with an apostrophe in its name. A PC with a real group policy was not tested.
- **Fix:**
  1. Start the check with `{tmp}` as working directory and `-Command "& ([ScriptBlock]::Create((Get-Content -Raw -LiteralPath Requirements.ps1))) <arguments>"` instead of `-File`. Use this form in both places that start it.
  2. In the script read `requirements.json` from the working directory, because `$PSScriptRoot` is empty in this form.
  3. Give "missing" its own exit code, for example 10. Treat each other code except 0 as "the check could not run" (the existing CheckFailed path).
- **Conditions:** A runtime that is really missing is still downloaded. The result file of the early check uses the same codes.

### 135. An update can download Microsoft's runtimes outside the proxy or network adapter that the person chose
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Second opinion:** The second opinion postponed it as rare. It stays, because the owner ruling "Network route" in `docs/contracts/architecture.md` already forbids the bypass. So decision C is not open.
- **Where:** `installer/Setup.iss`, `PrepareToInstall` 866-880; `app/src/Shell/Updates.cs` 285; `docs/contracts/architecture.md` 160-170
- **What happens:**
  1. The person sets a proxy or an adapter, for example a VPN, and starts Help > Update.
  2. TinyTorrent downloads its installer through that route and starts Setup.
  3. When a runtime is missing, Setup downloads it directly.
- **From the check:** True. It is rare: .NET is downloaded only when the release needs a newer .NET than the PC has (the version comes from the published runtime configuration), and the Windows App Runtime only when a release raises it. The owner ruling already says that a request that cannot use the route is not sent, and that telling the person does not allow a bypass.
- **Fix:**
  1. When a proxy or an adapter is set, `Updates.cs` adds one switch to Setup's command line.
  2. With this switch, `PrepareToInstall` downloads nothing. It returns a message that names the missing runtime and says that the person must install it and then update again.
  3. Do item 133 first or together, because `/SUPPRESSMSGBOXES` hides this message.
- **Conditions:** This check runs before the engine is closed, so TinyTorrent keeps running. A first install by hand has no route and still downloads. An update without a missing runtime does not change.
- **Owner decision:** With a proxy or adapter set, may Setup download a missing Microsoft runtime directly? I recommend No, because your ruling says so. The cost: such a person installs the runtime by hand, in the rare release that needs a newer one.

### 136. The Settings action of a message does nothing while a dialog is open, and the message is gone afterwards
- **State:** fixed, challenged and tried in a run
- **Second opinion, this replaces the fix below:** Real and rare. Wait for the dialog in one shared method and use it in `ShowSettings`. Leave `FetchMetadata` as it is.
- **Where:** `MW/Workspace.cs` 58-63 (`RevealTorrents`), 179-182 (`PrepareNavigation`), 223-228 (`ShowSettings`); `Settings/SettingsPage.xaml.cs` 709-713 (`Open`); `Shell/Notifications.cs` 287-302; `Shell/MainViewModel/Notifications.cs` 691-695; `MW/Library.cs` 332-376 (`FetchMetadata`)
- **What happens:**
  1. A dialog is open, for example Add. By an owner ruling, toasts show above an open dialog.
  2. A toast offers Settings, for example "Search limit reached". The person clicks it.
  3. The command removes the toast and asks for Settings. `PrepareNavigation` refuses because a dialog is open, and `Open` ignores the refusal.
  4. Nothing opens and nothing is said. The way to the setting is gone.
  - The same silent refusal meets the notification settings in a toast's More menu, the Settings action for a missing adapter, and Settings chosen in the engine's popup.
- **From the check:** the refusal and the loss are certain from the code. I moved it to small, because it needs a dialog and such a message at the same time. `RevealTorrents` already solves it for Show torrent, so the fix follows an existing pattern.
- **Fix:** move the waiting loop of `RevealTorrents` into a small method, for example `DialogsClosed()`. Await it in `RevealTorrents` and at the start of `ShowSettings`. Then `FetchMetadata` no longer needs its stored target: its handler hides the dialog and calls `ShowSettings`, which waits by itself.
- **Conditions:** the open dialog and its input stay. Without a dialog, `ShowSettings` continues without a delay, as start-up and the Settings links need. A window that closes meanwhile does not navigate; `PrepareNavigation` checks this already.
- **Settled by:** that a toast can really be clicked over a dialog is read from the contract and from `RaiseToasts`. One click in the running app settles it.

### 138. The check rate's icon in the status bar has no tooltip, unlike the move rate beside it
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `MW/Chrome.cs` 218-219; `Shell/MainWindow.xaml` 1307-1322 (`CheckRate`)
- **What happens:** while torrents move, the icon and the number show "Moving torrent files". While torrents are checked, only the number shows its tooltip. The icon, which needs the explanation, shows nothing.
- **From the check:** true. `docs/contracts/ui/feedback.md` says of the move rate "Hovering its icon or rate shows" the description, and that the check rate follows in the same way.
- **Fix:** pass `CheckRate` as the fourth argument of `SetStatus`, and give the `CheckRate` panel `Background="Transparent"`, as `MoveRate` has.
- **Conditions:** the accessible name stays on the label.

### 139. "Show torrents" on the message bar does not open a minimized filter pane
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `Shell/MainViewModel.cs` 540-548 (`ShowErrors`); `Shell/MainViewModel/Finding.cs` 96-104 (`ShowsFilters`), 349
- **What happens:**
  1. The person has minimized the filter pane to its narrow strip.
  2. Torrents stop with an error, and the message bar offers Show torrents. The person clicks it.
  3. The Errors filter is set, but the pane stays a strip. The list is short and nothing in the pane says why.
- **From the check:** true. `docs/contracts/ui/workspace.md` says "Explicit filter links expand the pane to reveal the selected choice". The two other filter links already set `IsFilterOpen = true`.
- **Fix:** in `ShowErrors`, write `IsFilterOpen = true` in place of `ShowsFilters = true`.
- **Conditions:** View > Filters still restores the pane's earlier form.

### 140. The Tab key stops on invisible holders in Settings, in Library and in the inspector
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Second opinion:** Tab stops on things that nobody can see. The list missed a sixth one.
  - `FileHost` in `Torrents/AddDialog.xaml` 424 has no `IsTabStop="False"` either. Fix it in the same edit.
- **Where:** `Settings/SettingsPage.xaml` 653-656 (`SubtitlesContent`), 1886-1891 (`ChildContent`); `Shell/MainWindow.xaml` 759 (`LibraryContent`), 769 (`InspectorContent`); `Shell/InspectorPane.xaml` 649 (`PeerDrawing`)
- **What happens:**
  1. These five are plain `ContentControl` elements that only hold another view.
  2. WinUI makes every control a tab stop unless it is told otherwise, and only a `UserControl` starts without one.
  3. The person presses Tab. The focus lands on the holder, which draws no focus mark, so one key press seems to do nothing.
- **From the check:** true. `3rdParty/microsoft-ui-xaml/src/dxaml/xcp/core/inc/CControl.h` 212 sets the default, and WinUI's own style for `ContentControl` (`themes/generic.xaml` 7145) does not change it. No style and no code in the app sets it for these five. All other holders in Settings already have `IsTabStop="False"`. I added the three places outside Settings, because a keyboard user meets those on the main pages.
- **Fix:** add `IsTabStop="False"` to all five.
- **Conditions:** the controls inside keep their own tab stops.
- **Settled by:** that no focus mark shows is read from the template. One Tab press in the running app settles it, but the fix is right either way.

### 141. Some collapsed groups in Settings do not show their value, although the contract says they do
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Second opinion:** The second opinion wants only the encryption group. All four stay: the contract promises a summary, and the owner does not want to click only to read a value.
- **Where:** `Settings/SettingsPage.xaml` 1412-1417 (`EncryptionSection`), 1250-1254 (Skip files), 1631-1634 (Display updates), 1645-1648 (Memory); `Settings/Editor.cs` 334 (`EncryptionSummary`), 371 (`OnText`); `docs/contracts/ui/settings.md`, "Cards and categories"
- **What happens:** these four closed groups show only their name. Queue, Peer connections, Incoming connections, Checking and others show their present value. The person must open the group to read one value.
- **From the check:** true. The contract says that headers "contain the subject and a configured summary". All four groups are advanced ones, so they show only in Advanced mode. No new text is needed: On, Off, "ms" and "MiB" exist in every language.
- **Fix:** set `Summary="{x:Bind Model.EncryptionSummary, Mode=OneWay}"` on the encryption group. Add three summaries to `Editor`: the skip switch as On or Off, the refresh interval with "ms", and the write buffer with "MiB".
- **Conditions:** a summary reads the confirmed value and shows a dash before the first snapshot, like the others. The value and its unit are formatted as the row shows them.

### 142. After a splitter is dragged past its limit, it moves back before the pointer is on it again
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `app/src/Controls/Splitter.xaml.cs` 60-74 (`DragStarted`, `DragDelta`), 108-119 (`SetValue`). Users: the inspector's splitter, the peers splitter, the Add dialog's splitter.
- **What happens:**
  1. The person drags a splitter to its limit and 100 DIPs further. It stops at the limit, which is right.
  2. The person moves back by 1 DIP. The splitter moves at once, while the pointer is still 99 DIPs away.
  3. For the rest of the drag the splitter stays 100 DIPs from the pointer.
- **From the check:** true. WinUI's `Thumb::OnPointerMoved` (`Thumb_Partial.cpp`) gives the change since the last pointer position and knows nothing of our limit. `SetValue` limits `_value`, and the next change starts from the limited value. No comment or contract asks for this. Every person who drags past a limit meets it, but the harm is small.
- **Fix:** add `private double _dragValue;`. In `DragStarted` set `_dragValue = _value`. In `DragDelta` subtract the change from `_dragValue`, then call `SetValue(_dragValue, commit: false)`.
- **Conditions:** a cancelled drag returns to `_startValue`. `ValueCommitted` still carries the value from before the drag, because `MainWindow.OnSplitCommitted` restores it after a collapse. Arrow keys still start from `_value`. A host that calls `SetBounds` during a drag changes `_value` only; the next drag event sets it again from `_dragValue`, inside the new limits.

### 143. When the window is closed, a move that failed is titled "Transfer needs attention" instead of "Files not moved"
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Second opinion, this replaces the fix below:** Real. A smaller fix is enough.
  - In the last branch of `Toasts::Message`, every other Error code takes the title `move_failed`. I checked the places that create an Error notice: `Alerts.cpp` 381, 393, 423, 436 and `Move.cpp` 313, 602, 1213, 1215. `Problem.cpp` needs no new list.
- **Where:** `engine/src/Desktop/Toasts.cpp` 450-457 (`Toasts::Message`); `engine/src/Problem.cpp` 74-79 (`Problem::IsStorage`) and `engine/inc/Problem.h`; `notification.error` in the six files of `engine/src/Resources`
- **What happens:**
  1. The person closes the window. A move that they asked for fails, for example because the destination is not available.
  2. The engine shows its popup. Its title is "Transfer needs attention".
  3. With the window open, the same failure has the title "Files not moved".
- **From the check:** true. `docs/contracts/ui/feedback.md` 327 names three titles (Torrent stopped, Files not moved, Files not deleted) and says that the popup shows this notice while the window is closed. "Transfer needs attention" is in no contract. I followed every call that creates an `Error` notice (`Alerts.cpp` 393, 423, 436; `Move.cpp` 313, 602, 1213, 1215). The codes that reach this branch are the storage codes, `alias_conflict`, or a move's code. So "not one of the seven codes" always means a failed move, and the title is right. The code for a state file that cannot be saved (`storage_failed`, `checkpoint_failed`) does not reach a notice.
  - The reader's change in the app is dropped. `ErrorText` in `Torrent.cs` answers another question than `ProblemTitle`: how to put the details-pane line together. It shows the right words today. With the reader's change, a stalled drive would lose the folder at the end of its line, because the shared path does not print the detail (`Turns.cpp` 115 sends the folder as the detail).
- **Fix:**
  1. In `Problem.cpp`, put the six storage kinds in one `constexpr` array. `IsStorage` looks in it.
  2. Add `bool StopsTorrent(std::string_view code)` beside `ToString(ProblemKind)`. It is true for the code of a kind in that array and for `alias_conflict`.
  3. In `Toasts::Message`, for `ToastKind::Error`, the title is `torrent_stopped` when `StopsTorrent(toast.code)` is true, else `move_failed`. Other kinds keep `ToString(toast.kind)`.
  4. Delete `notification.error` from the six engine catalogues.
- **Conditions:** the branches above in `Toasts::Message` (location, missing files, several torrents, recovery) keep their titles. `IsStorage` stays a comparison of kinds, because it runs for each torrent at every turn of the engine. The app keeps its own list, because it is another program. Do item 189 in the same change, or the popup repeats its new title in its text.

### 144. After a move fails because the original folder cannot be reached, the details pane says only "This torrent needs attention"
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `app/src/Torrents/Torrent.cs`, `ErrorText`, line 250; group `torrent_errors` in the six files of `app/src/Resources`
- **What happens:**
  1. The person moves a torrent whose drive or share has gone away.
  2. The engine ends the move with `move_source_unavailable` and keeps the problem on the torrent.
  3. The toast gives the reason, but it goes away. The line that stays in the details pane says "This torrent needs attention · D:\". It names neither the move nor the reason. The row gives a screen reader the same text.
- **From the check:** true. `ErrorText` finds no text for this code in `torrent_errors` and falls back to `unknown`. `EndMove` (`engine/src/Engine/Move.cpp` 1190-1216) keeps the problem in `moveError` for a move that the person or the final folder started. I compared all 17 names in `ToString(ProblemKind)` with the texts: only this one has none. `docs/contracts/ui/feedback.md` (about 463-473) asks for outcome and cause on one line, and says that move refusals name the move. `move_destination_unavailable` has a text through the special case in line 250, but that text does not name the move either.
- **Fix:**
  1. Add two keys to `torrent_errors` in all six catalogues. The reader wanted to take the beginning from `torrent_errors.move_failed`. In Spanish and Portuguese that is a whole sentence, so take the beginning that `torrent_errors.destination_exists` already uses:

     | Language | `move_source_unavailable` | `move_destination_unavailable` |
     | --- | --- | --- |
     | en | Move failed: The original folder can't be reached. | Move failed: Destination unavailable. Choose another folder. |
     | es | Movimiento fallido: No se puede acceder a la carpeta original. | Movimiento fallido: Destino no disponible. Elige otra carpeta. |
     | fr | Échec du déplacement : Le dossier d’origine est inaccessible. | Échec du déplacement : Destination indisponible. Choisissez un autre dossier. |
     | nl | Verplaatsen mislukt: De oorspronkelijke map is onbereikbaar. | Verplaatsen mislukt: Doelmap niet beschikbaar. Kies een andere map. |
     | pt | Falha ao mover: A pasta original está inacessível. | Falha ao mover: Destino indisponível. Escolha outra pasta. |
     | zh | 移动失败：原文件夹无法访问。 | 移动失败：目标位置不可用。请选择其他文件夹。 |

  2. In line 250 delete the special case: `var message = strings.Find("torrent_errors", ErrorCode) ?? strings.Get("torrent_errors", "unknown");`
- **Conditions:** the two keys in `errors` stay, because toasts and message bars show them under a title that names the move. The folder still follows after " · ". This does not touch item 143: my verdict there changes only the engine and leaves `ErrorText` alone, so the two changes are independent.

### 145. The Ratio column can show ∞, or a number far above the seeding limit, while the torrent keeps seeding
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `app/src/Torrents/Torrent.cs`, `Ratio` 51-56, `RatioText` 270-273, the table of notices 423-424; `engine/src/Engine/Policy.cpp`, `ReachedSeedLimit`, 574-576; `docs/contracts/engine/settings.md` 107
- **What happens:**
  1. The person adds a torrent whose 10 GB are already on the disk. The engine checks the files and seeds. Downloaded stays 0.
  2. After the first upload the column shows ∞, because the window divides uploaded by downloaded.
  3. The limit "Stop at ratio" is 2. The engine divides by the greater of downloaded and verified bytes, so it stops after 20 GB. Until then the person sees ∞, a limit of 2, and a torrent that does not stop.
  4. With two thirds of the files already there, the torrent stops when the column says about 6.00.
- **From the check:** true. `settings.md` 107 states the engine's rule. No contract states another formula for the column, and no comment defends ∞. A double-click on the ratio opens the ratio limit (`docs/contracts/ui/torrents.md` 812), so the person must be able to compare the two numbers. The limit is right. Only files that did not come through TinyTorrent cause it.
- **Fix:**
  1. Add `private long RatioBase => Math.Max(Downloaded, Completed);` with a short comment: the engine's ratio limit divides by the same number.
  2. `Ratio => RatioBase == 0 ? 0 : (double)Uploaded / RatioBase`.
  3. `RatioText => Ratio.ToString(RatioBase == 0 ? "N0" : "N2", CultureInfo.CurrentCulture)`. The ∞ case goes. The reader's test `Ratio == 0` is wrong: it would change "0.00" to "0" for every download that has not uploaded yet.
  4. Add `Fields.Completed` to the notices of `Ratio` and `RatioText`.
  5. In `settings.md` 107 add that the Ratio column uses the same denominator.
- **Conditions:** sorting keeps using `Ratio`. The texts Downloaded and Uploaded stay. The engine counts all verified bytes and `Completed` counts only the wanted ones (`Torrent.cpp` 470), so the two can differ a little when files are skipped; a new field in the pipe is not worth that. The ∞ of the time left (`Strings.cs` 377) is another thing and stays.

### 146. Selecting a third torrent moves the person from General to Peers, but selecting the second does not
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Second opinion, this replaces the fix below:** It changes a documented rule, so the owner decides. Step 2 of the fix must go.
  - `docs/contracts/ui/torrents.md` 750-752 says that such a change of scope selects Peers. `CaptureConnections.cs` 99 requires Peers after Back, so step 2 (`RestoreMap`) makes that check fail. If the owner says yes: delete only the two lines in `RefreshScope` and correct the contract.
  - Without step 2 of the fix above.
- **Where:** `app/src/Shell/Inspector.cs`, `RefreshScope` 904-917 (lines 911-912); `app/src/Shell/MainWindow/Connections.cs`, `RestoreMap` 103-106; `app/src/Shell/Inspector/Peers.cs` 398-399; `docs/contracts/ui/torrents.md` 751-752
- **What happens:**
  1. General shows torrent A. Ctrl+click on B: the section stays General and the pane says that 2 torrents are selected.
  2. Ctrl+click on C: the section changes to Peers.
  3. Click on A alone: the pane shows Peers. General is lost.
- **From the check:** True. The second torrent goes through `Show(null)`, which keeps the section. The third goes through `RefreshScope`, which changes it. The contract holds both rules: lines 76-78 say that the pane shows how many are selected, and line 752 says that Peers is selected. Both sentences come from one commit (44a64ba5), so neither is a later decision. Keeping the section is right, because the person did not choose another one.
- **Fix:**
  1. Delete lines 911-912 in `RefreshScope`. No extra condition in `FollowSelection` is needed. With General and no single torrent, `IsAvailable` is false, so `RefreshScope` reads nothing and only refreshes the count.
  2. In `RestoreMap`, use `saved.Section` and delete the fallback to Peers, for the same reason: Back from the map must return to the view that the person left.
  3. Make `HasContent` return `CanShow(_section)`, because it is the same expression.
  4. In the contract, replace "leaving one of them for an aggregate scope selects Peers" with "the chosen section stays, and the pane shows how many torrents are selected".
- **Conditions:** Peers and Speed read again when the selection changes. Ctrl+M and Ctrl+Shift+M still open Peers, because they pass that section. A chosen map scope stays.

### 147. An unfinished torrent, peer or file can show 100.0%
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `app/src/Torrents/Torrent.cs` 260; `app/src/Torrents/Peer.cs` 31-34; `app/src/Controls/FileSelection.cs` 809-811; new method in `app/src/Shared/Strings.cs`
- **What happens:** `ToString("P1")` rounds to the nearest 0.1%. A torrent of 4.2 GB that misses one piece of 2 MB is at 99.952% and shows "100.0%" beside the status Downloading. If the last piece does not arrive, this stays.
- **From the check:** True. A finished item is exactly 1: libtorrent gives 1,000,000 parts per million, and the engine and the app divide it exactly. So "below 1" means unfinished.
- **Fix:** Do not round down every value. Limit only the unfinished ones, so binary fractions cannot cause an error. Add to `Strings`: `internal static string Percent(double progress) => (progress < 1 ? Math.Min(progress, .999) : progress).ToString("P1", CultureInfo.CurrentCulture);`. Use it in the three places.
- **Conditions:** Exactly 1 shows 100.0%. All values below 99.9% look as now. The format follows the region.

### 148. A click on an inspector tab marks the old tab again for at least one frame
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `app/src/Shell/InspectorPane.xaml.cs`, `OnSection` 384-402
- **What happens:**
  1. The person clicks Files while General shows. The control selects Files and calls `OnSection`.
  2. `OnSection` calls `Refresh()`, which selects General again, because the model still says General.
  3. Then the model changes. The pane hears of it only after the next frame, and selects Files again.
- **From the check:** The order is certain. The first `Refresh()` is needed only while leaving is not decided or was refused. The reader's fix has a fault: when `Navigate` waits for a save, the new tab would stay marked over the old content for the whole wait.
- **Fix:**
  ```
  var navigation = Model.Navigate(section);
  // The old tab stays marked while an unfinished edit decides whether the person can leave.
  if (Model.Section != section)
      Refresh();
  await navigation;
  ```
  Without an edit, `Depart` ends at once, so the section has already changed and nothing marks the old tab.
- **Conditions:** With an unsaved tracker edit that cannot be saved, the old tab is selected again. `_refreshing` still stops the second selection event.
- **Settled by:** how visible it is needs a slow-motion recording of one click. The fix is right without it.

### 150. A place that has no arc, or a peer's role, makes the map record its glow and draw everything again
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `app/src/Torrents/MapArcs.cs`, `Arrange` 163-174, `Change` 177-190, `Arranged` 803-828; `docs/contracts/peer-location.md`, the paragraph "The map's picture is drawn again only when"
- **What happens:**
  1. `Arrange` compares seven facts of each destination. A difference counts as "what the routes draw changed".
  2. The arcs draw only three things: which routes have an arc, their order, and their direction, which sets the colour.
  3. So a new place without traffic, or the first seed at a place, makes the worker draw land and arcs again for the same pixels. A torrent that learns addresses can cause this often.
  4. `Change` also counts estimated destinations without an arc. That can start a fade of up to 16 drawings that shows nothing new.
- **From the check:** True. No drawing code reads a role. The shading of an estimated country has its own list and its own strength in `MapLand.Arrange` and `MapLand.Change`, so it does not depend on this code.
- **Fix:**
  1. Keep in `_arranged` only the routes in `_shown`, in route order, as `(DestinationKey Key, bool Downloads)`. Remove the record `Arranged`.
  2. In `Change`, count only routes in `_shown`, and correct its summary.
  3. In the contract, take "role kinds" out of the list of what draws the picture again.
- **Conditions:** A new or lost arc, a changed order and a changed direction still draw. A new place without an arc still gets its marker, through the publication without a drawing. `CapturePeers.cs` 554-556 expects `_arrangement` to change; the direction in that test changes, so it still does.
- Do together with item 127 (the same contract sentence).

### 151. A file name that holds the picture size 1920x1080 is read as a movie from 1920, so Library never identifies it
- **State:** fixed, challenged and tried in a run
- **Second opinion, this replaces the fix below:** Same change as 118. In `Technical()` use `[0-9]{3,4}(?:[x×]| [x×] )[0-9]{3,4}`. I looked at this item because it had no second look: it is real.
- **Where:** `app/src/Shared/FileName.cs`, patterns `Year()` and `Technical()`
- **What happens:**
  1. The name is `Akira (1920x1080 Blu-Ray FLAC).mkv` or `Ponyo.1920x1080.2008.mkv`. Many anime releases use this form.
  2. The pattern for the year refuses only a digit after the number. So it takes 1920 from 1920x1080 as the year.
  3. `Confidence` gives 0 for every result, because its year is not 1920. The subtitle suppliers refuse the right movie too.
- **From the check:** Proven with the patterns of the file: both names give the year 1920. A name with the real year first (`Movie.2012.1920x1080`) works.
- **Fix:** Do it with item 118. The pattern there already refuses a number that belongs to a picture size, on both sides of the `x`. Add `[0-9]{3,4}x[0-9]{3,4}` to the list in `Technical()`, so that the title still ends before the size.
- **Conditions:** `Akira (1920x1080 ...)` gives the title "Akira" without a year. `Ponyo.1920x1080.2008` gives 2008. The episode form `1x02` does not change, because it has one or two digits before the `x`.

### 152. The dialog for a provider's API key opens with focus on Save, not in the key field
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `app/src/Shared/Dialog.cs`, `Dialog.Field` 448-468; seen in `app/src/Shared/AccountDialog.xaml` 24
- **What happens:** The person opens the dialog to enter a key. The only text field is a `PasswordBox`. `Field` knows only `AutoSuggestBox` and `TextBox`, so focus goes to Save, and a pasted key goes nowhere.
- **From the check:** True. `docs/contracts/ui.md` 361-363 asks for the first text box that leaves Enter and Escape to the dialog, and a `PasswordBox` does. Nothing in the code or the contract gives a reason to leave it out.
- **Fix:** Beside the `TextBox` case, add `if (parent is PasswordBox { IsTabStop: true } secret) return secret;`.
- **Conditions:** With the built-in key in use, the field is disabled, and the first test in `Field` skips it. The OpenSubtitles and proxy dialogs have a `TextBox` first and do not change.

### 153. The status of waiting work shows only a clock time, also when the retry is tomorrow
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `app/src/Shared/WorkStatus.xaml.cs` 155-156; `work.retry_at` in the six app catalogues, line 58
- **What happens:** An allowance is used up at 14:00 and renews at 10:00 the next day. The work status says "retry at 10:00". The Library message and the subtitle Settings add the date for the same wait.
- **From the check:** True. `Strings.Resumption` (409-413) is the owner of this rule, and five other places use it. A wait can last 24 hours. The other two `retry_at` messages in each language already take a text with a date after the same words, so the grammar is settled.
- **Fix:** Pass `text.Resumption(retry)` in place of `retry.ToLocalTime()`, and change `{1:t}` to `{1}` in the six catalogues.
- **Conditions:** A retry today still shows only the time.

### 155. Abandoning a move on one drive leaves its empty folders at the destination
- **State:** fixed, challenged and tried in a run
- **Where:** `engine/src/Engine/Returns.cpp`, `GiveBack` 161-203; the folder part of `Erase` in `engine/src/Engine/Removal.cpp` 625-664
- **What happens:**
  1. A move within one drive renames files into `D:\new\Show\Season 1`. Exit or a crash cuts it off.
  2. The person abandons it. `GiveBack` renames the files back.
  3. Only `Erase(copies, ...)` removes empty folders, and it looks only at the folders of the files it gets. A renamed file is not in `copies`.
  4. `D:\new\Show\Season 1` stays, empty.
- **From the check:** true. The contract says "folders it left empty go" (files.md, Unfinished tasks), and an undo without a restart does remove them (`Placement::Undo`).
- **Fix:** move the folder part of `Erase` into its own function that takes files and roots. `Erase` calls it, and `GiveBack` calls it with every `file.destination` after its renames.
- **Conditions:** the destination folder itself, links, and folders that still hold something stay, as now. A give-back that Exit stopped removes them when it continues.

### 156. A magnet link whose name is not UTF-8 can block later additions, end the engine, or stop a removal
- **State:** fixed, challenged and tried in a run
- **Where:** `engine/src/Engine/Previews.cpp`, `Inspect` 199; `engine/src/Engine/Session.cpp`, `Restore` 289; `engine/src/Engine.cpp`, `MagnetName` 36-49 (the only place with the check); `engine/src/Desktop/Application.cpp`, `FinishSource` 810-833; `engine/src/Changes.cpp` 56
- **What happens:** a link can carry a name in an old code page, such as `dn=Canci%F3n`. libtorrent only decodes the percent signs. The torrent keeps the raw bytes as its name until its metadata arrives.
  1. The person turned "Added" notices on and turned the Add dialog off for magnets. The addition ends, and `FinishSource` builds the popup from the raw name. `Wide` throws.
  2. The lines after it never run, so `adding_` stays true. Every later link or file that the person opens for direct addition does nothing until the engine restarts.
  3. When the "Adding" popup was already closed, the notice waits, and `Tick` throws later. The engine then ends as in item 111.
  4. When the person removes this magnet with its files, together with another torrent that has files, the saved task holds the raw name. `dump()` refuses it, so the whole removal fails with a storage error.
- **From the check:**
  - True for steps 1 to 3. `notify_added` is off by default and the Add dialog is on by default, so both must be changed, and the link must be old or odd. That is why this is small and not serious, although the effect is bad.
  - The first reader says that such a magnet cannot be removed with its files. That is wrong for a magnet alone: a task without files is not saved (`Tasks.cpp` 181). It is right only in a group with a torrent that has files (step 4).
  - With default settings one path remains: a problem notice about such a magnet before its metadata. It is very rare.
- **Fix:** check the name once, where it enters.
  1. Put the UTF-8 test of `MagnetName` into one small function that clears a name that is not UTF-8.
  2. Call it in `Inspect` after `lt::parse_magnet_uri`, in `Restore` for the parameters of a resume file, and in `MagnetName`.
- **Conditions:** the torrent then shows its hash, as a magnet without a name does. Names from metadata need nothing, because libtorrent repairs them. `Restore` needs the call because an earlier version can have saved such a name. libtorrent's own status then holds the cleaned name too, because it gets the same parameters.

### 157. Loading many torrents compares each one with every other one, and builds their hash texts each time
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `engine/src/Engine/Session.cpp`, `RestorePending` 299-329 and `SharesIdentity` 362-373
- **What happens:** at start, `SharesIdentity` walks all torrents for each torrent that waits and builds the hash texts of each one. While a drive is busy with a continued deletion, this repeats each second for the torrents there.
- **From the check:**
  - True. It matters only for lists of thousands.
  - The reader's map from a hash to "the first torrent that has it" can be wrong in the middle of a pass. When libtorrent refuses the first torrent, the second one may be added. A map built before that would mark the second one as a conflict, and that mark stays.
- **Fix:** count each hash over all torrents once for each pass, and only when a torrent waits. Call `SharesIdentity` only when one of the torrent's hashes was counted more than once. The rule itself stays in `SharesIdentity`, and the order of the tests stays.
- **Conditions:** count each torrent's hashes once (`Hashes()` already leaves out repeats). `Refuses` calls `SharesIdentity` as today.

### 159. The window loses its connection each time it opens the files of a torrent with 31 or more nested folders
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `app/src/Shared/Engine/PipeClient.cs`, `ReadPooled` 706; `engine/src/Tree.cpp`, `Open` 235-267 and `Describe` 476-518
- **What happens:**
  1. A torrent holds a path of 31 or more folders. libtorrent accepts 100. A normal torrent does not do this; a hostile one can.
  2. The person opens it in the Add dialog or opens its Files tab. The engine sends all levels at once.
  3. Each folder level adds two levels of JSON. `JsonDocument.Parse` stops at 64 levels and throws.
  4. The exception ends `Receive`, so the window drops the connection, and the Add dialog loses its preview. It happens again at each try.
- **From the check:** true. `Receive` handles only closed connections and passes every other exception on. libtorrent's limit is `max_directory_depth = 100` in `torrent_info.hpp` 104.
- **Fix:** `JsonDocument.Parse(message, new JsonDocumentOptions { MaxDepth = 256 })`, with a comment: 100 folders, libtorrent's limit, need about 205 levels.
- **Conditions:** the limit of the frame size stays the real bound.

### 160. Opening the Remove dialog throws away what the engine has just read about the selected torrents
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `engine/src/Engine/Commands.cpp`, `Command::FileScope` and `Command::DeletionPreview` 732-762, `Act` 974-1006; `engine/src/Engine/Detail.cpp`, `Invalidate` 495-530
- **What happens:**
  1. Both commands only read, but they go through `Act`, which was made for commands that change a torrent.
  2. `Act` always calls `Invalidate` for each torrent. That clears the inspector's facts, asks libtorrent for all of them again and raises `generation`.
  3. A read of the file names that runs at that moment is thrown away (`Files.cpp` 559) and must run again. Until then the dialog's `kept_files` is null.
- **From the check:** true. Nothing depends on that invalidation. The person loses at most a moment.
- **Fix:** take the check of the ids and the queueing out of `Act` into one function. `Act` calls it and adds the invalidation. The two read commands call it directly and do their reading in the action.
- **Conditions:** both commands still wait for the changes queued before them, and refuse an empty, repeated or removed id with the same codes.

### 161. While the General tab of a large torrent is open, the engine walks every file path each second to find the top folder
- **State:** dropped. Refused earlier as GitHub issue 505, closed on 8 November 2026: it "names no measured delay or memory cost that a person sees". Nothing was measured since.
- **Where:** `engine/src/Torrent.cpp`, `Folder` 114-141; called from `engine/src/View.cpp`, `DescribeGeneral` 360, and `engine/src/Engine/Files.cpp` 1449
- **What happens:** `Folder` stops early only when the files share no top folder, so for a normal torrent it walks all of them. For each file it makes a UTF-8 path, a UTF-16 copy and a `std::filesystem::path`, on the engine thread, at each refresh.
- **From the check:** true. With some hundred files nobody notices it. The reader's 0.1 second is an estimate for 50,000 files.
- **Fix:** compare the text before the first `/` of the UTF-8 path that `VisitContent` gives, and convert only the result.
- **Conditions:** one file still gives its parent folder. Files without a shared folder still give the save folder. Padding files still do not count. Compare the bytes exactly, as `std::filesystem::path` does today.

### 164. A recording of 24 hours or more shows a wrong duration
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `app/src/Library/Browser.cs`, `LibraryRow.Duration` (1468-1471). The Inspector's music details show the same property.
- **What happens:** an audiobook of 30 hours in one file shows "6:00:00", because the format `h\:mm\:ss` drops the days.
- **From the check:** true. I ran the format with 30 hours and got "6:00:00". The sort uses the seconds and is correct.
- **Fix:** keep the `TimeSpan` in a variable `time` and return `$"{(long)time.TotalHours}:{time:mm\\:ss}"`.
- **Conditions:** durations under 24 hours look the same as now.

### 165. After Erase metadata, the Inspector still shows the failure of an earlier refresh
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `app/src/Library/Browser.cs`, the `EraseMetadata` command (426-457); compare `SaveMetadata` (654-672)
- **What happens:**
  1. Refresh metadata fails, and the Inspector shows the failure with Retry.
  2. The person selects Erase metadata. The information goes away.
  3. The failure stays until another file is selected. Its Retry is disabled, because there is no metadata to refresh.
- **From the check:** true. `_outcome` is cleared only by `ReadDetail` for another file, by a new refresh and by `SaveMetadata`. The result "no match" of a refresh stays in the same way. `SaveMetadata` clears it on purpose, with a comment that also fits erasing.
- **Fix:** in the `try` block, after `store.EraseMetadata` returned no failure: if `Selected` is one of `entries` (compare `EntryId`), set `_outcome = null` and call `ShowInformation()`.
- **Conditions:** a failure of the erase itself is still reported. If the person selected another file meanwhile, its outcome stays.

### 166. A refusal in "Download subtitle" does not reach Settings, which still says that access works
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `Acquisition/Acquire.cs`, the two catch blocks of `Acquire` (285-301) and the supplier call in `Download` (508-512); `Acquisition/Lookup.cs`, the call of `supplier.Candidates`
- **What happens:**
  1. Settings shows that access was checked.
  2. The key or login stops working. The person sees the refusal in the "Download subtitle" dialog.
  3. Only the background job records a refusal. The dialog calls the same two methods but records only a success.
  4. Settings still says that access works, until a background job or Check meets the refusal.
- **From the check:** true. `docs/contracts/subtitles/configuration.md` says: "Refused access returns it to Not checked." The fix loses no case. A block of the kind `Attention` comes only from sending a request, never from `policy.Read` of one question, so both kinds of refusal pass the two supplier calls. A network failure in the dialog adds no message bar, because the bar does not show network failures.
- **Fix:** add one private method in `Acquisition` that runs a supplier call and records its failure: for a `SubtitleException` it calls `Answered(error.Reason)`, for a `RequestBlockedException` with `Block.Kind` `Attention` it calls `Answered(SubtitleFailure.Authentication)`, and it throws again. Use it for `supplier.Candidates` in `Lookup` and for the supplier's `Download` in `Download`. Remove both `Answered` calls from the catch blocks of `Acquire`.
- **Conditions:** `Check` keeps its own recording, because it can check values that are not saved. A success is still recorded where it is now, in `Lookup` only after a new answer. The catch in `Download` for a file with a wrong format still records `Unusable`.

### 167. After a change of the interface language, the box "Additional automatic matches" keeps its text in the old language
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `Settings.cs`, `RefreshText`, the loop over `_extras.Items` (345-351)
- **What happens:**
  1. The person opens the Subtitles card, changes the display language, and returns.
  2. All texts are in the new language, except the text in this closed box.
- **From the check:** true. A closed `ComboBox` copies the item's content when the item is selected (`3rdParty/microsoft-ui-xaml`, `ComboBox_Partial.cpp`, about 1090-1105). `SettingsPage.BindText` selects its own boxes again for this reason, but only in rows with a `Setting`, and before the subtitle card is refreshed. I removed the dialog part: `ChoiceDialog` is modal, so the person cannot change the language while it is open. The new item list is not needed either.
- **Fix:** use the pattern that `SettingsPage` already has. In `RefreshText`, around the loop: set `_refreshing = true`, keep `_extras.SelectedItem`, set it to null, change the texts, select the kept item again, and set `_refreshing = false`.
- **Conditions:** the reselection saves nothing, because the `SelectionChanged` handler of `_extras` returns while `_refreshing` is true.

### 169. A subtitle in Tagalog, Kurdish and some rarer languages is not recognised by its file name
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Second opinion, this replaces the fix below:** Real, but the proposed loop breaks other names.
  - The loop also adds words such as "an" and "ext". Then `Movie.ext.en.srt`, which is English today, is not recognised. Add four rows to the list in `Languages()` instead: Tagalog, Kurdish, Cantonese and Dari (prs).
- **Where:** `SubtitleFile.cs`, `Languages` (182-232)
- **What happens:**
  1. The table of language names comes from .NET's list. That list has no entry for some languages that the suppliers offer, such as `tl`, `ku`, `yue` and `prs`.
  2. A torrent brings `Movie.tl.srt`. The app does not know the name, so it asks Windows to detect the language from the text. For Tagalog, Windows gives no answer, and Library shows no subtitle.
  3. The app's own `Movie.ku.srt` has the same problem. A wrong detection can record it a second time under another language.
- **From the check:** true. .NET can still build each of these languages from its tag; I tested all 13. It also knows most three-letter codes and English names, such as `tgl` and "Tagalog", which torrents use too. The reader's fix adds only the tag. Some of the three-letter codes are empty (`azb`, `prs`, `cnr`, `tok`, `syl`), and an empty name must not enter the table, because then `Movie.srt` would count as that language.
- **Fix:** at the end of `Languages`, for each tag of `Supplier.AllLanguages`, take `CultureInfo.GetCultureInfo(tag)`. Add the tag, `ThreeLetterISOLanguageName` and `EnglishName` with `names.TryAdd(name, tag)`, and skip an empty name.
- **Conditions:** use `TryAdd` and add these last, so a name that .NET lists keeps its present meaning.

### 170. A start that failed can still block a second start while its message is open
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `engine/src/Main.cpp`, the two handlers in `wWinMain` 340-350
- **What happens:**
  1. The comment says that another launch can start while this one waits for the person.
  2. `lock.reset()` only closes the handle. A mutex stays owned while another process also has it open.
  3. A second launch inside `Claim` has it open. It sees the lock as held, waits 5 seconds and shows a second popup.
- **From the check:** True by the documented rules of a Windows mutex, and against the code's own comment. It needs two starts at almost the same time while the first fails, so it is rare. A helper function is not needed.
- **Fix:** In both handlers write `ReleaseMutex(lock.get());` before `lock.reset();`. The call does no harm on an empty handle, so no `if` is needed.
- **Conditions:** `ReleaseMutex` must run on the thread that acquired the lock. Both handlers do.

### 171. In the "Exit TinyTorrent?" popup, a click on More does not close its open menu; the menu closes and opens again
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `engine/src/Desktop/Popup.cpp`: `WM_LBUTTONDOWN` about 1199-1216, `Popup::Run` about 950-961; `engine/src/Desktop/MoreMenu.cpp`, `WM_ACTIVATE` about 307-313
- **What happens:**
  1. The menu is open and active. The person presses More again.
  2. The press activates the popup. The menu loses the activation and posts itself `WM_CLOSE`.
  3. The menu closes before the release. The release runs `Run(More)`, finds no open menu and opens it.
- **From the check:** The order of the messages is confirmed by reading, not by a run. Only popups that take the focus have this fault. In toasts the toggle works.
- **Fix:** In `WM_LBUTTONDOWN`, when the target is More and `menu_.IsOpen()`, call `menu_.Close()` and take no press. The posted `WM_CLOSE` has not run at that moment, so the test still sees the open menu.
- **Conditions:** A click on More with a closed menu still opens it on release. A click elsewhere still closes the menu. Accessibility still uses the toggle in `Run`.

### 172. On an ARM64 PC that has only the ARM64 .NET, Setup says that .NET is present, and the window then cannot open
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `installer/Setup.iss`, `DotNetReady` 633-665, the fallback at 645-647
- **What happens:**
  1. Setup runs on Windows on ARM64, because `x64compatible` allows it.
  2. When the registry names no x64 .NET, Setup looks in `{commonpf64}\dotnet`. On ARM64 this folder holds the ARM64 runtime.
  3. Setup finds the version and installs nothing. The x64 window finds no runtime.
- **From the check:** Microsoft documents `C:\Program Files\dotnet\x64` as the x64 place on ARM64. Not run on ARM64.
- **Fix:** When `IsArm64`, use `{commonpf64}\dotnet\x64` in the fallback.
- **Conditions:** x64 PCs keep the present folder. The registry still comes first.

### 173. `/COMPONENTS` on an upgrade has no effect
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `installer/Setup.iss`: `InitializeWizard` 761-766, `SaveChoices` 591-593
- **What happens:**
  1. Inno selects the custom type for `/COMPONENTS` before the script runs.
  2. `InitializeWizard` changes the texts of the types and sets `TypesCombo.ItemIndex := 0`, which means "keep my choices".
  3. `SaveChoices` sees that type and writes nothing.
- **From the check:** Confirmed in Inno's source (`Setup.WizardForm.pas` 1149-1156 runs in the constructor). `docs/contracts/architecture.md` 890-891 promises that the switch works.
- **Fix:** Save `TypesCombo.ItemIndex` before the texts change, and set it back after.
- **Conditions:** An upgrade without the switch still opens on "keep my choices".

### 174. A damaged TinyTorrent.exe makes TinyTorrent impossible to uninstall
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Second opinion, this replaces the fix below:** Real. The proposed line causes a regression.
  - `Result := not EngineRunning` also blocks the uninstall when the installed program file is missing and another TinyTorrent copy runs. Today that case works. Use `Result := not FileExists(Filename) or not EngineRunning`.
- **Where:** `installer/Setup.iss`, `StopEngine` 844-848
- **What happens:**
  1. `TinyTorrent.exe` exists but cannot start.
  2. In the uninstaller `StopEngine` then returns `not FileExists(Filename)`, which is False.
  3. The uninstall says that TinyTorrent could not be closed and stops, although nothing runs.
- **From the check:** I corrected the title. Only the uninstall is blocked. Setup over the damaged file works, because it uses the engine in its own package.
- **Fix:** In the `IsUninstaller` branch write `Result := not EngineRunning;`.
- **Conditions:** A running engine that refused Exit still stops the uninstall. This stays right when item 116 moves the call.

### 175. Escape during a drag of the full-window connections map leaves the map instead of only cancelling the drag
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `Shell/MainWindow.cs` 397; `MW/Connections.cs` 140-154 (`OnMapKey`); `Torrents/PeerMap/Navigation.cs` 248-338 (`OnKey`), 326-333; `Torrents/PeerMap.xaml.cs` 632-634
- **What happens:**
  1. The person opens the map with Ctrl+Shift+M and drags it.
  2. They press Escape. The map goes back to the view from before the drag and marks the key as handled.
  3. The window listens also to handled keys, so it runs `GoBack()` as well. The map closes.
  4. The same happens when Escape clears a chosen place: one press clears the choice and leaves the map.
- **From the check:** true. `docs/contracts/peer-location.md` 712 gives Escape two separate jobs inside the map: cancel the drag, and otherwise clear the selection. Neither job is useful when the map closes at the same press. The reader's condition needs a correction. The reader counts a "marked place" as something to clear, but `_pointed` is also set by simply moving the pointer over a place. If that counted, Escape would not leave the map while the pointer rests on a place.
- **Fix:** in `PeerMap.OnKey`, handle Escape only when there is a drag to cancel, a chosen place (`_selected`) or selected peers (`_selectedPeers`) to clear. Otherwise leave the key unhandled. Register `OnMapKey` with `Root.KeyDown += OnMapKey`, as `OnQueueKey` is. Add half a sentence at `docs/contracts/ui/torrents.md` 770: Escape first clears a drag or a choice in the map.
- **Conditions:** Escape with nothing to clear leaves the map, with the focus on the map, on Back, or with the pointer over a place. Escape still clears the arrow-key inspection, which always comes with a choice. Alt+Left and Back leave at once.

### 176. Ctrl+click on the current torrent filter removes its highlight while the filter stays on
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `MW/Workspace.cs` 492-496 (`OnFilterChanged`); `Shell/MainWindow.cs` 499-509; `Shell/MainWindow.xaml` 256-262
- **What happens:**
  1. The filter Downloading is chosen. The person Ctrl+clicks it, or presses Ctrl+Space on it.
  2. WinUI's list takes the selection away. The handler ignores an empty selection.
  3. The table stays filtered, but the pane marks no filter.
- **From the check:** true. `3rdParty/microsoft-ui-xaml/.../ListViewBase_Partial_Interaction.cpp`, `OnSelectItemSecondary`, toggles the item in `Single` mode. Rare, but the fix is a few lines.
- **Fix:** put the lines that select the choice of `Model.Filter` (`MainWindow.cs` 504-508) in one method. Call it from there, and from `OnFilterChanged` when nothing is selected and `_refreshingFilters` is false.
- **Conditions:** the method sets `_refreshingFilters`, so it raises no filter change.

### 177. On Credits, "Public domain" is translated for SQLite and stays English for Natural Earth
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `Shell/CreditsPage.xaml.cs` 11, 46-51, 133-138, 172 (`_publicDomain`), 333-334, 381-382
- **What happens:** in Spanish the licence table shows "Dominio público" for SQLite and "Public domain" for Natural Earth. The code finds the row by the key "sqlite" and keeps one text block, so the second row, added later, is missed.
- **From the check:** true. All six language files have `credits.public_domain`.
- **Fix:** let the name in `Licence` be null for the public domain. In `InitializeLicences`, add the text block of each such row to a list. `RefreshText` sets them all. Remove `_publicDomain` and the test for "sqlite".
- **Conditions:** other licence names stay as they are. A language change updates both rows.

### 178. The title-bar speeds can keep an old "—" or an old zero rate while the status bar shows the right one
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `Shell/MainViewModel.cs` 206-209 (`Rate`), 707 (`previousRates`), 901-902, 1323-1333; `Shell/MainWindow.xaml` 168, 188
- **What happens:**
  1. The person shows the speeds in the title bar. Every torrent is paused, so both speeds show "—".
  2. They resume a torrent that has no traffic. Both rates stay exactly 0.
  3. `Rate` now gives a zero rate, because one torrent opens connections. The model announces new rates only when a number or the limits changed, so the title bar keeps "—".
  4. The reverse also happens: after the last idle torrent is paused, the title bar keeps the zero rate.
- **From the check:** true. The status bar reads its values again at every notice, so the two places disagree. Pause all is not affected, because it changes the limits. It needs the optional title-bar speeds and torrents without traffic, so few people meet it.
- **Fix:** put the test "some torrent opens connections" in one private property that `Rate` uses. Add its value to `previousRates`, which is taken before the torrents are applied, and to the comparison at 901.
- **Conditions:** an unchanged snapshot raises no rate notice.

### 179. The toast that says when resumed torrents start forgets or keeps the wrong torrents
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `Shell/MainViewModel.cs` 1027-1034 (`SendTo`), 820-830 (removal in `ApplySnapshot`); `Shell/MainViewModel/Notifications.cs` 15-17, 116-131
- **What happens:**
  1. During a scheduled pause the person resumes A, then B. The list is replaced, so the toast names only B. If they then pause B, the toast closes although A still waits.
  2. The person resumes A and then removes it. The toast still says that A waits.
- **From the check:** both are true. The feedback contract says that "a command for other torrents leaves it". I left out the reader's third case, a resume that the engine refuses for some of the torrents. The person already gets a message there, the case is rare, and the reply does not clearly say which torrents were accepted.
- **Fix:**
  - After Resume or Force start while transfers are paused, add the torrents to the list instead of replacing it. When transfers are not paused, set null as now.
  - Where `ApplySnapshot` takes removed torrents out of `_selected`, take them out of `_waiting` too, and set null when none is left.
- **Conditions:** an empty list means "all torrents" after Resume all, so adding or removing must leave an empty list as it is. This extends item 27 of the earlier review; its other rules stay. A disconnect still clears the list. After a removal the toast must follow in the same snapshot, which `Gather` already does.

### 180. The Reset button for request protection does nothing when the Library database did not open
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `Shell/MainViewModel/Actions.cs` 672 (`CanResetProtection`); `Shell/Features.cs` 660-667 (`ResetProtection`); `Shell/MainViewModel.cs` 1308-1321 (`OnFeaturesChanged`); `Settings/SettingsPage.xaml` 674-692
- **What happens:**
  1. `library.db` cannot be opened, so the subtitle worker does not exist.
  2. The person clicks Reset under Request protection. The button is enabled.
  3. `Features.ResetProtection` returns at once. Nothing changes and nothing is said.
- **From the check:** true. The rare condition makes it minor, but a button that does nothing is a plain defect and the fix is two lines.
- **Fix:** write `CanResetProtection => !_resettingProtection && Subtitles is not null`. Raise it in `OnFeaturesChanged` where `Subtitles` is raised.
- **Conditions:** the message bar still explains the database problem. The button works again when the features start.

### 183. Turning the proxy off can fail because of a host name in a disabled field
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `Settings/Proxy.cs` 150-155 (`HostError`), 282-291 (`Read`); `engine/src/Engine/Settings.cpp` 248-252 (`IsHost`), 335, 394
- **What happens:**
  1. The person opens the proxy dialog, chooses SOCKS5 and types a host with a space inside.
  2. They change their mind, choose None and press Save.
  3. The dialog checks the host only when a proxy type is chosen, so it sends the text. The engine refuses it for every type.
  4. A toast says that the setting was not saved, and the dialog stays open. The host field is disabled and shows no error.
- **From the check:** true. It is rare. The port already has the right rule: a port that is not valid is sent as 0.
- **Fix:** add `ParseHost()`, which returns the trimmed host, or null when `Uri.CheckHostName` does not know it. `HostError` uses it, and `Read` sends `ParseHost() ?? string.Empty`.
- **Conditions:** a valid host typed before None is still saved, so it is there when the type is chosen again. With a proxy type chosen, a wrong host still shows its error and saves nothing. The engine accepts an empty host.

### 184. The tooltip of a period in the week map can disappear or describe another period
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `Settings/Week.cs` 440-452 (`Draw`), 640-650 (`OnPointerMoved`), 664-675 (`UpdateTip`), 738-745 (`OnPointerExited`)
- **What happens:**
  1. The pointer enters another day's row and stops on a period. The control asks for a new drawing and sets the tooltip to this period.
  2. The drawing then sets the tooltip again, to the open period, or to nothing when no period is open.
  3. So the tooltip does not appear, or it describes a period that the pointer is not on. The next small movement corrects it. Each later drawing, such as after a save, does the same.
- **From the check:** true. A person usually moves a little more inside the row, so few notice it. A new field for the hovered text is not needed, because the pointer handlers already know everything.
- **Fix:** remove `UpdateTip(description)` from `Draw`, so only the pointer sets the tooltip. In `OnPointerExited`, call `UpdateTip(null)` in place of `HoverTip.IsOpen = false`.
- **Conditions:** the accessible name still holds the open period's description. No tooltip shows during a drag; the press already removes it. The keyboard cursor keeps its own label (`ShowTip`).

### 185. The caution button beside a setting's name has a 24-DIP icon instead of the 20-DIP icon of an icon-only button
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `app/src/Controls/FieldHeader.xaml` 32
- **What happens:** the caution triangle is an icon-only button of 32 x 32 DIPs. It takes `TinyTorrentStatisticIconSize` (24). The size table in `docs/contracts/ui.md` gives Statistic only to a statistic's caption and value, and gives Button (20) to icon-only buttons.
- **From the check:** the size is against the table. The reader's sentence "every other icon-only button in that style takes 20" is false: a toast's two buttons take 10 by their own row in the table, and Cancel in the status bar (`Shared/WorkStatus.xaml` 46) takes 16, which the table's "status" use covers. The caution icon was 20 until commit 219da0e8 (17 October 2026). That commit moved state into view models, and its message does not mention the size, so nothing shows that the change was meant.
- **Fix:** use the 20-DIP token (`IconSize200` when item 193 is done in the same change).
- **Conditions:** visible change: the triangle becomes 4 DIPs smaller. The button keeps its size. If item 193 is done without this item, this place must become `IconSize240`, not disappear.

### 186. The same message has other words in the popup than in the window, in up to four of the six languages
- **State:** dropped
- **Second opinion:** Taste. Nobody sees the two texts together, and about 25 edits need a native reader.
- **Where:** `engine/src/Resources/*.json` (groups `notification`, `error`, `exit`) and `app/src/Resources/*.json` (groups `notifications`, `errors`, `commands`)
- **What happens:** the English text is equal, but the translations were written separately. The person reads one wording in the popup and another in the window for the same command or message.
- **From the check:** the differences are true. I compared all 148 engine texts with all 2043 app texts by script. The reader's list of rows is complete. I corrected these points:
  - **"Take the app's text everywhere" is wrong.** In the popup, the "Don't notify" commands form one family of four: finished, added, problems, window closed. In Dutch all start with "Geen melding", in French with "Ne pas signaler", in Portuguese with "Não notificar ao". The app's texts would break that family and are longer.
  - **Merge trackers in Spanish is no fault.** "Combinar los rastreadores" stands in a list beside "Conservar los rastreadores", and "Combinar rastreadores" is a button with its own question "¿Combinar rastreadores?". Each fits its place.
  - **On and Off in Chinese is no fault.** 开 and 关 are the words beside a switch in Settings. 开启 and 关闭 are what a menu entry reports as its state.
  - No text is cut: the popup's menu is as wide as its widest entry (`MoreMenu.cpp`).
- **Fix:**
  1. Give both keys the final text of this table. Bold marks the side that changes.

     | English | Engine key / app key | Language | Final text | Changes |
     | --- | --- | --- | --- | --- |
     | Don't notify when a download finishes | `notification.off_finished` / `notifications.off_finished` | es | No notificar al finalizar una descarga | **app** |
     | | | fr | Ne pas signaler les téléchargements terminés | **app** |
     | | | nl | Geen melding bij voltooide downloads | **app** |
     | | | pt | Não notificar ao concluir um download | **app** |
     | Don't notify about problems | `notification.off_problems` / `notifications.off_problems` | es | No notificar problemas | **engine** |
     | | | fr | Ne pas signaler les problèmes | **app** |
     | | | nl | Geen melding over problemen | **app** |
     | Go to notification settings | `notification.settings` / `notifications.notification_settings` | fr | Accéder aux paramètres de notification | **engine** |
     | | | nl | Naar meldingsinstellingen | **app** |
     | | | pt | Ir para as configurações de notificação | **engine** |
     | | | zh | 转到通知设置 | **engine** |
     | Download finished | `notification.completed` / `notifications.finished` | zh | 下载完成 | **app** |
     | Moved files found | `notification.followed` / `notifications.followed` | es | Archivos movidos encontrados | **engine** |
     | More | `notification.more` / `notifications.more` | fr | Plus d’options | **engine** |
     | TinyTorrent is busy. Try again shortly. | `error.overloaded` / `errors.overloaded` | fr | TinyTorrent est occupé. Réessayez dans quelques instants. | **engine** |

     Reasons: the "Don't notify" rows keep the popup's family and are shorter. In Spanish, "problemas" needs no article. "Go to" is "Accéder", "Ir para" and "转到", not "open". "Meldingsinstellingen" is the normal Dutch compound word. 下载完成 is the usual title and the word that Settings uses for this switch. "Plus" alone does not say what it opens.
  2. In Dutch, `commands.retry` becomes "Opnieuw". Every Retry button and the texts that name the button ("Kies Opnieuw…") already use it.
  3. In English too, the popup says ten things in other words. For these keys copy the app's value, in all six languages, into the engine catalogue: `exit.active`, and in `error` the keys `disk_full`, `metadata_unavailable`, `move_destination_unavailable`, `destination_in_use`, `unrecyclable_kept`, `recycle_failed`, `watch_limit`, `torrent_removing`, `storage_overloaded`. The app's texts have the same meaning, are shorter, and `app/tests/TextChecks.ps1` keeps their sentences narrow enough for one line.
- **Conditions:** the two catalogues stay two files, as `docs/contracts/localisation.md` says. These engine texts keep their own words, because they say something that only the popup needs: `move_source_unavailable` (explains Download), `invalid_priorities` (names Settings), `invalid_destination`, `invalid_source`, `recovery_required`, `shared_files`, `destination_conflict`, `move_interrupted`, `move_unfinished`, `torrent_removed`, `storage_failed`. `move_failed` changes in item 189, and `alias_conflict` in item 188.
- **Settled by:** I judged the languages myself; no native speaker checked them.

### 187. On Credits a screen reader finds no page heading, and the breadcrumb title looks different from the two other child pages
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `app/src/Shell/CreditsPage.xaml` 24-28, `CreditsPage.xaml.cs` 301 and 311-315 (`RefreshText`); `app/src/Settings/ConnectionPage.xaml` 118-136; `app/src/Settings/FoldersPage.xaml` 19-35; `app/src/App.xaml` 601-609 (`TinyTorrentPageTitleTextStyle`)
- **What happens:**
  1. Connection setup and Library folders hold the same block: a level 1 heading, a wider chevron and the app's page title style.
  2. Credits has only a font size. It has no heading level and no name. Its text is not semibold and its chevron is smaller.
  3. When Credits opens, the focus goes to the "About" link inside the breadcrumb, not to the title. The two other pages focus the title, so Narrator reads the page's name.
- **From the check:** true. There are only these three breadcrumbs. Credits is older than the pattern of the two others, and nothing says that it should differ. I corrected one condition of the reader: item 140 is about `ContentControl` holders and says nothing about `IsTabStop="True"` on a breadcrumb. That setting is needed. WinUI's own style sets it to False, and then `Focus` goes to the first link (`focusmgr.cpp` 122-127). With the Tab key, WinUI passes the focus on to the first link (`BreadcrumbBar::OnGettingFocus`).
- **Fix:**
  1. In `App.xaml`, after `TinyTorrentPageTitleTextStyle`, add `<Style TargetType="BreadcrumbBar">` with `VerticalAlignment` Center, `IsTabStop` True, `AutomationProperties.HeadingLevel` Level1 and the `ItemTemplate`. Beside it add the keys `BreadcrumbBarChevronPadding` (8,0) and `BreadcrumbBarChevronFontSize` (16).
  2. The three pages keep only `x:Name`, `ItemClicked` and what is their own: the `ItemsSource` and the name binding on Connection setup.
  3. In `CreditsPage.RefreshText` add `AutomationProperties.SetName(Hierarchy, trail[^1]);`, as `FoldersPage.xaml.cs` 196 has it.
- **Conditions:** WinUI's own style still gives the template, because a style without a key only adds to it. The three `FocusHeading` methods stay as they are.
- **Settled by:** the new look of Credits was not seen. One picture of the page settles it.

### 188. While the window is closed, the popup tells the person to resolve file names when two torrents in the list are the same download
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `engine/src/Resources/{en,es,fr,nl,pt,zh}.json` line 133, `error.alias_conflict`; shown by `Toasts::Message` and `Toasts::ErrorText` in `engine/src/Desktop/Toasts.cpp`
- **What happens:**
  1. The list holds two torrents that turn out to be the same download, for example a v1 and a v2 magnet link of one hybrid torrent. The engine stops both.
  2. The window is closed, so the popup shows it: "Torrent stopped", the name, and "Other torrents use these files with different names. Resolve the file names before continuing."
  3. No file name is wrong. The person looks for a problem that does not exist. The open window says "This torrent conflicts with one in your list. Check that one first."
- **From the check:** true. The conflict is set in two places, not one: `MarkConflict` (`Engine/Session.cpp` 375-386) and the handler of `torrent_conflict_alert` (`Engine/Alerts.cpp` 600-630). Both mean the same identity, never file names. `UpdateProblems` (`Alerts.cpp` 434-436) sends the popup. `docs/contracts/pipe-api.md` 394, 812 and 872 give the code the same meaning. The wrong text is a leftover. It is rare, because it needs two links to one hybrid torrent.
- **Fix:** in each engine catalogue, replace the value of `error.alias_conflict` with the value of `errors.alias_conflict` of the app catalogue in the same language. All six exist. No code changes. Do it with item 186, which edits the same files.
- **Conditions:** the key stays. The title "Torrent stopped" for this code stays after item 143.

### 189. A failed move says the same thing in its title and in its message
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `errors.move_failed` in the six files of `app/src/Resources`; `error.move_failed` in the six files of `engine/src/Resources`
- **What happens:** the toast has the title "Files not moved". Its message starts with "Couldn't move the files." The message bar does the same when one torrent's move to the final folder failed. After item 143 the popup does it too.
- **From the check:** the Owner ruling in `docs/contracts/ui/feedback.md` says "a message bar or toast never repeats itself" and that the message is "never a restatement of the title". The title for this code is always `failed_move` (`Shell/Notifications.cs` 97-102, 184; `MainViewModel/Notifications.cs` 429). The engine sends this code only for a torrent's problem, never as the answer to a command (`Engine.cpp`, the table of error codes), so no place shows the text without a title.
- **Fix:** keep only the second half, with its subject, in both catalogues:

  | Language | Text |
  | --- | --- |
  | en | The files are still in their original folder. |
  | es | Los archivos siguen en su carpeta original. |
  | fr | Les fichiers se trouvent toujours dans leur dossier d’origine. |
  | nl | De bestanden staan nog in hun oorspronkelijke map. |
  | pt | Os arquivos continuam na pasta original. |
  | zh | 文件仍在原文件夹中。 |
- **Conditions:** `torrent_errors.move_failed` ("Move failed.") in the details pane stays. When several torrents share this problem, the title is "3 torrents need attention" and the message is this sentence. It then no longer says that a move failed, but Show torrents leads to the rows, and each selected torrent says "Move failed". That case is rare.

### 190. Ten Chinese messages contain Latin letters, against the owner's ruling
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `app/src/Resources/zh.json` 949 `rc4_hint`, 950 `tls_hint`, 1501 `proxy_type_tip`, 1605 `backdrop_hint`, 1740 `location_hint`, 1959 `gozler_hint`, 2002 `memory`; `engine/src/Resources/zh.json` 92 `files_missing_one`, 93 `files_missing_other`, 95 `review_tip`
- **What happens:** The owner's ruling in `docs/contracts/localisation.md` says that Chinese text has no Latin letters except literal text. These ten messages have product and technical names in Latin letters.
- **From the check:** True. I searched both files for every Latin word outside placeholders. These ten are all; the other hits are access options, extensions and addresses, which the ruling allows.
- **Fix:**
  - TinyTorrent becomes 微种下载器 in the four messages. 400 MB becomes 400 兆字节 in the two messages.
  - `rc4_hint` becomes 第四号流密码, `tls_hint` becomes 传输层安全.
  - `proxy_type_tip`: µTP becomes 微型传输协议, and UDP becomes 用户数据报协议. SOCKS5, SOCKS4 and HTTP name the items of the list beside the tip, which shows them in Latin letters. Keep them until the owner answers item 265, so the tip and the list use the same words.
  - `location_hint` becomes 网络地址地理定位服务和自然地球.
- **Conditions:** Keep placeholders, tabs and line breaks. A message that gets longer must still fit in one line of its tip.

### 191. French and Portuguese use the plural for zero, where both languages use the singular
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `app/src/Shared/Strings.cs` 221-222, `FormatCount`; `docs/contracts/localisation.md`, the paragraph "The currently shipped English and Spanish"
- **What happens:** An empty list says "0 torrents" and "0 fichiers" in French. French writes "0 torrent" and "0 fichier". The status bar, the Library count and the plugin statistics reach this with 0.
- **From the check:** True. I asked the language library of Windows (`icu.dll`): French and Portuguese (also Brazilian, which the catalogue uses) give the singular form for 0. Spanish, English and Dutch give the plural. The contract asks to look at this again when a shipped language needs another rule.
- **Fix:** In `FormatCount`, use `_one` when the count is 1, or when it is 0 and `Language` is "fr" or "pt". Correct the paragraph in the contract: name the six languages and this one exception.
- **Conditions:** No plural library. Some `_one` messages in French and Portuguese have no number (for example `remove.title_one`). They are asked for only with a count of one or more; check this for each caller that can pass 0. The engine's counted messages start at one and do not change.

### 272. Exit waits up to 2 seconds for torrents that are still loading
- **State:** fixed on 31 December 2026 and challenged. It compiles, and the checks on GitHub pass; no run tried this case by itself.
- **Where:** `engine/src/Engine/Shutdown.cpp`, `ContinueShutdown` 226-236
- **What happens:** Exit waits until each running torrent confirms its pause, 2 seconds at most. It leaves out torrents that check their files, but not those whose resume data libtorrent still checks right after the start. One Exit 2 seconds after the start waited 3 seconds, with 16 lines `pause_timeout` in the log.
- **From the check:** True and safe. `docs/contracts/engine/libtorrent.md` already says that Exit does not wait for a torrent that checks, and `Checks()` in `engine/src/Completion.cpp` covers both states. libtorrent saves the untouched pieces in that state.
- **Fix:** Replace `torrent.status.state != lt::torrent_status::checking_files` with `!Checks(torrent.status.state)`.
- **Conditions:** none

### 273. During Exit, the engine can still open a popup and start other work
- **State:** fixed on 31 December 2026 and challenged. It compiles, and the checks on GitHub pass; no run tried this case by itself.
- **Where:** `engine/src/Desktop/Application.cpp`, `Tick` 660-712
- **What happens:** `engine_->Tick()` can report the end of Exit, which closes the popup and removes the tray icon. The same `Tick` then goes on and calls `toasts_->Notify()`. A popup that is due opens after the tray icon is gone, and it does not respond while the engine waits for the window. `CheckPrograms` can also start a lookup on a drive that the engine's end waits for.
- **From the check:** True, and worse than first described. How often a popup is due during Exit is not measured.
- **Fix:** After `Refresh()`, when `IsExiting()`, set `ticking_ = false` and return.
- **Conditions:** Return before `TakeToasts()`, so that a cancelled Exit still shows its toasts. The two tests for Exit in `AddSources` then go, because only `Tick` calls it.

### 274. The time limits inside Exit run up to a second late
- **State:** fixed on 31 December 2026 and challenged. It compiles, and the checks on GitHub pass; no run tried this case by itself.
- **Where:** `engine/src/Desktop/Application.cpp`, `tickInterval` 47 and `Shutdown`
- **What happens:** When nothing wakes the engine, only its 1-second timer looks at the limits of 1 and 2 seconds. A limit of 2 seconds can take 3.
- **From the check:** True, low value. Since 9 December, 1 of 164 Exits needed 3 seconds before the save, and that is the case of item 272.
- **Fix:** In `Application::Shutdown`, `SetTimer(owner_.get(), tickTimer, 100, nullptr)`. Exit cannot be cancelled any more at that point, so nothing sets it back.
- **Conditions:** none. It does not settle the uncertain point about signing out below.

## Cleanup: simpler code (`cleanup`, items 192 to 231 and 275 to 277)

### 194. Spacing is typed as bare numbers all over the app, although shared spacing tokens exist, and equal gaps have drifted apart
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Second opinion, this replaces the fix below:** Correct only the gaps that differ now. Leave the other numbers until 193.
  - The visible part is a few places of 4 units each (step 3 and the "now N" marks). The other replacements, more than 200, change nothing on screen.
  - Step 3 and the places marked "now N". The rest waits with item 193.
- **Where:** all of `app/src`: about 230 `Spacing` values in XAML and about 40 in C#. The tokens are in `lib/TableView/src/Themes/Spacing.xaml`, which `App.xaml` 12 loads. `docs/contracts/ui.md` 78-84 asks for them and admits that older pages hold numbers.
- **What happens:** the same gap is typed again in each file, so it changes in one file only. That has happened:
  - Between a folder box and its Browse button: 12 in `Controls/FolderBox.cs` 73, 8 in `Torrents/AddDialog.xaml` 116.
  - Between two icon buttons: 12 in `Controls/FileBrowser.xaml` 25, 4 in a pane's header (`App.xaml` 899) and 4 in a toast (`Shell/MainWindow.xaml` 990). Between a dialog's buttons it is 8.
  - Above a dialog's error bar: 16 in `Torrents/AddDialog.xaml` 437, 12 in `Torrents/FileDialog.xaml` 469 and 491.
- **From the check:**
  - The values and the drift are true. The reader saw only two of the button gaps; I added the pane header and the toast.
  - The reader's tables cover only `App.xaml`, `Controls` and part of `Torrents`, and leave out numbers in those files. Most of the app (Settings, Shell, Library, Subtitles, Shared) is not in them.
  - The Fluent 2 names in the reader's table come from the web library (`spacingHorizontalS`). Microsoft's Fluent 2 design site (fluent2.microsoft.design/layout) and its Android and Apple libraries call the same steps `size20`, `size40`, `size60`, `size80`, `size120`, `size160`, `size240`, `size320`. If you choose Fluent 2's names, use these: they match `IconSize200` of item 193.
  - Neither TinyTorrent nor TableView reads one of the number tokens yet. Your pharmacy app (`OlinaPharmacy2`) has its own `Spacing.xaml` with the same names and uses them in about 130 places. Its `AGENTS.md` 412 has the same rule as `ui.md`: a token names what the space is.
  - The reader's step for durations is dropped. The 83 ms of a `BrushTransition` is a plain number in WinUI's own templates too (11 places in the shipped `generic.xaml`), and a comment that names a key is not a token. The 250 ms in `Controls/Motion.cs` 11 is one named constant with one owner; reading a resource there would make `Motion.IsEnabled` fail wherever no application runs.
- **Fix (with the present names, decision B):**
  1. Replace the numbers in this table. In XAML: `Spacing="{StaticResource LineSpacing}"`. In C#: `(double)Application.Current.Resources["LineSpacing"]`, as `ActionButton.cs` 20 reads its icon size. The constants in `MessageBarPanel.cs` 14 and `TipText.cs` 15 become `static readonly` fields.

     | Token | Value | Places |
     | --- | --- | --- |
     | LineSpacing | 4 | `App.xaml` 1189, 1301, 1408; `Controls/ChoiceList.xaml` 76; `Controls/FileBrowser.xaml` 146; `Controls/SettingsLink.cs` 112; `Controls/TipText.cs` 15; `Settings/Scheduler.cs` 222; `Torrents/AddDialog.xaml` 115, 395; `Torrents/FileDialog.xaml` 281, 312 |
     | IconSpacing | 8 | `App.xaml` 1507; `Controls/ActionButton.cs` 72; `Controls/CheckStatus.xaml` 8; `Controls/ChoiceList.xaml` 30; `Controls/FileBrowser.xaml` 70, 87; `Controls/MessageBarPanel.cs` 14; `Torrents/AddDialog.xaml` 102, 229, 323; `Torrents/FileDialog.xaml` 183, 245 |
     | ButtonSpacing | 8 | `Torrents/AddDialog.xaml` 116; `Torrents/FileDialog.xaml` 368; and the three places of step 3 |
     | ContentSpacing | 12 | `App.xaml` 1395; `Controls/FileBrowser.xaml` 9, 15; `Torrents/AddDialog.xaml` 99, 101, 228; `Torrents/FileDialog.xaml` 176, 324; `Torrents/SpeedLimitDialog.xaml` 7 |
     | SurfacePadding | 16 | `App.xaml` 969, 1052; and 192, which becomes `<StaticResource x:Key="ContentDialogPadding" ResourceKey="SurfacePadding" />` |

  2. Do the same in the other files, where a token has both the value and the meaning.
  3. Remove the drift. These are visible changes of 4 DIPs each: `FolderBox.cs` 73 from 12 to `ButtonSpacing`; `FileBrowser.xaml` 25 from 12 to `ButtonSpacing`; the pane header `App.xaml` 899 from 4 to `ButtonSpacing`; the error bar in `AddDialog.xaml` 437 from 16 to 12. The toast stays at 4: its contract asks for the look of the engine's popup, where More and Close touch.
- **Conditions:**
  - Except for step 3, nothing looks different.
  - One-sided margins such as `0,12,0,0` stay numbers, because a number token cannot fill a `Thickness`.
  - These numbers have no token with the same value and the same meaning, so they stay until one is defined: 6 between an icon and text in a table cell or status line (29 places); 16 between the two sides of a row (`App.xaml` 1277, `ChoiceList.xaml` 20, `MessageBarPanel.cs` 15, `TipText.cs` 14, `ToastPanel.cs` 15, `ValueLine.cs` 31, `FileDialog.xaml` 13, 58, 218); 12 between a large icon and its text (`App.xaml` 1396, 1560, 1641, 1954; `AddDialog.xaml` 16); 8 between a Settings heading and its card (`App.xaml` 1224-1225, written in `settings.md`); 4 between a value and its action (`App.xaml` 1530); 12 between a name and its year or size (`App.xaml` 668; `AddDialog.xaml` 38).
  - Gaps that code uses for drawing stay: `MapWork.cs`, `MapDots.cs`, `SpeedGraph.xaml.cs`, `PiecesMap.xaml.cs`.
  - The drawer's 260 ms and 220 ms are written in `docs/contracts/ui/settings.md` and stay.
- **Owner decision:** your rule says that a UI token has the name that Fluent 2 gives it. For spacing, Fluent 2 names only the size of a step (`size80` = 8). Two contracts here and your pharmacy app name what the space is (`ButtonSpacing`). Which one holds for spacing? Recommended answer: keep `ButtonSpacing` and its sisters, as an exception to the rule. The defect here is drift, and `Size80` does not stop it: it says no more than 8, so a person who changes the gap between buttons must again find every place by hand. Your two apps would also get two vocabularies. The other choice has one advantage: every number gets a token without a judgment, because each step has a name. It would replace the six number tokens in `Spacing.xaml` by `Size20` to `Size320`, change both contracts, and need a commit in TableView and a new pin.
- **Also, with the same change:** the places outside the files that the table above lists
  - **Where:** `app/src/Settings`, `Shell`, `Shared`, `Library`, `Subtitles`, and the graph, map and pieces views in `Torrents`
  - **What happens:** as item 194. The drift in these files is: 12 or 8 between two buttons, 12 or 8 between a field and its button, 4 or 6 between a rate's arrow and its number, and 8 or 6 between a state icon and its text in a table cell.
  - **From the check:** I read every place of the reader's table and every other `Spacing` number in these folders. All values and line numbers are right. I corrected these points:
    - 18 places were missing. They are in the table below.
    - **Two places were in the wrong row.** The state icon in Library's table (`LibraryTable.xaml` 11, 42) is the same thing as the state icon in the torrents, peers and trackers tables, which have 6.
    - **Two places are drift, not "no token".** A list and its button (`SettingsPage.xaml` 680, `Batch.cs` 127) are the same pair as a folder box and its Browse button, which item 194 sets to `ButtonSpacing`.
    - **The buttons of a pane's header are in two files.** item 194 changes `App.xaml` 899 from 4 to 8. The inspector puts its own icon buttons in the same header with 4 (`InspectorPane.xaml` 215, 222). They must change together.
    - `Settings/Scheduler.cs` 222 is already in item 194's table.
    - The three new names get the prefix `TinyTorrent`, as item 193 decided for names that neither Fluent 2 nor WinUI gives.
  - **Fix:** this table is step 2 of item 194. Paths are under `app/src`. "now N" marks a place whose look changes.

    | Token | Value | Places |
    | --- | --- | --- |
    | LineSpacing | 4 | `Settings/ConnectionPage.xaml` 446, 463, 470; `Settings/SettingsPage.xaml` 735, 1439, 1452, 1465, 1478; `Shell/MainWindow.xaml` 572; `Shell/MainWindow/Dialogs.cs` 464; `Shell/MainWindow/Discovery.cs` 104, 107 |
    | IconSpacing | 8 | `Library/BatchDialog.xaml` 38; `Library/FileDetails.cs` 55; `Settings/ConnectionPage.xaml` 678, 708; `Settings/FoldersPage.xaml` 67; `Settings/Scheduler.xaml` 50, 67, 84; `Settings/Speedometer.xaml` 13; `Shell/InspectorPane.xaml` 667; `Shell/InspectorPane/Library.cs` 297; `Shell/MainWindow.xaml` 80, 265, 903; `Shell/MainWindow/Library.cs` 460; `Torrents/PeerMap.xaml` 36; `Torrents/PiecesMap.xaml` 112; `Torrents/SpeedGraph.xaml` 66, 91 |
    | ButtonSpacing | 8 | `Library/MetadataDialog.xaml` 29; `Settings/ConnectionPage.xaml` 761; `Settings/SettingsPage.xaml` 530, 583, 680 (now 12); `Shared/DatasetRow.cs` 54; `Shell/InspectorPane.xaml` 215 (now 4), 222 (now 4), 1057 (now 12), 1259; `Shell/MainWindow.xaml` 803, 1083; `Subtitles/Batch.cs` 127 (now 12); `Subtitles/ChoiceDialog.xaml` 14; `Subtitles/Settings.cs` 141 |
    | ContentSpacing | 12 | `Library/EmptyState.xaml` 10; `Library/MetadataDialog.xaml` 7; `Settings/ConnectionPage.xaml` 176; `Shared/AccountDialog.xaml` 7; `Shared/Disclosure.cs` 17; `Shell/InspectorPane.xaml` 1049, 1288; `Shell/MainWindow.xaml` 506, 887, 1168; `Shell/MainWindow/Library.cs` 385; `Subtitles/ChoiceDialog.xaml` 7; `Subtitles/Settings.cs` 172 |
    | PageSpacing | 24 | `Settings/Scheduler.xaml` 18; `Settings/SettingsPage.xaml` 436, 1281, 1319; `Shell/AboutPage.xaml` 20 |
    | TinyTorrentFieldWidth | 280 | `Settings/ProxyDialog.xaml` 104; `Shared/AccountDialog.xaml.cs` 54 |
    | TinyTorrentInlineIconSpacing (new, `App.xaml`: between an icon and the text of a table cell, a field or a status line) | 6 | `App.xaml` 1589; `Library/LibraryTable.xaml` 11 (now 8), 42 (now 8); `Settings/ConnectionPage.xaml` 61, 516, 547; `Settings/SettingsPage.xaml.cs` 272; `Shared/WorkStatus.xaml` 7; `Shell/InspectorPane.xaml` 289 (now 4), 315 (now 4), 853, 912, 954, 1115; `Shell/MainWindow.xaml` 158, 178, 608, 1130, 1192, 1226, 1238, 1259, 1278, 1298, 1312, 1326, 1355, 1372, 1389, 1422; `Torrents/AddDialog.xaml` 150, 182; `Torrents/PiecesMap.xaml` 97 |
    | TinyTorrentSelectorWidth (new, `App.xaml`: a drop-down list in a settings row) | 260 | `Settings/SettingsPage.xaml` 615, 682, 809, 964, 1036, 1058, 1199, 1352, 1531, 1610, 1755, 1778; `Settings/LimitSelector.cs` 26; `Subtitles/Settings.cs` 13, 33; `Subtitles/Batch.cs` 126 |
    | TinyTorrentNumberFieldWidth (new, `App.xaml`: a number box or a short list in a settings row) | 160 | `Settings/SettingsPage.xaml` 671, 1089, 1095, 1102, 1116, 1123, 1131, 1512, 1517, 1524, 1594, 1641, 1655, 1661, 1676, 1682, 1705, 1719 |
  - **Conditions:**
    - With this table, item 194's condition that 6 stays a number until a token exists falls away.
    - If the owner chooses Fluent 2's names for spacing in item 194, the new 6 is `Size60` in the same place as the others. The two widths keep their names.
    - These stay numbers, because no token has their meaning: 8 between settings cards; 16 and 24 between the two sides or the columns of a row; 12 between a large icon and its text (`InspectorPane.xaml` 71, `ConnectionPage.xaml` 423, `SettingsPage.xaml` 264); 12 between the state, button and switch of a row (`WindowsIntegration.xaml` 22, 90, `SettingsPage.xaml` 1377); 6 between a text and the bar under it (`ConnectionPage.xaml` 569, 605); 4 between a toast's More and Close (`MainWindow.xaml` 990); one-sided margins; table column widths.
    - The two fields in `Subtitles/Settings.cs` are set where they are declared, which runs after the app's resources are loaded, so they may read the token there.
  - **Settled by:** how the changed places look: Library's table, the inspector's header and rates, the trackers' buttons, and the two rows with a list and a button. The captures of item 194 can show them too.

### 195. Several places build the source and destination paths of a move's files
- **State:** dropped
- **Second opinion:** This entry says itself that it is only for other work in that code.
- **Where:** `engine/src/Engine/Move.cpp`, `PrepareMove` 345-382 and `ContinueMove` 622-643 with 673-686
- **What happens:** each place joins `Paths()` and `Paths(true)` with the two folders and pairs the lists by a counter that skips padding files. A reader must check that the counters agree.
- **From the check:**
  - True, but smaller than written. Item 121 already removes two of the four path lists of `StartMove`. `ReloadMove` needs only logical names. `Relocated` is short and has four callers that fit it.
  - Keeping one list in `Move` for its whole life, as proposed, changes when the names are read, in the code that decides which old files are deleted. Today's order is correct: I checked that the reload in `SwapHandle` does not change `torrent.names`. A cleanup should not touch that.
- **Fix:** one function that returns, for each file that is not padding, its size and its four paths. `PrepareMove` uses it in place of the local `Location` list, and `ContinueMove` in place of `contents` and `logical`. Do not store the list. Do it only together with other work in this file.
- **Conditions:** `ContinueMove` still prefers the physical source and takes the logical one when the first is missing.

### 196. A started move removes a give-back that cannot exist at that point
- **State:** dropped
- **Second opinion:** The line is dead, but it is in the move code and does no harm.
- **Where:** `engine/src/Engine/Move.cpp`, `StartMove` 232-233
- **What happens:** after its save, `StartMove` erases the listed give-back of each member from `returning`. No member can have one there. The line suggests that a move may replace a running give-back, which would leave files in a folder that no marker records.
- **From the check:** true. A listed give-back makes `PathWorkOf` return `Abandon`, so `FilesBusy()` is true and `FilesReady` refuses the member at line 97. New ones start only inside the queue of changes, which this move holds until its save ends, or at start, when no move runs.
- **Fix:** remove the statement.
- **Conditions:** none. The comment in `AbandonTasks` describes the other direction and stays true.

### 198. Resume applies each torrent's state to libtorrent twice, and searches a list for each torrent
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `engine/src/Engine/Commands.cpp`, `SetIntent` 1189-1236 and `Answer` 1108-1141
- **What happens:** for a person's command `SetIntent` calls `Answer`, which always ends with `ApplyIntent`, and then calls `ApplyIntent` again. Each call sends the flags, both limits and the priority of every file to libtorrent. `finished` is a vector that the edit searches for each torrent.
- **From the check:** true. Both ways out of `Answer` call `ApplyIntent`. Between the two calls only the turn number of a waiting check changes, and `ApplyIntent` does not read that number.
- **Fix:** call `Answer` for a person's request and `ApplyIntent` otherwise. Make `finished` a `std::set<std::string>`.
- **Conditions:** a later Force still gets a new turn. Setting it before or after the call makes no difference.

### 201. The reconciliation handles a file error that cannot reach it, and would show a wrong message
- **State:** dropped
- **Second opinion:** No person can meet it. Its removal takes away a net.
- **Where:** `Acquisition/Storage.cs`, `ReconcileOnce` (246-249)
- **What happens:** the catch for `IOException` and `UnauthorizedAccessException` sets `_saveFailed`, which means "Couldn't write to the download folder". Every file step inside handles its own file errors, so the branch never runs.
- **From the check:** true by reading. `DeleteAccepted`, `ReconcileFiles` and `Scan` each catch both errors around their file work. The other steps use only the database, whose errors are `SqliteException`.
- **Fix:** delete this catch block. An unexpected error then reaches `ReconcileInBackground`, which writes it to the log.
- **Conditions:** the `finally` block still releases `_operation`. `SaveFailed` still sets `_saveFailed`.

### 202. Three subtitle texts are translated in every language, but no code shows them
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `app/src/Resources/en.json`, `es.json`, `fr.json`, `nl.json`, `pt.json` and `zh.json`, section `subtitles`, keys `existing`, `left` and `found`
- **What happens:** the three texts are kept and translated for nothing.
- **From the check:** true and now certain. A search for the three names finds only uses in other sections (`request_protection` and `missing`). The places that build a key from a variable for this section do not produce them.
- **Fix:** delete the three keys from the section `subtitles` of all six files.
- **Conditions:** other sections also have keys named `left` and `found`. They stay, and so do `existing_files` and `batch_found`.

### 212. The window's constructor holds 160 lines of shortcuts, and a shortcut marks itself "Torrents page only" through an unrelated property
- **State:** dropped
- **Second opinion:** It rewrites every shortcut and gives nothing. One wrong condition breaks a shortcut.
- **Where:** `Shell/MainWindow.cs` 237-396, 555-584 (`AddShortcut`); `MW/Library.cs` 109-124; `MW/Discovery.cs` 24-30
- **What happens:** a shortcut for the Torrents page is written with `ScopeOwner = Torrents`. `AddShortcut` reads that as a private flag and then replaces it with `Root`. A reader who knows WinUI expects `ScopeOwner` to limit the shortcut, and it does not. The two map commands get their own rule by a comparison inside `AddShortcut`.
- **From the check:** true. A new enum is not needed. `AddShortcut` already takes a condition (`canInvoke`), and F5 already uses it.
- **Fix:** move the shortcuts to `ConfigureShortcuts()`. Give `AddShortcut` the parameters key, modifiers, command and an optional condition. Write the two shared conditions once as methods: "the Torrents page shows and no editor has the focus" and "no editor has the focus". Each shortcut then takes one or two lines, and the `ScopeOwner` flag and the comparison with the map commands go away.
- **Conditions:** `_shortcuts` still gives menus and tooltips their key text. Alt+F4 stays listed and not registered. Shift+Delete, Ctrl+V and the three search keys run an action and are not listed as a command's key. An open dialog still blocks every shortcut.

### 215. Each step through the torrent list works out the message bar and the toasts eight times
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `Shell/MainViewModel/Selection.cs` 68-76 (`QueueSelection`), 82-94 (`RefreshSelection`); `Shell/MainViewModel.cs` 655-659, 676-692 (`Gather`)
- **What happens:** every notice outside `Gather` runs `SyncMessages`, which looks at every kind of problem and describes every toast. A selection change raises eight notices, so each arrow key repeats this work eight times with the same result.
- **From the check:** true. Item 66 of the earlier review fixed the same thing for snapshots and saved settings with `Gather`. A page change and a language change are single acts of the person, so I left them out. A language change also has an order to keep: the message bar's text must be translated before the window refreshes its own text.
- **Fix:** run the body of the callback in `QueueSelection` inside `Gather`.
- **Conditions:** the bindings still get every notice at once. `RefreshSelection` inside a snapshot is already gathered; `Gather` handles a nested call.

### 216. Properties and notices that nothing reads
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `Shell/MainViewModel/Actions.cs` 16, 74 (`HasSelection`); `Shell/MainViewModel/Limits.cs` 98, 136-137 (`DownloadCap`, `UploadCap`), 148; `Shell/MainViewModel/Selection.cs` 87; `Shell/MainViewModel.cs` 1337, 1355, 1361, 1365-1367
- **What happens:** three properties of the view model are only declared and raised. Four notices have no listener.
- **From the check:** true. A whole-word search of `app` finds no other use of the three properties, and no listener for `HasIncoming`, `PauseStatus`, `AlternativeTip` or `IsPausedByChoice`.
- **Fix:** delete `HasSelection`, `DownloadCap` and `UploadCap` of the view model with the lines that raise them. Delete the four notices. Make `HasIncoming`, `PauseStatus`, `AlternativeTip` and `IsPausedByChoice` private.
- **Conditions:** the fields `DownloadCap` and `UploadCap` of the `AppliedLimits` record stay, because they are used.

### 218. The Settings header reads everything again up to three times for each engine update
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `Settings/Overview.cs` 20-54, 172-176 (`Refresh`); `Settings/SettingsPage/Home.cs` 20, 159-166 (`QueueHome`); `Settings/SettingsPage.xaml.cs` 59, 216; `Shell/MainViewModel.cs` (`ApplySnapshot`)
- **What happens:** while Settings shows and torrents transfer, one engine update announces `Torrents`, `SessionTotals` and `LifetimeTotals` one after the other. Each makes `Overview` announce that everything changed, so about 25 bindings are read and formatted three times with the same final result. Home's links already wait and refresh once, one step too late in the path.
- **From the check:** true. An owner ruling in `AGENTS.md` says that a stage that redoes earlier work is fixed.
- **Fix:** give `Overview` one `TurnCallback` and request it for every notice except `Page`, which refreshes at once. `OnOverview` then calls `RefreshHome` directly, and `_home` and `QueueHome` go away.
- **Conditions:** a change of page or category updates the header in the same frame as the content. `RefreshHome` keeps its test that Settings shows. The callback tests the page again when it runs, because the person can leave Settings before it does.

### 223. The information button of the speed test opens a flyout that is written by hand in 100 lines, while the same button on Plugins uses the shared one
- **State:** dropped
- **Second opinion:** Six languages, a contract and a flyout that works, only for less markup.
- **Where:** `app/src/Settings/ConnectionPage.xaml` 196-317; `app/src/Shared/Disclosure.cs`; `connection_setup.about_*` and `test_privacy` in the six files of `app/src/Resources`; `app/src/Shell/MainWindow/CaptureSettings.cs` 656-674; `docs/contracts/ui/settings.md` 424-432
- **What happens:** the button on Plugins shows a title, facts from one message, and links. The button on Connection setup does the same job with a hand-written grid of 14 text blocks and 14 messages. A change to how the app tells what a service receives must be made twice, and the two look different.
- **From the check:** they are one concept. The contract already asks that the provider's and the subtitle supplier's flyout are the same. The reader's fix had three faults:
  - **It breaks a check.** `app/tests/TextChecks.ps1` measures every message that holds a tab and allows 400 pixels. The joined texts are too wide in every language except Chinese: 455 in English, 535 in French. So the two long facts must become short ones.
  - **It breaks the review pictures.** `CaptureSettings.cs` 673 closes the flyout with `testInfo.Flyout!.Hide()`. After the change the button has no `Flyout`, so this line would throw.
  - **It forgets the contract.** `settings.md` 424-432 describes bold labels and wrapped values.
- **Fix:**
  1. Replace the 14 messages by one, `connection_setup.about_facts`, and delete `test_privacy`. A tab (`\t`) stands between label and value, a line break (`\n`) between facts. These texts measure 292 to 380 pixels:

     | Language | Text |
     | --- | --- |
     | en | `Provider\tCloudflare\nQuick\t5 seconds each way\nLonger\t15 seconds each way\nData use\tDepends on your connection speed\nConnections\t4 each way\nNot counted\tThe first 2 seconds\nResult\tAn estimate of HTTP speed, not torrent speed\nSends\tYour IP address\nCloudflare shares\tAnonymized measurements` |
     | es | `Proveedor\tCloudflare\nRápida\t5 segundos en cada dirección\nMás larga\t15 segundos en cada dirección\nConsumo de datos\tDepende de la velocidad de tu conexión\nConexiones\t4 en cada dirección\nNo cuentan\tLos 2 primeros segundos\nResultado\tVelocidad HTTP estimada, no la de los torrents\nEnvía\tTu dirección IP\nCloudflare comparte\tMediciones anónimas` |
     | fr | `Fournisseur\tCloudflare\nRapide\t5 secondes dans chaque sens\nPlus long\t15 secondes dans chaque sens\nDonnées utilisées\tDépend de la vitesse de votre connexion\nConnexions\t4 dans chaque sens\nNon comptées\tLes 2 premières secondes\nRésultat\tVitesse HTTP estimée, pas celle des torrents\nEnvoie\tVotre adresse IP\nCloudflare partage\tDes mesures anonymisées` |
     | nl | `Aanbieder\tCloudflare\nSnel\t5 seconden per richting\nLanger\t15 seconden per richting\nDatagebruik\tHangt af van je verbindingssnelheid\nVerbindingen\t4 per richting\nTelt niet mee\tDe eerste 2 seconden\nResultaat\tGeschatte HTTP-snelheid, niet de torrentsnelheid\nVerstuurt\tJe IP-adres\nCloudflare deelt\tGeanonimiseerde metingen` |
     | pt | `Provedor\tCloudflare\nRápido\t5 segundos em cada direção\nMais longo\t15 segundos em cada direção\nUso de dados\tDepende da velocidade da sua conexão\nConexões\t4 em cada direção\nNão contam\tOs 2 primeiros segundos\nResultado\tVelocidade HTTP estimada, não a dos torrents\nEnvia\tSeu endereço IP\nCloudflare compartilha\tMedições anonimizadas` |
     | zh | `提供方\t云网络服务\n快速\t每个方向 5 秒\n较长\t每个方向 15 秒\n数据用量\t取决于你的连接速度\n连接数\t每个方向 4 个\n不计入\t前 2 秒\n结果\t估算的网页传输速度，而非种子速度\n发送\t你的网络地址\n云网络服务分享\t匿名测量结果` |

  2. In `Disclosure.Create` make `terms` a `Uri?` and leave the second link out when it is null.
  3. Delete the flyout from `ConnectionPage.xaml`. Give the button `x:Name="TestInformation"` and `Click="OnTestInformation"`. The handler calls `Disclosure.Create` with the title `connection_setup.about_test`, the facts, `https://www.cloudflare.com/privacypolicy/` and no terms, and then `ShowAt(TestInformation)`. The link then reads "Privacy policy", as on Plugins.
  4. In `CaptureSettings.cs` close the flyout as `CaptureInformation` does at 1212-1233: find the open popup and set `IsOpen` to false.
  5. In `settings.md` replace the end of the paragraph, from "Each fact has a bold label", by: "It is the flyout that Plugins uses for a provider: one fact on each line, its label before its value, then the privacy link."
- **Conditions:** the automation id `ConnectionTestInfo` stays. No `MaxWidth` is needed, because the check keeps each line below 400. Visible change: the text gets the size of a tooltip (12 instead of 14) and the labels are grey instead of bold, as on Plugins.
- **Settled by:** the look was not seen. The picture `connection-test-info` of the `settings` capture settles it.

### 224. The app keeps its own 60-line template for a subtle button, although WinUI ships that style and the shared table already uses it
- **State:** dropped
- **Second opinion:** About 25 uses, no gain, and the toast buttons can lose their colours.
- **Where:** `app/src/App.xaml` 319-388 (`TinyTorrentSubtleButtonStyle`); `app/src/Controls/ToastResources.xaml` 17-18, 28-29
- **What happens:** the app wrote WinUI's subtle button again. It gets no later correction of WinUI's, and the reader of `App.xaml` must read 60 lines to learn that nothing is special.
- **From the check:** true. I compared both templates state by state in the shipped `generic.xaml` (27717-27810, colours at 2332, 5129, 7944). In Light and Dark, every fill, text colour and the 0.083 s colour change are equal. The table library already bases its icon button on `SubtleButtonStyle` (`lib/TableView/src/Themes/Generic.xaml` 97). `HorizontalAlignment` and `VerticalAlignment` are the same in WinUI's two styles, so they need no setter. No code looks for the template's parts `Root` or `Presenter`.
- **Fix:**
  1. Replace the style by:
     ```xml
     <Style x:Key="TinyTorrentSubtleButtonStyle" TargetType="Button" BasedOn="{StaticResource SubtleButtonStyle}">
       <Setter Property="Width" Value="32" />
       <Setter Property="Height" Value="32" />
       <Setter Property="Padding" Value="0" />
       <Setter Property="Background" Value="{ThemeResource SubtleFillColorTransparentBrush}" />
       <Setter Property="BorderThickness" Value="0" />
     </Style>
     ```
     Keep the comment above it.
  2. In `ToastResources.xaml`, rename `SubtleFillColorSecondaryBrush` to `SubtleButtonBackgroundPointerOver` and `SubtleFillColorTertiaryBrush` to `SubtleButtonBackgroundPressed`, in both themes. Without this, More and Close of a toast lose the popup's hover colour, because WinUI's keys point at the brushes of WinUI's own dictionary.
- **Conditions:** the name of the style stays, because `docs/contracts/ui.md` 450 names it. The `Background` setter stays, because WinUI fills the resting button in High Contrast and the contract wants no fill until the button is pointed at.
- **Settled by:** High Contrast changes. Today a hovered button gets the button face colour, which some contrast themes do not distinguish from the page. WinUI uses the highlight colours, as on every other button. One look at a hovered icon button in a contrast theme settles whether it is good.

### 225. In the light theme the popup's text is pure black, but a toast in the window uses WinUI's text colour
- **State:** dropped
- **Second opinion:** This entry says itself that it is hardly visible and that the two never show together.
- **Where:** `engine/src/Desktop/Acrylic.cpp` 17-19 and 157-165 (`Acrylic::Apply`)
- **What happens:** `docs/contracts/ui/feedback.md` 432-437 says that a toast and the popup have one text colour. In Dark both are white. In Light the popup draws #000000, and the toast draws WinUI's `TextFillColorPrimary`, #E4000000, which is #1A1A1A on the popup's background.
- **From the check:** true, but hardly visible, because the two never show together. It is worth two lines, because the rest of the popup already takes its values from WinUI and says so in its comments. The reader's fix was wrong in one point: `RGB(26, 26, 26)` as the foreground would also make the disabled text lighter than WinUI's (165 instead of 155), because `disabled_` is mixed from the foreground. It belongs into none of item 193, item 194 and item 222, which change only the app. It does the same as item 193's row for `TinyTorrentWarningMarkBrush`: the text colour is WinUI's.
- **Fix:** add `constexpr BYTE lightText = 0xE4;` with the comment "WinUI's TextFillColorPrimary in Light: black at this opacity, out of 255. In Dark it is opaque white." Then in `Apply`:
  ```cpp
  auto ink = dark ? RGB(255, 255, 255) : RGB(0, 0, 0);
  background_ = dark ? RGB(32, 32, 32) : RGB(243, 243, 243);
  foreground_ = dark ? ink : Mix(ink, background_, lightText);
  disabled_ = Mix(ink, background_, disabledOpacity);
  ```
- **Conditions:** `focus_` follows the foreground, which then equals WinUI's focus colour in Light (#E4000000). The button fills become lighter by at most 3 of 255. The splash uses the same colour and changes with it. Dark and High Contrast do not change.

### 226. Two places give the peers table its rows, although one says that it is "the table's one delivery"
- **State:** dropped
- **Second opinion:** This entry found no wrong order.
- **Where:** `app/src/Shell/InspectorPane.xaml.cs`, `Refresh` 451-456; `app/src/Shell/InspectorPane/Peers.cs`, `DeliverPeerRows` 518-561
- **What happens:** `Refresh` sets `Peers.ItemsSource` under its own condition. `DeliverPeerRows` does the same and also has the table read the changed sort keys again. The comment says that there is one delivery, so a reader trusts a rule that the code does not keep.
- **From the check:** The two owners are real. The reader's wrong order (steps 3 and 4) is not. `RowsUpdated` only queues `DeliverPeerRows` through a `TurnCallback`. `ShowSwarms` calls `EndRead()` in the same turn, so `IsReplacing` is false when the delivery runs. I found no case where the table keeps an old sort key.
- **Fix:** In `Refresh`, replace the two lines that set `Peers.ItemsSource` with a direct call of `DeliverPeerRows()`.
- **Conditions:** The call is direct and comes before `ShowArrival`, so "No peers" does not flash. The method's own tests cover the state of `Refresh`: `Refresh` runs in the `Loaded` handler, when `IsLoaded` is true.

### 228. The map renderer asks and answers "did it draw?", although the answer is always yes
- **State:** dropped
- **Second opinion:** It changes drawing code that works.
- **Where:** `app/src/Torrents/MapRenderer.cs`, `CanDraw` 194-195, `Draw` 197-205, comment 207-210; `app/src/Torrents/MapPainter.cs`, `CaptureDraw` 93, `Draw` 440-459, `DrawPhases` 500-505; `app/src/Torrents/MapMotion.cs` 212; `app/src/Shell/MainWindow/CaptureComposition.cs` 61-73
- **What happens:** A reader must work out what a picture that was not drawn means. It cannot happen.
- **From the check:** True. `Render` returns first when the view has no size. A new renderer always comes with `_appliedInput` null, so it is prepared before the first drawing. A pass that was cancelled during the preparation also leaves `_appliedInput` null, so the next pass prepares again.
- **Fix:** Let `MapRenderer.Draw` return nothing. Remove `CanDraw`, the branch in `DrawPhases` and the variable `drawn`. Make the drawing delegates `Action`, also in the capture code, and remove its `return true`.
- **Conditions:** The early return in `Render` stays. `_prepared` stays, because `PrepareRoutes` reads it.

### 229. The map model keeps members that no code of the product reads
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `app/src/Torrents/MapModel.cs` 20 and 267 (`Countries`), 381-382 (`Group.Downloads`); `app/src/Torrents/MapHighlight.cs` 17 and 50 (`Chosen`); `app/src/Shell/MainWindow/CapturePeers.cs` 1834
- **What happens:** `MapModel.Countries` is written and never read. `Group.Downloads` is never read, and its comment names a colour that it does not set. `MapHighlight.Chosen` is read only by one capture check, and it can cause a drawing with the same pixels.
- **From the check:** True. All readers of `Countries` use the presentation. The only reader of a `Downloads` on the map uses the one of `Destination`.
- **Fix:** Delete the three members and their documentation. In `CapturePeers.cs` 1834, compare `Highlight.Marked` with the keys of the destinations for which `Holds(mergedPlaces)` is true.
- **Conditions:** `Destination.Downloads`, `MapModel.Destinations` and `Presentation.Countries` stay. `MapHighlight.Of` still reads `input.Chosen` to find the marked destinations. After item 127 and item 229, `MapHighlight` holds only what the picture shows.

### 230. The normal form of a folder path is written twice, and the two must stay equal
- **State:** dropped
- **Second opinion:** One short expression in two files.
- **Where:** `app/src/Shared/FolderChoices.cs` 40 and 132-134 `Normal`; `app/src/Shared/FolderComparer.cs` 38-39 `Key`
- **What happens:** Nothing is wrong today. `FolderChoices` compares its paths through `FolderComparer`, so a later change of one form without the other would break the comparison.
- **From the check:** True for the normal form. The second half of the finding, the closing separator, is one short standard condition in three unrelated files. A change of one does not need the others, so a shared method would only add a dependency. I dropped that half.
- **Fix:** Rename `FolderComparer.Key` to `Normal`, make it internal, call it from `FolderChoices` line 40, and delete `FolderChoices.Normal` with its comment moved to the remaining method.
- **Conditions:** No change of behavior.

### 231. Texts, icon names and one `using` that nothing uses
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** the six app catalogues: `menus.delete_files_key`, `errors.incomplete_add`, `notifications.failed_subtitle_recheck`, `connection_setup.share`, `request_protection.reset_done`; `lib/Glyphs/src/Segoe.cs`: `AlignHorizontalSpaceBetween`, `ArrowRight`, `ChevronLeft`, `ChevronUp`, `EyeOff`, `ListX`, `RulerDimensionLine`, `Save`, `UnfoldHorizontal`; `app/src/Shared/WorkStatus.xaml.cs` line 6
- **What happens:** Each unused message is still translated into six languages.
- **From the check:** True. I searched each key with both kinds of quotation marks in C#, XAML and C++, and each icon name in the app, the engine and TableView. TableView has its own `Segoe` class, so its use of the same names does not count.
- **Fix:** Delete them.
- **Conditions:** Delete each message in all six catalogues, because they must hold the same keys.

### 275. Exit has a separate step, with its own time limit, for the transfer totals
- **State:** fixed on 31 December 2026 and challenged. It compiles, and the checks on GitHub pass; no run tried this case by itself.
- **Where:** `engine/src/Engine/Shutdown.cpp` 260-280; `engine/src/Engine/Alerts.cpp` 126-130 and 694-695; `engine/inc/Engine/State.h` 572 and `ShutdownPhase::Sampling`; `docs/contracts/engine.md` 256-257
- **What happens:** After the pause, Exit asks libtorrent for the final totals, waits up to 2 seconds for them, saves the whole settings document, and only then saves the torrents. The last save of Exit writes the same totals again. That is a phase, a limit, a field and two branches for one number.
- **Fix:** Call `post_session_stats()` right after `session->pause()` and do not wait for the answer. libtorrent handles both calls in this order (`session_handle.cpp` 180 and 524), so the totals are still taken after the pause. The answer sets `transferred`, and the last `SaveDocument` writes it. Remove the phase, its limit, `transfersRequested`, the `SaveTransfers()` call and the repeat after dropped alerts. About 25 lines go.
- **Conditions:** The contract keeps "samples after transfers have paused" and loses the sentence about a missing final sample. What can be lost: the last moments of the lifetime totals, when libtorrent drops that one answer.

### 276. `StartFinalSave` is left over from a retry that no longer exists
- **State:** fixed on 31 December 2026 and challenged. It compiles, and the checks on GitHub pass; no run tried this case by itself.
- **Where:** `engine/src/Engine/Shutdown.cpp` 100-113; `engine/inc/Engine/State.h` 1865
- **What happens:** An earlier version could repeat the final save, and this function prepared each attempt. Now `Shutdown` calls it once, so its two `reset()` calls do nothing, and its comment speaks of "this attempt".
- **From the check:** True. Commit 0e64a619 still had the retry.
- **Fix:** Move the phase change and the loop over the hashes into `Shutdown` and remove the function. About 10 lines go.
- **Conditions:** The phase is still set before the loop, because a refused hash save must count as a failed final save.

### 277. The desktop host tests twice whether Exit runs
- **State:** fixed on 31 December 2026 and challenged. It compiles, and the checks on GitHub pass; no run tried this case by itself.
- **Where:** `engine/src/Desktop/Application.cpp` 736, 774 and 788
- **What happens:** These lines test `IsExiting() || engine_->IsShuttingDown()`. Every way to the engine's shutdown sets `Exiting` or `SessionEnding` first, so the first test is enough.
- **From the check:** True.
- **Fix:** Use `IsExiting()` alone in 736 and 774. Line 788 goes with item 273.
- **Conditions:** Line 358 and the tests in `Window.cpp` 137 and 457 stay, because the two facts differ there.

## Tests and documents (`tests`, items 232 to 267, 269, 270 and 278)

### 232. The IMDb contract still describes IMDb as a provider that the person chooses
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `docs/contracts/imdb-datasets.md`, lines 397-401, 410-462 (section Settings) and the last sentence of phase 2, point 5 (553-554)
- **What happens:** the text says that the person chooses IMDb in Provider, that switching on automatic downloads opens a download dialog, and that the finished import then starts automatic downloads. The code has none of this.
- **From the check:** true. IMDb is not in the provider list. `ChooseAutomaticDownload` can ask only for a key. Download in the row starts at once, without a dialog. Commit 1dfb9f02 changed this behavior and the other contracts, but not this file. `docs/contracts/search-protection/local.md` holds the owner's ruling, and it agrees with the code. The reader's fix leaves point 3 broken, because point 3 refers to "the download dialog of point 1".
- **Fix:**
  1. 397-401: write that `Reload` replaces the file off the window thread and clears the failure of the IMDb data, that the online provider keeps its own failure, and that a running batch keeps its waiting files.
  2. The introduction of Settings: say that the IMDb data has its own row, that it identifies videos whenever it is installed, and link to `library/providers.md`. Delete the sentence about the setup that starting automatic downloads offers.
  3. Delete point 1. From point 2, delete everything from "When the import is complete" to the end of the point, and write instead: "Download and Update leave the provider and the automatic download setting unchanged."
  4. Point 3: say that **Download** starts at once, and that **Update** first opens the dialog "Update IMDb data?", without the reference to point 1.
  5. Replace point 4 with: "When `imdb.db` is missing, for example after an app update changed the file version, the row offers Download again. Saved information stays."
  6. Phase 2, point 5: delete its last sentence.
- **Conditions:** the rules about progress, deleting the kept archives first, and keeping the provider and the switch are true and stay.

### 235. The comment on `Erase` says that a kept file is no failure, but it is one
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `engine/inc/Engine/State.h` 1419-1424
- **What happens:** the comment says that a file its Recycle Bin cannot take stays "without a failure". `Erase` (Removal.cpp 614-617) throws `unrecyclable_kept` for it, and the contract asks for that.
- **From the check:** true.
- **Fix:** write that such a file stays in the Recycle mode and that the call then fails with `unrecyclable_kept`.
- **Conditions:** none.

---

### 236. The settings contract does not know the settings `limit_lan` and `seed_rule`
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `docs/contracts/engine/settings.md` 64-68 and 90-91; `engine/src/Engine/Policy.cpp` 347-362 and 565-587
- **What happens:** the contract says that both limit pairs always include LAN peers, and that reaching the ratio or the seeding time pauses. The program has a setting that takes LAN peers out, a third limit (inactivity), and a rule "any" or "all". An agent that follows the contract would remove two working settings.
- **From the check:** true. Both settings are in the window with their own texts, so they are intended. No document names them.
- **Fix:** say that both pairs include LAN peers by default and that `limit_lan` off takes them out. Say that there are three seeding limits, all off at the start, and that `seed_rule` decides whether one or all of those that are set must be reached.
- **Conditions:** none.

### 237. The comment on `Answer` says that the work starts after the save, but it starts before
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `engine/inc/Engine/State.h` 1860-1862; `engine/src/Engine/Tasks.cpp`, `Answer` 506-512
- **What happens:** for Continue, `ContinueTasks` runs first and the save follows. A deletion even starts at once. When the save fails, the window gets an error although the work goes on.
- **From the check:** true. The order is sound: the last save already holds these tasks, and the new save must hold the work in its new form.
- **Fix:** write "Continue gives the work its turns at once, and the reply comes when that is saved. Abandon changes nothing before its save."
- **Conditions:** none.

### 238. Two comments describe something that is not there
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `engine/inc/Gozler.h` 10-11; `engine/inc/Torrent.h`, the comment of `Metadata` 363-365
- **What happens:**
  1. `Gozler.h` sends the reader to "plan 13". That plan is gone from `docs/plans`.
  2. `Torrent.h` says that the metadata comes "through a call to libtorrent's thread". In the pinned fork, `torrent_file()` takes a mutex and copies a pointer (`torrent.cpp` 7654-7658).
- **From the check:** both true. The rules for running gozler are now in `docs/contracts/library/disk.md`, section "Running gozler.exe", which files.md also links.
- **Fix:** in `Gozler.h`, name that section. In `Torrent.h`, write "otherwise libtorrent's".
- **Conditions:** none.

---

### 239. The contract promises the time of a failed Open, which the Inspector does not show
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `docs/contracts/library/presentation.md`, table States, row "Failed Open" (435)
- **What happens:** the contract says that the error bar shows "the time it was checked". No code stores or shows a time.
- **From the check:** true. `LibraryRow` keeps only the exception, and `RefreshLibraryFailure` shows its text and Retry. The bar answers the person's own click, so a time adds nothing.
- **Fix:** delete "the time it was checked, " from the row.
- **Conditions:** none.

### 240. A comment in the IMDb import names a method that does not exist
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `app/src/Library/Imdb/Dataset.cs`, `Import`, the comment at 440-447
- **What happens:** the comment says "as Key gives them". The file has no `Key`. The keys come from `FileName.TitleKey` (704-705), which the search uses too.
- **From the check:** true.
- **Fix:** write "as FileName.TitleKey gives them".
- **Conditions:** none.

### 241. The contract says that removing the last language restores the default, but the app refuses the removal
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `docs/contracts/subtitles/configuration.md`, line 40; the code is `ChangeLanguages` in `Acquisition.cs` (330-342)
- **What happens:** the contract says "Removing the last explicit language restores the default." The app ignores the change and ticks the language again.
- **From the check:** true. The code is deliberate, and its comment gives the reason: only the choice to follow the interface language selects the default. The table in the same contract describes that choice. The sentence stands in the paragraph of an owner ruling, but it is not the ruling. The owner already approved the same kind of correction on 30 December 2026.
- **Fix:** replace the sentence with: "The last chosen language cannot be removed. Only the choice to follow the interface language restores the default."
- **Conditions:** the ruling and the other sentences stay as they are.

### 242. A comment says that a failed final save shows a popup; it does not
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `engine/inc/Desktop/Toasts.h`, comment of `Toasts::Failure` 43-45
- **What happens:** The comment names "the final save on Exit" as an example of a failure that always shows. The engine then ends with code 1 and shows nothing.
- **From the check:** The contract (`docs/contracts/engine/notifications.md` 12-14) asks for the silent end, so the comment is wrong and the code is right.
- **Fix:** Use a true example, such as "starting the window".
- **Conditions:** None.

### 243. The notification contract does not list the notice for unfinished tasks
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `docs/contracts/engine/notifications.md` 60-134; `engine/src/Desktop/Toasts.cpp` 434-439
- **What happens:** The contract lists each kind of toast. The engine also shows "Unfinished tasks are waiting", which stays until it is closed. The contract says that only failures of the person's own action stay.
- **From the check:** Confirmed. Only `docs/contracts/engine/files.md` 536-537 mentions the notice.
- **Fix:** Add one entry: shown once per start when no window is open, stays until closed because the work waits for an answer, has no switch, opens the window when selected. Link it to `files.md#unfinished-tasks`. Correct the sentence about what stays.
- **Conditions:** None.

### 244. The architecture says that Setup takes the person to Windows' default-app choice; no code does
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `docs/contracts/architecture.md` 853-858
- **What happens:** The text promises a step that does not exist.
- **From the check:** `git grep` for `ms-settings` and `defaultapps` finds nothing in the engine, the app, the documents or the installer. The owner ruling in `lifetime.md` 210-213 says that the person never has to finish it in Windows Settings.
- **Fix:** Delete the clause and link to the ruling.
- **Conditions:** None.

### 245. The TableView flip plan is finished work that says it is not built
- **State:** fixed on 31 December 2026, in the working tree. The three WinUI facts stand in `lib/TableView/docs/tableview-implementation.md`, and the plan is deleted. Its questions 5, 6, 8 and 9 had no recorded answer: a look at each kind of flip, Narrator after a flip, touch scrolling after a sort, and the memory after 5,000 rows.
- **Where:** `docs/plans/tableview-flip-in-place.md`
- **What happens:** The head of the plan says that request 1 is not built. It is built (TableView 7741b79 and 113079a, app 3d00a290). `AGENTS.md` says that a finished plan is deleted, because it misleads.
- **From the check:** The main rules stand in `lib/TableView/docs/tableview-contract.md` about 636-669 and `tableview-implementation.md` about 222-250: placements, the flip, no animation for a sort command. I did not compare each WinUI fact of the plan with them. No document outside `docs/plans` names the plan, so no link breaks.
- **Fix:**
  1. Compare the platform facts in the plan's sections 0, 2 and 6.4 with the two TableView documents. Move a fact that stands only in the plan.
  2. Read the plan's section 8. Name each question there that still needs a build or a look in the report to the owner.
  3. Delete the plan.
- **Conditions:** No fact is lost.
- **Settled by:** the comparison in step 1.

### 246. The architecture and a script comment contradict the owner ruling about who may rebuild the dependencies
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `docs/contracts/architecture.md` 784-785 and 821; `engine/src/Dependencies.ps1` 7-8
- **What happens:** `AGENTS.md` lets an agent run `Dependencies.ps1 -Update` when the libtorrent pin changes. The two places say that only the repository owner runs it. Line 821 starts it with `powershell`, which is Windows PowerShell 5.1; the owner's rule is `pwsh`.
- **From the check:** The ruling came later (87f8b15a, 9 December 2026). The messages in `Build.ps1` 228, `engine/src/Engine.vcxproj` 192 and 203, and `installer/Build.ps1` 175 are right and stay: they are for a build that finds `3rdParty` incomplete, and `AGENTS.md` says to stop and report then.
- **Fix:** In the two places write that it runs only when the pin changes, and point to `AGENTS.md`. Use `pwsh` at 821.
- **Conditions:** A build never starts the script by itself.

### 247. The glossary and the subtitle contracts call the batch button Find; the window says Search
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Second opinion:** One word in several places. This entry's list of places is not complete.
  - `docs/contracts/subtitles/configuration.md` also says Find at 119, 144, 212 and 228.
- **Where:** `CONTEXT.md` 324, 446-453; `docs/contracts/subtitles/configuration.md` 158-177; `docs/contracts/subtitles.md` 44, 62 and 202; `docs/contracts/subtitles/matching.md` 83-88; `docs/contracts/subtitles/files.md` 38
- **What happens:** `app/src/Subtitles/Batch.cs` 51 shows `Act.Search` or `Act.Stop`, and `installer/WhatsNew.md` 38 tells users about the new name. An agent that takes its words from the glossary writes the old name into new text. `CONTEXT.md` 448 also says that subtitles show Force fetch as "Search again".
- **From the check:** No label "Search again" exists in `en.json`; only a hint contains the words. In the subtitle dialog the normal Find of `ChoiceDraft` forces the request when a block allows it (`app/src/Subtitles/ChoiceDraft.cs` 157-170).
- **Fix:** Replace the button name Find with Search in these places. Delete the sentence about "Search again".
- **Conditions:** "Find subtitles" stays as the name of the Settings tab. The glossary still separates this command from Library's search box.

### 248. The capture run needs a file that Git ignores, so it works only on the owner's laptop
- **State:** fixed on 31 December 2026, in the working tree. The file is no longer ignored and goes into the next commit.
- **Where:** `.gitignore` 19; `app/tests/Capture.ps1` 177-178; `app/tests/Store/{ECE5E9CC-3FBB-452B-96ED-7F8E895285EE}.resume`
- **What happens:** In a fresh clone the copy of `*.resume` copies nothing and gives no error. The captures then show another state without a reason.
- **From the check:** I read the file (6605 bytes). It holds no peers, no banned peers, no trackers and no web addresses. Its only path is an evidence folder of this repository. It is safe to commit.
- **Fix:** Commit the file and delete its line in `.gitignore`.
- **Conditions:** None. The line names only this file.

### 249. Two contract links lead to a file that does not exist
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `docs/contracts/background-work.md` 282; `docs/contracts/search-protection.md` 121
- **What happens:** Both link to `../../app/src/Shared/AccountDialog.cs`.
- **From the check:** The files are `AccountDialog.xaml` and `AccountDialog.xaml.cs`.
- **Fix:** Link to `AccountDialog.xaml.cs`.
- **Conditions:** None.

### 250. An engine check named for seed limits sends no seed limit, so it cannot fail for its subject
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `engine/tests/Transitions.cpp` 585-594, "a seed limit's stop answers nothing"
- **What happens:** The check stops a move and runs the minute check. It gives no event for a seed limit. A fault in the seed limit leaves it green.
- **From the check:** The check "the final-folder move continues once after the minute check, then the person" (starts about 474) does the same steps and requires the same results.
- **Fix:** Delete the check.
- **Conditions:** None. The comment at `engine/inc/Engine/State.h` 1268-1270 keeps the rule.

### 251. The documented size of the exhaustive transition check is out of date
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `docs/agents/compilation.md` 153-157
- **What happens:** The text says 36.7 million decisions in 343 seconds. The owner decides from it whether a run is worth its minutes.
- **From the check:** I counted 34 variants, 31 of them events. This gives 31 × (1 + 34 + 34² + 34³ + 34⁴) = 42,681,761. The old number is the same formula with 33 and 30. At the old speed the run takes about 400 seconds; this is an estimate.
- **Fix:** Write "about 43 million" and say that the program prints the exact count. Write the time as an estimate of about 400 seconds until the next run measures it.
- **Conditions:** None.

### 253. `testing.md` says the opposite of what the `edits` review checks about a late edit
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `docs/agents/testing.md` 529-533; `app/src/Shell/MainWindow/CaptureEdits.cs` 294-345
- **What happens:** The text says that leaving the page applies both values. The code requires that the newer input stays as an unsaved edit and that the saved value stays the older one. An agent that trusts the text repairs the check or the product in the wrong direction.
- **From the check:** The code is right. `docs/contracts/ui/settings.md` 665-667 says that a reply cannot refuse or discard newer input.
- **Fix:** Write: "A two-field departure edits Download again when Upload starts saving, then verifies that the departure saves the value it left with and keeps the newer input as an unsaved edit. This catches a reply that discards newer input."
- **Conditions:** Text only.

### 255. One of the five names that the installer build looks for, to refuse diagnostic code, no longer exists
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `installer/Build.ps1` 253, `get_CanStartFeatures`
- **What happens:** The release build searches the published window for five names of the capture build. No source file contains this one any more, so this part can never fail.
- **From the check:** Confirmed. The other four names still exist, and the build also refuses the constants `CAPTURE` and `DEBUG`. One name less loses nothing, so a new name is not needed.
- **Fix:** Delete `get_CanStartFeatures` from the list.
- **Conditions:** When a replacement is wanted, use `set_CanStart`. Never use `get_CanStart`: `DataDownload.CanStart` ships, and every release would be refused.

### 256. The engine check for an interrupted check passes even when the engine forgets that check
- **State:** fixed, challenged and tried in a run
- **Where:** `engine/tests/Checks.ps1`, 'KilledCheck' 3278-3305
- **What happens:**
  1. The script completes a 16 GB torrent, starts Verify and kills the engine when the check is past 5%.
  2. The resume file still holds the older record that all pieces are there. The first checkpoint comes only after 30 seconds (`checkpointInterval`, `engine/src/Session.cpp` 19), and `docs/contracts/engine/files.md` 566-575 says that the older claims stay.
  3. When a fault drops the interrupted check at the next start, the torrent shows as complete at 100% with no unfinished tasks.
  4. The script waits only for "complete, 100%, not checking", so it passes at once.
- **From the check:** Proven by reading, not by a run. The line `Wait-Row $zeros { status -eq 'checking' }` in 'UnfinishedTasks' already tests the same thing correctly.
- **Fix:** After `Start-Engine`, first wait until the row has the status `checking` or `waiting_check` with a progress below 1, with the message "The check did not continue after the restart". Then keep the present final wait.
- **Conditions:** The first wait must start right after `Start-Engine`, before the check can end. A check of 16 GB lasts long enough.

### 257. Two checks that TinyTorrent does not rescan folders read the database before a wrong scan could finish
- **State:** dropped
- **Second opinion:** The first wrong idea of the list. At that point the script has shown nothing yet, so there is no background check to wait for.
- **Where:** `app/tests/SourceChecks.ps1` 1520 ("A normal refresh rescanned a movie folder") and 1570 ("… or a refresh scanned a folder Library does not display"); `Wait-Inspection` is defined only at 1577
- **What happens:**
  1. Both checks call `Reconcile` and read the database at once.
  2. The scan of the displayed folders runs after `Reconcile`, on its own task (`Acquisition/Storage.cs`, `ReconcilePass` → `QueueInspect`; `Discovery.cs` 35-90).
  3. When a fault scans a folder there that it must not scan, the check normally reads before that scan ends, and passes.
- **From the check:** Proven by reading, not by a run. The later checks at 1581 and 1596 already wait with `Wait-Inspection`.
- **Fix:** Move the definition of `Wait-Inspection` above its first use, and call it before both `Require` lines.
- **Conditions:** `Wait-Inspection` returns at once when nothing was queued, so the run does not get longer.

### 258. The workspace contract says that Help holds subtitle setup, and the Help menu does not
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `docs/contracts/ui/workspace.md`, the end of "Panes and filters" ("Help places subtitle setup before application updates and About ..."); `MW/Actions.cs` 126-143
- **What happens:** the contract describes a Help command that the menu does not have. The Help menu holds Check for updates and About.
- **From the check:** true. The same contract says earlier that "Help contains About", without subtitle setup. Subtitle settings are reached from Settings, from the title-bar search and from messages. Help is not where Windows programs keep settings.
- **Fix:** remove the two sentences about subtitle setup from the contract. Write "Help holds Check for updates and About". Keep the sentence about the Settings index card.
- **Conditions:** no change to the program.

### 259. The pipe contract's list of toast fields leaves out `recovery`
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `docs/contracts/pipe-api.md` 540; `engine/src/Desktop/Window.cpp` 350-367
- **What happens:** the engine sends `recovery` in every toast, as null or as `{torrent_ids, destination}`. The contract's field list does not have it. It is described only at `redownload`, about 80 lines earlier.
- **From the check:** true.
- **Fix:** add `recovery` to the list, and say that it is null except for a failed move that Download can continue, as `redownload` describes.
- **Conditions:** none.

### 261. The settings contract lists a setting that must not exist
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `docs/contracts/ui/settings.md`, "Preferences and advanced mode" (about 455), against the Owner ruling at 13-15
- **What happens:** the ruling says that TinyTorrent does not preallocate disk space and offers no setting for it. The list of advanced settings still names "allocation". No such setting exists in `Editor.cs`.
- **From the check:** true. A later agent could add the setting because of this list.
- **Fix:** remove "allocation," from the list.
- **Conditions:** none.

### 263. Two contracts say a .torrent file can be deleted permanently in Recycle Bin mode; the engine and a third contract say it stays
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `docs/contracts/ui/torrents.md` 165-168; `docs/contracts/pipe-api.md` 485-493; against `docs/contracts/engine/files.md` 114-116 and `engine/src/Engine/Commands.cpp` 700-717
- **What happens:** `torrents.md` says such a .torrent file "is deleted permanently only when they are". `pipe-api.md` says the .torrent files are deleted "in that mode", and that `recycle_or_permanent` deletes a file that cannot be recycled. The engine changes `recycle_or_permanent` to `recycle` for the .torrent files, so such a file stays.
- **From the check:** true, and the code is the intended side. Its comment and `files.md` give the same reason: the dialog promised the Recycle Bin. `RemovalDraft.TorrentFiles` shows "Recycle Bin" for these files even when downloaded files go permanently. A person who follows the two wrong texts would write code that breaks that promise.
- **Fix:**
  - `torrents.md`, replace the last sentence of the paragraph: "A .torrent file that cannot be recycled stays on disk, because the line under its check box says that it goes to the Recycle Bin."
  - `pipe-api.md`, after "deletes it permanently instead": "The .torrent files are the exception: with `recycle_or_permanent` they are handled as with `recycle`, because the dialog counts only downloaded files as deleted permanently."
- **Conditions:** no code changes. With `permanent`, the .torrent files are still deleted permanently.

### 264. A selected square in Pieces can pass to another torrent, and two statements about the inspector are false
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Second opinion, this replaces the fix below:** Correct the two texts. Leave the code: the case is rare and harmless.
- **Where:** `app/src/Torrents/PiecesMap.xaml.cs`, `Show` 139-144; `docs/contracts/ui/torrents.md` 1150-1152; `app/src/Torrents/SpeedGraph.xaml.cs` 20
- **What happens:**
  1. The contract says that leaving the view or choosing another torrent clears the selected square. A change of tab keeps it. Another torrent with the same number of pieces keeps it too.
  2. The comment in `SpeedGraph` names `docs/contracts/ui.md` as the owner of the Speed rules. They are in `docs/contracts/ui/torrents.md`.
- **From the check:** True. The pane shows no data notice between two torrents, so the map never receives null. The square on another torrent is rare and harmless.
- **Fix:**
  1. In `Show`, add a third test to the condition that clears the selection: `|| _data.Files != data.Files`. `Inspector` reads the piece files once for each torrent and keeps that object, so another object means another torrent. No new parameter is needed.
  2. In the contract, write: "choosing another torrent clears it; leaving the view and coming back keeps it".
  3. Correct the path in the comment.
- **Conditions:** A poll of the same torrent keeps the square, because it passes the same `PieceFiles`. A resize keeps it on the same pieces. A null `_data` must be tested first.

### 266. The comment about missing keys in the project file is wrong
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `app/src/TinyTorrent.csproj` 36-39
- **What happens:** The comment says that TMDB, OMDb and MDBList are unavailable without built-in keys. They also accept the person's own key (`docs/contracts/architecture.md`, "Third-party provider access"). Only OpenSubtitles becomes unavailable (`app/src/Subtitles/Supplier.cs` 31).
- **From the check:** True.
- **Fix:** "A missing file or key leaves OpenSubtitles unavailable, and every other provider needing the person's own key, which the Library and subtitle Settings show."
- **Conditions:** none

### 267. The pipe contract lists two languages, but the engine accepts six
- **State:** fixed and challenged. It compiles, and no check or screen walk found a fault; no run tried this case by itself
- **Where:** `docs/contracts/pipe-api.md` 639
- **What happens:** The contract says `en`, `es`. The engine accepts en, es, nl, zh, pt and fr (`engine/src/Strings.cpp` 13-19).
- **From the check:** True.
- **Fix:** Write "language (the tag of a shipped catalogue)" with a link to `localisation.md`.
- **Conditions:** none

### 269. Four of the app's own screen walks fail, or fail sometimes, so they cannot show a new fault
- **State:** fixed on 31 December 2026.
- **Where:** `app/src/Shell/MainWindow/CaptureSettings.cs` 1036, `CapturePeers.cs` 570 and 1825, `Capture.cs` 2210-2212; started by `app/tests/Capture.ps1`
- **What happens:**
  - `settings-prototype` always fails. It looks for a `ProgressBar` in the torrent list, and the list draws its progress with two rectangles now (`MainWindow.xaml` 577).
  - `peers` failed in 1 of 1 runs before the fixes and 2 of 2 after them, at "The whole-world map showed no merged destination".
  - `map` fails most times, at "Live rate updates postponed every fade step": 9 of 10 runs before the fixes, 8 of 11 after them.
  - `details` fails most times, because it reads the file rows before the list has made them: 2 of 3 runs before the fixes, with the file of item 248 in place, and 8 of 9 after them. When it gets past that point, it passes.
- **Fix:**
  - `map` had found a fault in the map: new speeds replaced a colour step that was due, and the step then waited its full time again. `MapFade.NextStep` now counts from the step last shown.
  - `peers` expected the grouping that was the default before 12 November 2026. It now sets the largest one itself.
  - `settings-prototype` compares the column widths without the ProgressBar that no longer exists.
  - `details` and `peers` looked for a control before it was on screen. `CaptureControl` waits for it.

### 270. A torrent row cannot be selected through Windows' accessibility interface
- **State:** fixed on 31 December 2026 in TableView. In the running program, selecting, adding and removing a torrent works from another process.
- **Where:** `lib/TableView/src/Body/Surface.cs`, `ItemPeer`
- **What happens:** A program such as a screen reader asks Windows to select a row. The request gives no error, the row says `IsSelected=False`, and Properties stays disabled. Seen in every run on both versions.
- **Cause:** the table's row peer inherits WinUI's own selection provider, and Windows called that one. It selects in WinUI's list, which the table leaves empty.
- **Fix:** an object that is not the peer provides the selection, as the app's menus already do.

### 278. Four texts about Exit describe something that the code does not do
- **State:** fixed on 31 December 2026 and challenged. It compiles, and the checks on GitHub pass; no run tried this case by itself.
- **Where and fix:**
  - `engine/inc/Desktop/Application.h`, the comments on `EndWindow` and `Watch`: the window is ended 1 second before the limit, not at it.
  - `engine/src/Desktop/Window.cpp` 625 and `engine/inc/Desktop/Window.h` 107: they say that the watchdog ends a frozen window. `EndWindow` normally does.
  - `docs/contracts/engine.md` 256-257: a missing final sample does not use the failure path. The code logs `sample_timeout` and goes on. Item 275 removes the case.
- **Conditions:** After items 271 and 275. The words "A normal Exit ends in 1 to 2 seconds" in `lifetime.md` stay, because they stand in the paragraph of an Owner ruling. Of 20 Exits measured on 31 December 2026, most took 2.5 to 3 seconds, the start of `--exit` included.

## Uncertain

From the review of the Exit code, 31 December 2026:
- Exit while the torrents still load first starts them all and then stops them. Nothing changed by then, so nothing needs saving. No case was found in 261 logged Exits. An Exit in that moment that takes noticeably long settles it. The fix: both load completions in `Session.cpp` return when `IsShuttingDown()`, the read loop stops on `exitStop`, and the `!session` branch of `ContinueShutdown` drops its test for `Startup::Failed`.
- Whether a check can catch the fault of 31 December 2026, where Exit right after the start saved only 8 torrents a second. It needs more than 80 torrents that keep waiting, for example on a missing drive, and no race with the start, which `docs/agents/testing.md` forbids. Whether `Locations::Locate` keeps such torrents waiting settles it.
- Signing out ends the engine after 4 seconds. Two steps of Exit that both reach their 2 seconds use up that time, so the final save would not start. This follows from the constants and was never seen in the log. The checkpoints of every 30 seconds then hold the progress.

A finding without an item:
- LIB-2: whether OMDb sends an unknown error text for one broken title. The app then holds OMDb for all files, which `docs/contracts/search-protection.md` asks for on purpose. One saved OMDb answer to a request by IMDb ID, with an unknown error text while other titles work, settles it. Then add only that exact text to the first line of the switch in `app/src/Library/Omdb/Provider.cs`, `Refusal`, and keep `_ => VideoFailure.Unavailable`.

Open details of items. The fix is right either way unless the line says otherwise:
- Item 122: whether Windows removes the oldest entries of a full Recycle Bin during one deletion. The fix depends on it. A small virtual disk settles it (decision F).
- Item 111: the engine itself was not run. The wrong byte and the way out of the message loop were measured in a small program.
- Item 121, item 154, item 128, item 157, item 158, item 161, item 162 and item 127: the repeated work is certain, its time was not measured.
- Item 124: 128 ms for each folder was measured on a synthetic database in Python, not in the app.
- Item 123: the processor load of the endless retry was not measured.
- Item 120: that a folder which answers still opens with the new flag. One click on Open folder settles it.
- Item 132: how often Windows refuses the tray icon at sign-in. A log line with the result of `NIM_ADD` settles it.
- Item 134: the new command form was tested with the policy Restricted, not under a real group policy.
- Item 116, item 133, item 173 and item 174: read in the source of Inno Setup 7.1.0, not seen in a run of Setup.
- Item 217: whether GitHub gives a digest for the present TinyTorrent release. Look at the release's API answer before the change; the fix depends on it.
- Item 136: whether a toast can be clicked over an open dialog.
- Item 140: that no focus mark shows on the five holders. One Tab press settles it.
- Item 148: how visible the old tab's mark is.
- Item 125: the exact window width at which the Add dialog hides its left side.
- Item 185, item 194, item 187, item 223 and item 224: how the changed parts look. The captures settle it; item 224 also needs a look in a contrast theme.
- Item 193, item 194 and item 222: that every renamed key resolves. A search for the old names finds a miss, but only a start of the app proves it.
- Item 186, item 223 and item 189: no native reader checked the translations.

Still open from the review of 30 December 2026 (items 1 to 110, all fixed):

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

## Refused

A proposal that stands here is not made again. A refusal ends only when the code that its reason names has changed, or when a new measurement or a failing case shows that the reason is wrong. A closed GitHub issue with the state "not planned" is a refusal too, so a review reads those issues as well.

Each line says what was proposed, where, and why not. Where no other source stands, the reviewers of 30 December 2026 refused it. Paths without a first folder are below `app/src`.

### Refused completely

- **Item 134.** Start Setup's Windows check in a form that a script policy cannot block. `installer/Requirements.ps1`, `installer/Setup.iss`. It changes the start of the check on every PC, for a group policy that almost no home PC has.
- **Item 161.** Find a torrent's top folder without reading every file path. `engine/src/Torrent.cpp`, `Folder`. GitHub issue 505, 8 November 2026: it "names no measured delay or memory cost that a person sees". Nothing was measured since.
- **Item 186.** Give the popup and the window the same words in all six languages. `engine/src/Resources`, `app/src/Resources`. Nobody sees the two texts together, and about 25 edits need a native reader.
- **Item 195.** One function for the source and destination paths of a move. `engine/src/Engine/Move.cpp`, `PrepareMove`, `ContinueMove`. No fault, in the code that decides which old files go. Only together with other work there.
- **Item 196.** Remove the statement in `StartMove` that erases a give-back. `engine/src/Engine/Move.cpp`. It has no effect and does no harm.
- **Item 201.** Remove the catch for file errors in `ReconcileOnce`. `app/src/Subtitles/Acquisition/Storage.cs`. No person can meet it, and the removal takes away a net.
- **Item 212.** Move the window's shortcuts to a method of their own. `app/src/Shell/MainWindow.cs`, `AddShortcut`. It rewrites every shortcut and the person gains nothing.
- **Item 223.** Show the speed test's information in the shared flyout. `app/src/Settings/ConnectionPage.xaml`, `app/src/Shared/Disclosure.cs`. The flyout works. The change needs new texts in six languages, and the joined texts are too wide for the shared one.
- **Item 224.** Base the subtle button on WinUI's own style. `app/src/App.xaml`, `TinyTorrentSubtleButtonStyle`. About 25 uses, no gain, and the buttons in a toast can lose their colours. GitHub issue 147 found no defect in this style.
- **Item 225.** Give the popup WinUI's text colour in the light theme. `engine/src/Desktop/Acrylic.cpp`. Hardly visible, and the popup and a toast never show together.
- **Item 226.** Let only `DeliverPeerRows` give the peers table its rows. `app/src/Shell/InspectorPane.xaml.cs`. No wrong order was found.
- **Item 228.** Remove the answer "did it draw?" from the map renderer. `app/src/Torrents/MapRenderer.cs`, `MapPainter.cs`. It changes drawing code that works.
- **Item 230.** One owner for the normal form of a folder path. `app/src/Shared/FolderChoices.cs`, `FolderComparer.cs`. One short expression in two files.
- **Item 257.** Wait for a scan before two checks. `app/tests/SourceChecks.ps1` 1520 and 1570. The script has shown nothing at that point, so no scan runs that a check could miss.
- **LIB-7.** The batch plan stores one provider's wait on every file. Reason: true, but harmless. The change touches eight places (`VideoFetch`, `Store.Fetchable`, `VideoLookup.Plan`, `Browser.Plan`, `FetchBatch`, `BatchDialog`, a capture sample and `SourceChecks.ps1` 742) and adds a new type, to save one line in the dialog. The person sees no difference.
- **WIN-9.** The arrow icons of the title bar speeds are read as unnamed characters. Reason: not true. WinUI itself hides the text of a `FontIcon` from accessibility tools: `3rdParty/microsoft-ui-xaml/src/dxaml/xcp/core/core/elements/icon.cpp` 830-833 sets the inner text block to `Raw` for this purpose. The attribute on the other icons changes nothing for the person.
- **WIN-14.** The product keeps a dialog property that only the capture review reads. Reason: true, but the present form is the simplest. It is one property and one assignment. `#if CAPTURE` around both adds more lines than it saves and splits an object initializer. The capture code cannot tell the two dialogs apart by `IsClosing`, because the Add dialog is still open when the close begins.
- **SET-8.** Connection setup has two nearly identical row templates. Reason: the two rows differ on purpose, and each template can be read by itself. One template needs an icon that hides, a margin that depends on the icon, and two new functions. That is harder to read than about 40 repeated lines of XAML that rarely change.
- **SET-9.** The Settings categories are listed in several places that must stay in the same order. Reason: no fault today. The enum's order cannot change anyway, because the saved window placement stores its numbers (`Enums.cs` 315-316), so a new category goes at the end of both lists. A comment says so beside the list. The reader also says that the change is worth it only when a category changes.
- **SET-10.** Three small rules are written twice. Reason: the one case with an effect is not true. While a fixed choice applies, `Week.Draw` sets the help text to empty and returns before it reads `Hint` (`Week.cs` 336-337), so a screen reader never hears "Drag" then. The other two need no change: `CanCheck` and `CanEditAddress` are two questions with the same answer today, and moving the two-line `SlowDescription` to `Editor` needs three properties and three notices.
- **CTRL-6.** The rule "a description wraps, a summary stays on one line" is written three times. Reason: the look already has one owner, the two text styles, so the claim that a change of the look must be made three times is false. What repeats is a choice of four lines, and the three controls differ in the rest (visibility, help text). The earlier review dropped what is very likely the same finding: this section, E12, "four repeated lines in three controls. A helper saves little."
- **DUP-7.** The app has its own copy of the table library's class for the Windows drag distance. Reason: settled. `docs/contracts/architecture.md` 517-519 says that each reads the Windows drag distance itself, "because the table uses no app code and publishes no Windows metric". The reader did not see it. The class is two calls to Windows, so there is no rule that could drift, and the fix would widen the public API of a library that other products use.
- **DUP-8.** The walk from an element up to its parents is written out in nine places beside the class that owns it. Reason: the copies share only a `for` loop over `VisualTreeHelper.GetParent`, the platform's normal way to do this. Each place has another stop and another action, and no bug fix would have to reach them all. By the owner's preference, readable code is better here than one owner. One of the nine would even have to stay a loop, and `PositionOutline` runs after every layout of the page, although the reader says that none runs often.
- **DUP-9.** The separator " · " between facts is typed in 20 files, and also stands as a translated message under nine names. Reason: no fault. All nine messages are equal in all six languages, so no screen shows two separators. Messages with placeholders are what `docs/contracts/localisation.md` asks for, and a typed " · " in a join is easier to read than a constant. The change would touch more than 25 files and nobody would notice it.
- **INSP-6.** When the session speed history cannot be read, the message is titled as a torrent failure. Reason: The history is a list in the engine's memory, and I found no failure of this read other than an engine that stops answering for 15 seconds. Hardly anybody meets it. The message text and Retry are correct. A new text in six languages costs more than it gives.
- **INSP-10.** The method that finds the peers of a chosen place is hard to follow, and it keeps test state in the shipped program. Reason: No fault is shown; the reader found none and I found none. The method orders background searches, cancelled choices and withdrawn tables. A rewrite can break that order, and only long capture runs could check it. The test state costs one small object for each change. B13 and I18 are refused for the same reason.
- **A6, G7.** Check the signature of the downloaded setup off the window's thread. `Shell/Updates.cs`, `CheckInstaller`. The installers are not signed (`installer/README.md` 136), so nobody reaches this path. A signed file of 365 MB took 8.9 s, so 24 MB would take about half a second, just before Setup closes the window.
- **A7.** Keep one torrent out of two "Files not moved" messages. `Shell/Notifications.cs` 54-60, 241-242. Both messages are true, and an accepted Download removes the torrent from both. The fix would move a toast that the person may be using.
- **A9.** One owner for preparing the download folder. `Shell/Updates.cs` 254-268, `Shell/GozlerSetup.cs` 138-152. About six repeated lines, no fault. `Release.Download` would get a second job.
- **B4.** Ask the question about unfinished work after a cancelled file picker. `Shell/MainWindow/Dialogs.cs` 70-74, `Shell/MainWindow.cs` 638-699. It needs an engine crash while a picker is open. The next dialog, reconnect or start asks the question.
- **B13.** Remove two redundant copies of the search text. `Shell/MainWindow.xaml` 109, `Shell/MainWindow/Workspace.cs` 345, 546. No fault. Only a run can prove that the box still follows the page.
- **B14.** Move the Library filters to a control of their own. `Shell/MainWindow/Library.cs`, `RefreshLibraryFilters` 378-562. Nothing is wrong for the person. It is a rewrite of 185 lines with a WinUI rule about clearing the selection.
- **C9.** A shared function for the two old-layout steps. `Shell/InspectorPane.xaml.cs` 55-71. Five lines twice, only for old layouts, so they do not grow.
- **E9.** Let Remove keep .torrent files that its dialog does not show. `Torrents/RemovalDraft.cs` 87, 102, 195-211. Remove follows the person's saved choice. The fix would keep files that this choice says to delete.
- **E12.** One owner for "a description wraps, a value stays on one line". `Controls/SettingsLink.cs` 73-84, `SettingsRow.cs` 302-333, `SettingsSection.cs` 70-88. About four lines in each, and each control has its own rule for visibility. No fault.
- **H10.** Move the capture sample data out of the Library store. `Library/Store.cs` 46-95, `Library/Browser.cs` 101-104. Capture builds only. The move removes no line, and the data needs the store's private tables.
- **I17.** Split subtitle acquisition into classes. `Subtitles/Acquisition.cs` and `Acquisition/`. `Discovery.cs` would need about 18 members passed in, to hide three fields. The risk is in the lock order and the closing order, which no short test covers.
- **I18.** Put a folder scan on `CancellableWork`. `Subtitles/Acquisition/Work.cs` 203-207, 256-324. It moves the special case and saves one `if` and one property.
- **J5.** Split `Shell/MainWindow/Capture.cs` and `CaptureComposition.cs`. Only agents run this code. A large diff, no change in behavior, and only capture runs could check it.
- **J6.** Share the waits and resizes of the capture journeys. `Shell/MainWindow/Capture*.cs`. The copies differ by journey, and no failing case is shown.
- **K8.** One `app/tests/Common.ps1` for all check scripts. `Require` is three lines, each script can run alone, and `New-Value` differs between its two scripts.
- **K9.** Share the fixtures and reflection helpers of the capture files. `CapturePeers.cs`, `CaptureSelectionFrame.cs`, `CapturePeerSwitch.cs`, `CaptureComposition.cs`. No fault is shown.
- **K10.** Split the `peers` journey. `CapturePeers.cs` 1099-2312. About 1,200 lines of test code that only a long `peers` run could check.

- **Item 122.** Count the sizes of all files together before a deletion to the Recycle Bin, and test what Windows does when the bin is too small. `engine/src/RecycleBin.cpp`, `engine/src/Engine/Removal.cpp`. The owner refused it on 31 December 2026: a deletion to the Recycle Bin sends the files there, and what Windows does with its bin is not TinyTorrent's concern.

From the review of the Exit code, 31 December 2026:

- **The window tells the engine when it holds unsaved input.** `engine/src/Desktop/Window.cpp`, `docs/contracts/pipe-api.md`. It removes about 16 lines and adds more: a pipe message at each change, a sender in the app and a copy of a fact that the window owns and that can be late. A healthy window already answers at once, so only a frozen one costs time, and item 271 shortens that.
- **End the process right after the save, without libtorrent's teardown.** `engine/src/Engine/Shutdown.cpp`, `engine/src/Desktop/Application.cpp`. It removes about 45 lines and saves up to a second after the window and the tray icon are gone. A tracker that answers slowly then misses the stop and the upload since its last announce, which counts on private trackers. Port mappings stay on the router for up to an hour.
- **Save only changed torrents at Exit.** `engine/src/Engine/Checkpoints.cpp`. libtorrent does not mark the growing seeding time as a change, so a torrent that seeds without uploading would lose seeding time, which the seed limit reads. Only stopped torrents could be skipped, at 5 ms each, and none of the owner's 104 torrents was stopped on 31 December 2026.
- **Remove the tray icon when Exit starts.** `engine/src/Desktop/Application.cpp`. `lifetime.md` says that it stays until the final save ends, in the paragraph of the ruling "Close and Exit hide the window at once". Cancel in the window would have to add it again.
- **One central place instead of about 40 tests of `IsShuttingDown()`.** `engine/src/Engine`. Each test stops one completion or pass from starting new work. A central place would have to wrap every completion of a worker.

### Refused until somebody measures it

These items stand in [review-later.md](review-later.md).

- **Item 154**, the part in `FinishFiles` (`engine/src/Engine`). GitHub issue 517, 8 November 2026: the same reason as for item 161. Not measured since.
- **Item 162**, `Respond` and `Tree`. GitHub issue 580, 22 December 2026: "no visible cost has been reported for a large file list."
- **Item 192**, `UpdateAssociation`. GitHub issue 426, 14 October 2026: "Its material benefit is unmeasured." That proposal was a cache; item 192 proposes another change with the same open question.

### Refused in part

The rest of the finding was accepted and is fixed.

- **A1.** Identify a closed message by its facts. `Shell/MainViewModel/Notifications.cs`. `FeatureFailure` holds an exception and `MissingCondition` a dictionary, and both compare by reference. Use a kind and the content.
- **A8.** A `TurnCallback` for `SyncMessages`. `Shell/MainViewModel.cs` 803-807. The sync would be late, and the "starts later" toast is announced directly after it.
- **A10.** A typed layer for all notifications. `Shell/Notifications.cs`, `Receive`. Other consumers read the engine's JSON directly too, so this would be a second way for the same job.
- **B1.** `BringToFront` inside `AskDraft`. `Shell/MainWindow/Dialogs.cs`. `CaptureDialogLayout.cs` 213 calls `AskDraft` for pictures.
- **B12.** Remove `DialogInteraction.IsDraftDecision`. `Capture.cs` 1615, 1632, 1667 and 1680 read it. Only the dead branch in `Shell/MainWindow.cs` 828-832 goes.
- **C2.** Show peers as Known with zero rates after a disconnect. `Shell/Inspector.cs` 532-543. Known hides progress and totals and claims "Address found, not connected". Zero rates would change the order of the rows.
- **C5.** Only delete the line that clears the speed history. `Shell/Inspector.cs` 541. The live legend would then show the newest average as the present speed.
- **D4.** Remove `MapArcs.ForgetUnstyled` with the other device handlers. `Torrents/MapPainter.cs`, `MapArcs.cs`. It stays.
- **D5.** Replace `RemoveAll` in `MapDots.Update`. It runs only for new rates, not for each frame.
- **D6.** `#if CAPTURE` around the two ready promises, and removal of `MapWork.Ready` and `MapPainter.Released`. About ten places would be harder to read, and a polled value needs the same fact.
- **D7.** Move `Reach` and `Observation` out of `MapModel`. `Presentation.Marks` and `Group` use them.
- **D8.** Put `MapLand.Filled` and the drawing loops on the shared "does it show" test. They count the turns or need the turn itself.
- **D11.** Add Zoom and Fit to the map's menu. `Shell/InspectorPane/Peers.cs`, `PeerMenu` 102-247. The wheel, the double-click, the keys and the Fit button do it already. X2 left the last word to the owner and recommended no.
- **E1.** Let Add wait for `Pass`. `Torrents/AddDraft.cs`. `Close` withdraws that read, so an Add could end as "Torrent not added".
- **E2.** Fill in the .torrent size after the dialog is open. `Torrents/FileDraft.cs` 128. The value is a few kilobytes and not worth its state.
- **E3.** Only set `IsExpanded = false`. `Controls/FileSelection.cs`. The contract says that a collapsed folder forgets its rows. A closed folder that keeps them takes window space.
- **E6.** A failure state on each source and a new title in six languages. `Torrents/AddDraft.cs` 417-423. One field is enough, and the error's own first sentence is the title.
- **E11.** Remove `VerticalAlignment="Top"` at `Shell/InspectorPane.xaml` 277: it is a real exception. The fixer also refused a `TextTrimming` setter in `TinyTorrentTitleDetailTextStyle`, because `BaseTextBlockStyle` sets it already.
- **E14.** An icon token for the strip glyph. `App.xaml` 955-957. `docs/contracts/ui.md` ties its 16 pixels to the clip in `Pane.RefreshChrome`.
- **F1.** Convert line ends in the `Input` setter. `Settings/Editor.cs`. The box and `Input` would differ, and the caret could move.
- **F2.** Open the folder tree at each visit to Settings. `Settings/FolderTree.cs`. It loses the expanded folders and the scroll position.
- **F3.** Read the Windows registration again at each snapshot while it is unknown. `Settings/WindowsIntegration.xaml.cs`. A read that keeps failing would raise a toast every second.
- **F4.** Find a replaced period by comparing objects. `Settings/Week.cs` 104-116, `Reschedule`. A save replaces every period, so compare the position and the count. Change this only when the schedule is being changed anyway: the drag code breaks easily and the gain is small.
- **G1.** Remove `AllowThousands` from `TryInteger`. `Shared/Strings.cs`. `1,000` is correct input for a whole number, and the app shows it that way.
- **G4.** Change `Judge`. `Shared/Network`, request policy. A clock correction of one second would end a provider's wait of 24 hours.
- **G5.** Ask DNS for the families of all local addresses. `Shared/Network/Dns.cs`. An adapter with IPv6 nearly always has an `fe80::` address, so the IPv6 question would still be asked.
- **H4.** Change the contract of the Library adapters for OMDb's quota. `Library/VideoLookup/Requests.cs`. `ProviderCall.Quota` exists already.
- **H11.** Let automatic identification use a saved choice without a search again (commit 2f41baf1 removed it). The saved search already avoids the request, and one learned choice can be the wrong movie. X2 left the last word to the owner and recommended no.
- **I2.** The reader's new cue pattern. `Subtitles/SubtitleFile.cs`. It refuses files that are accepted now, such as those with two empty lines between the number and the time.
- **I4.** Drop the year for SubSource and SubDL. There the year chooses between shows of the same title before anything else has.
- **I5.** A new structure instead of the target array and `TargetIndex`. `Subtitles/Acquisition/Targets.cs`. Measured in a copy: 15 ms for 500 movies x 2 languages x 4 ranks, 212 to 249 ms for 20 languages. After I1 only the 15 ms are left, and the code moves the person's files.
- **I10.** Ask for `CanHash` also for a job that already holds a reference. `Subtitles/Acquisition/Acquire.cs` 216-269. A job that only downloads would wait a minute at a time.
- **I13.** Save "no subtitles" when every link of a SubDL answer is bad. `Subtitles/Suppliers/SubDL.cs` 114-120. The saved answer would block later searches.
- **I15.** Merge the two fields of the save warning. `Subtitles/Acquisition/Work.cs`. One more line in the loop of `RefreshWork` is enough.
- **I16.** Move the records of all groups in one transaction. `Subtitles/Acquisition/Files.cs` 69. Few movies move.
- **I20.** One static list of suppliers (`CreateAll`, `AllLanguages`). `OpenSubtitles` keeps its sign-in sessions in the instance, so every `Acquisition` would share them.
- **J2.** Move every restore of the capture journeys out of `finally`. `CaptureEdits.cs` 602-657, `CaptureLibrary.cs` 467-485. Only these two blocks throw on purpose there.
- **J4.** Use `closed.IsCompleted` for the two account states. `CaptureStates`. Their `Save` throws, so the check would always pass.
- **K1.** A shared lock function. `app/tests/Capture.ps1`. Creating the folder and testing `HResult` is enough.
- **K2.** Remove the native measuring path. `app/tests`, performance review. `Performance.md` keeps it on purpose. A switch refuses it by default.
- **K5.** Drive the product's download path in the IMDb check. `ImdbChecks.ps1`. It needs the network layer replaced, for a rule that reading settles.
- **K6.** Split `SourceChecks.ps1`. 1,888 ordered lines on one database, where each case can depend on the rows before it.
- **K7.** Shared helpers for `LibraryTiming.ps1`. The script was not used, and the file was then deleted.
