# Review items for later

39 items of the review of 30 December 2026 that are not fixed. Each is true, but either nobody can yet say that the change is right, or the change risks more than the fault costs. The fixed items are in [review-fixes.md](review-fixes.md), and the item numbers are the same.

- **Fault in the product, the fix risks more than the fault costs:** 137, 149, 154, 158, 162, 163, 168, 181, 182.
- **Simpler code or tests, nobody notices a difference:** 192, 193, 197, 199, 200, 203, 204, 205, 206, 207, 208, 209, 210, 211, 213, 214, 217, 219, 220, 221, 222, 227, 233, 234, 252, 254, 262. Do each one only when somebody changes that code anyway.
- **Waits for the owner:** 122, 260 and 265, with the questions below.

| | Question | Recommended answer | Owner's answer | Item |
|---|---|---|---|---|
| D | An Owner ruling about Settings still says "acrylic", but the default is Mica. May it say "the background that the person chose"? | Yes. The rule itself does not change. | | item 260 |
| E | May SOCKS5, SOCKS4 and HTTP stay in Latin letters in Chinese? | Yes. The person must find the word that the proxy service gave. | | item 265 |
| F | May an agent mount a small virtual disk to test how Windows handles a full Recycle Bin? | Yes. It touches only that disk, and nothing is built before the answer is known. | | item 122 |

### 122. A deletion to the Recycle Bin can lose the first files when all files together are larger than the bin
- **State:** postponed, waits for decision F
- **Second opinion:** Nobody knows yet what Windows does here. A wrong guess would delete files for good. Test first, after the owner's answer to decision F.
- **Where:** `engine/src/RecycleBin.cpp`, `Takes` 44-47; `engine/src/Engine/Removal.cpp`, `Sort` 484-516 and `PreviewDeletion` 724-772
- **What happens:**
  1. The bin of a drive holds 50 GB. The person deletes 20 files of 5 GB.
  2. `Sort` and `PreviewDeletion` compare each file alone with the size of the bin. Each fits, so the dialog says that 100 GB goes to the Recycle Bin.
  3. If Windows removes the oldest entries to make room, about half of the files are gone, and nobody told the person.
- **From the check:** the engine's part is true: nothing adds the sizes up. The part of Windows is not proven. Several articles say that Windows removes the oldest entries. A thread on Microsoft Q&A ("Recycle Bin exceeding the Maximum size defined in properties") reports bins larger than their maximum, and an answer there says that the maximum only limits one file. I found no Microsoft documentation that decides it. If the second is true, the fix would delete files permanently that Windows would have kept, so do not build it on a guess.
- **Fix, only after the test confirms it:** let the bin remember what it took. `RecycleBin` carries its volume, and a file fits only while the sum for that volume stays within its size. `Sort` shares one bin between all folders of a volume, and `PreviewDeletion` shares one for each `RootOf`. Files past the size are handled as a too large file is today.
- **Conditions:** only the slow Recycle mode does this, and it reads nothing more from the disk. The dialog and the deletion both compare the same sum, so they agree on whether everything fits.
- **Settled by:** a small virtual disk (VHDX) with its bin set to 100 MB. Recycle three files of 60 MB with one `IFileOperation`, as `Recycle` does, then count what the bin holds. It changes only that disk's bin. It needs the owner's yes, because it mounts a disk.

### 137. Dropping a folder or a file that is not a .torrent shows the copy cursor and then does nothing
- **State:** postponed
- **Second opinion:** A wrong cursor loses nothing. The fix puts waiting work into drag and drop of real torrents.
- **Where:** `MW/Actions.cs` 700-709 (`OnDragOver`), 711-727 (`OnDrop`), 729-770 (`AddSources`); `Shell/MainWindow.cs` 591-595; `Shell/MainWindow.xaml` 18-21; `Torrents/AddDraft.cs` 282-285
- **What happens:**
  1. The person drags a folder, or a .zip file, over the window. The cursor promises a copy.
  2. They drop it. `AddSources` keeps only `.torrent` files, so the list is empty and `Receive` returns at once.
  3. No dialog opens and no message appears.
- **From the check:** true, and no comment or contract asks for it. A person who drops a folder full of torrent files meets it. The cursor is the better answer than a message: Windows programs do this, and it needs no text in six languages.
- **Fix:** write one method that says whether dropped items are useful: at least one `.torrent` file, or exactly one folder while the Add draft is open. `AddSources` uses the same rule. Add a `DragEnter` handler that starts this test once and keeps its task. `OnDragOver` takes the event's deferral, awaits that task, and sets the copy operation only for a yes. Connect both handlers on the window and on the Add dialog, as `DragOver` is now.
- **Conditions:** read the items once for each drag, not at each move, because one drag can hold thousands of files. Several files with some torrents are still accepted. Text drops stay as they are. An error while the items are read accepts nothing.

### 149. A click, an arrow key or Escape on the map removes the marks of the rows that are still selected in the peers table
- **State:** postponed
- **Second opinion:** Nothing is lost, and one click repairs it. The fix touches three input paths and can cause a null reference.
- **Where:** `app/src/Torrents/PeerMap/Navigation.cs`, `OnReleased` 178-189, `OnKey` 319-335; `app/src/Torrents/PeerMap.xaml.cs`, `Select` 216-224; `app/src/Shell/InspectorPane/Peers.cs` 59-60 and 442-446
- **What happens:**
  1. The person selects rows in the peers table. The map keeps the colours of their routes and draws the others gray.
  2. The person clicks the map or presses Escape on it. The map forgets the selected rows, and all routes have colour again.
  3. The table still shows the rows as selected. This stays until the selection in the table changes.
- **From the check:** True. But the calls that clear the marks are intended: the contract's Escape row says that "existing selection clearing remains available" (`docs/contracts/peer-location.md` 712). The missing part is that the table does not follow. The reader's fix (remove the three calls) causes a regression. With "Map only", the table is hidden but keeps its selection. The map would then stay gray, and neither Escape nor a click could change it. I moved the group to small, because nothing is lost and one click repairs it.
- **Fix:** Clear the table's selection too, as a click on empty space does in Explorer.
  1. In `PeerMap`, add an event `SelectionCleared` and one method that calls `SelectPeers([])` and raises the event. Call it in the three places in `Navigation.cs`.
  2. In the pane, where the map is made, add `_peerMap.SelectionCleared += (_, _) => Peers.Selection = Syno.TableView.Selection.Empty;`.
  3. Order matters. The table answers with `SelectionChanged`, and `PeerMap.Select` then sets `_pointed` to null. So call the new method before `_pointed` gets its new value: in `OnReleased` before `PointAt`, and in the arrow-key branch before `_pointed = destinations[index]`. Otherwise the arrow key fails with a null reference at `Reveal(_pointed.Point)`, and a click chooses nothing.
  4. In the contract, add to the paragraph about choosing a location: "Choosing a location, clicking empty map and pressing Escape also clear the table's selection".
- **Conditions:** The call in `OnModelChanged` (new subject) stays as it is. The arrow keys still start from the pointed, then the chosen, then the first marked destination; read that start before the marks are cleared. Selecting rows in the limited table keeps the chosen place. A drag clears nothing.

### 154. The engine compares every path of every torrent when a move starts and when a file finishes
- **State:** postponed
- **Second opinion:** True, but it costs a few milliseconds for each finished file at 10,000 files. It touches the guard that keeps a move off other files. Measure first.
- **Where:** `engine/src/Engine/Move.cpp`, `StartMove` 166-180; `engine/src/Engine/Returns.cpp`, `Unshared` 142-150; `engine/src/Engine/Files.cpp`, `FinishFiles` 635-664
- **What happens:**
  - `StartMove` and `Unshared` build two full paths for each file of every other torrent and sort them. `FileScope` and `SharedFiles` avoid this with `Extent`, whose comment gives the reason.
  - `FinishFiles` converts the name of every file of every torrent from UTF-8, once for each file that finishes.
- **From the check:**
  - True. The size matters: with 10,000 files in the list it costs a few milliseconds for each finished file and well under half a second for each move. It becomes noticeable from about 50,000 files. So this is small, not medium.
  - The reader's fix keeps an `Extent` for each torrent and must drop it at every change of names, folder or marker. One missed place would hide a shared file and lose data. That risk is too high for this gain.
  - The repeated `FileScope` of a waiting removal is item 158.
- **Fix:** no kept state.
  1. In `StartMove`, build the `Extent` of the members' names at the destination once, and call `Footprint(other)` only when `Extent::Of(other)` overlaps it.
  2. `Unshared` gets the same test through item 112.
  3. In `FinishFiles`, compare the two UTF-8 names first. When both are plain ASCII, compare them without case and without a conversion. Convert only when one of them has other characters. Make it an overload of `SameName` for UTF-8 text, so the rule has one place.
- **Conditions:** the results stay the same. Names with other letters keep Windows' own comparison, because their upper and lower case can differ in length.

### 158. A removal that waits compares every path of its files again each second
- **State:** postponed
- **Second opinion:** A kept list of files to delete, to save some milliseconds in a rare state. A list that is out of date is worse here.
- **Where:** `engine/src/Engine/Tasks.cpp`, `Tasks` 273-286 and `DeferredDeletion` 290-319; called from `RecordTasks` each second and from every `Saved()`
- **What happens:** a torrent that is removed with its files while its own move copies, or while its check still reads, leaves the list and waits. Until it goes, `Tasks()` builds its deletion again each second with a full `FileScope`. A copy can last hours.
- **From the check:** true. `FileScope` uses `Extent`, so for a normal list I estimate tens of milliseconds each second, not seconds. The reader's fix needs a list of events that make the kept task old, and a forgotten event would save a wrong list.
- **Fix:** after item 112 a kept list may be old without harm, because the files of other torrents are checked again when the deletion starts. So keep the last built task for each deletion mode together with its key: for each removed torrent its id, its save folder and its `generation`. Build it again only when the key differs.
- **Conditions:** do this only after item 112. The save folder is in the key, because a removed torrent whose move ends changes folder. The generation is in the key, because `Invalidate` raises it when a removed torrent's names change. `RemoveDeferred` still calls `FileScope` itself.
- **Settled by:** nothing is uncertain about the repeated work. Its time was not measured.

### 162. While the Files tab is open, the engine builds the whole folder tree again for each answer of libtorrent
- **State:** postponed
- **Second opinion:** The work is off the main thread. The fix adds state that must stay correct.
- **Where:** `engine/src/Engine/Detail.cpp`, `Respond` 203-254; `engine/src/Tree.cpp`, the constructor 149-196
- **What happens:** at each refresh the tab gets one to three pushes. For each push the worker makes a new `Tree`: every path is built and split and every folder is made again. The reply uses only the sums. Names and folders do not change between two refreshes.
- **From the check:** true. It runs on the tree worker, so it blocks nothing and only costs processor time. It matters for torrents with tens of thousands of files. `AGENTS.md` asks that a stage does not redo earlier work. The reader's split into two classes is larger than needed.
- **Fix:** move the adding up of the sums out of the constructor into `Tree::Update(priorities, progress, missing)`. It clears the sums of all nodes and adds each file again through `folderOf_`. The constructor builds the folders and calls it. `Collection` keeps a shared cell with the last tree. `Respond` gives that cell to the job, and the job updates the tree, or builds it when the cell is empty or holds other metadata.
- **Conditions:** only the one tree worker touches the kept tree, so it needs no lock. The replies already go through that worker in order. Previews and `ReadTree` keep building their own tree. The kept tree ends with its `Collection`.

### 163. Refresh metadata turns an automatic match into the person's own decision
- **State:** postponed
- **Second opinion:** It changes the meaning of saved decisions. Fetch metadata corrects the case in one step.
- **Where:** `app/src/Library/Store/Identification.cs`, `End` (the last argument of `SaveIdentification`, 442); `app/src/Library/VideoLookup/Identification.cs`, `Collect`; `app/src/Enums.cs`, `LookupKind.Explicit` (870); `app/tests/SourceChecks.ps1` 121, 554 and 618
- **What happens:**
  1. The automatic lookup matches a file.
  2. The person selects Refresh metadata, only to get newer information. The match is saved again as the person's own choice.
  3. An own choice stays with the file after a rename, and an automatic match does not. So when the person later corrects a wrong file name, the file keeps the wrong movie.
  4. A refreshed episode also no longer gives its series to the other files of its folder (`Store.Series` reads only automatic matches), which costs an extra search.
- **From the check:** true, but rare, because it needs a refresh and later a rename. The comment on `LookupKind.Explicit` shows that it was once intended for every single request. That reason is gone: the Fetch dialog now always passes the chosen video, and the only caller of `VideoLookup.Lookup` is Refresh metadata. The batch does the same refresh and keeps the match automatic. The reader's fix leaves out the tests: `SourceChecks.ps1` saves decisions in `Store` without going through `Collect`, so it would fail.
- **Fix:**
  1. In `Collect`, before `choice ??= attempt.Choice`, keep `var chosen = choice is not null;`.
  2. Where `Collect` builds `answered`, also set `Explicit = attempt.Explicit || chosen`.
  3. In `End`, pass `attempt.Explicit` alone, without the test of `Target.Kind`.
  4. Change the comment of `LookupKind.Explicit` to "An individual request reports its errors."
  5. In `SourceChecks.ps1`, set `Explicit` to true on the attempts at 121, 554 and, for the manual case, 618, because these stand for a video that the person chose.
- **Conditions:** a video chosen in Fetch metadata is still a decision. Refresh on a match that is already a decision keeps it. Refresh still shows its errors in the Inspector. Matches saved earlier keep their value.

### 168. "Check" reports an error while the key's allowance is used up, although the code means to stay quiet
- **State:** postponed
- **Second opinion:** The person pressed a button and gets a true message about the wait. Silence is not better.
- **Where:** `Settings.cs`, `Check`, the catch filter (565-572)
- **What happens:**
  1. The supplier told the app to wait, or the app's own limit for this key is full. The status line shows when it ends.
  2. The person selects Check. The request policy stops the request and throws `RequestBlockedException`.
  3. The filter accepts only a `SubtitleException` with `Quota`, which is the first answer that starts the wait. So the person gets the notification "Couldn't check subtitle access".
- **From the check:** true, but less common than written. A wait for downloads alone does not stop Check. Only a wait of the whole key does.
- **Fix:** accept both forms, with the same test of `model.RetryAt`: `catch (Exception error) when (error is SubtitleException { Reason: SubtitleFailure.Quota } or RequestBlockedException { Block.Kind: RequestBlockKind.RemoteWait or RequestBlockKind.Allowance } && model.RetryAt > DateTimeOffset.UtcNow) { }`. Put the two patterns in parentheses if the compiler or a reader needs it.
- **Conditions:** a refusal, a network failure, and a wait that the status line does not show are still reported.

### 181. Setup can still start, and open the window again, after the person closed the window during an update
- **State:** postponed
- **Second opinion:** The person asked for this update. The process ends right after the close.
- **Where:** `Shell/Updates.cs` 109-115 (`Close`), 235-324 (`InstallLatest`); `Shell/MainViewModel/Closing.cs` 96-100
- **What happens:**
  1. The person clicks Update, and the installer downloads.
  2. They close the window. `Close` cancels only the update check, not the installation.
  3. The window waits for its features to end. If the download ends in that time, Setup starts with the order to open the window again.
- **From the check:** the missing cancellation is certain, and `docs/contracts/background-work.md` asks for it. The time window is short, so it is rare. The reader's wait for the installation is not needed. `Close` and the last test before `Process.Start` both run on the UI thread, so a cancellation in `Close` always comes before that test or after Setup has started. Nothing of the download must be saved.
- **Fix:** keep the installation's `CancellableWork` in a field while `InstallLatest` runs. In `Close`, call its `TryCancel`. Do not wait for it.
- **Conditions:** a Setup that already runs is not affected: its work is marked as not cancellable, so `TryCancel` does nothing. Setup itself closes this window, so `Close` must never wait for Setup.

### 182. Library folders keeps the old language in its drive names and row notes
- **State:** postponed
- **Second opinion:** Very rare. Opening the page again corrects it. The fix touches about eight places.
- **Where:** `Settings/FolderTree.cs` 126-147 (`Open`), 218-220 and 252-253 (`Load`), 288-295 (`Read`), 380 (`AddUnlisted`), 447-451 and 509-516 (`FolderNode`); `Settings/FoldersPage.xaml.cs` 142-147 (`OnText`), 213-236 (`ShowPlaces`); `Settings/FoldersPage.xaml` 82, 94
- **What happens:**
  1. The person opens Library folders. The names, such as "Local Disk (C:)", and the notes "Not connected" and "Not in Gozler's index" are stored as finished text.
  2. The person changes the language, for example with the language button in the title bar, which works on this page too.
  3. The headings and numbers change. The drive names and the notes stay in the old language, in the tree and in the Summary card.
- **From the check:** true. The page is kept, and a complete tree is not read again. The localisation contract requires the current language in visible content.
- **Fix:** store the fact, not the text. A drive's node keeps its volume label, and `Name` makes the text when it is read. `Detail` comes from a small enum: none, not connected, not indexed. `FolderNode.Refresh` also announces `Name`, `Detail` and `HasDetail`. The two bindings of `Name` become `OneWay`. The `unlisted` parameter of `Load`, `Read`, `List` and `AddUnlisted` goes away.
- **Conditions:** a complete tree keeps its open folders and its position. A normal folder's name stays its file name, which the worker thread sorts by. Folders without a volume label keep the "Local Disk" text.

### 192. The window reads the Windows file association and app icon for each selected Library file, even with the inspector closed
- **State:** postponed
- **Second opinion:** Nobody sees it. The fix adds a case that is easy to miss.
- **Where:** `MW/Library.cs` 16, 33-34, 63-64, 152, 170-206 (`UpdateAssociation`); `MW/Associations.cs`; readers `Library/FileDetails.cs` 73-80 and `Shell/InspectorPane/Library.cs` 111-113, 293-311; the model for the lifetime is `Shell/Inspector/Selection.cs` 131-140 (`ReadLibrary`)
- **What happens:**
  1. Each selection in Library, so each arrow key, asks Windows for the type name, the app and its icon, and decodes the icon.
  2. Only the inspector shows them. With the inspector closed, nobody reads the result.
- **From the check:** true. A search of the app finds no reader outside the inspector. `docs/contracts/ui/workspace.md` says "Inactive inspectors do no selection-driven loading". `Associations.cs` uses nothing of the window.
- **Fix:** move the reader from `MW/Associations.cs` into a class beside `Shared/Desktop/ShellAssociation.cs`. Start it where the active inspector starts `Browser.ReadDetail`, with the same cancellation token. The result still goes to `Browser.Associate`. Remove `_associationRead`, `UpdateAssociation` and its three calls, and the partial file.
- **Conditions:** opening or expanding the inspector on a file that is already selected reads the association. The icon is made on the UI thread. The result applies only to the file it was read for. The details of the file must not wait for the icon. A failed read stays silent.

### 193. Icon sizes have 11 tokens for 7 values, and several tokens and styles are named after the place that uses them
- **State:** postponed
- **Second opinion:** Hundreds of places and nothing visible. A missed name fails only when the app runs.
  - The owner's own review text asks for Fluent names, so this is not wrong. It must be its own change, followed by an app start that the owner approves.
- **Where:** `app/src/App.xaml` and every place in the tables. Paths are under `app/src`. The definitions in `App.xaml` 203-222 and 1031-1033 are not repeated in "Places".
- **What happens:** a person who changes "the 24 icon" must know three names. A name such as `InspectorIconStyle` stands in a control that Library and Settings use too.
- **From the check:** I compared every row with `git grep`. All values are right. The Fluent 2 names are real: `IconSize100`, `120`, `160`, `200`, `240`, `280`, `360`, `400` and `480` are in Microsoft's Android library (`FluentGlobalTokens.kt`). The Apple library has the same sizes as `size100` to `size480`. I found no icon size token in the web library. Fluent 2 has no icon size of 32; `IconSize320` is our own name in the same pattern. I corrected these points:
  - **Two rows missed a place in `App.xaml`.** `IconMargin` is also used at 1297, and `SectionPadding` at 1158. Without them the app could fail at start. `TinyTorrentSettingsCardStyle` is also used at `App.xaml` 1241 (21 uses, not 20).
  - **Three fixed widths of 20 were missing:** `Settings/SettingsPage.xaml` 28, `Settings/SpeedLimits.xaml` 20, `Settings/Scheduler.cs` 216.
  - **The advice for the two icon columns was wrong.** A column does accept a number token: `Shell/MainWindow.xaml` 33 already does it for a row, and WinUI's own templates do it with `StaticResource` (TeachingTip). `Auto` would be a fault: in `CheckStatus.xaml` the column is empty while no result shows, so the text would jump when the ring or the icon appears.
  - **One row is dropped:** `TinyTorrentTitleDetailSpacing` to `LabelSpacing`. The meaning differs. `LabelSpacing` is the space between a label and the control beside it. This token is the vertical space between a title and the line under it (`App.xaml` 1664, `Settings/Header.xaml` 88). Its name already says what it is, and `docs/contracts/ui/settings.md` 111 names it. It keeps its name.
  - **`CardContentPadding` is a bad name** beside `TinyTorrentCardStyle`, whose own padding is 16,0. A reader would take 58,0,44,0 for the padding of a card.
  - **Names that Fluent 2 and WinUI do not give keep the prefix `TinyTorrent`,** because `docs/agents/naming.md` asks for it: all resource keys share one flat list with WinUI's.
  - **`TitleBarExpandedHeight` is not in a theme dictionary.** It is a normal key (`generic.xaml` 36909), so both `ThemeResource` and `StaticResource` find it.
  - **Two styles with a place in their name were missing:** the two Rating styles.
- **Fix:** apply these tables in one change.

  **Icon sizes: 11 tokens become 7**

  | Old name | New name | Value | Places |
  | --- | --- | --- | --- |
  | TinyTorrentToastButtonIconSize | IconSize100 | 10 | `Shell/MainWindow.xaml` 1004, 1018 |
  | TinyTorrentChevronIconSize | IconSize120 | 12 | `Controls/ActionButton.cs` 37; `Controls/SettingsLink.cs` 34 |
  | TinyTorrentInlineIconSize | IconSize160 | 16 | `App.xaml` 720; `Controls/ActionButton.cs` 20; `Controls/CheckStatus.xaml` 21-22; `Controls/FileBrowser.xaml` 106, 118-119; `Settings/ConnectionPage.xaml` 69, 524, 555, 686, 716; `Settings/FoldersPage.xaml` 88, 99-100; `Settings/SettingsPage.xaml` 1381, 1390; `Settings/ThemePicker.xaml` 87; `Shared/WorkStatus.xaml` 46; `Shell/CreditsPage.xaml.cs` 222; `Shell/InspectorPane.xaml` 965, 973, 987; `Shell/MainWindow.xaml` 66, 214, 616, 623, 631; `Subtitles/Settings.cs` 76-77; `Torrents/PiecesMap.xaml` 83 |
  | TinyTorrentButtonIconSize | IconSize200 | 20 | `App.xaml` 906, 917, 927; `Controls/FileBrowser.xaml` 36, 49; `Library/Details.cs` 105; `Settings/ConnectionPage.xaml` 207; `Settings/SettingsPage.xaml` 595, 610; `Shell/InspectorPane.xaml` 17, 459, 485, 510, 534, 736, 1044; `Subtitles/Settings.cs` 29; `Torrents/AddDialog.xaml` 64, 76, 88 |
  | TinyTorrentHeaderIconSize | IconSize200 | 20 | `App.xaml` 817, 1183; `Controls/ChoiceList.xaml` 83; `Controls/SettingsLink.cs` 25; `Settings/ConnectionPage.xaml` 432, 440; `Settings/FoldersPage.xaml.cs` 225; `Settings/Scheduler.cs` 214; `Settings/SpeedLimits.xaml` 18 |
  | TinyTorrentStatisticIconSize | IconSize240 | 24 | `App.xaml` 1565, 1647-1648, 1654; `Controls/FieldHeader.xaml` 32 (becomes IconSize200, see item 185) |
  | TinyTorrentSurfaceIconSize | IconSize240 | 24 | `App.xaml` 800; `Settings/SettingsPage.xaml` 245 (a `ResourceKey`); `Shared/Dialog.cs` 390; `Shared/WorkStatus.xaml` 22; `Shell/MainWindow.xaml` 81-83; `Torrents/AddDialog.xaml` 25-26 |
  | TinyTorrentToolbarIconSize | IconSize240 | 24 | `Shell/MainWindow.xaml` 338 (a `ResourceKey`) |
  | TinyTorrentMessageIconSize | IconSize320 | 32 | `App.xaml` 523, 531, 540-541, 728 |
  | TinyTorrentLargeIconSize | IconSize320 | 32 | `Shell/InspectorPane.xaml` 1294 |
  | TinyTorrentSubjectIconSize | IconSize480 | 48 | `Shared/Dialog.cs` 390 |

  **Fixed icon sizes that become these tokens**

  | Fixed value | New token | Places |
  | --- | --- | --- |
  | 16 | IconSize160 | `App.xaml` 1512 (icon column); `Controls/CheckStatus.xaml` 11 (icon column); `Torrents/PeerMap.xaml` 28 |
  | 20 | IconSize200 | `App.xaml` 1184; `Controls/SettingsLink.cs` 27; `Settings/Scheduler.cs` 216; `Settings/SettingsPage.xaml` 28, 732; `Settings/SpeedLimits.xaml` 20; `Settings/Speedometer.xaml` 19; `Torrents/FileDialog.xaml` 460-461 (progress ring; every other ring in the app takes its size from the icon tokens) |

  The two columns take the token directly: `Width="{StaticResource IconSize160}"`.

  **Other tokens and styles**

  | Old name | New name | Value | Places | Reason |
  | --- | --- | --- | --- | --- |
  | TinyTorrentCaptionHeight | TitleBarExpandedHeight (WinUI's own key; delete ours) | 48 | `App.xaml` 229, 231; `Shell/MainWindow.xaml` 33 | WinUI has the same height for the same tall title bar |
  | TinyTorrentWarningMarkBrush in Light, literal `#E4000000` | same key, as `<StaticResource x:Key="TinyTorrentWarningMarkBrush" ResourceKey="TextFillColorPrimaryBrush" />` | #E4000000 | `App.xaml` 33 only | WinUI's Light text colour has this value. Other keys in the same dictionary are written this way |
  | IconMargin | TinyTorrentCardIconMargin | 2,0,20,0 | `App.xaml` 1185, 1297; `Controls/SettingsLink.cs` 28; `Settings/Scheduler.cs` 217; `Settings/SettingsPage.xaml` 733; `Settings/SpeedLimits.xaml` 21 | The old name claims every icon |
  | SectionPadding | TinyTorrentCardIndentPadding | 58,0,44,0 | `App.xaml` 1158; `Settings/Scheduler.cs` 140; `Settings/SettingsPage.xaml` 718 and the comment at 51 | It indents an open card's content to the card's text. The old name reads as the padding of `TinyTorrentSectionStyle`, which is 16 |
  | InspectorValueStyle | TinyTorrentValueTextStyle | status text that can be selected | `App.xaml` 1455, 1464; `Library/Details.cs` 64; `Library/FileDetails.cs` 38; `Shell/InspectorPane.xaml` 280, 304, 330, 468, 552, 566, 576, 586, 596, 606 | Names a place |
  | InspectorIdentifierStyle | TinyTorrentIdentifierTextStyle | Cascadia Mono, 13 | `App.xaml` 1462; `Shell/InspectorPane.xaml` 493, 518, 542 | Names a place |
  | InspectorIconStyle | TinyTorrentSecondaryIconStyle | 16, secondary colour | `App.xaml` 1482, 1518, 1564; `Shell/InspectorPane.xaml` 671 | Names a place, and `Field` uses it everywhere |
  | InspectorRailStyle | TinyTorrentDividerBorderStyle | divider brush on a border | `App.xaml` 1385; `Controls/FieldColumns.cs` 64 | Names a place. Keep it a style: from C#, a style follows a theme change and a brush does not |
  | TinyTorrentSettingsWidth | TinyTorrentPageMaxWidth | 1200 | `Settings/ConnectionPage.xaml` 116, 174; `Settings/FoldersPage.xaml` 17, 44; `Settings/SettingsPage.xaml` 398, 435 | Names a place |
  | TinyTorrentSettingsCardStyle | TinyTorrentCardStyle | card, padding 16,0 | `App.xaml` 1241; `Settings/ConnectionPage.xaml` 175, 491, 641; `Settings/FoldersPage.xaml` 57, 144; `Settings/Scheduler.xaml` 21; `Settings/SettingsPage.xaml` 77, 704, 882, 939, 1340, 1368, 1790, 1803, 1820, 1836, 1849; `Settings/SpeedLimits.xaml` 9, 47, 59 | Names a place |
  | TinyTorrentToastIconStyle | TinyTorrentMessageIconStyle | 32 | `App.xaml` 724; `Shell/MainWindow.xaml` 916, 922, 930, 936, 944, 950, 958, 964 | Names a place |
  | TinyTorrentRatingPrimaryStyle | TinyTorrentPrimaryTextStyle | body text, primary colour | `App.xaml` 640; `Library/LibraryTable.xaml.cs` 25 | Names a place; its sister is already `TinyTorrentSecondaryTextStyle` |
  | TinyTorrentRatingSubduedStyle | TinyTorrentTertiaryTextStyle | body text, tertiary colour | `App.xaml` 654; `Library/LibraryTable.xaml.cs` 24 | As above |

  **Documents in the same change**
  - `docs/contracts/ui.md` "Icon sizes" (228-243): say that icon sizes have Fluent 2's names. Keep the "Use" column and give each use its size token, or the next writer cannot choose a size. Keep the anchor `icon-sizes`.
  - `docs/contracts/ui/settings.md` 71 links to the "Surface" size by name: write 24 DIPs (`IconSize240`).
  - `docs/agents/naming.md`, the rule for XAML resource keys: add that a token which Fluent 2 or WinUI names keeps that name without our prefix.
  - `App.xaml` 208-209 and 215-216: rewrite the two comments about roles.
- **Conditions:**
  - Nothing looks different, apart from item 185.
  - `TinyTorrentCardStyle` is for the Settings kind of card. A card in a dialog uses `TinyTorrentSectionStyle`, which has another fill. Say this in one line above the style.
  - These stay, because their meaning differs although a value is equal: `TinyTorrentAlternativeBrush` and the Light `ListViewItemBackgroundSelected` (they differ in Dark); `TinyTorrentSplitterOpacity` and `TinyTorrentCaptionDisabledOpacity`; `TinyTorrentCaptionButtonWidth` and the title bar's height. The caption brushes stay, because High Contrast needs other colours there. The 16 x 16 colour swatches of the Pieces map and the 20 x 20 and 24 x 24 pictures from Windows (`Library/FileDetails.cs` 13, `Shell/InspectorPane/Library.cs` 303) are not icons.

### 197. The words of the limit modes have their own hand-written reader and writer
- **State:** postponed
- **Second opinion:** Taste. When the file is open.
- **Where:** `engine/src/Engine/Settings.cpp`, `Settings::Name` and `Settings::Named` 255-278
- **What happens:** every other setting with fixed words is one table. `LimitMode` has a `switch` and a loop that lists the values again. A new mode that is missing in the `switch` is silently written as "none".
- **From the check:** true. `Name` is called from `Session.cpp` 727, so one function stays.
- **Fix:** add a table `limitModes` beside `seedRules`. `Name` returns `Word(limitModes, mode)`. Replace `Named` by `Words{limitModes}.Find(value)` at its two uses, and remove it from the header.
- **Conditions:** the words `none`, `speed` and `alternative` stay. The settings command still accepts null for this key.

---

### 199. Replacing the IMDb data calls a restart that can never act
- **State:** postponed
- **Second opinion:** Dead code. In the same edit as 123.
- **Where:** `app/src/Library/VideoLookup.cs`, `Reload` (the call at 202), `Restart` (210-220), `SaveKey` (the call in it)
- **What happens:** `Reload` runs only for the IMDb data. `Restart` returns at once unless its provider is the chosen one, and the chosen provider is always an online one. A reader must work this out.
- **From the check:** true. `Initialize` reads the choice from the online providers only, and every caller of `Choose` passes an online one. After the call is removed, `SaveKey` is the only caller of `Restart`, and it already makes the same test. So the whole method can go.
- **Fix:** delete the call in `Reload`. Delete `Restart` and its comment. In `SaveKey`, inside the existing `if`, write its two remaining steps before `_recheck` is set: `Provider = option.Create(Key(option)); _failure = null;`.
- **Conditions:** saving a key for the chosen provider still makes a new provider object and clears its failure. Saving a key for another provider changes neither. `Reload` keeps `_dataFailed = false` and `ClearAttempts`.

### 200. The batch keeps a list entry for each additional subtitle that nothing reads
- **State:** postponed
- **Second opinion:** Dead data. In the same edit as 166.
- **Where:** `Acquisition/Acquire.cs`, `HoldAll` (391-392)
- **What happens:** `HoldAll` adds the path of each additional match to `_batch`. No reader needs it.
- **From the check:** true. I checked every use of `_batch`. `RefreshWork` also needs the path in `_batchPaths`, which holds only first subtitles. `RefreshCounts` uses only the movies, and the first subtitle already names the movie. `FindTotal` is set before any job runs. The move code in `Jobs.cs` only renames entries.
- **Fix:** delete the two lines that start with `if (_batch.TryGetValue(target.Path, out var entry))`.
- **Conditions:** the `lock` with `Jobs.Add` below them stays.

### 203. `Application::Run` has an error path that cannot run, and that would show nothing if it did
- **State:** postponed
- **Second opinion:** Dead path. When the file is open.
- **Where:** `engine/src/Desktop/Application.cpp`, `Application::Run` 197-205
- **What happens:** `Run` returns 1 when `Activate` refuses the sources of the launch. At this point it cannot refuse.
- **From the check:** Confirmed. `Arguments::Read` already checked the sources with `ValidSources`. A storage failure is set only by a completion that arrives as a message, and `Run` has not begun to read messages.
- **Fix:** Call `Activate(std::move(sources))` and remove the branch.
- **Conditions:** A storage failure that is found later is still reported for these sources by `AddSources`.

### 204. The facts of a handler kind stand in one table and are repeated by hand beside it
- **State:** postponed
- **Second opinion:** Only in the same edit as 117.
- **Where:** `engine/src/Registration.cpp`: `kinds` 39-51; `Default` 161; `IsDefault` 315 and its calls 746-747; the `FileExts` path at 49, 449 and 534
- **What happens:** `Observe` passes the name, type and class again as loose values, one line above a call that takes the table's row. The path `...\Explorer\FileExts\` is written three times.
- **From the check:** Confirmed.
- **Fix:** Let `Default` and `IsDefault` take `Kind const&`, as `AppName` and `TakeDefault` do. Add one function that returns the `FileExts` key of a kind, and use it in `References` and `Remove(Broken)`.
- **Conditions:** The reply keeps its field names. Do it with item 117 and item 129, which change the same file.

### 205. A failure popup has a title field that nobody sets
- **State:** postponed
- **Second opinion:** When the file is open.
- **Where:** `engine/inc/Desktop/Toasts.h`, `Toasts::Failure::title` 50-52; `engine/src/Desktop/Toasts.cpp` 335
- **What happens:** No caller sets `title`, so every failure popup uses the default title.
- **From the check:** Confirmed in all `Report({...})` calls.
- **Fix:** Remove the field and use `strings.Text("notification", "failure")` directly.
- **Conditions:** The title that the person sees stays the same.

### 206. Debug code writes a line each time an accessibility name is read
- **State:** postponed
- **Second opinion:** Debug builds only.
- **Where:** `engine/src/Desktop/Accessibility.cpp`, `Provider::get_accName` 95-110
- **What happens:** A Debug build writes thread and COM apartment numbers for each read name. This hides the two lines that do the work.
- **From the check:** No script, test or document in the repository looks for this line.
- **Fix:** Delete the `#ifdef _DEBUG` block, and an include that only this block needs.
- **Conditions:** None. A comment in `Main.cpp` 238-241 keeps the reason for the apartment.

### 207. A build property says that CI keeps source information, but nothing sets it
- **State:** postponed
- **Second opinion:** Harmless.
- **Where:** `Directory.Build.props` 24-29
- **What happens:** The condition reads `ContinuousIntegrationBuild`. No workflow or script sets it. The condition is always true, and the sentence about CI is false.
- **From the check:** This is the only place with that name. Setting the property is not the fix: the version would then carry a commit id, and the release check in `installer/Build.ps1` requires the exact version.
- **Fix:** Remove the condition and the sentence. Keep the settings themselves.
- **Conditions:** All builds keep their present output.

### 208. `Build.ps1 -Engine -App` records an engine that the next build does not recognise as current
- **State:** postponed
- **Second opinion:** It costs at most one extra build in a rare combination.
- **Where:** `Build.ps1` 40-46
- **What happens:** With both switches the script takes a third path. The source hash that it records differs from the one that later builds compute, so the next build runs the engine's build once more.
- **From the check:** I corrected the cost. The next build runs one incremental MSBuild pass that takes seconds. It does not compile the engine again. Not run.
- **Fix:** Let both switches together mean the default: `if (-not $App -or $Engine)` for the engine part, `if (-not $Engine -or $App)` for the app part, and delete line 44.
- **Conditions:** Each switch alone still builds only its part.

### 209. Seven enums stand outside the file where the naming rule puts every enum
- **State:** postponed
- **Second opinion:** A move of seven types. No effect.
- **Where:** `app/src/Shared/DiskSource.cs` 777 `DiskStatus`; `app/src/Shared/Gozler.cs` 425 `GozlerProgram`, 434 `VolumeReadiness`; nested enums in `RecycleBin.cs` 87, `CaptureSource.cs` 24, `Peer.cs` 269, `Torrent.cs` 325; the rule in `docs/agents/naming.md` 136-141
- **What happens:** A reader who looks for a state in `app/src/Enums.cs` does not find these.
- **From the check:** The reader proposed to change the rule for enums that one class uses. The rule already names this case and includes it ("including enums only one type uses"), so the code changes and the rule stays.
- **Fix:** Move all seven to `app/src/Enums.cs`. Give the nested ones names that are clear there, for example `PeerProperties` and `TorrentFields`. Put the capture one inside `#if CAPTURE`. Change `Syno.TinyTorrent.Shared.VolumeReadiness` in `app/tests/SourceChecks.ps1` 270 to the new full name.
- **Conditions:** The values and the flags stay the same. Search the check scripts for each old full name.

### 210. The engine checks hold a second copy of the path resolver, and seven checks demand a torrent file that they never use
- **State:** postponed
- **Second opinion:** A test script. No effect on the product.
- **Where:** `engine/tests/Checks.ps1` 6-9, 34-35, 44-59 (`Real-Path`); `lib/Output.ps1` 22-31 (`Get-RealPath`)
- **What happens:** Both functions resolve every link on a path. The checks that need no `-TorrentFile` are listed in a comment and again at line 34. `Frames`, `Summaries`, `Exit`, `Accounting`, `History`, `Pause` and `FileNames` never use the file, but the script refuses to run them without it.
- **From the check:** I searched the script. Exactly 15 checks use the file, through `Preview` or `$TorrentFile`. `SelectedTransfer` sets its own.
- **Fix:**
  1. Load `lib/Output.ps1` and use `Get-RealPath`.
  2. Turn the list around and name only the checks that need the file: Targets, Facts, Restore, FailedCommit, CheckpointRetry, Restart, DiskError, PreviewGuard, RemoveKeepFiles, QueueOrder, MagnetDownload, SettingsPolicy, CommittedFiles, StoppedHeld, MagnetAbsent. Let the comment point to it.
- **Conditions:** Keep `[IO.Path]::GetFullPath` before `Get-RealPath`, because a caller can pass a relative path. A path whose end does not exist yet still works.

### 211. The torrents of the selected Library file are read by the window and by `Browser`, and filling a menu starts one of the reads
- **State:** postponed
- **Second opinion:** Only with 115.
- **Where:** `MW/Library.cs` 17 (`_originsRead`), 208-237 (`ReadOrigins`); `MW/Actions.cs` 264; `Library/Browser.cs` 236-249, 1070-1078, 1173-1230
- **What happens:** `Browser` owns the origins. It still gives the window three members so that the window can start the read, cancel it and hand the result back. The method that fills menus starts a database read as a hidden side effect.
- **From the check:** true. The contract asks that the read has its own cancellation and remembers which file it is for. It does not ask that the window owns it. The reader's method that returns the running task is more than needed, because with the changed fix of item 115 nobody waits for the read.
- **Fix:** move `ReadOrigins` with its cancellation into `Browser` as one method that takes no argument, for example `ReadSelectedOrigins()`. It returns when the origins of the selected file are known, cancels a read for another file, reads, and applies the result. The window keeps only the call and the test that Library is the shown page. Remove `_originsRead` from the window and make the present `ReadOrigins` and `ApplyOrigins` of `Browser` private.
- **Conditions:** do it together with item 115. A refresh keeps the shown torrents until the new ones are read. `ReadDetail` still applies the origins that come with the detail. A failed read is still reported with `ReportCommand`. The capture code uses `HasOrigins`, which stays.

### 213. The download question starts its work in its own button handler instead of using the answer of `Confirm`
- **State:** postponed
- **Second opinion:** The code works.
- **Where:** `MW/Datasets.cs` 16-87 (`ConfirmDownload`), 30-37
- **What happens:** every other question uses the result of `Confirm`. This one ignores it and starts the download in an extra click handler that tests `CanStart` a second time.
- **From the check:** true. The button already follows `CanStart`, and `DataDownload.Start` returns when it cannot start.
- **Fix:** remove the handler and write `if (await Confirm(...)) _ = start();`.
- **Conditions:** do not pass the download as the `act` of `Confirm` and await it there, because the dialog's interaction would then last as long as the download and block every other dialog.

### 214. The question "is this key down?" is written out in ten places
- **State:** postponed
- **Second opinion:** The code works.
- **Where:** `Shell/MainWindow.cs` 145-147; `MW/Actions.cs` 70-84; `Controls/PathLine.cs` 210; `Torrents/PeerMap/Navigation.cs` 256-263; `Torrents/PiecesMap.xaml.cs` 560; `Torrents/SpeedGraph.xaml.cs` 1230, 1233
- **What happens:** each place repeats the same three-line call. In the two key handlers it hides the condition that matters.
- **From the check:** true, ten places.
- **Fix:** one static method in `Controls`, for example `Keys.IsDown(VirtualKey key)`, used at all ten places.
- **Conditions:** none; the behavior is the same.

### 217. A downloaded setup is checked against its SHA-256 in two ways
- **State:** postponed
- **Second opinion:** The present check works. Only a real update could prove a new one.
- **Where:** `Shell/Updates.cs` 346-358 (`CheckInstaller`) and the comment above it; `Shell/Release.cs` 72 (`Digest`), `Locate`; `Shell/GozlerSetup.cs` 248; `docs/contracts/architecture.md` 949-950
- **What happens:** gozler's setup is compared with the digest that GitHub gives in its release answer. TinyTorrent's own setup is compared with a separate `.sha256` file. That needs two more requests, a reply check and text parsing. Both values come from the same release, so the second way protects no more.
- **From the check:** true. About 12 lines go away, and an update can no longer fail because of the extra requests.
- **Fix:** in `CheckInstaller`, read `Release.Digest(release, name)`, throw `UpdateFailure.Missing` when it is null, and compare with `Release.Matches`. Make `Release.Locate` private. In the contract, write that the installer must match the SHA-256 that GitHub gives for it in the release.
- **Conditions:** a signed TinyTorrent still requires the same publisher's signature. `installer/Build.ps1` keeps writing the `.sha256` file, because installed older versions need it to update.
- **Settled by:** whether GitHub gives a digest for the present TinyTorrent release. One look at the release's API answer settles it before the change.

### 219. A method named for subtitles also decides when Settings is visible
- **State:** postponed
- **Second opinion:** A name and a place. The first fixes made it a little worse, but the behavior is right.
- **Where:** `Settings/SettingsPage/Subtitles.cs` 19-42 (`RefreshSubtitles`); its callers in `Settings/SettingsPage.xaml.cs` 79, 212, 312, 406, 416, 450, 568
- **What happens:** `RefreshSubtitles` finds out whether Settings became visible, reads the network adapters and the Windows registration, and starts or stops the Plugins readings. Only its last lines are about subtitles. Nobody who looks for these reads opens a file named Subtitles.
- **From the check:** true. It is a move and a new name, without new behavior.
- **Fix:** rename it to `RefreshVisibility` and move it to `SettingsPage.xaml.cs` beside `ObserveRegistration`, which uses the same `_visible`. Leave the subtitle lines and the automatic-download lines in `Subtitles.cs` as `ShowSubtitles(bool visible)`.
- **Conditions:** the order stays the same. It still runs safely in the constructor, before the page is loaded.

### 220. The adapter list holds a made-up entry that every reader must recognise and skip
- **State:** postponed
- **Second opinion:** It was changed only today and it works.
- **Where:** `Settings/Editor.cs` 16 (`_unavailableAdapter`), 106-108, 645-646, 890-918 (`ReadAdapters`), 920-943 (`UpdateAdapter`), 1014-1024 (`RefreshText`)
- **What happens:** one list mixes "Any adapter", the adapters that Windows reported, and a saved adapter that is missing now. A second field remembers which entry is the missing one, and two places filter it out again. "Any adapter" is made in two places, and so is the text for the missing adapter. After a changed read, the list is announced first without the saved adapter and then again with it.
- **From the check:** true. A person does not see the double announcement, because both happen in one turn. The benefit is only simpler code, so do it when this part is changed, or in one cleanup step with a check of the selector.
- **Fix:** store only what Windows reported (`_present`). One method builds the shown list: Any adapter, `_present`, and the missing one when the saved adapter is in neither. It announces the list only when an ID or a text differs, and then announces `SelectedAdapter`. `ReadAdapters` and the setting's change call it. Remove `_unavailableAdapter` and the filters.
- **Conditions:** an unchanged list keeps the same object, so an open list does not close under the person. After a language change the texts are set on the existing choices, as now, and the selected adapter shows the new text.

### 221. Two public members that nothing reads, and one limit written in two places
- **State:** postponed
- **Second opinion:** When the file is open.
- **Where:** `app/src/Torrents/AddDraft.cs` 79-80 (`AddDraft.Source`); `app/src/Controls/FileSelection.cs` 800 (`FileNode.Downloaded`); `app/src/Torrents/AddDialog.xaml` 94 (`MinWidth="220"`)
- **What happens:** the two members are never read. The number 220 in the XAML never has an effect, because the constructor calls `RefreshText`, which calls `ShowChoices`, which sets the same column's `MinWidth` from `ChoicesMinimum` (`AddDialog.xaml.cs` 67, 124).
- **From the check:** true. I searched `app/src`, `app/tests` and `app/diagnostics`, and the XAML bindings. The matches for `Source` and `Downloaded` belong to other types: `AddSource.Source`, `Torrent.Downloaded`, `Peer.Downloaded`, `RemovalDraft.Downloaded`.
- **Fix:** delete the two members and the XAML `MinWidth`.
- **Conditions:** the field `_downloaded` in `FileNode` stays, because the progress uses it.

### 222. Two more fixed values have a token, or need one, in WinUI or Fluent 2
- **State:** postponed
- **Second opinion:** No visible effect. I looked at this item because it had no second look: true, but no fault.
- **Where:** `app/src/Settings/ThemePicker.xaml` 20 and `ThemePicker.xaml.cs` 83; `app/src/App.xaml` 697 and 701
- **What happens:**
  1. The corner radius of a theme tile is typed as 8, and typed again for the picture inside it. WinUI's `OverlayCornerRadius` is 8 and the app uses it for the same kind of rounded surface elsewhere.
  2. The text size of the Settings navigation, 16, is typed twice: once for `TinyTorrentNavigationTextStyle` and once for `NavigationViewItem`. They must stay equal. Fluent 2's web library calls this size `fontSizeBase400`. WinUI has no key for a 16-DIP text size.
- **From the check:** I listed every fixed corner radius and font size in `app/src`. The others stay, because their meaning differs or no token has the value: circles and one-sided corners; 13 for identifiers and for the About text; 34 for the About title; 320 for the drawing behind Settings.
- **Fix:**
  1. `CornerRadius="{ThemeResource OverlayCornerRadius}"` in the XAML. In the code, `new Vector2((float)((CornerRadius)Application.Current.Resources["OverlayCornerRadius"]).TopLeft)`.
  2. Add `<x:Double x:Key="FontSizeBase400">16</x:Double>` to `App.xaml` above both styles and use it in both.
- **Conditions:** nothing looks different. `docs/contracts/ui/settings.md`, "Settings navigation", keeps its 16-DIP label.

### 227. Torrent and peer rows raise many change notices that nothing reads, and a comment says that they are bound
- **State:** postponed
- **Second opinion:** Safe now, but a later binding on a removed name would never update and give no error. The gain is not measured.
- **Where:** `app/src/Torrents/Torrent.cs`, `Notices` 386-458; `app/src/Torrents/Peer.cs`, comment 263-267 and `Notices` 310-340
- **What happens:** 42 of the 72 notices of a torrent and 7 of the 28 of a peer name a property that no binding reads. Each update of a row raises them, and every bound cell receives and drops them. A reader believes that these names matter.
- **From the check:** True. I compared both tables with all bindings in `MainWindow.xaml`, `InspectorPane.xaml` and `FileDialog.xaml`. I found the same 42 and 7 names. TableView does not listen to `PropertyChanged`, and no product code does except the bindings.
- **Fix:**
  1. In `Torrent.Notices`, remove: FinalFolder, IsMoving, MoveDestination, Size, Completed, Downloaded, Uploaded, SeedCount, PeerCount, KnownPeerCount, LeecherCount, SwarmSeedCount, SwarmLeecherCount, Queue, IsQueued, QueueOrder, Added, CompletedOn, Hashes, Sequential, FirstLast, DownloadLimit, UploadLimit, IsLimited, Remaining, Eta, Ratio, State, IsPaused, OpensConnections, WaitingDrive, WaitingTorrentId, WaitingFiles, WaitingAnswer, DownloadRate, UploadRate, ErrorCode, ErrorDetail, CanRetry, WaitsForResume, Question, AwaitsAnswer.
  2. In `Peer.Notices`, remove: Client, State, Progress, DownloadRate, UploadRate, Downloaded, Uploaded.
  3. Write at both tables that they hold only bound properties. Correct the summary of `Peer.Properties`: a bit without a notice serves the sort, the map or the filter.
- **Conditions:** Keep every `Fields` and `Properties` bit. `Torrent.Progress` and `Torrent.IsProgressMuted` are bound and stay. The compiler does not find a missing notice, so compare each removed name with the XAML once more. The capture test at `CapturePeers.cs` 720 accepts any notice, and the text notices still come.

### 233. The pictures of five message bars show bars that the capture code wrote itself, not the bars of the product
- **State:** postponed
- **Second opinion:** It changes the product's message code only for pictures. Do it when that code changes.
- **Where:** `app/src/Shell/MainWindow/Capture.cs`, `CaptureNotifications` 642-717; `app/src/Shell/MainWindow/CaptureDialogs.cs`, `CaptureAddLayout` 122-131; owner `app/src/Shell/MainViewModel/Notifications.cs`: `EngineStatus` 380, `StorageStatus` 403, `FeatureStatus` 551, `SubtitleStatus` 620, `LanguageStatus` 654
- **What happens:**
  1. The reviews `dialog-layout` and `add-layout` take pictures of the bars "stopped", "storage", "subtitles unavailable", "subtitles paused" and "language", so that a person can judge them.
  2. The capture code builds each bar again: title, text, severity and buttons. The product's own bars can change without it.
- **From the check:** The copies already differ. The main button of all five bars in `CaptureNotifications` has no tooltip, and in the product each has one. `FeatureStatus(FeatureFailure)` can already be called with a problem.
- **Fix:**
  1. In `Notifications.cs` separate "does this problem exist" from "how does its bar look" for engine, storage, subtitles and language.
  2. Make the builders `internal`.
  3. Call them in both capture places and give the result to `PresentedStatus`.
- **Conditions:** The product shows each bar in the same cases as now, also in `TranslateClosed` and `HasEnded`, which use `StatusOf`. The capture shows a bar without a real failure.

### 234. A review step that never ends leaves no report of where it stopped
- **State:** postponed
- **Second opinion:** Review tool only.
- **Where:** `app/src/Shell/MainWindow/Capture.cs`, `CaptureReview` 2531-2586; `app/tests/Capture.ps1` 222 and 444-463
- **What happens:**
  1. `CaptureReview` waits for the journey without a limit and writes `review.json` only after it.
  2. Some waits in the journeys have no limit, for example `await inspector.PeersReady` in `CapturePeers.cs` 1788, 1804, 1820, 1828, 1956 and 2159.
  3. When one never ends, the launcher ends the window after 10 minutes. All earlier results of the run are lost.
- **From the check:** Confirmed. `docs/agents/testing.md` asks for waits with a limit. One limit around the journey is smaller than one at each wait.
- **Fix:**
  1. Let `Capture.ps1` decide its minutes before it starts the window. Pass them in an environment variable, for example `TINYTORRENT_CAPTURE_MINUTES`, and add the name to the list of variables that it restores.
  2. In `CaptureReview` wait with `journey(...).WaitAsync(limit)`, one minute below that value. The `TimeoutException` then goes into `failure`, and `review.json` holds the finished steps.
- **Conditions:** A hold run (`IsPerformanceHold`) has no limit. The performance journeys keep their own limit. The launcher's limit stays, for a window whose UI thread is blocked.

### 252. The memory review promises two minutes at each checkpoint for a profiler, but the launcher ends the run after 10 minutes
- **State:** postponed
- **Second opinion:** Only for a person who runs a memory profiler.
- **Where:** `app/tests/Capture.ps1` 455-463; `app/src/Shell/MainWindow/CaptureMemory.cs`, `SampleMemory` 151-196; `docs/agents/testing.md` 650-662
- **What happens:** With `TINYTORRENT_MEMORY_AUDIT` set, the journey stops at each of about 60 checkpoints for up to two minutes. The launcher gives the whole review 10 minutes, so it ends the window in the middle of the measurement.
- **From the check:** Confirmed. The two-minute limit at each checkpoint already ends a run that nobody continues.
- **Fix:** In `Capture.ps1`, when `$env:TINYTORRENT_MEMORY_AUDIT` is set and the review is `memory`, use 120 minutes.
- **Conditions:** Without the variable the 10 minutes stay. With item 234, both limits use the same value.

### 254. The check for old marks on the peer map passes even when no picture is used again
- **State:** postponed
- **Second opinion:** When that check changes next.
- **Where:** `app/src/Shell/MainWindow/CaptureComposition.cs`, `CaptureMapComposition` 57-87
- **What happens:**
  1. The review draws red marks into two pictures, then draws six clean ones and looks for red.
  2. This can find a fault only when one of the six uses a bitmap of the first two.
  3. The code collects the bitmaps but only writes their number into the report. When none is used again, the review still reports `oldMarks = 0`.
- **From the check:** Confirmed. Today `MapPainter.Lease` does use pictures again, so the check works today but would not notice when that ends.
- **Fix:** Keep the bitmaps of the first two frames in a set. After the loop throw when none of them was seen in frames 2 to 7: "The map used no earlier picture again, so old marks were not checked."
- **Conditions:** Do not require an exact number of bitmaps.

### 260. The settings contract names two different default backgrounds
- **State:** open, waits for decision D
- **Where:** `docs/contracts/ui/settings.md` 17-19 ("acrylic by default") against 294 ("Mica by default"); `docs/contracts/ui.md` 482-484; `docs/contracts/pipe-api.md` 640-641; `Settings/SettingsPage.xaml` 207
- **What happens:** the program uses Mica by default since commit 7e0ee845. The Owner ruling about the gear marks and the comment in the page still say acrylic. A reader who follows the ruling could change the default back.
- **From the check:** true.
- **Fix:** in the ruling, write that the page sets no background of its own, so the background that the person chose for the window shows between and around the cards. In the comment, write "the window's background" in place of "the window's acrylic".
- **Conditions:** the rule about the two gear marks does not change.
- **Owner decision:** the text stands inside an Owner ruling. May it say "the window's background, whichever the person chose" in place of "the window's acrylic"? Recommended: yes, because you changed the default to Mica later, and the ruling itself is about the page having no background of its own.

### 262. Expand all, Collapse all and the search box of the file list have no automation id
- **State:** postponed
- **Second opinion:** When the file is open.
- **Where:** `app/src/Controls/FileBrowser.xaml` 26-37, 39-50, 53-59
- **What happens:** `docs/contracts/ui.md` 200-201 says that actionable controls carry a stable id, so that checks find them. These three have neither an id nor an `x:Name`, which WinUI uses when no id is set. A check can find them only by their translated text.
- **From the check:** true. The names below are free in the class. No check looks for these controls today.
- **Fix:** give them `x:Name="ExpandAll"`, `x:Name="CollapseAll"` and `x:Name="SearchBox"`.
- **Conditions:** the file list exists in the Add dialog and in the inspector, so the names occur twice, as the table's name inside it already does.

### 265. The proxy types show as SOCKS5, SOCKS4 and HTTP in Chinese too, and the code and the owner's ruling disagree about it
- **State:** open, waits for decision E
- **Where:** `app/src/Settings/ProxyDialog.xaml` 25-27; `app/src/Settings/Proxy.cs` 388-396; the same kind of names in `app/src/Torrents/Peer.cs` 609-617 (TCP, UTP, I2P, HTTP)
- **What happens:** The names are written in the code, so every language shows them in Latin letters. The comment in `Proxy.cs` says "Protocol names, which are not translated". The owner's ruling in `docs/contracts/localisation.md` says that technical names are translated too, and its list of exceptions has no protocol names.
- **From the check:** The conflict is certain. The code is deliberate, but only an agent's comment supports it.
- **Owner decision:** Do protocol names in a list stay in Latin letters in Chinese? Recommended answer: yes for SOCKS5, SOCKS4 and HTTP in the proxy settings. A proxy service tells the person "SOCKS5", and the person must find the same word in the list. A translated name would make the right choice hard to find.
- **Fix:** With yes, add these names to the exceptions in the ruling's paragraph and change no code. With no, add the names to the six catalogues, read them in the places above, and change the proxy tip together with the list.
- **Settled by:** the owner's answer.
