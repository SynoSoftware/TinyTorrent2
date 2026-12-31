# Product vocabulary

Terms for TinyTorrent. The [table glossary](lib/TableView/CONTEXT.md) defines TableView's
separate, domain-neutral vocabulary. Decisions belong in the
[architecture](docs/contracts/architecture.md).

## Language

### Torrents and content

**Torrent**: a download or seed managed by TinyTorrent, together with its content
identity, files, transfer state, and user choices.
_Avoid_: torrent file, when referring to the managed torrent.

**Source**: a torrent file or magnet link supplied to add a torrent.

**Metadata**: the description of torrent content, including its file names,
sizes, and the hashes used to verify its pieces.

**Payload**: the file contents downloaded or seeded by a torrent, distinct from
its metadata.

**Info hashes**: the full v1 and/or v2 hashes identifying torrent content. A hybrid
torrent has both; either can reveal a duplicate.

**Torrent identity**: the engine-owned identity of one accepted addition, retained
across restarts. Removing and re-adding the same content creates a new identity.
_Avoid_: info hash, when identifying an accepted addition rather than content.

**Duplicate**: a source whose known info hashes match a torrent already managed
by TinyTorrent. Shared file paths alone do not make torrents duplicates.

**Wanted file**: a payload file chosen for download, with low, normal, or high
priority; an unwanted file is excluded from that choice.
_Avoid_: selected file, when referring to download choice rather than UI selection.

**Padding file**: a file that a torrent's metadata lists only to align its
pieces. It is never downloaded or shown, and it is not part of the content.

**Completion**: the point when all currently wanted files have finished
downloading and their received payload is ready on disk; unwanted files can
remain incomplete.

**Verification**: checking the files on disk against the torrent's metadata to
establish which pieces are present and valid.
_Avoid_: download, when referring to checking existing bytes.

### Peers

**Peer**: another BitTorrent client exchanging a torrent's pieces with
TinyTorrent. Peers include seeds and leechers.

**Handshake**: the initial BitTorrent exchange that identifies the torrent and
peer before ordinary piece exchange begins. An open connection can still be
waiting for its handshake.

**Choke**: a peer's decision to withhold piece uploads to the other side of a
connection. Each side makes its own decision independently of whether it wants
pieces from the other.

**Tracker**: a service that introduces peers sharing a torrent. Its completed
download count is the completions it reports, not the number currently downloading.

**Web seed**: an HTTP or HTTPS source of a torrent's content. It provides
downloads without participating in BitTorrent piece uploads or choke negotiation.

**Peer location**: the approximate country and, when available, coordinates
and city that a peer's address resolves to on this computer.
_Avoid_: geolocation, in product text.

**Estimated distribution**: a country's measured peer activity spread over
representative populated regions. These are illustrative destinations, not
observed peer coordinates or network routes.

**Peer place**: the geographic grouping used to filter peers: a whole country
in Countries detail, or shared coordinates or a country's records without
coordinates in Cities detail.
_Avoid_: destination, when referring to the peers included by a place filter.

**Map destination**: a position representing peers on the map, either at supplied
coordinates or in an estimated populated region. Several estimated destinations
can represent the same peer place. Positions of places with connections closer
than the place grouping distance at the shown zoom show as one destination that
stands for all their peer places, landing at the place with the most peers.
Places whose peers are only known show as one only closer than 1 DIP, so each
keeps its own dot.

**Map arc**: a guide between the user's location and one active map destination.
It represents aggregate transfer activity, not an individual network connection
or a measured network path.

**Place grouping**: how far apart map destinations with connections may lie and
still show as one, with one arc: 4 DIPs at Small, 8 at Medium and 16 at Large.
At None, only places closer than 1 DIP show as one.

**Arc limit**: the maximum number of active destination arcs shown at once.
_Avoid_: connection limit, which limits network connections.

**Chosen places**: the peer places of the destination chosen on the map, which
limit the table's peers. They stay chosen while the map zooms and pans, whichever
destinations then show them. They are distinct from the individual peers
selected in that table.

**Inspected destination**: the map destination whose details the person is
examining. An estimated destination does not establish the actual location of
any individual peer.

**Moving dot**: a mark that travels along a map arc and stands for a fixed
amount of data downloaded from or uploaded to that destination's peers.
_Avoid_: pulse, particle.

**Dot size**: the amount of data one moving dot stands for, the same on every
arc at one time.
_Avoid_: dot scale.

**City data**: DB-IP's address-to-city data, downloaded when the person asks
and kept on this computer as a replaceable copy, like IMDb data. The country
data that resolves flags is installed with the app.

**Seed**: a torrent or a peer with the entire payload available for sharing,
rather than only its wanted files complete.

**Leecher**: a peer that does not yet have the entire payload. The torrent
list's Peers column counts leechers beside Seeds, as people expect from that
column pair.

**Swarm**: every peer sharing a torrent, whether TinyTorrent is connected to it
or not.

### Addition and edits

**Activation**: a later launch's request, such as a source to open, forwarded to
the running TinyTorrent instead of starting a second copy.

**Preview**: an unconfirmed addition whose metadata and file choices can be
inspected without downloading payload or creating payload files. It may still
be waiting for metadata.

**Addition**: acceptance of a source and the user's choices as a managed
torrent; an existing duplicate remains the same torrent.

**Draft**: an uncommitted user edit, kept separately from confirmed engine state.
An accepted command still in progress is pending work, not a draft.

### Transfer choices and state

**Intent**: a torrent's saved paused, resumed, or forced choice, distinct from
whether it can currently transfer. Forced intent bypasses automatic queue limits,
but a session pause can still stop transfers.
_Avoid_: status, when referring to the saved choice.

**Status**: a torrent's current transfer condition, such as checking, queued,
downloading, or seeding, taking pauses, file work, and blocking errors into account.

**Pause** and **Resume**: the commands that halt one torrent and let it
continue. They are the same commands whether the torrent is downloading or
seeding.
_Avoid_: stop, start, for these commands.

**Paused**: a torrent before its completion that the person paused or added
with Start paused. It waits with data still to download until the person
resumes it.
_Avoid_: stopped, for a torrent that still has data to download.

**Stopped**: a torrent past its completion that the person paused or that a
seeding limit ended. It neither downloads nor seeds until the person resumes it.
A torrent whose files all match the skip patterns is also stopped, until the
person chooses a file.
_Avoid_: paused, for a finished torrent; stopped, for a torrent that a fault
halted, which is an error.

**Seeding limit**: a share ratio, a seeding time or an inactivity time after
which a finished torrent is stopped. A finished torrent that the person resumes
is exempt from the seeding limits.

**Session pause**: a pause of transfers across all torrents, by Pause all or a
scheduled pause period, that preserves each torrent's own intent. A torrent that
only the session pause holds is All paused and continues by itself when the
session pause ends.

**Lost file**: a torrent's file whose verified data is gone: it is not found,
or it is shorter than its data, while its folder answers. A drive or share that
does not answer loses no file.

**Question**: the lost files of one torrent that the person wanted and has not
answered for. Each waits as a skipped file until the person chooses Redownload
or Skip, and the torrent's other files keep running. A finished torrent with a
question shows Files missing.
_Avoid_: prompt, which is a popup.

**Look**: one reading of a torrent's files for lost files, judged by the pieces
the torrent had. It comes before every check of every file, because a check
discards those pieces.

**Search**: what the engine does for a question's files after a look: it finds
the files that are back in their place, and a payload that the person moved,
first by the files' IDs on their drive and then with gozler on another drive.

**Record**: what the engine remembers of a torrent's finished file: its
identity on its volume and its last write time, so it knows the file again
without reading it.

**Proven**: a file that its record shows to be the same, unchanged file, or a
file of a payload that plainly moved to another drive. A piece counts without a
check when every file it covers is proven.
_Avoid_: verified, which means the file's pieces were checked by their hashes.

**Follow**: the torrent continues at the folder where the person moved its
payload, as Set download folder would, with no check when its files are
proven.

**Recovery marker**: a torrent's move destination, saved before its files move
and cleared when its own move ends. After an interruption it keeps the torrent
from transferring, with Move interrupted, until the move continues or the person chooses a
folder.

**Session totals**: payload bytes downloaded and uploaded since TinyTorrent's
engine started, including transfers while its window was closed.

**Lifetime totals**: payload bytes downloaded and uploaded across engine sessions,
including torrents that have since been removed. Protocol overhead and local
verification are not payload transfers.

**Download queue**: the engine-owned order in which unfinished torrents are
considered for downloading.

**Queue position**: a torrent's place in the download queue. A torrent outside
that queue has no queue position.
_Avoid_: priority, when referring to the order of torrents.

**File priority**: the relative download preference of a wanted file within one
torrent, separate from that torrent's queue position.

**Queue limits**: the maximum numbers of automatically managed downloading,
seeding, and overall active torrents. They limit activity, not transfer speed.

**Bandwidth limits**: caps on download and upload rates, separate from how many
torrents or peers may be active.

**Limit mode**: the choice of Standard limits, Alternative limits, No limits or
Weekly schedule that determines which bandwidth limits apply.

**Limit profile**: the bandwidth limits currently applied: Standard limits,
Alternative limits or No limits. A weekly schedule selects a profile.

**Standard limits**: the ordinary download and upload caps, also used outside
alternative or pause periods in the weekly schedule.

**Alternative limits**: the second pair of download and upload caps, selectable
directly or during alternative periods in the weekly schedule.
_Avoid_: transfer preset, which also includes queue limits.

**Transfer preset**: a named combination of bandwidth and queue limits. Custom
means the current choices do not match a predefined combination, not a saved profile.

### Files and folders

**Save path**: the base folder against which a torrent's relative file paths are
resolved.

**Content folder**: the folder containing the torrent's files; it can be a
subfolder of the save path.
_Avoid_: save path, when referring to that content subfolder.

**Final folder**: the chosen destination for a torrent initially downloading into
an incomplete-download folder, separate from its current save path.

**Shared files**: payload files whose paths are used by more than one torrent.
Torrents with different info hashes can share files.

**Removal**: ending TinyTorrent's management of a torrent. Removal by itself
leaves its payload files on disk.
_Avoid_: deletion, when no payload files are being deleted.

**File deletion**: removal of a torrent with deletion of the payload files not
used by torrents outside the operation. Removal and deletion have separate outcomes.

**Unrecyclable file**: a file that the Recycle Bin cannot take, because its
drive has no Recycle Bin or the file is larger than the bin allows.
_Avoid_: non-recyclable.

**Move**: changing a torrent's save path by moving its files, or by using and
verifying files already at the destination.
_Avoid_: relocation.

**Give-back**: undoing an unfinished move, so the files it placed return to the
torrent's earlier folder: after the person abandons the move, or after they
remove the torrent during it.
_Avoid_: rollback, undo, when naming this work.

**Adoption**: updating a torrent's location to use its files already present
elsewhere, without physically moving them. It is distinct from permission to
download missing payload.

### Library

**Library**: the searchable collection of finished files reported by its
current data sources, together with their video or music information.

**Library data source**: an origin of Library file entries and their current
membership, such as managed torrents.
_Avoid_: source alone, which means a torrent file or magnet supplied for addition.

**Disk discovery**: Library's automatic finding of video, music and subtitle
files on the fixed drives that gozler indexes, including changes to their
locations.

**Folder choice**: the person's decision that Library shows, or leaves out,
the media in a folder and everything inside it. The nearest folder choice at
or above a file decides; a file with none above it is shown. It changes only
Library: Gozler still indexes the folder.

**Left-out folder**: a folder whose folder choice leaves its media out of
Library. A shown folder inside it shows again, and a file that a torrent lists
stays.
_Avoid_: hidden folder, excluded folder, which name Gozler's own Include
settings.

**Gozler**: the person's separate file-search program, with its Windows service
`gozlerd` and its command `gozler.exe`. TinyTorrent runs `gozler.exe --json` for
disk discovery and to locate moved torrent files. It never replaces an installed
Gozler and never runs a second service. Text that people read writes the name
with a capital G; file, service and repository names keep their lowercase.
_Avoid_: Search, which is the subtitle batch command.

**File presence**: the observed existence or absence of a file at its location,
distinct from a torrent's continued claim to that file. An unavailable drive or
failed check does not establish absence.

**Library entry**: a known file location represented by one or more current
data-source contributions.

**Contribution**: the files one data source reports for one origin, such as
one torrent. Library removes its stored facts when it observes that contribution's
withdrawal or reconciles after reconnecting. A disk file that a left-out folder or switching
discovery off withdrew keeps its matches, and takes them back when gozler reports
it again.

**Library catalogue**: the last reported file lists retained for browsing, including
files whose current location or completion has not yet been confirmed.

**File confirmation**: a current data source's confirmation of a file list and its
locations. It permits file work; a retained catalogue alone does not.
_Avoid_: verification, which checks payload against torrent piece hashes.

**Import**: the one path by which a torrent Library does not know becomes
known: its files are read and listed, each video is identified from its name,
and, when the saved preferences allow, its videos get subtitles. A provider
lookup is not part of it: every video without a match is looked up, whichever
torrent it belongs to.

**Library configuration**: one way of showing Library's table: Videos, Music or
Files, each with its own rows, columns, sort and filters.
_Avoid_: mode and tab; the person chooses a configuration in the View menu.

**Library metadata**: descriptive facts about a file's content, such as a
movie's title, cast and synopsis or a song's artist and album. Within Library,
the term is metadata; torrent metadata describes the download's contents.

**Video information**: Library metadata about a movie, series or episode,
from the IMDb data or an online provider.

**Automatic video information downloads**: background work by the online
provider, allowed by the saved setting, which starts off. Off stops only this
work; the IMDb data still identifies videos, and saved video information,
manual Fetch metadata and Refresh metadata remain available, including
accepted manual work.
_Avoid_: enabling or disabling video information, Library or the provider.

**Online provider**: an online service supplying video information, such as
TMDB. Its lookups send requests. Settings calls it Online provider.
_Avoid_: source, which means a torrent file or magnet.

**Default provider**: the saved online provider choice for automatic work and
the starting choice for Fetch metadata. Selecting it preserves automatic
download intent. Refresh metadata uses the provider saved with that file's
metadata.

**IMDb data**: IMDb's movie and TV data, downloaded when the person asks and
kept on this computer as a replaceable copy. While it is installed, it
identifies videos without sending requests and without a setting, and movies
from every provider show their IMDb rating from it. The person chooses it by
downloading it, not in the Online provider choice. An online provider's answer
for the same title takes over a match the IMDb data made by itself; any other
match it only adds to.
_Avoid_: IMDb database, which suggests the person's own saved information.

**Dataset**: reference data that TinyTorrent downloads only when the person
asks and keeps on this computer as a replaceable copy: City data and IMDb
data.
_Avoid_: database, which suggests the person's own saved information.

**Series**: a TV show whose files Library identifies by season and episode
number.
_Avoid_: show, TV.

**Episode**: one numbered part of a series' season.

**Music information**: the artist, album, track and other tags inside an audio
file.

**Identification**: deciding what movie or TV content a Library video
represents. Its name decides first: a name with a season, such as S01E02,
1x02 or Season 1, is a TV episode, and every other video is a movie, with the
name's four-digit year. A provider match then replaces that with the
provider's title, type and year; the user fetches or erases metadata.

**Release name**: the name a video file or torrent carries, from which
identification reads the title, year, season and episode.
_Avoid_: release alone, which also means a published version of TinyTorrent.

### Subtitles

**Automatic subtitles**: finding and saving subtitles beside the movies of a
torrent when it finishes, without interaction, once the person turns it on.

**Subtitle supplier**: the online service that subtitle searches and downloads
use, such as OpenSubtitles or SubDL.

**Subtitle lookup**: one supplier search for a movie and language, including a
search that finds no match. Downloading its returned candidates is separate.
_Avoid_: provider, which means a source of video information in Library.

**Subtitle record**: one subtitle output's path, language and created/found
origin, associated with the source files it serves. Shared torrents use the same
output record.
_Avoid_: added subtitle, which means any subtitle file a person put beside a
movie.

**Created subtitle**: a subtitle file TinyTorrent saved and may follow when its
movie moves, while retaining its association with that movie.

**Found subtitle**: an existing subtitle file recognized beside a movie;
recognition does not give TinyTorrent ownership of the file.

**Subtitle job**: accepted work to find subtitles for one movie location and
language, together with its progress and outcome.

**Blocked subtitle job**: unfinished accepted work waiting for search protection
to permit its request. It has not established that no matching subtitle exists.

**Search protection**: saved local request holds and completed-search counts
that prevent repeated requests for the same unresolved question. Remote waits
and outbound pacing remain binding after a local reset.

**Force fetch**: the person's request for one fresh answer despite local
protection. It does not clear history or bypass a provider's remote wait.

**Library subtitle search**: the person's request to download subtitles for
finished movies, chosen as New, Missing data or All selected. Its command is
Search, which becomes Stop while the batch runs.
_Avoid_: gozler, which is the program that disk discovery runs; Library's search
box, which filters the list by text.

**Missing data**: unresolved questions, including both New and locally blocked
ones. Subtitle matching options still determine what satisfies the request.

**Reset search protection**: a Settings action for one provider or all providers.
It clears local suppression and counts without fetching data or deleting
metadata, subtitle files, user decisions, credentials or remote waits.

### Engine work and presentation

**Engine**: the background application that manages torrents independently of the
product window.

**Product window**: the WinUI window that shows torrents and settings.
_Avoid_: UI, when naming the window.

**Close**: ending the product window only; the engine keeps running in the tray.
_Avoid_: exit, shutdown.

**Exit**: ending both applications: the product window and the engine.
_Avoid_: quit, close, shutdown.

**Shutdown**: the engine saving and ending. It is the last stage of Exit;
Windows sign-out starts it directly.
_Avoid_: stop, exit, when only the engine ends.

**Command**: a request to change engine-owned state. Acceptance does not imply
completion.
_Avoid_: mutation, when naming the request rather than the state change.

**Operation**: engine-owned work accepted from a command, which may continue
after the originating window closes.

**Outcome**: the known completion or failure of an operation.
_Avoid_: result, when naming an operation's outcome.

**Refusal**: the engine's answer that it does not accept a command, with the
reason, such as a folder it cannot use. Engine state does not change.
_Avoid_: failure, which is the outcome of an accepted operation.

**Snapshot**: a coherent, completed copy of engine state for presentation.
_Avoid_: observation, when it means the same copy.

**Detail**: what one inspector section shows about a torrent, such as its peers
or pieces, or across torrents when no torrent is selected. It is separate from
the torrent list's snapshot.

**Refresh interval**: how often the product window receives routine engine updates.
It does not determine how often the engine records speed history.

**History interval**: the period represented by an average speed sample in a
history range, independent of whether the product window is open.

**Tray**: the application's Windows notification-area icon and menu.

**Splash window**: the temporary window shown while the product interface opens.

**Popup**: the acrylic surface the engine draws itself near the notification
area to show a toast or a prompt. **Owner ruling:** the engine's toasts and
prompts use the popup; a Windows dialog, such as a task dialog or message box,
never replaces it.
_Avoid_: balloon, task dialog.

**Toast**: a short message that tells the person something, such as a finished
download or a failure, without taking focus. A toast is the same thing to the
person whether the product window or the engine's popup shows it. Text the
person reads calls toasts notifications, as in the Notifications settings.
_Avoid_: balloon.

**Prompt**: a popup that asks the person to choose before the engine continues,
such as whether to exit another TinyTorrent. It takes focus.
_Avoid_: question, dialog, message box.

**Settings**: the saved, application-wide choices for how TinyTorrent behaves.
_Avoid_: preferences.

**Network adapter**: the Windows network connection that torrent traffic is bound
to.
_Avoid_: interface.

**Connection capacity**: the download and upload speeds of the person's
internet connection, which Connection setup measures or the person enters.
It is unknown until both are saved.
_Avoid_: line speed, bandwidth.

**Page**: a whole view of the product window, such as Torrents, Library, Settings,
or About.
_Avoid_: form.

**Dialog**: a surface over the product window for one task, such as Add or Proxy.
_Avoid_: form.

**Pane**: a side area of a page, such as the Inspector beside the torrent list.
_Avoid_: form, panel.

**Inspector**: the shared pane that presents details of the current subject in
Torrents or Library.

**Inspector subject**: the torrent, file or peer scope whose details the person
is examining. During replacement, the displayed subject can differ from the
new selection awaiting details.

**TableView**: the reusable, domain-neutral table library used to present the
product's collections.
