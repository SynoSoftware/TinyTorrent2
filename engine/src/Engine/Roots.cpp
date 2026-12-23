#include "Engine/State.h"
#include <algorithm>

// The folders and roots that the torrents and their file work use, which each
// maintenance pass gives to `locations` to look up and to probe.
namespace tt
{
Torrent::StorageRoot Engine::State::StorageRootOf(std::string const& folder, std::string key) const
{
    return {std::move(key), locations.NoticeRoot(folder)};
}

std::string Engine::State::NoticeRootOf(Torrent const& torrent) const
{
    return torrent.waiting ? locations.NoticeRoot(torrent.facts.savePath) : torrent.storageRoot.notice;
}

std::string Engine::State::ProbeFolder(Torrent const& torrent) const
{
    auto root = NoticeRootOf(torrent);
    return root.starts_with("\\\\") ? root : torrent.facts.savePath;
}

void Engine::State::LocateFolders()
{
    Locations::Folders used;
    auto use = [&used](std::string const& folder)
    {
        if (!folder.empty())
            used.try_emplace(FullPath(Wide(folder)), folder);
    };
    EachWorking([&use](Torrent const& torrent)
    {
        use(torrent.facts.savePath);
        use(torrent.facts.finalFolder);
        if (torrent.facts.marker)
            use(torrent.facts.marker->destination);
        if (torrent.waitingMove)
            use(torrent.waitingMove->destination);
    });
    for (auto const& [id, addition] : additions)
    {
        use(addition.facts.savePath);
        use(addition.facts.finalFolder);
    }
    for (auto const& moving : moves)
        use(moving.destination);
    for (auto const& check : destinationChecks)
        use(check.destination);
    fileWork.Each([&use](FileWork::Job const& job)
    {
        for (auto const& part : job.uses)
            use(part.folder);
    });
    // A new torrent usually saves in one of these, so its folder is known
    // before it is added.
    use(settings.AdditionFolder());
    use(settings.incompleteFolder);
    use(settings.watchDestination);
    locations.Refresh(used);
}

void Engine::State::Rekey()
{
    auto now = std::chrono::steady_clock::now();
    for (auto& [id, torrent] : torrents)
    {
        // A move gives libtorrent the root of its destination itself, and the
        // folder changes only when the move ends.
        if (torrent.waiting || torrent.PathWork() == PathWork::Move)
            continue;
        Isolate(id, [this, &torrent, now]
        {
            auto& given = torrent.storageRoot;
            auto root = StorageRootOf(torrent.facts.savePath, locations.RootOf(torrent.facts.savePath));
            if (root.key == given.key)
            {
                given = std::move(root);
                return;
            }
            if (!given.left)
            {
                given.left = now;
                return;
            }
            if (!locations.Answered(given.notice, *given.left))
                return;
            given = std::move(root);
            torrent.handle.set_root_key(given.key);
        });
    }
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
    Locations::Roots wanted;
    for (auto const& [id, torrent] : torrents)
    {
        // A torrent that waits to leave a root needs an answer newer than
        // its wait.
        if (auto const& left = torrent.storageRoot.left; left && !torrent.waiting)
        {
            auto& since = wanted[RootKey(torrent.storageRoot.notice)];
            since = std::max(since, *left);
        }
        if (torrent.facts.intent == Intent::Paused || torrent.control.StorageWaits())
        {
            continue;
        }
        wanted.try_emplace(RootKey(NoticeRootOf(torrent)));
    }
    EachUnlistedWork([this, &wanted](std::string const& folder, std::string const&)
    {
        wanted.try_emplace(locations.NoticeKey(folder));
    });
    // Watching waits while the watched folder's root does not answer.
    if (settings.watches && !settings.watchPath.empty())
        wanted.try_emplace(locations.NoticeKey(settings.watchPath));
    // File work whose root did not answer waits for that root's probe. The
    // roots of other file work are probed too, because a job that hangs
    // there never returns to say so, also when no listed torrent uses the
    // root. Work that waits for the person waits for no root.
    fileWork.Each([this, &wanted](FileWork::Job const& job)
    {
        if (job.Phase() == JobPhase::Unanswered)
            wanted.try_emplace(locations.NoticeKey(job.Unanswered()));
        else if (job.Phase() != JobPhase::Failed)
        {
            for (auto const& use : job.uses)
                wanted.try_emplace(locations.NoticeKey(use.folder));
        }
    });
    // The file work that waited for a root that opened runs again from the
    // next maintenance pass. An absent drive keeps it waiting.
    locations.Probe(wanted, [this](std::string const& root)
    {
        fileWork.Opened([this, &root](auto const& folder) { return locations.NoticeKey(folder) == root; });
    });
}
}
