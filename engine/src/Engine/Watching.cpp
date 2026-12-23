#include "Engine/State.h"
#include <algorithm>

namespace tt
{
namespace
{
// The time between two scans, and the age at which a scan's findings are too
// old to add another file from.
constexpr auto scanInterval = std::chrono::seconds(5);
}

bool Engine::State::Watches(std::string const& folder) const
{
    return !IsShuttingDown() && settings.watches && settings.watchPath == folder;
}

void Engine::State::WatchFolder()
{
    auto now = std::chrono::steady_clock::now();
    // The person hears once that watching waits for a share that does not
    // answer; the next scan that succeeds ends the episode.
    if (settings.watches && !watchFailed && locations.RootHangs(settings.watchPath, now))
    {
        Notify(ToastKind::AddFailed, settings.watchPath, {}, {},
            Problem{ProblemKind::DownloadPathUnavailable}.Code());
        watchFailed = true;
    }
    if (!settings.watches || watchPhase != WatchPhase::Idle ||
        now - watchAt < scanInterval)
        return;
    // A share that has not answered its probe would only hold the scan, so
    // watching waits until it answers again.
    if (locations.ProbePending(settings.watchPath))
        return;
    watchAt = now;
    watchPhase = WatchPhase::Scanning;
    auto found = std::make_shared<std::map<std::string, std::string, PathLess>>();
    auto folder = settings.watchPath;
    watchScan = {folder, {}};
    // Only the folder itself is scanned, never its subfolders; see the watched
    // folder in the addition contract.
    watching.Run([found, folder]
    {
        for (auto const& entry : std::filesystem::directory_iterator(Wide(folder)))
        {
            if (!entry.is_regular_file() || entry.is_symlink() ||
                !SameName(entry.path().extension().native(), L".torrent"))
                continue;
            auto path = FullPath(entry.path());
            auto stamp = std::to_string(entry.file_size()) + ":" +
                std::to_string(entry.last_write_time().time_since_epoch().count());
            found->emplace(Utf8(path.wstring()), std::move(stamp));
            if (found->size() > torrentLimit)
                break;
        }
    }, [this, found, folder](StorageOutcome outcome)
    {
        watchPhase = WatchPhase::Idle;
        // A busy store is not a problem with the folder; the next scan retries.
        if (!Watches(folder) || outcome.failure == StorageFailure::Overloaded)
            return;
        if (outcome.failure || found->size() > torrentLimit)
        {
            if (!watchFailed)
                Notify(ToastKind::AddFailed, folder, outcome.detail, {},
                    outcome.failure ? "" : "watch_limit");
            watchFailed = true;
            return;
        }
        watchFailed = false;
        auto absent = [found](auto const& file) { return !found->contains(file.first); };
        if (std::any_of(watchedSources.begin(), watchedSources.end(), absent))
        {
            watchPhase = WatchPhase::Scanning;
            if (!changes.Queue([this, absent, folder]
            {
                if (!Watches(folder))
                {
                    watchPhase = WatchPhase::Idle;
                    return;
                }
                auto document = Saved();
                std::erase_if(document.watchedSources, absent);
                auto retained = document.watchedSources;
                changes.Commit(std::move(document),
                    [this, folder, retained = std::move(retained)](Outcome outcome)
                {
                    watchPhase = WatchPhase::Idle;
                    if (outcome.error == ErrorCode::Overloaded || (outcome.error && !Watches(folder)))
                        return;
                    if (outcome.error)
                    {
                        if (!watchSaveFailed)
                            Notify(ToastKind::AddFailed, folder, outcome.detail, {}, ToString(*outcome.error));
                        watchSaveFailed = true;
                        return;
                    }
                    watchedSources = retained;
                    if (Watches(folder))
                        watchSaveFailed = false;
                });
            }))
                watchPhase = WatchPhase::Idle;
            return;
        }
        watchSaveFailed = false;
        auto now = std::chrono::steady_clock::now();
        std::erase_if(watchedFiles, [&found](auto const& file) { return !found->contains(file.first); });
        for (auto const& [source, stamp] : *found)
        {
            auto saved = watchedSources.find(source);
            if (saved != watchedSources.end() && saved->second == stamp)
                continue;
            auto [candidate, fresh] = watchedFiles.try_emplace(source, WatchedFile{stamp, now + std::chrono::seconds(5)});
            if (!fresh && candidate->second.stamp != stamp)
                candidate->second = {stamp, now + std::chrono::seconds(5)};
            if (now >= candidate->second.readyAt)
                watchScan.files.push_back({source, stamp});
        }
        // The first file is added however old the scan is, so a share that
        // takes longer than scanInterval to list still adds one per scan.
        if (!watchScan.files.empty())
            AddWatched();
    });
}

void Engine::State::ContinueWatching()
{
    // An addition that ends before AddWatched returns leaves the phase Idle,
    // and the loop then takes the next file. A share that has not answered its
    // probe would only hold the addition's read.
    while (watchPhase == WatchPhase::Idle && !watchScan.files.empty() && !locations.ProbePending(watchScan.folder))
    {
        if (!Watches(watchScan.folder) || std::chrono::steady_clock::now() - watchAt >= scanInterval)
        {
            watchScan.files.clear();
            return;
        }
        AddWatched();
    }
}

void Engine::State::AddWatched()
{
    auto [source, stamp] = std::move(watchScan.files.front());
    watchScan.files.pop_front();
    watchPhase = WatchPhase::Adding;
    AddSource(source, [this, source, stamp](Outcome outcome, Added added)
    {
        watchPhase = WatchPhase::Idle;
        if (outcome.error)
        {
            // The engine is busy, so the files that are left wait for the
            // next scan.
            if (*outcome.error == ErrorCode::Overloaded)
                watchScan.files.clear();
            auto file = watchedFiles.find(source);
            if (file != watchedFiles.end() && file->second.stamp == stamp)
            {
                file->second.readyAt = std::chrono::steady_clock::now() + std::chrono::seconds(30);
                // These clear by themselves, and the retry adds the file.
                if (*outcome.error != ErrorCode::Overloaded &&
                    *outcome.error != ErrorCode::TorrentRemoving && !file->second.reported)
                {
                    Notify(ToastKind::AddFailed, source, outcome.detail, {}, ToString(*outcome.error));
                    file->second.reported = true;
                }
            }
            return;
        }
        if (auto found = torrents.find(added.torrentId);
            added.kind == AdditionKind::New && found != torrents.end())
            Notify(ToastKind::Added, found->second);
    }, stamp);
}
}
