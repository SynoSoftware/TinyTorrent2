#include "Engine/State.h"
#include <algorithm>
#include <set>

namespace tt
{
namespace
{
Json SavedPaths(std::vector<std::filesystem::path> const& paths)
{
    Json list = Json::array();
    for (auto const& path : paths)
        list.push_back(Utf8(path.wstring()));
    return list;
}

// The strings of a saved list, or nothing when it is not a list of strings.
std::optional<std::vector<std::string>> SavedStrings(Json const& saved, char const* key)
{
    auto found = saved.find(key);
    if (found == saved.end() || !found->is_array())
        return std::nullopt;
    std::vector<std::string> values;
    for (auto const& value : *found)
    {
        if (!value.is_string())
            return std::nullopt;
        values.push_back(value.get<std::string>());
    }
    return values;
}
}

std::set<std::string> Engine::State::Holders(std::vector<Task> const& tasks, std::optional<TaskKind> kind)
{
    std::set<std::string> ids;
    for (auto const& task : tasks)
    {
        if (auto move = std::get_if<Task::Move>(&task.work); move && kind != TaskKind::Check)
            ids.insert(move->ids.begin(), move->ids.end());
        else if (auto check = std::get_if<Task::Check>(&task.work); check && kind != TaskKind::Move)
            ids.insert(check->torrentId);
    }
    return ids;
}

void Engine::State::AddMove(std::vector<Task>& tasks, std::size_t first, std::string const& id,
    std::string const& destination, MoveMode mode)
{
    for (auto task = tasks.begin() + first; task != tasks.end(); ++task)
    {
        auto move = std::get_if<Task::Move>(&task->work);
        if (move && move->mode == mode && SameFolder(move->destination, destination))
        {
            move->ids.push_back(id);
            return;
        }
    }
    tasks.push_back({Task::Move{{id}, destination, mode}});
}

Json Engine::State::Task::ToJson() const
{
    if (auto move = std::get_if<Move>(&work))
        return {{"kind", "move"}, {"ids", move->ids}, {"destination", move->destination}, {"download", move->mode == MoveMode::Download}};
    if (auto check = std::get_if<Check>(&work))
        return {{"kind", "check"}, {"torrent_id", check->torrentId}};
    if (auto returned = std::get_if<Return>(&work))
    {
        Json files = Json::array();
        for (auto const& file : returned->files)
            files.push_back({{"source", Utf8(file.source.wstring())}, {"destination", Utf8(file.destination.wstring())}});
        return {{"kind", "return"}, {"torrent_id", returned->torrentId}, {"name", returned->name},
            {"root", Utf8(returned->root.wstring())}, {"files", std::move(files)}};
    }
    auto const& deletion = std::get<Deletion>(work);
    return {{"kind", "delete"}, {"ids", deletion.ids}, {"mode", static_cast<int>(deletion.mode)},
        {"files", SavedPaths(deletion.files)}, {"roots", SavedPaths(deletion.roots)}, {"names", deletion.names},
        {"cleans", deletion.cleans}};
}

// A task saved incorrectly is dropped, so one damaged task does not cost the
// others.
std::optional<Engine::State::Task> Engine::State::Task::Read(Json const& saved)
{
    if (!saved.is_object())
        return std::nullopt;
    auto kind = ReadSaved(saved, "kind", std::string());
    if (kind == "move")
    {
        auto ids = SavedStrings(saved, "ids");
        auto destination = ReadSaved(saved, "destination", std::string());
        if (!ids || ids->empty() || !IsAbsolute(destination))
            return std::nullopt;
        return Task{Move{std::move(*ids), std::move(destination),
            ReadSaved(saved, "download", false) ? MoveMode::Download : MoveMode::Files}};
    }
    if (kind == "check")
    {
        auto id = ReadSaved(saved, "torrent_id", std::string());
        if (id.empty())
            return std::nullopt;
        return Task{Check{std::move(id)}};
    }
    if (kind == "return")
    {
        auto root = ReadSaved(saved, "root", std::string());
        auto files = saved.find("files");
        if (!IsAbsolute(root) || files == saved.end() || !files->is_array())
            return std::nullopt;
        Return returned{ReadSaved(saved, "torrent_id", std::string()), ReadSaved(saved, "name", std::string()),
            Wide(root)};
        for (auto const& file : *files)
        {
            auto source = ReadSaved(file, "source", std::string());
            auto destination = ReadSaved(file, "destination", std::string());
            if (!IsAbsolute(source) || !IsAbsolute(destination))
                return std::nullopt;
            returned.files.push_back({Wide(source), Wide(destination)});
        }
        return Task{std::move(returned)};
    }
    if (kind != "delete")
        return std::nullopt;
    auto ids = SavedStrings(saved, "ids");
    auto files = SavedStrings(saved, "files");
    auto roots = SavedStrings(saved, "roots");
    auto mode = ReadSaved(saved, "mode", -1);
    if (!ids || !files || !roots || roots->empty() || mode < 0 ||
        mode > static_cast<int>(DeletionMode::RecycleOrPermanent))
        return std::nullopt;
    Deletion deletion{std::move(*ids), static_cast<DeletionMode>(mode)};
    for (auto const& file : *files)
    {
        if (!IsAbsolute(file))
            return std::nullopt;
        deletion.files.push_back(Wide(file));
    }
    for (auto const& root : *roots)
    {
        if (!IsAbsolute(root))
            return std::nullopt;
        deletion.roots.push_back(Wide(root));
    }
    deletion.names = ReadSaved(saved, "names", std::string());
    deletion.cleans = ReadSaved(saved, "cleans", false);
    return Task{std::move(deletion)};
}

Json Engine::State::Document::SavedTasks() const
{
    Json list = Json::array();
    for (auto task : tasks)
    {
        if (auto move = std::get_if<Task::Move>(&task.work))
        {
            std::erase_if(move->ids, [this, move](std::string const& id)
            {
                auto found = torrents.find(id);
                return found == torrents.end() ||
                    (!found->second.marker && SameFolder(found->second.savePath, move->destination));
            });
            if (move->ids.empty())
                continue;
        }
        else if (auto check = std::get_if<Task::Check>(&task.work))
        {
            if (!torrents.contains(check->torrentId))
                continue;
        }
        else if (auto returned = std::get_if<Task::Return>(&task.work))
        {
            if (returned->files.empty())
                continue;
        }
        else
        {
            // A torrent whose new folder is not saved yet still needs its old
            // files.
            auto const& deletion = std::get<Task::Deletion>(task.work);
            if (deletion.files.empty() || (deletion.cleans && std::any_of(deletion.ids.begin(), deletion.ids.end(),
                [this](auto const& id) { auto found = torrents.find(id); return found != torrents.end() &&
                    found->second.marker; })))
                continue;
        }
        list.push_back(task.ToJson());
    }
    return list;
}

std::vector<Engine::State::Task> Engine::State::Tasks() const
{
    auto tasks = asked;
    // A new move supersedes an asked move in the same save that admits it.
    // Unask changes the live question only after that save succeeds.
    if (!tasks.empty())
    {
        for (auto const& moving : moves)
        {
            if (moving.phase == MovePhase::Staging)
                DropTorrents(tasks, moving.ids, TaskKind::Move);
        }
    }
    auto held = Holders(tasks, TaskKind::Move);
    // A torrent removed during its move keeps the record of its give-back
    // until the save of its new folder ends it.
    auto givesBack = [this](std::string const& id)
    {
        return std::any_of(returning.begin(), returning.end(),
            [&id](Returning const& running)
                { return std::holds_alternative<Task::Return>(running.target) && running.TorrentId() == id; });
    };
    for (auto const& moving : moves)
    {
        // A give-back needs the sources, so they go only once the save of the
        // new folder has ended its record.
        if (moving.cleaning && std::none_of(moving.cleaning->ids.begin(), moving.cleaning->ids.end(), givesBack))
            tasks.push_back({*moving.cleaning});
        std::vector<std::string> ids;
        for (auto id = moving.ids.begin() + std::min(moving.current, moving.ids.size()); id != moving.ids.end(); ++id)
        {
            if (held.insert(*id).second)
                ids.push_back(*id);
        }
        if (!ids.empty())
            tasks.push_back({Task::Move{std::move(ids), moving.destination, moving.mode}});
    }
    // An asked check can coexist with a new move waiting for a give-back.
    auto waiting = WaitingMoves();
    for (auto& job : waiting)
        std::erase_if(job.ids, [&held](auto const& id) { return held.contains(id); });
    held.merge(Holders(asked, TaskKind::Check));
    // The checks and the moves that wait for their turn, in the order of
    // their turns.
    std::vector<std::pair<std::uint64_t, Task>> turns;
    for (auto const& [id, torrent] : torrents)
    {
        if (torrent.checkTurn && !held.contains(id))
            turns.push_back({torrent.checkTurn->turn, {Task::Check{id}}});
    }
    for (auto& job : waiting)
    {
        if (!job.ids.empty())
            turns.push_back({job.turn, {Task::Move{std::move(job.ids), *job.destination, job.mode}}});
    }
    std::stable_sort(turns.begin(), turns.end(), [](auto const& left, auto const& right)
        { return left.first < right.first; });
    for (auto& [turn, task] : turns)
        tasks.push_back(std::move(task));
    for (auto const& [id, torrent] : torrents)
    {
        if (torrent.needsRecheck && !torrent.CheckAwaitsResume() && !torrent.checkTurn && !held.contains(id))
            tasks.push_back({Task::Check{id}});
    }
    // The give-backs of removed torrents' moves, before the deletions, which
    // wait until the files are back.
    for (auto const& running : returning)
    {
        if (auto task = std::get_if<Task::Return>(&running.target); task && !task->files.empty())
            tasks.push_back({*task});
    }
    // A removal's deletion is saved first by the removal's own commit, which
    // holds the changes queue from its preparation to its end.
    for (auto const& deletion : deletions)
    {
        if (!deletion.mode)
            continue;
        Task::Deletion task{deletion.ids, *deletion.mode, {}, deletion.roots, deletion.names, deletion.cleans};
        for (auto const& [root, part] : deletion.parts)
            task.files.insert(task.files.end(), part.files.begin(), part.files.end());
        tasks.push_back({std::move(task)});
    }
    if (!removed.empty())
    {
        for (auto mode : {DeletionMode::Recycle, DeletionMode::Permanent, DeletionMode::RecycleOrPermanent})
        {
            std::vector<std::string> ids;
            for (auto const& [id, removal] : removed)
            {
                if (removal.mode == mode)
                    ids.push_back(id);
            }
            if (!ids.empty())
                tasks.push_back({DeferredDeletion(ids, mode)});
        }
    }
    return tasks;
}

Engine::State::Task::Deletion Engine::State::DeferredDeletion(std::vector<std::string> const& ids,
    DeletionMode mode) const
{
    auto scope = FileScope(ids);
    // Any file under the folders of a torrent whose names are not read yet
    // can be one of its files, so the deletion keeps those files.
    std::vector<std::string> unknown;
    EachWorking([&ids, &unknown](Torrent const& torrent)
    {
        if (torrent.NamesKnown() || Contains(ids, torrent.torrentId))
            return;
        auto folders = torrent.Folders();
        unknown.insert(unknown.end(), folders.begin(), folders.end());
    });
    Task::Deletion deletion{ids, mode};
    for (auto const& file : scope.Deleted())
    {
        auto folder = Utf8(file.parent_path().wstring());
        if (std::none_of(unknown.begin(), unknown.end(), [&folder](auto const& used)
            { return FoldersOverlap(used, folder); }))
            deletion.files.push_back(file);
    }
    for (auto const& id : ids)
    {
        auto const& torrent = Working(id);
        deletion.roots.push_back(FullPath(Wide(torrent.facts.savePath)));
        deletion.names += (deletion.names.empty() ? "" : ", ") + torrent.Name();
    }
    return deletion;
}

void Engine::State::RecordTasks()
{
    if (startup != Startup::Ready || IsShuttingDown() || !changes.IsIdle())
        return;
    auto tasks = Tasks();
    if (tasks.empty())
        tasksContinued = false;
    if (tasks == recordedTasks)
        return;
    changes.Queue([this, tasks = std::move(tasks)]() mutable
    {
        auto document = Saved(std::move(tasks));
        // Read before the call, which moves the document into the commit.
        auto saved = document.tasks;
        changes.Commit(std::move(document), [this, saved = std::move(saved)](Outcome outcome) mutable
        {
            if (outcome.error)
            {
                recordedTasks.reset();
                log.Write("tasks", "", outcome.detail);
            }
            else
                recordedTasks = std::move(saved);
        });
    });
}

bool Engine::State::RecordCopies()
{
    std::vector<std::pair<std::string, Facts::Marker::Copy>> proofs;
    for (auto const& moving : moves)
    {
        auto const& progress = moving.job->progress;
        if (!progress || moving.current >= moving.ids.size())
            continue;
        auto proof = progress->Proven();
        auto const& id = moving.ids[moving.current];
        auto torrent = torrents.find(id);
        if (!proof || torrent == torrents.end() || !torrent->second.facts.marker)
            continue;
        Facts::Marker::Copy copy{Utf8(proof->destination.wstring()), proof->bytes};
        auto const& saved = torrent->second.facts.marker->copy;
        if (!saved || saved->path != copy.path || saved->bytes != copy.bytes)
            proofs.push_back({id, std::move(copy)});
    }
    if (proofs.empty() || !changes.IsIdle())
        return false;
    return changes.Queue([this, proofs]
    {
        std::vector<std::string> ids;
        for (auto const& [id, copy] : proofs)
        {
            if (torrents.contains(id))
                ids.push_back(id);
        }
        CommitFacts(ids, [proofs](std::string const& id, Facts& facts)
        {
            for (auto const& [proven, copy] : proofs)
            {
                if (proven == id && facts.marker)
                    facts.marker->copy = copy;
            }
        }, [this](Outcome outcome, auto const&)
        {
            if (outcome.error)
            {
                log.Write("move", "", outcome.detail);
                FailFinalSave(outcome.detail);
            }
        });
    });
}

void Engine::State::Unfinished(std::vector<Task> tasks, bool continued)
{
    // Giving files back is what either answer would do, so it continues
    // without asking: the give-backs of removed torrents' moves, and the
    // moves that the person abandoned.
    std::vector<Task> returns;
    for (auto task = tasks.begin(); task != tasks.end();)
    {
        bool gone = false;
        if (auto move = std::get_if<Task::Move>(&task->work))
        {
            std::erase_if(move->ids, [this](auto const& id) { return !torrents.contains(id); });
            gone = move->ids.empty();
        }
        else if (auto check = std::get_if<Task::Check>(&task->work))
            gone = !torrents.contains(check->torrentId);
        else if (std::holds_alternative<Task::Return>(task->work))
        {
            returns.push_back(std::move(*task));
            gone = true;
        }
        task = gone ? tasks.erase(task) : task + 1;
    }
    ContinueTasks(returns);
    // A marker that no saved task holds is a move that a crash cut before
    // its task was saved.
    auto held = Holders(tasks);
    auto first = tasks.size();
    for (auto& [id, torrent] : torrents)
    {
        auto const& marker = torrent.facts.marker;
        if (!marker)
            continue;
        // The person already abandoned this move. A later move or check
        // can wait for an answer while the files go back.
        if (marker->stage == MoveStage::Returning)
            AbandonMove(torrent);
        else if (!marker->failed && !held.contains(id))
            AddMove(tasks, first, id, marker->destination, marker->mode);
    }
    if (tasks.empty())
        return;
    log.Write("startup", "", "unfinished_tasks");
    if (settings.unfinished == TaskAnswer::Continue && !continued)
    {
        tasksContinued = true;
        ContinueTasks(tasks);
        return;
    }
    // The asked tasks hold their torrents. With the abandon setting they hold
    // them until the abandonment is saved, as for the person's answer, and
    // stay for the person when the save queue refuses.
    Ask(std::move(tasks));
    if (settings.unfinished == TaskAnswer::Abandon)
    {
        if (!changes.Queue([this] { AbandonTasks(std::exchange(asked, {}), [](Outcome) {}); }))
            log.Write("startup", "", "storage_overloaded");
    }
}

void Engine::State::Ask(std::vector<Task> tasks)
{
    std::vector<std::string> gone;
    for (auto const& id : Holders(tasks))
    {
        if (!torrents.contains(id))
            gone.push_back(id);
    }
    DropTorrents(tasks, gone);
    // The rows show the waiting work without a toast for each torrent.
    for (auto const& task : tasks)
    {
        if (auto move = std::get_if<Task::Move>(&task.work))
        {
            for (auto const& id : move->ids)
            {
                auto& torrent = torrents.at(id);
                // A move has its marker to hold it. An asked check relies
                // on this field until the person answers both tasks.
                if (!torrent.unfinished)
                    torrent.unfinished = TaskKind::Move;
                if (auto problem = torrent.Error())
                    torrent.notifiedError = problem;
            }
        }
        else if (auto check = std::get_if<Task::Check>(&task.work))
            torrents.at(check->torrentId).unfinished = TaskKind::Check;
    }
    asked.insert(asked.end(), std::make_move_iterator(tasks.begin()), std::make_move_iterator(tasks.end()));
}

void Engine::State::Answer(TaskAnswer answer, std::function<void(Outcome)> completion)
{
    if (!changes.Queue([this, answer, completion]
    {
        auto tasks = std::exchange(asked, {});
        auto ids = Holders(tasks);
        auto done = [this, ids, completion](Outcome outcome)
        {
            for (auto const& id : ids)
            {
                if (auto found = torrents.find(id); found != torrents.end())
                    found->second.ApplyIntent();
            }
            RequestStatus();
            completion(std::move(outcome));
        };
        if (answer == TaskAnswer::Abandon)
        {
            AbandonTasks(tasks, done);
            return;
        }
        for (auto const& id : ids)
        {
            if (auto found = torrents.find(id); found != torrents.end())
                found->second.unfinished.reset();
        }
        ContinueTasks(tasks);
        changes.Commit(Saved(), done);
    }))
    {
        completion({ErrorCode::Overloaded});
    }
}

void Engine::State::DropTorrents(std::vector<Task>& tasks, std::vector<std::string> const& ids,
    std::optional<TaskKind> kind)
{
    std::erase_if(tasks, [&ids, kind](Task& task)
    {
        if (auto move = std::get_if<Task::Move>(&task.work); move && kind != TaskKind::Check)
        {
            std::erase_if(move->ids, [&ids](auto const& id) { return Contains(ids, id); });
            return move->ids.empty();
        }
        auto check = std::get_if<Task::Check>(&task.work);
        return check && kind != TaskKind::Move && Contains(ids, check->torrentId);
    });
}

void Engine::State::Unask(std::vector<std::string> const& ids, std::optional<TaskKind> kind)
{
    DropTorrents(asked, ids, kind);
    for (auto const& id : ids)
    {
        auto found = torrents.find(id);
        if (found != torrents.end() && (!kind || found->second.unfinished == kind))
            found->second.unfinished.reset();
    }
}

void Engine::State::ContinueTasks(std::vector<Task> const& tasks)
{
    for (auto const& task : tasks)
    {
        if (auto move = std::get_if<Task::Move>(&task.work))
        {
            auto turn = ++turns;
            for (auto const& id : move->ids)
            {
                auto found = torrents.find(id);
                if (found != torrents.end() && found->second.PathWork() != PathWork::Move)
                    found->second.waitingMove = WaitingMove{.destination = move->destination, .turn = turn, .mode = move->mode};
            }
        }
        else if (auto check = std::get_if<Task::Check>(&task.work))
        {
            auto found = torrents.find(check->torrentId);
            if (found == torrents.end())
                continue;
            // The turn keeps the check's place and its saved task until
            // libtorrent reads files for it.
            if (found->second.ContinuesCheck())
                found->second.checkTurn = CheckTurn{++turns};
            else
                found->second.needsRecheck = true;
        }
        else if (auto returned = std::get_if<Task::Return>(&task.work))
            AddGiveBack(*returned);
        else
            AddDeletion(std::get<Task::Deletion>(task.work));
    }
    ContinueDeletion();
}

void Engine::State::AbandonTasks(std::vector<Task> const& tasks, std::function<void(Outcome)> done)
{
    // Moves to the final folder that had not started, which would otherwise
    // start again once the downloads finish.
    std::vector<std::string> unplanned;
    std::vector<std::string> stopped;
    // The stopped checks that have no position to continue from.
    std::vector<std::string> unread;
    // Moves whose files go back from now on, also after an end that cuts
    // the give-back off.
    std::vector<std::string> returning;
    std::vector<std::string> interrupted;
    // Staged moves, which changed no file, so the answer's save clears their
    // markers.
    std::vector<std::string> staged;
    // Moves with a marker, whose files go back once the answer is saved.
    std::vector<std::string> abandoned;
    for (auto const& task : tasks)
    {
        if (auto move = std::get_if<Task::Move>(&task.work))
        {
            for (auto const& id : move->ids)
            {
                auto found = torrents.find(id);
                if (found == torrents.end())
                    continue;
                auto& torrent = found->second;
                // The marker of a Move that the person started meanwhile is
                // that move's own.
                if (torrent.facts.marker && torrent.facts.marker->stage == MoveStage::Staged)
                {
                    if (torrent.PathWork() != PathWork::Move)
                        staged.push_back(id);
                }
                else if (torrent.facts.marker && move->mode == MoveMode::Download)
                {
                    // Abandoning the download leaves the earlier physical move alone.
                    if (torrent.PathWork() != PathWork::Move)
                        interrupted.push_back(id);
                }
                else if (torrent.facts.marker)
                {
                    abandoned.push_back(id);
                    if (torrent.facts.marker->stage == MoveStage::Placing)
                        returning.push_back(id);
                }
                else if (!torrent.facts.finalFolder.empty() &&
                    SameFolder(torrent.facts.finalFolder, move->destination))
                    unplanned.push_back(id);
            }
        }
        else if (auto check = std::get_if<Task::Check>(&task.work))
        {
            auto found = torrents.find(check->torrentId);
            if (found == torrents.end())
                continue;
            stopped.push_back(check->torrentId);
            if (!found->second.ContinuesCheck())
                unread.push_back(check->torrentId);
        }
        else if (std::holds_alternative<Task::Deletion>(task.work))
            log.Write("delete", "", "abandoned");
    }
    auto ids = unplanned;
    ids.insert(ids.end(), stopped.begin(), stopped.end());
    ids.insert(ids.end(), returning.begin(), returning.end());
    ids.insert(ids.end(), staged.begin(), staged.end());
    ids.insert(ids.end(), interrupted.begin(), interrupted.end());
    // A check that was abandoned stays pending: the torrent checks its files
    // once the person starts it. A check with a position needs no mark,
    // because the resume file holds the position, and the mark would discard
    // it. AbandonMove saves that a give-back's torrent checks its files before
    // the give-back changes one.
    CommitFacts(ids, [unplanned, stopped, unread, returning, staged, interrupted](std::string const& id, Facts& facts)
    {
        if (Contains(interrupted, id) && facts.marker)
            facts.marker->failed = true;
        if (Contains(staged, id))
            facts.marker.reset();
        if (Contains(unplanned, id))
            facts.finalFolder.clear();
        if (Contains(stopped, id))
            facts.intent = Intent::Paused;
        if (Contains(unread, id))
            facts.verifyFiles = true;
        if (Contains(returning, id) && facts.marker)
            facts.marker->BeginReturn();
    }, [this, ids, tasks, unread, abandoned, done](Outcome outcome, auto const&)
    {
        // The asked work holds its torrents until the answer is saved, so
        // nothing abandoned starts before. A failed save asks again.
        if (outcome.error)
        {
            Ask(tasks);
            done(std::move(outcome));
            return;
        }
        for (auto const& id : Holders(tasks))
        {
            if (auto found = torrents.find(id); found != torrents.end())
                found->second.unfinished.reset();
        }
        for (auto const& id : unread)
        {
            if (auto found = torrents.find(id); found != torrents.end())
                found->second.needsRecheck = true;
        }
        // A Move that the person started meanwhile replaces the give-back.
        for (auto const& id : abandoned)
        {
            auto found = torrents.find(id);
            if (found != torrents.end() && found->second.facts.marker &&
                found->second.PathWork() != PathWork::Move)
                AbandonMove(found->second);
        }
        for (auto const& id : ids)
        {
            if (auto found = torrents.find(id); found != torrents.end())
                found->second.ApplyIntent();
        }
        done(std::move(outcome));
    }, CommitScope::FactsAndTasks);
}

std::optional<PathWork> Engine::State::PathWorkOf(std::string const& id) const
{
    for (auto const& [root, rename] : renames)
    {
        if (std::any_of(rename.owners.begin(), rename.owners.end(),
            [&id](auto const& owner) { return owner.torrentId == id; }))
            return PathWork::Rename;
    }
    for (auto const& moving : moves)
    {
        if (std::find(moving.ids.begin() + moving.current, moving.ids.end(), id) != moving.ids.end())
            return PathWork::Move;
    }
    for (auto const& running : returning)
    {
        if (running.TorrentId() == id && (std::holds_alternative<Returning::Listed>(running.target) ||
            running.job->Phase() == JobPhase::Running))
            return PathWork::Abandon;
    }
    return std::nullopt;
}

Json Engine::State::AskedCounts() const
{
    if (asked.empty())
        return nullptr;
    std::size_t moves = 0;
    std::size_t checks = 0;
    // A torrent whose files and .torrent file both wait counts once.
    std::set<std::string> deleting;
    std::size_t unnamed = 0;
    for (auto const& task : asked)
    {
        if (auto move = std::get_if<Task::Move>(&task.work))
            moves += move->ids.size();
        else if (std::holds_alternative<Task::Check>(task.work))
            ++checks;
        else if (auto deletion = std::get_if<Task::Deletion>(&task.work))
        {
            deleting.insert(deletion->ids.begin(), deletion->ids.end());
            unnamed += deletion->ids.empty();
        }
    }
    auto deleted = deleting.size() + unnamed;
    return {{"moves", moves}, {"checks", checks}, {"deletions", deleted}};
}
}
