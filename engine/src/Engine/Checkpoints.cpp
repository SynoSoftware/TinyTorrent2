#include "Engine/State.h"
#include <libtorrent/torrent_info.hpp>
#include <libtorrent/write_resume_data.hpp>
#include <algorithm>

namespace tt
{
namespace
{
// Store refuses work past its job limit, so at most this many checkpoints
// run at once.
constexpr std::ptrdiff_t checkpointLimit = 8;
}

void Engine::State::WriteResume(std::string const& id, lt::add_torrent_params params,
    std::function<void(StorageOutcome)> completion)
{
    // A guarded magnet handle received only the info dictionary; root metadata
    // from a later torrent-file preview stays with the accepted torrent.
    if (auto found = torrents.find(id); found != torrents.end())
    {
        params.comment = found->second.comment;
        params.created_by = found->second.creator;
        params.creation_date = found->second.created;
    }
    // A list of pieces shorter than the torrent is where an unfinished check
    // continues. Reading the file rounds it up to whole bytes, so it is cut
    // down to them here; otherwise the check would skip up to 7 pieces.
    if (params.ti && params.have_pieces.size() < params.ti->num_pieces())
        params.have_pieces.resize(params.have_pieces.size() / 8 * 8);
    store.Write(ResumeFile(id), [params = std::move(params)]
    {
        auto bytes = lt::write_resume_data_buf(params);
        return std::string(bytes.begin(), bytes.end());
    }, std::move(completion), resumeLimit);
}

void Engine::State::CheckpointUnsaved()
{
    auto now = std::chrono::steady_clock::now();
    auto outstanding = std::count_if(torrents.begin(), torrents.end(),
        [](auto const& entry) { return entry.second.checkpointPhase != CheckpointPhase::Idle; });
    // Starting after the last choice lets every eligible torrent get a slot,
    // even while earlier torrents become unsaved again faster than they save.
    auto entry = torrents.upper_bound(checkpointCursor);
    for (std::size_t visited = 0; visited < torrents.size() && outstanding < checkpointLimit; ++visited)
    {
        if (entry == torrents.end())
        {
            entry = torrents.begin();
        }
        auto& [id, torrent] = *entry;
        ++entry;
        if (torrent.unsaved && (!torrent.PathWork() || shutdownPhase == ShutdownPhase::Saving) &&
            torrent.checkpointPhase == CheckpointPhase::Idle && now >= torrent.retryAt)
        {
            torrent.Checkpoint(IsShuttingDown());
            checkpointCursor = id;
            // A torrent that still waits to be added has nothing to save and
            // takes no slot. No completion would free that slot, so Exit
            // would save only a few torrents at each timer tick.
            if (torrent.checkpointPhase != CheckpointPhase::Idle)
                ++outstanding;
        }
    }
}

// CheckpointUnsaved retries a failed checkpoint after checkpointRetry.
void Engine::State::FailCheckpoint(Torrent& torrent, Problem problem)
{
    if (!torrent.checkpointError || torrent.checkpointError->kind != problem.kind)
    {
        log.Write("checkpoint", torrent.torrentId, ToString(problem.kind));
    }
    FailFinalSave(problem.detail);
    torrent.unsaved = true;
    torrent.checkpointError = std::move(problem);
    torrent.retryAt = std::chrono::steady_clock::now() + checkpointRetry;
}

void Engine::State::On(lt::save_resume_data_alert& alert)
{
    auto torrent = Find(alert.handle);
    if (!torrent)
    {
        return;
    }
    // Generating resume data clears libtorrent's dirty flags, so retain the
    // newest result until the current write ends rather than requesting it again.
    torrent->unsaved = false;
    if (torrent->checkpointPhase == CheckpointPhase::Writing)
    {
        torrent->pendingCheckpoint = std::move(alert.params);
        return;
    }
    SaveCheckpoint(*torrent, std::move(alert.params));
}

void Engine::State::SaveCheckpoint(Torrent& torrent, lt::add_torrent_params params)
{
    // Exit saves every torrent from libtorrent's own pieces, which a
    // rejected add has discarded, so the pieces the engine keeps go instead.
    if (torrent.kept)
        params.have_pieces = *torrent.kept;
    // libtorrent still claims the pieces of files whose data is gone until
    // the reload drops them. A checkpoint leaves them out only for the files
    // that the saved facts skip: a start without the pieces of a wanted file
    // downloads it, while one that still claims them finds the file lost
    // again.
    if (!torrent.control.Lost().empty())
    {
        std::vector<lt::file_index_t> skipped;
        auto chosen = torrent.ChosenPriorities(params.ti);
        for (auto file : torrent.control.Lost())
        {
            auto item = static_cast<std::size_t>(static_cast<int>(file));
            if (item < chosen.size() && chosen[item] == lt::dont_download)
                skipped.push_back(file);
        }
        DropPieces(params, skipped);
    }
    torrent.checkpointPhase = CheckpointPhase::Writing;
    auto id = torrent.torrentId;
    auto completion = [this, id, uploaded = params.total_uploaded, path = params.save_path,
        pieces = params.have_pieces, seeded = bool(params.flags & lt::torrent_flags::seed_mode)](StorageOutcome outcome)
    {
        auto found = torrents.find(id);
        if (found == torrents.end())
        {
            return;
        }
        auto& torrent = found->second;
        if (outcome.failure)
        {
            FailCheckpoint(torrent, Problem::From(outcome, ProblemKind::StorageFailed));
            FinishCheckpoint(torrent);
            return;
        }
        torrent.savedUploaded = uploaded;
        torrent.checkpointError.reset();
        if (!torrent.facts.verifyFiles || seeded || torrent.pendingCheckpoint)
        {
            FinishCheckpoint(torrent);
            return;
        }
        auto handle = torrent.handle;
        // On the save worker, because a volume worker can wait on a drive
        // that stopped responding, and Exit's final save waits for this
        // checkpoint. The question goes only to libtorrent's network thread.
        store.Run([handle, pieces]
        {
            auto current = handle.status(lt::torrent_handle::query_pieces);
            // The saved list of a running check ends where the check
            // continues, so with only proven pieces the file carries the rest
            // of the check and the mark has done its work.
            if (current.state == lt::torrent_status::checking_resume_data)
                return false;
            for (int index = 0; index < pieces.size(); ++index)
            {
                auto piece = lt::piece_index_t(index);
                if (pieces[piece] && (index >= current.pieces.size() || !current.pieces[piece]))
                    return false;
            }
            return true;
        }, [this, id, path, handle, generation = torrent.generation](std::expected<bool, StorageOutcome> verified)
        {
            auto found = torrents.find(id);
            if (found == torrents.end())
                return;
            if (!verified.value_or(false) || found->second.pendingCheckpoint)
            {
                FinishCheckpoint(found->second);
                return;
            }
            if (!changes.Queue([this, id, path, handle, generation]
            {
                auto found = torrents.find(id);
                if (found == torrents.end())
                {
                    return;
                }
                auto& torrent = found->second;
                // A check that has not started yet proves nothing, though libtorrent still counts every piece.
                if (torrent.handle != handle || torrent.generation != generation || torrent.pendingCheckpoint ||
                    !torrent.facts.verifyFiles || torrent.needsRecheck || torrent.namePhase != NamePhase::Ready ||
                    torrent.PathWork() ||
                    torrent.facts.marker || !SameFolder(path, torrent.facts.savePath))
                {
                    FinishCheckpoint(torrent);
                    return;
                }
                CommitFacts({id}, [](std::string const&, Facts& facts) { facts.verifyFiles = false; },
                    [this, id](Outcome saved, auto const&)
                {
                    auto& torrent = torrents.at(id);
                    bool refresh = !saved.error && torrent.pendingCheckpoint.has_value();
                    if (!saved.error)
                    {
                        // A coalesced snapshot can predate the proof. Keep the proved
                        // file on disk and force a fresh successor instead.
                        torrent.pendingCheckpoint.reset();
                    }
                    else
                    {
                        log.Write("move", id, "verification_checkpoint_failed");
                    }
                    FinishCheckpoint(torrent);
                    if (refresh)
                        torrent.Checkpoint(true);
                });
            }))
            {
                log.Write("move", id, "verification_checkpoint_overloaded");
                FinishCheckpoint(found->second);
            }
        });
    };
    WriteResume(id, std::move(params), std::move(completion));
}

void Engine::State::FinishCheckpoint(Torrent& torrent)
{
    torrent.checkpointPhase = CheckpointPhase::Idle;
    if (auto next = std::exchange(torrent.pendingCheckpoint, std::nullopt))
        SaveCheckpoint(torrent, std::move(*next));
}

void Engine::State::On(lt::save_resume_data_failed_alert const& alert)
{
    auto torrent = Find(alert.handle);
    if (!torrent)
    {
        return;
    }
    // A late failure from a request retried after dropped alerts must not end
    // the resume-file write that already owns this checkpoint.
    if (torrent->checkpointPhase == CheckpointPhase::Writing)
    {
        return;
    }
    torrent->checkpointPhase = CheckpointPhase::Idle;
    if (alert.error == lt::errors::resume_data_not_modified)
    {
        torrent->unsaved = false;
    }
    else
    {
        FailCheckpoint(*torrent, {ProblemKind::CheckpointFailed, alert.error.message()});
    }
}
}
