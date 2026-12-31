# Torrent interaction

The [shared UI policy](../ui.md), including [commit behavior](../ui.md#committing-edits),
applies to this contract. [Workspace](workspace.md) owns shell commands, panes
and saved presentation; [status and feedback](feedback.md) owns notifications.
The [engine](../engine.md) owns operation semantics and durable state.

## Torrent table and commands

The table starts with Name, Size, Progress, Status, Down speed, Up speed, Time
left, Ratio, Seeds, Peers, Added, and Completed; the person can hide, show, and reorder them.
Queue, Size, Progress, Status, Down speed, Up speed, Time left, Ratio, Seeds,
Added and Completed keep at least their fitted widths during fills, because
cutting these short values hides their meaning. Name gives way to them only
down to the 150 DIPs that a [fill](../../../lib/TableView/docs/tableview-contract.md#10-column-widths-resizing-and-fit-commands)
keeps for a column with content; in a narrower window the columns at the right
are cut off instead, so each row still shows which torrent it is. Progress percentages stay on
one line even when a person narrows the column directly.
Time left reads in its two largest units, such as 3 d 4 h or 45 min, and 100
days or more reads as ∞, because a raw count of minutes cannot
be read at a glance. Seeds and Peers each show the connected count with the
swarm total in parentheses: the tracker's count when it
reports one, otherwise the peers this session has heard of. Peers excludes
seeds. Both sort by the swarm total, because it shows how widely a torrent is
shared, while the connected count follows this session's own connections.
Added and Completed read as elapsed time, such as 3 hours ago, because
how long ago a torrent arrived or finished is what the person compares; the
exact date and time is the tooltip. Completed shows a dash until the torrent
is complete.

A check or a move that waits for its [drive](../engine/files.md#drive-turns) shows
Check or Move beside Hourglass. Queued downloads use Hourglass too. The tooltip
retains the full waiting state, which remains searchable, and names what the
job waits for, such as "Waiting for C:, used by Ubuntu 24.04": the drive by the
letter or server of the torrent's own folder, because the person does not know
disk numbers. A move that waits only for another torrent's file work names
that torrent instead, such as "Waiting for the files of Ubuntu 24.04". No
queue position shows, because each drive has its own order.

### Queue ordering

Natural order follows the engine's download queue. The Queue column shows
one-based queue positions and a dash for torrents outside the queue. The engine
owns order and renumbering; the window saves only its table layout.

Dragging a selection opens the numbered queue wheel under any table sort.
The wheel starts at the average of the selected queue positions. While holding
the button, scroll to a destination and drop between numbers. Selected torrents
without a queue position remain untouched; a selection containing only those
torrents does not open the wheel, because there is nothing it can move.
Destinations include the complete queue even when the table is filtered.
Queue menu and keyboard actions use the same engine operation as dragging.

### Commands

Torrent commands are Pause, Resume, Force start, Open, Open folder, Copy magnet
link, Copy info hash, Move files, Verify, and Remove. Download in
sequential order and Download first and last pieces first are menu choices
beside them. An item is checked when every selected torrent
has that choice and mixed when only some do. Choosing a checked item turns the
choice off for all of them, and otherwise turns it on for all of them, so one
click makes a mixed selection consistent. Choosing one leaves the row context
menu open, under the [choices ruling](../ui.md#native-controls-and-visual-authority).
The inspector does not repeat them:
the item already shows the choice where it is changed. Open hands the file
of a single-file torrent, or the folder of a multi-file torrent, to Windows as
Explorer does, only on the person's request. Double-click and Enter on a row
invoke Properties in both Torrents and Library, showing and expanding the
inspector even when it was hidden or compact. Properties in the context menu
does the same. Close and View > Inspector hide the pane through the same draft
guards. **Owner ruling:** Inspector visibility, compact state and split size
belong to the shared workspace, as filter-pane visibility does. Switching
between Torrents and Library changes the pane's content and preserves those
choices, because navigation must not move the workspace or undo an explicit
Close. Selecting a Library row updates its content without opening the pane.
When no torrent or several are selected, or the inspected torrent is
removed, the pane stays open and shows how many are selected, because a pane that
closes and reopens as rows are selected moves the table under the person.
Add torrent file opens
the native picker, and Add magnet
link opens a field for the link even when the Add dialog is turned off; the
source then follows the magnet dialog preference. Pause all and Resume all
are in the window and the tray, and keep each torrent's own
[paused or running state](../engine.md#state-and-work). Exit is in the window as
well as the tray.

### Torrent speed limits

Limit torrent speed… sits beside the piece-order choices in Torrent, the row
context menu and command search. Its name says torrent because Speed limits…
already opens the global limits. It opens a dialog that names the torrent, or
the count for several, with a download limit and an upload limit in the rate
units Settings uses; an empty field or 0 means no limit. When the selected
torrents differ, a field starts empty and reads Mixed, and leaving it so keeps
each torrent's own limit. Save applies both fields; a refusal keeps the dialog
open with its error. Each limit is one fixed cap. The lower of the torrent's
limit and the current global limit applies, so the schedule, alternative limits
and Pause all keep working through the global limits, and no torrent needs its
own alternative limits or schedule. A limit above the global limit is accepted,
and the limit fields' tooltip shows the current global limit so the person sees
which one applies. The menu item is a command, not a check box, because it opens
the dialog instead of switching a limit. Its gauge shows the state: the needle
is low when every selected torrent has a limit, halfway when only some do, and
high when none does. Screen readers hear On, Off or Mixed. The inspector's General
view states the torrent's limits, because a person who wonders why one torrent
is slow opens its properties. An optional Speed limit column, hidden by default
because most torrents never have a limit, lets the person find every limited
torrent: it shows ↓ 500 KB/s, ↑ 1 MB/s or both, and stays empty without a limit.
Its accessible text names download and upload instead of the arrows. It sorts
by download limit and then upload limit, with no limit as the highest value, so
an ascending sort lists the limited torrents first.

## Remove and unfinished tasks

Remove keeps data unless the person ticks a check box. One Remove torrents
dialog confirms every removal, by default, with the affected torrents, a Remove
button and a safe Cancel action. Remove confirms because a removed torrent
cannot be restored without its torrent file or magnet link. Two check boxes, one
under the other, say what else goes: Delete files, with the total size of the
downloaded files, and the .torrent files the torrents were added from, with
their size, shown only when a selected torrent's .torrent file still exists,
with n of m when only some do. The dialog waits 300 ms at most for the disk
that holds the .torrent files, because a sleeping drive or an unreachable share
answers after seconds. Without its answer the check box counts the .torrent
files the engine recorded and gives no size. As in File Explorer, the key
chooses the deletion mode and the dialog never asks it: Delete, or a click on
Remove, sends ticked files to the Recycle Bin, and Shift with either deletes them
permanently.

A line under each check box states the result for its files, so the button
stays Remove and each result has its own label: Kept on disk while the box is
not ticked, because people read Remove as deleting files; Moved to the Recycle
Bin; or Deleted permanently. When other torrents use some of the files, a
second line under Delete files says that those are kept. It keeps its place,
empty, while the box is not ticked, so a click moves nothing. A permanent
deletion takes the caution icon, because the Recycle Bin can restore the rest.
The icon and the text stay grey when the result is what the key asked for, as
with Shift; colour marks only a result the key did not ask for, below.

Some files cannot go to the Recycle Bin: files on a drive without one, such as
a network share or a USB drive, on a drive whose Recycle Bin is turned off, or
larger than it allows. As in File Explorer, Delete deletes them permanently,
and the line says so before Remove is clicked, because the person pressed
Delete expecting the Recycle Bin. In Recycle Bin mode Remove asks the engine
once where the downloaded files go (`deletion_preview`), before it removes the
torrents or opens the dialog, and never again while the dialog is open. Files
on a drive that does not answer count as files that cannot be recycled, so the
line never promises a Recycle Bin that may be missing. Without an answer the
person cannot be told, so the engine keeps such files, and the window then
reports that they were kept, with the folder.

The line states the permanent part first and what goes to the Recycle Bin
second: "4.4 GB permanently, 1.6 GB to the Recycle Bin". When every file goes
permanently it reads "Deleted permanently", with the size only when other
torrents keep some of the files, because the engine's sizes leave those out and
the size beside the check box includes them. The permanent part and its icon
take the full caution colour, because dimmed to the opacity of the grey text
beside it the warning is the hardest text to read in Light. Elsewhere only an
icon carries a status colour; this text does too because it warns of a result
the person did not ask for.

The check box always gives the size of all the downloaded files, because it
names the files; a size of only the recyclable part would read "Delete files
0 B" for files on a network share. Its label is the same in every mode, because
the line under it says how the files go. A .torrent file that cannot be
recycled stays on disk, because the line under its check box says that it goes
to the Recycle Bin.

Only Remove
saves the check boxes for the next removal. Add, Remove torrents, the
window's Exit confirmation and the [unfinished tasks](#unfinished-tasks) question
use the shared dialog footer's Don't show this
dialog again checkbox; only submitting saves that preference. Delete and
Shift+Delete then remove directly with the saved check boxes, and a refused
operation opens the dialog with its error. The dialog still opens when
Delete would delete files permanently, as File Explorer asks, because the
person would otherwise never see the warning.
Settings can restore confirmation. The dialog's default,
focus and buttons follow the ruling in [Buttons](../ui.md#buttons).
After confirmation closes, focus returns to the table's row surface before removal, without
changing selection or introducing a keyboard focus cue after pointer focus.
Routine stop, start, and applied settings need no confirmation.

<a id="unfinished-tasks"></a>**Unfinished tasks.** Exit, its 10-second end or a
crash can leave disk work unfinished: moves, checks and file deletions. The
Unfinished tasks setting decides what the engine does with all of it at start:
Ask (the default), Continue or Discard. It is a ComboBox in General's Startup
and closing group, because it decides what happens at start, and choosing Ask
restores the question after Don't show this dialog again. The
[pipe contract](../pipe-api.md) owns its words and the snapshot field that reports
the waiting work.

With Ask, the window opens one Continue unfinished tasks? dialog for all the
waiting work, never one per torrent. Its body lists what waits, one line for
each kind that has work, with its count, such as 3 moves, 1 check, 1 deletion.
The title is short because a dialog title never wraps, and the list says what
the title does not. Its buttons are Continue, the default, and Discard. It
is Discard and not Cancel because in Windows Cancel means change nothing, while
this button deletes the files that moves copied; the tooltips say what each
button does to each kind of work. The dialog has no Close button, because
nothing is not an answer here: the engine keeps the work waiting and the torrents
stopped until the person answers. Escape therefore leaves the dialog open. Only
an unavailable engine closes it, because the dialog could not answer anything;
it opens again when the engine reports the same waiting work.

The dialog opens once for each time the engine starts waiting. It waits until
the window is on screen and no other dialog or file picker is open, and then it
opens before a waiting Add draft, because the engine holds drive work until it is
answered. A snapshot that was sent before the answer does not open it again. A
failed answer is reported and leaves the dialog open. The Don't show this dialog
again check box saves the pressed button as the setting, Continue or Discard,
after the engine accepted the answer; a failed save is reported like any other
setting.

## Disconnection and progress

Retain recognizable identity and last-known read-only values on disconnect, mark
them stale, and disable writes until the engine is available. Current speed is
unknown while disconnected and displays an em dash; old rates must not appear
current. A peer that was connected keeps its row, progress and totals, and shows
the state Unknown and an em dash for both speeds. The Speed chart keeps its
samples and its view, stands at the newest sample, and its legend names the time
of the value it shows. Show loading separately from an empty list. Progress fills its column
through the shared active and muted styles in `App.xaml`. Torrent rows, the
inspector summary and file rows consume those styles rather than choosing their
own progress colours. Torrent rows draw the bar as two rectangles with the
`ProgressBar`'s own track, fill, error and border resources, because a
`ProgressBar` builds its template and updates its visual state in every row a
sort moves: its state updates alone took about a seventh of a sort's layout
with 79 torrents on 16 December 2026. The rectangles do not animate a growing
value or fade into the error colour. File rows keep the `ProgressBar`, whose
indeterminate state shows a file whose progress is unknown. File and folder
bars are muted at 100%; incomplete bars retain the platform accent. Stopped, paused and finished torrent bars are muted,
verification remains prominent, and native progress error states retain their
severity resources. Written status preserves the meaning without colour.
Routine outcomes are announced to assistive technology without a visible toast;
actionable failures follow the
[feedback placement policy](feedback.md#feedback-placement). Pending operations
and failures remain visible without exposing internal protocol machinery.
Reconnection preserves presentation state according to the pipe API contract.
After reconnecting, show the confirmed list; do not leave a permanent busy state.
A missing row means the torrent was removed, not that its files were deleted; a
deletion failure arrives as a notification with Open folder.

## Unfinished input

Leaving a tracker list applies it, as leaving a setting does, and failed file
choices are sent again. Incomplete, invalid or refused edits retain their
editor and error instead of changing context; Settings and its schedule follow
their [notification and navigation policy](settings.md#committing-settings).
A torrent that leaves a filtered table leaves its selection, but the Inspector
keeps that target and any unfinished edit. If the engine or target is unavailable,
leaving drops file choices because Retry is unavailable and those choices have
no Cancel. Window close drops edits that cannot be saved.

Add and Move ask before departure when the person has entered a source or a
destination. An untouched editor or options alone do not justify a question.
Save runs Add or Move; a failure retains the editor and its error. Discard drops
the draft and continues; Cancel retains the editor and focus. The question
names the unfinished work and its action: Add's sources, or the folder the files
go to. Save and Discard tooltips explain their
effects. Cancel is the default, so closing cannot unexpectedly start work or
discard input. Deleting files has its own confirmation unless suppressed.

Restart stays reachable inside an open Add draft while the engine is unavailable,
as in the main window, so a modal editor cannot block recovery.

## Add

The task answers: what is being added, which files are wanted, and where they go.
Add to top of queue is an always-visible option, initialized from Settings (off
by default). For a batch,
it places the new torrents first in their displayed source order, so choosing
the option does not reverse the list the person reviewed.
Use native source/destination pickers and an editable magnet input with an
explicit Paste action. Read the clipboard only after the relevant user action.
Preserve accepted input and choices when a picker is cancelled or a replacement
source fails; successful replacement deliberately starts a new preview.
Getting metadata transfers pending magnet text into the staged source once.

Show preview progress immediately, keep cancellation available while acquiring
metadata, and expose file choices when metadata is ready. The engine supplies
that metadata; the window does not parse torrents or impose an old client's
file-choices-only-after-add limitation. Unknown metadata is an explicit state,
never an invented file list or silently started payload transfer. Add is
available before magnet metadata arrives, so a slow swarm does not hold the
person in the dialog; the torrent then wants every file, and file choices move to
the inspector's Files view.

**Owner ruling: several sources added together are added at once, with no
dialog and no question.** This covers one drop or paste, and several files opened
from Explorer that reach the window together. They go to the default folder with
the default options, and the torrents they add are selected in the list, so the
person sees that all of them arrived. A torrent already in the list is selected
where it is and keeps its trackers, because offering a merge would be a
question. When the engine has no room for another preview, the window adds
the prepared sources before trying that source again. All groups share one
selection and one failure summary. Matching inputs in later groups can add
trackers only to torrents added by that same batch. A source that fails is
reported in the window's error toast and dropped. The toast names the first
source that failed, gives its reason and counts the others, so the person
knows which file to look at. File choices for
each torrent are made later in the Files view. One drop of thirty torrents opens
nothing, because a cascade of dialogs is the failure this protects against.
Several files chosen through Add torrent file
open one Add dialog, unless the person turned that dialog off; then they are added
with the default options, and a source the engine refuses opens the dialog with
its error. Sources that arrive
while the Add dialog is open join it, so a second dialog never opens. A source
that already waits for the Add dialog or the merge question, as while another
dialog is open, keeps waiting when several sources arrive together: they are
added at once without it, so it still gets its own dialog. The dialog has a
Don't show this dialog again check box, which turns off only the dialog preference
for the source kinds submitted: torrent files, magnet links, or both in a mixed
dialog. A magnet-only submission never changes the torrent-file preference, and
cancelling changes neither preference.
Add keeps field validation beside the magnet or destination, and refused Add,
empty file selection and disconnection in its inline error bar, so the open
draft keeps its explanation and recovery action visible. Source preview
failures use the existing error toast, once on the transition into failure
during polling rather than on every poll; they do not resize an active editor.
Source rows retain their failure descriptions. Clipboard access failures also
use the existing error toast because they do not invalidate the draft.
Disconnection already disables editing and keeps Restart in the dialog. The
error bar takes space only while visible; the dialog keeps its fixed size and
footer, so a potential error does not permanently take space from the file
browser or magnet editor.
If a source has no wanted files when a single-source task becomes a batch,
Select all files beside that source restores a valid choice. Keep prior file
choices until this explicit action; adding another source does not reset them.

Equivalent staged sources keep all their original inputs on the one draft entry.
Reconnect previews them again through the engine's existing preview owner,
preserving distinct tracker URLs and the user's file choices. The engine holds
a preview's choices for one connection, so the source keeps the choices the
person made, including one whose send failed when the connection dropped, and
sends them to the new preview before its rows show. Literal input
deduplication keeps case-sensitive tracker paths distinct.

When sources require the Add dialog, those arriving during another modal task
remain in the Add draft and open when that task closes. Turning a source kind's
dialog preference off allows direct addition during other tasks; an already-open Add dialog
still owns new sources and its choices. Failure to show a dialog does not cancel
its input. One window-owned shortcut path keeps application actions out of modal editors;
Close and Exit still follow the unfinished-input rules.

The preview follows the shared [file browser](#file-browser) rules.
Keep file identity and selected bytes clear; when a known list
has no wanted files, explain why Add is unavailable. The destination starts from
the configured default or last-used download folder, initially Windows' Downloads
known folder, and remains changeable through a native picker. A failed
free-space check must not be presented as proof of an invalid folder.
The destination also offers recent folders: the default folder and the folders of
the newest torrents, six at most. They are derived from the default folder and
existing torrents rather than stored, so removing a torrent removes its folder
from the list. Dropping a single
folder on the open dialog makes it the destination. Free space for the destination's
drive appears under it, and a warning replaces it when the wanted files do not
fit; the warning never blocks Add, because the person may free space first.
Below free space, Set as default download folder is a draft choice saved through
Settings after Add succeeds; Cancel leaves the saved default unchanged. When
that save fails, the dialog still closes, because the torrents are added, and
the error toast says that the setting was not saved. It is
disabled when the entered folder is empty or already the configured default.
Two paths name the same folder when they are equal after `/` becomes `\` and a
trailing directory separator is removed, ignoring case; the comparison reads no
disk, so a sleeping drive never holds the window. The recent folders, Move's
From and Remove's folder groups compare folders the same way.
Enter in the folder field commits the typed path and invokes Add through the
dialog's default button. Add itself asks the engine which torrents use files at
a folder the person just typed, so it never waits for the once-a-second check.
When the answer names torrents that the dialog did not show yet, Add stops and
the dialog names them; the next Add goes through. Their line stands under both
sides, above the error bar, because a narrow window hides the folder's side.
When the recent-folders list
is open, Enter only selects its folder, so choosing a recent folder does not
submit the dialog.
Free-space reads run off the UI thread, including for network paths. An unavailable
drive or share shows an error icon and explanation in the free-space row; other
failed reads remain unknown rather than declaring the destination invalid.

The dialog shows the folder and options on the left and files on the right, with a splitter between
them that keeps its share of the width while the dialog is open. An icon toggle,
whose tooltip reads Hide folder and options, gives the files the whole width; the left side starts hidden when the files would
have too little room beside them, so file names stay readable in a small window. ContentDialog cannot
be resized by dragging, so the dialog has Maximize and Restore in its header: the
default size suits a typical torrent, and Maximize fills the window and follows it.
Close follows Maximize at the right of the header, where Windows places it, and
does what Cancel does.
The magnet field wraps one link across multiple visible lines and scrolls
vertically, using the available right-pane space. Wrapping does not insert line
breaks into the link. Paste and Preview sit at the right below it, using the
footer's button-width, inter-button gap and uniform padding tokens. When sources
are previewed, they share the pane with the editor so its height cannot hide
the preview.
The commit button is Add, and its tooltip says whether the torrent starts; when
several torrents, including typed magnet text, will be added, the tooltip gives
the count.

Keep one dialog with a reachable native footer. A long body scrolls; the virtualized
file list has a finite viewport and owns its collection scrolling. Do not create
another page or state model solely to accommodate a short window.

Commit captures source and choices once, indicates pending work, and does not
promise that Cancel can undo an accepted command. A confirmed addition reveals
the torrent. A duplicate in the dialog preserves the existing torrent's saved choices
and data and offers a path to it; when its source lists trackers the existing
torrent lacks, it offers to add them. Direct batches follow the no-question
policy above. A rejected choice returns to the relevant field;
an uncertain outcome follows the protocol's reconciliation rules.

A new torrent may use files another torrent already uses, such as the same
content from a second tracker; the [shared-files policy](../engine/files.md#shared-files)
allows it, and verification reuses the files. Pieces that do not match are
downloaded again over those files, so the dialog names the torrents that already
use files at the chosen destination before Add. To replace an older torrent, the
person removes it, keeping its files, and adds the new one; the initial release
has no automatic Replace action.

## File browser

The engine holds the files, their choices and the search; the browser shows a
window of at most 10,000 rows, the
[file browser's window](../pipe-api.md#file-browser), so a torrent of 250,000
files costs little memory. A torrent whose whole tree fits the window is held
whole. Above it, the browser shows the levels that fit from the top and reads
a folder's entries when the person opens it; the folder shows as loading until
they arrive. When the window is full, the folders opened longest ago collapse,
only as many as the opened folder's own entries need; its deeper levels use
only the rows still free. Collapsing such a folder forgets its rows, so opening
it again shows the engine's current values. A folder whose entries do not fit
says Too many to list, never opens, and still takes a checkbox and a priority.

Search within files changes which rows show, not wanted choices. The engine
searches after a short typing pause: each query word must start a word of the
file's path, as the [search ruling](../../../AGENTS.md#working-rules) requires.
The results show the matching files with the folders on their paths, and each
matching folder with its contents, within the window; beyond it, a line under
the list says how many matches are not shown, and sorting orders only the shown
matches. Clearing the search shows the tree again and opens the folders that
were open, in the order they were opened; the others stay closed. Bulk selection
has an explicit scope: Select all/none acts on every file matching the search,
and its label gives their count. Folders form an expandable hierarchy. A folder's wanted
checkbox and priority apply to every descendant, including collapsed and
unloaded files.
Folder priority offers Leave unchanged to preserve individual child priorities;
Normal, High, and Low apply once to all descendants. Mixed wanted choices show
an indeterminate checkbox, which a click or Space turns into wanted, as Select
all does. The same file browser serves Add and the inspector, so these rules
have one owner. Keep its summary, search, and bulk actions on one compact row and give
the list the remaining viewport, because files are the task's primary content.
Collapse all appears when the list has folders, and Expand all when it also
holds the whole tree, because expanding unloaded folders would read the whole
torrent. Each row shows an icon for its file type so a long list can be scanned.
The row context menu offers the priorities for the selected rows, and no button
repeats them, because every row already shows its own priority list. F2 on a
passive row opens that menu for the selection when the current row belongs to
it, otherwise for the current row alone. The
inline priority editor changes only its own row. All entry points use the same
priority operation: expand folders to their descendant files, union by file
identity, and apply each file once. This keeps an overlapping folder and child
selection from submitting the child twice. Ordinary tree, checkbox and ComboBox
keyboard behavior remains native.

The File column stays first and visible. Size and Priority are available in
both Add and the inspector; Progress belongs only to the inspector because an
addition has no download progress yet. Size, Priority and Progress keep at least
their fitted widths during fills, so sizes and choices stay readable. Progress
percentages never wrap. Neither host permits row reordering.
Sorting applies to siblings, using file names and numeric sizes, priorities
and byte-weighted progress rather than formatted text. A new torrent clears
row selection so paths shared with the previous torrent cannot inherit command
targets. Search preserves wanted choices and priorities; selection follows the
table's visible-row pruning. Folder values include all descendants, as the
engine counts them, so a displayed total describes the same files its command
changes.
Row Ctrl+A selects visible command targets without changing wanted state.
Changing a wanted checkbox preserves row selection, and Space uses the native
checkbox behavior. Mixed priority does not present a uniform value or change
files merely by opening its menu; it sorts before Skip in ascending order.
The context menu follows the table's target selection. A choice shows on the
rows at once and goes to the engine, because the product has no Apply step: Add
sends each choice to the preview at once, and Add waits for those replies before
it adds the torrent; the inspector's draft sends one edit at a time, as
[Unfinished input](#unfinished-input) describes. A refused choice shows the
host's error; in Add the rows are then read again. That error in Add has its own
first sentence as its title, not Torrent not added, because nobody pressed Add.
It never disables Add, and it goes when a later choice or preview succeeds. After a choice the results of
a search keep their rows and take new values only, so a folder that the person
closed stays closed.

## Inspector and edits

Selection accepts the current row and publishes it. Only the active shared
inspector observes that state; its handler cancels obsolete work and schedules
the new subject without resetting or loading detail in the selection call stack.
The small unfinished-edit departure guard remains before selection acceptance.
Closing detaches observation, so later selections perform no inspector work.
Inspector reads and notifications, selection bindings, command states, menus
and status layout follow the selection's rendered frame at low dispatcher
priority. A newer target cancels callbacks waiting for the previous frame as
well as its reads. An accepted table selection does not enumerate the torrent
view again unless it needs correction, so ordinary clicks do no work proportional
to the number of visible torrents.
The UI keeps up with the person. A click moves the selection at once and the
rest follows. A newer click drops the display work that the person no
longer wants to see, such as the old torrent's reads, row publications and map
picture, and starts the new torrent's work after the selection's frame, because
work for a torrent the person has left delays the next click. A click
cancels display work, never a command: closing a dialog while Apply runs does
not cancel Apply. A press on a row is never lost, except a press on a row that
is still invisible as it arrives
([TableView contract, section 13](../../../lib/TableView/docs/tableview-contract.md#13-selection-and-keyboard-behavior)).
A click is refused only while the inspector saves an edit, which takes one
engine round trip.
The old torrent's display is not frozen at the click. Its reads and its map
picture are cancelled, but a freeze would need its own state in the table, the
map and the inspector, because more than seven paths restart work for the old
torrent. Row publications keep their dispatcher priority: a click's hit test
runs any waiting layout first
([TableView implementation](../../../lib/TableView/docs/tableview-implementation.md#winui-list-behavior-the-design-depends-on)),
so a lower priority protects no click, and only less pending layout does.
Peer and tracker parsing, file-tree construction, piece classification and
history assembly run in the background. Applying changes to live peers, trackers
and locations yields after about 16 ms of work, so input can change the target
without waiting for the whole reply. Peer preparation publishes ready batches
after each 16 ms background slice instead of waiting for the entire list.
Existing rows remain until the completed snapshot confirms their removal.
Tracker rows are prepared in the background. Inspector refreshes coalesce
at low dispatcher priority and only
the visible section receives its data. Late replies belong to their original
context and cannot replace the current detail. A pipe request already sent may
finish, but the inspector stops waiting for it and ignores its reply.

Changing the selected row keeps the displayed inspector content and heading
until the new row's detail is available. Loading never clears a populated table
or replaces it with a spinner. The ready rows replace the source directly,
using TableView's native row transitions. Retained content cannot edit the new
target while its replacement is pending. Pieces likewise keep their existing
bitmap until the replacement has rendered.
The wait ends when the new detail arrives, its read fails, the engine
disconnects or the inspector closes. After a failure or a disconnection the
inspector shows the new torrent with the facts its row knows, because the
previous torrent's heading above the new torrent's error names the wrong
torrent. The wait starts only when the inspector accepts the new target, so an
unfinished edit that keeps its target stays usable. When that target is removed
from the list, its editor still takes input and Cancel, and only Save is
disabled; Cancel then shows the current selection at once.

The inspector shows one failure, and Retry repeats the action that failed: it
reads the section again, sends the file choices again or reannounces. A refused
tracker list has no Retry, because Save stands in the editor and is that action.
A successful read clears only the message of a failed read, because it repairs
neither an unsent edit nor a failed reannounce.

Peer batches retain the last published list when completion adds no membership
or order change. Value-only updates do not rebuild an unsorted peer or tracker
view. Unchanged peer, tracker and file replies do not request another sort pass.
Changing an implicit aggregate selection retains its shared Peer instances.
Scope pruning uses the existing explicit row-release path, and refreshed replies
reconcile at the same peer owner. A true torrent retarget or engine session
change still invalidates its previous detail.
TableView owns collection reconciliation and row transitions, whether the source
notifies changes or is replaced as a snapshot. A host never animates, holds or
suppresses a row transition itself; the owner: "u must not handle animation out
of tableview".

While the engine restores a selected torrent, the inspector keeps its loading
state and retries detail reads with the existing summary updates. This wait
asks for no action from the person.

Filters and Inspector use the shared [Pane](workspace.md#panes-and-filters)
for chrome, controls and compact presentation. Docking determines the compact
strip's edge; an undocked pane stays expanded without Pin. The workspace owns
accepted visibility, placement, compact/maximized state, saved dimensions and
departure guards. Pane buttons request changes through that owner, so shared
drawing cannot bypass an unfinished edit or move another pane. Torrents
and Library show their content in this one inspector, so its
visibility, Pin, Maximize and requested height stay the same when the person
switches pages. A page without a selection shows its empty message inside the
open inspector. Pin and Close keep the maximized choice for the next time the
inspector expands.

**Owner ruling:** the six inspector sections use a native SelectorBar at the
start of one header row. Each section, and each Library section, shows a Segoe
icon before its name, as Microsoft's SelectorBar guidance does. The torrent name is centred in the space between the
SelectorBar and the Pin and Close icon buttons. The owner
could not get used to a left navigation pane, and one row keeps the sections
visible while the working view gets the full inspector width. The person
adjusts the inspector's height with the split.
The torrent heading shows its name and size without a status icon, so status
does not compete with the subject's name.

Pin collapses the shared inspector to a ten-pixel horizontal bar immediately
above the status bar, within the workspace. The ten-pixel slot contains an
eight-pixel button and a two-pixel top gap separating it from the content.
A centred Segoe Ellipsis opens it
again. The bar clips the icon without increasing its height. Collapsing preserves
the target, section, requested height and unfinished edits; it does not close the
inspector. Close hides it through the existing draft guards. View > Inspector is
available in both modes and uses that same guarded hide action, then restores the
previous compact or expanded presentation when shown. Explicit Properties and
file-reveal commands expand it so the requested content is visible.

General, Files, Peers, Trackers, Speed, and Pieces answer different questions;
request data only for the visible view. Preserve useful data coverage and choose
each layout for its task. The Pieces view is the [Pieces map](#pieces-map).
Peers and Trackers use the existing TableView, sharing its header, selection,
column, keyboard, and scrolling behavior with the main torrent table. Files and
the Add dialog's file browser use TableView's
[hierarchical rows extension](../../../lib/TableView/docs/hierarchy.md#files-browser-integration)
for wanted, size, progress, and priority content, because folders require
hierarchy. Torrent-specific file commands stay in the application. Tracker error
status text uses the critical brush; other tracker states remain neutral, so
failed trackers stand out without colouring every healthy row.

### Peers and connections map

Peers has one compact State column: Known, Connecting, Handshake, or Connected, with
a leading Segoe icon. Known means a retained address without a current connection;
its connection statistics show a dash. Tracker Status likewise has a leading state icon. Icons
are static, use the existing inline size, and stay out of automation; the text
still names every state. An unidentified client shows a dash. Connection uses
Plain, RC4, or TLS, with unknown encryption until the handshake finishes. Its
tooltip distinguishes handshake obfuscation from encrypted payload. Web seeds
report unknown encryption when their sample lacks that information, and their
upload tooltip explains that they only provide downloads.
Peer State tooltips explain the connection stage and discovery sources; rate
tooltips show interest, choke and observed bandwidth, network or disk waits.
These facts explain the current sample without claiming one cause for a slow
transfer.

Peers starts with Address, Download speed, Upload speed, Progress and State,
so current transfer activity stays visible before secondary connection details.
Client, Country, City, Connection, Downloaded and Uploaded follow.
Connection uses the existing transfer-direction arrows and theme colours for
incoming and outgoing beside the transport, followed by ShieldCheck for RC4,
ShieldPlus for TLS, or ShieldOff for unencrypted payload. Unknown encryption
has no icon. The shields give the encryption state a compact,
recognizable context; the tooltip and accessible name retain the full direction
and explanation. A retained address without a connection shows a dash without
direction or encryption icons.
The Connection column sorts by kind, not by its hint sentence: known peers
first, then TCP, uTP, I2P and HTTP, with outgoing before incoming, so the order
is the same in every language. A peer cell's tooltip text is bound to its row
and changes with each update, because a tooltip that WinUI registers lazily does
not open on the hover that registers it, and Narrator reads the hint from the
cell's help text.
The generated Download and Upload headers in Torrents and Peers supply Down
and Up as TableView `ShortName` alternatives. Torrents also supplies Q for Queue
and ETA for Time left, so a long heading alone need not keep these columns wide.
Peers supplies Down total for Downloaded and Up total for Uploaded, keeping
cumulative amounts distinct from the rate columns.
Seeding uses Sprout. Numeric transfer cells use the shared inline field styles:
download and downloaded values have the download arrow and accent colour;
upload and uploaded values have the upload arrow and upload colour. The same
glyph resources identify rates in the title bar, status bar and Inspector.
A `Field` cell draws a glyph and a text with search highlighting, so plain text
replaces it only in a cell where that is proven to look the same; the owner
rejected a guess as a hack.
**Owner ruling.** A rate shows a number, zero included, while connections are
open or opening, and a dash while none are, so 0 B/s always means "connected
but nothing moves". A downloading, seeding or metadata torrent and
a connecting, handshaking or connected peer show a number; a stopped, queued
or failed torrent, one that checks or moves its files, and a known peer show
a dash. Totals show a number while any torrent in their scope opens
connections. Counts retain
numeric zero; inline seed and peer counts dim each standalone zero, including
its parentheses when present, with the theme's secondary text brush.
Seeds have Sprout, peers and tracker leechers have UsersRoundCollaboration, and cities have
BuildingComplex before their values. Column headers retain plain text.
State uses Unplug for a known address without a current connection, PlugZap
while connecting, Handshake during negotiation, Cable when connected, and
CircleQuestionMark only when the state is unavailable or unrecognized.
Address shows the IP address without its port, followed by a separate,
numerically sortable Port column. I2P destinations retain their full address
and show a dash for Port. Existing peer row identities retain the full endpoint.
Address sorts IP addresses by their numeric value, so 198.67.9.9 comes before
198.67.9.89, with IPv4 before IPv6; an address that is not an IP address, such
as an I2P destination, comes last, by its text.
A torrent's peers keep the order in which they first appeared: a join appends
and a leave removes. The engine lists connected peers first, so its order
changes whenever a peer connects or disconnects, and following it would rebuild
the table's rows each time and move the rows of an unsorted table under the
person. A change to a peer replaces its published record, and records and the
peer lists built from them are never changed afterwards, so worker threads read
them without locks.
Country and City are separate sortable columns after Client.
Country shows the country's flag at the cell's text size followed by its name;
City shows the city name when the installed data provides one. The flag is
decorative and stays out of automation. Tooltips show each value in full when
its column is narrow. A missing country or city shows a dash. There is no switch:
the columns show what the installed data can resolve
([peer location](../peer-location.md)).

Peers shows the map and table by default, so a fresh install exposes both peer
locations and connection details. A saved view choice takes precedence.
The Peers header has one icon-only Segoe ellipsis button beside the existing
pane actions. Its flyout groups Map only, Table only and Map and table under View,
and Countries and Cities under Map detail. Cities is disabled without city data;
Get city data starts the download directly and disappears once installed. Download
progress uses the existing status bar, without a Settings detour or an additional
subtitle. The active tab supplies native buttons, commands, icons, translated
labels and menu descriptions with their enabled or checked states to one header
action slot.
The inspector owns button presentation, spacing, focus order and compact layout,
so tabs do not style header groups or manipulate another tab's actions. At narrow
pane widths, primary actions remain available in the tab's More menu; its opening
handler uses the header's compact state. Pane owns the vertical separator between
visible tab actions and its pane buttons, and presents pin, maximize/restore and
close consistently in both cards. These controls request the existing window
layout operations and draft guards.
Tab menus are built when opened from the current selection, language and provider
availability, so a menu cannot depend on the last content refresh.
The Library model owns section availability, the accepted section and cancellation
when leaving Information. A file without Information temporarily shows File while
retaining the person's section choice. Inspector exposes city-data availability
and its download command; views consume these decisions without inspecting datasets.
There is no additional toolbar or footer row. When both
are visible, the inspector chooses the arrangement that fits the larger map in
the available space, rather than a fixed portrait/landscape breakpoint. The
shared Splitter adjusts their proportions without switching arrangement during
the gesture. Each orientation retains its proportion in the saved layout.
The map and table share live peer observations and keep individual connections
in the table. Connection and active counts join the existing status-bar context;
the line under the Speed totals gives the pointed destination or the chosen
places, their connections and rates, and the map's accessible description adds
roles and precision.
The map area shows total download and upload rates for the inspector's selection
as a Speed readout: the Speed section's icon and the totals, with no caption,
because the icon and the arrows already say what the numbers are, and with
no background or border, so it blends into the map. These totals come from
torrent summaries, including transfers with no mapped location, and use the
existing rate formatting and download/upload theme brushes. One line under the totals
shows the [described place](../peer-location.md#map), and otherwise the
[dot size](../peer-location.md#moving-dots), so the legend moves with the
totals. Both lines align to the edge of Speed's corner, so a longer second
line never moves the totals, and the second line keeps its height while
empty. A place name too long for the map trims with an ellipsis, so its
connections and rates always show. The shared peer-view
menu offers the map's [Place grouping](../peer-location.md#map),
[Animation and Total dots](../peer-location.md#moving-dots) submenus, then
Speed position: Top-left, Bottom-left or Bottom-right, saved with
the peer layout and starting at Bottom-right. Top-right stays reserved for the
map's close button. The zoom and Fit controls sit at the bottom centre, so
moving Speed never moves them.
Peer-view choices save to the window layout when changed, and splitter
proportions when the drag finishes, so the person's map preferences do not
depend on a normal window close.
[Peer location](../peer-location.md#map) owns aggregation, precision and rendering.
With no torrent selected, Peers shows all torrents and Speed shows session
history. With multiple torrents selected, both sections combine only that
selection. General, Files, Trackers and Pieces require one torrent and are
disabled otherwise. When the selection changes to several torrents, the chosen
section stays, and the pane shows how many torrents are selected.
Scope normally follows the selection. The toolbar and View menu offer Selected
connections map (Ctrl+M) and All connections map (Ctrl+Shift+M). Selected is
available only with a transfer selection on Torrents; All is also available from
Library. These commands use the existing inspector: hide filters, select Peers,
choose Map only and maximise the pane. The selected scope stays on those
transfers even when a table filter drops their rows; All includes new transfers
as they arrive. Neither command changes the table's selection or filters.
Another torrent, selection, scope or place on the map is another list, so the
peers table shows it at once, from its first row and without animation. When the
window has the peers of only some of the chosen torrents, the table starts with
those, and the others join as they arrive. A torrent that joins or leaves the scope by itself changes the rows in place,
because a jump to the first row would then come from nothing the person did.
The window layout remembers an open map and its scope, so a window closed on
the map opens on it again, over the restored workspace that Back returns to.
A new installation, which has no saved window layout, opens on All connections
map, because the world map makes a better first view than an empty table; the
menu bar keeps Add, and a drop anywhere on the window adds a torrent.
One temporary entry in window navigation restores the caller's workspace,
filter pane and inspector presentation through Back, Alt+Left or Escape. With
focus on the map, Escape first cancels a drag or clears a choice in the map.
Choosing
another map scope retains that original return point. An explicit layout change,
including filters, toolbar, inspector open/close, compact/restore, section or peer
view, discards the return point and continues with the chosen layout, because
Back must not undo the person's layout choices. Map pan, zoom and Fit keep it.

### Trackers

Tracker headers stay short: Downloads and Next. Header and value tooltips explain
completed downloads reported by the tracker and the next announce or retry;
an unreported count stays a dash, not zero. Status and Message tooltips retain
per-local-endpoint and info-hash-version status, consecutive failures and raw
diagnostics. The visible message belongs to the displayed aggregate status,
so a working route cannot inherit another route's error. Diagnostic text also
appears as automation help. These details add no columns or network requests.

### General

General has two titled groups. Its statistic captions, larger values, state
heading and monospaced identifiers retain their approved roles, making the summary distinct from
detailed property rows.
Transfer holds the status and percentage, a native progress bar coloured as the
same torrent's bar in the table, so completion adds no colour of its own, then
completed content and time left beside the two live rates. Errors replace the
progress summary; unknown metadata has indeterminate progress without an
invented percentage. A torrent whose row has a size shows it before its detail
is read, because the window then already knows its metadata exists. For the same
reason Files says that it waits for metadata only while the window knows of none.
Below them, downloaded and uploaded bytes, ratio, seeds, peers and speed limits
form a statistics strip. Each statistic is as wide as its content and the free
width falls between them, so the strip spans its group instead of leaving one
wide empty column at its end. The strip takes one row when its values fit, else two rows of three, else one column, so a long
value never runs past the group's edge. Properties holds
folder, individual info hashes, magnet link and comment beside added time,
piece count and size, privacy, creation time and creator. Folder and copy
buttons follow their values and act on the inspected torrent. Each group opens
with its group icon and title, as Settings and Add groups do. Both groups sit on
the inspector's own surface, which is already a card, and a divider separates
them, so the groups add no surface of their own. A Segoe icon in the secondary text colour leads
each label; privacy shows a lock or a globe, so its icon also states the value.
Double-clicking a value opens the place that changes it:
a rate or the speed limit opens the torrent's Speed limit dialog, which also
shows the global limit; the folder opens Move files; ratio opens the seeding
ratio in Settings > Transfers; and seeds or peers open the connection limit in
Settings > Network. The other values are facts of the torrent or its history,
so they open nothing. Below 760 effective pixels of content width at 100%
Windows text size, and below a proportionally wider width at a larger text
size, Properties becomes one column, so values retain readable space.

Inspector chrome follows the shared [Pane presentation](workspace.md#panes-and-filters).
Tables inside it follow the
[TableView visual contract](../../../lib/TableView/docs/tableview-contract.md#8-rendering-layout-and-visual-language),
so the inspector does not define a second table appearance.
Files, Peers and Trackers have no extra horizontal table padding: TableView owns
their row and header spacing. A table directly below the pane header has an
eight-pixel top gap, so its header stays distinct from the pane divider.
Toolbars and non-table content keep their content insets. Edit and Reannounce
sit above the table at the right, with equal widths, eight pixels between the
buttons, and twelve above and below the command row. They are immediate table
commands, not dialog completion actions.

Apply individual choices and explicit file commands through the same commit
rules. When a coherent edit needs a draft, keep one active editor bound to the
torrent identity; protect only its unfinished input when changing context or
closing. An untouched inspector and an already-applied change never trigger a
save prompt. A removed target cannot receive a write.

Files permits Select none on an existing torrent. It changes wanted choices
without removing the torrent or its downloaded files; Add still requires at
least one wanted file, because a new download otherwise has no useful work.

### Move and Remove dialogs

Move keeps its facts intact through its close animation and discards the draft
after closure. Remove is a confirmation: it finishes closing before submitting
the command, so row removal never overlaps the modal popup's teardown. A refused
confirmed removal is reported in the window. Its draft is discarded after the
attempt; a removal without confirmation discards it after the command succeeds.

Move torrent moves the torrent's own files; other files in its folder stay.
Its title is Move torrents for multiple selections. One torrent's name and size
are the [line under the title](../ui.md#dialog-layout), and the dialog shows no
list. For several torrents that line gives their count and total size, and a
list card gives each torrent's name and size once, in the same row as Remove
torrents. A card under it holds two aligned rows: From and To, the paths in a
flexible middle column, and Browse beside To. From shows the common save folder
or Multiple locations; each torrent's tooltip reveals its location. To is
editable, and its error stands under it. The list scrolls and gives way while
these rows and the dialog's actions stay visible. Preserve choices when
submission is refused. When other torrents use the files, a card names them
under one check box that offers to move them too and says that they must move
together.

Set download folder is available beside Move files in the row context menu and
in command search. It opens the same editor for the whole selection, with a
Download button. Files stay here beside From says that the original files remain
untouched, and a line under To says that files already there are checked and
missing data downloads again. A failed batch move
from an unavailable location offers Download with the attempted destination
and only its failed torrents. Download starts that recovery directly;
Set download folder opens the editor when the person needs another destination.
When the destination belongs to a location already reported unavailable, the
toast offers Browse instead, for the same failed group. A newly refused
recovery destination updates that toast with its reason and folder choice;
it does not leave Download offered for the refused destination.
Opening the editor reads no original source files.

Move files and Remove are available from selection actions, the row context
menu and command search; Remove has the bin icon, on its button too. Remove torrents
names the torrent count in its title. One torrent's name is the line under the
title, and its folder leads the card of the check boxes. Several torrents stand
in a list card, each with its size, and the line under the title gives their
folder, or the number of folders; with several folders, each heads its group in
the list. The list scrolls while the check boxes stay visible. The dialog opens
once the file scope arrives, which the engine answers from memory, and the
[.torrent files are measured](#remove-and-unfinished-tasks), and Remove is
always available, following [the deletion ruling](../engine/files.md#removal-and-moves).
Its default follows [Buttons](../ui.md#buttons).

<a id="missing-files"></a>**Missing files.** When files of a torrent were
deleted or moved outside TinyTorrent and the engine could not find them, they
wait for the person's [answer](../engine.md#lost-files). One dialog, built
from Remove torrents and sharing its file dialog, answers for every torrent at
once; it adds no visual element of its own, because the person has a task to
finish.

- **Title:** Redownload or skip missing files?, with the Files glyph. It names
  both answers, as File Explorer's Replace or Skip Files does, because the
  person must choose and neither answer is expected; the glyph names the
  subject, because the title has two acts.
- **List:** as Remove's, grouped by folder when there are several, each
  torrent's name trimmed, with its folder in a tooltip, and at the right the count and size of its
  missing files. The count's tooltip names the missing files, ten at most and
  then how many more, within the width a tooltip fits, because the person
  decides by which files are gone; the check box's accessible help text carries
  the same list. The list scrolls in Remove's height, so the parts below it stay
  in view.
- **Check boxes:** one in front of each torrent, checked when the dialog opens,
  when the dialog lists two or more. A dialog for one torrent has no list,
  because unchecking its only torrent would be Cancel: its name is under the
  title, and the body is its folder with the count at the right, whose tooltip
  names the files as in the list. A torrent whose question
  ends while the dialog is open keeps its row, so rows never move under the
  person: its check box turns off and is disabled, and its count reads Found.
- **Footer:** one fact, the count of the checked torrents' missing files and
  their size, such as 4 files · 6.0 GiB: what Redownload will fetch. It stays,
  at zero, with no torrent checked, and both answers are disabled. A dialog for
  one torrent has no footer, because its count is in the body.
- **Buttons:** Redownload, with the two turning arrows, Skip, with an arrow that
  jumps over a dot, and Cancel. Their tooltips say what the
  word leaves out: Redownload downloads the missing files of the checked
  torrents again into their folders; Skip unchecks them, and the person can
  check them in Files later; Cancel decides later, and the files stay missing
  until then. Its tooltip does not promise the message bar, because a closed
  one stays closed until more files go missing. Skip is the default, by the
  [Buttons](../ui.md#buttons) exception for an act the person did not choose:
  the files were most likely deleted on purpose. There is no Don't show again: a remembered answer
  would download or skip files without asking.
- **Answers:** the dialog sends each checked torrent with the question number
  that its row showed and closes at once. The engine looks before it applies
  the answer, so a file that is back is used and not downloaded twice.
  Redownload gives the files back the priority the person gave them, and a
  paused torrent stays paused. Skip makes them ordinary skipped files.
- **Files tab:** a missing file shows as Missing, and checking it there is
  Redownload for that file.
- **Keyboard:** Tab reaches the check boxes and the three buttons, Space checks
  a box and Escape is Cancel; each check box's accessible name is the
  torrent's name. With the engine gone, the file dialog's Restart bar shows and
  the answers are disabled, as for Move and Remove.

Include shared torrents is an explicit choice; the engine rechecks the scope
when the command executes. The engine detects files already at the destination
and verifies them, following [engine moves](../engine/files.md#removal-and-moves), so the
dialog needs no file-location checkbox or repeated resulting path. A refusal
keeps the destination and choices. Accepted
work appears as Moving files with the share of bytes placed; a row error says
where the files are.

### Speed

The Speed view shows the [selected torrent's speed history](../engine.md#state-and-work),
combined history for multiple selected torrents, or session history when nothing is selected,
and replaces its graph when the selected torrent changes. It continues while WinUI
is closed, so reopening shows what happened meanwhile. Unknown gaps, such as the
time before an engine restart, are not interpolated into invented history.
Each observed run reaches its actual first and last sample times, so averaging
does not widen a brief missing interval into half a bucket on either side.

The person can look at any time in the retained day. Zoom and pan work as on
the [peer map](../peer-location.md#zoom-and-pan), so both charts answer the
same hand the same way:

- The mouse wheel zooms 1.25× per notch around the time under the pointer,
  between 5 minutes and 24 hours. A touchpad's smaller deltas zoom by a
  proportional part of a notch, so one swipe does not run to either end.
  A double-click zooms in one step.
- A drag pans once it passes the Windows drag distance. It shows the move
  cursor and keeps the time it grabbed under the pointer. Escape returns to the
  view from before the drag, and so does Windows taking the pointer away, because
  the person never released that drag.
- + and − zoom one step around the marked time, or around the right edge when
  no time is marked. Page Up and Page Down pan half a view.
- Input moves the view directly, without easing, inertia or a zoom animation.

A past view can be as short as the live one, so a zoom always keeps the time
under the pointer in place. The engine keeps one sample a second for the last
five minutes and one a minute before that, so a short view of older time shows
those minute samples as flat steps. A view whose end comes within one average
of the live view's end is the live view again. The 5-minute, 1-hour, 6-hour and
24-hour choices stay visible and show the present; none is highlighted while
the view is between them. A view of the past stays still while new data
arrives, and Now returns to the present.

The chart shows the trend, not every sample: per-second rates jump with each
burst from a peer. A view divides its time into equal parts on round clock
steps (5, 10, 15, 20 or 30 seconds, or 1, 2, 3, 5, 6, 10, 15, 20 or 24
minutes), the shortest that gives at most 60 parts. Each preset gets exactly
60. A zoom between two steps keeps the parts, so the curve keeps its shape and
changes its detail only where the step changes. The chart draws the average of
each part that has samples as a smooth curve that never rises above or falls
below those averages. Download is a filled area and upload a dashed line, so
the two differ without colour. Round clock times are marked under the chart.
While the chart stands still, each time label is whole, because a cut label can
read as another time; while it slides or is dragged, labels move in and out at
the edges.

The live view slides left at the speed of the clock, like a conveyor belt,
instead of jumping at each update, because such jumps read as separate
pictures. The last five minutes are read once per refresh interval, so the view
ends that interval and one second before the clock: two seconds at the default
interval. The day is read when the chart opens, and again only when no sample of
the day ends where a recent sample ends, so a refresh of an active torrent does
not read the whole day.
The newest average, which arrives with the next read, then enters from beyond
the right edge rather than leaving an empty strip. The marker stands only on
averages inside the plot. A whole bucket beyond each edge is drawn and clipped,
so the ends of the curve keep their height as they move. The scale covers those
buckets too, so no part of the curve is cut off at the top. When the scale
changes, in any view, the curve and the marker's dots ease to their new height
in 300 ms while the scale label shows the new value at once. A scale that grows
more than four times changes at once, because the ease also stretches the
lines' strokes, which would fill the chart with colour. Each update extends the
slide by the refresh interval and two seconds, so the chart stops soon after
updates stop, as when the view is hidden. When the engine is gone, the live view
stands at the newest sample at once. A past view stays still, and with Windows animation effects off the live view moves once
per update, as before.
A WinUI Composition animation moves the chart on the compositor's thread, so
the motion stays even while the UI thread is busy; the chart needs no game
loop like the peer map's, because between samples nothing in it changes but
its position. The drawn parts lie on canvases, because a Grid cell clips a
path at its own bounds before the slide brings the rest of it into view.

A drag follows the hand while the UI thread is busy, which is the result the
peer map's game loop gives. WinUI reports the pointer position over an element
to the compositor from its own pointer source (`PointerSourceWrapper.cpp`), not
from the UI thread's input events. A Composition expression places the chart at
that position, held within the retained history. For this, the chart draws one
whole view beyond each edge during a drag and draws again after the drag moves
half a view. When the pointer leaves the plot, and for touch, which that source
does not track, the UI thread's pointer events move the chart instead.

A one-line legend per direction gives the current average and the peak, so the
chart keeps its height in a short inspector. The legend uses the averages that
the line draws, so the text never disagrees with the line. Pointing at
the chart, or moving through it with the arrow keys, shows that time's values in
the legend instead; this is the equivalent textual fact of any point.

One page owner allocates table and inspector space. The inspector can shrink
freely during a drag. On release below twice its header height, it becomes
compact through the same operation as its pin; reopening restores the height
from before the drag. Cancelling a drag restores that height without collapsing.
Keyboard and automation adjustments commit immediately. Window resizing alone
never collapses the inspector. Preserve selection and unfinished edits.
The splitter is keyboard-adjustable and reports its range. Its grip is dim at
rest and accent-coloured on hover or during a drag; High Contrast retains full
opacity so the grip stays visible. The shared Splitter uses a 32-by-4-DIP grip
inside a 16-DIP strip in either orientation: 12 DIPs of whitespace plus the
grip's thickness. Add uses that same strip without extra margins, so the
whitespace matches its 12-DIP gap between stacked sections.

## Pieces map

The Pieces map answers two questions: how far the download has come, and whether
it can finish. It states the answer in words, because a grid of colours alone
leaves the user to work out the conclusion. The minimum square size keeps the map readable; filled tiles and the rarity
rule below preserve its visual language. Change that design only with
[review evidence](../../../app/AGENTS.md#design-and-review) of a better choice in use.

- **States.** A piece is *verified* when the engine has checked it, and
  *downloading* while it is being received. A missing piece is *unavailable*
  when no connected peer has it. It is *rare* when the connected peers that have
  it number at most 15 % of those that have the torrent's best-available piece,
  rounded up and never less than one, because a fixed peer count means something
  different in a large swarm and a small one. Otherwise it is *common*. While no
  peer is connected, availability is unknown, so missing pieces are *missing*,
  never unavailable.
- **Status.** Above the map, at the reading start of the first line, a short
  answer gives the conclusion, led by an icon in its InfoBar severity colour so
  it reads at a glance: Waiting for metadata, Complete, Can finish, Can't tell
  yet, or Can't finish yet. The reason is help, not the answer, so it is in the
  answer's tooltip and automation help text: connected peers have every
  remaining piece, no peers are connected, or no connected peer has a number of
  pieces, with the files they belong to. The reason says remaining, never
  missing, because the legend's Missing state means only pieces whose
  availability is unknown. Naming the files lets the user skip them and let the
  rest finish. A list of files, here and in the detail line, names the first
  three and counts the rest, so a long list cannot push the map out of view or
  fill the screen; Files lists every file. For a torrent above the
  [file browser's window](../pipe-api.md#file-browser), the list gives only the
  number of files, because the names of 250,000 files would cost tens of
  megabytes in the window.
- **Legend.** On the same line as the status, at the opposite end, as a chart
  places its key beside its title, each state shows its swatch, its name, and
  its count in semibold, as the Speed legend shows its values. Sharing the line
  saves a row of squares in the short inspector. The counts are the legend, so
  the two cannot disagree. Entries keep their own width with even gaps between
  them, because equal-width entries leave uneven gaps after the short ones. The
  legend stays on one line: in a narrow pane each entry keeps its swatch and
  count and trims its name, whose full text is in its tooltip and accessible
  name.
- **Detail.** The second line describes one square: its piece number or range,
  how many connected peers have its missing pieces that are not downloading,
  the count of each state it holds, each after a small copy of its legend
  swatch so the eye matches it to the legend without reading, and the files it
  belongs to. The peer count is the count for one piece, and the lowest and
  highest for several, because a merged square's colour cannot show that
  spread; while no peer is connected, it is unknown. The count reads only as
  peers, such as "87 peers", so the line keeps room for the rest; its tooltip
  says they are the connected peers that have the missing pieces. The line shows the square
  last pointed at while the pointer is over the map, otherwise the selected
  square, otherwise, while the map shows squares, a hint to point at or select
  one. A gap between squares keeps the last square, so the text does not
  flicker while the pointer crosses the map. The details sit in the page rather
  than in a tooltip, because a tooltip covers the squares beside the pointer and
  users read square after square. The range is in semibold and the rest in
  secondary text. How many pieces are verified out of the total, as in "2,300
  of 24,208 pieces", the piece size, and how many pieces each square holds sit
  at the end of the line in secondary text; the total alone does not say how
  far the download has come, and the per-square number is next to the square
  it explains. The line keeps its height and trims
  the file list instead of wrapping, so the map never moves while the pointer
  crosses it.
- **Squares.** Squares are all the same size and sit in groups of eight, so the
  eye keeps its place; the last group across and down may be shorter. The map
  fills the space under the detail line, because empty space under a short map
  looks unfinished. When the torrent has fewer pieces than fit, the squares grow
  to the largest size at which every piece still has its own square. Squares
  never shrink below the readable size: when the torrent has more pieces than
  fit, each square covers a contiguous range of pieces that differs from the
  others by at most one piece. When a row is full, the width left over by the
  last whole square widens the gutters between groups, so the map ends at the
  same edge as the line above it instead of leaving unexplained space; when the
  rows fill the height, the height left over widens the gutters between row
  groups in the same way. The map is aligned to the top. In a right-to-left language the first piece is at the top right,
  as a progress bar starts at the right.
- **Squares that cover several pieces** show the state most of their pieces
  have; on a tie the worse state wins, in the order unavailable, rare, common,
  missing, downloading, verified. A square that holds more than one state gets a
  small dot in its top-right corner, so the user knows its colour does not
  describe every piece. A square that holds an unavailable piece but shows
  another state also gets a dot in its bottom-left corner in the unavailable
  colour, so a piece that can stop the download is never hidden by a healthier
  majority. Its corner carries the meaning without colour.
- **Drawing.** Squares are tiles with the Fluent control corner radius, filled
  with Fluent theme colours and drawn without outlines: verified is solid
  accent, as the torrent's progress bar in the table, a downloading square fills
  with accent as its data arrives, so progress moves while the user watches,
  common is a light accent tint, missing is neutral, rare is hatched in the
  strong control stroke grey, and unavailable is crossed in the critical colour.
  Rare and unavailable keep the neutral fill, so the map reads as one accent
  progress picture and only the piece that can stop the download carries a
  warning colour. The hatch and cross are drawn as smoothly as XAML shapes. The
  solid fill, the partial fill, the hatching,
  and the cross keep the states apart without colour; missing needs no mark of
  its own, because it appears only while common, rare, and unavailable cannot.
  In High Contrast, system colours replace the fills, so every square also gets
  an outline, as Fluent controls do there.
- **Pointer and keyboard.** The map is one focus stop with at most one selected
  square, which a click and the arrow keys, Home, and End set; the first arrow
  key selects the first square, and Up and Down stay put at the first and last
  rows, as a Fluent grid does. The selection stays on the same pieces when a
  resize regroups the squares, and when the person opens another section of the
  inspector and comes back. It is cleared with the map's data: when the
  inspector closes, another page opens, several torrents are selected, or a
  torrent with another number of pieces is chosen. The selected square keeps its
  accent outline, as Fluent marks selection, when the map loses focus, because
  the detail line can still describe it. Pointing at a square gives it a thinner
  outline without
  moving the selection, because a pointer passing over the map must not move the
  keyboard's place. A key press is the latest input, so it shows the selected
  square until the pointer moves again. The selected square's detail line is the
  map's UI Automation value, and Ctrl+C copies it; a failed copy is reported
  as a failed Copy magnet link is. Without a selection, the value is the
  status answer and its reason.
- **Drawing cost.** Draw the squares into one bitmap and redraw only when the
  data changes, because one element per square is too slow at thousands of
  pieces.
- **Data.** The [Pieces detail contract](../pipe-api.md#pieces-detail) owns the
  payload and its visible-view scope, so this view defines no second read path.
