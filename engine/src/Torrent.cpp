#include "Torrent.h"
#include <libtorrent/torrent_info.hpp>
#include <algorithm>
#include <utility>

namespace tt
{
namespace
{
// The changes since the last checkpoint that make a new one worth writing.
constexpr lt::resume_data_flags_t dirty = lt::torrent_handle::if_download_progress |
    lt::torrent_handle::if_config_changed | lt::torrent_handle::if_state_changed |
    lt::torrent_handle::if_metadata_changed;

char const* ToString(Status status)
{
    switch (status)
    {
    case Status::Moving: return "moving";
    case Status::Error: return "error";
    case Status::Paused: return "paused";
    case Status::Stopped: return "stopped";
    case Status::AllPaused: return "all_paused";
    case Status::Checking: return "checking";
    case Status::WaitingCheck: return "waiting_check";
    case Status::WaitingMove: return "waiting_move";
    case Status::Metadata: return "metadata";
    case Status::Queued: return "queued";
    case Status::Seeding: return "seeding";
    case Status::FilesMissing: return "files_missing";
    case Status::Downloading: return "downloading";
    }
    return "";
}
}

void Request(PassPhase& pass)
{
    if (pass == PassPhase::Idle)
        pass = PassPhase::Wanted;
    else if (pass == PassPhase::Running)
        pass = PassPhase::Again;
}

void Torrent::VisitPaths(bool logical,
    std::function<void(std::string, lt::file_storage const&, lt::file_index_t)> const& visit) const
{
    auto metadata = waiting ? waiting->params.ti : names ? names->metadata : nullptr;
    if (logical && !waiting)
        metadata = handle.torrent_file();
    if (!metadata)
    {
        return;
    }
    auto const& layout = metadata->layout();
    if (logical)
    {
        VisitContent(layout, facts.layout, [&visit, &layout](lt::file_index_t index, std::string path)
            { visit(std::move(path), layout, index); });
        return;
    }
    lt::renamed_files restored;
    if (waiting)
        restored.import_filenames(layout, waiting->params.renamed_files);
    lt::filenames files(layout, waiting ? restored : names->mappings);
    for (auto index : files.file_range())
    {
        if (!layout.pad_file_at(index))
        {
            visit(files.file_path(index), layout, index);
        }
    }
}

std::vector<std::filesystem::path> Torrent::Paths(bool logical) const
{
    std::vector<std::filesystem::path> paths;
    VisitPaths(logical, [&paths](std::string path, auto const&, auto) { paths.push_back(Wide(path)); });
    return paths;
}

Torrent::Torrent(std::string torrentId, WorkQuery work) : torrentId(std::move(torrentId)), work_(std::move(work))
{
}

std::optional<tt::PathWork> Torrent::PathWork() const
{
    return work_(torrentId);
}

std::string Torrent::Name() const
{
    return Name(Hashes());
}

std::string Torrent::Name(std::vector<std::string> const& hashes) const
{
    return tt::Name(status.name, hashes);
}

std::vector<std::string> Torrent::Hashes() const
{
    auto hashes = tt::Hashes(status.info_hashes);
    for (auto const& hash : facts.hashes)
    {
        if (std::find(hashes.begin(), hashes.end(), hash) == hashes.end())
        {
            hashes.push_back(hash);
        }
    }
    return hashes;
}

// The folder that holds the torrent's files: its save path, or the top
// folder that all its files share.
std::string Torrent::Folder() const
{
    std::filesystem::path folder = Wide(facts.savePath);
    auto metadata = Metadata();
    if (!metadata)
        return Utf8(folder.wstring());
    std::optional<std::filesystem::path> first;
    bool multiple = false;
    // The files share no top folder.
    bool apart = false;
    VisitContent(metadata->layout(), facts.layout, [&](lt::file_index_t, std::string const& name)
    {
        auto path = std::filesystem::path(Wide(name));
        if (!first)
        {
            first = std::move(path);
            return true;
        }
        multiple = true;
        apart = !first->has_parent_path() || *path.begin() != *first->begin();
        return !apart;
    });
    if (first && !apart)
        folder = multiple ? folder / *first->begin() : (folder / *first).parent_path();
    return Utf8(folder.wstring());
}

std::vector<std::string> Torrent::Tops(bool logical) const
{
    return tt::Tops([this, logical](auto const& visit)
        { VisitPaths(logical, [&visit](std::string path, auto const&, auto) { visit(std::move(path)); }); });
}

// The problem that stops the torrent, if any. libtorrent switches a torrent
// to upload mode when a disk write fails, so a torrent that still downloads
// stops there.
std::optional<Problem> Torrent::Error() const
{
    if (moveError)
    {
        return moveError;
    }
    if (waitingMove && waitingMove->refusal)
        return waitingMove->refusal;
    if (waiting && waiting->refusal)
        return waiting->refusal;
    if (control.Cause() || nameError)
        return StorageProblem();
    // A waiting move the person asked for replaces the interrupted one.
    if (!PathWork() && !waitingMove && facts.marker)
    {
        return Problem{unfinished ? ProblemKind::MoveUnfinished : ProblemKind::MoveInterrupted,
            facts.marker->destination};
    }
    if (!conflict.empty())
    {
        return Problem{ProblemKind::AliasConflict, conflict};
    }
    return StorageProblem();
}

std::optional<Problem> Torrent::StorageProblem() const
{
    if (auto cause = control.Cause())
        return cause;
    if (nameError)
        return nameError;
    if (status.errc)
    {
        return Problem::From(status.errc);
    }
    if (diskError)
    {
        return Problem::From(diskError);
    }
    if (bool(status.flags & lt::torrent_flags::upload_mode) && !status.is_seeding)
    {
        return Problem{ProblemKind::TorrentError};
    }
    return std::nullopt;
}

// A row shows one problem: the first of these that applies.
std::optional<Problem> Torrent::Diagnose() const
{
    if (auto error = Error())
    {
        return error;
    }
    if (hashError)
    {
        return hashError;
    }
    return checkpointError;
}

bool Torrent::NeedsPerson() const
{
    // libtorrent's error for an alias conflict belongs to the conflict, not
    // to the storage control, and waits for the person too.
    return control.NeedsPerson() || (waiting && waiting->refusal) || (!conflict.empty() && status.errc);
}

bool Torrent::MoveWaits() const
{
    return !PathWork() && (waitingMove || unfinished == TaskKind::Move) && !Error();
}

bool Torrent::ShowsPathWork() const
{
    auto work = PathWork();
    return work && !(work == tt::PathWork::Abandon && (moveError || (waitingMove && waitingMove->refusal)));
}

bool Torrent::FileWork() const
{
    return PathWork() || NameWork();
}

bool Torrent::NameWork() const
{
    return namePhase == NamePhase::Preparing || namePhase == NamePhase::Recovering || !renaming.empty() ||
        !marking.empty();
}

bool Torrent::FilesBusy() const
{
    return control.Busy() || FileWork();
}

bool Torrent::WorkWaits() const
{
    return waiting || control.Recovers() || FileWork() || look == LookPhase::Wanted || look == LookPhase::Running;
}

bool Torrent::IsHeld(bool hasMetadata) const
{
    // A stopped torrent that stayed auto-managed would leave upload mode by
    // itself every few minutes and fail its writes again.
    return control.Holds() || !conflict.empty() || PathWork() || facts.marker || cacheWrite == CacheWrite::Flushing ||
        CheckWaits() || unfinished == TaskKind::Check || (hasMetadata && namePhase != NamePhase::Ready) || kept;
}

bool Torrent::CheckWaits() const
{
    return checkTurn && !checkTurn->running;
}

bool Torrent::ContinuesCheck() const
{
    auto const* claimed = waiting ? &waiting->params.have_pieces : kept ? &*kept : nullptr;
    if (!claimed)
        return status.state == lt::torrent_status::checking_files;
    auto metadata = Metadata();
    return metadata && !claimed->empty() && claimed->size() < metadata->num_pieces();
}

bool Torrent::CheckAwaitsResume() const
{
    return needsRecheck && facts.verifyFiles && facts.intent == Intent::Paused;
}

bool Torrent::NamesKnown() const
{
    return namePhase != NamePhase::Recovering && (waiting || !handle.torrent_file() || names);
}

std::vector<std::string> Torrent::Folders() const
{
    std::vector<std::string> folders{facts.savePath};
    if (facts.marker)
        folders.push_back(facts.marker->destination);
    return folders;
}

bool Torrent::HeldByAlias() const
{
    return waiting && !conflict.empty();
}

void Torrent::Attach(lt::torrent_handle added, StorageRoot root)
{
    handle = std::move(added);
    storageRoot = std::move(root);
    waiting.reset();
}

void Torrent::WaitForAdd(lt::add_torrent_params params)
{
    handle = {};
    waiting = Waiting{std::move(params)};
}

bool Torrent::AwaitsAdd() const
{
    return waiting && !waiting->refusal && conflict.empty();
}

std::shared_ptr<lt::torrent_info const> Torrent::Metadata() const
{
    return waiting ? waiting->params.ti : handle.torrent_file();
}

bool Torrent::ChecksFiles(bool sessionPaused) const
{
    return !sessionPaused && status.state == lt::torrent_status::checking_files &&
        !(status.flags & lt::torrent_flags::paused) && !PathWork() && !CheckWaits();
}

bool Torrent::SeedLimited() const
{
    return status.is_finished && facts.intent != Intent::Paused && !facts.ignoresSeedLimits;
}

bool Torrent::Done() const
{
    return status.has_metadata && status.is_finished && facts.Asked().files.empty();
}

bool Torrent::MoveBlocked() const
{
    return moveError.has_value();
}

void Torrent::AnswerMoveProblem()
{
    if (!facts.marker)
        moveError.reset();
}

Status Torrent::Classify(bool sessionPaused) const
{
    if (ShowsPathWork())
    {
        return Status::Moving;
    }
    if (MoveWaits())
    {
        return Status::WaitingMove;
    }
    return ClassifyTransfer(sessionPaused);
}

Status Torrent::ClassifyTransfer(bool sessionPaused) const
{
    if (Error())
    {
        return Status::Error;
    }
    if (facts.intent == Intent::Paused)
    {
        // libtorrent reports nothing finished until it has checked the resume
        // file, so the saved pieces answer meanwhile; otherwise every stopped
        // torrent would show Paused for a moment at each start.
        bool finished = Done() || (savedProgress && savedProgress->had >= 1.0f);
        return finished ? Status::Stopped : Status::Paused;
    }
    if (sessionPaused)
    {
        return Status::AllPaused;
    }
    if (completion.IsChecking() || Checks(status.state) || unfinished == TaskKind::Check)
    {
        return CheckWaits() || unfinished == TaskKind::Check ? Status::WaitingCheck : Status::Checking;
    }
    if (!status.has_metadata)
    {
        return Status::Metadata;
    }
    // A torrent the engine holds keeps the status its choice gives it, because
    // Queued would claim that a queue limit holds it.
    if (!IsHeld(status.has_metadata))
    {
        if (nothingWanted)
        {
            return Status::Stopped;
        }
        if (status.flags & lt::torrent_flags::paused)
        {
            return Status::Queued;
        }
    }
    if (completion.IsDownloading())
    {
        return Status::Downloading;
    }
    // libtorrent's is_seeding asks for every file, but a torrent with skipped
    // files also uploads what it has.
    if (status.is_finished)
    {
        return Done() ? Status::Seeding : Status::FilesMissing;
    }
    return Status::Downloading;
}

bool Torrent::IsChanged() const
{
    return status.all_time_upload != savedUploaded || bool(status.need_save_resume_data & dirty);
}

void Torrent::Update(lt::torrent_status latest, lt::time_point at)
{
    completion.Sampled(status, latest);
    status = std::move(latest);
    statusAt = at;
    // A check that continues reports 0 until it has read a piece, and already
    // has the pieces it proved before.
    bool continues = status.state == lt::torrent_status::checking_files && status.progress_ppm == 0 &&
        status.num_pieces > 0;
    if (status.state != lt::torrent_status::checking_resume_data && !continues)
        savedProgress.reset();
}

std::optional<SavedProgress> SavedProgress::Of(lt::add_torrent_params const& params)
{
    if (!params.ti || params.ti->num_pieces() == 0 || params.have_pieces.empty())
        return std::nullopt;
    auto total = float(params.ti->num_pieces());
    auto had = float(params.have_pieces.count()) / total;
    bool unfinished = params.have_pieces.size() < params.ti->num_pieces();
    return SavedProgress{had, unfinished ? float(params.have_pieces.size()) / total : had};
}

std::vector<lt::announce_entry> const& Torrent::Trackers() const
{
    return facts.trackers ? *facts.trackers : sourceTrackers;
}

std::int64_t Torrent::MissingSize() const
{
    auto metadata = waiting ? waiting->params.ti : names ? names->metadata : nullptr;
    std::int64_t size = 0;
    for (auto const& [file, priority] : facts.Asked().files)
    {
        if (metadata && file < metadata->layout().end_file())
            size += metadata->layout().file_size(file);
    }
    return size;
}

Json Torrent::Row(Status shown, int queue, std::optional<double> moveProgress, DriveWait const& wait,
    bool retry) const
{
    auto problem = Diagnose();
    auto complete = completion.IsReached(Done());
    auto const& saved = savedProgress;
    auto hashes = Hashes();
    auto const& asked = facts.Asked();
    return {{"torrent_id", torrentId}, {"save_path", facts.savePath}, {"final_folder", facts.finalFolder},
        {"moving", ShowsPathWork()}, {"move_destination", facts.marker ? facts.marker->destination : std::string()},
        {"paused", facts.intent == Intent::Paused}, {"forced", facts.intent == Intent::Forced},
        {"sequential", facts.sequential}, {"first_last", facts.firstLast},
        {"download_limit", facts.downloadLimit}, {"upload_limit", facts.uploadLimit},
        {"added", facts.added}, {"name", Name(hashes)}, {"size", status.total_wanted},
        {"completed", saved ? std::int64_t(double(saved->had) * double(status.total_wanted)) : status.total_wanted_done},
        {"progress", moveProgress.value_or(saved ? saved->progress : status.progress)}, {"status", ToString(shown)},
        {"waiting_drive", wait.drive}, {"waiting_torrent_id", wait.holderId},
        {"waiting_files", wait.files}, {"waiting_answer", wait.answer},
        {"download_rate", status.download_payload_rate}, {"upload_rate", status.upload_payload_rate},
        {"error", !problem ? "" : problem->Code()},
        {"detail", problem ? problem->detail : ""}, {"retry", retry},
        {"seed_count", status.num_seeds}, {"peer_count", status.num_peers},
        {"known_peer_count", status.list_peers},
        // The tracker's scrape counts the whole swarm; without one, the peers this session has heard of
        // are the best estimate.
        {"swarm_seed_count", status.num_complete >= 0 ? status.num_complete : status.list_seeds},
        {"swarm_leecher_count", status.num_incomplete >= 0 ? status.num_incomplete : status.list_peers - status.list_seeds},
        {"downloaded", status.all_time_download}, {"uploaded", status.all_time_upload},
        {"queue", queue},
        {"missing_files", asked.files.size()}, {"missing_size", MissingSize()}, {"question", asked.number},
        {"complete", complete}, {"completed_on", complete ? status.completed_time : 0},
        {"incoming", status.has_incoming}, {"hashes", std::move(hashes)}};
}

std::vector<std::wstring> Torrent::ChoiceMasks() const
{
    return facts.Priorities().empty() ? SkipMasks(facts.skipPatterns) : std::vector<std::wstring>();
}

std::vector<lt::download_priority_t> Torrent::ChosenPriorities(
    std::shared_ptr<lt::torrent_info const> const& metadata) const
{
    if (!metadata)
    {
        return std::vector<lt::download_priority_t>(facts.Priorities().size(), lt::dont_download);
    }
    auto masks = ChoiceMasks();
    std::vector<lt::download_priority_t> priorities;
    for (auto index : metadata->layout().file_range())
    {
        priorities.push_back(ChosenPriority(metadata->layout(), index, masks));
    }
    return priorities;
}

lt::download_priority_t Torrent::ChosenPriority(lt::file_storage const& files, lt::file_index_t index,
    std::vector<std::wstring> const& masks) const
{
    auto const& priorities = facts.Priorities();
    if (priorities.empty())
    {
        return DefaultPriority(files, index, masks);
    }
    // Only a damaged store saves a list of another length; a file it misses
    // takes the priority libtorrent gives a file without one.
    auto item = static_cast<std::size_t>(static_cast<int>(index));
    return item < priorities.size() ? priorities[item] : DefaultPriority(files, index, {});
}

void Torrent::ApplyIntent()
{
    if (waiting)
    {
        return;
    }
    handle.set_flags(facts.sequential ? lt::torrent_flags::sequential_download : lt::torrent_flags_t{},
        lt::torrent_flags::sequential_download);
    // The saved limits also replace those a resume file restored.
    handle.set_download_limit(facts.downloadLimit);
    handle.set_upload_limit(facts.uploadLimit);
    auto metadata = handle.torrent_file();
    if (IsHeld(bool(metadata)))
    {
        handle.unset_flags(lt::torrent_flags::auto_managed);
        handle.pause();
        return;
    }
    // A torrent that is no longer held can download and write again.
    cacheWrite = CacheWrite::Pending;
    auto priorities = ChosenPriorities(metadata);
    handle.prioritize_files(priorities);
    nothingWanted = metadata && facts.Priorities().empty() &&
        std::none_of(priorities.begin(), priorities.end(),
        [](auto priority) { return priority != lt::dont_download; });
    if (facts.intent == Intent::Paused || nothingWanted)
    {
        handle.unset_flags(lt::torrent_flags::auto_managed);
        handle.pause();
        // A stopped torrent keeps no peers, in memory or in its resume file.
        handle.clear_peers();
    }
    else
    {
        if (!metadata || facts.intent == Intent::Forced)
        {
            handle.unset_flags(lt::torrent_flags::auto_managed);
        }
        else
        {
            handle.set_flags(lt::torrent_flags::auto_managed);
        }
        handle.resume();
    }
    unsaved = true;
}

void Torrent::ApplyPriorities()
{
    handle.prioritize_files(facts.Priorities());
    if (nothingWanted)
    {
        ApplyIntent();
    }
}

void Torrent::Retry()
{
    conflict.clear();
    if (waiting)
        waiting->refusal.reset();
}

void Torrent::ClearDiskError()
{
    diskClearedAt = lt::clock_type::now();
    if (!waiting)
    {
        handle.clear_error();
        handle.unset_flags(lt::torrent_flags::upload_mode);
    }
    diskError.clear();
    // The last sample would show the cleared error until the next one.
    status.errc.clear();
    status.flags &= ~lt::torrent_flags::upload_mode;
}

// Each piece gets the highest priority of the wanted files it holds, as
// libtorrent gives it. With firstLast the end pieces of each wanted file get
// the top priority: 1 % of the file at each end, at least one
// piece, which covers a media header and an AVI index.
void Torrent::PrioritizePieces(std::vector<lt::download_priority_t> const& priorities) const
{
    if (waiting)
    {
        return;
    }
    auto metadata = handle.torrent_file();
    if (!metadata)
    {
        return;
    }
    auto const& files = metadata->layout();
    std::int64_t length = files.piece_length();
    std::vector<lt::download_priority_t> pieces(metadata->num_pieces(), lt::dont_download);
    for (auto index : files.file_range())
    {
        auto size = files.file_size(index);
        auto priority = priorities[static_cast<int>(index)];
        if (size == 0 || files.pad_file_at(index) || priority == lt::dont_download)
        {
            continue;
        }
        auto range = Pieces(*metadata, index);
        auto first = static_cast<int>(range.first);
        auto last = static_cast<int>(range.end) - 1;
        for (auto piece = first; piece <= last; ++piece)
        {
            pieces[piece] = std::max(pieces[piece], priority);
        }
        if (!facts.firstLast)
        {
            continue;
        }
        auto count = static_cast<int>((size + 100 * length - 1) / (100 * length));
        for (auto step = 0; step < count && first + step <= last; ++step)
        {
            pieces[first + step] = lt::top_priority;
            pieces[last - step] = lt::top_priority;
        }
    }
    handle.prioritize_pieces(pieces);
}

void Torrent::Checkpoint(bool force)
{
    if (waiting)
    {
        unsaved = false;
        return;
    }
    checkpointPhase = CheckpointPhase::Requested;
    auto flags = lt::torrent_handle::save_info_dict;
    // Failed saves and discarded snapshots have already cleared the change
    // flags; a forced checkpoint must still produce fresh resume data.
    if (!force && !checkpointError)
    {
        flags |= dirty;
        if (status.all_time_upload != savedUploaded)
        {
            flags |= lt::torrent_handle::if_counters_changed;
        }
    }
    handle.save_resume_data(flags);
}
}
