# Files and recovery

Part of the [engine contract](../engine.md). Read its shared state, edit and
persistence rules before the sections here that the change affects.

## Shared files

Several torrents can use the same files, for example the same content seeded
from two trackers. People who seed on several trackers depend on it. libtorrent
refuses a second torrent with the same info hash; the engine adds no other
ownership check. A
torrent that finds existing files verifies them before using them and downloads
the pieces that do not match, which overwrites those files. The
[Add dialog](../ui/torrents.md#add) therefore names the torrents that already use files
where the new torrent will save, before the person confirms. That is the
incomplete-download folder while one is in use, and otherwise the chosen
destination.

Delete files and Move must not reach the files of a torrent outside the command.
When either runs, compare its full paths, without case as Windows compares names,
with the files of the torrents in the list that the command does not include, so
a command that includes every torrent using a file can delete or move it. Delete
files keeps a file that a torrent outside the command uses, and reports it. Move
refuses when its scope contains such a file, names those torrents, and offers to
move them together. A deletion, also the cleanup of a move, looks again just
before it starts, because a torrent can be added after it was prepared. There it
compares where the files really are, as far as a
[lookup](#where-a-folder-really-is) knows it, so a mapped letter or a link hides
no use. A move of several torrents places a shared file once for
every member that uses it. It refuses a group in which
different files would take one path, or one file two paths, because a member
would lose that file when another member's move takes it. libtorrent permits
[re-addition before work on an old handle has ended](https://www.libtorrent.org/reference-Session.html#remove-torrent()),
so a deletion or move that has not finished stays in this comparison after its
torrent leaves the list.

## Removal and moves

For delete-data, commit membership removal before deleting payload. If that
commit fails, do not delete files. Removal and deletion have separate outcomes:
a failed deletion is notified after the row is gone. The commit that removes
the torrents also saves their deletion as a task, and no earlier save holds
it, so a deletion that Exit or a crash cuts off is offered at the next start
as an [unfinished task](#unfinished-tasks), and a removal whose commit fails
leaves no deletion behind; recovery does not restore the removed torrent.

A deletion has one part for each drive or share that holds its files, and each
part waits only for its own root. The engine asks whether that root answers
before the part deletes and again after its Windows calls return. A part whose
root does not answer, or stops answering while it deletes, keeps its files in
the task: it reports no failure and counts no file as deleted, the location
notice counts the torrents whose folders lie on that root, and the part deletes
again once the root's probe opens the root. A part whose job hangs on its
drive or share never returns to say so, so until the part ends the engine also
probes its root, and the location notice counts its torrents once that probe
has not returned for two minutes. libtorrent also reports a failed deletion
without an error for a torrent that has no storage, such as a magnet without
metadata; that one ends without a notice, because there are no files to
delete.

After its files, a deletion deletes each folder of the torrent that is then
empty, because the torrent created that folder and it has no use without the
files. The save folder stays also when it is empty, because the person chose
it, and so does the save folder of any other torrent in the same deletion. A
junction or symbolic link to a folder stays too, with the folders above it,
because the person made it and Windows deletes a link whatever its target
holds. A folder that still holds a subtitle goes when the window
[deletes that subtitle](../subtitles/files.md#saving-and-following-the-movie).

Ordinary Remove also retains a transient file hold until libtorrent reports
that its disk work has stopped. It keeps payload and partfiles, and removes the
row as soon as membership commits. A later Delete of shared payload waits for
that hold in the existing deletion owner, without delaying the UI. If the release
alert is lost, the same recovery path waits for handle destruction.

Add records the .torrent file a torrent came from, so Removal can delete it
when the person asks. The file holds none of the torrent's data, so its deletion
does not wait for libtorrent to release the torrent, and uses the payload's
deletion mode. Like every deletion, it waits while an addition runs on its drive
or server and while file names under its folder are being read. That
commit saves it as a task, and it waits for a drive or share that does not
answer as the payload's deletion does. It removes no folder that it leaves
empty. A recorded file that has moved or gone counts as deleted, because the
person wanted it gone.

Permanent deletion and a move's cleanup share `Payload::Delete`. It runs one
worker per logical processor, as rmbrr and FastDelete do, each taking at most
256 files of one folder, so workers in different folders do not wait for each
other. Each file goes in one call with POSIX semantics, which also ignores the
read-only attribute; on FAT, where Windows uses the classic delete, a read-only
file is made writable first. Antivirus scanners and indexers hold files open
for a moment, so a refused delete is tried again for up to 200 ms, as rimraf
does. The Recycle Bin mode uses `IFileOperation`, because only Explorer can
recycle files. It tries every file, as the permanent deletion does: a file that
Windows cannot recycle, such as one that another program holds open, stays, and
the deletion reports one failure after the others went. Once Exit starts, its
progress sink refuses the next file, and Windows then cancels that file and
every file after it and leaves them where they were, so Exit stops a recycle
between files as it stops a permanent deletion.

A Recycle Bin deletion removes exactly what the person was told goes to the
Recycle Bin. Windows destroys a file that the Recycle Bin cannot take, after a
question that `FOF_NOCONFIRMATION` answers yes for the person, and reports
success. So the Recycle Bin mode sorts the files first, by `RecycleBin`'s
rule: a file goes to the Recycle Bin only when the volume that its folder
really is on, through any link, is local, has a Recycle Bin that is not turned
off, and the file is not larger than that bin. A network folder, a volume
without a Recycle Bin, such as a USB stick, a bin turned off by policy, and a
failed query count as no Recycle Bin.
[libtorrent and Windows dependencies](libtorrent.md#windows-file-calls) lists
the settings the rule reads. In the `Recycle` mode the other files stay on
disk, and the deletion fails with `unrecyclable_kept` after it recycled the
rest, because the person was told those files go to the Recycle Bin and
must learn that they stayed. In the `RecycleOrPermanent` mode,
which the window sends only after its dialog told the person how much is
deleted permanently, they take `Payload::Delete`, also after a recycle fails.
The command and its saved task carry the mode. A task saved by an earlier
version has the plain Recycle mode, so it keeps them. The sort reads each file
once, as the recycle read it before, and each folder's Recycle Bin once, so a
deletion does no more disk work than before. The .torrent files get the same
sort, always in the `Recycle` mode: the dialog counts only downloaded files as
deleted permanently, so a .torrent file that cannot be recycled stays.
`deletion_preview` answers the dialog from memory: each root's lookup worker
reads the Recycle Bin of the root with each lookup there, and the downloaded
files that the torrents download count by their sizes in the torrents'
metadata. A file downloaded and then skipped is deleted but not counted,
because counting it needs each torrent's pieces from libtorrent's thread; the
`Recycle` mode reports it if it stays. The deletion reads the Recycle Bin
again where it deletes, so a setting changed in the minute since the last
lookup, or a volume mounted in a folder without a drive letter, decides
there and not in the dialog.

A move takes only the torrent's own files: other files in its folder, such as
added subtitles, stay where they are, and only folders left empty are removed.
Move and Set download folder ask the engine to check the destination before
sending the operation or changing torrent state. The existing location lookup first
resolves its actual drive or server. That volume worker checks its reachability
and whether it accepts files once for the group, so
an unavailable destination is refused even when the source is unavailable too.
The check's refusal keeps the editor open beside the invalid path. Queued
work still checks its destination when it starts, because availability can
change after admission.
Before inspecting source files, a requested move checks each source share once
for the batch. An unavailable source fails its members together, while unrelated
members continue. Its recovery notification retains those torrent identities and
the chosen destination, so one answer covers the failed group.

Set download folder uses the move owner in download mode. It leaves every
original file untouched, replaces each native handle through the shared reload
owner without its old piece claims, and checks only the destination before
downloading missing data. Identity, history, intent and file choices remain.
Before replacing storage, it probes the destination once for the batch and
checks that it accepts files. An unavailable destination leaves each torrent's
current folder and piece claims intact and reports the attempted destination.
The saved task retains download mode, so continuing after a restart cannot
turn it into a physical move or delete the originals. If an interrupted move
already placed files, its marker keeps their location until the new folder
is saved. A refused or abandoned download leaves that recovery available.
When a prior placement is at stake and saving fails after the handle changes,
the engine restores the original handle parameters. The destination still refuses files claimed by torrents
outside the operation.
The engine moves the files itself, because libtorrent's
[`move_storage`](https://github.com/arvidn/libtorrent/blob/v2.1.2/include/libtorrent/torrent_handle.hpp)
reports no bytes, so the row could show no percentage. Afterwards
`move_storage` with the fork's `reset_save_path_with_partfile` makes libtorrent
take the new folder without checking the files there, and move its part file
for the pieces of skipped files. The engine cannot move the part file itself,
because libtorrent keeps the part file's folder in memory. Upstream's modes
either leave the part file behind (`reset_save_path_unchecked`) or check every
file they find at the destination (`dont_replace`), which after the engine's
move is every file. A move never replaces a file, so a file
that another program creates at the destination during the move fails that
torrent's move.

`Payload::Move` chooses the method for each file:

- On one volume, a rename (`MoveFileExW` without `MOVEFILE_COPY_ALLOWED`),
  which takes milliseconds whatever the file's size.
- Across volumes, `CopyFile2`. It keeps alternate data streams such as
  `Zone.Identifier`, uses SMB server-side copy and ODX by itself, and reports
  each chunk, which gives the percentage.
- A copy that runs alone proves its bytes every gibibyte: it flushes the
  file through the handle that `CopyFile2` passes to its progress callback
  and saves the offset in the torrent's marker, so a crash copies at most a
  gibibyte again. A flush took up to 15 ms on a local disk and 50 ms over SMB,
  for a gibibyte that copies in 2 to 9 seconds. `CopyFile2` deletes the file
  it cancels or stops, and its restartable mode does not resume a local copy,
  so Exit parks the copy instead: the callback flushes and proves the offset,
  then waits until the process ends, and the file keeps its bytes. A parallel
  copy is small, so Exit cancels it and the next move copies it again.
- Files of 32 MiB and more between local volumes skip the system cache
  (`COPY_FILE_NO_BUFFERING`), as AngelCOPY's engine does.
- Files under 32 MiB between two volumes without a seek penalty copy on 16
  workers, each taking at most 256 files of one folder, which AngelCOPY
  measured as fastest on NVMe. Every other copy runs alone, because parallel
  copies make a hard disk seek. A volume whose seek penalty is unknown counts as
  a hard disk.
- A sparse file stays sparse where `CopyFile2` supports it (Windows 11 22H2,
  build 22621) and the destination volume supports sparse files. Elsewhere it
  takes its full size, so before it copies, the move refuses a destination
  volume without the space its copies need. An unfinished download therefore
  cannot fill the destination.

The engine writes no moved file with a copy engine of its own. A move is not
verified afterwards, so a defect in such an engine would show only when a
Verify found bad pieces, and the torrent would download data the person
already had. Such an engine is clearly faster only in cases that are rare for
torrent payload, such as thousands of small files between two partitions of
one hard disk.

Each member of a move moves on its own, in this order: its files are placed,
libtorrent takes the new folder, the folder is saved with its marker cleared,
and then a deletion takes the sources that a copy left, with the folders that
leaves empty up to the old save folder. That deletion follows the rules of a
removal's deletion, so it waits for an old folder that does not answer, and the
rest of the group moves meanwhile. The member leaves Moving when its folder is
saved, so its transfers, or the verification it needs first, continue while
the rest of the group moves. Each complete copy is flushed to the disk before
it takes its final name, and the rename is written through, so the saved
folder never names a copy whose bytes a power loss could still lose. Sources
are deleted only after that save, so a
crash never leaves a saved folder whose files are partly gone. A source that a
later member of the group also uses stays until that member's sources go. A failed cleanup is
logged; it leaves only files that the destination also holds.

A move that Exit or a crash cuts off is an [unfinished task](#unfinished-tasks)
at the next start. Each saved destination records how far its move got. It is
staged until the preflight passes, and placing once that is saved, before any
file changes. A continued move decides each file from the disk, because the
engine does not know where it stopped: a file only at the destination was
renamed and counts as moved; a file only at the source moves now. A copy has
its file's name with `.!ttcopy` added until it is complete, so a file with that
name is an unfinished copy. A move that continues a placing move to the same
destination continues that copy; every other move deletes it. A file at the
destination's name beside a source that holds data stays as the interrupted
move's complete copy when its size and last write time match the source, which
`CopyFile2` keeps and the paused torrent does not change. Another existing file
is reused when its size matches the torrent's metadata, as below. Choosing a
checked destination through Move does the same. A FAT volume keeps a time to 2
seconds, in local time, so a copy there matches its source's time within 2
seconds, or one hour after a daylight saving change.

A continued copy ends byte for byte equal to its source, and copies only what
it lacks. It compares the 4 MiB before its saved proof with the source, and
when they match it copies from the proof on, because a crash can leave the
bytes before a flush on disk while later cached writes are lost. Without a
proof, or when those bytes differ, it compares the whole unfinished copy with
the source in 1 MiB blocks and copies only the blocks that differ, which is
cheaper than copying again where reading is faster than writing. It copies
with its own loop of reads and writes, proves its bytes every gibibyte as
`CopyFile2` does, makes the holes of a sparse source holes again, and then
gives the copy the source's size, alternate data streams, last write time and
attributes and flushes it before it takes its final name. Comparing counts as
progress, so a long comparison is not taken for a drive that stopped
responding, as [drive turns](#drive-turns) describe. A
source that is gone while its
unfinished copy exists fails the move, because the copy may hold the only
bytes and cannot be checked; the torrent keeps its marker.

Busy files and busy drives delay a continued move, and the torrent shows
Waiting to move while it waits. Another torrent that still acquires metadata
also delays it, and the torrent shows that reason with the other torrent's
name, as a move to the final folder does. Any other refusal shows on the
torrent and waits for the person.

A failed copy deletes the copies and folders it made and renames files back.
The member reports Files not moved, its new marker clears, and the rest of the
group still moves. If a rename back fails, the files are split between the two
folders, so the member keeps its marker and reports Move interrupted. The same
applies to a member that shares a file an earlier member placed, because on
one volume that file has left its old folder, and to a member with files
already at the destination, which stay there. A member that recovers an
interrupted move keeps its marker after any failure. A failed save, or a
libtorrent failure after the files are placed, also keeps the marker. A
waiting member that shares a file with a failed member fails with it and
reports the same problem, because moving it would take that file from the
failed member's folder. A waiting member that also shares an earlier placement
keeps its own marker and reports Move interrupted even when the current
member undid all its changes. When the source stops answering during a copy, the
waiting members in that folder fail too. The marker of each one that has no
file at the destination clears, because its files never moved, so it continues
when its drive is back.

The person's Resume, Pause, Retry and Verify clear a move problem that left no
marker, because the torrent's files are where they were and the person has
answered it. A move problem with a marker stays, because the files can be in
two folders. Other commands, such as a speed limit or the queue order, keep the
problem, because they do not answer it, and so does the engine's own work, such
as a seed limit's stop or the verification of finished downloads.

The move preflight checks both physical and final names at source and destination.
When the source is absent or an empty placeholder and the destination exists,
it counts that file as already moved when its size matches the torrent's
metadata. **Owner ruling:** an existing destination of the expected size is
verified against the torrent piece hashes, in order. The first failed piece
switches that torrent to merging for the rest of its pieces. From that piece
on, a source piece is read and verified, then its same buffer replaces the
destination only when valid. A source piece that fails leaves the destination
untouched and unknown until the final destination pass. Earlier verified
destination pieces stay untouched. Libtorrent's storage reader supplies source
pieces, including skipped-file bytes held in its part file; v1 pieces can span
files, and v2 verification uses the file's Merkle hashes. Source files are
deleted only after the reconciled writes are flushed and the new folder and
piece map are saved. Choosing the current save folder is a no-op.
A different size or a destination that is not a file fails only its torrent
and members sharing its files; both locations stay untouched and unrelated
members continue. Preflight failures are settled before any member places
files, so a successful member cannot take a failed member's shared source.
A destination that is the source file under another path, such as through a
link, stops the move with `same_location`, because moving the file onto itself
would delete the only copy as its source.
An empty unfinished placeholder is removed after preflight so it cannot mask a
completed destination file. Files already at the destination are not placed
again.

A moved torrent is verified at its new folder before transfer resumes only
when the move found files of it there without a source containing data, or when
the move recovers an interrupted move, whose files can be in two folders,
unless reconciliation has established the full piece map. Reconciliation hashes
the untouched destination pieces last. For pieces that lie only in files the
ordinary mover will place, it takes libtorrent's piece map, as every move
does for the files it places, so it does not read those files before they are
copied. That map leaves out the pieces of files that lost their data, which
count only where the destination proves them. It reloads the paused libtorrent handle
with that map, retaining the product torrent's identity, settings and history.
The new resume checkpoint is saved after older checkpoints and before the new
folder, so an old source map cannot survive deletion of its files. The reload
skips libtorrent's file verification once; that flag is not saved. Missing
pieces remain missing and resume downloading at the destination. So a person who moved
files or whose drive letter changed needs only to choose their folder, and
pieces that do not match are downloaded again over those files. The files a
move places itself hold the pieces the torrent already verified, so checking
them again would only make the person wait. That holds for a torrent with a
skipped file too, because the fork's move mode moves libtorrent's part file
without a check.

Moves that share no drive run at the same time, each with its own copy worker,
and [drive turns](#drive-turns) decide when each one starts. Renames of
finished files and restoring wait until no move uses their drive or server;
Exit does not wait, and
stops the move between files. A payload
operation's source and destination paths stay held until its disk work has a
known outcome. A rename that hangs on its drive or share shows the
[location notice](notifications.md) for the torrents it renames.

**Owner ruling:** Adding a torrent never waits for, and is never refused
because of, another torrent's file work. A person adding a torrent wants it in
the list now; a rename, move or deletion of other files is not their problem.
The addition does its disk work on its own worker. While another torrent's
files on the same drive or server are being renamed or removed, the new
torrent joins the list without choosing its file names and stays paused,
writing nothing, until that work ends and its names are chosen, as a magnet's
are once its metadata arrives. A move
that places a file where a new torrent writes the same name fails for that
member and keeps both files, which only happens when two torrents share a file
name in one folder.

Another torrent's file work delays a move only where it can reach the move's
files. A pending addition, a deletion, a rename, or names still being read
delay it when that torrent's save folder is the move's destination or a
member's save folder, lies inside one or contains one: a torrent's files lie
under its save folder, and the shared-files refusal reads the names of the
torrents in the members' folders. An outside torrent still acquiring metadata
delays it only when its save folder overlaps the destination, because its
unknown files could only be written there. The moving torrents' own busy files
and the shared-files refusal always apply. The rows of a move that waits for
such work name the torrent whose files it waits for. Other torrents and
settings remain usable.

**Owner ruling:** No command is refused because files are busy, and the person
never has to try again. Waiting for other file work is the engine's job, not a
problem for the person. Each command replies once its choice is saved:

- Pause, Resume, Force start, Reorder, speed limits, download order, trackers
  and Reannounce change no files and apply at once. A torrent whose own files
  are busy stays paused until they are free, then follows its choice.
- Verify, a change of the wanted files, and Remove that keeps the files wait
  for the torrent's own busy files and then apply. A removed torrent leaves the
  list at once, as a deleted one does.
- A Move that cannot start yet waits its turn, and its torrents show Waiting
  to move. Busy files, busy drives and another torrent's missing metadata only
  delay it. Missing metadata shows on the torrents and raises one notice per
  waiting torrent, even if a busy drive temporarily changes the wait reason.
  Any other refusal at its start shows on the torrents.
  A waiting move is saved as an [unfinished task](#unfinished-tasks). A later
  Move replaces a waiting one, also a move that waits for the answer about
  unfinished tasks, so a later Continue leaves it as it is; an asked check of
  the same torrent stays asked. If a give-back delays the new Move, the
  saved tasks keep both that Move and the unanswered check across restart.
  A waiting move
  keeps the move to the final folder from starting.
- The Add dialog does not wait for other torrents' file names. Until they are
  read, it compares only their final names, so a file renamed on disk can be
  missed for that moment.

**Owner ruling:** Delete files never waits for other work and never refuses
because files are busy. A person who deletes a torrent wants it gone, not a
problem to solve. A deletion runs beside a move, a rename or another deletion,
and does not wait for torrents without metadata, which have no files a
deletion could reach. A torrent still waiting for its turn in a move leaves
the move, and its files are deleted where they are. A torrent whose own files
libtorrent is moving or renaming leaves the list at once and is removed when
that disk work ends, because libtorrent cannot stop it halfway; one whose
check still reads its files is removed when those reads return. While an
addition runs on the same drive or server, deleted torrents also leave the
list at once and are removed when it ends: the addition is not in the list
yet, so nothing else shows which of its files a deletion would reach. Files that another torrent uses
are still kept. Such a torrent also leaves the saved list before Delete
replies, so it does not return after a restart; if the engine stops before
removing it, its files stay on disk.

Remove, like Delete files, takes a torrent out of the list, the saved list and
every command at once, even while its own files are busy. The engine gives it
to libtorrent for removal when its own move, rename, name preparation, file
name check or Zone.Identifier write ends. Delete files also waits until the
file names are read of the torrents whose files can lie in its folders,
because only then can it find the files other torrents use. Until the engine gives it to libtorrent, a preview or Add of
the same content is refused with `torrent_removing`, because libtorrent cannot
hold two copies of one torrent. After that the content can be added again, and
the Add dialog names a deletion that still holds files at the destination. A
waiting removal does not stop other torrents from preparing their names or
finishing their renames: the deletion compares every other torrent's names when
it starts, so a shared file is still kept.

Before moving or renaming shared files, pause every owner and wait for each
storage's disk-release callback on the worker that changes the files. A paused flag or an
untagged flush alert cannot establish that those owners have stopped using the
files. `ReleaseFiles` contains the pinned libtorrent native-interface access:
it posts onto the network thread and retains the torrent until its disk callback
completes, so the engine thread remains free while the worker waits.

For a group with partially overlapping file lists, check the whole destination
before moving anything. A member skips the files that an earlier member of the
group has already placed. A member that needs verification is verified before
its saved intent resumes.
Two distinct source files cannot map to one destination path.
A member removed during preflight can leave a destination conflict in that
check; the person retries the surviving group instead of the engine rechecking it.

Before a move starts, save its destination with the torrent and clear it when
that torrent's own move ends. Reserve its paths before that commit,
so an addition cannot enter while the write is pending. If no disk move began,
a failed destination preflight clears the newly staged markers through the
same writer. Choosing a location through Move also resolves an interrupted move;
a failed preflight retains its recovery marker. A Move to a folder other than
the interrupted move's destination gives back what that move placed, as
Abandon does, and then moves, so no file stays in a folder that no marker
records. When those files cannot be given back, the Move keeps waiting and the
row shows why. When the earlier folder does not answer, the give-back runs
again once the probe of its drive or share, about once a minute, opens that
root. When the give-back fails with an error, such as a file that another
program holds, it tries once more at once, and then the row shows the error
and Retry. Retry or another Move tries it again. Once the give-back starts,
the next start resumes it even if the replacement Move waits for an answer. Delete
files deletes only in the save folder, never at an interrupted destination,
because a held destination is not proof that existing files there belong to
the torrent.
Until its move continues or the person chooses a folder, that saved
destination keeps the torrent paused with a Move interrupted error, so it does
not download again into the old folder. While the answer about
[unfinished tasks](#unfinished-tasks) waits, the error is `move_unfinished`
instead, which points to that question. Moving it to the folder that holds the
files offers Use the files there, and verification establishes what is there.
The user's running or paused intent does not change.

Lost move alerts leave the operation pending with its paths held. Request a
flush to obtain another acknowledgement after the disk work, then resolve it
through the ordinary move outcome path. Alerts can arrive late, including during
a later move of the same torrent, so that path checks that libtorrent is no
longer moving storage and observes its actual save path. That observation runs
on the move's worker with the current member and paths still held;
a failed observation requests another acknowledgement and keeps those holds.
Files found at the requested location without a source still require
verification; reusing a correctly sized copy beside its source follows the
owner ruling above. A deletion whose release alert
was lost waits for its removed handle to expire, because libtorrent retains the
torrent until its disk work ends. Exit stops both, and their saved tasks
continue them; missing evidence never releases their files or implies success.

Addition recovery observes live handles and move locations in one
network-thread collection on the save worker, which touches no drive. It
resumes only the same addition in the same phase, so a delayed observation
cannot advance an addition already saved or abandoned. A move still in progress keeps its ordinary completion path.

A completed move requires verification after restart until a safe
destination checkpoint has committed. Restoring discards old piece claims and
seed mode when that verification is pending or the checkpoint names an older
path. Clear this requirement only after the saved destination checkpoint claims
no pieces that the current torrent has not proved. A check that still runs
saves only the pieces it proved, so its checkpoint clears the requirement and
the next start continues the check instead of starting it again. This
also covers Use the files there in the same folder: matching names and sizes do
not establish that the bytes match the torrent.

## Unfinished tasks

The engine saves its disk work as tasks in `settings.json`, in the order it
runs them, so that the next start finds the work that Exit, the end at 10
seconds or a crash left unfinished. Every saved file is written whole and then
renamed into place, so a cut leaves the old or the new file, never part of
one. The tasks are:

- A running move, and its members that wait, with the proof of its current
  copy in the torrent's marker. A marker that no task holds, such as one
  saved before a crash and before its task, is a running move too. A move
  that failed by itself and kept its marker is no task: it shows Files not moved
  until the person acts, because continuing it on its own would repeat the
  failure.
- The old files of a moved torrent whose new folder is saved but whose old
  files are not deleted yet.
- A check that runs or waits for its drive, and a move that waits for its
  turn, in the order of their turns. A move to the final folder that waits for
  its turn is one of these.
- A Verify that waits for the torrent's files.
- The give-back of a move whose torrent the person removed during the move,
  from the commit that removes the torrent until its files are back, or until
  the move saves the new folder. Nothing can continue the move of a torrent
  that has left the list, so its files go back to the old folder. It holds
  the torrent's own files at the move's destination, without the files that
  the move found there; the files that other torrents use there are left out
  when it runs, once their names are read.
- The files of removed torrents that a deletion has not deleted yet, and the
  .torrent files that the person deleted with them, from the commit that
  removes the torrents. While another torrent's names are not read, the saved
  deletion keeps every file under that torrent's folders.

A give-back or deletion is saved before it changes a file, and its task ends
in the save that records its end. The other tasks follow from each torrent's
state, and the engine saves them whenever they change, together with any other
change to `settings.json`. Exit adds no task: the tasks are already saved, and
Exit's first save records only that Exit, not a crash, cut them off. Renames
to final names, name choices and storage recovery are not tasks: they follow
from each torrent's state at every start, so one that Exit cuts off runs
again.

At start, the `unfinished_tasks` setting decides: `ask`, the default,
`continue` or `abandon`. With `ask`, the engine keeps the tasks and reports
how many torrents' moves, checks and deletions wait; the window asks once for
all of them. Until the answer, the work waits and holds no drive: a moved
torrent stays where it was and shows `move_unfinished`, a waiting move shows
Waiting to move, a check stays paused and shows Waiting to check, and a move to
the final folder does not start. Without a window, a notice says that the work
waits and opens the window when selected. With `continue`, work that the
engine continued at start without asking and that a crash cut off again is
asked for instead, because work that crashes the engine would otherwise run
again at every start. The save at Exit clears that record.

Giving files back is what either answer would do, so it continues at start
without asking: the give-back of a removed torrent's move, and the give-back
of a move that the person abandoned. A deletion of the removed torrent's files
runs once they are back. A give-back whose folder does not answer waits,
counted in the location notice of that drive or share, and runs again as soon
as the drive or share answers, also before the next start. A give-back that
fails with an error while its folders answer tries once more, then waits for
the person: a listed torrent's on its row, and a removed torrent's, which has
no row, with its error in the notice of the torrents that wait for Retry.
Retry in the window or in the engine's popup tries it again, and so does the
next start.

An abandoned move and its later removal retain one give-back operation.
Removal changes its owner, preserving an in-flight worker and retry state,
including while its prerequisite or final save runs. A successful return stays
active until its marker settlement ends, so removal cannot start the disk work
again in that interval. Path work is read from the moves, renames and returns
that own it; each completed operation releases its ownership before the
torrent's status or running intent is refreshed.

Continue runs the work in the saved order:

- A move waits for its turn again, keeps its complete copies and continues an
  unfinished copy byte for byte, as [moves](#removal-and-moves) describe. A
  moved torrent is verified at its new folder, because its files were in two
  folders.
- A check continues where it stopped, because reading a large torrent again
  takes hours. The resume file is the only record of its position: it lists
  the pieces up to the first one that the check has not read. A crash loses
  the part since the last checkpoint. A Verify that had not started, or that
  crashed before its first checkpoint, runs from the start, because the resume
  file then holds the older claims that a Verify must not trust. While the
  check waits, its row shows the position. Checks take their turns in their
  saved order. A torrent that has a conflict or that libtorrent refused takes
  no turn, because its check cannot run and would hold the drive from every
  other job; the check continues once the torrent can run.
- A deletion deletes the files that remain. The old files of a moved torrent
  are deleted the same way.

Abandon drops the work:

- A move gives back what it placed. Each unfinished copy and each complete
  copy beside its source is deleted, a file the move renamed is renamed back,
  folders it left empty go, and the marker clears, so the torrent stays where
  it was. It leaves the files that its preflight found at the destination,
  which are the person's own, and every file that another torrent uses there,
  such as one that an earlier member of the same move placed. A staged move
  changed no file, so the saved answer clears its marker. The give-back
  leaves the torrent's storage stop and name problem as they were, because
  the files return to the folder that the torrent already uses; only a move
  to a new folder ends them. The marker records the give-back from the saved
  answer on, and that the torrent's files are checked before its pieces are
  trusted again, so an end that cuts the give-back off after its renames still
  leads to the check. A give-back that Exit stops, or whose destination does
  not answer, continues as [unfinished tasks](#unfinished-tasks) describes. A
  give-back that fails with an error, or whose save fails, tries once more at
  once. If that fails, the torrent keeps its marker and shows Move interrupted
  with Retry. Retry and the next start both continue the give-back without
  asking. Once the files are back, a retry in the same session repeats only
  the marker save. While the give-back runs or waits for its drives, its root
  or its automatic retry, the torrent shows Moving. An answer whose save fails leaves
  the question asked, and nothing is given back.
- A move to the final folder that had not started clears the final folder, so
  it does not start again when the download finishes. The asked work holds
  the torrent until that change is saved.
- A check leaves its torrent paused with its check pending: the torrent
  checks its files once the person resumes it, and a check that had read part
  of them continues there. A check that had read nothing does not start before
  that, because its start forgets every piece, and a complete torrent would
  show no progress although the person only declined its check.
- A deletion leaves its remaining files on disk.
- A move cut after its new folder was saved, while its old files were deleted,
  is complete at its destination. Abandon leaves the old files there, and
  Continue deletes them.

## Drive turns

Lost pause acknowledgements reconcile check reads through the same native
storage-release fence as transient storage recovery. The recovery identity
holds off a newer check until that fence completes; a sampled paused flag
alone never releases a drive claim.

Disk jobs on different physical drives run at the same time, and jobs on one
drive take turns, so two jobs never slow each other down on one disk. A job is
a check of a torrent's files, a move, or the give-back of a listed torrent's
move. A
check uses the drive of its torrent's folder. A move uses the drive of its
destination and of each torrent it moves, and a give-back the drives of the
move's destination and of the save folder. Every kind follows one rule, and
none goes first.

- A drive does one job at a time, and nobody takes it from a running job. A
  job keeps its drives until it finishes, fails or stalls; a check also ends
  when the person stops its torrent or libtorrent stops it with a torrent
  error. A move keeps its drives until its last member's folder is saved. The
  deletion of each member's sources takes no drive turn, so the move does not
  wait for it.
- A job starts only when all its drives are free. A waiting job holds and
  reserves no drive, so no job waits for a job that cannot start yet, and two
  moves never each hold one drive and wait for the other's.
- A free drive goes to the first waiting job whose drives are all free. Waiting
  jobs go in turn order: forced torrents' checks first, then the others. A job
  takes its turn when it starts to wait, and a waiting check takes a new one
  when the person forces it, so a later force goes after an earlier one. A
  later job may use a drive that an earlier waiting job also needs, so a move
  that needs two drives can be overtaken by checks on one of them; it starts
  when both are free.
- Pause all stops every check, and their drives are free while it lasts. Each
  check keeps its place: after Pause all, a check that ran continues first, or
  waits in its place for a move that started on its drive meanwhile. A
  person's Pause and then Resume puts a check at the back.
- A running job whose progress does not change for 2 minutes gives up with
  `drive_stalled`. A stalled check pauses and releases its storage; once its
  reads return and its location answers, the engine reloads it from its resume
  data, and the check continues after the pieces it had checked under the
  current running intent. A check that stalls again before it reads further
  stops with Retry, as any storage failure does. Verify waits for that release
  before rechecking. A stalled move's copy is cancelled, and the move fails as
  after any failed copy, which gives back what it placed and shows Files not moved.
  A failed move waits for the person. A copy whose source or destination does
  not answer before it places the files fails too, because Windows then
  reports the files there as missing; one that stops answering after the
  placement started is interrupted, and its marker keeps what it placed. A stalled give-back fails as after any
  error. A move or give-back on a drive or share whose probe has not returned
  does not give up: that root does not answer, its location notice counts the
  job's torrents, and the job's Windows calls decide when they return. Only
  the copy of a move and the work of a give-back are timed, not the wait for
  libtorrent to release the files.

The once-a-second maintenance pass decides. It works out which drives are in
use from the jobs that run, on every pass, and never stores that as a loan a
job must give back, because a job ends in many ways and a forgotten return
would block its drive until the engine restarts. The only stored fact is each
job's turn number. libtorrent starts every check, and the pass holds a check
whose drive is busy by pausing its torrent, so such a check runs for up to one
second first and continues from its piece when it is released. A Move the
person asks for starts at once when its drives are free and otherwise waits
its turn. A move to the final folder waits its turn in the same way. A move
that continues after a restart waits for its drives too, and shows Waiting to
move meanwhile; one destination's group that cannot start does not hold back
another's.

A drive is freed only when its job has really stopped. A copy or a read stuck
inside a Windows call keeps its drive until Windows returns. While a move or
give-back waits for a drive or share that does not answer, it keeps only that
root's drives, because it touches no other drive until its call returns, so
checks and moves on its other drives run meanwhile. A check that
stops, by Pause, Pause all or the drive rule, keeps its drive until libtorrent
reports that it has no read left (`torrent_paused_alert`, or a status that no
longer checks).

libtorrent hashes the checks of each drive letter or server on threads of
their own, so a check on a slow drive does not slow a check on another. The
engine gives libtorrent that root for each torrent, from where its folder
really is (see [Where a folder really is](#where-a-folder-really-is)), and its
drive workers, file-work gates and stalled checks key the folder the same way.
A check also uses that letter or server as one of its drives, so two checks
whose folders lie on different disks under one letter take turns, as they
share its threads. Moves do not use it. While a stalled check's
reads remain, the other checks on its letter or server cannot progress, so
only that check gives up with `drive_stalled`, and every other check there
shows Waiting to check for the stalled check's drive. Their queued reads touch
no drive, so they claim none, and moves on their drives go on.

`Drives::Of` names the drives of where a folder really is, so `C:\temp`, a
link to `V:\temp`, has V:'s drives:

- A local volume: the disks its extents lie on, and for a virtual disk such as
  a VHDX also the disks of the volume that holds its file, because its work
  reaches that disk.
- A network folder: its server, because the engine cannot see the server's
  disks.
- A folder that cannot be identified: a drive of its own, so its jobs run
  beside the others.

A folder that does not exist uses its nearest existing parent. The lookup waits
until the engine knows where the folder really is, then runs on the worker of
that letter or server, because it can stall on a network share. Its answer is
kept until the engine exits or the folder's real path changes. Storage recovery that finds a
folder answering again drops that folder's answer, because a lookup made while
it did not answer names no drive. A job whose drives are not known yet waits. A
storage pool or a hardware RAID reports one disk, so its jobs take turns.

## Where a folder really is

**Owner ruling (2026-10-28):** storage is classified by its actual
destination, not by the drive letter in the configured path. A save folder
`C:\Media` that is a link to `\\nas\media` belongs to the server `nas`, so when
the NAS hangs, only its torrents wait, and the location notice names
`\\nas\media`.

Every drive, server and root in this reference is where the folder really
is: for transfers, checks, renames, moves, deletions and the location
notices. The engine finds that place without opening the link, because
opening a link opens its target, and that open hangs on the target that this
rule keeps apart:

- A symbolic link, junction or volume mounted in a folder leads to its
  target, and a `subst` or mapped drive letter leads to its folder or share.
- A network path is where the folder is, because the engine cannot see
  behind a server.
- A link that cannot be read, a missing folder, or a volume mounted without a
  drive letter is where the folder is. A link to a drive letter that is gone,
  such as a removed USB drive or `subst` letter, therefore belongs to that
  letter, and the location notice names that drive.

The engine looks up each folder that a torrent, an addition, a move or file
work uses, and the default download folders. A lookup reads one drive at a
time, so a drive that hangs holds only the lookups that need it. The engine
looks each folder up again once a minute, so a link that now points elsewhere
moves its work.

`Locations` (`engine/inc/Engine/Locations.h`) owns the answers: where each
folder really is, its drives and Recycle Bin, the workers of its root, and
whether that root answers its probe. All engine code that keys a folder by its
root asks it, so two parts of the engine never place one folder on different
roots. It knows no torrents: the maintenance pass gives it the folders to look
up and the roots to probe, and only the engine's own thread calls it.

At startup, each torrent waits to be added to libtorrent until its folder's
lookup answers, and is then added on the root where its folder really is, so
a share that hangs holds only its own torrents. The window opens at once and
lists every torrent; a waiting torrent's row shows what it shows just after
libtorrent adds it, such as Checking. A new torrent waits in the same way
before its files are prepared or its preview moves to its folder, and Exit
adds one that still waits on the root its path names. Drive turns wait for
the lookup too, as they wait for their drive lookup. A torrent that waits for
its add waits for nothing from the person: Verify and Move wait and run once
it is added, a reannounce happens with the add, its file list comes from its
saved metadata, and only its detail and edits reply `starting`. When a
lookup finds a torrent's folder on another drive, the torrent moves there
once its old drive answers, because its work on the old drive must end
first; until then it counts in the old drive's location notice.

## Records and the follow

**The engine continues what the person did to a torrent's files in another
program.** A payload that the person moved is used where it is now; files that
are gone wait for the person, as [lost files](../engine.md#lost-files) says.

| The person | Result |
| --- | --- |
| Moved the payload on its drive, or moved or renamed a folder above it | The torrent follows, with no check, no notice and no click. |
| Put deleted files back, for example from the Recycle Bin | The torrent uses them again, with no check. |
| Moved the payload to another fixed drive that gozler indexes | The torrent follows with no check. One notice names the torrent and the folder. |
| Deleted files, or moved them where the engine cannot find them | Asked: Redownload or Skip. The other files keep running. |
| Renamed a file, or the torrent's own top folder, or moved only some files | Asked. A torrent has one folder, and the engine uses a file under the name the torrent gives it. |

**The record.** For each finished file of a torrent, the engine keeps the
file's identity on its volume and its last write time, in the torrent's
records file beside its resume data. The facts document is written whole at
every commit and sent to the window, so 50,000 records stay out of it. A
volume without stable file IDs, such as FAT, exFAT or some network shares,
gives a record without an ID. The records pass takes a record, on the drive's
worker, for each file that is complete, has its final name and has none:
after a file finishes, after a check or a move, and at each start of a torrent
that has no records. At most eight passes run at once on a drive, so passes
that hang on one share hold up no other drive. One save writes at most eight
records files, those saved longest ago first, so every torrent's file gets its
turn. Both limits exist because every torrent can need both after a start: a
pass is long, and what the person asks for on the drive would wait behind all of
them, and a full queue would refuse the saves. The file is written at most every
30 seconds per torrent and at Exit, after the resume files; a lost write costs a
check later, not data. A record stays
while its file is in the question, because it is then the only description of the file
that left, and while the file's pieces stop counting only because a file that
shares them is gone. It goes when a check fails a piece of the file and every
file that the piece covers is on disk, when the person answers Redownload or
Skip for the file, when the engine moves the file, and when the torrent's
folder changes and the file is not proven at the new folder.

**A file is proven** when it has its record's file ID, the size that the
torrent gives it and its record's last write time. The ID alone is not
enough, because a program that changes a file in place keeps its ID. Name and
size prove nothing: another program's download of the same torrent has the
same names and sizes. A piece counts without a check when every file that it
covers is proven. **Owner ruling:** a payload that plainly moved to another
drive is proven by size and time, because Windows gives every copied file a
new ID: every file that held data is gone from its old folder, and exactly one
other folder holds all of them under their names, with their records' sizes
and times. When two folders hold such a set, nothing shows which one the
person moved, and the person is asked. Any other copy is checked by its
hashes, as the ruling on a move's existing destination asks.

**Set download folder compares before it checks.** When every file that holds
data is proven at the chosen folder, the torrent continues there with the
pieces those files prove, nothing is read, and it is not marked for
verification. Otherwise libtorrent checks every file at the chosen folder. It
is the person's answer to the question: the files that the chosen folder does
not prove download there.

**The search.** After files join the question, at each start of a torrent
that has a question, after the person answers and when the window asks for a
look, the engine searches for the question's files on the torrent's drive
worker. Files back in their place and proven leave the question; the reload
gives back the pieces that they and the neighbours they share pieces with
prove. When every file that held data has left its place and has a record,
Windows opens each file by its ID on the volume of the old folder: a file
under `$Recycle.Bin` counts as deleted, and when one other folder holds every
file at the path the torrent gives it, the torrent follows through Set
download folder, which the engine asks for itself. The follow takes its turn
for its drives as any move does. A follow that is refused or fails leaves the
question for the person, with no move error and no notice, because the person
did not ask for the move. The search then does not follow to that folder again
while the engine runs, so the person's answer applies.

**On another drive, gozler finds the folder.** When the IDs find no folder and
the person has not answered, the engine asks an installed gozler, under the
rules of [running gozler.exe](../library/disk.md#running-gozlerexe):
it finds the program beside the service's program, runs it directly on a
worker of its own, so a gozler that does not answer holds up no drive's work
and no save, ends a call after 30 seconds and at Exit, and tries exit code 7
again 5 seconds later, three times at most. One call asks for at most five of
the files, the largest first, each by its whole name and size, outside the
Recycle Bin. Each result, less the file's path inside the torrent, names a
folder; each folder is checked on its own drive's worker for every file with
its record's size and time, and the torrent follows exactly one folder that
passes. The search ends with gozler's answer, at once when the service is
stopped or missing, and after the deadline or the third try. When many torrents
search at once, as after the person moved a whole library, the searches that
gozler has no room for wait for it, because a refused search would report files
that exist as missing. While gozler
still builds or scans again the index of a volume, as after Windows starts, a
search that followed nothing asks again a minute later. A result that arrives
after the question or the torrent's folder changed is discarded, and the
search runs again. The engine
runs gozler itself, because it works while the window is closed, which is the
usual state while torrents seed; it never installs or starts gozler.

## Unfinished files

An accepted torrent whose name preparation fails retains the typed filesystem
cause and uses storage recovery. Preparation fails when the folder's drive or
share does not answer before or after it reads the files, because Windows then
reports every file as missing and each would get the unfinished suffix.
A listed torrent's preparation runs on its drive's worker once that worker has
room, and an addition's on a worker of its own for that drive, so an absent
share holds only the jobs of that share and an addition never waits behind
another torrent's work.
An addition chooses its names once, before libtorrent adds it, because
choosing them after would wait for its file check, which runs behind the other
torrents' disk work on that drive. A magnet chooses its names when its
metadata arrives, on the same addition worker. None of its files holds data
then, so its names need no look, no release of its files and no check after
its renames. Deletions, moves and give-backs run on
workers of their own, so no preparation waits behind them. An addition
whose folder does not answer joins the list with its names unprepared and
waits in the same way, and so does an addition whose names, new folder or
renames are still being prepared when Exit starts; an
addition whose names fail for any other cause fails with that cause. A
successful location probe admits immediate name preparation instead of waiting
for its generic retry deadline. The name
problem ends when its actual preparation/mapping succeeds, so the row explains
the hold while the share is absent.

New torrents use the `.!tt` suffix for incomplete files by default, such as
`movie.mkv.!tt`, so other programs can distinguish unfinished downloads.
Transfers settings can turn it off for new torrents. Each torrent retains its
choice, so changing the default does not rename an existing library.

- When the suffix is enabled, each file that does not exist at the destination
  gets its suffixed name through `add_torrent_params::renamed_files`. A file
  that already exists there keeps its name, so verification finds it instead of
  downloading it again.
- When a file completes, Windows gives it its real name in the same folder,
  without replacing an existing file, then `rename_file` updates libtorrent's
  mapping. Finishing is always a rename and never a copy. If another program
  has the file open, Windows refuses the rename; the file keeps its suffix and
  the engine tries again later, without reporting a download error. A rename
  that fails because the drive or share does not answer uses storage recovery,
  so it runs again as soon as the location answers. A rename error that
  waiting cannot fix, such as a file of the final name that already exists,
  shows the error and Retry. The rename runs on its drive's worker, so a share
  that stops answering holds no worker that other drives use. One rename runs
  at a time on each drive, or on each server for network shares, because a
  server that hangs usually hangs all its shares. A rename or a deletion's part
  there holds the renames and name choices on that drive or server, and a move
  holds the renames on each drive or server it uses, so torrents on other
  drives never wait for a share that stopped answering. A rename waits only
  for the names of the torrents whose files can lie in its folder. A folder is
  on the drive or server where it really is.
- Before that rename, the engine pauses the torrent and waits for libtorrent
  to write the data it still holds in memory, without holding any files busy.
  Releasing the files for the rename waits for that write, which takes
  minutes on a slow network drive, and every other torrent's file work would
  otherwise wait with it. The torrent's other finished files take their names
  one after another in the same pause, because each pause disconnects its peers.
- libtorrent saves the current names in the resume data, so they survive a
  restart.
- A rename of name preparation moves data that libtorrent counted under the
  old name, so the torrent's files are checked again. The engine saves that
  check with the torrent's facts before it renames, as a move does, so a
  restart before the check ends checks the files at the next start.
- After a lost rename result, release that storage on its drive's worker and
  read its current name mapping. Advance only when that observation proves the
  target name; otherwise retry the mapping change. A failed observation keeps
  the owners paused and retries later, because the physical rename may already
  have succeeded.
- The shared-files comparison uses the torrent's original name and its actual
  disk name, so a file is the same file before and after it finishes. It does
  not strip suffixes from unrelated names that happen to end in `.!tt`.
- Open on a file that is still downloading starts the program registered for
  its real extension, through `ShellExecuteEx` with `SEE_MASK_CLASSNAME`, so
  watching a video during a sequential download still works in players that
  read the content.

An optional incomplete-download folder applies to new torrents. Each torrent
retains its chosen final folder separately from its current save path. After
its wanted files finish and their names settle, the owner of moves
takes them to that final folder before notifying completion. Collisions and
interrupted moves use the same refusal and recovery as a manual move. A refused
move shows its reason on the torrent. A failed move that left the files
complete where they were runs once more when the final folder is usable again,
under the [storage recovery](../engine.md) rule, and then waits for Retry.
While another torrent whose save folder overlaps the final folder still
acquires metadata, the torrent shows that reason
with the other torrent's name, and the move starts once the metadata arrives,
so one magnet that never gets metadata cannot hold every finished torrent back
without a sign. A successful manual move supersedes the final folder.
