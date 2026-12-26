#pragma once

#include "Completion.h"
#include "Content.h"
#include "Control.h"
#include "Engine.h"
#include "Enums.h"
#include "Facts.h"
#include "Problem.h"
#include "Record.h"
#include "SpeedHistory.h"
#include "View.h"
#include <libtorrent/add_torrent_params.hpp>
#include <libtorrent/announce_entry.hpp>
#include <libtorrent/file_storage.hpp>
#include <libtorrent/torrent_handle.hpp>
#include <libtorrent/torrent_status.hpp>
#include <chrono>
#include <cstdint>
#include <filesystem>
#include <functional>
#include <future>
#include <map>
#include <memory>
#include <optional>
#include <set>
#include <string>
#include <vector>

namespace tt
{
struct FileNames
{
    std::shared_ptr<lt::torrent_info const> metadata;
    lt::renamed_files mappings;
};

// A move that waits for busy files or its drives: one the person asked for,
// the move to the final folder, or a follow. The torrents of one request
// share its turn, their place among the jobs that wait for drives.
struct WaitingMove
{
    std::string destination;
    std::uint64_t turn = 0;
    // Why the move waits, which the row and a toast name: another torrent
    // whose folder overlaps the destination still acquires its metadata, or
    // the give-back of the torrent's cut move, which the move waits for,
    // failed.
    std::optional<Problem> refusal;
    // A busy drive can temporarily replace the metadata wait on the row.
    // The same move still announces missing metadata only once.
    bool metadataNotified = false;
    // The failure of the engine's own move to the final folder waits for the
    // minute check instead of the person.
    MoveCause cause = MoveCause::Person;
    // A follow to a folder that gozler found on another drive, which the
    // engine chose by itself, so a notice names it once the follow is saved.
    bool announced = false;
    MoveMode mode = MoveMode::Files;
};

// What a waiting check or move waits for: a drive, named by the letter or
// server of the job's own folder, and the torrent whose running job uses it;
// or, for a move whose drives are free, the name of the torrent whose file
// work it waits for.
struct DriveWait
{
    std::string drive;
    std::string holderId;
    std::string files;
    // The work waits for the person to continue or abandon it, not for a drive.
    bool answer = false;
};

// A running job's progress at the last drive pass, and when the pass saw it
// change, so a job that stops making progress gives up.
struct Pulse
{
    std::uint64_t done = 0;
    std::chrono::steady_clock::time_point changed;
};

// What a resume file says of the torrent's pieces: the share it has, and the
// progress. An unfinished check's progress is the share of the pieces that it
// has read, as libtorrent reports it.
struct SavedProgress
{
    float had = 0;
    float progress = 0;

    static std::optional<SavedProgress> Of(lt::add_torrent_params const& params);
};

// A check's place among the jobs that use drives, and its progress while the
// drive pass lets it run. A check that does not run waits for its drive.
struct CheckTurn
{
    std::uint64_t turn = 0;
    std::optional<Pulse> running;
};

// A torrent in the list: its libtorrent handle, the facts the document saves
// about it, and what the engine knows about its errors and checkpoints.
struct Torrent
{
    using WorkQuery = std::function<std::optional<tt::PathWork>(std::string const&)>;

    Torrent(std::string torrentId, WorkQuery work);

    // A torrent that libtorrent does not hold yet: the parameters to add it
    // from, and why libtorrent refused the last add of them. RestorePending
    // adds it once its folder's lookup answers and no other torrent holds
    // its identity; after a refusal, only once the person's Retry, Start or
    // Force clears it.
    struct Waiting
    {
        lt::add_torrent_params params;
        std::optional<Problem> refusal;
    };

    std::string torrentId;
    // Valid exactly while `waiting` is empty; only Attach and WaitForAdd
    // change either.
    lt::torrent_handle handle;
    // The root whose disk threads serve the handle's storage, as the engine
    // last gave it to libtorrent at the add, a move or Rekey. Work is keyed
    // by the root of whoever does its I/O: work on libtorrent's threads,
    // such as a check, by this key, and the engine's own calls on real paths
    // by the RootOf key of their folder.
    struct StorageRoot
    {
        // The RootOf key that libtorrent got.
        std::string key;
        // The NoticeRoot of the folder then. The torrent's location notice
        // and root probe name it.
        std::string notice;
        // When Rekey found the folder on another root. libtorrent moves the
        // storage only once its jobs on this root have returned, so Rekey
        // moves it once this root answers a probe that started after then.
        std::optional<std::chrono::steady_clock::time_point> left;
    };
    StorageRoot storageRoot;
    Facts facts;
    std::optional<Waiting> waiting;
    std::optional<FileNames> names;
    std::string comment;
    std::string creator;
    std::int64_t created = 0;
    // The add/resume list applies until the person chooses a replacement.
    std::vector<lt::announce_entry> sourceTrackers;
    lt::torrent_status status;
    lt::time_point statusAt{};
    QueueReport queueReport = QueueReport::Reported;
    SpeedHistory history;
    CheckpointPhase checkpointPhase = CheckpointPhase::Idle;
    std::optional<lt::add_torrent_params> pendingCheckpoint;
    bool unsaved = true;
    std::chrono::steady_clock::time_point retryAt{};
    std::int64_t savedUploaded = 0;
    // Shown in the row: libtorrent reports no progress until it has checked
    // the resume file, which waits while the drive or share does not answer,
    // and a check that continues reports none until it has read its next piece.
    std::optional<SavedProgress> savedProgress;
    std::optional<Problem> checkpointError;
    std::optional<Problem> hashError;
    std::string conflict;
    lt::error_code diskError;
    lt::time_point diskClearedAt{};
    Control control;
    // libtorrent's fence after the last release of the files that the engine
    // asked for. The engine thread polls it, so no worker waits on it.
    std::shared_future<void> released;
    std::optional<Problem> notifiedError;
    NamePhase namePhase = NamePhase::Pending;
    // The metadata of a magnet arrived after its add and its names are not
    // chosen yet, so none of its files holds data from this torrent.
    bool metadataArrived = false;
    std::optional<Problem> nameError;
    // Verification and file choices that wait until the files are not busy.
    bool needsRecheck = false;
    bool prioritiesPending = false;
    // The skip patterns match every file and the person has chosen none, so
    // ApplyIntent stops the torrent whatever its intent.
    bool nothingWanted = false;
    // The pieces that its last add claimed, kept while the engine holds the
    // torrent until libtorrent has judged them, and after a rejection until
    // the look and the reload. libtorrent discards rejected pieces, so these
    // show which files held data. A checkpoint saves them and a reload
    // builds from them meanwhile. The restore of a torrent marked for
    // verification keeps the pieces it clears, which its add does not claim.
    std::optional<lt::typed_bitfield<lt::piece_index_t>> kept;
    LookPhase look = LookPhase::Idle;
    // A look whose folder did not answer starts again at `lookAt`.
    std::chrono::steady_clock::time_point lookAt{};
    // The person's answer that ends a storage failure, while it waits for a
    // look: libtorrent's check after the error clears must find the lost
    // files in the question.
    std::optional<FailureAnswer> answering;
    // The records of its finished files. The records pass takes those that
    // are missing, and SaveRecords writes the records file after a change.
    Records records;
    PassPhase recording = PassPhase::Idle;
    bool recordsUnsaved = false;
    std::chrono::steady_clock::time_point recordsSaved{};
    // The search for the files of its question, which runs after files
    // join it and at each start. It ends in a follow, in files that are back
    // in their place, or in nothing. A search that waits for gozler's index
    // starts again at `searchAt`.
    PassPhase search = PassPhase::Idle;
    std::chrono::steady_clock::time_point searchAt{};
    // The question's `joins` when a search last settled it. A search of the
    // same question again, as a look asks for, keeps its notice.
    std::optional<std::uint64_t> searched;
    // Files of the question that the last search found back in their place
    // and proven. The reload gives their pieces back and saves them as found.
    std::set<lt::file_index_t> returned;
    // The person's answer for the question's files, while it waits for the
    // search that runs before it applies: a file that is back is used, not
    // downloaded again. It applies to `files`, the question when the engine
    // accepted it, as far as they are still in it.
    struct Answer
    {
        MissingAnswer choice = MissingAnswer::Redownload;
        std::set<lt::file_index_t> files;
    };
    std::optional<Answer> answer;
    // The folder of a follow that failed or was refused. The search does not
    // follow there again while the engine runs, so the person's answer
    // applies instead of the same follow failing again.
    std::optional<std::string> failedFollow;
    std::optional<WaitingMove> waitingMove;
    // The kind of its work that the last end left unfinished, while that work
    // waits for the person to continue or abandon it: a move, which leaves
    // the torrent where it is, or a check, which the engine holds.
    std::optional<TaskKind> unfinished;
    // The check that libtorrent started keeps its turn, also while Pause all
    // lasts, until it ends or the person stops it.
    std::optional<CheckTurn> checkTurn;
    // Whether libtorrent may still read the files for this torrent's check:
    // from a status that shows the check running until libtorrent reports
    // that its paused check has no read left, or until the check ends.
    CheckReads checkReads = CheckReads::None;
    // Since when its check's reads remain while the check does not run, as
    // after a stop or a removal; nothing otherwise.
    std::optional<std::chrono::steady_clock::time_point> readsSince;
    std::set<lt::file_index_t> completedFiles;
    bool filesPending = false;
    // The files whose rename_file request waits for its alert.
    std::set<lt::file_index_t> renaming;
    // The finished files whose Zone.Identifier stream the running mark job
    // writes; empty while none runs.
    std::set<lt::file_index_t> marking;
    std::chrono::steady_clock::time_point renameAt{};
    // The torrent stays paused while Flushing.
    CacheWrite cacheWrite = CacheWrite::Pending;
    Completion completion;
    // The bytes libtorrent had checked at the last status sample, and
    // nothing while it does not check the files.
    std::optional<std::uint64_t> checked;
    std::function<void(Outcome)> priorityCompletion;
    bool piecesPending = false;
    // Reads the operation owner; its lifetime, rather than a second flag,
    // determines when the torrent's paths are busy.
    std::optional<tt::PathWork> PathWork() const;
    // The last move's failure. While the engine's own move to the final
    // folder waits for the minute check, it is that failure's cause.
    std::optional<Problem> moveError;
    // Rises with each reply to a command that changes the torrent, and when
    // its metadata arrives, so no detail queried before then is shown.
    std::uint64_t generation = 0;
    // The generation at which each outstanding detail query was sent. An
    // answer carries only its torrent, so one query of each kind is
    // outstanding at a time and the record stays until its answer arrives.
    std::map<DetailKind, std::uint64_t> queries;

    std::string Name() const;
    // The name for the torrent's `hashes`, for a caller that already holds them.
    std::string Name(std::vector<std::string> const& hashes) const;
    // Every hash the torrent is known by: its own and those the document saved.
    std::vector<std::string> Hashes() const;
    std::string Folder() const;
    // Calls `visit` with the path of each file that is not padding, and the
    // file's layout and index: where libtorrent stores it, or with `logical`
    // where the layout puts it. Nothing until its metadata, and with it its
    // stored names, is known.
    void VisitPaths(bool logical,
        std::function<void(std::string, lt::file_storage const&, lt::file_index_t)> const& visit) const;
    std::vector<std::filesystem::path> Paths(bool logical = false) const;
    // The folders its files can lie in: its save folder, and the destination
    // of the move its marker records.
    std::vector<std::string> Folders() const;
    // The first part of each of Paths(logical), as Tops gives them.
    std::vector<std::string> Tops(bool logical = false) const;
    std::optional<Problem> Error() const;
    std::optional<Problem> StorageProblem() const;
    // A storage failure, a failed move to the final folder or an alias
    // conflict stopped the torrent, or libtorrent did not add it.
    bool NeedsPerson() const;
    std::optional<Problem> Diagnose() const;
    // A move waits for its turn, or for the person's answer about the work
    // that the last end left unfinished, with no problem that delays it.
    bool MoveWaits() const;
    // Its row shows its path work as Moving. A give-back that waits for its
    // root or for the person keeps the files, but the person's waiting Move
    // shows why it does not start.
    bool ShowsPathWork() const;
    // The torrent's own files are being prepared, renamed, moved or marked.
    bool FileWork() const;
    // The torrent's file names are being prepared, renamed or marked, apart
    // from its path work.
    bool NameWork() const;
    // File work, or a storage release or reload, uses the torrent's files.
    bool FilesBusy() const;
    // New work on the torrent's files waits: the torrent waits for its add,
    // storage recovery owns its files, other work uses them, or a look is
    // wanted or runs, so a check waits for it. Renames
    // also wait while a stop holds the torrent, because a stop keeps the
    // torrent off its folder; name preparation does not, because names
    // chosen at last end a stop they caused.
    bool WorkWaits() const;
    bool MoveBlocked() const;
    // The person's Start, Stop, Verify or Retry, or the removal, answers a
    // move problem. One that left no interrupted move clears, because its
    // files are where they were.
    void AnswerMoveProblem();
    // The person's Start, Force or Retry clears the conflict and the failed
    // add, as part of the engine's Answer.
    void Retry();
    // libtorrent holds the torrent now, through `added` on `root`.
    void Attach(lt::torrent_handle added, StorageRoot root);
    // libtorrent no longer holds the torrent, which waits to be added from
    // `params`.
    void WaitForAdd(lt::add_torrent_params params);
    // The engine keeps it paused for its own work, whatever the person chose:
    // a conflict, a move, the write before a rename, a check that waits for
    // its drive or for the person's answer, its storage control, names
    // that wait for preparation once it has `hasMetadata`, or the hold at an
    // add while the engine keeps its pieces.
    bool IsHeld(bool hasMetadata) const;
    // The engine holds its check, because another job uses its drive.
    bool CheckWaits() const;
    // libtorrent runs its check, or continues it after the add from the end of
    // a list of pieces that is shorter than the torrent. A list as long as the
    // torrent holds older claims, which a Verify must not trust.
    bool ContinuesCheck() const;
    // Its check starts once the person resumes the torrent. The start forgets
    // every piece, and libtorrent reads no file of a paused torrent. The saved
    // mark `verifyFiles` keeps the check meanwhile, so it is no task.
    bool CheckAwaitsResume() const;
    // Its current file names are read, or it has no metadata to name files.
    bool NamesKnown() const;
    // It is not in libtorrent yet and RestorePending adds it by itself, as at
    // the start until its folder's lookup answers: libtorrent did not refuse
    // it, and no alias identity conflicts with it. Its commands wait for the
    // add, or reply `starting` where only libtorrent holds the answer.
    bool AwaitsAdd() const;
    // It waits to be added while another torrent holds its identity, so its
    // commands reply `alias_conflict`. One that libtorrent refused waits for
    // the person's Retry instead, and its commands act on its saved
    // parameters as for one that waits for its add.
    bool HeldByAlias() const;
    // Its metadata: the saved one while it is not in libtorrent, otherwise
    // libtorrent's, through a call to libtorrent's thread. Nothing for a
    // magnet that has none yet.
    std::shared_ptr<lt::torrent_info const> Metadata() const;
    // libtorrent checks its files now, as the last status reports.
    bool ChecksFiles(bool sessionPaused) const;
    // The seeding limits can stop it: it has finished, it is not stopped, and
    // the person did not start it again after it finished.
    bool SeedLimited() const;
    // libtorrent calls it finished and it has no question. The final move,
    // the Completed toast and status, the check of a finished download and
    // the row's `complete` read this one answer; the seed limits and the
    // storage control keep libtorrent's, which measures transfer.
    bool Done() const;
    Status Classify(bool sessionPaused) const;
    // The status without a move that runs or waits.
    Status ClassifyTransfer(bool sessionPaused) const;
    bool IsChanged() const;
    // Takes the newest status, and remembers when it shows new payload.
    void Update(lt::torrent_status latest, lt::time_point at);
    // The bytes of the question's files; 0 until the metadata is known.
    std::int64_t MissingSize() const;
    // `shown` is the torrent's Classify. `queue` is the torrent's place in the
    // download queue, or -1 outside it. `moveProgress` replaces the progress
    // while the torrent's files move. `retry` offers the person's Retry.
    Json Row(Status shown, int queue, std::optional<double> moveProgress, DriveWait const& wait,
        bool retry) const;
    // The priority each file downloads with: the saved choice, or the
    // default with the skip patterns applied while none is saved. Every file
    // is skipped without metadata.
    std::vector<lt::download_priority_t> ChosenPriorities(
        std::shared_ptr<lt::torrent_info const> const& metadata) const;
    // The masks that ChosenPriority applies: those of the skip patterns while
    // no choice is saved, and otherwise none.
    std::vector<std::wstring> ChoiceMasks() const;
    // One file's entry of ChosenPriorities, so a page of files reads only its
    // own. `masks` is ChoiceMasks.
    lt::download_priority_t ChosenPriority(lt::file_storage const& files, lt::file_index_t index,
        std::vector<std::wstring> const& masks) const;
    std::vector<lt::announce_entry> const& Trackers() const;
    void ApplyIntent();
    // Gives libtorrent the file priorities the person saved, and starts a
    // torrent that was stopped only because it wanted no file.
    void ApplyPriorities();
    // Clears libtorrent's error and upload mode, and the copies of them that
    // the engine holds.
    void ClearDiskError();
    // libtorrent sets piece priorities again from the file priorities each
    // time those change, so this runs again after each change settles.
    void PrioritizePieces(std::vector<lt::download_priority_t> const& priorities) const;
    void Checkpoint(bool force);
private:
    WorkQuery work_;
};

// Asks for a records pass or a search; see PassPhase.
void Request(PassPhase& pass);
}
