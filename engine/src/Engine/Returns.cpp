#include "Engine/State.h"
#include <Windows.h>
#include <algorithm>
#include <set>
#include <system_error>

// The give-backs: the files that an abandoned move placed at its destination
// go back to the save folder.
namespace tt
{
std::string const& Engine::State::Returning::TorrentId() const
{
    return std::visit([](auto const& target) -> std::string const& { return target.torrentId; }, target);
}

bool Engine::State::Abandoning(std::string const& id) const
{
    return std::any_of(returning.begin(), returning.end(), [&id](Returning const& running)
        { return std::holds_alternative<Returning::Listed>(running.target) && running.TorrentId() == id; });
}

void Engine::State::AbandonMove(Torrent& torrent)
{
    if (!Abandoning(torrent.torrentId))
    {
        std::vector<FileWork::Use> uses;
        if (auto const& marker = torrent.facts.marker)
            uses = {{marker->destination, torrent.torrentId}, {torrent.facts.savePath, torrent.torrentId}};
        auto job = fileWork.Start(WorkKind::GiveBack, std::move(uses));
        job->turn = ++turns;
        returning.push_back({Returning::Listed{torrent.torrentId}, std::move(job)});
    }
    torrent.ApplyIntent();
}

void Engine::State::ContinueReturns()
{
    if (IsShuttingDown())
        return;
    for (auto running = returning.begin(); running != returning.end();)
    {
        auto const& job = *running->job;
        if (job.Phase() == JobPhase::Running)
        {
            ++running;
            continue;
        }
        auto id = running->TorrentId();
        if (auto task = std::get_if<Task::Return>(&running->target))
        {
            auto torrent = FindWorking(id);
            // Removed returns unblock deletion, which takes no drive turn.
            if (job.Phase() == JobPhase::Queued && (!torrent || !torrent->FilesBusy()) &&
                NamesReady(Utf8(task->root.wstring())))
                StartReturn(running++);
            else
                ++running;
            continue;
        }
        auto& torrent = torrents.at(id);
        // While its give-back waits for its root or for the person, its path
        // work keeps other work off the files it has not given back, and the
        // person's waiting Move shows why it does not start.
        if (job.Phase() != JobPhase::Queued)
        {
            if (torrent.waitingMove)
            {
                auto refusal = job.Failure() ? *job.Failure() :
                    Problem{ProblemKind::DownloadPathUnavailable, job.Unanswered()};
                if (torrent.waitingMove->refusal != refusal)
                {
                    torrent.waitingMove->refusal = std::move(refusal);
                    Invalidate(torrent.torrentId);
                }
            }
            ++running;
            continue;
        }
        // After a Retry the give-back waits again, so its failure no longer
        // explains the waiting Move.
        if (torrent.waitingMove && torrent.waitingMove->refusal)
        {
            torrent.waitingMove->refusal.reset();
            Invalidate(torrent.torrentId);
        }
        if (running->returned)
        {
            SaveReturn(running++);
            continue;
        }
        if (torrent.PathWork() != PathWork::Abandon)
        {
            ++running;
            continue;
        }
        if (torrent.facts.marker)
        {
            // AssignDrives starts it in its turn for its drives.
            if (torrent.Metadata())
            {
                ++running;
                continue;
            }
            // Without its metadata the torrent cannot say which files the
            // move placed, so its marker stays for the person.
            log.Write("move", torrent.torrentId, "abandon_unknown");
        }
        running = returning.erase(running);
        torrent.ApplyIntent();
    }
}

bool Engine::State::GiveBackReady(Torrent const& torrent) const
{
    auto const& marker = torrent.facts.marker;
    return torrent.PathWork() == PathWork::Abandon && marker && torrent.Metadata() &&
        NamesReady(marker->destination) && !torrent.control.Busy() && !torrent.NameWork();
}

std::optional<Engine::State::Task::Return> Engine::State::GiveBackOf(Torrent const& torrent) const
{
    auto const& marker = torrent.facts.marker;
    if (!marker || marker->stage == MoveStage::Staged ||
        std::any_of(returning.begin(), returning.end(), [&torrent](Returning const& running)
            { return running.returned && running.TorrentId() == torrent.torrentId; }))
        return std::nullopt;
    std::set<std::filesystem::path, decltype(&PathBefore)> found(PathBefore);
    for (auto const& path : marker->found)
        found.insert(FullPath(Wide(path)));
    auto files = Relocated(marker->destination, torrent);
    std::erase_if(files, [&found](Payload::File const& file) { return found.contains(file.destination); });
    if (files.empty())
        return std::nullopt;
    return Task::Return{torrent.torrentId, torrent.Name(), FullPath(Wide(marker->destination)), std::move(files)};
}

std::vector<Payload::File> Engine::State::Unshared(std::vector<Payload::File> files, std::string const& id) const
{
    std::vector<std::filesystem::path> destinations;
    for (auto const& file : files)
        destinations.push_back(file.destination);
    auto used = UsedFiles(destinations, id);
    std::erase_if(files, [&used](Payload::File const& file) { return used.contains(file.destination); });
    return files;
}

std::vector<Payload::File> Engine::State::Returned(Torrent const& torrent) const
{
    auto returned = GiveBackOf(torrent);
    return returned ? Unshared(std::move(returned->files), torrent.torrentId) : std::vector<Payload::File>{};
}

std::expected<GivenBack, std::string> Engine::State::GiveBack(std::vector<Payload::File> const& files,
    std::vector<std::string> const& folders, std::stop_token stop, std::atomic<std::uint64_t>& done)
{
    // Nothing to give back waits for no root.
    if (files.empty())
        return GivenBack::Deleted;
    auto given = GivenBack::Deleted;
    auto unanswered = Reach(folders, [&]
    {
        std::vector<std::filesystem::path> copies;
        for (auto const& file : files)
        {
            if (stop.stop_requested())
            {
                given = GivenBack::Stopped;
                return;
            }
            ++done;
            if (auto partial = Payload::Partial(file.destination); Present(partial))
                copies.push_back(partial);
            if (!Present(file.destination))
                continue;
            // Beside its source, only a complete copy is the move's.
            if (Present(file.source))
            {
                if (Payload::IsCopy(file))
                    copies.push_back(file.destination);
                continue;
            }
            std::filesystem::create_directories(Payload::Extended(file.source.parent_path()));
            if (!MoveFileExW(Payload::Extended(file.destination).c_str(), Payload::Extended(file.source).c_str(), 0))
                throw std::system_error(static_cast<int>(GetLastError()), std::system_category(),
                    Utf8(file.destination.wstring()));
            given = GivenBack::Renamed;
        }
        Erase(copies, DeletionMode::Permanent, {FullPath(Wide(folders.front()))}, stop);
        // A renamed file is in no copy, so its folder goes here. Neither the
        // destination nor the save folder goes, also where one holds the other.
        std::vector<std::filesystem::path> destinations;
        for (auto const& file : files)
            destinations.push_back(file.destination);
        std::vector<std::filesystem::path> roots;
        for (auto const& folder : folders)
            roots.push_back(FullPath(Wide(folder)));
        Prune(destinations, roots);
        if (stop.stop_requested())
            given = GivenBack::Stopped;
    });
    if (unanswered)
        return std::unexpected(std::move(*unanswered));
    return given;
}

void Engine::State::AddGiveBack(Task::Return task)
{
    auto found = std::find_if(returning.begin(), returning.end(),
        [&task](Returning const& running) { return running.TorrentId() == task.torrentId; });
    if (found != returning.end())
    {
        found->target = std::move(task);
        found->job->turn = 0;
        return;
    }
    std::vector<FileWork::Use> uses{{Utf8(task.root.wstring()), task.torrentId}};
    if (!task.files.empty())
        uses.push_back({Utf8(task.files.front().source.parent_path().wstring()), task.torrentId});
    auto job = fileWork.Start(WorkKind::GiveBack, std::move(uses));
    returning.push_back({std::move(task), std::move(job)});
}

void Engine::State::RemoveReturn(Torrent const& torrent, std::optional<Task::Return> task)
{
    if (task)
    {
        AddGiveBack(std::move(*task));
        return;
    }
    auto found = std::find_if(returning.begin(), returning.end(),
        [&torrent](Returning const& running) { return running.TorrentId() == torrent.torrentId; });
    if (found == returning.end())
        return;
    if (found->job->Phase() == JobPhase::Running)
    {
        // Even an empty return can still be releasing storage or saving its
        // result. Removal keeps that continuation's record alive.
        AddGiveBack({torrent.torrentId, torrent.Name(),
            FullPath(Wide(torrent.facts.marker ? torrent.facts.marker->destination : torrent.facts.savePath)), {}});
    }
    else
        returning.erase(found);
}

void Engine::State::StartReturn(std::list<Returning>::iterator running)
{
    auto id = running->TorrentId();
    auto torrent = std::holds_alternative<Returning::Listed>(running->target) ? &torrents.at(id) : nullptr;
    auto files = torrent ?
        (torrent->facts.marker->stage == MoveStage::Staged ? std::vector<Payload::File>{} : Returned(*torrent)) :
        Unshared(std::get<Task::Return>(running->target).files, id);
    auto& job = *running->job;
    job.Run();
    job.worker = std::make_shared<Store>(wake);
    job.progress = std::make_shared<Payload::Progress>();
    auto run = [this, running, worker = job.worker, progress = job.progress, files = std::move(files),
        folders = job.Folders(), handle = torrent ? torrent->handle : lt::torrent_handle{}]
    {
        worker->Run([this, handle, files, folders, progress, stop = exitStop.get_token()]
        {
            if (handle.is_valid())
                ReleaseFiles({handle});
            progress->placing = true;
            return GiveBack(files, folders, stop, progress->done);
        }, [this, running](GiveBackTry given)
        {
            EndReturn(running, std::move(given));
        });
    };
    // A replacement Move also gives files back, without a saved Abandon
    // answer. Save that obligation before the first rename, along with the check.
    if (!torrent || torrent->facts.marker->stage == MoveStage::Staged ||
        (torrent->facts.marker->stage == MoveStage::Returning && torrent->facts.verifyFiles))
    {
        run();
        return;
    }
    if (!changes.Queue([this, running, id, run]
    {
        if (std::holds_alternative<Task::Return>(running->target))
        {
            run();
            return;
        }
        CommitFacts({id}, [](std::string const&, Facts& facts)
        {
            facts.marker->BeginReturn();
            facts.verifyFiles = true;
        }, [this, running, run](Outcome outcome, auto const&)
        {
            if (outcome.error)
                ReturnSaveFailed(running, outcome);
            else
                run();
        });
    }))
        ReturnSaveFailed(running, {ErrorCode::Overloaded});
}

void Engine::State::ReturnSaveFailed(std::list<Returning>::iterator running, Outcome const& outcome)
{
    log.Write("move", running->TorrentId(), outcome.detail);
    EndReturn(running, std::unexpected(StorageOutcome{
        .failure = outcome.error == ErrorCode::Overloaded ? StorageFailure::Overloaded : StorageFailure::Failed,
        .detail = outcome.detail}));
}

void Engine::State::EndReturn(std::list<Returning>::iterator running, GiveBackTry given)
{
    auto id = running->TorrentId();
    auto end = EndTry(*running->job, running->retried, given);
    if (end == GiveBackEnd::Stopped)
        return;
    if (end != GiveBackEnd::Ended)
    {
        log.Write("move", id, end == GiveBackEnd::Failed ? "give_back_failed" :
            running->job->Phase() == JobPhase::Unanswered ? "return_unreachable" : "give_back_retry");
        if (end == GiveBackEnd::Failed && std::holds_alternative<Returning::Listed>(running->target))
        {
            auto& torrent = torrents.at(id);
            if (!torrent.waitingMove)
                EndMove(torrent, Problem{ProblemKind::MoveInterrupted, given.error().detail}, MoveCause::Person);
        }
        return;
    }
    if (std::holds_alternative<Task::Return>(running->target))
    {
        returning.erase(running);
        ContinueDeletion();
        return;
    }
    running->returned = **given;
    SaveReturn(running);
}

void Engine::State::SaveReturn(std::list<Returning>::iterator running)
{
    auto id = running->TorrentId();
    running->job->Run();
    auto settle = [this, running, id](Outcome outcome)
    {
        // A removal can commit while terminal settlement waits in the queue.
        // It inherits the completed operation, never another disk try.
        if (std::holds_alternative<Task::Return>(running->target))
        {
            returning.erase(running);
            ContinueDeletion();
            return;
        }
        if (outcome.error)
        {
            ReturnSaveFailed(running, outcome);
            return;
        }
        returning.erase(running);
        if (auto torrent = FindWorking(id))
        {
            EndMove(*torrent, std::nullopt, MoveCause::Person);
            torrent->ApplyIntent();
        }
    };
    if (!changes.Queue([this, running, id, settle]
    {
        if (std::holds_alternative<Task::Return>(running->target))
        {
            settle({});
            return;
        }
        CommitFacts({id}, [renamed = running->returned == GivenBack::Renamed](std::string const&, Facts& facts)
        {
            if (!facts.marker)
                return;
            facts.marker.reset();
            facts.verifyFiles |= renamed;
        }, [settle](Outcome outcome, auto const&) { settle(std::move(outcome)); });
    }))
    {
        log.Write("busy", id, "give_back");
        settle({ErrorCode::Overloaded});
    }
}

GiveBackEnd Engine::State::EndTry(FileWork::Job& job, bool& retried, GiveBackTry const& given)
{
    // The job still runs until the next start continues it.
    if (given && *given && **given == GivenBack::Stopped)
        return GiveBackEnd::Stopped;
    // A root that went away starts a new episode, with its own retry.
    if (given && !*given)
    {
        job.Await(given->error());
        retried = false;
        return GiveBackEnd::Again;
    }
    if (given)
    {
        job.Settle();
        return GiveBackEnd::Ended;
    }
    job.Queue();
    // A held file or a refused access while every root answers is no matter
    // of the root, so no probe answers it: one retry at once, and then the
    // person decides.
    if (!std::exchange(retried, true))
        return GiveBackEnd::Again;
    auto const& error = given.error();
    auto failure = error.cause ? Problem::From(error.cause) : Problem::From(error, ProblemKind::TorrentError);
    if (failure.detail.empty())
        failure.detail = error.detail;
    job.Fail(std::move(failure));
    return GiveBackEnd::Failed;
}

void Engine::State::RetryGiveBack(Torrent& torrent)
{
    for (auto& running : returning)
    {
        if (running.TorrentId() != torrent.torrentId || running.job->Phase() != JobPhase::Failed)
            continue;
        running.job->Queue();
        torrent.moveError.reset();
        Invalidate(torrent.torrentId);
        return;
    }
}

void Engine::State::RetryGiveBacks()
{
    for (auto& running : returning)
    {
        if (std::holds_alternative<Task::Return>(running.target) && running.job->Phase() == JobPhase::Failed)
            running.job->Queue();
    }
}

bool Engine::State::GiveBackFailed(std::string const& id) const
{
    return std::any_of(returning.begin(), returning.end(), [&id](Returning const& running)
        { return running.TorrentId() == id && running.job->Phase() == JobPhase::Failed; });
}
}
