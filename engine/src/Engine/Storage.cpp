#include "Engine/State.h"
#include <Windows.h>
#include <algorithm>

namespace tt
{
namespace
{
// How often the engine checks whether the cause of a stopped torrent is gone.
constexpr auto stoppedCheck = std::chrono::minutes(1);
// How often a probe opens each root that a running torrent or file work uses.
constexpr auto rootProbe = std::chrono::minutes(1);
// The most folders one pass probes; the next pass starts after the last
// torrent this one probed.
constexpr std::size_t probesPerPass = 64;

// The files of one torrent that lost the data they held.
using LostFiles = std::vector<lt::file_index_t>;
}

bool Engine::State::Retryable(lt::error_code const& error)
{
    // A missing, absent or full location can come back.
    auto kind = Problem::From(error).kind;
    if (kind == ProblemKind::DownloadPathMissing || kind == ProblemKind::DownloadPathUnavailable ||
        kind == ProblemKind::DiskFull)
        return true;
    // So can access that another program holds, and I/O that failed once.
    using namespace boost::system::errc;
    if (error == permission_denied || error == operation_not_permitted || error == read_only_file_system ||
        error == io_error || error == device_or_resource_busy || error == resource_unavailable_try_again ||
        error == timed_out || error == connection_aborted || error == connection_reset)
        return true;
    if (error.category() != lt::system_category())
        return false;
    switch (error.value())
    {
    case ERROR_INVALID_HANDLE:
    case ERROR_SHARING_VIOLATION:
    case ERROR_LOCK_VIOLATION:
    case ERROR_SEM_TIMEOUT:
        return true;
    default:
        return false;
    }
}

std::optional<Control::Failed> Engine::State::StatusFailure(Torrent const& torrent, lt::torrent_status const& status)
{
    if (!torrent.conflict.empty())
        return std::nullopt;
    if (auto error = torrent.diskError ? torrent.diskError : status.errc)
    {
        return Control::Failed{Problem::From(error), (!torrent.diskError || Retryable(torrent.diskError)) &&
            (!status.errc || Retryable(status.errc))};
    }
    if (status.flags & lt::torrent_flags::upload_mode)
        return Control::Failed{Problem{ProblemKind::TorrentError}};
    return std::nullopt;
}

std::vector<lt::file_index_t> Engine::State::LostData(lt::torrent_handle const& handle,
    std::optional<lt::typed_bitfield<lt::piece_index_t>> const& kept)
{
    auto status = handle.status(lt::torrent_handle::query_save_path | lt::torrent_handle::query_torrent_file |
        lt::torrent_handle::query_renamed_files | lt::torrent_handle::query_pieces);
    if (kept)
        status.pieces = *kept;
    return LostData(status, handle.get_file_priorities());
}

std::vector<lt::file_index_t> Engine::State::LostData(lt::torrent_status const& status,
    std::vector<lt::download_priority_t> const& priorities)
{
    std::vector<lt::file_index_t> lost;
    auto metadata = status.torrent_file.lock();
    if (!metadata)
        return lost;
    auto const& layout = metadata->layout();
    for (auto index : layout.file_range())
    {
        auto item = static_cast<std::size_t>(static_cast<int>(index));
        if (layout.pad_file_at(index))
            continue;
        bool skipped = item < priorities.size() && priorities[item] == lt::dont_download;
        // libtorrent reads a skipped file's part of the pieces it shares from
        // the file once one has its name, and from the part file only while
        // none has, so a skipped file that exists must hold that part too.
        auto needed = skipped ? HeldReach(layout, index, status.pieces) : HeldData(layout, index, status.pieces, false);
        if (needed <= 0)
            continue;
        auto path = FullPath(Wide(status.renamed_files.file_path(layout, index, status.save_path)));
        WIN32_FILE_ATTRIBUTE_DATA data{};
        if (!GetFileAttributesExW(Payload::Extended(path).c_str(), GetFileExInfoStandard, &data))
        {
            auto error = GetLastError();
            if ((error == ERROR_FILE_NOT_FOUND || error == ERROR_PATH_NOT_FOUND) &&
                (!skipped || HeldData(layout, index, status.pieces, true) > 0))
                lost.push_back(index);
            continue;
        }
        auto size = (std::int64_t(data.nFileSizeHigh) << 32) | data.nFileSizeLow;
        if (size < needed)
            lost.push_back(index);
    }
    return lost;
}

bool Engine::State::Usable(std::filesystem::path const& folder, std::filesystem::path const& file, bool write,
    std::uint64_t needed)
{
    // libtorrent creates the folders it lacks, so the nearest existing one
    // takes the file. Opening a folder follows a link or junction to its
    // target, which reading its attributes does not. It asks for no access,
    // so a folder that refuses access still answers.
    auto existing = folder;
    auto root = ShareRoot(folder);
    while (true)
    {
        auto opened = CreateFileW(Payload::Extended(FullPath(existing)).c_str(), 0,
            FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS,
            nullptr);
        if (opened != INVALID_HANDLE_VALUE)
        {
            CloseHandle(opened);
            break;
        }
        auto error = GetLastError();
        if (error == ERROR_ACCESS_DENIED)
            break;
        auto parent = existing.parent_path();
        if ((error != ERROR_FILE_NOT_FOUND && error != ERROR_PATH_NOT_FOUND) || existing == root || parent == existing)
            return false;
        existing = std::move(parent);
    }
    // Free space asks for a folder; the trailing separator makes a share's
    // root a folder too.
    auto folderPath = Payload::Extended(FullPath(existing));
    if (!folderPath.ends_with(L'\\'))
        folderPath += L'\\';
    ULARGE_INTEGER available{};
    if (needed > 0 && (!GetDiskFreeSpaceExW(folderPath.c_str(), &available, nullptr, nullptr) ||
        available.QuadPart < needed))
        return false;
    auto extended = file.empty() ? std::wstring() : Payload::Extended(FullPath(file));
    if (!file.empty() && GetFileAttributesW(extended.c_str()) != INVALID_FILE_ATTRIBUTES)
    {
        auto opened = CreateFileW(extended.c_str(), write ? GENERIC_READ | GENERIC_WRITE : GENERIC_READ,
            FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL,
            nullptr);
        if (opened == INVALID_HANDLE_VALUE)
            return false;
        CloseHandle(opened);
        return true;
    }
    if (!write)
        return true;
    // Only creating a file shows that the folder accepts new files; the empty
    // file goes at once. Creating needs no right to delete, so a folder that
    // accepts new files but refuses deletions still counts, and keeps the
    // file. A name another file already has is tried with the next number.
    for (unsigned attempt = 0; attempt < 16; ++attempt)
    {
        auto probe = folderPath + L"tt" + std::to_wstring(GetCurrentProcessId()) + L"-" +
            std::to_wstring(GetTickCount64() + attempt) + L".tmp";
        auto created = CreateFileW(probe.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW, FILE_ATTRIBUTE_TEMPORARY,
            nullptr);
        if (created != INVALID_HANDLE_VALUE)
        {
            CloseHandle(created);
            DeleteFileW(probe.c_str());
            return true;
        }
        if (GetLastError() != ERROR_FILE_EXISTS)
            return false;
    }
    return false;
}

Control::Effects Engine::State::Steer(Torrent& torrent, Control::Event const& event)
{
    if (IsShuttingDown())
    {
        return {};
    }
    // A removed torrent starts no job, so its control refuses the events that
    // start one or want a reload. Job results and Dropped still end its jobs,
    // so its files are released and its removal can finish.
    bool starts = std::holds_alternative<Control::Failed>(event) || std::holds_alternative<Control::Due>(event) ||
        std::holds_alternative<Control::Looked>(event);
    if (starts && !torrents.contains(torrent.torrentId))
    {
        return {};
    }
    std::optional<FileProgress> progress;
    if (torrent.status.state != lt::torrent_status::checking_resume_data)
    {
        progress = FileProgress::Of(torrent.status);
    }
    Control::Reality reality{.progress = progress,
        .checking = torrent.status.state == lt::torrent_status::checking_files,
        .fileWork = torrent.FileWork()};
    auto stage = [](Control const& control)
    {
        auto const& storage = control.Storage();
        return storage ? std::optional(storage->ladder.stage) : std::nullopt;
    };
    auto before = stage(torrent.control);
    auto effects = torrent.control.Decide(event, reality);
    auto const& id = torrent.torrentId;
    if (effects.clear)
    {
        torrent.ClearDiskError();
        torrent.renameAt = {};
    }
    // FinishDownload starts the move again once its error is gone. The
    // failure left no marker, so nothing else waits.
    if (effects.retryMove)
    {
        torrent.moveError.reset();
    }
    // The torrent pauses before its release, so the release ends its disk
    // work.
    if (effects.changed)
    {
        // A torrent the person stopped recovers too, so it shows its saved
        // progress instead of the error; ApplyIntent keeps it stopped.
        torrent.ApplyIntent();
        Invalidate(id);
        statusPending = true;
    }
    for (auto const& job : effects.jobs)
    {
        if (job->kind == JobKind::Release)
        {
            torrent.released = ReleaseStorage(torrent.handle).share();
        }
        else if (job->kind == JobKind::Reload)
        {
            if (!torrent.control.Lost().empty())
            {
                log.Write("storage", id, "files_lost");
            }
            Reload(torrent, job);
        }
    }
    if (auto after = stage(torrent.control); after != before)
    {
        if (after == FailureStage::Stopped)
        {
            log.Write("storage", id, "stopped");
        }
        else if (after == FailureStage::Person)
        {
            log.Write("storage", id, "retry_needed");
        }
        else if (after == FailureStage::Continued)
        {
            log.Write("storage", id, "resumed");
        }
    }
    if (effects.retryMove)
    {
        log.Write("move", id, "resumed");
    }
    return effects;
}

void Engine::State::Isolate(std::string const& id, std::function<void()> const& work)
{
    try
    {
        work();
    }
    catch (std::exception const& error)
    {
        log.Write("engine", id, error.what());
    }
}

void Engine::State::RetryStorage()
{
    auto now = std::chrono::steady_clock::now();
    bool minute = !IsShuttingDown() && now >= stoppedCheckAt;
    if (minute)
    {
        stoppedCheckAt = now + stoppedCheck;
    }
    std::map<std::string, std::vector<Attempt>, PathLess> probes;
    std::map<std::string, std::vector<Attempt>, PathLess> stopped;
    std::vector<Attempt> finals;
    auto collect = [this, &probes, &stopped, &finals](Torrent const& torrent, Control::Effects const& effects)
    {
        for (auto const& job : effects.jobs)
        {
            Attempt attempt{torrent.torrentId, torrent.handle, job};
            if (job->kind == JobKind::Probe)
            {
                probes[ProbeFolder(torrent)].push_back(std::move(attempt));
            }
            else if (job->kind == JobKind::Check)
            {
                stopped[ProbeFolder(torrent)].push_back(std::move(attempt));
            }
            else if (job->kind == JobKind::FinalCheck)
            {
                finals.push_back(std::move(attempt));
            }
        }
    };
    // A removed torrent's files stay busy until its release ends too.
    EachWorking([this, &collect](Torrent& torrent)
    {
        if (!torrent.released.valid() ||
            torrent.released.wait_for(std::chrono::seconds(0)) != std::future_status::ready)
        {
            return;
        }
        Isolate(torrent.torrentId, [this, &torrent, &collect]
        {
            auto released = std::exchange(torrent.released, {});
            try
            {
                released.get();
            }
            catch (std::exception const& error)
            {
                log.Write("storage", torrent.torrentId, error.what());
                torrent.released = ReleaseStorage(torrent.handle).share();
                return;
            }
            torrent.checkReads = CheckReads::None;
            if (auto job = torrent.control.Running(); job && job->kind == JobKind::Release)
            {
                collect(torrent, Steer(torrent, Control::Released{job}));
            }
        });
    });
    auto entry = torrents.upper_bound(storageCursor);
    for (std::size_t visited = 0; visited < torrents.size(); ++visited)
    {
        if (entry == torrents.end())
        {
            entry = torrents.begin();
        }
        auto& [id, torrent] = *entry++;
        if (torrent.waiting || !torrent.control.Failing())
        {
            continue;
        }
        if (torrent.control.WantsProbe() && probes.size() == probesPerPass && !probes.contains(ProbeFolder(torrent)))
        {
            continue;
        }
        Isolate(id, [this, &id, &torrent, &collect, minute]
        {
            auto effects = Steer(torrent, Control::Due{minute && !stoppedChecks.contains(ProbeFolder(torrent))});
            if (std::any_of(effects.jobs.begin(), effects.jobs.end(),
                [](auto const& job) { return job->kind == JobKind::Probe; }))
            {
                storageCursor = id;
            }
            collect(torrent, effects);
        });
    }
    for (auto& [folder, attempts] : probes)
    {
        Probe(folder, std::move(attempts));
    }
    for (auto& [folder, attempts] : stopped)
    {
        CheckStopped(folder, std::move(attempts));
    }
    for (auto const& attempt : finals)
    {
        CheckFinalFolder(attempt);
    }
}

void Engine::State::Probe(std::string const& folder, std::vector<Attempt> attempts)
{
    std::vector<lt::torrent_handle> handles;
    std::vector<std::string> folders;
    std::vector<std::optional<lt::typed_bitfield<lt::piece_index_t>>> kept;
    for (auto const& attempt : attempts)
    {
        handles.push_back(attempt.handle);
        folders.push_back(Working(attempt.torrentId).facts.savePath);
        kept.push_back(Working(attempt.torrentId).kept);
    }
    // Once the folder answers, which files each torrent lost; nothing while
    // it does not answer.
    VolumeWorker(folder).Run([folder, handles, folders, kept]() -> std::optional<std::vector<std::optional<LostFiles>>>
    {
        std::vector<std::optional<LostFiles>> found(handles.size());
        auto unanswered = Reach({folder}, [&]
        {
            for (std::size_t item = 0; item < handles.size(); ++item)
            {
                auto absent = Reach({folders[item]}, [&] { found[item] = LostData(handles[item], kept[item]); });
                if (absent)
                    found[item].reset();
            }
        });
        if (unanswered)
        {
            return std::nullopt;
        }
        return found;
    }, [this, folders, attempts = std::move(attempts)](
        std::expected<std::optional<std::vector<std::optional<LostFiles>>>, StorageOutcome> lost)
    {
        bool answered = lost && *lost;
        for (std::size_t item = 0; item < attempts.size(); ++item)
        {
            Control::Probed probed{attempts[item].job};
            if (answered && (**lost)[item])
            {
                // A lookup made while this folder did not answer could name
                // no drive, so the next job looks it up again.
                if (auto found = drives.find(RealPath(folders[item])); found != drives.end() && found->second)
                    drives.erase(found);
                probed.finding = Control::Usable{std::move(*(**lost)[item])};
            }
            else if (lost)
            {
                probed.finding = Control::Absent{};
            }
            Deliver(attempts[item], probed);
        }
    });
}

void Engine::State::ContinueLooks()
{
    auto now = std::chrono::steady_clock::now();
    for (auto& [id, torrent] : torrents)
    {
        // A reload wanted since the person's answer saves the question before
        // any check can run. The look waits for that reload, which waits for
        // the answer, so the answer applies now.
        if (torrent.look == LookPhase::Wanted && torrent.control.AwaitsReload())
        {
            if (auto answer = std::exchange(torrent.answering, std::nullopt))
            {
                Steer(torrent, Control::Answered{*answer});
                torrent.ApplyIntent();
            }
        }
        // The look waits while a job of the storage control or file work uses
        // the files, and while a reload is wanted, which saves the question
        // before any check can run.
        if (torrent.look != LookPhase::Wanted || now < torrent.lookAt || torrent.waiting ||
            torrent.control.Running() || torrent.control.AwaitsReload() || torrent.FileWork())
        {
            continue;
        }
        torrent.look = LookPhase::Running;
        auto const& folder = torrent.facts.savePath;
        VolumeWorker(folder).Run([handle = torrent.handle, kept = torrent.kept, folder]() -> std::optional<LostFiles>
        {
            LostFiles lost;
            if (Reach({folder}, [&] { lost = LostData(handle, kept); }))
                return std::nullopt;
            return lost;
        }, [this, id, handle = torrent.handle, folder](std::expected<std::optional<LostFiles>, StorageOutcome> lost)
        {
            EndLook(id, handle, folder, lost ? std::move(*lost) : std::nullopt);
        });
    }
}

void Engine::State::EndLook(std::string const& id, lt::torrent_handle const& handle, std::string const& folder,
    std::optional<LostFiles> lost)
{
    // During Exit the driver takes no event, so a look's result would leave
    // the kept pieces unsaved; the next start looks again.
    auto found = torrents.find(id);
    if (found == torrents.end() || found->second.look != LookPhase::Running || IsShuttingDown())
    {
        return;
    }
    auto& torrent = found->second;
    // A reload that ran or runs since the look started replaces the pieces
    // the look judged, and a move or other path work moves the files it
    // read, so the driver looks again after it.
    auto running = torrent.control.Running();
    if (torrent.handle != handle || (running && running->kind == JobKind::Reload) || torrent.PathWork() ||
        !SameFolder(torrent.facts.savePath, folder))
    {
        torrent.look = LookPhase::Wanted;
        return;
    }
    // A held add waits for a look whose folder answered, so a folder that
    // does not answer is looked at again a minute later, as its root's probe
    // is; the check and the answer that waited go on either way.
    if (!lost && torrent.kept)
    {
        torrent.look = LookPhase::Wanted;
        torrent.lookAt = std::chrono::steady_clock::now() + rootProbe;
    }
    else
    {
        torrent.look = torrent.needsRecheck ? LookPhase::Looked : LookPhase::Idle;
    }
    if (lost && !lost->empty())
    {
        Steer(torrent, Control::Looked{std::move(*lost)});
    }
    // Nothing is lost, so the hold ends once libtorrent has judged the add,
    // and the check that libtorrent queued after a rejection runs.
    if (lost && lost->empty() && torrent.kept && !torrent.control.AwaitsReload() &&
        torrent.status.state != lt::torrent_status::checking_resume_data)
    {
        torrent.kept.reset();
    }
    if (auto answer = std::exchange(torrent.answering, std::nullopt))
    {
        Steer(torrent, Control::Answered{*answer});
    }
    torrent.ApplyIntent();
    ApplyWaiting(torrent);
    Invalidate(id);
    statusPending = true;
}

void Engine::State::JudgeAdd(Torrent& torrent)
{
    if (!torrent.kept || torrent.waiting || torrent.status.state == lt::torrent_status::checking_resume_data ||
        torrent.look == LookPhase::Wanted || torrent.look == LookPhase::Running || torrent.control.AwaitsReload())
    {
        return;
    }
    if (torrent.status.state != lt::torrent_status::checking_files &&
        torrent.status.num_pieces >= static_cast<int>(torrent.kept->count()))
    {
        torrent.kept.reset();
        torrent.ApplyIntent();
        return;
    }
    torrent.look = LookPhase::Wanted;
}

void Engine::State::Deliver(Attempt const& attempt, Control::Event const& event)
{
    Isolate(attempt.torrentId, [this, &attempt, &event]
    {
        if (auto torrent = FindWorking(attempt.torrentId))
        {
            Steer(*torrent, event);
        }
    });
}

// Checks, without starting the torrents, whether the cause that stopped each
// one is gone, from the facts that the drive of their folder gives.
void Engine::State::CheckStopped(std::string const& folder, std::vector<Attempt> attempts)
{
    struct Request
    {
        lt::torrent_handle handle;
        std::filesystem::path file;
        bool write = true;
        std::uint64_t needed = 0;
        std::string folder;
        std::optional<lt::typed_bitfield<lt::piece_index_t>> kept;
    };
    std::vector<Request> requests;
    for (auto const& attempt : attempts)
    {
        auto const& torrent = Working(attempt.torrentId);
        // A seed only reads; a download needs room for what it still lacks.
        Request request{attempt.handle};
        request.folder = torrent.facts.savePath;
        request.kept = torrent.kept;
        request.write = !torrent.status.is_seeding;
        auto index = torrent.status.error_file;
        if (torrent.names && index >= lt::file_index_t(0) && index < torrent.names->metadata->layout().end_file())
        {
            request.file = FullPath(Wide(torrent.names->mappings.file_path(torrent.names->metadata->layout(),
                index, torrent.facts.savePath)));
        }
        if (request.write)
        {
            request.needed =
                static_cast<std::uint64_t>(torrent.status.total_wanted - torrent.status.total_wanted_done);
        }
        requests.push_back(std::move(request));
    }
    stoppedChecks.insert(folder);
    VolumeWorker(folder).Run([folder, requests]
    {
        std::vector<Control::Finding> found;
        auto unanswered = Reach({folder}, [&]
        {
            for (auto const& request : requests)
            {
                Control::Finding finding = Control::Unusable{};
                auto absent = Reach({request.folder}, [&]
                {
                    if (Usable(Wide(request.folder), request.file, request.write, request.needed))
                        finding = Control::Usable{LostData(request.handle, request.kept)};
                });
                found.push_back(absent ? Control::Finding{Control::Absent{}} : std::move(finding));
            }
        });
        if (unanswered)
            found.assign(requests.size(), Control::Absent{});
        return found;
    }, [this, folder, attempts](std::expected<std::vector<Control::Finding>, StorageOutcome> found)
    {
        stoppedChecks.erase(folder);
        for (std::size_t item = 0; item < attempts.size(); ++item)
        {
            // A failed check ends its job, so the next minute checks again.
            Control::Checked checked{attempts[item].job};
            if (found)
            {
                checked.finding = std::move((*found)[item]);
            }
            Deliver(attempts[item], checked);
        }
    });
}

// Reads the failed move's sources on the drive of the torrent's own folder,
// then checks the final folder and its room on that folder's drive.
void Engine::State::CheckFinalFolder(Attempt const& attempt)
{
    auto const& torrent = Working(attempt.torrentId);
    auto destination = torrent.facts.finalFolder;
    VolumeWorker(torrent.facts.savePath).Run([files = Relocated(destination, torrent)]
    {
        return Payload::Sources(files);
    }, [this, attempt, destination](std::expected<std::vector<Payload::Source>, StorageOutcome> sources)
    {
        Isolate(attempt.torrentId, [this, &attempt, &destination, &sources]
        {
            auto torrent = FindWorking(attempt.torrentId);
            if (!sources)
            {
                Deliver(attempt, Control::Checked{attempt.job});
                return;
            }
            if (!torrent || !torrent->control.Owns(attempt.job))
            {
                return;
            }
            VolumeWorker(destination).Run([destination, sources = std::move(*sources)]
            {
                if (!Reachable(Wide(destination)))
                {
                    return Control::Finding{Control::Absent{}};
                }
                if (!Usable(Wide(destination), {}, true, 0) || !Payload::HasRoom(sources))
                {
                    return Control::Finding{Control::Unusable{}};
                }
                return Control::Finding{Control::Usable{}};
            }, [this, attempt](std::expected<Control::Finding, StorageOutcome> finding)
            {
                Control::Checked checked{attempt.job};
                if (finding)
                {
                    checked.finding = std::move(*finding);
                }
                Deliver(attempt, checked);
            });
        });
    });
}

void Engine::State::EachUnlistedWork(
    std::function<void(std::string const& folder, std::string const& torrentId)> const& visit) const
{
    for (auto const& [id, removal] : removed)
    {
        visit(removal.torrent.facts.savePath, id);
    }
    for (auto const& [root, rename] : renames)
    {
        auto const* current = FindWorking(rename.owners.at(rename.current).torrentId);
        if (!current)
        {
            continue;
        }
        for (auto const& owner : rename.owners)
        {
            visit(current->facts.savePath, owner.torrentId);
        }
    }
}

void Engine::State::ProbeRoots()
{
    auto now = std::chrono::steady_clock::now();
    std::set<std::string> wanted;
    // The roots that torrents wait to leave, and since when. Their probe
    // runs at once when it started before then.
    std::map<std::string, std::chrono::steady_clock::time_point> left;
    for (auto const& [id, torrent] : torrents)
    {
        if (auto const& since = torrent.storageRoot.left; since && !torrent.waiting)
        {
            auto key = RootKey(Wide(torrent.storageRoot.notice));
            wanted.insert(key);
            left[key] = std::max(left[key], *since);
        }
        if (torrent.facts.intent == Intent::Paused || torrent.control.StorageWaits())
        {
            continue;
        }
        wanted.insert(RootKey(Wide(NoticeRootOf(torrent))));
    }
    EachUnlistedWork([this, &wanted](std::string const& folder, std::string const&)
    {
        wanted.insert(NoticeKey(folder));
    });
    // Watching waits while the watched folder's root does not answer.
    if (settings.watches && !settings.watchPath.empty())
        wanted.insert(NoticeKey(settings.watchPath));
    // File work whose root did not answer waits for that root's probe. The
    // roots of other file work are probed too, because a job that hangs
    // there never returns to say so, also when no listed torrent uses the
    // root. Work that waits for the person waits for no root.
    fileWork.Each([this, &wanted](FileWork::Job const& job)
    {
        if (job.Phase() == JobPhase::Unanswered)
            wanted.insert(NoticeKey(job.Unanswered()));
        else if (job.Phase() != JobPhase::Failed)
        {
            for (auto const& use : job.uses)
                wanted.insert(NoticeKey(use.folder));
        }
    });
    // A root whose probe has not returned stays, so its notice remains after
    // its torrents are held. A root probed within the last minute stays too,
    // so work that waits for it again soon after waits for the next probe.
    std::erase_if(rootProbes, [&wanted, now](auto const& entry)
    {
        auto const& probe = entry.second;
        return !probe.pending && !wanted.contains(entry.first) && (!probe.at || now - *probe.at >= rootProbe);
    });
    for (auto const& key : wanted)
    {
        auto& probe = rootProbes[key];
        if (!probe.worker)
        {
            probe.worker = std::make_unique<Store>(wake);
        }
        auto since = left.find(key);
        if (probe.pending ||
            (probe.at && now - *probe.at < rootProbe && (since == left.end() || *probe.at >= since->second)))
        {
            continue;
        }
        probe.pending = true;
        probe.at = now;
        probe.worker->Run([root = Wide(key)]
        {
            // The root answers once Windows returns, whatever it returns. It
            // is there when it opens.
            auto opened = CreateFileW(root.c_str(), 0, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                nullptr, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, nullptr);
            if (opened == INVALID_HANDLE_VALUE)
                return false;
            CloseHandle(opened);
            return true;
        }, [this, key](std::expected<bool, StorageOutcome> opened)
        {
            if (auto probe = rootProbes.find(key); probe != rootProbes.end())
            {
                probe->second.pending = false;
            }
            // The root opened, so the file work that waited for it runs again
            // from the next maintenance pass. An absent drive keeps it
            // waiting.
            if (!opened || !*opened)
                return;
            fileWork.Opened([this, &key](auto const& folder) { return NoticeKey(folder) == key; });
        });
    }
}

void Engine::State::ReloadStorage(lt::torrent_handle const& handle, Replacement& replacement)
{
    session->remove_torrent(handle);
    // Native resume data omits the subscription to status updates.
    replacement.params.flags |= lt::torrent_flags::update_subscribe;
    replacement.params.root_key = RootOf(replacement.params.save_path);
    replacement.handle = session->add_torrent(replacement.params, replacement.error);
    if (replacement.error)
    {
        return;
    }
    replacement.statusAt = lt::clock_type::now();
    replacement.status = replacement.handle.status(routineQuery);
}

lt::add_torrent_params Engine::State::PrepareReload(lt::torrent_handle const& handle, std::stop_token stop)
{
    auto params = handle.get_resume_data(lt::torrent_handle::save_info_dict);
    params.flags &= ~(lt::torrent_flags::seed_mode | lt::torrent_flags::auto_managed);
    params.flags |= lt::torrent_flags::paused;
    // The paused torrent issues no disk job after this release.
    ReleaseFiles({handle});
    if (stop.stop_requested())
        throw std::runtime_error("shutting_down");
    return params;
}

void Engine::State::SwapHandle(Torrent& torrent, Replacement& replacement)
{
    handles.erase(torrent.handle);
    seedQueries.erase(torrent.handle);
    torrent.queries.clear();
    torrent.pendingCheckpoint.reset();
    torrent.checkpointPhase = CheckpointPhase::Idle;
    torrent.checkReads = CheckReads::None;
    torrent.released = {};
    torrent.checkTurn.reset();
    // The removed handle never confirms its write.
    if (torrent.cacheWrite == CacheWrite::Flushing)
    {
        torrent.cacheWrite = CacheWrite::Pending;
    }
    torrent.completion.Replaced();
    // The add claims the pieces of its parameters, which libtorrent judges
    // anew; AddRestored keeps those of a torrent that waits.
    torrent.kept.reset();
    if (replacement.error)
    {
        // RestorePending adds the torrent again from these parameters.
        torrent.WaitForAdd(std::move(replacement.params));
    }
    else
    {
        torrent.kept = Claimed(replacement.params);
        torrent.Attach(replacement.handle,
            StorageRootOf(replacement.params.save_path, replacement.params.root_key));
        torrent.status = std::move(replacement.status);
        torrent.statusAt = replacement.statusAt;
        torrent.diskError = torrent.status.errc;
        if (torrents.contains(torrent.torrentId))
        {
            handles.emplace(torrent.handle, &torrent);
        }
        ApplyPolicy(torrent.handle);
        if (torrent.facts.trackers)
        {
            torrent.handle.replace_trackers(*torrent.facts.trackers);
        }
    }
    Invalidate(torrent.torrentId);
    statusPending = true;
    queuePending = true;
    // Only now, with the new handle or its parameters in place, may the
    // control's event apply the torrent's running state.
    Steer(torrent, Control::Dropped{});
}

// libtorrent cannot forget single pieces, so the torrent reloads from its
// resume data without the pieces of the lost files. It downloads only those
// again, instead of checking every file, which can take hours. A check that a
// disk error stopped resumes the same way: its resume data holds the pieces
// checked before the failed one, and libtorrent continues the check after
// them.
void Engine::State::DropPieces(lt::add_torrent_params& params, std::vector<lt::file_index_t> const& files)
{
    if (files.empty() || !params.ti)
        return;
    DropPieces(params.have_pieces, *params.ti, files);
    DropPieces(params.verified_pieces, *params.ti, files);
    for (auto file : files)
    {
        auto range = Pieces(*params.ti, file);
        for (auto piece = range.first; piece < range.end; ++piece)
        {
            params.unfinished_pieces.erase(lt::piece_index_t(static_cast<int>(piece)));
        }
    }
    // Seed mode claims every piece.
    params.flags &= ~lt::torrent_flags::seed_mode;
}

void Engine::State::DropPieces(lt::typed_bitfield<lt::piece_index_t>& pieces, lt::torrent_info const& metadata,
    std::vector<lt::file_index_t> const& files)
{
    for (auto file : files)
    {
        auto range = Pieces(metadata, file);
        for (auto piece = range.first; piece < range.end && piece < pieces.size(); ++piece)
        {
            pieces.clear_bit(lt::piece_index_t(static_cast<int>(piece)));
        }
    }
}

std::optional<lt::typed_bitfield<lt::piece_index_t>> Engine::State::Claimed(lt::add_torrent_params const& params)
{
    if (params.have_pieces.none_set())
        return std::nullopt;
    return params.have_pieces;
}

void Engine::State::Reload(Torrent& torrent, std::shared_ptr<Control::Job const> job)
{
    reloads.insert_or_assign(torrent.torrentId, std::move(job));
}

void Engine::State::SaveQuestions()
{
    if (reloads.empty() || IsShuttingDown())
        return;
    auto pending = std::exchange(reloads, {});
    auto fail = [this](decltype(pending) const& failed, Problem const& problem)
    {
        for (auto const& [id, job] : failed)
        {
            if (auto torrent = FindWorking(id); torrent && torrent->control.Running() == job)
                Steer(*torrent, Control::Reloaded{job, problem});
        }
    };
    if (!changes.Queue([this, pending, fail]
    {
        std::vector<std::string> ids;
        std::map<std::string, Facts::Lost> found;
        std::map<std::string, Facts::Found> back;
        for (auto const& [id, job] : pending)
        {
            auto entry = torrents.find(id);
            if (entry == torrents.end() || entry->second.control.Running() != job)
                continue;
            auto const& torrent = entry->second;
            auto metadata = torrent.Metadata();
            auto chosen = torrent.ChosenPriorities(metadata);
            // libtorrent no longer calls a rejected add finished, so the kept
            // pieces tell whether it was.
            bool finished = torrent.status.is_finished;
            if (torrent.kept && metadata && !finished)
            {
                finished = true;
                for (auto file : metadata->layout().file_range())
                {
                    auto item = static_cast<std::size_t>(static_cast<int>(file));
                    if (item < chosen.size() && chosen[item] != lt::dont_download &&
                        metadata->layout().file_size(file) > 0 && !Complete(*metadata, file, *torrent.kept))
                    {
                        finished = false;
                        break;
                    }
                }
            }
            ids.push_back(id);
            found.emplace(id, Facts::Lost{torrent.control.Lost(), std::move(chosen), finished});
            // Files that a search found back in their place leave the
            // question; the rebuild gives their pieces back.
            back.emplace(id, Facts::Found{{torrent.returned.begin(), torrent.returned.end()}});
        }
        CommitFacts(ids, [found, back](std::string const& id, Facts& facts)
        {
            facts.Revise(back.at(id));
            facts.Revise(found.at(id));
        }, [this, pending, fail](Outcome outcome, auto const&)
        {
            if (outcome.error)
            {
                log.Write("storage", "", "question_failed");
                fail(pending, Problem::From(outcome, ProblemKind::StorageFailed));
                return;
            }
            for (auto const& [id, job] : pending)
            {
                auto torrent = FindWorking(id);
                if (!torrent || torrent->control.Running() != job)
                    continue;
                // A removed torrent is not added again; its removal ends the
                // handle, so the reload has nothing left to do.
                if (!torrents.contains(id))
                {
                    Steer(*torrent, Control::Reloaded{job});
                    continue;
                }
                // The files that joined the question may have moved.
                if (!torrent->control.Lost().empty())
                    Request(torrent->search);
                Rebuild(*torrent, job);
            }
        });
    }))
    {
        for (auto const& [id, job] : pending)
            log.Write("busy", id, "question");
        fail(pending, Problem{ProblemKind::StorageOverloaded});
    }
}

void Engine::State::Rebuild(Torrent& torrent, std::shared_ptr<Control::Job const> job)
{
    auto id = torrent.torrentId;
    auto handle = torrent.handle;
    auto params = std::make_shared<lt::add_torrent_params>();
    // The drive's worker does only what waits on the drive: the resume data
    // and the release. The engine thread, which owns the handle, replaces it.
    // After a rejected add the handle has no pieces, so the reload builds
    // from those the engine kept. The add uses the saved priorities, so the
    // torrent requests nothing for a lost file.
    VolumeWorker(torrent.facts.savePath).Run([this, handle, params, lost = torrent.control.Lost(), kept = torrent.kept,
        priorities = torrent.ChosenPriorities(torrent.Metadata()), returned = torrent.returned,
        records = torrent.records, stop = exitStop.get_token()]
    {
        *params = PrepareReload(handle, stop);
        if (kept)
        {
            params->have_pieces = *kept;
            params->verified_pieces.clear();
        }
        params->file_priorities = priorities;
        // Files back in their place give back the pieces that they and the
        // neighbours they share pieces with prove, so nothing is read.
        if (!returned.empty() && params->ti)
        {
            std::set<lt::file_index_t> candidates(returned.begin(), returned.end());
            for (auto const& [file, record] : records)
            {
                auto range = Pieces(*params->ti, file);
                if (std::any_of(returned.begin(), returned.end(), [&](auto back)
                {
                    auto shared = Pieces(*params->ti, back);
                    return range.first < shared.end && shared.first < range.end;
                }))
                {
                    candidates.insert(file);
                }
            }
            auto counted = Counted(*params->ti, Prove(*params, candidates, records, false));
            if (params->have_pieces.size() < counted.size())
                params->have_pieces.resize(counted.size(), false);
            for (int piece = 0; piece < counted.size(); ++piece)
            {
                if (counted.get_bit(lt::piece_index_t(piece)))
                    params->have_pieces.set_bit(lt::piece_index_t(piece));
            }
        }
        DropPieces(*params, lost);
        params->flags &= ~(lt::torrent_flags::no_verify_files | lt::torrent_flags::upload_mode);
    }, [this, id, handle, job, params](StorageOutcome outcome)
    {
        auto torrent = FindWorking(id);
        if (!torrent || torrent->handle != handle || torrent->control.Running() != job)
            return;
        // Exit saves the torrent through its old handle, without the pieces
        // of the lost files, because each checkpoint drops them until a
        // reload succeeds.
        if (IsShuttingDown())
            return;
        if (outcome.failure)
        {
            if (outcome.failure == StorageFailure::Overloaded)
                log.Write("busy", id, "reload");
            else
                log.Write("storage", id, outcome.detail);
            Steer(*torrent, Control::Reloaded{job, Problem::From(outcome, ProblemKind::StorageFailed)});
            return;
        }
        // A removed torrent is not added again; its removal ends the handle,
        // so the reload has nothing left to do.
        if (!torrents.contains(id))
        {
            Steer(*torrent, Control::Reloaded{job});
            return;
        }
        Replacement replacement{.params = std::move(*params)};
        ReloadStorage(handle, replacement);
        SwapHandle(*torrent, replacement);
        if (replacement.error)
        {
            log.Write("storage", id, replacement.error.message());
            Steer(*torrent, Control::Reloaded{job, Problem::From(replacement.error)});
            return;
        }
        torrent->unsaved = true;
        torrent->returned.clear();
        // The lost files download again, so none of them takes its final
        // name before it is complete.
        for (auto file : torrent->control.Lost())
        {
            torrent->completedFiles.erase(file);
        }
        Steer(*torrent, Control::Reloaded{job});
    });
}
}
