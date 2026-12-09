#include "Engine/State.h"
#include <libtorrent/torrent_info.hpp>
#include <libtorrent/session_stats.hpp>
#include <algorithm>
#include <cwctype>

namespace tt
{
namespace
{
// Background storage conditions show only once they last this long, because
// most absent shares, such as a NAS waking up or Wi-Fi reconnecting, return
// sooner and the engine continues their torrents by itself.
constexpr auto noticeDelay = std::chrono::minutes(2);

std::string Code(lt::error_code const& error)
{
    return std::string(error.category().name()) + ":" + std::to_string(error.value());
}

// [DEBUG-c7e1] Temporary: when each torrent entered libtorrent's resume-data
// check, so the log shows how long the check waits for its drive's disk
// threads, and when the disk queue was last logged.
std::map<std::string, std::chrono::steady_clock::time_point> debugResumeChecks;
std::chrono::steady_clock::time_point debugDiskLogged;

std::string DebugSeconds(std::chrono::steady_clock::duration duration)
{
    return std::to_string(std::chrono::duration_cast<std::chrono::seconds>(duration).count());
}
}

bool Engine::State::RootProbe::Hangs(std::chrono::steady_clock::time_point now) const
{
    return pending && at && now - *at >= noticeDelay;
}

bool Engine::State::ProbePending(std::string const& location) const
{
    auto probe = rootProbes.find(NoticeKey(location));
    return probe != rootProbes.end() && probe->second.pending;
}

bool Engine::State::RootHangs(std::string const& location, std::chrono::steady_clock::time_point now) const
{
    auto probe = rootProbes.find(NoticeKey(location));
    return probe != rootProbes.end() && probe->second.Hangs(now);
}

void Engine::State::Handle(lt::alert* alert)
{
    switch (alert->type())
    {
    case lt::session_stats_alert::alert_type:
        On(static_cast<lt::session_stats_alert const&>(*alert));
        break;
    case lt::external_ip_alert::alert_type:
        On(static_cast<lt::external_ip_alert const&>(*alert));
        break;
    case lt::state_update_alert::alert_type:
        On(static_cast<lt::state_update_alert const&>(*alert));
        break;
    case lt::state_changed_alert::alert_type:
        On(static_cast<lt::state_changed_alert const&>(*alert));
        break;
    case lt::file_completed_alert::alert_type:
        On(static_cast<lt::file_completed_alert const&>(*alert));
        break;
    case lt::file_renamed_alert::alert_type:
        On(static_cast<lt::file_renamed_alert const&>(*alert));
        break;
    case lt::file_rename_failed_alert::alert_type:
        On(static_cast<lt::file_rename_failed_alert const&>(*alert));
        break;
    case lt::cache_flushed_alert::alert_type:
        On(static_cast<lt::cache_flushed_alert const&>(*alert));
        break;
    case lt::add_torrent_alert::alert_type:
        On(static_cast<lt::add_torrent_alert const&>(*alert));
        break;
    case lt::storage_moved_alert::alert_type:
        On(static_cast<lt::storage_moved_alert const&>(*alert));
        break;
    case lt::storage_moved_failed_alert::alert_type:
        On(static_cast<lt::storage_moved_failed_alert const&>(*alert));
        break;
    case lt::torrent_conflict_alert::alert_type:
        On(static_cast<lt::torrent_conflict_alert const&>(*alert));
        break;
    case lt::metadata_received_alert::alert_type:
        On(static_cast<lt::metadata_received_alert const&>(*alert));
        break;
    case lt::metadata_failed_alert::alert_type:
        On(static_cast<lt::metadata_failed_alert const&>(*alert));
        break;
    case lt::save_resume_data_alert::alert_type:
        On(static_cast<lt::save_resume_data_alert&>(*alert));
        break;
    case lt::save_resume_data_failed_alert::alert_type:
        On(static_cast<lt::save_resume_data_failed_alert const&>(*alert));
        break;
    case lt::torrent_error_alert::alert_type:
        On(static_cast<lt::torrent_error_alert const&>(*alert));
        break;
    case lt::file_error_alert::alert_type:
        On(static_cast<lt::file_error_alert const&>(*alert));
        break;
    case lt::file_prio_alert::alert_type:
        On(static_cast<lt::file_prio_alert const&>(*alert));
        break;
    case lt::torrent_checked_alert::alert_type:
        On(static_cast<lt::torrent_checked_alert const&>(*alert));
        break;
    case lt::torrent_paused_alert::alert_type:
        On(static_cast<lt::torrent_paused_alert const&>(*alert));
        break;
    case lt::torrent_deleted_alert::alert_type:
        On(static_cast<lt::torrent_deleted_alert const&>(*alert));
        break;
    case lt::torrent_removed_alert::alert_type:
        On(static_cast<lt::torrent_removed_alert const&>(*alert));
        break;
    case lt::torrent_delete_failed_alert::alert_type:
        On(static_cast<lt::torrent_delete_failed_alert const&>(*alert));
        break;
    case lt::tracker_list_alert::alert_type:
        On(static_cast<lt::tracker_list_alert const&>(*alert));
        break;
    case lt::peer_info_alert::alert_type:
        On(static_cast<lt::peer_info_alert&>(*alert));
        break;
    case lt::file_progress_alert::alert_type:
        On(static_cast<lt::file_progress_alert const&>(*alert));
        break;
    case lt::file_priorities_alert::alert_type:
        On(static_cast<lt::file_priorities_alert const&>(*alert));
        break;
    case lt::piece_availability_alert::alert_type:
        On(static_cast<lt::piece_availability_alert const&>(*alert));
        break;
    case lt::piece_info_alert::alert_type:
        On(static_cast<lt::piece_info_alert const&>(*alert));
        break;
    case lt::alerts_dropped_alert::alert_type:
        On(static_cast<lt::alerts_dropped_alert const&>(*alert));
        break;
    default:
        break;
    }
}

void Engine::State::On(lt::session_stats_alert const& alert)
{
    static auto received = lt::find_metric_idx("net.recv_payload_bytes");
    static auto sent = lt::find_metric_idx("net.sent_payload_bytes");
    auto values = alert.counters();
    transferred = {values[received], values[sent]};
    ObserveConnectionTest(alert);
    // [DEBUG-c7e1] While a resume-data check has waited 10 s, log libtorrent's
    // disk queue every 10 s.
    std::erase_if(debugResumeChecks, [this](auto const& entry) { return !torrents.contains(entry.first); });
    auto debugNow = std::chrono::steady_clock::now();
    auto oldest = std::min_element(debugResumeChecks.begin(), debugResumeChecks.end(),
        [](auto const& left, auto const& right) { return left.second < right.second; });
    if (oldest != debugResumeChecks.end() && debugNow - oldest->second >= std::chrono::seconds(10) &&
        debugNow - debugDiskLogged >= std::chrono::seconds(10))
    {
        debugDiskLogged = debugNow;
        std::string text = "waiting=" + std::to_string(debugResumeChecks.size()) + " oldest_s=" +
            DebugSeconds(debugNow - oldest->second);
        for (auto name : {"disk.queued_disk_jobs", "disk.num_running_disk_jobs", "disk.num_running_threads",
            "disk.num_read_jobs", "disk.num_write_jobs", "disk.num_jobs", "disk.blocked_disk_jobs",
            "disk.queued_write_bytes", "disk.disk_blocks_in_use", "disk.num_fenced_check_fastresume",
            "disk.num_fenced_release_files", "disk.disk_read_time", "disk.disk_write_time", "disk.disk_job_time"})
        {
            auto index = lt::find_metric_idx(name);
            if (index >= 0)
                text += std::string(" ") + (name + 5) + "=" + std::to_string(values[index]);
        }
        log.Write("DEBUG-c7e1", oldest->first, text);
    }
    if (shutdownPhase == ShutdownPhase::Sampling && alert.timestamp() >= transfersRequested)
    {
        shutdownPhase = ShutdownPhase::Saving;
        SaveTransfers();
    }
}

void Engine::State::On(lt::external_ip_alert const& alert)
{
    auto& address = alert.external_address.is_v4() ? externalIpv4 : externalIpv6;
    address = alert.external_address.to_string();
}

void Engine::State::On(lt::state_changed_alert const& alert)
{
    auto torrent = Find(alert.handle);
    if (!torrent)
    {
        return;
    }
    // [DEBUG-c7e1]
    auto debugNow = std::chrono::steady_clock::now();
    if (alert.state == lt::torrent_status::checking_resume_data)
    {
        debugResumeChecks[torrent->torrentId] = debugNow;
        if (alert.prev_state == lt::torrent_status::downloading_metadata)
            log.Write("DEBUG-c7e1", torrent->torrentId, "metadata_arrived resume_check_started");
    }
    else if (auto entered = debugResumeChecks.find(torrent->torrentId); entered != debugResumeChecks.end())
    {
        if (debugNow - entered->second >= std::chrono::seconds(2))
            log.Write("DEBUG-c7e1", torrent->torrentId, "resume_check_s=" + DebugSeconds(debugNow - entered->second) +
                " next_state=" + std::to_string(static_cast<int>(alert.state)));
        debugResumeChecks.erase(entered);
    }
    if (torrent->completion.Changed(alert.state, alert.prev_state))
        Invalidate(torrent->torrentId);
    if (alert.state == lt::torrent_status::downloading)
        queuePending = true;
}

void Engine::State::On(lt::file_prio_alert const& alert)
{
    auto torrent = Find(alert.handle);
    if (!torrent)
    {
        return;
    }
    AwaitQueueStatus(*torrent);
    torrent->piecesPending |= torrent->facts.firstLast;
    if (torrent->priorityCompletion || torrent->piecesPending)
    {
        Invalidate(torrent->torrentId);
        QueryPriorities(*torrent);
    }
}

void Engine::State::On(lt::torrent_checked_alert const& alert)
{
    auto torrent = Find(alert.handle);
    if (!torrent)
    {
        return;
    }
    torrent->completion.Checked();
    Invalidate(torrent->torrentId);
    torrent->filesPending = true;
    if (torrent->facts.firstLast)
    {
        torrent->piecesPending = true;
        QueryPriorities(*torrent);
    }
    // A check reads every file that exists, whatever its priority, so a file
    // of the question whose every piece it verified is back. While the
    // engine keeps an add's pieces, this ends libtorrent's judgement of the
    // resume data instead, which leaves skipped files out.
    auto metadata = alert.handle.torrent_file();
    if (!metadata || torrent->kept)
        return;
    // libtorrent answers a query for the pieces on its own thread, which the
    // engine thread does not wait for. A handle replaced meanwhile reports
    // its own check.
    trees.Run([handle = alert.handle] { return handle.status(lt::torrent_handle::query_pieces).pieces; },
        [this, handle = alert.handle, metadata](std::expected<lt::typed_bitfield<lt::piece_index_t>, StorageOutcome> read)
    {
        auto torrent = Find(handle);
        if (!torrent || torrent->kept)
            return;
        if (!read)
        {
            log.Write("record", torrent->torrentId, read.error().detail);
            return;
        }
        auto const& pieces = *read;
        auto const& asked = torrent->facts.Asked().files;
        // A file whose piece failed while every file that the piece covers is
        // wanted changed its own bytes, so its record goes. One whose failed
        // pieces all reach a skipped file keeps it, because that file may be
        // gone: the files of the question are skipped, and so are the files
        // the person skipped, which a deletion leaves out of the question.
        auto const& priorities = torrent->facts.Priorities();
        auto reachesSkipped = [&](lt::file_index_t self, std::int64_t piece)
        {
            lt::piece_index_t index(static_cast<int>(piece));
            for (auto const& slice : metadata->map_block(index, 0, metadata->piece_size(index)))
            {
                auto item = static_cast<std::size_t>(static_cast<int>(slice.file_index));
                if (slice.file_index != self && !metadata->layout().pad_file_at(slice.file_index) &&
                    (asked.contains(slice.file_index) ||
                    (item < priorities.size() && priorities[item] == lt::dont_download)))
                    return true;
            }
            return false;
        };
        auto dropped = std::erase_if(torrent->records, [&](auto const& entry)
        {
            if (asked.contains(entry.first) || Complete(*metadata, entry.first, pieces))
                return false;
            auto range = Pieces(*metadata, entry.first);
            for (auto piece = range.first; piece < range.end; ++piece)
            {
                if ((piece >= pieces.size() || !pieces.get_bit(lt::piece_index_t(static_cast<int>(piece)))) &&
                    !reachesSkipped(entry.first, piece))
                    return true;
            }
            return false;
        });
        torrent->recordsUnsaved |= dropped != 0;
        Request(torrent->recording);
        std::vector<lt::file_index_t> verified;
        for (auto const& [file, priority] : asked)
        {
            if (Complete(*metadata, file, pieces))
                verified.push_back(file);
        }
        if (verified.empty())
            return;
        changes.Queue([this, id = torrent->torrentId, verified]
        {
            if (!torrents.contains(id))
                return;
            CommitFacts({id}, [verified](std::string const&, Facts& facts) { facts.Revise(Facts::Found{verified}); },
                [this, id](Outcome, auto const&)
            {
                if (auto found = torrents.find(id); found != torrents.end())
                    found->second.ApplyIntent();
            });
        });
    });
}

void Engine::State::On(lt::torrent_paused_alert const& alert)
{
    std::erase(pausing, alert.handle);
    // libtorrent posts this for a paused check only after its last read,
    // also for a removed torrent that it still holds.
    if (auto torrent = FindWorking(alert.handle))
        torrent->checkReads = CheckReads::None;
}

void Engine::State::AwaitCheckReads(Torrent& torrent)
{
    torrent.released = ReleaseStorage(torrent.handle).share();
}

StatusQuery Engine::State::Answered(lt::torrent_status const& status)
{
    if (!status.save_path.empty())
        return StatusQuery::Detail;
    return status.torrent_file.expired() ? StatusQuery::Routine : StatusQuery::Seed;
}

void Engine::State::On(lt::state_update_alert const& alert)
{
    bool changed = false;
    for (auto const& status : alert.status)
    {
        switch (Answered(status))
        {
        case StatusQuery::Routine:
            break;
        case StatusQuery::Seed:
            seedQueries.erase(status.handle);
            QuerySeeds();
            break;
        case StatusQuery::Detail:
            Receive(status.handle, DetailKind::Status, [&status](Detail& detail)
            {
                detail.status = status;
                detail.status.renamed_files = {};
            }, [this, &status, &changed, at = alert.timestamp()](Torrent& torrent)
            {
                if (!torrent.names)
                {
                    if (auto metadata = status.torrent_file.lock())
                        torrent.names = FileNames{std::move(metadata), status.renamed_files};
                }
                if (auto failed = StatusFailure(torrent, status))
                    Steer(torrent, *failed);
                if (torrent.completion.NeedsSample())
                {
                    changed |= IsQueued(torrent.status.queue_position) != IsQueued(status.queue_position);
                    ObserveCompletion(torrent, status, at);
                }
            });
            continue;
        }
        if (auto torrent = Find(status.handle))
        {
            changed |= torrent->queueReport == QueueReport::Reported &&
                IsQueued(torrent->status.queue_position) != IsQueued(status.queue_position);
            torrent->Update(status, alert.timestamp());
            // A recheck passes through checking_resume_data while the reads of
            // the check it replaces may remain.
            if (!Checks(status.state))
                torrent->checkReads = CheckReads::None;
            else if (torrent->ChecksFiles(Paused().has_value()) && torrent->checkReads == CheckReads::None)
                torrent->checkReads = CheckReads::Reading;
        }
    }
    // A batch after an addition's files apply settles its queue state; a batch
    // that leaves it out found no change since its last report. A queued
    // addition is last in libtorrent's queue, so the accepted order applies again.
    for (auto& [id, torrent] : torrents)
    {
        if (torrent.queueReport == QueueReport::AwaitingStatus)
        {
            torrent.queueReport = QueueReport::Reported;
            changed = true;
        }
    }
    if (changed)
        queuePending = true;
    bool routine = std::all_of(alert.status.begin(), alert.status.end(), [](auto const& status)
    {
        return Answered(status) == StatusQuery::Routine;
    });
    if (routine)
    {
        statusOutstanding = false;
        auto interval = std::chrono::milliseconds(settings.refreshInterval);
        auto elapsed = statusAt - snapshotAt;
        bool due = elapsed >= interval;
        if (due)
            snapshotAt += interval * (elapsed / interval);
        if (std::exchange(snapshotPending, false) || due)
            PublishSnapshot();
        if (due)
            RefreshSubscriptions();
        if (statusPending)
            RequestStatus();
    }
}

// Two conditions cover every torrent that its storage stopped: the torrents
// that wait for a location to answer, counted per drive or share, and the
// torrents that wait for the person's Retry, counted together so that one
// Retry continues them all. A third counts the torrents whose question waits
// for the person, so one dialog answers for all of them.
void Engine::State::UpdateProblems()
{
    std::map<std::string, Toast> current;
    std::optional<Toast> stopped;
    std::optional<Toast> missing;
    auto now = std::chrono::steady_clock::now();
    // The torrents that wait for each root, each counted once.
    std::map<std::string, std::set<std::string>> located;
    auto locate = [&current, &located](std::string const& key, std::string const& root, Problem const& cause,
        std::string const& id)
    {
        current.try_emplace("location:" + key, Toast{.kind = ToastKind::Error, .detail = cause.Code(),
            .code = "download_location_unavailable", .folder = root, .count = 0});
        located["location:" + key].insert(id);
    };
    // A torrent that waits for the person's Retry joins the stopped notice.
    // Several torrents name none of them, and a reason only when they share
    // it.
    auto stop = [&stopped](std::string const& name, Problem const& cause, std::string const& id,
        std::string const& folder)
    {
        if (!stopped)
        {
            stopped = Toast{.kind = ToastKind::Error, .name = name, .detail = cause.detail, .code = cause.Code(),
                .torrentId = id, .folder = folder};
            return;
        }
        ++stopped->count;
        stopped->name.clear();
        stopped->detail.clear();
        stopped->torrentId.clear();
        stopped->folder.clear();
        if (stopped->code != cause.Code())
            stopped->code.clear();
    };
    // The torrents under a root that does not answer wait for it, whatever
    // their own work waits in.
    std::set<std::string> hung;
    for (auto const& [key, probe] : rootProbes)
    {
        if (probe.Hangs(now))
            hung.insert(key);
    }
    for (auto& [id, torrent] : torrents)
    {
        // A started torrent's question waits for the person once a search
        // for its files settled it, because a move that still runs ends in a
        // follow, and while no follow waits or moves, because its save ends
        // the question. A stopped torrent counts when the person starts it;
        // one torrent is named, several are counted.
        if (!torrent.facts.Asked().files.empty() && torrent.facts.intent != Intent::Paused &&
            torrent.searched == torrent.facts.Asked().joins && !torrent.answer && !torrent.waitingMove &&
            torrent.PathWork() != PathWork::Move)
        {
            if (!missing)
            {
                missing = Toast{.kind = ToastKind::Error, .name = torrent.Name(), .code = "files_missing",
                    .torrentId = id};
            }
            else
            {
                ++missing->count;
                missing->name.clear();
                missing->torrentId.clear();
            }
        }
        auto problem = torrent.Error();
        if (problem && !problem->IsStorage() && problem != torrent.notifiedError)
            Notify(ToastKind::Error, torrent, problem->detail, problem->Code());
        // A storage problem has its own notices. The problem it hides shows
        // again when it ends, and that problem was already notified.
        if (!problem || !problem->IsStorage())
            torrent.notifiedError = problem;
        if (OffersRetry(torrent) && problem)
        {
            stop(torrent.Name(), *problem, id, torrent.facts.savePath);
            continue;
        }
        // Windows reports a share that does not answer with many codes, so
        // the probe, not the error, shows that the torrent waits for its
        // location.
        bool absent = torrent.control.AwaitsLocation();
        // This runs at every turn of the engine, and a torrent's root and key
        // matter only when its location is absent or a root hangs.
        if (!absent && hung.empty())
            continue;
        auto root = NoticeRootOf(torrent);
        auto key = RootKey(Wide(root));
        bool waits = hung.contains(key) && torrent.facts.intent != Intent::Paused;
        if (!absent && !waits)
            continue;
        auto cause = absent ? *torrent.control.Cause() : Problem{ProblemKind::DownloadPathUnavailable};
        locate(key, root, cause, id);
    }
    // File work waits for the root that did not answer, or for a hung root
    // that one of its folders lies under, unless it waits for the person.
    // Under each such root it counts only the torrents whose folders lie
    // there, removed ones included.
    fileWork.Each([this, &locate, &hung](FileWork::Job const& job)
    {
        if (job.Phase() == JobPhase::Failed)
            return;
        auto awaited = job.Phase() == JobPhase::Unanswered ? std::optional(NoticeKey(job.Unanswered())) :
            std::nullopt;
        for (auto const& use : job.uses)
        {
            auto key = NoticeKey(use.folder);
            if (awaited ? key == *awaited : hung.contains(key))
                locate(key, NoticeRoot(use.folder).value_or(use.folder), Problem{ProblemKind::DownloadPathUnavailable},
                    use.torrentId);
        }
    });
    EachUnlistedWork([this, &locate, &hung](std::string const& folder, std::string const& id)
    {
        if (auto key = NoticeKey(folder); hung.contains(key))
            locate(key, NoticeRoot(folder).value_or(folder), Problem{ProblemKind::DownloadPathUnavailable}, id);
    });
    // A removed torrent's give-back has no row, so its failure waits for the
    // Retry of the stopped notice.
    for (auto const& running : returning)
    {
        auto task = std::get_if<Task::Return>(&running.target);
        if (auto const& failure = running.job->Failure(); task && failure)
            stop(task->name, *failure, "", Utf8(task->root.wstring()));
    }
    for (auto& [key, entry] : current)
    {
        if (auto counted = located.find(key); counted != located.end())
            entry.count = static_cast<unsigned>(counted->second.size());
    }
    if (stopped)
        current.emplace(Toast::Condition::stopped, std::move(*stopped));
    if (missing)
        current.emplace(Toast::Condition::missing, std::move(*missing));
    std::erase_if(lasting, [&current, now](auto const& entry)
        { return !current.contains(entry.first) && now - entry.second.seen >= noticeDelay; });
    // A hung root already waited noticeDelay for its probe.
    for (auto const& key : hung)
    {
        if (current.contains("location:" + key))
            lasting.try_emplace("location:" + key, Lasting{*rootProbes.at(key).at, now});
    }
    for (auto const& [key, toast] : current)
        lasting.try_emplace(key, Lasting{now, now}).first->second.seen = now;
    std::erase_if(current, [this, now](auto const& entry)
        { return !problems.contains(entry.first) && now - lasting.at(entry.first).since < noticeDelay; });
    for (auto const& [key, toast] : current)
    {
        auto previous = problems.find(key);
        if (previous != problems.end() && previous->second.count == toast.count &&
            previous->second.code == toast.code && previous->second.detail == toast.detail &&
            previous->second.name == toast.name && previous->second.folder == toast.folder)
            continue;
        auto notice = toast;
        notice.condition = Toast::Condition{key, previous == problems.end() ? ProblemChange::Raised : ProblemChange::Updated};
        Notify(std::move(notice));
    }
    for (auto const& [key, toast] : problems)
    {
        if (current.contains(key))
            continue;
        auto notice = toast;
        notice.condition = Toast::Condition{key, ProblemChange::Resolved};
        Notify(std::move(notice));
    }
    problems = std::move(current);
}

void Engine::State::QueryCompletions()
{
    if (IsShuttingDown())
        return;
    auto pending = static_cast<std::size_t>(std::count_if(torrents.begin(), torrents.end(), [](auto const& entry)
    {
        return entry.second.queries.contains(DetailKind::Status);
    }));
    // A dropped batch can affect every torrent; recovery must not fill
    // the alert queue again.
    for (auto& [id, torrent] : torrents)
    {
        if (pending >= queryLimit)
            break;
        bool fails = !torrent.control.Holds() && StatusFailure(torrent, torrent.status);
        if ((!torrent.completion.NeedsSample() && !fails) || torrent.waiting ||
            torrent.queries.contains(DetailKind::Status))
            continue;
        Query(torrent, DetailKind::Status);
        ++pending;
    }
}

void Engine::State::ObserveCompletion(Torrent& torrent, lt::torrent_status latest, lt::time_point at)
{
    bool flushes = torrent.completion.Observed(torrent.status, latest);
    latest.pieces = {};
    latest.verified_pieces = {};
    latest.renamed_files = {};
    latest.torrent_file.reset();
    latest.save_path.clear();
    torrent.Update(std::move(latest), at);
    // The natural flush may precede this observation, or its alert may be lost.
    if (flushes)
        torrent.handle.flush_cache();
}

// libtorrent finishes a torrent when its pieces pass the hash check in memory,
// and writes them to disk afterwards. It posts this alert when that write ends,
// so a person who opens a completed file never finds it incomplete.
void Engine::State::On(lt::cache_flushed_alert const& alert)
{
    FinishMove(alert.handle, {});
    auto torrent = Find(alert.handle);
    if (!torrent)
        return;
    if (torrent->cacheWrite == CacheWrite::Flushing)
    {
        torrent->cacheWrite = CacheWrite::Written;
        FinishFiles(*torrent);
        // Work that began during the write delays the rename, and the
        // resumed download writes again, so the next attempt flushes again.
        if (torrent->cacheWrite == CacheWrite::Written)
            torrent->cacheWrite = CacheWrite::Pending;
        if (!IsShuttingDown())
            torrent->ApplyIntent();
    }
    if (torrent->completion.Flushed())
        FinishDownload(*torrent);
}

// Two torrents added under different info hashes turned out to be the
// same hybrid content, and libtorrent paused both. When one of them is
// only a preview, the preview gives way and the torrent continues.
void Engine::State::On(lt::torrent_conflict_alert const& alert)
{
    bool released = false;
    for (auto& [id, preview] : previews)
    {
        if (preview.handle == alert.handle || preview.handle == alert.conflicting_torrent)
        {
            preview.params.ti = alert.metadata;
            preview.params.info_hashes = alert.metadata->info_hashes();
            session->remove_torrent(preview.handle);
            preview.handle = {};
            released = true;
        }
    }
    for (auto handle : {alert.handle, alert.conflicting_torrent})
    {
        if (auto torrent = Find(handle))
        {
            RecordHashes(*torrent, alert.metadata->info_hashes());
            if (released)
            {
                handle.clear_error();
                torrent->ApplyIntent();
            }
            else
            {
                torrent->conflict = alert.message();
            }
        }
    }
}

void Engine::State::On(lt::metadata_received_alert const& alert)
{
    for (auto& [id, preview] : previews)
    {
        if (preview.handle == alert.handle)
        {
            UpdatePreview(preview);
            preview.error.clear();
        }
    }
    if (auto torrent = FindWorking(alert.handle))
    {
        // A magnet's files have no names on disk until its metadata arrives,
        // so its names need no file query.
        if (!torrent->waiting && !torrent->names)
        {
            torrent->names = FileNames{alert.handle.torrent_file(), {}};
            torrent->metadataArrived = true;
        }
        MarkWaiting(*torrent);
        ContinueNames();
        torrent->ApplyIntent();
        RecordHashes(*torrent, alert.handle.info_hashes());
        Invalidate(torrent->torrentId);
    }
}

void Engine::State::On(lt::torrent_error_alert const& alert)
{
    if (auto torrent = Find(alert.handle))
    {
        log.Write("torrent", torrent->torrentId, Code(alert.error));
    }
}

void Engine::State::On(lt::file_error_alert const& alert)
{
    if (auto torrent = Find(alert.handle))
    {
        if (alert.timestamp() < torrent->diskClearedAt)
            return;
        torrent->diskError = alert.error;
        Steer(*torrent, Control::Failed{Problem::From(alert.error), Retryable(alert.error)});
        // A failed file priority job raises this instead of file_prio_alert.
        // The alert does not name its job, so when a newer choice replaced a
        // running job, that job's failure answers the newer edit; libtorrent
        // still applies the newer choice.
        AwaitQueueStatus(*torrent);
        if (torrent->priorityCompletion)
        {
            std::exchange(torrent->priorityCompletion, nullptr)({ErrorCode::TorrentError, torrent->diskError.message()});
        }
        log.Write("file", torrent->torrentId, Code(alert.error));
    }
}

// libtorrent dropped alerts, so the outcomes they carried are lost. Every
// torrent saves again, a resume request whose answer was lost is forced again, and
// each addition that waited for a lost alert continues or fails. A resume file
// write already belongs to Store, which still completes it.
void Engine::State::On(lt::alerts_dropped_alert const& alert)
{
    if (shutdownPhase == ShutdownPhase::Sampling && alert.dropped_alerts[lt::session_stats_alert::alert_type])
        session->post_session_stats();
    if (alert.dropped_alerts[lt::state_update_alert::alert_type])
    {
        seedQueries.clear();
        statusOutstanding = false;
        RequestStatus();
    }
    RecoverDetail(alert);
    RecoverFiles();
    // The lost pause confirmations end the wait for them, as their timeout
    // does.
    if (IsShuttingDown() && !pausing.empty())
    {
        pausing.clear();
        log.Write("shutdown", "", "recovery_required");
    }
    for (auto& [id, removal] : removed)
    {
        if (alert.dropped_alerts[lt::torrent_paused_alert::alert_type] &&
            removal.torrent.checkReads != CheckReads::None && !removal.torrent.waiting)
            AwaitCheckReads(removal.torrent);
    }
    for (auto& [id, torrent] : torrents)
    {
        if (torrent.waiting)
        {
            continue;
        }
        if (alert.dropped_alerts[lt::torrent_paused_alert::alert_type] && torrent.checkReads != CheckReads::None)
            AwaitCheckReads(torrent);
        // A lost file_error_alert may have been a priority job's failure, which
        // no query reveals. Any other loss leaves the edit to the new query of
        // its priorities, which confirms it.
        if (alert.dropped_alerts[lt::file_error_alert::alert_type] && torrent.priorityCompletion)
        {
            std::exchange(torrent.priorityCompletion, nullptr)({ErrorCode::RecoveryRequired});
        }
        QueryPriorities(torrent);
        if (alert.dropped_alerts[lt::file_prio_alert::alert_type] ||
            alert.dropped_alerts[lt::file_error_alert::alert_type])
        {
            AwaitQueueStatus(torrent);
        }
        if (torrent.checkpointPhase == CheckpointPhase::Requested)
        {
            torrent.Checkpoint(true);
        }
        if (torrent.cacheWrite == CacheWrite::Flushing &&
            alert.dropped_alerts[lt::cache_flushed_alert::alert_type])
            torrent.handle.flush_cache();
        torrent.unsaved = true;
        // Only a lost state transition breaks the provenance of file alerts.
        // A sampled status cannot recover their original cause. File
        // completions earlier in this batch are unaffected: libtorrent drops
        // a high-priority state change only after the queue has passed the
        // limit for normal-priority file completions, so every completion
        // that arrived was posted before the lost transition.
        torrent.completion.Lost(alert.dropped_alerts[lt::state_changed_alert::alert_type]);
        Invalidate(torrent.torrentId);
        if (!IsShuttingDown())
        {
            torrent.ApplyIntent();
        }
        RecordHashes(torrent, torrent.handle.info_hashes());
    }
    RecoverAdditions();
    queuePending = true;
    log.Write("alerts", "", "dropped");
}
}
