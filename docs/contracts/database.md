# Library and Subtitles database

`Shared.Storage.Database` owns `library.db` in the engine-selected data directory.
It is a service in the product window process, with one connection and one
serialized transaction path. Library and Subtitles share this database. SQLite
TEMP tables are connection-local working state, not a second saved database.
The engine remains the authority for torrents and their files and never opens
this database.

## Ownership and initialization

`Shared/Storage/Database/Schema.cs` is the authoritative schema, including
tables, indexes, views, defaults and temporary working tables. Its `Schema` text
is revision 9, the baseline, and its ordered `Migrations` list holds every later
change, one revision each; the current revision is 13. `Database.Open`
registers path comparison, the `starts_word` search test, the `title_key`
function (`FileName.TitleKey`) and the `default_folders` function
(`FolderChoices.Defaults`), reads `PRAGMA user_version`, and initializes the
schema transactionally before exposing the connection to any feature. Foreign
keys stay off until the schema is current, because a migration that rebuilds a
table drops the old one, and with foreign keys on that drop deletes the saved
child rows; a migration that leaves a broken reference fails
`PRAGMA foreign_key_check` and is rolled back. A new database runs the baseline
and then every migration, so each migration also runs on every new database. A
saved database runs the migrations it lacks. Both receive the current revision
in the same transaction. A current database is not written while it opens, so a
read-only file still opens. Version 0 initializes only an empty schema; existing
unversioned storage is incompatible. The temporary projection is recreated for
every connection. Unsupported versions, older than 9 or newer than the current
revision, fail without changing their data.

**Owner ruling: the schema at revision 9 is the baseline that saved databases
hold. Never change it destructively.** A schema change that only edits the
schema text and raises the version makes every saved Library database
incompatible, and the person loses saved metadata, choices and subtitle
records. Every change after revision 9 is instead a sequential migration from
the schema as it stands, which upgrades a saved database and preserves its
data. Database owns their execution and `PRAGMA user_version`; domain owners
define their required schema changes. Migrations run transactionally during
this same initialization path, before Library or Subtitles can access the
database. There is no second upgrade mechanism in a domain or in startup wiring.

`Schema.cs` lists the migrations in order: the first upgrades revision 9 to
10, and each next one upgrades its predecessor's result. A saved database runs
only the migrations after its revision, all in one transaction with the new
`PRAGMA user_version`, so a failure leaves it at its old revision. The current
revision is 13:

| Revision | Change |
| --- | --- |
| 10 | `video_choices.name` and `original_name` hold `FileName.TitleKey` of the title and original title instead of the title in lower case without accents. A choice saved for "Ocean's Eleven" is then found for a file named Oceans.Eleven. The migration rewrites both keys of every saved row. Rows stay keyed by catalogue and video, so two saved videos whose titles now share a key both remain, and a search of that title offers both, as the provider would. The subtitle search count is keyed by `TitleKey` from the same version. Its saved keys are digests that SQL cannot recompute, so for a title whose punctuation the key drops, the count starts again once and a queued manual job's fresh-search request falls back to the saved answer. That costs at most one more round of searches for such a title. |
| 11 | Disk discovery's tables and columns, listed in the table below. |
| 12 | Drops `locations.absent` and adds `withdrawn_disk_files`, both described in the table below. A location saved as absent becomes a plain location again, so its row returns until the engine's next look at its torrent. |
| 13 | Replaces `hidden_folders` with `library_folders`, described in the table below. |

A change to `FileName.TitleKey` changes these saved keys, so it needs a
migration that rewrites them again; otherwise the saved choices are not found.

Schema revision is independent of the application version. Development
databases before revision 9 remain intact until the owner resets them; that
reset loses saved metadata and choices.

Library owns identification, provider reuse, file facts and search queries.
Subtitles owns accepted work, supplier policy and subtitle-file operations.
Their SQL executes through `Database.Run`; network requests and file reads run
outside it. `Database/Files.cs` owns the shared reconciliation and cleanup SQL
so membership changes commit consistently across both domains, and Database
keeps the search snapshot current in every transaction. `FileSources` applies source facts through that transaction boundary
and owns contribution scheduling, readiness and the checked timestamps;
`LibrarySource` obtains those facts from coherent engine replies and
coordinates engine reads without SQL of its own. It keeps its own range-checked
verification projection, because the Pieces display model also parses
availability and downloading and classifies every piece, which the source does
not need. Application wiring supplies these owners, never schema fragments.

`FileSources` exposes collected file rows and pending origins through
temporary views. Library and Subtitles consume those views and never interpret
`contributions.collected` themselves, so source currency has one owner. Cleanup
for both features consumes the same views and keeps its retention while
synchronization is pending.

Library's Store saves an answered search and its reusable candidates in one
transaction. Each downloaded resource and its request outcome commit together
before a description reads its next resource. Completing a description saves
its choices, and applying a match saves its resource references; neither writes
the responses again, because reuse must not make old data count as freshly
downloaded. Responses and choices survive a rejected match. Once the provider
has answered, these saves finish even if the requesting context is cancelled;
cancellation still prevents that obsolete context from applying a match.

One connection needs no concurrent-reader WAL setup, pooled connections, ORM or
generic repository. Each short operation commits or rolls back as a whole.
The managed SQLite command timeout bounds retries for external locks to five
seconds. `Database.Connect` opens every SQLite connection of the app,
`library.db` and the IMDb data alike, with these options, and
`Database.Execute` lets a cancellation interrupt a running statement and ends
that statement as a cancellation. No performance claims are implied without
measurement.

## Durable state

| Tables | Reason to persist and lifetime |
| --- | --- |
| `contributions`, `source_files`, `locations` | Last accepted file lists and one identity per shared location let Library reopen without collecting every torrent again. A contribution records its accepted name and stamp, including a successfully empty list. Confirmed withdrawal prunes it. |
| `source_state`, `known_torrents` | Distinguish first connection from a genuinely empty collection and remember which additions already had their [completion search](subtitles.md#outcome) decided, so each gets one. Only that decision adds an origin, apart from the first connection, which takes every present origin as known. Confirmed withdrawal removes an origin. They contain no saved file catalogue. |
| `identifications` | Accepted provider matches and explicit user decisions, including an explicit clear. They belong to source-file identity, survive moves, and end with confirmed withdrawal, except those of a withdrawn disk file. Ordinary unsuccessful attempts are not decisions. |
| `video_information`, `video_references` | Parsed metadata used by current identifications and links to its provider responses. Unreferenced metadata is pruned; deleting it cascades its response links. |
| `title_facts` | Ratings per site, directors, age rating and box office, shared by every provider's metadata that names the same IMDb ID. A row no metadata names is pruned. |
| `video_records`, `video_choices` | Reusable provider responses with retrieval time and saved candidates for later searches. They outlive a file's membership under the saved-provider-data ruling; ordinary cleanup does not discard responses or learned candidates and spend the allowance again. Provider freshness policy remains with the provider. |
| `request_settings`, `request_counts`, `request_blocks` | The shared search cap, completed search charges and classified local holds. RequestPolicy owns their meaning; restarts and torrent removal retain them. |
| `request_holds`, `request_usage` | Access holds, failure streaks and outbound reservations. Reset clears local backoff while preserving remote waits and pacing. |
| `video_searches`, `subtitle_searches` | Feature-owned completed query answers and completion times, separate from local matching. A fresh batch reuses answers completed after its acceptance. Reset invalidates rejected or empty query reuse while retaining successful facts and candidates. |
| `file_facts` | Successful reads of file dates and media properties, including a successful empty result, so the window need not repeat filesystem reads. Shared contributors inherit them; confirmed withdrawal removes them. Failed reads remain session work. |
| `library_settings`, `subtitle_settings` | Typed singleton settings. Subtitle credentials are protected for the Windows user. The saved automatic extras count remains part of the subtitle contract. Each domain validates readable saved settings; RequestPolicy owns allowance deadlines. Reset all settings returns these rows and `request_settings` to the schema defaults and deletes `provider_keys`, after the features close. It returns `library_folders` to the default choices after switching discovery off, so no left-out file stays in Library. The [installer](../../installer/Setup.iss) reads `library_settings.discovery` and `subtitle_settings.enabled` to open its plugin tree with the app's settings, so a migration that moves or renames either column updates Setup too. |
| `disk_files`, `disk_numbers`; `contributions.data_source`, `library_settings.discovery` | Revision 11 adds them for [disk discovery](library/disk.md): a contribution's data source (`torrent` or `disk`), a disk file's volume, file ID and last write time as gozler reported them, the number the next new disk file takes (never used again, so a withdrawn file's kept facts never pass to another), and the option that switches discovery on. A `disk_files` row ends with its source file. Each source withdraws only contributions of its own data source. Revision 11 also added `locations.absent`; revision 12 drops it, because the engine's answer to `look` decides a torrent's lost file. Revision 11's `hidden_folders` held the folders the person hid; revision 13 replaces it with `library_folders`. |
| `withdrawn_disk_files` | Revision 12 adds it: the volume, file ID and number of each disk file that a left-out folder or switching discovery off withdrew, so cleanup keeps its identifications and the same file takes its number back when gozler reports it again ([withdrawn files](library/disk.md#withdrawn-files)). A row ends when its file returns. |
| `library_folders` | Revision 13 adds it: the person's [Library folders](library/disk.md#library-folders) choices, each a path and whether it is shown or left out. The migration moves every `hidden_folders` row in as left out and adds Windows', Program Files' and ProgramData's folders as left-out choices from `default_folders()`, a function the connection registers from `FolderChoices.Defaults`, because a migration's SQL cannot read Windows' known folders. |
| `provider_keys` | The person's own API key for a Library provider, protected for the Windows user. It replaces the key built into the release until the person removes it. A key that cannot be decrypted is removed, so the provider uses its built-in key again. |
| `subtitle_outputs` | Actual subtitle path, language, created/found ownership and supplier reference. These facts distinguish files the app created from files it merely found. |
| `subtitle_output_sources` | Associations of actual subtitle outputs with source files and the movie location they served. A failed move retains old ownership without claiming a subtitle at the new location. Deleting an output cascades its associations. |
| `subtitle_jobs` | Accepted work, evidence stage, retry, outcome and match history for an output/language. An extra subtitle's job holds its candidate reference, prefixed with the supplier as `subtitle_outputs.reference` is, so it downloads without searching again; the reference is valid only at the supplier that returned it. Cancellation stops work without erasing its history. Jobs and outputs are removed when no accepted source remains. |
| `subtitle_job_sources` | Accepted jobs' source files, independent of output ownership. Jobs and search history follow the movie even when a caption is missing, found-file discovery replaces its associations, or a created caption cannot move. Deleting a job cascades its associations. |
| `subtitle_scans` | Completed discovery stamps per source file and path, so an interrupted completion scan does not repeat the folders it finished and a displayed movie is inspected again only after its path or stamp changes. A movie whose scan was stopped or whose folder could not be read gets no row; the session remembers it in memory. Explicit rescan bypasses these. |

File identity uses the engine's addition identity and file index. Paths coalesce
current shared locations but do not resurrect removed identities. Membership
cleanup retains associations while a present origin's file list is pending;
absence from an incomplete read is not withdrawal. Explicit identifications,
successful file facts, subtitle ownership and accepted jobs are shared with
overlapping contributors before a departing contributor is pruned. A path alone
never recreates an association after its last source leaves.

`FileSources.ChangeFiles` runs every change of which files belong to a source,
for both data sources, in one order:

1. When a file can leave or move, the confirmed files at each location share
   what they hold, because the leaving file can hold the only copy of a match
   the person made.
2. The change is written, together with the source's confirmation or withdrawal.
3. When anything changed, empty locations are deleted. When a file can arrive,
   move or become confirmed, the files share again, so it takes over the
   choices at its location.
4. Cleanup runs last, because it deletes what no present file holds any more.

A second implementation of this order could prune a match before it is shared,
and nothing can restore it.

## Reconstructed state

| Temporary tables and views | Reason to exist |
| --- | --- |
| `file_reads` | The torrent source's current engine summary, including whether the engine downloaded any of the torrent's data, file-list confirmation and scheduling; it never holds the disk contribution. A reconnect clears confirmation; a command only schedules every list for another read while confirmed lists stay in use. Process-relative retry times never survive the connection. Every connection still reads every torrent's files in the background, because the summary stamp (save path, completion, settlement, size) cannot see a renamed file or one file finishing inside an incomplete torrent. |
| `present`, `received` | Transaction scratch sets for replacing complete origin and file lists without treating partial reads as deletion. |
| `shared_files` | Each sharing pass rebuilds this set of confirmed files at locations with at least two confirmed contributors. Rebuilding it alone never triggers cleanup. A rename also refreshes the filename evidence for an explicit choice on a confirmed file alone at its location. |
| `new_origins` | Present torrents missing from `known_torrents`. Source reconciliation adds them; the subtitle completion decision moves each one to `known_torrents`. |
| `disk_reads` | The disk contribution once this connection accepted an answer from gozler: its File confirmation. |
| `collected_files`, `pending_origins`, `current_files` | Shared membership and file-read readiness rules, including path settlement, for both data sources. A location that a torrent lists takes completion and readability from the torrents; one that only disk discovery lists is complete, and readable once confirmed unless it is a cloud placeholder. |
| `video_attempts`, `fact_attempts` | In-flight work and session failures/misses. A blocked video attempt names its required request; batch projection joins the current RequestPolicy hold instead of copying it. Reopening clears attempts; durable remote history belongs to RequestPolicy. Withdrawn locations are pruned. |
| `subtitle_languages` | Languages actually associated with a movie's current location, derived from ownership and current source facts. |
| `entry_identifications` | The identification that decides each Library entry: the latest explicit choice of its files, including Clear, else the latest provider match whose file still has the name it was matched under. Rows, details, Fetch metadata and video lookups read it, so they agree. Source reconciliation shares explicit choices among confirmed files only and does not read it. |
| `library_entries`, `library_rows`, `library_changes`, `library_matches` | Joined display/search data; the search snapshot, a copy of it that the connection builds when it opens; the entries the open transaction changed; and the current match set. A temporary trigger on each table whose rows decide what `library_entries` shows adds the entries of every written row to `library_changes` (`subtitle_outputs` reaches the view only through its cascade, and `file_reads`, `disk_reads` and `contributions` decide no shown column), and every transaction copies those entries into the snapshot before it commits. So a search never copies the catalogue, and a change to five entries writes five snapshot rows; confirming an unchanged list writes none. |

The former TEMP-only catalogue structurally excluded rows not supplied by the
current connection. Retaining last-known lists deliberately replaces that
guarantee: `collected_files` admits only current confirmation, `pending_origins`
protects unconfirmed associations during cleanup, and `current_files.readable`
requires current confirmation, completion and settled paths. Choices and
ownership shared across a location join only confirmed files, because a cached
file can still name a path its torrent has left. Display completion and
subtitle languages use cached files; they do not authorize file work.

Confirmation follows these rules:

- A reconnect clears it for every list. A torrent command does not: every list
  is read again in the background while confirmed lists stay in use, so metadata
  commands, subtitle work and file facts continue.
- A changed summary stamp, such as a move or a priority edit, clears
  confirmation for that torrent only, until its new list arrives.
- A failed or unusable read keeps whatever confirmation the list had and
  retries later.
- Confirming an identical list updates only `file_reads` and writes no search
  snapshot row.

Media bytes, transfer progress history, selection, scroll position, network
clients and active cancellation tokens do not belong in this database. No
reader changes behavior because a table happens to exist. No feature creates
or alters production tables during a query.

## Lifecycle and recovery

Startup constructs one Database and attaches its domain owners. The first use
initializes storage, then coherent source reconciliation establishes membership
before feature work becomes actionable. The first source list is a baseline,
even if empty, so a new database does not automatically search an old collection.
Subsequent unfinished additions remain eligible across a window restart.

Disconnect pauses engine-dependent work while cached search, inspection and local
Open remain available. Reconnection reconciles the complete summary before
publishing surviving cached rows. Successful reads replace one entire torrent
list per transaction; failed reads retain its cache without confirming it.
Unchanged confirmation only updates TEMP state and writes no search snapshot row.
Confirmed source removal and domain cleanup are one
transaction, whether enrichment and automatic subtitles are enabled or not.

Closing, deletion and connection replacement first stop and drain source,
Library and subtitle workers. Queued callbacks check their originating owner.
Window close also drains accepted settings saves before disposing those owners;
a refused close resumes feature synchronization.
The old Database is permanently disposed before a replacement is attached, so
late work cannot reopen the replacement file. Read-only recovery follows this
same path because reopening a connection discards every TEMP table. A failed
rollback also requires coordinated reopening; the unusable connection rejects
further operations and the original failure remains visible. A normal transient
failure retries through the existing owner; it does not secretly replace the
connection or clear saved decisions.

Incompatible or damaged storage, meaning a file of another schema version or
one that SQLite reports as damaged, remains untouched until the person confirms
deletion through the existing UI. Feature work pauses, and the failure surface
offers Delete database instead of Retry, because a retry cannot repair either
file. Deletion failure remains visible and retryable.
Successful deletion creates fresh owners through normal startup. Rebuilding a
search snapshot never requires deleting durable data.

Filesystem operations and SQLite cannot share one transaction. Subtitle saving
and moves retain the existing [best-effort file contract](subtitles/files.md#saving-and-following-the-movie):
a crash or database failure after a file operation can leave a file for later
discovery. Discovery does not guess created ownership or delete a found file.
Post-publication bookkeeping applies the same membership cleanup as source
reconciliation, so it cannot restore associations already withdrawn by the
engine's source list.
