# Engine contract

Behavior of the native engine in the [architecture](architecture.md).
This document owns torrent operations, persistence, activation, and lifetime.
[Pipe API](pipe-api.md) owns their transport representation.

Dependency selection follows [the architecture](architecture.md#dependencies-and-cost).
[libtorrent and Windows dependencies](engine/libtorrent.md) lists each library
and platform behavior the engine relies on, and the pinned commit it was checked
against. At every pin change, recheck every entry there, because a changed
library behavior breaks the engine without a compile error. Links to a libtorrent
release in these references show where a behavior was first read; that list
states whether it still holds.

## Read for the change

Read the shared state, edit and persistence rules here for engine changes. Then
read the sections for the affected behavior, so an unrelated feature does not
hide the safety and recovery rules the change needs.

| Change | Reference |
| --- | --- |
| Adding a torrent, metadata preview or duplicate identity | [Addition and identity](engine/addition.md) |
| Shared files, Remove, deletion, Move, unfinished work, drive turns, where a folder really is or incomplete filenames | [Files and recovery](engine/files.md) |
| Startup, activation, tray, Windows registration, Close, Exit or crash reporting | [Lifetime](engine/lifetime.md) |
| Network route, speed limits, schedule, connection measurement or libtorrent tuning | [Settings](engine/settings.md) |
| Notifications or idle-sleep prevention | [Notifications and sleep](engine/notifications.md) |
| libtorrent pin, fork, or a new libtorrent or Windows file API call | [libtorrent and Windows dependencies](engine/libtorrent.md) |

These references are parts of this contract, with the same authority.

## State and work

libtorrent executes transfers and supplies metadata. The engine's main Win32
message-loop thread owns application state and serializes changes from alerts
and commands. Use libtorrent's queueing and transfer limits; the engine owns the
user's policy, not another transfer scheduler. The tray, pipe, and window cannot
implement their own queue policy or reconstruct state from command
acknowledgements.

Native desktop actions call named Engine operations with typed outcomes, so
tray behavior does not depend on protocol JSON. The protocol dispatcher adapts
the same operation outcomes to replies. Settings validation and persistence
remain in the single settings owner for both callers. A settings change
reapplies only the policy groups it affects (connection, session, per-torrent,
history and limits), compared with the previous settings, so a display
preference reapplies no policy; confirmation still follows the storage commit.

Queue moves operate on libtorrent's download queue. Completed seeds have no
download queue position and are refused as move targets; a placement before a
seed means append to the download queue. Restore applies saved positions only
to torrents currently in that queue, so seeds cannot create gaps in its order.
Background eligibility changes apply the saved order once after the alert batch,
so restoring many torrents does not replay the whole queue for each torrent.
Explicit queue commands apply their accepted order immediately. They rearrange
the queued downloads in their saved slots, keeping a restoring torrent's slot
until its first status distinguishes it from a seed. A reported seed keeps no
slot across an explicit queue command.

Detail answers mark their torrent's collection as changed while the alert batch
is handled, and the engine publishes each changed collection once after that
batch, building each latest document once. Publication waits for neither the
periodic tick nor a debounce timer. Each torrent has one collection, shared by
its readers, and at most eight collect at once, because libtorrent's alert
queue drops answers beyond its limit when hundreds of torrents are queried
together; [the pipe contract](pipe-api.md#snapshots-and-detail) describes
subscriptions and reads. A torrent's peer list is written as JSON text,
without a JSON object per peer.

The collections follow these rules, so that a reader never waits for an answer
that cannot arrive and no reader shows a fact older than an edit:

- A collection asks only for the detail kinds its readers request, and the
  engine releases it when it has no reader and no queued refresh. The engine
  keeps no peers, files or pieces that nobody shows.
- Eight collections at once is a provisional bound, to be tuned from evidence.
  It is not a setting and not a claim of optimal concurrency. One slow
  collection stops no other admitted collection, and a retained subscription
  holds no capacity.
- An answer applies only when its query's generation is still the torrent's. An
  edit that invalidates a torrent raises the generation, clears its collected
  facts and its changed mark, and asks again, so no fact from before the edit
  becomes current, and a duplicate final answer publishes nothing.
- Removing a torrent settles that torrent's readers with a failure and the
  other torrents continue.
- After dropped alerts, the queries of the dropped kinds are given up. A
  complete read still waiting for one fails with recovery required and a display
  read asks again, so no wait depends on an alert that was lost.

Pause all pauses the libtorrent session, which keeps each torrent's own running
or paused state, so Resume all does not start torrents the person paused one by
one. The session pause is saved and survives a restart. While all are paused, a
torrent's own Resume takes effect at Resume all, and the window and the tray say
All paused, so the person sees why nothing moves.

A torrent that the person paused, or that a seeding limit ended, has the status
`paused` before its [completion](../../CONTEXT.md) and `stopped` after it, so
the person tells a download that still waits from a finished torrent that does
nothing. While libtorrent still checks the resume file, it reports no torrent
finished, so the saved pieces decide meanwhile; otherwise every stopped torrent
would show Paused for a moment at each start. A finished torrent that runs has
the status `seeding`, also when the person skipped some of its files: it
uploads the files it has, so another status would look as if Resume did
nothing. A torrent whose files all match the skip patterns also has the status
`stopped`, because it has nothing to download and no queue limit holds it. It
starts when the person chooses a file.

Callbacks and worker completions wake the owner through an engine-owned window.
Create that window before producers start and retain it until they have stopped.
Use window messages rather than [`PostThreadMessage`](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-postthreadmessagew),
whose messages can be lost in native modal loops. Bound each dispatch batch, and
finish a state transition before opening a menu or dialog that pumps messages.
Headless execution uses the same owner without showing tray or splash surfaces.
A worker completion, an alert, a queued change of the saved document, or one
torrent's turn in the second's maintenance that throws is written to diagnostics
and ends only its own step; the rest of the batch still runs, because one failed
item never hides the others. A change that throws leaves the later saves
running, because otherwise nothing the person does would be saved until the
engine restarts. A loop that waits for the person's answer to a popup posts the
`WM_QUIT` it takes again, so the thread's own loop ends too.

Keep blocking storage and serialization off the tray message loop and libtorrent
alert callbacks. Use libtorrent's existing asynchronous operations and
[resume-data alerts](https://www.libtorrent.org/tutorial.html); an application
scheduler or event framework is not needed merely to receive them.

Peer limits constrain connected peers; upload slots constrain concurrent
unchoked peers. Expose each setting according to its libtorrent meaning.

Enable the alert categories needed by accepted work and drain alerts even when
WinUI is closed. The pinned [alert queue](https://github.com/arvidn/libtorrent/blob/v2.1.2/include/libtorrent/aux_/alert_manager.hpp)
can drop even critical completion alerts. Bound batches of outstanding work and
handle `alerts_dropped_alert` by reconciling affected operations: regenerate
missing checkpoints and query effective state.
If completion cannot be established, report recovery required; do not infer
success or wait forever for a lost alert. Increasing the queue limit alone does
not solve this. Copy or move borrowed alert data needed after the next
[`pop_alerts`](https://github.com/arvidn/libtorrent/blob/v2.1.2/include/libtorrent/session_handle.hpp);
the notification callback only wakes the state owner.

An operation can be accepted, still running, completed, or failed. Cancellation
of a caller's wait does not undo accepted work. The confirmed list the window reads
again is a command's outcome, so the engine keeps no store of past outcomes. A
move shows its progress and failure on its torrent. A file deletion continues
after its torrent leaves the list, so its failure is
[notified](engine/notifications.md#notifications-and-sleep) and logged. Never discard an operation's
hold on files while it can still affect them. After an engine crash, unfinished
work is unknown until recovered, never inferred as success.

Routine status uses libtorrent state-update alerts without piece bitfields.
A status query that follows a command passes only `query_name`, as the routine
query does. The alert handler treats `query_save_path` as the mark of an
explicit detail answer, so a status query that passed it would bypass the
routine summary update.
Retain the latest status per accepted torrent and classify it once for summary
rows, tray counts and power policy. This avoids synchronous per-torrent queries
on every tray or window refresh. A new or restored torrent starts with the facts
in its add parameters, then joins the routine grouped status updates. Startup
does not post one status query per torrent, because the restore loop cannot
drain their replies until it finishes. Installations and the routine timer request
one grouped update at the end of the current engine turn, so a new torrent's
queue eligibility does not wait for the next timer interval. A new addition is
added with no file wanted, so libtorrent queues it only once its chosen files
apply. Until the first grouped update after that, it counts as queued at its
accepted place, so the list shows it where it will stay instead of moving it
twice. Only a grouped request sent after the choices apply settles the
addition, even if its answer is empty. An inspector or seed query cannot
settle it. If libtorrent drops a status update, the engine reads the queue
position directly for additions awaiting that answer, because the next
update can omit unchanged positions. The engine reapplies the accepted
order so libtorrent's queue matches the list.

Completed means that received payload is ready on disk. After libtorrent reports
the download finished, keep its completion pending until `cache_flushed_alert`;
the row and completion toast share that acknowledgement. Rechecks do not create
download toasts. Payload counts contribute to completion only during a download
cycle: late duplicate blocks received while finished do not start another one.
The completion phase keeps the active download cycle independently of the last
ordered file-event origin, which becomes unknown only when state-change alerts
were dropped. Unrelated alert loss preserves that evidence. The drop notice is
appended to its alert batch, so completions in a batch with lost state changes
are also excluded from download marking; sampled status cannot identify their
original cause.
File completion while downloading also records receipt, so a counter reset on
resume cannot hide a file that finishes between samples.
The downloading-to-finished transition requests a fresh asynchronous status
sample before closing that cycle, including a download that completes between
summary samples. Rechecks invalidate older observations when dispatched and
when checking ends, so a sample taken before the check cannot settle it.
Dropped-alert recovery queries effective finished state and
requests a fresh flush acknowledgement rather than inferring disk readiness.
Completion demand shares the inspector's status query records and posts only
while fewer than 64 are outstanding, so recovery cannot flood the alert queue.
Replacing a native handle invalidates its ordered completion provenance and
requests a fresh observation through that same owner. Native initialization
can finish while the replacement is paused and before its alerts are mapped;
the current handle's observation closes that gap.

Completed-file discovery runs on each drive's worker in batches of at most 64
torrents, with one network-thread collection visit per batch. The observation pairs metadata
and actual names with verified-piece file progress; display progress can include
unverified blocks and cannot establish that a physical file is complete. The
owner accepts only the same handle and generation, so removal, rechecking or a
newer name change cannot be overwritten by an older observation. Before removing
the incomplete suffix, the rename worker releases every shared owner's files and
checks their actual paths and verified progress again.
Lost preparation acknowledgements keep the torrent's files held until a
disk-release fence and a fresh name observation establish their locations.
Discovery needed by an accepted deletion continues after its row is removed
and during shutdown, so closing the window or exiting cannot strand that work.

Each torrent has one checkpoint write in flight. If newer resume data arrives
during it, retain the newest result and write it next. Generating resume data
clears libtorrent's dirty flags, so requesting it again cannot replace retaining
that result. The torrent stays checkpointing until these writes have settled.
A checkpoint clears the saved check of a move or a rename only after that
check has started: while it waits for its turn or a reload, libtorrent still
counts every piece, which proves nothing. Once the check runs, the resume file
lists only the pieces it proved and ends where it continues, so the file
carries the rest of the check.
When a checkpoint can clear post-move verification, it also owns the worker
observation and the marker commit. A queued successor takes over before that
decision. If one arrives during a successful marker commit, keep the proved
checkpoint on disk and request fresh resume data instead of writing that
pre-proof snapshot. This request bypasses dirty flags, which the discarded
snapshot already cleared. A failed marker commit retains the successor as usual.

The engine records each torrent's payload download and upload rate, and the
session totals, once a second, also while WinUI is closed, so the Speed view
shows the selected torrent's activity while the window was closed. Keep the last
five minutes at a selected 1, 5, or 10 second
average and the last 24 hours at a selected 10, 30, 60, or 300 second average.
Defaults remain one second and one minute. Retain at most 300 recent and 8640
day samples, including the partial bucket, so changing granularity cannot grow
history without bound. Interval changes keep completed samples and finish the
old partial bucket at its last observed timestamp; gaps never gain invented
samples. Consecutive zero samples join into one sample, so a stopped or idle
torrent keeps a few samples instead of thousands. A joined recent sample stays
within one day sample and a joined day sample within one clock hour, so each day
sample still ends where a recent sample ends, and the oldest sample reaches at
most that far before its range. Each torrent owns its bounded history, which is
removed with the torrent; the same implementation records session totals for
diagnostics.
When the system clock steps back, the samples move back with it, so a corrected
clock does not erase the day.
History is not saved: the time while the engine was stopped is
unknown in any case, so after a restart the chart starts empty.

Session and lifetime transfer totals count downloaded and uploaded payload from
libtorrent's cumulative session counters, including removed torrents. They exclude
protocol overhead, local verification and the separate connection-capacity test.
Lifetime totals add the current session to the totals loaded at startup. The
existing document and commit queue save them with settings changes and at the
30-second checkpoint cadence; an abrupt termination can lose the tail since the
last successful checkpoint. Clean shutdown samples after transfers have paused
and waits for the final commit, not for the sample. When that sample is dropped
or arrives too late, the totals keep the last one before it. A failed save uses
the existing shutdown failure path. Accounting starts when this version first
runs; older sessions cannot be reconstructed from the remaining torrents.

The engine compares each name that Windows compares, such as a path, a file,
volume or program name, or a registry class, as Windows compares names:
ordinally and without case, by the file system's case table, as
`CompareStringOrdinal` does. In each comparison and key the engine makes this
way, two spellings that Windows takes for one file or key are one: a folder
written in another case is never a second folder, also when its name has
letters outside A to Z. The key of a storage root is libtorrent's own
(`storage_root_key`), which folds case only from A to Z, so a root whose name
has other letters in another case can have two keys.

## Committed edits

Each edit command carries only the user's intended changes, not a replacement
of an old snapshot. Apply commands in the state owner's accepted order; the
latest explicit choice for an edited field wins. Preserve fields the user did
not edit. An already-satisfied choice needs no further state change, and transfer
telemetry does not invalidate an editor.

Check durable torrent identity and whether the requested operation is legal
when it executes. A removed target or a path held by an unfinished move is still
a reason to refuse. With one active window, there is no general draft-revision or
conflict-resolution protocol. The [UI](ui.md#committing-edits)
decides when an edit is committed; confirmation and persistence still follow
this contract even when the interaction applies a choice immediately.

Some edits apply asynchronously. In particular, [file priorities](https://github.com/arvidn/libtorrent/blob/v2.1.2/include/libtorrent/torrent_handle.hpp)
can remain unchanged until disk work completes, or be only partly applied on
failure. Keep accepted choices, effective state, and saved state distinct while
that work is pending. Apply dependent edits in accepted order without rebuilding
them from stale effective values. An earlier resume checkpoint cannot establish
that newer choices were applied and saved. On partial failure report the actual
state and operation failure; do not promise rollback.

Priority edits and first/last-piece adjustments share the inspector's asynchronous
priority query. An edit succeeds only when the returned effective priorities match
the accepted choice, or when a newer choice replaces it, because its choice was
saved. A disk-priority acknowledgement invalidates older samples,
so an answer sampled before that work cannot settle the edit. No confirmation
blocks the engine thread; maintenance only retries a still-pending observation.

Tracker merging uses the configured URLs and tiers: the add/resume list until
an explicit replacement is saved, including an empty replacement. Libtorrent
owns live tracker responses and endpoint statistics, which the inspector queries
asynchronously; merging does not need to wait for those observations.

File edits accept the same priorities as addition, with padding always unwanted,
but may make every file unwanted. A torrent already in the list can keep its
content and seed while the person changes its selection; only addition needs at
least one wanted file to give the new download useful work. A saved priority
that is not one of these loads as the nearest of them, so a later edit of the
torrent still succeeds.

Download in sequential order and Download first and last pieces first are
choices saved with each torrent in `settings.json`. Addition accepts them, and
a command changes them later for selected torrents. Sequential order is
libtorrent's `sequential_download` [torrent flag](https://github.com/arvidn/libtorrent/blob/v2.1.2/include/libtorrent/torrent_flags.hpp).
First and last pieces is not a libtorrent flag: the engine gives top priority
to 1 % of each wanted file at each end, at least one piece, so a media player
can read a file's header and index early. libtorrent sets
piece priorities again from the file priorities when a file-priority change
completes, so the engine raises those pieces again after each change and after
verification, which can recreate libtorrent's piece picker. Startup
discards the piece priorities in resume files, so a resume file older than the
choice cannot override it.

A torrent's download limit and upload limit are choices saved with it in
`settings.json`, in bytes a second, where 0 means no limit. A command sets
either or both for selected torrents; a limit the command does not carry keeps
each torrent's own value. The engine applies them with `torrent_handle`'s
`set_download_limit` and `set_upload_limit`, which give the torrent a
[peer class](https://github.com/arvidn/libtorrent/blob/v2.1.2/src/torrent.cpp)
of its own. libtorrent throttles each peer by every class it belongs to, so the
lower of the torrent's limit and the current
[global limit](engine/settings.md#network-settings) applies. The schedule, alternative limits
and Pause all therefore need no knowledge of torrent limits, and a torrent
limit above the global one is valid. The class belongs to the torrent, not to a
socket type, so a torrent's limits include LAN and loopback peers, also when
`limit_lan` takes them out of the global limits. libtorrent also writes the
limits into resume data; startup applies the values in `settings.json` instead, so a resume file older than the
choice cannot override it. Snapshots report each torrent's limits, so the
window shows the engine's choice rather than its own copy.

## Persistence and file safety

Library and subtitle acquisition have no engine persistence. Their C# owner
opens SQLite only while the product window is open; see [Library ownership](library.md#ownership-and-data-sources).
Torrent facts remain authoritative, and the engine neither reads that database
nor waits for it before transfers, commands or shutdown.
Library and subtitles add no C++ feature code, piece demand, byte-read interface,
sidecar ownership or file-operation extension. C# consumes existing torrent facts;
downloaded subtitle files stay outside native payload operations.

Keep one persistence owner for engine data. Store each torrent's libtorrent
resume data in its own file, named by its durable torrent identity, and settings and the other application facts in `settings.json`. Write
each file under a temporary name and rename it over the old one, so a crash
leaves the old file or the new one, never a partial file. One writer queue
performs every write in order. Each file changes on its own, so the rename makes
every write atomic and a database is not needed.

The settings document has the same 256 MiB bound on read and write because
pending give-backs can list two full paths for each file. The format stays
the same. Versions with a 16 MiB limit cannot open a larger document.

Refuse an unknown newer store format without rewriting it. Any required migration
belongs to this persistence owner and must preserve a recoverable last good state
before changing existing data.

A setting's key in `settings.json` is file format, and the settings command and
reply use the same key. Renaming a key therefore needs a migration. Without one,
loading does not find the saved value under the new key, and the setting returns
to its default for every user.

Reset all settings saves `Defaults()`, the same defaults a new store starts
with, through the path that saves a settings change, so the reset applies at
once and keeps the route, schedule and language rules of an ordinary change.
The [pipe API](pipe-api.md) lists what the reset keeps.

An unreadable resume file affects only its own torrent. Startup adds that
torrent again from the hashes `settings.json` saved, as a magnet link: it
fetches the metadata from peers and checks the files already on disk, so no
downloaded data is lost. An unreadable `settings.json` still refuses the whole
store, because it is the list of torrents.

Apply [saved-value recovery](architecture.md#saved-value-recovery) to
`settings.json`. An adapter name that matches no adapter is kept, because it
blocks transfers instead of letting them use another adapter. A torrent record
without its folder takes the one in its resume file, and a record without its
identity comes back from its saved hashes under a new one. The next save writes the
repaired values. Loading keeps the first 128 valid schedule periods, the same
limit that an edit accepts, so an oversized saved schedule cannot block later
edits. The store is refused only when `settings.json` is not JSON, names another format
or holds no readable list of torrents, because then no correct value exists
and a save would drop the person's torrents.

- Checkpoint dirty transfer state periodically; recovery cannot depend on a
  successful final shutdown.
- Order writes so a late save cannot resurrect a removed torrent or replace newer
  state. Receiving an alert or queueing a write is not storage completion.
- Retain an unsaved checkpoint or the need to regenerate it until commit succeeds.
  libtorrent clears its dirty flag when generating resume data; that flag must
  not suppress a retry after the application's write fails. See the pinned
  [resume-data contract](https://github.com/arvidn/libtorrent/blob/v2.1.2/include/libtorrent/torrent_handle.hpp).
- Confirm additions, removals, and settings as saved only after storage commit
  succeeds. The periodic timer may lose recent progress after a crash; it cannot
  be the reason a confirmed removal returns after restart.
- Report write failures honestly. Live settings and successfully saved settings
  are distinct facts until the write succeeds.
- Choose checkpoint frequency and flush semantics against recovery loss and disk
  cost. The rename is the commit; do not add a second durable command log.

The first implementation checkpoints every 30 seconds and limits outstanding
resume requests to eight. Failed writes retain the need for another checkpoint.
Membership and explicit choices commit immediately through the same ordered
writer. The writer flushes temporary metadata before atomic replacement with
`MoveFileEx`; this does not claim payload power-loss durability. Periodic
checkpoints cover libtorrent's dirty state and retained failed saves, so idle
torrents do not require a disk flush every 30 seconds. Overload of the writer's
queue completes as a failed storage outcome rather than escaping the state
owner's dispatch. `Locations` makes the worker of each drive or server, and that
worker refuses no job, so a busy or silent drive
never fails what the person asked for, a reload or a check. The torrents bound
its queue, because each has at most one job of a kind there. The looks, the
searches and the name choices, which start by themselves for many torrents at
once, wait until that drive's queue has room, so what the person asks for on the
drive never waits behind all of them.
Payload disk errors retain their own reason; checkpoint failures do not replace
the actual transfer status. Resume clears libtorrent's disk error and upload
mode before applying the saved running intent.

A missing file counts as a file with no data only while its drive or share
answers. Windows reports a drive or share that does not answer with the same
codes as a missing file, so a check would otherwise finish at 0 % without an
error, and the next checkpoint would discard the saved progress. When the
save folder, or its nearest existing parent, does not answer either,
TinyTorrent's libtorrent fork reports such a file as `ERROR_DEV_NOT_EXIST`, a
recoverable disk error. The parent counts because the share can answer while
the torrent's own folder on it has not been created yet. The fork applies this
wherever libtorrent reads a missing file as empty: checks, including the check
of a torrent that has no saved progress yet, the part file that holds the data
of skipped files, a change of skipped files, moves and renames. A move that only
sets the folder, as an addition does, succeeds without it, and the torrent then
waits for its check like any other. Name preparation, the rename to a final
name and storage recovery's probes call the fork's own check, so the engine and
libtorrent agree on a folder, such as a link whose target is gone, that does
not answer.

libtorrent counts a piece as downloaded when it passes its hash check, before
its blocks are written. When such a write fails, the fork recounts the file
progress from the pieces it still has, so a file is not reported complete and
renamed while its data is missing. A torrent that finished with that piece goes
back to downloading. A seed has no piece list to correct, so the fork checks
all of its files when the disk error clears, and its resume data lists no
pieces until then, so a restart checks them too. A piece whose blocks were
written but could not be read back for its hash check downloads again.

Payload I/O errors, and a check that stalls on its drive, pause their torrent
and release its storage through libtorrent's disk fence. The engine then checks
the location on its volume's worker once a second, sharing availability checks
between torrents on the same UNC share, or in the same local folder. When it answers, the engine clears the disk error
and upload mode, and the torrent runs by its current intent, including forced
downloads. This also reconnects seed peers with fresh piece availability and
reopens invalidated network file handles. Pause, Pause all, schedules and
adapter restrictions still apply. A paused or stopped torrent, or one under Pause all,
recovers as well, so it shows its saved progress instead of the error, and
keeps its intent. When the location answers but a file that the torrent downloads
and that held downloaded data is gone or shorter than that data, as when it was
deleted while its share was away, the engine asks the location again in the
same job, and reloads the torrent from its resume data without the pieces of
those files only when it still answers, so a share that drops during the search
loses no pieces. Those files join the torrent's question and wait for the
person, as [lost files](#lost-files) says, rather than the torrent writing
around zeros or failing every read, and the torrent needs no check of every
file, which can take hours. An error that waiting cannot fix ends recovery only once
the location answers, because Windows reports an absent share with many codes.

Recovery resumes a torrent by itself once. When the error returns before the
torrent got further while the location still answers, the torrent stops and
stays paused, because resuming again would loop. A reload that fails counts as
that resume, and its failure as the error returning. A torrent gets further
when it has more data, when a finished torrent uploads more, or when a check
reads further; a reloaded torrent counts from its first progress after its
resume data is checked. Time does not decide, because Windows can take minutes
to report an error from a share that hangs. From the stop on, the row offers
Retry, and once a minute the engine checks, without starting the torrent,
whether the cause is gone: the folder answers, the file that failed opens with
the access the torrent needs, the folder otherwise accepts a new file, and a
download's drive has room for the data it still lacks. When the check passes,
the engine continues the torrent once more. The error returning before the
torrent gets further after that leaves the torrent to the person's Retry,
because a check that passes while the work still fails would loop too. An error
that no check can judge leaves the torrent to the person once the location
answers. A stop keeps the error that caused it, also an error that only a
stalled check or a rename on a share that did not answer reported, so the row
and Retry stay until the stop ends. A failed reload shows its own error.
Reading the old handle's status again does not hide it. Clearing one cause
leaves any other unresolved cause in place.

A location that stops answering, also while the torrent is paused or stopped, makes the
next resume automatic again, and the torrent waits for its location instead of
the person. The stop ends when the torrent gets further, when the person's
Retry, Resume, Force or Verify answers it, when other work clears its cause,
such as names that are chosen at last, when a move gives the torrent a new
folder, and when the torrent is removed. Only the person's commands answer a
stop: the engine's own work, such as a seed limit's stop or the verification of
finished downloads, leaves it as it is. Each answer acts on every listed
torrent it can and refuses only the others, so one torrent never blocks the
rest. Retry, Resume and Force cannot act on an alias conflict while another
listed torrent still holds the other identity, because the conflict comes
straight back; Verify cannot act without metadata. One rule per answer
decides this, and the row offers Retry, the stopped notice counts the torrent,
and Retry all collects it only when Retry can act. A new error after a stop
ended starts again with its automatic resume. A failed move to the final
folder that left the files complete where they were follows the same rule:
it waits until the check finds the final folder answering and usable, with the room that the
move's copies need by the move's own rule, runs once more, and then waits for
Retry. A move the person asks for ends that wait, also one that waits for its
turn, and so does the person's Pause. Both minute checks run when the torrent
has both stops, and the check of the torrent's own folder never waits for the
check of a final folder that does not answer. Pending Verify waits for a
release or reload that uses the files, and for libtorrent's check of resume
data, which ignores a recheck. Each failure has at most one job: the storage
failure its release, probe, own-folder check or reload, and the failed move to
the final folder its final-folder check. A
release or reload that still runs when the person answers, or when the torrent
is removed, only clears the error when it ends; a probe or minute check then
only records the files it found without their data, and a removed torrent
starts no other job. Files that lost
their data keep the torrent paused until a reload without their pieces
succeeds, so the torrent never writes around zeros. A look that finds them
without a failure wants that reload too, also while a failure is Continued,
where the reload leaves the ladder as it is and its failure is the failure
returning.
Only the torrent's removal, and a move whose own reload settled them, forget
them. A move to a new folder reloads the torrent itself when it verifies files
that it found at the destination, and in download mode: that reload leaves
the lost files' pieces out, or keeps the pieces that the destination proves,
so a second reload would only drop verified pieces or repeat the work. After
any answer, and after other work ends the stop, the reload runs first, once
no file work uses the torrent's files, and a check waits for it. A reload that fails while no stop
holds the torrent starts a new failure. A job on a handle
that a reload or a move replaced, or on a folder that a move replaced, ends
with it, also for a removed torrent, and its late result changes nothing. Native release callbacks, rather than
droppable alerts, establish that the old disk work has ended, and the engine
thread polls them, so no worker waits on one. Fresh generation-checked
status samples reconcile missed errors, so an older status cannot restart
recovery after it succeeds. After dropped alerts, only a torrent whose status
shows an error starts recovery, with that error. When a disk error stops the
check of resume data or the setup of a recheck, the fork runs that check again
once the error clears. A failed check of resume data keeps its saved pieces,
also in checkpoints, so a torrent whose share was absent at startup resumes
without a full check. libtorrent reports no progress until that check passes,
so the row shows the share of pieces the resume file saved while it waits.
If a disk error stops a check while it reads the files,
reload the native handle through the same owner as move verification,
retaining the torrent's identity, history and current choices. The check
continues after the pieces it had checked: the fork keeps a stopped check's
position at the piece that failed and ignores the reads still in flight, and
libtorrent continues a check after the pieces its resume data lists. A worker
reads the resume data and waits for the release; the engine thread then
removes the old handle and adds the new one in one step, so no engine call ever
uses a removed handle. One handle swap serves every reload and move: it forgets
the state bound to the old handle, installs the new handle or, when libtorrent
did not add the torrent, the parameters to add it from, and only then ends the
jobs on the old handle, so no event finds a torrent with neither. When
libtorrent does not add the torrent again, the torrent keeps its identity,
history, choices and stop, and the engine adds it from the resume parameters
once more. When that add fails too, or a saved torrent cannot be added at
start, the row shows the error and Retry, which adds it again.
Every replacement restores the status-update subscription that native resume
data omits, so the list and transfer policy keep following the new handle.

<a id="lost-files"></a>A lost file, whose verified data is gone while its folder
answers, does not download again by itself. When the person wanted it, it
joins the torrent's question: its saved priority becomes "do not download",
and the facts keep the priority the person gave it, so every reader of the
priorities reads the truth without knowing the question. One function of the
facts changes the question, the priorities and the repair mark together, and
every writer of the priorities goes through it; a person's edit names its
files to it, and those leave the question with their new priority. A file
whose every piece a check or a move verifies leaves it with its earlier
priority. The reload saves the question before it drops pieces, once for every
torrent of an engine turn, and a save that fails is a failed reload. A
checkpoint leaves out a lost file's pieces only when the saved facts skip the
file, so a crash before that save finds the file lost again at the next start.
A skipped file that exists must also hold its part of the pieces it shares
with its neighbours, because libtorrent then reads that part from the file
instead of the part file. When it is too short, it is lost like any skipped
file: it joins no question, and the reload drops those pieces, which download
again, so the torrent does not stop at the next read of them.
A torrent is done when libtorrent calls it finished and it has no question:
the final move, the Seeding status, the completion toast, the check of a finished
download and the row's `complete` read that, so a finished torrent with a
question shows Files missing and stays in its folder. Files that join the
question of a finished torrent set the repair mark, saved with its facts: the
download of the pieces they shared with their neighbours then sends no toast
and starts no check. The mark ends when libtorrent next calls the torrent
finished, with the question open or not, so the seed limits apply again, and
when the person makes a skipped file wanted.

The engine looks for lost files, on the drive's worker, before every check of
every file can start, because the check discards the pieces that show which
files held data. Recheck waits for a look and for the reload of what it found.
An answer that ends a storage failure waits for one look, unless a reload is
wanted before that look starts, because clearing the error lets the fork check
every file of a seed whose write failed. When the folder does not answer the
look, the check and the answer keep waiting, the row shows that the download
folder is unavailable, and the look runs again a minute later, because a check
without its result would lose the question about the missing files. A look that a
reload, a move or other path work overtakes runs again after it. A move of files
looks at its sources and saves the question before it places files. An add whose resume data claims pieces holds
the torrent, keeping those pieces, until libtorrent has judged them: once
libtorrent has every one the hold ends; otherwise the engine looks, judged by
the kept pieces, once a minute while the folder does not answer, and the reload adds the torrent again from them without the
lost files' pieces, so the check of every file never runs. Name preparation
at an add is that add's look, and a lost file keeps its name. While the engine
keeps pieces, checkpoints and reloads use them. The restore of a torrent
marked for verification keeps the pieces it clears for its look.

After files join the question, the engine [searches](engine/files.md#records-and-the-follow)
for them: files back in their place leave it, and a payload that moved is
followed. The person's answer, Redownload or Skip, carries for each torrent
the question's number that the dialog showed, which rises at each change, so
it acts only on the question the person saw: a count is no identity. The
engine accepts it at once and applies it after a search: a file that is back
is used, a follow answers the question itself, and the files still in it get the
answer through the person's edit of the priorities. While the torrent's drive
does not answer, the answer waits and the search runs again once a minute, so
the person never has to answer twice. Redownload gives each the priority the
person gave it and the unfinished name; Skip makes it an ordinary skipped
file. Checking such a file in Files is Redownload for that file. The started
torrents whose question waits for the person once a search settled it form one
condition, which waits two minutes as every condition does; a later search of
the same question, as a look asks for, and an answer for some of its files
keep the notice, and a paused torrent counts when it resumes. A person who
closes the notice postpones the questions it counts: each keeps that mark in
the saved facts and leaves the condition until more files join it. The window's
look request runs a look and a search for its torrents, and its reply names
the folder each one's files moved to. A payload that moved on its drive is
named as soon as its files' IDs find it, because Open waits only briefly and
the follow's look, reload and search take a maintenance pass each.

<a id="mark-of-the-web"></a>Mark each payload file as downloaded from the internet when it completes while
its torrent is downloading, by writing the internet zone to the file's
`Zone.Identifier` stream, as browsers do. Windows then shows its SmartScreen or
Protected View warning before the person runs or edits a file from a torrent.
Files that verification finds complete under their final name are not marked,
because they may be the person's own files. A file that has the unfinished
suffix is the engine's own download, so it is marked, and the mark flushed,
before its rename to its final name, so a cut never leaves a final-named file
without its mark. Without the suffix, a file is marked when it
completes. Exit stops a mark before it writes, and a file that completes
during Exit waits too: Exit's second save records each such file in
`settings.json`, and the next start marks it. A crash in the moment between
the completion and the next save leaves that file unmarked. A torrent that waits to be restored, or
whose metadata has not arrived, keeps that record until it can take the mark.
There is no setting: the protection shows nothing
until it is needed, and a person who trusts a file unblocks it in its
Properties, as for any download. Marking is best effort. A volume, network
share, or permission that refuses the stream is written to diagnostics and
never fails the download, because the finished file matters more than the mark.
The marks run on their drive's worker, so a share that stops answering holds up
only its own folders' work, not the checkpoints and names of torrents on other
drives. A torrent has one mark job at a time, for at most 64 files, and files
that complete meanwhile wait for the next one, so many small files never hold up
what the person asks for on the drive. Files whose job a reload cut off are
marked through the new handle. libtorrent's own disk threads stay held until
Windows gives up on such a share, because Windows cannot reliably cancel a
synchronous read on another thread.
