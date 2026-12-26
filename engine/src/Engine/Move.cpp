#include "Engine/State.h"
#include <algorithm>

namespace tt
{
namespace
{
constexpr std::size_t requestLimit = 64;
}

Outcome Engine::State::CheckDestination(std::string const& destination)
{
    Outcome outcome;
    auto absent = Reach({destination}, [&]
    {
        if (!Usable(Wide(destination), {}, true, 0))
            outcome.error = ErrorCode::InvalidDestination;
    });
    if (absent)
        outcome.error = ErrorCode::MoveDestinationUnavailable;
    return outcome;
}

void Engine::State::CheckDestination(std::string const& destination, std::function<void(Outcome)> completion)
{
    if (!IsAbsolute(destination))
    {
        completion({ErrorCode::InvalidDestination});
        return;
    }
    if (destinationChecks.size() >= requestLimit)
    {
        completion({ErrorCode::Overloaded});
        return;
    }
    destinationChecks.push_back({destination, std::move(completion)});
    ContinueDestinationChecks();
    locations.ContinueLookups();
}

void Engine::State::ContinueDestinationChecks()
{
    for (auto pending = destinationChecks.begin(); pending != destinationChecks.end();)
    {
        if (auto refusal = Refusal())
        {
            auto completion = std::move(pending->completion);
            pending = destinationChecks.erase(pending);
            completion({*refusal});
            continue;
        }
        if (!locations.Locate(pending->destination))
        {
            ++pending;
            continue;
        }
        auto request = std::move(*pending);
        pending = destinationChecks.erase(pending);
        auto destination = request.destination;
        locations.VolumeWorker(destination).Run([destination] { return CheckDestination(destination); },
            [this, request = std::move(request)](std::expected<Outcome, StorageOutcome> checked)
        {
            if (auto refusal = Refusal())
            {
                request.completion({*refusal});
                return;
            }
            request.completion(checked ? std::move(*checked) : checked.error().ToOutcome(ErrorCode::InvalidDestination));
        });
    }
}

void Engine::State::StartMove(std::vector<std::string> const& ids, std::string const& destination, MoveStart start,
    std::function<void(Outcome)> accepted, MoveMode mode)
{
    // Checked before busy files, so a move that waits for them has a folder
    // it can use.
    if (!IsAbsolute(destination))
    {
        accepted({ErrorCode::InvalidDestination});
        return;
    }
    // A member whose cut move placed files in another folder gives them back
    // first, so no file stays in a folder that no marker records. Its path
    // work keeps this move waiting until then. Without metadata it cannot
    // name those files, and the move waits for the metadata.
    for (auto const& id : ids)
    {
        auto& torrent = torrents.at(id);
        auto const& marker = torrent.facts.marker;
        if (mode == MoveMode::Files && marker && marker->stage != MoveStage::Staged && !SameFolder(marker->destination, destination) &&
            !torrent.PathWork() && !torrent.waiting && !torrent.Paths().empty())
        {
            AbandonMove(torrent);
        }
    }
    if (auto ready = FilesReady(ids, destination, mode); ready.error)
    {
        accepted(std::move(ready));
        return;
    }
    if (mode == MoveMode::Files && !FileScope(ids).shared.empty())
    {
        accepted({ErrorCode::SharedFiles});
        return;
    }
    // Each file has one destination and each destination one file: a file
    // reached at two paths would leave one member without it once the other
    // member's move renames or deletes it.
    std::map<std::filesystem::path, std::filesystem::path, decltype(&PathBefore)> sources(PathBefore);
    std::map<std::filesystem::path, std::filesystem::path, decltype(&PathBefore)> targets(PathBefore);
    std::vector<std::filesystem::path> destinations;
    Move moving;
    moving.ids = ids;
    moving.destination = destination;
    moving.mode = mode;
    if (auto const& first = torrents.at(ids.front()).waitingMove; start == MoveStart::Waited && first &&
        std::all_of(ids.begin(), ids.end(), [this, cause = first->cause](auto const& id)
        {
            auto const& waiting = torrents.at(id).waitingMove;
            return waiting && waiting->cause == cause;
        }))
    {
        moving.cause = first->cause;
        moving.announced = first->announced;
    }
    // Members whose interrupted move checked this destination.
    std::vector<std::string> continued;
    std::vector<FileWork::Use> uses;
    for (auto const& id : ids)
    {
        auto const& torrent = torrents.at(id);
        auto const& marker = torrent.facts.marker;
        uses.push_back({moving.destination, id});
        if (mode == MoveMode::Files)
            uses.push_back({torrent.facts.savePath, id});
        if (mode == MoveMode::Files && marker)
            moving.recovering.push_back(id);
        if (mode == MoveMode::Files && marker && marker->stage != MoveStage::Staged && SameFolder(marker->destination, destination))
            continued.push_back(id);
        auto physical = torrent.Paths();
        auto from = FilePaths(torrent, torrent.facts.savePath, false);
        auto to = FilePaths(torrent, destination, false);
        for (auto const& path : physical)
        {
            auto source = FullPath(std::filesystem::path(Wide(torrent.facts.savePath)) / path);
            auto target = FullPath(std::filesystem::path(Wide(destination)) / path);
            auto [known, inserted] = sources.emplace(target, source);
            auto [mapped, added] = targets.emplace(source, target);
            if ((!inserted && !SamePath(known->second, source)) || (!added && !SamePath(mapped->second, target)))
            {
                accepted({ErrorCode::DestinationConflict});
                return;
            }
            moving.shared |= !inserted;
        }
        moving.holds.insert(moving.holds.end(), from.begin(), from.end());
        moving.holds.insert(moving.holds.end(), to.begin(), to.end());
        auto logical = FilePaths(torrent, destination);
        auto origins = FilePaths(torrent, torrent.facts.savePath);
        moving.holds.insert(moving.holds.end(), logical.begin(), logical.end());
        moving.holds.insert(moving.holds.end(), origins.begin(), origins.end());
        destinations.insert(destinations.end(), to.begin(), to.end());
        destinations.insert(destinations.end(), logical.begin(), logical.end());
    }
    SortUnique(destinations);
    for (auto const& [otherId, other] : torrents)
    {
        if (Contains(ids, otherId))
        {
            continue;
        }
        auto outside = Footprint(other);
        if (std::any_of(outside.begin(), outside.end(), [&destinations](auto const& path)
            { return std::binary_search(destinations.begin(), destinations.end(), path, PathBefore); }))
        {
            accepted({ErrorCode::DestinationInUse, other.Name()});
            return;
        }
    }
    // Checked after the refusals that the person can act on, so a move that
    // waits for its drives can still start once they are free. A move that
    // waited checks again, because a job can start between the drive pass
    // that gave it its turn and this start.
    if (!DrivesFree(ids, destination, start == MoveStart::Waited, mode))
    {
        accepted({ErrorCode::FilesBusy});
        return;
    }
    // A continued member keeps its checked destination and the proof of its
    // unfinished copy, so a failure before the next check still lets a later
    // move keep its complete copies and continue the unfinished one.
    moving.job = fileWork.Start(WorkKind::Move, std::move(uses));
    moving.job->Run();
    moving.job->worker = std::make_shared<Store>(wake);
    auto& started = moves.emplace_back(std::move(moving));
    for (auto const& id : ids)
    {
        auto& torrent = torrents.at(id);
        torrent.ApplyIntent();
    }
    CommitFacts(ids, [destination, continued, mode](std::string const& id, Facts& facts)
    {
        // The task records the new download. Until it succeeds the marker
        // still names the files placed by the physical move.
        if (mode == MoveMode::Download && facts.marker && facts.marker->stage != MoveStage::Staged)
            return;
        facts.marker = Contains(continued, id) ?
            Facts::Marker{destination, MoveStage::Placing, facts.marker->copy, facts.marker->found} :
            Facts::Marker{destination};
        facts.marker->mode = mode;
    }, [this, &started, accepted](Outcome outcome, auto const&)
    {
        if (outcome.error)
        {
            auto ids = started.ids;
            moves.remove_if([&started](Move const& other) { return &other == &started; });
            for (auto const& id : ids)
            {
                auto& torrent = torrents.at(id);
                torrent.ApplyIntent();
            }
            accepted(std::move(outcome));
            return;
        }
        Unask(started.ids, TaskKind::Move);
        for (auto const& id : started.ids)
        {
            auto& torrent = torrents.at(id);
            // The latest move the person asked for replaces one that waited.
            torrent.waitingMove.reset();
            std::erase_if(returning, [&id](Returning const& running)
                { return std::holds_alternative<Returning::Listed>(running.target) && running.TorrentId() == id; });
            torrent.moveError.reset();
            Steer(torrent, Control::MoveStarted{started.cause == MoveCause::Final});
            torrent.ApplyIntent();
        }
        PrepareMove(started);
        accepted({});
    }, CommitScope::FactsAndTasks);
}

void Engine::State::StartWaitingMove(std::vector<std::string> const& ids, std::string const& destination)
{
    changes.Queue([this, ids, destination]
    {
        std::vector<std::string> present;
        // A started move clears the waiting moves before its completion runs,
        // so each follow is known beforehand.
        std::set<std::string> follows;
        auto mode = MoveMode::Files;
        for (auto const& id : ids)
        {
            auto found = torrents.find(id);
            if (found != torrents.end() && found->second.waitingMove &&
                SameFolder(found->second.waitingMove->destination, destination))
            {
                auto member = found->second.waitingMove->mode;
                if (present.empty())
                    mode = member;
                if (member == mode)
                {
                    present.push_back(id);
                    if (found->second.waitingMove->cause == MoveCause::Follow)
                        follows.insert(id);
                }
            }
        }
        if (present.empty())
            return;
        StartMove(present, destination, MoveStart::Waited, [this, present, follows, destination](Outcome outcome)
        {
            if (DelaysMove(outcome))
                return;
            for (auto const& id : present)
            {
                auto found = torrents.find(id);
                if (found == torrents.end())
                    continue;
                // A refused follow leaves the question open, which the
                // person answers; the person never asked for the move.
                found->second.waitingMove.reset();
                if (outcome.error && follows.contains(id))
                {
                    found->second.failedFollow = destination;
                    log.Write("follow", id, ToString(outcome.error.value()));
                }
                else if (outcome.error)
                    RefuseMove(found->second, outcome);
            }
        }, mode);
    });
}

bool Engine::State::DelaysMove(Outcome const& outcome)
{
    return outcome.error == ErrorCode::FilesBusy || outcome.error == ErrorCode::MetadataUnavailable;
}

// Shows on the torrent, and once as a toast, why a move that the person is
// not waiting on could not start. A move that still waits keeps the refusal
// on its wait; otherwise the move failed.
void Engine::State::RefuseMove(Torrent& torrent, Outcome const& outcome)
{
    auto& refused = torrent.waitingMove ? torrent.waitingMove->refusal : torrent.moveError;
    bool shown = torrent.waitingMove ? std::exchange(torrent.waitingMove->metadataNotified, true) :
        refused && refused->refusal == outcome.error;
    refused = Problem{ProblemKind::MoveFailed, outcome.detail, outcome.error};
    // A wait that now names another torrent is the same problem, so the
    // status update does not report it again.
    torrent.notifiedError = refused;
    if (!shown)
        Notify(ToastKind::Error, torrent, outcome.detail, refused->Code());
}

void Engine::State::PrepareMove(Move& moving)
{
    if (moving.mode == MoveMode::Download)
    {
        moving.phase = MovePhase::Preflight;
        moving.job->worker->Run([destination = moving.destination]() -> std::optional<Problem>
        {
            auto outcome = CheckDestination(destination);
            if (outcome.error == ErrorCode::MoveDestinationUnavailable)
                return Problem{ProblemKind::MoveDestinationUnavailable, destination};
            if (outcome.error)
                return Problem{ProblemKind::MoveFailed, destination, outcome.error};
            return std::nullopt;
        }, [this, &moving](std::expected<std::optional<Problem>, StorageOutcome> checked)
        {
            if (IsShuttingDown())
                return;
            if (!checked)
                FailMove(moving, Problem::From(checked.error(), ProblemKind::MoveFailed));
            else if (*checked)
                FailMove(moving, **checked);
            else
            {
                moving.phase = MovePhase::Ready;
                ContinueMove(moving);
            }
        });
        return;
    }
    struct Location
    {
        std::string torrentId;
        std::filesystem::path source;
        std::filesystem::path destination;
        std::filesystem::path logicalSource;
        std::filesystem::path logicalDestination;
        std::uintmax_t size;
        bool continued;
    };
    std::vector<Location> files;
    std::vector<lt::torrent_handle> handles;
    std::map<std::string, std::string> roots;
    std::map<std::string, lt::torrent_handle> owners;
    for (auto const& id : moving.ids)
    {
        auto const& torrent = Working(id);
        handles.push_back(torrent.handle);
        roots.emplace(id, ProbeFolder(torrent));
        owners.emplace(id, torrent.handle);
        auto physical = torrent.Paths();
        auto logical = torrent.Paths(true);
        // Only a continued member starts with its destination checked.
        bool continued = torrent.facts.marker->stage != MoveStage::Staged;
        auto const& layout = torrent.names->metadata->layout();
        std::size_t position = 0;
        for (auto index : layout.file_range())
        {
            if (layout.pad_file_at(index))
                continue;
            auto source = std::filesystem::path(Wide(torrent.facts.savePath));
            auto destination = std::filesystem::path(Wide(moving.destination));
            files.push_back({id, FullPath(source / physical[position]), FullPath(destination / physical[position]),
                FullPath(source / logical[position]), FullPath(destination / logical[position]),
                static_cast<std::uintmax_t>(layout.file_size(index)), continued});
            ++position;
        }
    }
    moving.phase = MovePhase::Preflight;
    // The files already at the destination, and of those the ones that no
    // copy of the torrent's own files put there.
    struct Destination
    {
        std::vector<std::filesystem::path> existing;
        std::vector<std::filesystem::path> found;
        std::set<std::string> checks;
        std::map<std::string, Problem> problems;
        // The sources' files whose data is gone, by member.
        std::map<std::string, std::vector<lt::file_index_t>> lost;
    };
    moving.job->worker->Run([this, handles, files, roots, owners]() -> Destination
    {
        ReleaseFiles(handles);
        // Libtorrent can leave an empty placeholder before any bytes arrive.
        auto occupied = [](std::filesystem::path const& path)
        {
            if (!Present(path))
                return false;
            auto extended = Payload::Extended(path);
            return !std::filesystem::is_regular_file(extended) || std::filesystem::file_size(extended) != 0;
        };
        Destination destination;
        std::map<std::string, bool, PathLess> answered;
        for (auto const& [id, root] : roots)
        {
            auto [known, added] = answered.try_emplace(root, false);
            if (added)
                known->second = Reachable(Wide(root));
            if (!known->second)
                destination.problems.emplace(id, Problem{ProblemKind::MoveSourceUnavailable, root});
        }
        // The move looks at its sources before it places files: libtorrent
        // takes the new folder without checking the files there, so the
        // lost files must be in the question before the move.
        for (auto const& [id, handle] : owners)
        {
            if (destination.problems.contains(id))
                continue;
            auto& lost = destination.lost[id];
            if (Reach({roots.at(id)}, [&] { lost = LostData(handle); }))
                destination.problems.emplace(id, Problem{ProblemKind::MoveSourceUnavailable, roots.at(id)});
        }
        std::vector<std::filesystem::path> stale;
        for (auto const& file : files)
        {
            if (destination.problems.contains(file.torrentId))
                continue;
            // A continued member's unfinished copy is continued; see
            // Payload::Move.
            if (auto partial = Payload::Partial(file.destination); Present(partial) && !file.continued)
                stale.push_back(partial);
            if (!Present(file.destination) && !Present(file.logicalDestination))
                continue;
            if (SamePath(file.source, file.destination))
            {
                destination.existing.push_back(file.destination);
                continue;
            }
            // A link can give one file two paths. Moving it would delete the
            // only copy as its source, so the move stops and says why.
            auto same = [](std::filesystem::path const& source, std::filesystem::path const& destination)
            {
                std::error_code ignored;
                return std::filesystem::equivalent(Payload::Extended(source), Payload::Extended(destination), ignored);
            };
            if (same(file.source, file.destination) || same(file.logicalSource, file.logicalDestination))
            {
                destination.problems.emplace(file.torrentId,
                    Problem{ProblemKind::SameLocation, Utf8(file.destination.wstring())});
                continue;
            }
            bool sourced = occupied(file.source) || occupied(file.logicalSource);
            // A continued move already established which copies it placed.
            bool alone = SamePath(file.destination, file.logicalDestination) || !Present(file.logicalDestination);
            if (file.continued && alone && Payload::IsCopy({file.source, file.destination}))
            {
                destination.existing.push_back(file.destination);
                continue;
            }
            auto const& target = Present(file.logicalDestination) ? file.logicalDestination : file.destination;
            auto extended = Payload::Extended(target);
            if (!std::filesystem::is_regular_file(extended) || std::filesystem::file_size(extended) != file.size)
            {
                destination.problems.emplace(file.torrentId,
                    Problem{ProblemKind::DestinationExists, Utf8(target.wstring())});
                continue;
            }
            // Pre-existing files stay if this move is later abandoned.
            destination.existing.push_back(file.destination);
            destination.found.push_back(file.destination);
            if (!sourced)
                destination.checks.insert(file.torrentId);
        }
        // An empty unfinished name would mask the final file after a partial move.
        for (auto const& file : files)
        {
            if (destination.problems.contains(file.torrentId))
                continue;
            if (!SamePath(file.source, file.logicalSource) && Present(file.logicalDestination) &&
                Present(file.source) && !occupied(file.source))
                stale.push_back(file.source);
        }
        Payload::Delete(stale);
        std::sort(destination.found.begin(), destination.found.end(), PathBefore);
        return destination;
    }, [this, &moving](std::expected<Destination, StorageOutcome> checked)
    {
        if (IsShuttingDown())
            return;
        if (!checked)
        {
            FailMove(moving, Problem::From(checked.error(), ProblemKind::MoveFailed));
            return;
        }
        moving.moved = std::move(checked->existing);
        moving.found = std::move(checked->found);
        moving.checks = std::move(checked->checks);
        moving.problems = std::move(checked->problems);
        // Fail before placing anything a failed member still uses.
        std::stable_partition(moving.ids.begin(), moving.ids.end(), [&moving](auto const& id)
            { return moving.problems.contains(id); });
        // The checked destination is saved before any file changes, so the
        // next launch may continue this move and keep its complete copies.
        // Its found files are saved with it, so abandoning the move leaves
        // them, and so is the question of the files the sources lost.
        if (!changes.Queue([this, &moving, lost = std::move(checked->lost)]
        {
            // ContinueMove dropped the members removed during the preflight.
            std::map<std::string, std::vector<std::string>> found;
            std::map<std::string, Facts::Lost> asked;
            for (auto const& id : moving.ids)
            {
                auto const& torrent = Working(id);
                if (auto files = lost.find(id); files != lost.end() && !files->second.empty())
                    asked.emplace(id, Facts::Lost{files->second, torrent.ChosenPriorities(torrent.Metadata()),
                        torrent.status.is_finished});
                auto paths = FilePaths(Working(id), moving.destination, false);
                auto logical = FilePaths(Working(id), moving.destination);
                paths.insert(paths.end(), logical.begin(), logical.end());
                for (auto const& path : paths)
                {
                    if (std::binary_search(moving.found.begin(), moving.found.end(), path, PathBefore))
                        found[id].push_back(Utf8(path.wstring()));
                }
            }
            CommitFacts(moving.ids, [found, asked](std::string const& id, Facts& facts)
            {
                if (auto files = asked.find(id); files != asked.end())
                    facts.Revise(files->second);
                if (!facts.marker || facts.marker->stage != MoveStage::Staged)
                    return;
                facts.marker->stage = MoveStage::Placing;
                if (auto paths = found.find(id); paths != found.end())
                    facts.marker->found = paths->second;
            }, [this, &moving, asked](Outcome outcome, auto const&)
            {
                if (outcome.error)
                {
                    FailMove(moving, Problem{ProblemKind::MoveFailed, outcome.detail});
                    return;
                }
                // Their pieces go with the move's own reload, or with the
                // reload at the new folder.
                for (auto const& [id, change] : asked)
                {
                    if (auto torrent = FindWorking(id))
                    {
                        Steer(*torrent, Control::Looked{change.files});
                        Request(torrent->search);
                    }
                }
                moving.phase = MovePhase::Ready;
                ContinueMove(moving);
            });
        }))
        {
            log.Write("busy", moving.ids[moving.current], "move");
            FailMove(moving, Problem{ProblemKind::StorageOverloaded});
        }
    });
}

void Engine::State::ContinueMoves()
{
    // A move that ends leaves the list, and only that move.
    for (auto moving = moves.begin(); moving != moves.end();)
        ContinueMove(*moving++);
}

void Engine::State::ContinueMove(Move& moving)
{
    if (moving.phase == MovePhase::Staging || moving.phase == MovePhase::Saving)
    {
        return;
    }
    // From its copy on, a worker or disk operation owns the current member.
    // Other removed members leave before their turn, so their files stay
    // where they are and their removal does not wait for the move.
    auto member = moving.ids.begin() + moving.current;
    if (moving.phase != MovePhase::Ready && moving.phase != MovePhase::Preflight)
        ++member;
    while (member != moving.ids.end())
    {
        if (torrents.contains(*member))
        {
            ++member;
            continue;
        }
        auto& torrent = Working(*member);
        torrent.facts.marker.reset();
        member = moving.ids.erase(member);
    }
    if (moving.phase != MovePhase::Ready)
        return;
    if (moving.current == moving.ids.size())
    {
        if (!moving.unavailable.empty() && moving.cause != MoveCause::Final)
            Notify({.kind = ToastKind::Error, .code = "move_source_unavailable",
                .recovery = MoveRecovery{moving.unavailable, moving.destination}});
        moves.remove_if([&moving](Move const& other) { return &other == &moving; });
        ContinueNames();
        return;
    }
    // Exit keeps the move where it is, and the saved task continues it.
    if (IsShuttingDown())
        return;
    auto const& current = Working(moving.ids.at(moving.current));
    if (auto problem = moving.problems.find(current.torrentId); problem != moving.problems.end())
    {
        FailMove(moving, problem->second);
        return;
    }
    if (moving.mode == MoveMode::Download)
    {
        ReloadMove(moving);
        return;
    }
    auto files = Relocated(moving.destination, current);
    if (auto const& marker = current.facts.marker; marker && marker->copy)
    {
        for (auto& file : files)
        {
            if (SamePath(file.destination, Wide(marker->copy->path)))
                file.proven = marker->copy->bytes;
        }
    }
    std::set<std::filesystem::path, decltype(&PathBefore)> placed(moving.placed.begin(), moving.placed.end(),
        PathBefore);
    std::set<std::filesystem::path, decltype(&PathBefore)> moved(moving.moved.begin(), moving.moved.end(),
        PathBefore);
    std::vector<Payload::File> contents;
    auto logical = current.Paths(true);
    for (auto const& path : current.Paths())
    {
        auto source = FullPath(std::filesystem::path(Wide(current.facts.savePath)) / path);
        auto target = FullPath(std::filesystem::path(Wide(moving.destination)) / path);
        bool existing = !SamePath(source, target) && (moved.contains(target) || placed.contains(target));
        contents.push_back({std::move(source), std::move(target), 0, existing});
    }
    // A failure cannot restore a file that an earlier member renamed away, and
    // it leaves a file that was already at the destination there.
    bool split = std::erase_if(files, [&placed, &moved](auto const& file)
        { return moved.contains(file.destination) || placed.contains(file.destination); }) != 0;
    // The remaining members can share files, so none of them may still use one.
    std::vector<lt::torrent_handle> handles;
    for (auto remaining = moving.ids.begin() + moving.current; remaining != moving.ids.end(); ++remaining)
        handles.push_back(Working(*remaining).handle);
    // The reconciliation reads the files already at the destination again, so
    // the move's reload settles the member's lost files: their pieces count
    // only where the destination proves them.
    bool reconciles = std::any_of(contents.begin(), contents.end(), [](auto const& file) { return file.existing; });
    moving.lost = reconciles ? current.control.Lost() : std::vector<lt::file_index_t>{};
    // The rows that wait for the move's drives name the member that copies.
    auto& job = *moving.job;
    std::stable_partition(job.uses.begin(), job.uses.end(),
        [&current](FileWork::Use const& use) { return use.torrentId == current.torrentId; });
    job.progress = std::make_shared<Payload::Progress>();
    moving.sampled = 0;
    moving.checkSampled = 0;
    moving.phase = MovePhase::Copying;
    job.worker->Run([this, handles, files = std::move(files), contents = std::move(contents), logical,
        origin = current.facts.savePath, destination = moving.destination, progress = job.progress, reconciles,
        lost = moving.lost]
        () mutable -> std::expected<Payload::Reconciled, Payload::Failure>
    {
        ReleaseFiles(handles);
        progress->placing = true;
        Payload::Reconciled result;
        if (reconciles)
        {
            auto exists = [](std::filesystem::path const& path)
                { return std::filesystem::exists(Payload::Extended(path)); };
            for (std::size_t index = 0; index < contents.size(); ++index)
            {
                auto& file = contents[index];
                auto source = FullPath(std::filesystem::path(Wide(origin)) / logical[index]);
                auto target = FullPath(std::filesystem::path(Wide(destination)) / logical[index]);
                if (!exists(file.source) && exists(source))
                    file.source = std::move(source);
                if (exists(target))
                    file.destination = std::move(target);
            }
            auto handle = handles.front();
            auto metadata = handle.torrent_file();
            auto have = handle.status(lt::torrent_handle::query_pieces).pieces;
            DropPieces(have, *metadata, lost);
            Payload::Pieces pieces{metadata, metadata->v2() ? handle.piece_layers() :
                std::vector<std::vector<lt::sha256_hash>>{},
                [this, handle](lt::piece_index_t piece) { return ReadPiece(handle, piece); },
                std::move(have)};
            auto merged = Payload::Reconcile(pieces, contents, *progress);
            if (!merged)
                return std::unexpected(merged.error());
            result = *merged;
            ReleaseFiles(handles);
        }
        // Windows reports the files of a folder that stops answering as
        // missing, and the placement skips a missing source, so the move
        // fails when its source or destination does not answer. Before the
        // placement nothing moved; after it started, some files may be only
        // at the destination, so the marker keeps them, as after a split.
        bool started = false;
        std::optional<decltype(Payload::Move(files, *progress))> placed;
        if (auto folder = Reach({origin, destination}, [&]
        {
            started = true;
            placed.emplace(Payload::Move(files, *progress));
        }))
        {
            if (SameFolder(*folder, origin))
                return std::unexpected(Payload::Failure{MoveFailure::SourceUnavailable, *folder});
            if (!started)
                throw std::system_error(ERROR_DEV_NOT_EXIST, std::system_category(), *folder);
            return std::unexpected(Payload::Failure{MoveFailure::Split, *folder});
        }
        if (!*placed)
            return std::unexpected(placed->error());
        return result;
    }, [this, &moving, split](std::expected<std::expected<Payload::Reconciled, Payload::Failure>, StorageOutcome> placed)
    {
        // Only the placement is timed.
        moving.job->progress->placing = false;
        // Exit cancelled the copy and keeps what it placed for the saved
        // task, or the copy finished as Exit began.
        if (IsShuttingDown())
            return;
        if (!placed)
        {
            FailMove(moving, split ? Problem{ProblemKind::MoveInterrupted, placed.error().detail} :
                Problem::From(placed.error(), ProblemKind::MoveFailed));
            return;
        }
        if (!*placed)
        {
            auto kind = placed->error().kind == MoveFailure::SourceUnavailable ? ProblemKind::MoveSourceUnavailable :
                split || placed->error().kind == MoveFailure::Split ? ProblemKind::MoveInterrupted :
                moving.job->progress->cancel == MoveCancel::Undo ? ProblemKind::DriveStalled : ProblemKind::MoveFailed;
            FailMove(moving, Problem{kind, placed->error().detail});
            return;
        }
        moving.pieces = std::move((**placed).pieces);
        moving.phase = MovePhase::Moving;
        // Every file is already at the destination, so libtorrent only takes
        // the new folder, without checking the files there, and moves its
        // part file for skipped files, which only libtorrent can find.
        auto& member = Working(moving.ids.at(moving.current));
        member.storageRoot = StorageRootOf(moving.destination, locations.RootOf(moving.destination));
        member.handle.move_storage(moving.destination, lt::move_flags_t::reset_save_path_with_partfile,
            member.storageRoot.key);
    });
}

std::vector<Payload::File> Engine::State::Relocated(std::string const& destination, Torrent const& torrent)
{
    std::filesystem::path from = Wide(torrent.facts.savePath);
    std::filesystem::path to = Wide(destination);
    std::vector<Payload::File> files;
    for (auto const& path : torrent.Paths())
    {
        auto source = FullPath(from / path);
        auto target = FullPath(to / path);
        if (!SamePath(source, target))
            files.push_back({std::move(source), std::move(target)});
    }
    return files;
}

void Engine::State::FinishMove(lt::torrent_handle const& handle, std::string failure)
{
    auto found = std::find_if(moves.begin(), moves.end(), [this, &handle](Move const& moving)
        { return moving.phase == MovePhase::Moving && Working(moving.ids.at(moving.current)).handle == handle; });
    if (found == moves.end() || IsShuttingDown())
    {
        return;
    }
    auto& moving = *found;
    // Results can outlive recovery and arrive during another move of this
    // handle. Establish its current location instead of trusting that event.
    moving.phase = MovePhase::Observing;
    moving.job->worker->Run([this, handle]
    {
        ReleaseFiles({handle});
        return handle.status(lt::torrent_handle::query_save_path);
    }, [this, &moving, handle, failure](std::expected<lt::torrent_status, StorageOutcome> status)
    {
        if (IsShuttingDown())
            return;
        if (!status || status->moving_storage)
        {
            if (!status)
                log.Write("move", moving.ids.at(moving.current), status.error().detail);
            moving.phase = MovePhase::Moving;
            // Asks for another acknowledgement, as RecoverMoves does.
            handle.flush_cache();
            return;
        }
        // The files are at the destination, but libtorrent kept the old folder.
        if (!SameFolder(status->save_path, moving.destination))
        {
            FailMove(moving, Problem{ProblemKind::MoveInterrupted, failure});
            return;
        }
        if (moving.shared)
        {
            auto paths = FilePaths(Working(moving.ids.at(moving.current)), moving.destination, false);
            moving.placed.insert(moving.placed.end(), paths.begin(), paths.end());
        }
        if (moving.pieces)
            ReloadMove(moving);
        else
            SaveMove(moving);
    });
}

void Engine::State::ReloadMove(Move& moving)
{
    auto id = moving.ids.at(moving.current);
    auto handle = Working(id).handle;
    auto replacement = std::make_shared<Replacement>();
    moving.phase = MovePhase::Saving;
    // Download mode claims only proven pieces, so its reload settles every
    // lost file. A files-mode reload settles those its reconciliation read
    // again.
    auto const& member = Working(id);
    if (moving.mode == MoveMode::Download)
    {
        moving.lost = member.control.Lost();
    }
    // Download mode compares before it checks: when every file that holds
    // data is proven at the new folder, it claims the pieces those files
    // prove, and nothing is read.
    struct Compared
    {
        std::unique_ptr<lt::add_torrent_params> original;
        std::set<lt::file_index_t> proven;
        bool all = false;
    };
    auto compared = std::make_shared<Compared>();
    if (moving.mode == MoveMode::Download && member.facts.marker && member.facts.marker->stage != MoveStage::Staged)
        compared->original = std::make_unique<lt::add_torrent_params>();
    moving.job->worker->Run([this, handle, replacement, compared, pieces = moving.pieces, logical = member.Paths(true),
        mode = moving.mode, destination = moving.destination, records = member.records, asked = member.facts.Asked(),
        kept = member.kept, follows = moving.cause == MoveCause::Follow, stop = exitStop.get_token()]
    {
        auto& params = replacement->params;
        params = PrepareReload(handle, stop);
        if (compared->original)
            *compared->original = params;
        if (mode == MoveMode::Download)
        {
            auto holding = Holding(*params.ti, kept ? *kept : params.have_pieces, params.file_priorities, asked);
            params.save_path = destination;
            compared->proven = Prove(params, holding, records, follows);
            compared->all = !holding.empty() && compared->proven.size() == holding.size();
            params.have_pieces.clear();
            if (compared->all)
                params.have_pieces = Counted(*params.ti, compared->proven);
        }
        else
            params.have_pieces = *pieces;
        params.verified_pieces.clear();
        params.unfinished_pieces.clear();
        std::size_t position = 0;
        for (auto index : params.ti->layout().file_range())
        {
            if (params.ti->layout().pad_file_at(index))
                continue;
            auto const& name = logical[position++];
            if (mode == MoveMode::Download)
                continue;
            auto file = FullPath(std::filesystem::path(Wide(params.save_path)) / name);
            if (!std::filesystem::exists(Payload::Extended(file)))
                continue;
            auto path = Utf8(name.wstring());
            if (path == params.ti->layout().file_path(index))
                params.renamed_files.erase(index);
            else
                params.renamed_files[index] = std::move(path);
        }
        if (mode == MoveMode::Download && !compared->all)
            params.flags &= ~(lt::torrent_flags::no_verify_files | lt::torrent_flags::upload_mode);
        else
            params.flags |= lt::torrent_flags::no_verify_files;
    }, [this, &moving, id, handle, replacement, compared](StorageOutcome outcome)
    {
        // Exit pauses and saves the torrent through its handle, so once Exit
        // has started the handle stays, and the saved task continues the move.
        if (IsShuttingDown())
            return;
        if (outcome.failure)
        {
            FailMove(moving, Problem::From(outcome, ProblemKind::MoveInterrupted));
            return;
        }
        if (moving.mode == MoveMode::Download)
        {
            moving.proven = std::move(compared->proven);
            moving.pieces = compared->all ? std::optional(replacement->params.have_pieces) : std::nullopt;
        }
        auto& torrent = Working(id);
        ReloadStorage(handle, *replacement);
        replacement->params.flags &= ~lt::torrent_flags::no_verify_files;
        if (replacement->error)
        {
            // RestorePending adds the torrent again, and it checks the files
            // that the move left.
            if (compared->original)
                replacement->params = std::move(*compared->original);
            else
            {
                replacement->params.save_path = torrent.facts.savePath;
                replacement->params.have_pieces.clear();
            }
            SwapHandle(torrent, *replacement);
            FailMove(moving, Problem{ProblemKind::MoveInterrupted, replacement->error.message()});
            return;
        }
        SwapHandle(torrent, *replacement);
        moving.original = std::move(compared->original);
        torrent.ApplyIntent();
        // The writer queues this after older checkpoints. The old handle no
        // longer answers alerts, so no stale piece map can follow this one.
        WriteResume(id, std::move(replacement->params), [this, &moving](StorageOutcome outcome)
        {
            // The saved task continues the move: a save of the new folder
            // during Exit would leave the old files without a task.
            if (IsShuttingDown())
                return;
            if (outcome.failure)
            {
                FailMove(moving, Problem::From(outcome, ProblemKind::MoveInterrupted));
                return;
            }
            SaveMove(moving);
        });
    });
}

void Engine::State::SaveMove(Move& moving)
{
    moving.phase = MovePhase::Saving;
    auto id = moving.ids.at(moving.current);
    // The member ends at once, and its sources go after the new folder is
    // saved. A copied source that a later member also uses stays until that
    // member's own sources go, so its old folder stays complete until then.
    std::set<std::filesystem::path, decltype(&PathBefore)> later(PathBefore);
    for (auto member = moving.ids.begin() + moving.current + 1; moving.shared && member != moving.ids.end(); ++member)
    {
        for (auto const& file : Relocated(moving.destination, Working(*member)))
            later.insert(file.source);
    }
    std::vector<std::filesystem::path> sources;
    if (moving.mode == MoveMode::Files)
    {
        for (auto const& file : Relocated(moving.destination, Working(id)))
        {
            if (!later.contains(file.source))
                sources.push_back(file.source);
        }
    }
    bool verifies = moving.mode == MoveMode::Download || Contains(moving.recovering, id) || moving.checks.contains(id);
    // The old files are a task from the save of the new folder on, so a cut
    // before their deletion leaves it to the next start.
    if (moving.mode == MoveMode::Files)
        moving.cleaning = Task::Deletion{{id}, DeletionMode::Permanent, sources,
            {FullPath(Wide(Working(id).facts.savePath))}, Working(id).Name(), true};
    // A file of the question that the move verified at the destination
    // leaves the question. Set download folder is the person's answer: what
    // the new folder does not prove downloads there.
    std::vector<lt::file_index_t> verified;
    auto metadata = Working(id).Metadata();
    for (auto const& [file, priority] : Working(id).facts.Asked().files)
    {
        if (moving.mode == MoveMode::Download || (moving.pieces && metadata && Complete(*metadata, file, *moving.pieces)))
            verified.push_back(file);
    }
    auto relocate = [destination = moving.destination, verifies, reconciled = moving.pieces.has_value(), verified]
        (std::string const&, Facts& facts)
    {
        facts.savePath = destination;
        facts.finalFolder.clear();
        facts.marker.reset();
        facts.verifyFiles = !reconciled && (facts.verifyFiles || verifies);
        facts.Revise(Facts::Found{verified});
    };
    auto settle = [this, &moving, id]
    {
        auto& torrent = Working(id);
        torrent.unsaved = true;
        // Without a recheck to report them, the finished files are read again
        // at the new folder.
        torrent.completedFiles.clear();
        torrent.filesPending = true;
        // A moved file is recorded again at the new folder; a file of the
        // question did not move, and its record still describes the file
        // that left. Download mode keeps the records that it proved.
        auto const& asked = torrent.facts.Asked().files;
        std::erase_if(torrent.records, [&moving, &asked](auto const& entry)
        {
            return moving.mode == MoveMode::Download ? !moving.proven.contains(entry.first) :
                !asked.contains(entry.first);
        });
        moving.proven.clear();
        moving.original.reset();
        torrent.recordsUnsaved = true;
        Request(torrent.recording);
        torrent.namePhase = NamePhase::Pending;
        torrent.renameAt = {};
        // The torrent's storage failure and name problem belonged to its old
        // folder.
        Steer(torrent, Control::Replaced{std::exchange(moving.lost, {})});
        torrent.nameError.reset();
        ++moving.current;
        EndMove(torrent, std::nullopt, moving.cause);
        if (moving.announced)
            Notify({.kind = ToastKind::Followed, .name = torrent.Name(), .torrentId = id, .folder = moving.destination});
        // The sources go as a deletion's files do, also when the next start
        // continues their task, and the rest of the group moves meanwhile.
        if (moving.mode == MoveMode::Files)
        {
            AddDeletion(*std::exchange(moving.cleaning, std::nullopt));
            ContinueDeletion();
        }
        else
            moving.cleaning.reset();
        moving.phase = MovePhase::Ready;
        ContinueMove(moving);
    };
    if (!changes.Queue([this, &moving, id, relocate, settle]
    {
        // A removed torrent has left the document. Its new folder decides
        // only where its removal deletes its files. The save before the
        // sources go replaces the saved task that gives its files back with
        // the one that deletes the sources.
        if (!torrents.contains(id))
        {
            relocate(id, Working(id).facts);
            returning.remove_if([&id](Returning const& running) { return running.TorrentId() == id; });
            changes.Commit(Saved(), [this, id, settle](Outcome outcome)
            {
                if (outcome.error)
                    log.Write("move", id, outcome.detail);
                settle();
            });
            return;
        }
        CommitFacts({id}, relocate, [this, &moving, settle](Outcome outcome, auto const&)
        {
            if (outcome.error)
            {
                moving.cleaning.reset();
                FailMove(moving, Problem{ProblemKind::MoveInterrupted, outcome.detail});
                return;
            }
            settle();
        });
    }))
    {
        moving.cleaning.reset();
        FailMove(moving, Problem{ProblemKind::MoveInterrupted});
    }
}

void Engine::State::FailMove(Move& moving, Problem problem)
{
    // A failed preflight reaches every member; a later failure the current
    // one and every waiting member that shares a file with a failed one,
    // because moving that member would take the file from the failed
    // member's folder. The rest of the group still moves.
    auto first = moving.ids.begin() + moving.current;
    if (moving.original)
    {
        auto& torrent = Working(*first);
        Replacement original{.params = std::move(*moving.original)};
        moving.original.reset();
        ReloadStorage(torrent.handle, original);
        SwapHandle(torrent, original);
        torrent.unsaved = true;
    }
    auto last = moving.phase == MovePhase::Preflight ? moving.ids.end() : first + 1;
    std::set<std::filesystem::path, decltype(&PathBefore)> held(PathBefore);
    for (auto member = first; member != last; ++member)
    {
        auto paths = FilePaths(Working(*member), moving.destination, false);
        held.insert(paths.begin(), paths.end());
    }
    // The files that can be at the destination already.
    std::set<std::filesystem::path, decltype(&PathBefore)> arrived(moving.placed.begin(), moving.placed.end(),
        PathBefore);
    arrived.insert(moving.moved.begin(), moving.moved.end());
    auto current = held;
    // A waiting member can share one file with the failed member and
    // another with an earlier member that has already moved it.
    std::set<std::string> split;
    // The waiting members whose files are all still in their old folder.
    std::vector<std::string> untouched;
    for (auto member = last; member != moving.ids.end();)
    {
        // A member removed while this move saved leaves at its turn instead.
        auto paths = !torrents.contains(*member) ? std::vector<std::filesystem::path>{} :
            FilePaths(Working(*member), moving.destination, false);
        bool unavailable = problem.kind == ProblemKind::MoveSourceUnavailable &&
            SameFolder(ProbeFolder(Working(*first)), ProbeFolder(Working(*member)));
        if (!unavailable && std::none_of(paths.begin(), paths.end(), [&held](auto const& path) { return held.contains(path); }))
        {
            ++member;
            continue;
        }
        bool placed = std::any_of(paths.begin(), paths.end(),
            [&arrived](auto const& path) { return arrived.contains(path); });
        if (placed && moving.phase == MovePhase::Copying && problem.kind != ProblemKind::MoveSourceUnavailable &&
            !SameFolder(Working(*member).facts.savePath, moving.destination))
            split.insert(*member);
        else if (unavailable && !placed && std::none_of(paths.begin(), paths.end(),
            [&current](auto const& path) { return current.contains(path); }))
            untouched.push_back(*member);
        held.insert(paths.begin(), paths.end());
        // Failed members stay together after the current one. The new paths
        // can reach a member already passed, so the search starts again.
        std::rotate(last, member, member + 1);
        member = ++last;
    }
    std::vector<std::string> failed(first, last);
    // Unless the move was interrupted, the files are complete in their save
    // folder, so the new marker clears, as an untouched member's always does.
    // A member that recovers an interrupted move keeps its marker, because
    // its files can still be in two folders.
    // A kept marker waits for the person, and is no unfinished task:
    // continuing a failed move on its own would repeat the failure.
    auto clears = [&moving, split, untouched, interrupted = problem.kind == ProblemKind::MoveInterrupted ||
        (problem.kind == ProblemKind::MoveSourceUnavailable && moving.phase == MovePhase::Copying)](std::string const& id)
        { return (!interrupted || Contains(untouched, id)) && !split.contains(id) && !Contains(moving.recovering, id); };
    auto settle = [mode = moving.mode](Facts& facts, bool clear)
    {
        if (mode == MoveMode::Download && facts.marker && facts.marker->stage != MoveStage::Staged)
            facts.marker->failed = true;
        else if (clear)
            facts.marker.reset();
        else if (facts.marker)
            facts.marker->Fail();
    };
    // A marker whose clearing was not saved stays, and waits like a kept one.
    auto end = [this, &moving, failed, problem, split = std::move(split), clears, settle](bool saved)
    {
        moving.current += failed.size();
        for (auto const& id : failed)
        {
            auto& torrent = Working(id);
            settle(torrent.facts, clears(id) && saved);
            if (moving.cause == MoveCause::Follow)
                torrent.failedFollow = moving.destination;
            EndMove(torrent, split.contains(id) ? Problem{ProblemKind::MoveInterrupted, problem.detail} : problem,
                moving.cause);
            if (problem.kind == ProblemKind::MoveSourceUnavailable)
                moving.unavailable.push_back(id);
        }
        moving.phase = MovePhase::Ready;
        ContinueMove(moving);
    };
    moving.phase = MovePhase::Saving;
    if (!changes.Queue([this, failed, clears, settle, end]
    {
        auto document = Saved();
        DropTorrents(document.tasks, failed, TaskKind::Move);
        for (auto const& id : failed)
        {
            if (torrents.contains(id))
                settle(document.torrents.at(id), clears(id));
        }
        changes.Commit(std::move(document), [end](Outcome outcome)
        {
            end(!outcome.error);
        });
    }))
    {
        end(false);
    }
}

void Engine::State::EndMove(Torrent& torrent, std::optional<Problem> problem, MoveCause cause)
{
    // Only a failure that left the files complete where they were can run
    // again by itself.
    bool final = cause == MoveCause::Final && !torrent.facts.marker;
    if (cause != MoveCause::Follow)
        torrent.moveError = problem;
    Steer(torrent, Control::MoveEnded{problem, final});
    // SaveMove ends the old folder's storage failure and name problem itself.
    // A give-back that ends leaves the torrent in its folder, so both stay.
    if (!problem)
    {
        ContinueNames();
        return;
    }
    torrent.ApplyIntent();
    log.Write("move", torrent.torrentId, ToString(problem->kind));
    if (cause == MoveCause::Follow)
        return;
    torrent.notifiedError = problem;
    // A move to the final folder is the engine's own work, so its failure
    // waits for the destination to answer and runs once more, as a storage
    // error does, and the message bar reports it while it lasts.
    if (final)
    {
        Invalidate(torrent.torrentId);
        return;
    }
    if (problem->kind == ProblemKind::MoveDestinationUnavailable || problem->refusal == ErrorCode::InvalidDestination)
        Notify(ToastKind::Error, torrent.Name(), {}, torrent.torrentId, problem->Code(), problem->detail);
    else if (problem->kind != ProblemKind::MoveSourceUnavailable)
        Notify(ToastKind::Error, torrent, problem->detail, problem->Code());
}

std::optional<double> Engine::State::MoveProgress(Torrent const& torrent) const
{
    if (torrent.MoveWaits())
        return 0.0;
    if (torrent.PathWork() != PathWork::Move)
        return std::nullopt;
    for (auto const& moving : moves)
    {
        auto current = moving.ids.begin() + moving.current;
        auto member = std::find(current, moving.ids.end(), torrent.torrentId);
        if (member == moving.ids.end())
            continue;
        auto const& progress = moving.job->progress;
        if (member != current || !progress)
            return 0.0;
        auto total = progress->total.load();
        return total == 0 ? 0.0 : double(progress->done.load()) / double(total);
    }
    return std::nullopt;
}

void Engine::State::SampleMoves(std::chrono::steady_clock::duration elapsed)
{
    for (auto& moving : moves)
    {
        auto const& progress = moving.job->progress;
        auto copied = progress ? progress->copied.load() : 0;
        auto compared = progress ? progress->compared.load() : 0;
        auto seconds = std::chrono::duration<double>(elapsed).count();
        moving.rate = double(copied - moving.sampled) / seconds;
        moving.checkRate = double(compared - moving.checkSampled) / seconds;
        moving.sampled = copied;
        moving.checkSampled = compared;
    }
}

void Engine::State::RecoverMoves()
{
    for (auto const& moving : moves)
    {
        // Releasing files queues behind the move. Its acknowledgement lets
        // recovery observe the outcome without repeating the move.
        if (moving.phase == MovePhase::Moving)
            Working(moving.ids.at(moving.current)).handle.flush_cache();
    }
}

}
