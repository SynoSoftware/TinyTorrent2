# libtorrent and Windows dependencies

Part of the [engine contract](../engine.md). Read its shared state, edit and
persistence rules before changing this behavior.

This reference lists each behavior of libtorrent and Windows that the engine
relies on, where the engine relies on it, and why. The other references state
what the person sees. This one states the library and platform facts beneath
those rules. A changed library behavior breaks the engine without a compile
error, so this list is what a reviewer checks at an upgrade.

## Pin and recheck

The engine links the [SynoSoftware fork](../architecture.md#third-party-dependencies)
of libtorrent at the commit that `engine/src/Dependencies.ps1` pins. The
fork's [FORK.rst](../../../3rdParty/libtorrent/FORK.rst) describes each change
the fork makes. "Fork" in the Source column names the FORK.rst section;
"Stock" means upstream libtorrent behaves this way too.

The entries were checked against fork commit `a32bca7cd`: upstream release
v2.1.3 merged into the fork, and the fork's move mode for files the client
moved. When the pin differs from that commit, the list is not yet checked for
the pinned code.

- **At every pin change, recheck every entry** against the new source, and
  update the entries and the commit above in the same change. A behavior that
  changed is found before it ships: v2.1.3 reports a piece missing from the
  part file with `partfile_missing_piece`, where v2.1.2 reported a missing
  file, and the engine read that as a failure until it learned the new code.
- **Code that starts to rely on a new libtorrent or Windows behavior adds its
  entry in the same change**, because a fact that lives only in code is not
  rechecked at the next upgrade.

Engine files are in `engine/src/Engine` unless the entry names another folder.

## Storage that does not answer

| Behavior | Source | Engine owner | Why the engine relies on it |
| --- | --- | --- | --- |
| Windows reports an absent share or drive as `ERROR_BAD_NETPATH`, `ERROR_BAD_NET_NAME` or `ERROR_PATH_NOT_FOUND`, which Boost maps to a missing file. The fork reports a missing file as `ERROR_DEV_NOT_EXIST` when neither the save path nor its nearest existing parent answers. | Fork: Storage that does not answer | `Unreachable` (`engine/src/Paths.cpp`), `Problem::From` (`engine/src/Problem.cpp`) | A missing file counts as a file with no data only while its location answers. Otherwise a check finishes at 0% and the next checkpoint saves that over the real progress. |
| `lt::check_storage_root` decides whether a folder answers. It opens each folder, so it follows a link, and a link to a removed volume does not answer. | Fork: Storage that does not answer | `Reachable` (`engine/src/Paths.cpp`) | The engine and libtorrent use one rule, so they agree on a link whose target is gone. |
| libtorrent passes Windows' error code through in `system_category`, and its own and Boost's codes in `generic_category` and `lt::errors`. Since v2.1.3, a piece missing from the part file is `partfile_missing_piece`. | Stock | `Problem::From` (`engine/src/Problem.cpp`), `State::Retryable` (`Storage.cpp`) | The code decides the message and whether recovery waits for the location. Check at each pin change that libtorrent still reports each failure with a code these two functions list. |
| A check of resume data, or the setup of a recheck, that a disk error stops runs again when the error clears. A failed check of resume data keeps its pieces in resume data. A check that a disk error stops keeps its position, and a reloaded torrent continues after the pieces its resume data lists. | Fork: Storage that does not answer | `State::ReloadStorage`, `State::Rebuild` (`Storage.cpp`), `Torrent::ClearDiskError` (`engine/src/Torrent.cpp`) | A share that is absent at startup or during a check costs no full check and loses no progress. |
| When a write fails after its piece was hashed, the fork recounts file progress. A seed checks all its files when its error clears. | Fork: Storage that does not answer | `State::ContinueRename` (`Files.cpp`), through `file_progress` | A file is never reported complete and renamed while its data is missing. |
| `move_storage` with `reset_save_path` succeeds when the destination does not answer, because it moves no files. | Fork: Storage that does not answer | `State::StartAddition` (`Additions.cpp`) | An addition joins the list; its check then reports the error. |
| `file_error_alert` carries the error. A failed file priority job raises it instead of `file_prio_alert`. | Stock | `State::On(file_error_alert)` (`Alerts.cpp`) | It starts storage recovery, and it answers a priority edit that failed. |
| `clear_error` and unsetting `upload_mode` let a stopped torrent run again. | Stock | `Torrent::ClearDiskError` (`engine/src/Torrent.cpp`) | Recovery and Retry resume the torrent. |

## Disk work per drive

| Behavior | Source | Engine owner | Why the engine relies on it |
| --- | --- | --- | --- |
| Each drive letter or server has its own disk threads, write cache, file pool and tick thread. `max_queued_disk_bytes`, `checking_mem_usage`, `hashing_threads` and `file_pool_size` apply to each of them. | Fork: Disk work per drive | `State::RefreshPolicy` (`Policy.cpp`) | A share that hangs holds up only its own torrents, and each disk setting means the same on every drive. |
| The engine leaves `session_params::disk_io_constructor` unset, which gives the pread backend. | Stock | `State::Start` (`Session.cpp`) | Every fork change to disk work is in the pread backend. |
| `lt::storage_root_key` names the root of a path: the drive (`c:`) or the server (`\\server`). | Fork: Disk work per drive | `Locations::FollowLinks`, `Locations::RootOf` (`Locations.cpp`) | The engine keys its drive workers and drive turns the same way libtorrent keys its threads. |
| `add_torrent_params::root_key` and the `root_key` argument of `move_storage` name the root a storage runs on. | Fork: Roots that the client names | `State::AddRestored` (`Session.cpp`), `State::StartAddition` (`Additions.cpp`), `State::ReloadStorage` (`Storage.cpp`), `State::Shutdown` (`Shutdown.cpp`) | A storage starts on the root where its folder really is, so a NAS behind `C:\Media` holds up only its own torrents. |
| `torrent_handle::set_root_key` moves a storage's work to another root behind a fence. | Fork: Roots that the client names | `State::Rekey` (`Roots.cpp`) | A link that now points elsewhere moves its torrent's work to the right root. |

## Fences, reads and completion

| Behavior | Source | Engine owner | Why the engine relies on it |
| --- | --- | --- | --- |
| Through the native interface (`session::native_handle`, `torrent_handle::native_handle`), `disk_thread().async_release_files` on the session's context, followed by `submit_jobs`, calls back once the storage's disk jobs have ended. | Stock | `State::ReleaseStorage`, `State::ReleaseFiles` (`Files.cpp`) | It proves that disk work stopped before the engine changes files. Public flush alerts do not name the job they answer. |
| `disk_thread().async_read` reads a piece in 16 KiB blocks, including data in the part file. It reports an absent piece as `no_such_file_or_directory`, `file_too_short`, `asio::error::eof` or, since v2.1.3, `partfile_missing_piece`. | Stock | `State::ReadPiece` (`Files.cpp`) | A move that meets existing files reads the source's pieces. An absent piece is not a failure; any other error stops the move. |
| A skipped file's part of a piece it shares with wanted files goes to the part file only while no file has the skipped file's name when the storage starts or the file is skipped (`pread_storage::initialize`, `set_file_priority`). Otherwise libtorrent reads and writes that part in the file, and a read past the file's end fails with `file_too_short`. | Stock | `State::LostData` (`Storage.cpp`), `HeldReach` (`engine/src/Content.cpp`) | The look judges a skipped file that exists by the pieces it shares too, so a short one is lost and its pieces download again instead of stopping the torrent. |
| `flush_cache` posts a fresh `cache_flushed_alert`, and libtorrent posts that alert when the torrent's cached writes have reached the disk. | Stock | `State::ObserveCompletion`, `State::On(cache_flushed_alert)` (`Alerts.cpp`), `State::FinishFiles` (`Files.cpp`), `State::FinishMove`, `State::RecoverMoves` (`Move.cpp`) | A download is complete only when its data is on disk. A second acknowledgement replaces an alert that was lost. |
| `move_storage` with `reset_save_path_with_partfile` takes the new folder without checking the files there, and moves the part file that holds the pieces of skipped files. A failed part-file move fails the move and keeps the old folder. | Fork: A save path for files the client moved | `State::Move` (`Move.cpp`) | The engine moves the files itself, but only libtorrent knows where its part file is. Upstream's modes leave the part file behind or check every file at the destination. |
| A `storage_moved_alert` or `storage_moved_failed_alert` ends each `move_storage`, and `status(query_save_path)` shows `moving_storage` while one runs. | Stock | `State::On(storage_moved_alert)`, `State::On(storage_moved_failed_alert)` (`Additions.cpp`), `State::FinishMove` (`Move.cpp`) | The engine finishes an addition or a move on the alert, and reads the real folder when the alert was lost or late. |
| A paused check posts `torrent_paused_alert` only after its last read returns, also for a removed torrent that libtorrent still holds. When every remaining piece was already being read, the check completes instead: libtorrent posts no such alert, and only the torrent's state shows the end. | Stock | `State::On(torrent_paused_alert)`, `State::On(state_update_alert)` (`Alerts.cpp`) | It frees the check's drive turn. Freeing it earlier puts two jobs on one disk. |
| A torrent's pause runs `async_stop_torrent`, which flushes the storage's cached writes and closes its files, and posts `torrent_paused_alert` when that ends (`torrent::do_pause`). | Stock | `State::ContinueShutdown` (`Shutdown.cpp`) | Exit's final resume data matches the data on disk. Exit does not wait for a torrent that checks, recovers or has path work, because a check's pause waits for reads that a hung drive may never return. |
| The session's destructor waits for every disk thread, including a stalled check's reads. | Stock | `State::ContinueShutdown` (`Shutdown.cpp`) | Exit skips the teardown (`teardown_skipped`) while file work runs or a stalled check has reads left, so Exit ends in time. |

## Names and file completion

| Behavior | Source | Engine owner | Why the engine relies on it |
| --- | --- | --- | --- |
| `add_torrent_params::renamed_files` sets file names at addition, and resume data saves them. | Stock | `State::PrepareNames` (`Files.cpp`), `State::ReloadMove` (`Move.cpp`) | The `.!tt` suffix and moved names survive a restart and a reload. |
| `rename_file` whose old file is missing changes only libtorrent's mapping. The fork reports `ERROR_DEV_NOT_EXIST` instead when the location does not answer. `file_renamed_alert` or `file_rename_failed_alert` ends each call. | Stock, with fork: Storage that does not answer | `State::ContinueRename`, `State::On(file_renamed_alert)`, `State::On(file_rename_failed_alert)` (`Files.cpp`) | The engine gives a finished file its final name on the drive's worker first, then calls `rename_file`, which must then not fail. |
| `file_progress(piece_granularity)` counts only pieces that passed the hash check. | Stock | `State::ContinueRename`, `State::QueryFiles` (`Files.cpp`) | A file is complete before it takes its final name. |
| `file_completed_alert` names each file that completes. | Stock | `State::On(file_completed_alert)` (`Files.cpp`) | It starts the rename to the final name. |

## Checks, choices and saving

| Behavior | Source | Engine owner | Why the engine relies on it |
| --- | --- | --- | --- |
| `force_recheck` starts a check from the first piece. libtorrent ignores it while it checks resume data. | Stock | `State::Recheck` (`Commands.cpp`) | Verify waits for a running check of resume data instead of being lost. |
| `torrent_checked_alert` ends each check. | Stock | `State::On(torrent_checked_alert)` (`Alerts.cpp`) | The engine learns that the check ended and raises first and last pieces again. |
| `no_verify_files` with the pieces the engine supplies skips the check once. | Stock | `State::ReloadMove` (`Move.cpp`), `State::Rebuild` (`Storage.cpp`) | A moved torrent whose pieces the engine verified needs no full check. |
| The add flags `paused`, `duplicate_is_error` and `default_dont_download`, without `auto_managed`, add a torrent that neither runs nor downloads until the engine says so. Clearing `have_pieces`, `seed_mode` and `no_verify_files` forces a check. | Stock | `State::Guard` (`Additions.cpp`), `State::Start` (`Session.cpp`) | Restore and addition cause no check or download the person did not ask for, and a torrent whose folder changed is checked there. |
| An addition of a torrent that the session already has fails with `lt::errors::duplicate_torrent`. | Stock | `State::AddRestored`, `State::MarkConflict` (`Session.cpp`) | The engine reports a duplicate instead of a failure. |
| `prioritize_files` applies file choices, and `file_prio_alert` confirms them. A skipped file's pieces stay in the part file. | Stock | `Torrent::ApplyPriorities` (`Torrent.cpp`), `State::On(file_prio_alert)` (`Alerts.cpp`) | File choices apply without a lost answer, and a skipped file keeps the data it shares with wanted files. |
| `save_resume_data` with `save_info_dict`, the dirty flags and `if_counters_changed` answers `resume_data_not_modified` when nothing changed. | Stock | `Torrent::Checkpoint` (`engine/src/Torrent.cpp`), `State::On(save_resume_data_failed_alert)` (`Checkpoints.cpp`) | Checkpoints write only resume files that changed. |
| `write_resume_data` packs eight pieces into a byte, and `read_resume_data` rounds the list up to whole bytes. A list shorter than the torrent continues the check at its end. | Stock | `State::WriteResume` (`Checkpoints.cpp`), `Torrent::ContinuesCheck` (`Torrent.cpp`) | A check that Exit, a pause or an error stopped continues after the next start. The engine cuts a short list down to a multiple of 8 pieces, so the check reads up to 7 pieces again and never skips one. `State::Start` (`Session.cpp`) drops 8 more, because version 0.9.9.4 and earlier saved the list uncut. A change here would skip pieces without an error. |

## Removal

| Behavior | Source | Engine owner | Why the engine relies on it |
| --- | --- | --- | --- |
| `remove_torrent` with `delete_partfile` deletes libtorrent's part file, and only that. | Stock | `State::RemoveHandles` (`Removal.cpp`) | Delete files removes the part file too. Only libtorrent knows where the part file is and holds it open; the engine deletes the payload. |
| `torrent_deleted_alert`, `torrent_delete_failed_alert` and `torrent_removed_alert` say that libtorrent let go of a torrent's files. `torrent_delete_failed_alert` comes without an error for a torrent that has no storage, such as a magnet without metadata. | Stock | `State::On(torrent_deleted_alert)`, `State::On(torrent_delete_failed_alert)`, `State::On(torrent_removed_alert)` (`Removal.cpp`) | A deletion starts only after libtorrent stopped using the files, and a torrent without files ends with no notice. |

## Session settings

The [libtorrent settings](settings.md#libtorrent-settings) list the defaults
that the engine changes for the person. These three serve the engine itself:

| Behavior | Source | Engine owner | Why the engine relies on it |
| --- | --- | --- | --- |
| `stop_tracker_timeout` is 1 second. | Stock | `State::Start` (`Session.cpp`) | The teardown at Exit waits for trackers at most this long, within Exit's 10 seconds. |
| `metadata_token_limit` is the preview's limit. | Stock | `State::Start` (`Session.cpp`) | A large torrent that the next start adds again from its hashes is not refused for its size. |
| `alert_mask` is `error`, `storage`, `status` and `file_progress`. | Stock | `State::Start` (`Session.cpp`) | The alerts in this reference arrive only in these categories. |

## Windows file calls

| Behavior | Source | Engine owner | Why the engine relies on it |
| --- | --- | --- | --- |
| Windows opens a path longer than `MAX_PATH` (260 characters) only with the `\\?\` prefix, or `\\?\UNC\` for a network path, because the engine has no `longPathAware` manifest. Every Windows call on a torrent's file or folder, and on the folder `Usable` (`engine/src/Paths.cpp`) probes, passes its path through `Payload::Extended`. libtorrent adds the same prefix to its own paths, on drives and, in the fork, on shares. | Fork: Long paths on network shares | `Payload::Extended` (`engine/inc/Payload.h`) | libtorrent creates paths longer than 260 characters. Without the prefix, the engine could not move, rename, mark or delete those files. |
| `CopyFile2` with `COPY_FILE_FAIL_IF_EXISTS` refuses a file that exists, also one that another program creates during the copy. `COPY_FILE_COPY_SYMLINK` copies a link as a link. `CopyFile2` copies alternate data streams. | Windows | `Payload::Move` (`engine/src/Payload.cpp`) | A move never replaces a file. A link that the torrent declares is not replaced by a copy of data the torrent does not own. The internet-zone mark stays on moved files. |
| `CopyFile2` gives the copy its source's attributes. Opening a read-only file with `GENERIC_WRITE`, which `FlushFileBuffers` needs, fails with `ERROR_ACCESS_DENIED`; a handle opened before the attribute is set keeps its access. | Observed, 24 December 2026 | `Flush`, `Placement::Continue` (`engine/src/Payload.cpp`) | A read-only file moves to another volume, and its copy is on the disk before it takes its final name. |
| `GetFileInformationByHandleEx` with `FileIdInfo` can fail on a network share that answers `FileStandardInfo` and `FileBasicInfo` for the same file, for example with `ERROR_INVALID_PARAMETER`. | Observed, 21 December 2026 | `See` (`engine/src/Record.cpp`) | A file on such a share still gets a record of its size and time, without an ID. |
| `MoveFileExW` without `MOVEFILE_REPLACE_EXISTING` fails when the target exists. | Windows | `State::ContinueRename` (`Files.cpp`), `State::GiveBack` (`Returns.cpp`), `Payload::Move` (`engine/src/Payload.cpp`) | A rename to the final name, a give-back or a move on one volume never replaces a file of that name. |
| `IFileOperation` with `FOF_NOERRORUI` and without `FOFX_EARLYFAILURE` continues after an item that fails, and reports the failure through `GetAnyOperationsAborted`. | Windows | `Recycle` (`Removal.cpp`) | One file that Windows cannot recycle does not keep the torrent's other files on disk, and the person still learns that a file stayed. |
| `HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\{volume GUID}` holds each fixed volume's Recycle Bin settings: `MaxCapacity`, the bin's size in megabytes, and `NukeOnDelete`, 1 when the bin is turned off. Explorer may write a volume's key only when its Recycle Bin is first used, so a fixed volume without the key counts as one with a Recycle Bin of 5% of the volume, the smallest default size assumed; a removable volume, such as a USB stick, has none. Windows destroys a file larger than the bin instead of recycling it. The policy `NoRecycleFiles` = 1 under `HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Policies\Explorer` turns the Recycle Bin off on every volume. Microsoft documents the policy, not the `BitBucket` values; Explorer has used them since Windows Vista, and they were read on Windows 11 on 6 December 2026. | Windows | `RecycleBin::Of` (`engine/src/RecycleBin.cpp`) | `IFileOperation` with `FOF_NOCONFIRMATION` destroys, without asking, a file that the Recycle Bin cannot take. The engine keeps those files, or deletes them permanently itself when the person asked, and tells the person before, so it must know which files they are. If Windows moves these values, a file on a volume with a Recycle Bin is treated as one that cannot be recycled, as the dialog then says. |
